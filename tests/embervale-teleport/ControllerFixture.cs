// In-memory adapter for the public input, projection and drawing calls used by
// ControllerAim. Native XInput interception and native rendering require gameplay.
using System.Numerics;

namespace Kiln;

internal record struct MapScreen(int Generation) { public bool IsNone => Generation == 0; }
internal record struct WorldPosition(double X, double Y, double Z);
internal enum MapButton { Left }
[Flags] internal enum KeyMods { None = 0, PadLB = 8, PadRB = 16, PadLT = 32, PadRT = 64 }
internal record struct KeyChord(uint VirtualKey, KeyMods Mods)
{
    public bool IsPad => VirtualKey >= 0x200;
    public static KeyChord Parse(string name) => name == "Pad:B" ? new(0x20d, 0) : new(0x207, 0);
    public static bool TryParse(string name, out KeyChord chord)
    {
        chord = name == "Pad:LB+LS" ? new(0x206, KeyMods.PadLB) : Parse(name);
        return name is "Pad:RS" or "Pad:LB+LS";
    }
}
internal record MapRect(float X, float Y, float Right, float Bottom);
internal class MapView
{
    public MapScreen Screen { get; init; } = new(1);
    public long AgeMilliseconds { get; init; }
    public bool HasVisibleFrame { get; init; } = true;
    public MapRect Visible { get; init; } = new(20, 100, 1020, 500);
    public Vector2 ClientSize => new(800, 600);
    public bool TryScreenToWorld(Vector2 pixel, out WorldPosition p) { p = new(pixel.X * 2, 0, pixel.Y * 2); return true; }
    public Vector2 WorldToScreen(WorldPosition p) => new((float)p.X / 2, (float)p.Z / 2);
}
internal record MapClick(MapButton Button, KeyMods Mods, Vector2 Pixel, WorldPosition Position, object? Marker, MapView View);
internal static class Map
{
    public static bool IsOpen = true;
    public static MapView? View = new();
    public static (bool Closing, MapScreen Handle) State = (false, new(1));
}
internal static class Client
{
    public static bool InGame = true;
    public static uint ClientWorldSession = 1;
    public static void Post(Action callback) => callback();
}
internal static class MapMenu { public static bool IsOpen = false; }
internal static class Capabilities { public static bool Is(string _) => true; }
internal enum UiLayer { Foreground }
internal enum Color { White }
internal class UiDraw
{
    public bool Capturing;
    public void DrawRect(UiLayer layer, float x, float y, float right, float bottom, Color color, float radius, float thickness) { }
    public void DrawText(UiLayer layer, float x, float y, string text, Color color) { }
}
internal static class Ui
{
    public static event Action<UiDraw>? Frame;
    public static void Render(bool captured = false) => Frame?.Invoke(new() { Capturing = captured });
    internal static class Screens { public static readonly Screen Current = new(); }
    internal class Screen { public bool PopupOpen = false; }
}
internal class Logger { public void Info(string _) { } }
[Flags] internal enum KeyListenFlags { Pad = 2, Own = 4 }
internal enum KeyOwnEnd { None, World }
internal record struct KeyPress(uint VirtualKey, KeyMods Mods = 0, bool Down = true, bool Owned = false,
    bool Repeat = false, bool Leaked = false, bool Captured = false, bool TextInput = false, int Controller = 0,
    KeyOwnEnd Ended = KeyOwnEnd.None) { public bool IsPad => VirtualKey >= 0x200; }
internal static class KeyInput
{
    public static Func<KeyPress, bool>? Handler;
    public static KeyListener Listen(Func<KeyPress, bool> handler, KeyListenFlags flags)
    {
        Handler = handler;
        return new();
    }
}
internal class KeyListener : IDisposable
{
    public bool Ok => true;
    public bool Own => true;
    public bool Pad => true;
    public bool Owns(uint key, int pad) => PadInput.Owner;
    public void Dispose() => KeyInput.Handler = null;
}
[Flags] internal enum PadButtons { B = 8192, LB = 256, RB = 512, LT = 65536, RT = 131072, RS = 128, LS = 64 }
internal record struct PadState(bool Connected, PadButtons Buttons, ulong PolledAtMs)
{
    public bool IsDown(PadButtons buttons) => (Buttons & buttons) == buttons;
}
internal static class PadInput
{
    public const int Controllers = 4;
    public static bool Owner = true;
    public static PadState State;
    public static PadState Read(int index) => index == 0 ? State : default;
}
