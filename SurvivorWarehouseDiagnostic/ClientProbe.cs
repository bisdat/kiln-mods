using System.Diagnostics;
using Kiln;

namespace Bisdat.SurvivorWarehouseDiagnostic;

public sealed partial class Diagnostic
{
    private enum Phase { Idle, Roster, Selecting, Release, Authorizing, Reading, Opening, Active, Secondary }
    private sealed record Choice(uint Id, string Name, uint Workshop, uint Entity, uint? Generation = null);
    private readonly object clientGate = new();
    private readonly List<Choice> choices = new();
    private volatile bool unloaded;
    private bool closing;
    private Phase phase;
    private string session = "", run = "";
    private uint menuWorld, sequence, preferred, targetEntity;
    private Choice? target, active;
    // When resuming, active stays null until a new authorized native open succeeds.
    private uint returnWorkshop;
    private uint SourceWorkshop => active?.Workshop ?? returnWorkshop;
    private HudScreen backFrom;
    private long backAt;
    private int rosterCount = -1;
    private long started;
    private Presentation presentation = new();
    private PendingScreen<EntityScreenOpenResult>? opening;
    private (uint Workshop, uint Recipe)? lastModel;

    private string PreferenceFile => Path.Combine(Context.DataDirectory, "last-survivor.txt");
    private void ReadPreference()
    {
        try { if (File.Exists(PreferenceFile)) uint.TryParse(File.ReadAllText(PreferenceFile), out preferred); }
        catch (IOException e) { Log.Warn($"SCWD preference read: {e.Message}"); }
        catch (UnauthorizedAccessException e) { Log.Warn($"SCWD preference read: {e.Message}"); }
    }

    private void Remember(uint survivor)
    {
        if (preferred == survivor) return;
        preferred = survivor;
        try
        {
            Directory.CreateDirectory(Context.DataDirectory);
            var tmp = PreferenceFile + "." + Guid.NewGuid().ToString("N");
            File.WriteAllText(tmp, survivor.ToString(System.Globalization.CultureInfo.InvariantCulture));
            File.Move(tmp, PreferenceFile, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        { Log.Warn($"SCWD preference write: {e.Message}"); }
    }

    private void ShowMenu()
    {
        lock (clientGate)
        {
            var screen = Ui.Screens.Current;
            if (phase != Phase.Idle || unloaded || !Client.HasLocalPlayer || !Client.InGame ||
                screen.State != GameUiState.Play || screen.Hud != HudScreen.InGame || screen.PopupOpen || Ui.MenuOpen) return;
            if (!HeaderAvailable)
            { Hud.Toast("Warehouse controls are unavailable."); return; }
            session = Guid.NewGuid().ToString("N");
            menuWorld = Client.ClientWorldSession;
            started = Stopwatch.GetTimestamp();
            phase = Phase.Roster;
            if (!SendMenu(new(MenuAction.List, session))) Fail("The Warehouse is unavailable on this server.", "channel");
        }
    }

    private void ResetClient(string why, bool notifyServer = true)
    {
        var old = session;
        Log.Info($"SCWD warehouse-close session={old} run={run} reason={why}");
        phase = Phase.Idle;
        closing = false;
        session = run = "";
        CancelClientReads();
        opening?.Dispose();
        opening = null;
        choices.Clear();
        active = target = null;
        returnWorkshop = 0;
        backFrom = HudScreen.Invalid;
        backAt = 0;
        lastModel = null;
        rosterCount = -1;
        ClearInput();
        if (notifyServer && old.Length != 0 && Client.InGame && Client.ClientWorldSession == menuWorld)
            SendMenu(new(MenuAction.Finish, old));
    }

    private void Fail(string feedback, string why)
    {
        Log.Warn($"SCWD warehouse-refused session={session} run={run} reason={why}");
        ResetClient(why);
        Hud.Toast(feedback);
    }

    private Choice? DefaultSurvivor() => choices.FirstOrDefault(c => c.Generation.HasValue && c.Id == preferred) ??
        choices.FirstOrDefault(c => c.Generation.HasValue && c.Id == 0x7d67b52d) ?? choices.FirstOrDefault(c => c.Generation.HasValue);

    private void Select(Choice choice)
    {
        if (phase != Phase.Roster && phase != Phase.Active || choice.Id == active?.Id) return;
        if (active != null && choice.Generation == null)
        {
            Hud.Toast("That survivor is out of reach.");
            return;
        }
        RequestSelection(choice);
    }

    private void RequestSelection(Choice choice)
    {
        target = choice;
        targetEntity = 0;
        presentation = new();
        run = session + "/" + ++sequence;
        phase = Phase.Selecting;
        started = Stopwatch.GetTimestamp();
        if (!SendMenu(new(MenuAction.Select, run, choice.Id))) Fail("That survivor is unavailable.", "select-send");
    }

    private void QueueClient(Notice m)
    {
        uint world = Client.ClientWorldSession;
        Client.Post(() =>
        {
            lock (clientGate)
            {
                if (unloaded || closing || phase == Phase.Idle || menuWorld != world || world != Client.ClientWorldSession) return;
                if (m.Op == Operation.End && m.Run == session)
                {
                    bool suspended = phase == Phase.Secondary;
                    ResetClient(m.Reason, false);
                    if (m.Reason == "survivor-or-base-changed") Hud.Toast("The survivor is no longer within reach.");
                    else if (suspended) Hud.Toast("The Warehouse session has ended.");
                    return;
                }
                if (m.Op == Operation.Error && (m.Run == run || m.Run == session))
                { Fail(m.Reason, "server-refusal"); return; }
                if (phase == Phase.Roster && m.Run == session)
                {
                    if (m.Op == Operation.Row && choices.All(c => c.Id != m.Survivor)) ReadRow(m);
                    else if (m.Op == Operation.RosterReady) rosterCount = (int)m.Survivor;
                    return;
                }
                if (m.Run != run || m.Survivor != target?.Id) return;
                if (phase == Phase.Selecting && m.Op == Operation.Begin)
                {
                    if (m.Entity != target.Entity) { Fail("That survivor has moved. Open the Warehouse again.", "roster-entity-changed"); return; }
                    targetEntity = m.Entity;
                    phase = Phase.Release;
                }
                else if (phase == Phase.Authorizing && m.Op == Operation.Open && m.Attempt == sequence)
                {
                    if (m.Reason.Length != 0 || m.Entity != targetEntity) { Fail("That survivor is out of reach.", m.Reason); return; }
                    phase = Phase.Reading;
                    StartClientRead(m);
                }
            }
        });
    }

    private static bool IsSecondary(GameScreen screen) => screen.State == GameUiState.Play &&
        screen.Hud is HudScreen.PlayerCrafting or HudScreen.Backpack or HudScreen.SkillTree or HudScreen.InGameMenu;

    // Only a confirmed native open can suspend. The existing server session still receives
    // death, teleport and eligibility revocations. Secondary screens own their input.
    private bool ObserveSecondary(GameScreen screen)
    {
        if (active == null) return false;
        if (IsSecondary(screen))
        {
            if (phase == Phase.Active)
            {
                ClearInput();
                phase = Phase.Secondary;
                Log.Info($"SCWD warehouse-suspend run={run} hud={screen.Hud} survivor={active.Id:x8}");
                Hud.Toast("Warehouse paused. Use Back to return to the survivor.");
            }
            if (backFrom != screen.Hud) backAt = 0;
            return phase == Phase.Secondary;
        }
        if (phase != Phase.Secondary) return false;

        bool fromGameplay = screen.Hud == HudScreen.InGame;
        if (backAt == 0 || Stopwatch.GetElapsedTime(backAt) > TimeSpan.FromSeconds(2) ||
            !(fromGameplay || Presentation.MatchesWorkshop(screen, active.Workshop)))
        {
            Fail("Warehouse closed when the native screen changed.", $"secondary-exit-{screen.Hud}");
            return true;
        }

        var survivor = active;
        active = null;
        returnWorkshop = fromGameplay ? 0 : survivor.Workshop;
        backAt = 0;
        backFrom = HudScreen.Invalid;
        Log.Info($"SCWD warehouse-return hud={screen.Hud} survivor={survivor.Id:x8}");
        RequestSelection(survivor);
        return true;
    }

    private void ObserveUi(GameScreen screen)
    {
        lock (clientGate)
        {
            if (unloaded) return;
            if (phase == Phase.Idle && activationPress == null && !activationReady) return;
            if (phase == Phase.Idle && (screen.State != GameUiState.Play || screen.Hud != HudScreen.InGame ||
                screen.PopupOpen || Ui.MenuOpen || activationWorld != Client.ClientWorldSession))
            {
                activationPress = null;
                activationReady = false;
            }
            if (phase == Phase.Idle && activationReady)
            {
                activationReady = false;
                if (activationWorld == Client.ClientWorldSession) ShowMenu();
            }
            if (phase == Phase.Idle) return;
            if (closing) { ResetClient("back"); return; }
            if (menuWorld != Client.ClientWorldSession || !Client.HasLocalPlayer || !Client.InGame ||
                screen.State != GameUiState.Play || Ui.MenuOpen || screen.PopupOpen)
            {
                if (active != null && menuWorld == Client.ClientWorldSession && Client.InGame &&
                    screen.State == GameUiState.Play)
                    Fail("Warehouse closed when another menu opened.", $"native-interruption-{screen.Hud}");
                else ResetClient("left-gameplay");
                return;
            }
            if (ObserveSecondary(screen)) return;
            bool source = SourceWorkshop == 0 ? screen.Hud == HudScreen.InGame : Presentation.MatchesWorkshop(screen, SourceWorkshop);
            if (!source && !(phase == Phase.Opening && (screen.Hud == HudScreen.NpcCrafting ||
                screen.Hud == HudScreen.InGame && opening?.Completed == true)))
            {
                if (screen.Hud == HudScreen.InGame)
                {
                    ResetClient("returned-to-gameplay");
                    Hud.Toast("Warehouse closed.");
                }
                else Fail("Warehouse closed when the native screen changed.", $"screen-changed-{screen.Hud}");
                return;
            }
            if (phase != Phase.Active && Stopwatch.GetElapsedTime(started) > TimeSpan.FromSeconds(15))
            { Fail("The survivor did not respond.", "timeout"); return; }
            DispatchNavigation(screen);
            PollClientReads();
            if (phase == Phase.Roster && rosterCount == choices.Count && clientReads.Count == 0)
            {
                choices.Sort((a, b) =>
                {
                    int order = Professions.Order(a.Workshop).CompareTo(Professions.Order(b.Workshop));
                    return order != 0 ? order : a.Id.CompareTo(b.Id);
                });
                var first = DefaultSurvivor();
                if (first == null) { Fail("No rescued crafting survivor is within reach.", "no-available-primary"); return; }
                Select(first);
            }
            if (phase == Phase.Release && presentation.Ready(screen, false, Ui.MenuOpen, SourceWorkshop))
            {
                phase = Phase.Authorizing;
                var ask = new OpenAsk(run, sequence);
                var player = Client.LocalPlayer;
                if (Client.IsHosting)
                {
                    var world = Client.ServerWorldSession;
                    Context.Scheduler.Post(() => { if (!unloaded && world == Client.ServerWorldSession) AuthorizeOpen(player, ask); });
                }
                else if (!channel.SendToServer(ask)) Fail("That survivor is unavailable.", "authorize-send");
            }
            CompleteOpen(screen);
            if (phase == Phase.Active && screen.Crafting is { } craft && lastModel != (craft.Workshop, craft.Recipe))
            {
                lastModel = (craft.Workshop, craft.Recipe);
                Log.Info($"SCWD crafting-model run={run} workshop={craft.Workshop:x8} recipe={craft.Recipe:x8}");
            }
        }
    }

    private void CompleteOpen(GameScreen screen)
    {
        if (phase == Phase.Opening && opening is { Completed: true } done)
        {
            opening = null;
            using (done)
            {
                try
                {
                    var r = done.Result();
                    Log.Info($"SCWD native-open run={run} entity={r.Target} opened={r.Opened} refusal={r.Refusal} reason={r.Reason}");
                    if (!r.Opened || r.Target.Value != targetEntity || r.Screen != EntityScreenKind.NpcCrafting ||
                        target == null || !Presentation.MatchesWorkshop(screen, target.Workshop))
                    {
                        Fail(r.Refusal == EntityScreenRefusal.NoCraftingMenu ? "The survivor’s recipe menu could not open." :
                            "That survivor is unavailable.", r.Refusal.ToString()); return;
                    }
                    returnWorkshop = 0;
                    active = target;
                    pageStart = -1;
                    phase = Phase.Active;
                    Remember(active.Id);
                }
                catch (Exception e) { Fail("The survivor’s menu could not open.", e.Message); }
            }
        }
    }
}
