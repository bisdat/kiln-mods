using Kiln;
using System.Numerics;

namespace EmbervaleTeleport;

// The gamepad cursor is private to the game. Draw our own aim point in client
// pixels and retain precisely the projection that the player saw at the press.
internal sealed class ControllerAim : IDisposable
{
    private readonly object _gate = new();
    private readonly HoldCountdown<MapClick> _hold = new();
    private readonly KeyChord _chord;
    private readonly PadButtons _buttons;
    private readonly bool _allowUnclipped;
    private readonly Logger _log;
    private readonly Func<long> _clock;
    private readonly KeyListener? _listener;
    private MapClick? _shown;
    private long _shownAt;
    private int _controller;
    private WorldPosition _captured;
    private long _pressedAt;
    private bool _observedPoll;
    private string _id = "";
    private bool _disposed;
    private static readonly uint CancelButton = KeyChord.Parse("Pad:B").VirtualKey;

    internal ControllerAim(string binding, bool allowUnclipped, Logger log, Func<long>? clock = null)
    {
        _clock = clock ?? (() => Environment.TickCount64);
        _log = log;
        _allowUnclipped = allowUnclipped;
        if (!KeyChord.TryParse(binding, out _chord) || !_chord.IsPad ||
            _chord.VirtualKey is not (0x206 or 0x207)) return;
        _buttons = (PadButtons)(1u << (int)(_chord.VirtualKey - 0x200));
        foreach (var (mod, button) in new[] { (KeyMods.PadLB, PadButtons.LB), (KeyMods.PadRB, PadButtons.RB),
            (KeyMods.PadLT, PadButtons.LT), (KeyMods.PadRT, PadButtons.RT) })
            if (_chord.Mods.HasFlag(mod)) _buttons |= button;
        _listener = KeyInput.Listen(Input, KeyListenFlags.Pad | KeyListenFlags.Own);
        if (_listener.Ok && _listener.Pad && _listener.Own) Ui.Frame += Draw;
        log.Info($"Controller teleport binding={_chord}, owned pad listener={_listener.Ok && _listener.Pad && _listener.Own}.");
    }

    private static bool MapReady() => Client.InGame && Map.IsOpen && !Map.State.Closing && !MapMenu.IsOpen &&
        !Ui.Screens.Current.PopupOpen && Capabilities.Is("map.actions");

    private void Draw(UiDraw draw)
    {
        lock (_gate)
        {
            _shown = null;
            if (_disposed || draw.Capturing || !MapReady() || Map.View is not { } view ||
                view.Screen.IsNone || view.AgeMilliseconds > 250 || !view.HasVisibleFrame && !_allowUnclipped ||
                !Enumerable.Range(0, PadInput.Controllers).Any(i => PadInput.Read(i).Connected)) return;
            var r = view.Visible;
            var pixel = new Vector2((Math.Max(0, r.X) + Math.Min(view.ClientSize.X, r.Right)) / 2,
                (Math.Max(0, r.Y) + Math.Min(view.ClientSize.Y, r.Bottom)) / 2);
            if (!view.TryScreenToWorld(pixel, out var position) || !Preflight.InMap(position.X, position.Z)) return;
            _shown = new(MapButton.Left, KeyMods.None, pixel, position, null, view);
            _shownAt = _clock();
            var progress = _hold.Progress(Client.ClientWorldSession, _shownAt);
            if (_hold.Active) pixel = view.WorldToScreen(_captured);
            draw.DrawRect(UiLayer.Foreground, pixel.X - 3, pixel.Y - 3, pixel.X + 3, pixel.Y + 3, Color.White, 0, 1);
            draw.DrawText(UiLayer.Foreground, pixel.X + 7, pixel.Y - 8,
                progress is { } p ? $"Teleport {p}% · B cancel" : $"Hold {_chord} · Teleport", Color.White);
        }
    }

    private bool Input(KeyPress press)
    {
        if (!press.IsPad) return false;
        lock (_gate)
        {
            if (_disposed) return false;
            if (_hold.Active && press.Controller == _controller)
            {
                if (press.VirtualKey == CancelButton && press.Down && !press.Repeat)
                {
                    Cancel("B pressed");
                    return MapReady();
                }
                if (press.VirtualKey == _chord.VirtualKey && (!press.Down || press.Leaked || press.Ended != KeyOwnEnd.None))
                    Cancel("activation released or ownership ended");
            }
            var now = _clock();
            if (_hold.Active || !press.Down || press.Owned || press.Repeat || press.Leaked || press.Captured || press.TextInput ||
                press.VirtualKey != _chord.VirtualKey || press.Mods != _chord.Mods ||
                _shown is not { } target || now - _shownAt > 250 || !MapReady() ||
                target.View.Screen != Map.State.Handle) return false;
            var session = Client.ClientWorldSession;
            if (_hold.RecordPress(session, now, target.Pixel) is not { } start) return false;
            _hold.Arm(start);
            if (!_hold.Capture(target, session, now, target.Pixel, null)) return false;
            _pressedAt = now;
            _observedPoll = false;
            _id = Guid.NewGuid().ToString("N");
            _controller = press.Controller;
            _screen = target.View.Screen;
            _captured = target.Position;
            var detail = $"Controller hold id={_id}, pad={_controller}, aim=displayed map centre, pixel={target.Pixel}, selected={target.Position}, screen={_screen}.";
            Client.Post(() => _log.Info(detail));
            return true;
        }
    }

    private MapScreen _screen;
    private void Cancel(string reason)
    {
        if (!_hold.Cancel()) return;
        var message = $"Controller hold id={_id} cancelled: {reason}.";
        Client.Post(() => _log.Info(message));
    }

    internal (MapClick Target, string Id, int Pad, PadButtons Buttons)? Take(uint session, long now)
    {
        lock (_gate)
        {
            if (!_hold.Active) return null;
            var state = PadInput.Read(_controller);
            // The press callback runs inside the native poll. Its completed state
            // and ownership may first be visible to the following client tick.
            if (!_observedPoll && (long)state.PolledAtMs <= _pressedAt && now - _pressedAt < 100 &&
                MapReady() && _screen == Map.State.Handle && _hold.IsCurrent(session, now) && _shown is not null)
                return null;
            _observedPoll = true;
            if (!MapReady() || _screen != Map.State.Handle || _shown is null ||
                now - _shownAt > 250 || !_hold.IsCurrent(session, now) || !state.Connected ||
                now - (long)state.PolledAtMs > 250 || !state.IsDown(_buttons) || state.IsDown(PadButtons.B) ||
                !_listener!.Owns(_chord.VirtualKey, _controller))
            {
                Cancel("map, session, poll or held chord changed");
                return null;
            }
            _hold.ObserveInput(true, true, now);
            return _hold.Take(session, now) is { } target ? (target, _id, _controller, _buttons) : null;
        }
    }

    public void Dispose()
    {
        lock (_gate) { _disposed = true; Cancel("unload"); }
        Ui.Frame -= Draw;
        _listener?.Dispose();
    }
}
