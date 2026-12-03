using Kiln;
using System.Numerics;

namespace EmbervaleTeleport;

internal sealed class ControllerAim : IDisposable
{
    private const string BindingId = "embervale-teleport.controller";
    private const int FreshMs = 250;
    private readonly object _gate = new();
    private readonly HoldCountdown<MapClick> _hold = new();
    private readonly KeyBinding _binding;
    private KeyChord _chord;
    private PadButtons _buttons;
    private readonly bool _allowUnclipped;
    private readonly Logger _log;
    private readonly Func<long> _clock;
    private readonly KeyListener _listener;
    private readonly PadButtons[] _lastButtons = new PadButtons[PadInput.Controllers];
    private MapClick? _shown;
    private long _shownAt;
    private MapScreen _observedScreen;
    private int _controller;
    private WorldPosition _captured;
    private MapScreen _screen;
    private uint _session;
    private ulong _lastPoll;
    private long _lastAdvance;
    private bool _confirmedOwnership;
    private string _id = "";
    private bool _disposed;
    private static readonly uint CancelButton = KeyChord.Parse("Pad:B").VirtualKey;

    internal ControllerAim(string binding, bool allowUnclipped, Logger log, Func<long>? clock = null)
    {
        _clock = clock ?? (() => Environment.TickCount64);
        _log = log;
        _allowUnclipped = allowUnclipped;
        _binding = KeyBindings.Register(BindingId, ConfigChord(binding), null, "Hold to teleport on the map", "Embervale Teleport");
        // The Keys page edits the chord. Only our map-scoped owning listener handles input.
        _binding.Consume = false;
        ReadBinding();
        _listener = KeyInput.Listen(Input, KeyListenFlags.Pad | KeyListenFlags.Own);
        if (_listener.Ok && _listener.Pad && _listener.Own) Ui.Frame += Draw;
        log.Info($"Teleport controller binding={_chord}, owned pad listener={_listener.Ok && _listener.Pad && _listener.Own}, reason={_listener.Reason}.");
    }

    internal string ConfigValue => _binding.Key is { IsPad: true } key && key.VirtualKey != CancelButton ? key.ToString() : "Off";

    private static string ConfigChord(string? value)
    {
        var name = value?.Trim() ?? "";
        if (!name.StartsWith("Pad:", StringComparison.OrdinalIgnoreCase)) name = "Pad:" + name;
        return KeyChord.TryParse(name, out var chord) && chord.IsPad && chord.VirtualKey != CancelButton
            ? chord.ToString() : "None";
    }

    internal void ChangeConfig(string binding)
    {
        lock (_gate)
        {
            if (_disposed) return;
            KeyBindings.Rebind(BindingId, ConfigChord(binding));
            ReadBinding();
        }
    }

    private void ReadBinding()
    {
        var next = _binding.Key;
        if (next == _chord) return;
        if (_chord.IsPad)
        {
            Cancel("binding changed");
            _listener?.Disown(); // Orphan any owned press until its physical release.
        }
        _chord = next;
        _buttons = 0;
        if (!next.IsPad || next.VirtualKey == CancelButton) return;
        _buttons = (PadButtons)(1u << (int)(next.VirtualKey - 0x200));
        foreach (var (mod, button) in new[] { (KeyMods.PadLB, PadButtons.LB), (KeyMods.PadRB, PadButtons.RB),
            (KeyMods.PadLT, PadButtons.LT), (KeyMods.PadRT, PadButtons.RT) })
            if (next.Mods.HasFlag(mod)) _buttons |= button;
        _log.Info($"Teleport controller binding changed to {next}.");
    }

    private static bool MapReady() => Client.InGame && Map.State is { IsOpen: true, Closing: false } && !MapMenu.IsOpen &&
        !Ui.Screens.Current.PopupOpen && Capabilities.Is("map.actions");

    private void Draw(UiDraw draw)
    {
        lock (_gate)
        {
            if (_disposed) return;
            ReadBinding();
            if (draw.Capturing || !MapReady())
            {
                _shown = null;
                _observedScreen = default;
                Cancel("map closed, popup or input capture");
                return;
            }
            if (_buttons == 0 || Map.View is not { } view || view.Screen.IsNone ||
                view.AgeMilliseconds > FreshMs || !view.HasVisibleFrame && !_allowUnclipped) return;
            var r = view.Visible;
            var pixel = new Vector2((Math.Max(0, r.X) + Math.Min(view.ClientSize.X, r.Right)) / 2,
                (Math.Max(0, r.Y) + Math.Min(view.ClientSize.Y, r.Bottom)) / 2);
            if (!view.TryScreenToWorld(pixel, out var position) || !Preflight.InMap(position.X, position.Z)) return;
            _shown = new(MapButton.Left, KeyMods.None, pixel, position, null, view);
            _shownAt = _clock();
            // Observe physical edges independently of callback delivery, for diagnosis only.
            var primary = (PadButtons)(1u << (int)(_chord.VirtualKey - 0x200));
            for (var i = 0; i < _lastButtons.Length; i++)
            {
                var pad = PadInput.Read(i);
                if (view.Screen != _observedScreen && pad.Connected)
                    _log.Info($"Teleport map input screen={view.Screen}, connected pad={i}, polls={pad.Polls}, binding={_chord}, buttons={pad.Buttons}.");
                if (pad.IsDown(primary) && !_lastButtons[i].HasFlag(primary))
                    _log.Info($"Teleport physical press pad={i}, binding={_chord}, buttons={pad.Buttons}, owned={pad.Owned}, hidden={pad.Hidden}, poll={pad.Polls}, holdId={(_hold.Active ? _id : "none")}.");
                _lastButtons[i] = pad.Buttons;
            }
            _observedScreen = view.Screen;
#pragma warning disable KILNX033 // Pinned public widget input-device snapshot.
            var input = UiWidgets.Input;
            if (!_hold.Active && !(input.Live && input.Device == UiInputDevice.Gamepad)) return;
#pragma warning restore KILNX033
            if (_hold.Active) pixel = view.WorldToScreen(_captured);
            draw.DrawRect(UiLayer.Foreground, pixel.X - 3, pixel.Y - 3, pixel.X + 3, pixel.Y + 3, Color.White, 0, 1);
            if (_confirmedOwnership && _hold.Progress(Client.ClientWorldSession, _shownAt) is { } percent)
                draw.DrawText(UiLayer.Foreground, pixel.X + 7, pixel.Y - 8, $"Teleport {percent}% · B cancel", Color.White);
        }
    }

    private bool Input(KeyPress press)
    {
        if (!press.IsPad) return false;
        lock (_gate)
        {
            if (_disposed) return false;
            ReadBinding();
            if (_hold.Active && press.Controller == _controller)
            {
                if (press.VirtualKey == CancelButton && press.Down && !press.Repeat)
                {
                    var onMap = Map.State is { IsOpen: true, Closing: false } map && map.Handle == _screen;
                    Cancel("B pressed");
                    return onMap;
                }
                var pressedBit = (PadButtons)(1u << (int)(press.VirtualKey - 0x200));
                if (press.VirtualKey != _chord.VirtualKey && press.Down && !press.Repeat && (_buttons & pressedBit) != 0)
                    Cancel("held modifier was pressed again");
                if (press.VirtualKey == _chord.VirtualKey && (!press.Down || press.Leaked || press.Ended != KeyOwnEnd.None))
                    Cancel($"activation released or ended ({press.Ended}, leaked={press.Leaked})");
            }
            if (_buttons == 0 || !press.Down || press.Owned || press.Repeat) return false;
            var mapState = Map.State;
            if (!mapState.IsOpen || mapState.Closing) return false;
            var now = _clock();
            var target = _shown;
            if (press.VirtualKey != _chord.VirtualKey || press.Mods != _chord.Mods || press.Captured ||
                press.TextInput || press.Leaked || _hold.Active || target is null || now - _shownAt > FreshMs ||
                target.View.Screen != mapState.Handle || MapMenu.IsOpen || Ui.Screens.Current.PopupOpen)
            {
                Trace($"Teleport pad offer passed: pad={press.Controller}, key={press.VirtualKey}, mods={press.Mods}, binding={_chord}, captured={press.Captured}, text={press.TextInput}, leaked={press.Leaked}, active={_hold.Active}, aim={target?.View.Screen}, age={now-_shownAt}ms.");
                return false;
            }
            var session = Client.ClientWorldSession;
            if (_hold.RecordPress(session, now, target.Pixel) is not { } start) return false;
            _hold.Arm(start);
            if (!_hold.Capture(target, session, now, target.Pixel, null)) return false;
            _controller = press.Controller;
            _lastPoll = PadInput.Read(_controller).Polls; // The triggering poll is still inside its callback.
            _lastAdvance = now;
            _confirmedOwnership = false;
            _id = Guid.NewGuid().ToString("N");
            _session = session;
            _screen = target.View.Screen;
            _captured = target.Position;
            Trace($"Controller hold id={_id}, ownership requested, pad={_controller}, binding={_chord}, previousPoll={_lastPoll}, aim=map centre, pixel={target.Pixel}, selected={target.Position}, screen={_screen}.");
            return true;
        }
    }

    private void Trace(string message) => Client.Post(() => _log.Info(message));

    private void Cancel(string reason)
    {
        if (_hold.Cancel()) Trace($"Controller hold id={_id} cancelled: {reason}.");
    }

    internal (MapClick Target, string Id, int Pad, PadButtons Buttons)? Take(uint session, long now)
    {
        lock (_gate)
        {
            ReadBinding();
            if (!_hold.Active) return null;
            if (!MapReady() || _screen != Map.State.Handle || session != _session)
            {
                Cancel("map, session or input observation expired");
                return null;
            }
            var state = PadInput.Read(_controller);
            var owned = _listener.Owns(_chord.VirtualKey, _controller);
            if (now - _lastAdvance > FreshMs)
            {
                Cancel($"poll/ownership timeout: pad={_controller}, poll={state.Polls}, previous={_lastPoll}, owned={owned}, buttons={state.Buttons}");
                return null;
            }
            if (state.Polls == _lastPoll) return null;
            // A claim and the completed physical sample are separate native
            // reads. Give both time to describe this press. The owned release
            // callback can cancel immediately during the bounded handshake.
            if (!_confirmedOwnership && state.Connected && !state.IsDown(PadButtons.B) &&
                (!owned || !state.IsDown(_buttons))) return null;
            if (!owned || !state.Connected || !state.IsDown(_buttons) || state.IsDown(PadButtons.B))
            {
                Cancel($"pad={_controller}, connected={state.Connected}, owned={owned}, held={state.Buttons}, required={_buttons}, poll={state.Polls}");
                return null;
            }
            if (!_confirmedOwnership) Trace($"Controller hold id={_id}, ownership confirmed, countdown active, pad={_controller}, poll={state.Polls}.");
            _confirmedOwnership = true;
            _lastPoll = state.Polls;
            _lastAdvance = now;
            _hold.ObserveInput(true, true, now);
            if (_hold.Take(session, now) is not { } target) return null;
            Trace($"Controller hold id={_id} completed on client tick, pad={_controller}, submitting captured target.");
            return (target, _id, _controller, _buttons);
        }
    }

    public void Dispose()
    {
        lock (_gate) { _disposed = true; Cancel("unload"); }
        Ui.Frame -= Draw;
        _listener.Dispose();
        _binding.Dispose();
    }
}
