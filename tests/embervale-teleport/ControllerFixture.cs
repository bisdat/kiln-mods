// In-memory adapter for the public input, projection and drawing calls used by
// ControllerAim. Native XInput interception and native rendering require gameplay.
using System.Numerics;

namespace Kiln;

internal record struct MapScreen(int Generation) { public bool IsNone => Generation == 0; }
internal enum HudScreen { InGame, Map, InGameMenu, Backpack, Invalid }
internal enum MapScreenKind { Standalone, MenuTab }
internal enum MapMenuTab { Map, Inventory }
internal record MapState(bool IsOpen, bool Closing, MapScreen Handle, MapScreenKind Screen, MapMenuTab Tab);
internal record struct EntityId(uint Value);
internal enum ProtectedTeleportOutcome { Landed, Recovered, Refused, NotMoved, TimedOut, Died, PlayerLeft, Interrupted, Canceled, WorldStopped }
internal record ProtectedTeleportResult(ProtectedTeleportOutcome Outcome, EntityId Player, WorldPosition Position,
    WorldPosition Target, string Reason, TimeSpan Elapsed, bool ClientConfirmed);
internal record struct WorldPosition(double X, double Y, double Z);
internal enum MapButton { Left }
[Flags] internal enum KeyMods { None = 0, Shift=1, Ctrl=2, Alt=4, PadLB = 8, PadRB = 16, PadLT = 32, PadRT = 64 }
internal record struct KeyChord(uint VirtualKey, KeyMods Mods)
{
    public bool IsPad => VirtualKey >= 0x200;
    public static KeyChord Parse(string name) => name switch
    {
        "Pad:B" => new(0x20d,0), "Pad:RS" => new(0x207,0), "Pad:LS" => new(0x206,0),
        "Pad:LT" => new(0x210,0), "Pad:RT" => new(0x211,0),
        "Pad:LB+LS" => new(0x206,KeyMods.PadLB), "None" => default,
        _ => throw new ArgumentException(name)
    };
}
internal sealed class KeyBinding : IDisposable
{
    public KeyChord KeyboardKey { get; set; }
    public KeyChord PadKey { get; set; }
    public KeyChord Key => KeyboardKey == default ? PadKey : KeyboardKey;
    public bool Consume { get; set; }
    public void Dispose() => KeyBindings.Row = null;
}
internal static class KeyBindings
{
    internal static KeyBinding? Row;
    // Model the profile's saved keys independently of the loaded mod and its settings.
    internal static readonly Dictionary<string, KeyChord> Profile = new();
    public static KeyBinding Register(string id,string binding,Action? action,string label,string category)
    {
        if (Row is not null || action is not null) throw new Exception("duplicate activation handler");
        return Row = new() { PadKey = Profile.GetValueOrDefault(id, KeyChord.Parse(binding)) };
    }
    public static bool Rebind(string id,string binding)
    {
        Row!.PadKey = Profile[id] = KeyChord.Parse(binding);
        return true;
    }
}
internal enum UiInputDevice { KeyboardMouse, Gamepad }
internal static class UiWidgets { public static (bool Live, UiInputDevice Device) Input = (true,UiInputDevice.Gamepad); }
internal record MapRect(float X, float Y, float Right, float Bottom)
{
    public bool Contains(Vector2 p) => p.X >= X && p.X < Right && p.Y >= Y && p.Y < Bottom;
}
internal class MapView
{
    public double Zoom => 1;
    public double MetresPerPixel => 2;
    public double WorldWidth => 10240;
    public double WorldDepth => 10240;
    public MapRect WorldRect => Visible;
    public MapGameMarker? GameMarker => null;
    public double MetresToPixels(double m) => m / MetresPerPixel;
    public MapScreen Screen { get; init; } = new(1);
    public long AgeMilliseconds { get; init; }
    public bool HasVisibleFrame { get; init; } = true;
    public MapRect Visible { get; init; } = new(20, 100, 1020, 500);
    public Vector2 ClientSize => new(800, 600);
    public bool TryScreenToWorld(Vector2 pixel, out WorldPosition p) { p = new(pixel.X * 2, 0, pixel.Y * 2); return true; }
    public Vector2 WorldToScreen(WorldPosition p) => new((float)p.X / 2, (float)p.Z / 2);
}
internal record MapClick(MapButton Button, KeyMods Mods, Vector2 Pixel, WorldPosition Position, object? Marker, MapView View)
{
    public bool ReachedGame => true;
    public bool OnGround => true;
    public bool OpenedMenu => false;
    public double? Height => null;
}
internal record MapGameMarker(uint MarkerId,WorldPosition Position,double? Height);
internal static class Map
{
    public static bool Available => true;
    public static bool GameMarkersAvailable => true;
    public static int CloseCalls;
    public static Task<bool> Close(MapScreen screen)
    {
        CloseCalls++;
        return Task.FromResult(true);
    }
    public static event Action<MapClick>? Clicked;
    public static void Click(MapClick click) => Clicked?.Invoke(click);
    public static bool IsOpen = true;
    public static MapView? View = new();
    private static MapScreen _screen = new(1);
    public static MapScreenKind Route = MapScreenKind.Standalone;
    public static MapMenuTab Tab = MapMenuTab.Map;
    public static MapState State => new(IsOpen, false, _screen, Route, Tab);
    internal static void Screen(int generation) => _screen = new(generation);
}
internal static class Client
{
    public static bool IsHosting => true;
    internal delegate void Step(in TickInfo tick);
    public static event Step? Tick;
    public static void Advance() => Tick?.Invoke(default);
    public static bool InGame = true;
    public static uint ClientWorldSession = 1;
    public static void Post(Action callback) => callback();
}
internal static class MapMenu
{
    public static bool IsOpen = false;
    public static int Entries;
    public static MapMenuRegistration Add(MapMenuEntry entry) { Entries++; return new(); }
}
internal static class Capabilities { public static bool Is(string _) => true; public static string Why(string key) => key; }
internal enum UiLayer { Foreground }
internal enum Color { White }
internal class UiDraw
{
    public static KeyMods PhysicalMods = KeyMods.Shift;
    public KeyMods HeldMods => PhysicalMods;
    public bool ButtonHeld(UiMouseButton button = UiMouseButton.Left) => button == UiMouseButton.Left;
    public bool Capturing;
    public static int Squares;
    public static string? Text;
    public void DrawRect(UiLayer layer, float x, float y, float right, float bottom, Color color, float radius, float thickness) => Squares++;
    public void DrawText(UiLayer layer, float x, float y, string text, Color color) => Text = text;
}
internal static class Ui
{
    public static bool Available => true;
    public static event Action<UiDraw>? Frame;
    public static void Render(bool captured = false) { UiDraw.Text = null; UiDraw.Squares = 0; Frame?.Invoke(new() { Capturing = captured }); }
    internal static class Screens { public static readonly Screen Current = new(); }
    internal class Screen { public bool PopupOpen = false; public HudScreen Hud = HudScreen.Map; public bool InGame = true; public ScreenKind Kind => Hud == HudScreen.Map ? ScreenKind.Map : ScreenKind.Other; }
}
internal class Logger { public void Info(string _) { } public void Warn(string _) {} public void Error(Exception error,string text) {} }
[Flags] internal enum KeyListenFlags { None=0, Pad = 2, Own = 4, Pointer=8 }
internal enum KeyOwnEnd { None, World }
internal record struct KeyPress(uint VirtualKey, KeyMods Mods = 0, bool Down = true, bool Owned = false,
    bool Repeat = false, bool Leaked = false, bool Captured = false, bool TextInput = false, int Controller = 0,
    KeyOwnEnd Ended = KeyOwnEnd.None) { public bool IsPad => VirtualKey >= 0x200; public bool IsPointer => VirtualKey is 1 or 2; public Vector2? Position => new Vector2(50,150); }
internal static class KeyInput
{
    public static Func<KeyPress,bool>? Pointer;
    public static Func<KeyPress, bool>? Handler;
    public static KeyListener Listen(Func<KeyPress, bool> handler, KeyListenFlags flags)
    {
        if (!flags.HasFlag(KeyListenFlags.Pad))
        {
            if (flags.HasFlag(KeyListenFlags.Pointer)) Pointer = handler;
            return new();
        }
        if (Handler is not null) throw new Exception("duplicate owning listener");
        Handler = handler;
        return new();
    }
}
internal class KeyListener : IDisposable
{
    public bool Pointer => true;
    public string? Reason => null;
    public void Disown() => PadInput.Owner = false;
    public bool Ok => true;
    public bool Own => true;
    public bool Pad => true;
    public bool Owns(uint key, int pad) => PadInput.Owner;
    public void Dispose() => KeyInput.Handler = null;
}
[Flags] internal enum PadButtons { B = 8192, LB = 256, RB = 512, LT = 65536, RT = 131072, RS = 128, LS = 64 }
internal record struct PadState(bool Connected, PadButtons Buttons, ulong PolledAtMs)
{
    public ulong Polls { get; init; }
    public PadButtons Owned => PadInput.Owner ? Buttons : 0;
    public PadButtons Hidden => Owned;
    public bool IsDown(PadButtons buttons) => (Buttons & buttons) == buttons;
}
internal static class PadInput
{
    public const int Controllers = 4;
    public static bool Owner = true;
    public static int Index;
    public static PadState State;
    public static PadState Read(int index) => index == Index ? State : default;
}

internal enum UiMouseButton { Left, Right }
internal enum ScreenKind { Map, Other }
internal record struct TickInfo;
internal enum ToastKind { Success,Warning }
internal enum HudAnchor { TopCenter }
internal class HudLine : IDisposable { public void Dispose() { } }
internal static class Hud
{
    public static Func<string>? Status;
    public static HudLine Show(string id, Func<string> text, HudAnchor anchor) { Status = text; return new(); }
    public static void Toast(string text, ToastKind kind) { }
}
internal enum MapScope { Ground }
internal record MapMenuEntry(string Label,Action<MapClick> Select) { public MapScope Scope {get;init;} }
internal class MapMenuRegistration : IDisposable
{
    public bool Ok => true;
    public string? Reason => null;
    public void Dispose() => MapMenu.Entries--;
}
internal record MapTrigger(KeyMods Mods) { public static MapTrigger RightClickWith(KeyMods mods) => new(mods); }
internal class MapGameMenuBinding : IDisposable
{
    public bool Ok => true;
    public string? Reason => null;
    public void Dispose() => MapGameMenu.Bindings--;
}
internal static class MapGameMenu
{
    public static int Bindings;
    public static MapGameMenuBinding Rebind(MapTrigger trigger) { Bindings++; return new(); }
}
internal static class Network { public static bool ServerHasKiln => true; }
internal record MapActionResult(bool Ok, string? Reason, string? Message)
{
    public int Status => 0;
    public static MapActionResult Done(string message) => new(true,null,message);
    public static MapActionResult Refuse(string reason) => new(false,reason,null);
    public static MapActionResult Fail(string reason) => new(false,reason,null);
}
internal static class MapActions
{
    public static int Calls;
    public static string LastId = "";
    public static MapActionResult Reply = MapActionResult.Done("arrived");
    public static Task<MapActionResult> Run(string id,MapClick target,string argument)
    {
        Calls++;
        LastId = EmbervaleTeleport.TravelRequest.Parse(id, argument)!.Id.ToString("N");
        return Task.FromResult(Reply);
    }
}
internal class ModConfig<T> where T:new()
{
    public T Value {get; private set;} = new();
    public void Reload(string json) => Value = System.Text.Json.JsonSerializer.Deserialize<T>(json,
        new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
    // Kiln rejects ConfigFile.Set on a client tick, as seen in the gameplay report.
    public void Set(string key,object value) => throw new InvalidOperationException("This must run on the tick thread");
}
internal class ClientPositionTrace : IDisposable
{
    public static ClientPositionTrace Start(Logger log,uint session,string id) => new();
    public bool Observe(uint session,long now) => true;
    public void ReplyReceived(string id,long now) { }
    public void Dispose() { }
}
