using System.Diagnostics;
using Kiln;

namespace Bisdat.SurvivorWarehouse;

public sealed partial class WarehouseMod
{
    private enum Phase { Idle, Roster, Selecting, Release, Authorizing, Reading, Opening, Active }
    private sealed record Choice(uint Id, string Name, uint Workshop, uint Entity, uint? Generation = null);
    private readonly object clientGate = new();
    private readonly List<Choice> choices = new();
    private volatile bool unloaded;
    private Phase phase;
    private string session = "", run = "";
    private uint menuWorld, sequence, preferred, targetEntity;
    private Choice? target, active;
    private uint SourceWorkshop => active?.Workshop ?? 0;
    private EntityScreenSession? navigation;
    private PendingScreen<EntityScreenSessionResult>? firstOpen;
    private int rosterCount = -1;
    private long started;
    private Presentation presentation = new();
    private PendingScreen<EntityScreenOpenResult>? opening;
    private (uint Workshop, uint Recipe)? lastModel;

    private string PreferenceFile => Path.Combine(Context.DataDirectory, "last-survivor.txt");
    private void ReadPreference()
    {
        try { if (File.Exists(PreferenceFile)) uint.TryParse(File.ReadAllText(PreferenceFile), out preferred); }
        catch (IOException e) { Log.Warn($"SCW preference read: {e.Message}"); }
        catch (UnauthorizedAccessException e) { Log.Warn($"SCW preference read: {e.Message}"); }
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
        { Log.Warn($"SCW preference write: {e.Message}"); }
    }

    private void ShowMenu()
    {
        lock (clientGate)
        {
            var screen = Ui.Screens.Current;
            if (phase != Phase.Idle || unloaded || !Client.HasLocalPlayer || !Client.InGame ||
                screen.State != GameUiState.Play || screen.Hud != HudScreen.InGame || screen.PopupOpen || Ui.MenuOpen) return;
            if (!Ui.EntityScreenNavAvailable)
            { Hud.Toast(Ui.EntityScreenNavUnavailableReason); return; }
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
        Log.Info($"SCW warehouse-close session={old} run={run} reason={why}");
        phase = Phase.Idle;
        opening?.Dispose();
        opening = null;
        firstOpen?.Retire(result => result.Session?.Dispose());
        firstOpen = null;
        if (navigation != null)
        {
            navigation.SelectionChanged -= OnSelection;
            navigation.Ended -= OnEnded;
            navigation.Dispose();
            navigation = null;
        }
        session = run = "";
        CancelClientReads();
        choices.Clear();
        active = target = null;
        lastModel = null;
        rosterCount = -1;
        ClearInput();
        if (notifyServer && old.Length != 0 && Client.InGame && Client.ClientWorldSession == menuWorld)
            SendMenu(new(MenuAction.Finish, old));
    }

    private void Fail(string feedback, string why)
    {
        Log.Warn($"SCW warehouse-refused session={session} run={run} reason={why}");
        ResetClient(why);
        Hud.Toast(feedback);
    }

    private Choice? DefaultSurvivor() => choices.FirstOrDefault(c => c.Generation.HasValue && c.Id == preferred) ??
        choices.FirstOrDefault(c => c.Generation.HasValue && c.Id == 0x7d67b52d) ?? choices.FirstOrDefault(c => c.Generation.HasValue);

    private void Select(Choice choice)
    {
        if (phase != Phase.Roster && phase != Phase.Active || choice.Id == active?.Id) return;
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
                if (unloaded || phase == Phase.Idle || menuWorld != world || world != Client.ClientWorldSession) return;
                if (m.Op == Operation.End && m.Run == session)
                {
                    ResetClient(m.Reason, false);
                    if (m.Reason == "survivor-or-base-changed") Hud.Toast("The survivor is no longer within reach.");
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

    private void OnSelection(EntityScreenSession owner)
    {
        lock (clientGate)
        {
            if (navigation == owner && owner.IsOpen && phase == Phase.Active)
                Select(choices[owner.Selected]);
        }
    }

    private void OnEnded(EntityScreenSession owner)
    {
        lock (clientGate)
        {
            if (navigation == owner) ResetClient(owner.EndReason.ToString());
        }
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
            if (navigation is { IsOpen: false }) { ResetClient("native-session-ended"); return; }
            if (menuWorld != Client.ClientWorldSession || !Client.HasLocalPlayer || !Client.InGame ||
                screen.State != GameUiState.Play || Ui.MenuOpen || screen.PopupOpen)
            {
                if (active != null && menuWorld == Client.ClientWorldSession && Client.InGame &&
                    screen.State == GameUiState.Play)
                    Fail("Warehouse closed when another menu opened.", $"native-interruption-{screen.Hud}");
                else ResetClient("left-gameplay");
                return;
            }
            bool source = SourceWorkshop == 0 ? screen.Hud == HudScreen.InGame : Presentation.MatchesWorkshop(screen, SourceWorkshop);
            if (!source && !(phase == Phase.Opening && screen.Hud == HudScreen.NpcCrafting))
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
            PollClientReads();
            if (phase == Phase.Roster && rosterCount == choices.Count && clientReads.Count == 0)
            {
                choices.RemoveAll(c => !c.Generation.HasValue);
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
                Log.Info($"SCW crafting-model run={run} workshop={craft.Workshop:x8} recipe={craft.Recipe:x8}");
            }
        }
    }

    private void CompleteOpen(GameScreen screen)
    {
        if (phase != Phase.Opening) return;
        try
        {
            EntityScreenOpenResult result;
            string operation;
            if (firstOpen is { Completed: true } first)
            {
                operation = nameof(Ui.OpenEntityScreenSession);
                firstOpen = null;
                using (first)
                {
                    var initial = first.Result();
                    navigation = initial.Session;
                    result = initial.Open;
                }
                if (navigation != null)
                {
                    navigation.SelectionChanged += OnSelection;
                    navigation.Ended += OnEnded;
                }
            }
            else if (opening is { Completed: true } change)
            {
                operation = nameof(EntityScreenSession.SwitchTo);
                opening = null;
                using (change) result = change.Result();
            }
            else return;

            ConfirmOpen(screen, result, operation, navigation is { IsOpen: true } owner ? owner.Selected : null);
        }
        catch (Exception e) { Fail("The survivor’s menu could not open.", e.Message); }
    }

    private void ConfirmOpen(GameScreen screen, EntityScreenOpenResult result, string operation, int? selectedIndex)
    {
        // An empty native message makes the SDK return the refusal name as its Reason.
        var reason = result.Reason switch { null => "<missing>", "" => "<empty>", var text => text };
        var messageState = result.Message switch { null => "missing", "" => "empty", _ => "present" };
        Log.Info($"SCW native-result session={session} run={run} operation={operation} " +
            $"survivor={target?.Id.ToString("x8") ?? "<missing>"} entity={targetEntity} " +
            $"refusal={result.Refusal} messageState={messageState} reason={reason}");
        if (selectedIndex == null || target == null || !result.Opened ||
            result.Target.Value != targetEntity || result.Screen != EntityScreenKind.NpcCrafting ||
            !Presentation.MatchesWorkshop(screen, target.Workshop))
        {
            Fail("The survivor’s crafting menu could not open.", result.Refusal.ToString());
            return;
        }
        active = target;
        phase = Phase.Active;
        // Only the latest pick may become the preference. Serialize its authorization after this handoff.
        var selected = choices[selectedIndex.Value];
        if (active.Id == selected.Id) Remember(active.Id);
        else RequestSelection(selected);
    }
}
