using Coverage = Bisdat.SurvivorWarehouse.Coverage;
using Kiln.TestKit;
using Bisdat.SurvivorWarehouse;
using Kiln;

if (args.Length > 0) PackageChecks.VerifyNavigation(args.Single());

void Expect<T>(string name, T expected, T actual)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
        throw new Exception($"{name}: expected {expected}, got {actual}");
    Console.WriteLine($"PASS {name}");
}

var missingMenu = new EntityScreenOpenResult(new EntityId(42), EntityScreenKind.NpcCrafting,
    EntityScreenRefusal.NoCraftingMenu, "workshop menu missing");
Expect("missing menu is a native refusal", false, missingMenu.Opened);
Expect("missing menu message", "The game did not draw the survivor’s crafting menu. Kiln restored the HUD.",
    Presentation.DescribeOpen(missingMenu));

WarehouseMod.CheckHeader();

var handoff = new Presentation();
var hud = GameScreen.None with { State = GameUiState.Play, Hud = HudScreen.InGame };
var native = hud with { Hud = HudScreen.NpcCrafting };
var pause = hud with { Hud = HudScreen.SystemMenu };
ulong frame = 0;
foreach (var (open, capture, menu, held) in new[] { (true,false,false,false), (false,true,false,false),
    (false,false,true,false), (false,false,false,true) })
{
    handoff.Sample(++frame, open, capture, menu, held);
    Expect("blocked overlay sample", false, handoff.Ready(hud, false, false));
    handoff.Sample(++frame, false, false, false, false);
    handoff.Sample(frame, false, false, false, false);
    Expect("same render frame cannot release twice", false, handoff.Ready(hud, false, false));
    handoff.Sample(++frame, false, false, false, false);
    Expect("two released frames allow play HUD", true, handoff.Ready(hud, false, false));
}
Expect("refuse Collector pause origin", false, handoff.Ready(pause, false, false));
Expect("native popup blocks submission", false, handoff.Ready(hud with { PopupOpen = true }, false, false));
Expect("selector reopened at submission", false, handoff.Ready(hud, true, false));
Expect("shell reopened at submission", false, handoff.Ready(hud, false, true));
Expect("fresh attempt requires fresh evidence", false, new Presentation().Ready(hud, false, false));
Expect("hotkey during preflight", false, Presentation.AllowsSelector(hud, true));
Expect("native HUD with missing recipe model suppresses selector", false, Presentation.AllowsSelector(native, false));
Expect("world exit suppresses selector", false, Presentation.AllowsSelector(GameScreen.None, false));
Expect("explicit recovery after native exit", true, Presentation.AllowsSelector(hud, false));

var rows = new (int Requests, int Cancelled, int Success, int Failed, bool Blocked, bool Pre, bool Post, string Expected)[]
{
    (0,0,0,0,false,true,true,"absent-events"),
    (0,0,0,0,true,true,true,"ui-blocked (tester observation), absent-events"),
    (1,0,0,0,false,true,true,"request-without-authoritative-result"),
    (1,1,0,0,true,true,true,"request-cancelled-by-other-handler"),
    (1,0,0,1,true,true,true,"server-rejection"),
    (1,0,1,0,false,true,true,"successful-craft"),
    (2,0,1,1,false,true,true,"mixed-authoritative-results"),
    (0,0,0,0,false,false,true,"event-coverage-incomplete"),
    (0,0,0,0,true,true,false,"ui-blocked (tester observation), event-coverage-incomplete"),
    (0,0,0,1,false,false,true,"server-rejection"),
    (0,0,1,0,true,false,true,"successful-craft"),
};
foreach (var r in rows)
{
    var evidence = new Evidence { Requests = r.Requests, Cancelled = r.Cancelled, Successes = r.Success, Failures = r.Failed };
    Expect(r.Expected, r.Expected, evidence.Outcome(r.Blocked, r.Pre, r.Post));
}
foreach (var op in Enum.GetValues<Operation>())
{
    var notice = new Notice(op, "6-run", uint.MaxValue, 0, "no-server-entity", 12);
    var writer = new NetWriter();
    notice.Encode(writer);
    var reader = new NetReader(writer.WrittenSpan);
    Expect($"wire {op}", notice, Notice.Decode(ref reader));
}
var ask = new OpenAsk("1-explicit", uint.MaxValue);
var buffer = new NetWriter();
ask.Encode(buffer);
var packet = new NetReader(buffer.WrittenSpan);
Expect("wire OpenAsk", ask, OpenAsk.Decode(ref packet));

foreach (var (name, roster, eventStation, before, now, template, expected) in new
    (string, uint?, uint, uint?, uint?, bool, string)[] {
    ("matching generation", 20, 20, 0, 0, true, "match"),
    ("unloaded survivor", 0, 20, 1, null, false, "missing-server-entity"),
    ("missing roster", null, 20, 1, 1, true, "missing-server-entity"),
    ("different station", 20, 22, 1, 1, true, "different-station"),
    ("new roster entity", 22, 20, 1, 1, true, "entity-replaced"),
    ("reused station id", 20, 20, 1, 2, true, "entity-replaced"),
    ("missing initial generation", 20, 20, null, 2, true, "generation-unverified"),
    ("unreadable live entity", 20, 20, 1, null, true, "generation-unverified"),
    ("different template", 20, 20, 1, 1, false, "template-unconfirmed") })
{
    Expect(name, expected, Evidence.Identity(20, roster, eventStation, before, now, template));
}

var station = new Evidence();
Expect("foreign station excluded", false, station.Accept("different-station"));
Expect("foreign station outcome", "different-station-events, selected-station-unconfirmed", station.Outcome(false, true, true));
Expect("replacement excluded", false, station.Accept("entity-replaced"));
Expect("replacement outcome", "selected-identity-unconfirmed", station.Outcome(false, true, true));
var key = new CraftKey(1, 2, 3, 4);
station.Request(key, 2, false);
foreach (var mismatch in new[] {key with { Operator = 9 }, key with { Station = 9 },
    key with { Recipe = 9 }, key with { Step = 9 }})
    Expect($"unpaired {mismatch}", "without-observed-matching-request", station.Result(mismatch, false));
Expect("unpaired results authoritative", 4, station.Failures);
Expect("first unit", "same-step-request", station.Result(key, true));
Expect("second unit", "same-step-request", station.Result(key, true));
Expect("extra unit", "without-observed-matching-request", station.Result(key, true));
station.Request(key, 1, true);
Expect("cancelled request provides no matching unit", "without-observed-matching-request", station.Result(key, false));

var ready = new Readiness(true, true, true, true, true, true, true);
foreach (var (name, start, during, end, step, expected) in new[] {
    ("all observed", ready, ready, ready, 11UL, true),
    ("late observer", ready with { PreObserver = false }, ready, ready, 11UL, false),
    ("lost capability", ready, ready with { PostCapability = false }, ready, 11UL, false),
    ("unknown status", ready, ready with { Running = null }, ready, 11UL, false),
    ("end hook lost", ready, ready, ready with { CraftHook = false }, 11UL, false),
    ("missed server step", ready, ready, ready, 12UL, false) })
{
    var coverage = new Coverage(start, 10);
    coverage.Sample(step, during);
    Expect(name, expected, coverage.Through(step, end));
}
Expect("no observed step", false, new Coverage(ready, 10).Through(10, ready));

var retiredTask = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
CancellationToken retiredToken = default;
var retired = new PendingScreen<int>(token => { retiredToken = token; return retiredTask.Task; });
Expect("pending screen", false, retired.Completed);
retired.Dispose();
Expect("retirement cancelled owned token", true, retiredToken.IsCancellationRequested);
var nextTask = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
using var next = new PendingScreen<int>(_ => nextTask.Task);
retiredTask.SetException(new InvalidOperationException("late native failure"));
Expect("late completion leaves replacement pending", false, next.Completed);
nextTask.SetResult(42);
Expect("replacement completed", true, next.Completed);
Expect("replacement result", 42, next.Result());

var token = Guid.NewGuid().ToString("N");
var rosterAsk = new MenuAsk(MenuAction.List, token);
var rosterRow = new Notice(Operation.Row, token, 17, 21, "Östlicher Hof", Detail: "Smith", NameTag: 51, Workshop: 92);
var rosterWire = new NetWriter();
rosterRow.Encode(rosterWire);
var rosterReader = new NetReader(rosterWire.WrittenSpan);
Expect("roster preserves locale tag, UTF-8 base and hidden identities", rosterRow, Notice.Decode(ref rosterReader));
foreach (var action in Enum.GetValues<MenuAction>())
{
    var control = new MenuAsk(action, token, 17);
    var wire = new NetWriter();
    control.Encode(wire);
    var reader = new NetReader(wire.WrittenSpan);
    Expect($"wire control {action}", control, MenuAsk.Decode(ref reader));
}
Expect("current roster row", true, rosterAsk.Accepts(rosterRow));
Expect("previous roster ignored", false, rosterAsk.Accepts(rosterRow with { Run = "old" }));
var select = new MenuAsk(MenuAction.Select, token, 17);
var begin = new Notice(Operation.Begin, token, 17, 21, "selected");
Expect("explicit selection acknowledged", true, select.Accepts(begin));
Expect("other survivor ignored", false, select.Accepts(begin with { Survivor = 18 }));
Expect("unsolicited or stale start ignored", false, select.Accepts(begin with { Run = "stale" }));
Expect("roster cannot trigger native open", false, rosterAsk.Accepts(begin));
Expect("finish cannot replay selection", false, new MenuAsk(MenuAction.Finish, token).Accepts(begin));
Expect("human success takes precedence over disabled report", "The server confirmed the craft.",
    new Evidence { Successes = 1 }.Summary(true, false));
Expect("human rejection", "The server rejected the craft.", new Evidence { Failures = 1 }.Summary(false, true));
Expect("incomplete coverage visible", "Observation was incomplete. The craft outcome is unknown.", new Evidence().Summary(false, false));
Expect("absence has scoped wording", "No craft event was observed for this survivor.", new Evidence().Summary(false, true));
Expect("reported disabled remains explicit", "You reported Craft was disabled. No craft event was observed.", new Evidence().Summary(true, true));

var home = Guid.NewGuid();
foreach (var line in File.ReadLines(Path.Combine(AppContext.BaseDirectory, "dev3-assistants.tsv")).Skip(1))
{
    var f = line.Split('\t');
    Expect($"exclude gameplay row {f[1]} ({f[0]})", false, PrimarySurvivor.Eligible(bool.Parse(f[5]),
        bool.Parse(f[6]) ? home : null, Convert.ToUInt32(f[3], 16), bool.Parse(f[4]), f[2]));
}
foreach (var (label, rescued, assigned, workshop, assistant, template, eligible) in new
    (string, bool, Guid?, uint, bool, string, bool)[] {
    ("assigned primary", true, home, 1, false, "NPC_Workshop_Blacksmith01", true),
    ("Barber has a workshop", true, home, 3, false, "NPC_Workshop_Barber01", false),
    ("townsfolk with no workshop", true, home, 0, false, "Townsfolk_Male_villager_01_GuntherGaleforth", false),
    ("locked primary", false, home, 1, false, "NPC_Workshop_Blacksmith01", false),
    ("unknown assignment", true, null, 1, false, "NPC_Workshop_Blacksmith01", false),
    ("empty assignment", true, Guid.Empty, 1, false, "NPC_Workshop_Blacksmith01", false),
    ("assignment lost after listing", true, null, 1, false, "NPC_Workshop_Bard01", false) })
    Expect(label, eligible, PrimarySurvivor.Eligible(rescued, assigned, workshop, assistant, template));

foreach (var side in new[] { HarnessSide.HostingClient, HarnessSide.JoinedClient })
{
    using var kit = new KilnHarness(new KilnHarnessOptions { Side = side });
    var warehouse = kit.Load<WarehouseMod>(new ModManifest("survivor-warehouse"));
    var mod = kit.Load<ProbeTestMod>(new ModManifest("scw-context-test"));
    kit.Step();
    Expect($"{side} Warehouse loads with real mod registrations", true, warehouse.Instance != null);
    kit.OnMainThread(() => warehouse.Instance!.GetType().GetMethod("CheckPreference")!.Invoke(warehouse.Instance, null));
    foreach (var expected in new[] {
        "operation=OpenEntityScreenSession survivor=0000000c entity=101 refusal=NotOffered messageState=present reason=  Hunter: no offer;  two spaces.",
        "operation=SwitchTo survivor=0000000c entity=101 refusal=Replaced messageState=empty reason=Replaced",
        "operation=OpenEntityScreenSession survivor=0000000c entity=101 refusal=None messageState=empty reason=<missing>"
    })
        Expect($"{side} diagnostic {expected}", true, kit.HasLog(expected, "survivor-warehouse"));
    Console.WriteLine($"PASS {side} preference on success, refusal, close and superseded completion");
    if (side == HarnessSide.HostingClient)
    {
        bool refused = false;
        kit.OnMainThread(() =>
        {
            try { WorldConcurrent.Open(new EntityId(99), WorldKind.Client); }
            catch (InvalidOperationException ex) { refused = ex.Message.Contains("inside a Kiln task or on the tick"); }
        });
        Expect("hosting main thread reproduces dev.3 failure", true, refused);
    }
    foreach (var op in new[] {Operation.Row, Operation.Begin, Operation.Inspect, Operation.Open})
    {
        KilnTask<ClientSnapshot>? read = null;
        kit.OnMainThread(() => read = ClientSnapshot.Dispatch(mod.Context.Tasks, new(op, "run", 7, 99, "")));
        kit.Tasks.Settle();
        Expect($"{side} {op} dispatched read", KilnTaskState.Completed, read!.State);
        Expect($"{side} {op} missing TestKit client world", "Client availability unknown", read.Result.Availability);
    }
}

foreach (var (refusal, expected) in new (string?, string)[] {
    (null, "Available on client"), ("no-client-entity", "Unloaded on client"),
    ("no-server-entity", "No server entity"), ("client-identity-mismatch", "Client availability unknown"),
    ("client-read-unavailable", "Client availability unknown") })
    Expect($"client presentation {refusal ?? "match"}", expected, new ClientSnapshot("", "", refusal).Availability);

public sealed class ProbeTestMod : Mod { public override void OnLoad() { } }
