using System.Diagnostics;
using System.Numerics;
using Kiln;
using Kiln.TestKit;

namespace Bisdat.SurvivorWarehouseDiagnostic;

// Compiled only in the regression executable. Feed production handlers deterministic frame and input samples.
public sealed partial class Diagnostic
{
    public void CheckNativeCompletion()
    {
        var smith = new Choice(12, "Blacksmith", 51, 101, 2);
        var screen = GameScreen.None with { State = GameUiState.Play, Hud = HudScreen.NpcCrafting,
            Crafting = new CraftingScreen(true, smith.Workshop, 5, false) };
        void Prepare(EntityScreenRefusal refusal, uint entity)
        {
            session = Guid.NewGuid().ToString("N");
            run = session + "/1";
            menuWorld = Client.ClientWorldSession;
            phase = Phase.Opening;
            started = Stopwatch.GetTimestamp();
            targetEntity = smith.Entity;
            target = smith;
            opening = new(_ => Task.FromResult(new EntityScreenOpenResult(new EntityId(entity),
                EntityScreenKind.NpcCrafting, refusal, "")));
        }
        Prepare(EntityScreenRefusal.None, smith.Entity);
        CompleteOpen(screen);
        if (phase != Phase.Active || active != smith || File.ReadAllText(PreferenceFile) != "12")
            throw new Exception($"native completion did not persist the stable survivor: {phase}");
        preferred = 0;
        ReadPreference();
        if (preferred != smith.Id) throw new Exception("stable identity preference failed to reload");
        ResetClient("test", false);
        Prepare(EntityScreenRefusal.None, 777);
        CompleteOpen(screen);
        if (active != null || phase != Phase.Idle) throw new Exception("wrong returned target acquired header");
        Prepare(EntityScreenRefusal.NoCraftingMenu, smith.Entity);
        CompleteOpen(screen with { Hud = HudScreen.InGame, Crafting = null });
        if (active != null || phase != Phase.Idle || preferred != smith.Id) throw new Exception("refusal acquired ownership");
    }

    public void CheckSecondaryTransitions()
    {
        var smith = new Choice(12, "Blacksmith", 51, 101, 2);
        var native = GameScreen.None with { State = GameUiState.Play, Hud = HudScreen.NpcCrafting,
            Crafting = new CraftingScreen(true, smith.Workshop, 5, false) };
        var gameplay = native with { Hud = HudScreen.InGame, Crafting = null };
        var bag = gameplay with { Hud = HudScreen.Backpack };
        var back = new KeyPress(Back.VirtualKey, 0, 0, true, false, false, false);

        void Start()
        {
            ResetClient("fixture", false);
            active = target = smith;
            choices.Add(smith);
            menuWorld = Client.ClientWorldSession;
            session = Guid.NewGuid().ToString("N");
            run = session + "/" + sequence;
            phase = Phase.Active;
            pendingNavigation = (run, smith.Id);
        }
        static void Check(string label, bool ok)
        {
            if (!ok) throw new Exception(label);
            Console.WriteLine($"PASS {label}");
        }
        foreach (var hud in new[] { HudScreen.Backpack, HudScreen.SkillTree, HudScreen.PlayerCrafting, HudScreen.InGameMenu })
        {
            Start();
            var tab = gameplay with { Hud = hud };
            Check($"{hud} suspends and drops queued survivor selection", ObserveSecondary(tab) &&
                phase == Phase.Secondary && !queued && session.Length != 0 && active == smith);
            Check($"{hud} owns its native bumper", !HandleInput(back with { VirtualKey = Next.VirtualKey },
                tab, menuWorld, KeyChord.None));
            Check($"{hud} native Back passes through", !HandleInput(back, tab, menuWorld, KeyChord.None) && !closing);
            uint before = sequence;
            Check($"{hud} return requests fresh selection once", ObserveSecondary(gameplay) && sequence == before + 1 &&
                active == null && opening == null && !ObserveSecondary(gameplay) && sequence == before + 1);
        }
        Start();
        HandleInput(back with { VirtualKey = 27 }, bag, menuWorld, KeyChord.None);
        uint serial = sequence;
        Check("Escape before first secondary tick supports return to the matching workshop",
            ObserveSecondary(native) && sequence == serial + 1 && active == null);
        Start();
        ObserveSecondary(bag);
        serial = sequence;
        ObserveSecondary(gameplay);
        Check("unattributed exit retires without reopening", phase == Phase.Idle && sequence == serial);
        Start();
        ObserveSecondary(bag);
        HandleInput(back, bag, menuWorld, KeyChord.None);
        ObserveSecondary(native with { Crafting = new CraftingScreen(true, 999, 0, false) });
        Check("another workshop never inherits ownership", phase == Phase.Idle && sequence == serial);
        Start();
        ObserveSecondary(bag);
        HandleInput(back, bag, menuWorld, KeyChord.None);
        ObserveSecondary(gameplay with { Hud = HudScreen.SkillTree });
        ObserveSecondary(gameplay);
        Check("a Back used on another tab cannot trigger a later return", phase == Phase.Idle && sequence == serial);
        Start();
        ObserveSecondary(bag);
        HandleInput(back with { Captured = true }, bag, menuWorld, KeyChord.None);
        ObserveSecondary(gameplay);
        Check("captured Back cannot reopen a survivor", phase == Phase.Idle && sequence == serial);
        Start();
        ObserveSecondary(bag);
        HandleInput(back, bag, menuWorld, KeyChord.None);
        backAt -= 3 * Stopwatch.Frequency;
        ObserveSecondary(gameplay);
        Check("stale Back intent expires", phase == Phase.Idle && sequence == serial);
        Start();
        phase = Phase.Opening;
        Check("an interrupted pending open cannot suspend", !ObserveSecondary(bag));
        ResetClient("fixture", false);
    }

    internal static void CheckPadConsumption(KilnHarness kit)
    {
        var mod = new Diagnostic();
        var current = new Choice(1, "Blacksmith", 50, 100, 1);
        mod.active = current;
        mod.choices.AddRange([current, new(2, "Hunter", 51, 101, 1), new(3, "Farmer", 52, 102, 1)]);
        mod.tabs.Add(new(1, current.Name, 10, 120));
        var screen = GameScreen.None with { State = GameUiState.Play, Hud = HudScreen.NpcCrafting,
            Crafting = new CraftingScreen(true, current.Workshop, 5, false) };
        using var listener = kit.Run(() => ListenForWarehouse(k => mod.HandleInput(k, screen, 0, KeyChord.None)));
        foreach (var (chord, expected) in new[] { (Previous, 3u), (Next, 2u) })
        {
            mod.phase = Phase.Active;
            mod.layoutTime = Stopwatch.GetTimestamp();
            kit.Input.ClearLogs();
            uint code = chord.VirtualKey;
            if (!kit.Input.Down(code, controller: 1) || !kit.Input.HiddenFromGame(code, 1) ||
                !listener.Owns(code, 1) || !kit.Input.Up(code, controller: 1) ||
                mod.pendingNavigation != (mod.run, expected) || kit.Input.Game.Count != 0 || kit.Input.Others.Count != 0)
                throw new Exception($"Unexpected owned input delivery for {chord}");
            mod.pendingNavigation = null;
            mod.phase = Phase.Idle;
            if (kit.Input.Down(code, controller: 1) || kit.Input.Up(code, controller: 1) || kit.Input.Game.Count != 2)
                throw new Exception($"Normal input did not resume for {chord}");
            Console.WriteLine($"PASS {chord} hidden from game and other handlers during Warehouse, normal down/up after close");
        }
    }

    internal static void CheckHeader()
    {
        static void Check(string label, bool ok)
        {
            if (!ok) throw new Exception(label);
            Console.WriteLine($"PASS {label}");
        }

        var session = new MenuSession("test");
        Check("server ignores duplicate, old and foreign selections", session.TakeSelection("test/2") &&
            !session.TakeSelection("test/2") && !session.TakeSelection("test/1") && !session.TakeSelection("foreign/3") &&
            session.TakeSelection("test/3"));
        var mod = new Diagnostic();
        var e = new KeyPress(0x45, 0, 0, true, false, false, false);
        var carpenter = new Choice(10, "Carpenter", 50, 100, 1);
        var smith = new Choice(12, "Blacksmith", 51, 101, 2);
        var native = GameScreen.None with { State = GameUiState.Play, Hud = HudScreen.NpcCrafting,
            Crafting = new CraftingScreen(true, carpenter.Workshop, 123, false) };
        bool Input(KeyPress k) => mod.HandleInput(k, native, 0, KeyChord.None);
        Check("ordinary crafting keeps E", !Input(e));
        var rb = e with { VirtualKey = Next.VirtualKey, Controller = 1 };
        var lb = rb with { VirtualKey = Previous.VirtualKey };
        var back = rb with { VirtualKey = Back.VirtualKey };
        Check("ordinary crafting retains both bumpers and Back", !Input(lb) && !Input(rb) && !Input(back));
        var gameplay = native with { Hud = HudScreen.InGame, Crafting = null };
        var chord = KeyChord.Parse("Pad:LT+Y");
        var activate = rb with { VirtualKey = chord.VirtualKey, Mods = chord.Mods };
        Check("activation chord passes on native menus", !mod.HandleInput(activate, native, 7, chord));
        Check("optional activation owns only configured chord", !mod.HandleInput(rb, gameplay, 7, chord) &&
            mod.HandleInput(activate, gameplay, 7, chord));
        mod.HandleInput(activate with { Down = false, Owned = true }, gameplay, 8, chord);
        Check("activation release after world change discarded", !mod.activationReady);
        mod.HandleInput(activate, gameplay, 7, chord);
        mod.HandleInput(activate with { Down = false, Owned = true }, gameplay, 7, chord);
        Check("matching activation release scheduled once", mod.activationReady && mod.activationPress == null);
        mod.ClearInput();
        Check("localized profession from workshop text", Professions.Label(0x41bf48ce,
            tag => tag == 0xc821585b ? "<npc>Schmied</npc>" : null) == "Schmied");
        Check("profession fallback for missing text", Professions.Label(0xfb819774, _ => null) == "Ancient Researcher");
        mod.choices.AddRange([carpenter, new(11, "Farmer", 53, 0), smith]);
        Check("first use picks a loaded primary", mod.DefaultSurvivor() == carpenter);
        mod.preferred = smith.Id;
        Check("preference follows stable survivor ID", mod.DefaultSurvivor() == smith);
        mod.preferred = 11;
        Check("unloaded preference falls back to a loaded primary", mod.DefaultSurvivor() == carpenter);
        mod.active = carpenter;
        mod.phase = Phase.Active;
        mod.tabs.AddRange([new(10, "Carpenter", 10, 120), new(12, "Blacksmith", 120, 240)]);
        mod.top = 2;
        mod.bottom = 32;
        mod.layoutTime = Stopwatch.GetTimestamp();
        Check("unrelated HUD and popup retain bumpers",
            !mod.HandleInput(rb, gameplay, 0, KeyChord.None) &&
            !mod.HandleInput(lb, native with { PopupOpen = true }, 0, KeyChord.None));
        Check("RB down selects reachable neighbour on release only", Input(rb) && mod.pressedTarget == smith.Id && !mod.queued);
        Input(rb with { Owned = true, Down = false, Controller = 0 });
        Check("other controller release cannot navigate", !mod.queued && mod.pressedCode == rb.VirtualKey);
        Check("overlapping modified LB is shielded", Input(lb with { Mods = KeyMods.PadRB }));
        Input(rb with { Owned = true, Down = false });
        Check("paired release queues one survivor", mod.pendingNavigation == (mod.run, smith.Id));
        Check("queued navigation absorbs another bumper", Input(lb) && mod.pressedCode == 0);
        mod.run = "replacement";
        mod.DispatchNavigation(native);
        Check("stale queued release discarded", !mod.queued && mod.phase == Phase.Active);
        Check("LB wraps backwards over inaccessible rows", Input(lb) && mod.pressedTarget == smith.Id);
        Check("B cancels pending switch and passes native Back", !Input(back) && mod.closing);
        Input(lb with { Owned = true, Down = false });
        Check("release after B has no queued work", !mod.queued);
        mod.closing = false;
        Check("native craft button passes through", !Input(e with { VirtualKey = KeyChord.Parse("Pad:A").VirtualKey }));
        Check("personal crafting key passes through", !Input(e with { VirtualKey = 0x56 }));
        Check("text entry keeps E", !Input(e with { TextInput = true }));
        Check("E owns reachable next survivor", Input(e) && mod.pressedTarget == smith.Id);
        Check("held E repeat causes no switch", Input(e with { Owned = true, Repeat = true }) && !mod.queued);
        Input(e with { Down = false, Owned = true, Ended = KeyOwnEnd.Focus });
        Check("focus loss discards held navigation", !mod.queued && mod.pressedCode == 0);
        var click = e with { VirtualKey = 1, Position = new Vector2(125, 15) };
        Check("native grid retains pointer", !Input(click with { Position = new Vector2(125, 150) }));
        Check("tab owns pointer down", Input(click) && mod.pressedTarget == smith.Id);
        Input(click with { Position = new Vector2(125, 150), Owned = true, Down = false });
        Check("drag off tab cancels selection", !mod.queued && mod.pressedCode == 0);
        mod.phase = Phase.Authorizing;
        Check("busy Warehouse owns E without queuing", Input(e) && mod.pressedCode == 0);
        mod.phase = Phase.Active;
        mod.layoutTime = 0;
        Check("stalled header still shields the grid", Input(click) && mod.pressedCode == 0);
        mod.layoutTime = Stopwatch.GetTimestamp();
        Input(click);
        Input(click with { Owned = true, Leaked = true, Down = false });
        Check("leaked pointer retires ownership without switching", mod.closing && !mod.queued);
        mod.closing = false;
        Check("Escape retires Warehouse and passes native Back", !Input(e with { VirtualKey = 27 }) && mod.closing);
        var gate = new Presentation();
        gate.Sample(1, false, false, false, false);
        gate.Sample(2, false, false, false, false);
        Check("switch accepts owned workshop", gate.Ready(native, false, false, carpenter.Workshop));
        Check("switch refuses other workshop", !gate.Ready(native, false, false, smith.Workshop));
        Check("ordinary HUD cannot impersonate owned NPC", !gate.Ready(native with { Hud = HudScreen.InGame }, false, false, carpenter.Workshop));
        Check("missing crafting model drops ownership", !Presentation.MatchesWorkshop(native with { Crafting = null }, carpenter.Workshop));
    }
}
