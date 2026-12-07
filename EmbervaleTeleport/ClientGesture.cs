using Kiln;

namespace EmbervaleTeleport;

internal sealed class ClientGesture : IDisposable
{
    private const uint Left = 0x01;
    private const uint Right = 0x02;
    private const uint Escape = 0x1b;
    private readonly object _gate = new();
    private readonly HoldCountdown<MapClick> _hold = new();
    private readonly Logger _log;
    private readonly Func<long> _clock;
    private readonly bool _allowUnclipped;
    private readonly ModConfig<EmbervaleTeleportConfig> _config;
    private readonly PendingMapClose<MapScreen> _close = new();
    private readonly KeyListener? _pointer;
    private readonly KeyListener? _keyboard;
    private readonly HudLine? _countdown;
    private KeyMods _modifier;
    private bool _rebind;
    private readonly ControllerAim? _controller;
    private MapGameMenuBinding? _nativeBinding;
    private (string Id, int Pad, PadButtons Buttons)? _padClose;
    private (string Id, MapScreen Screen, int Pad, PadButtons Buttons, long Until)? _deferredClose;
    private string _holdId = "";
    private MapMenuRegistration? _menu;
    private bool _disposed;
    private uint _firstPointerSession;
    private uint _firstClickSession;
    private uint _unsupportedToastSession;
    private uint _pendingSession;
    private string? _pendingId;
    private long _noticeDeadline;
    private ClientPositionTrace? _trace;
    private long _nextMapObservation;
    private (uint Session, bool ScreenMap, bool Open, bool View, bool Clip, bool Clicks, bool Actions, bool Menu)? _lastMap;

    internal ClientGesture(Logger log, ModConfig<EmbervaleTeleportConfig> config, Func<long>? clock = null)
    {
        _clock = clock ?? (() => Environment.TickCount64);
        _log = log;
        _config = config;
        _rebind = config.Value.RebindNativeMenu;
        _modifier = MouseModifier();
        _allowUnclipped = config.Value.AllowUnclippedMapTargets;
        log.Info($"Unclipped map target fallback enabled={_allowUnclipped}.");
        if (Ui.Available)
        {
            _controller = new ControllerAim(_allowUnclipped, log, _clock);
            var pointer = KeyInput.Listen(OnPointer, KeyListenFlags.Own | KeyListenFlags.Pointer);
            var keyboard = KeyInput.Listen(OnKeyboard, KeyListenFlags.None);
            log.Info($"Client listeners pointer={pointer.Ok}, owns={pointer.Own}, buttons={pointer.Pointer}, keyboard={keyboard.Ok}.");
            if (pointer.Ok && pointer.Own && pointer.Pointer && keyboard.Ok)
            {
                _pointer = pointer;
                _keyboard = keyboard;
                Ui.Frame += OnUiFrame;
                _countdown = Hud.Show("teleport-countdown", CountdownText, HudAnchor.TopCenter);
            }
            else
            {
                pointer.Dispose();
                keyboard.Dispose();
                log.Warn($"Hold input unavailable. {pointer.Reason ?? keyboard.Reason ?? "Pointer ownership unavailable."}");
            }
        }
        else
        {
            log.Warn("Client listeners unavailable. Kiln overlay is off.");
        }

        Map.Clicked += OnMapClicked; // Give our KeyInput listener first chance to record the press.
        Client.Tick += OnClientTick;
        log.Info("Subscribed to Map.Clicked and Client.Tick.");
        ObserveMap();
    }

    private KeyMods MouseModifier() => _config.Value.MouseModifier switch
    {
        MouseHoldModifier.Alt => KeyMods.Alt,
        MouseHoldModifier.Ctrl => KeyMods.Ctrl,
        _ => KeyMods.Shift
    };

    private void RefreshMouseBinding()
    {
        var next = MouseModifier();
        if (_modifier == next) return;
        Cancel("mouse binding changed");
        _modifier = next;
    }

    private void RefreshSettings()
    {
        lock (_gate) RefreshMouseBinding();
        if (_rebind == _config.Value.RebindNativeMenu) return;
        _rebind = _config.Value.RebindNativeMenu;
        _nativeBinding?.Dispose();
        _nativeBinding = null;
        _menu?.Dispose();
        _menu = null;
        _lastMap = null;
        ObserveMap();
    }

    private void ObserveMap()
    {
        var screenMap = Ui.Screens.Current.Kind == ScreenKind.Map;
        var session = Client.ClientWorldSession;
        var state = (Session: session, ScreenMap: screenMap, Open: Map.IsOpen, View: Map.Available,
            Clip: Capabilities.Is("map.view.clip"), Clicks: Capabilities.Is("map.clicks"),
            Actions: Capabilities.Is("map.actions"), Menu: Capabilities.Is("map.menu"));
        if (_lastMap == state) return;

        var capabilitiesChanged = _lastMap is not { } last ||
            (last.View, last.Clip, last.Clicks, last.Actions, last.Menu) !=
            (state.View, state.Clip, state.Clicks, state.Actions, state.Menu);
        _lastMap = state;
        _log.Info($"Client map session={session}, screenIsMap={screenMap}, Map.IsOpen={state.Open}.");
        if (capabilitiesChanged)
        {
            foreach (var capability in new[] { "map.view", "map.view.clip", "map.clicks", "map.actions", "map.menu" })
                _log.Info($"Client capability {Capabilities.Why(capability)}");
            if (_rebind && _menu is null && state.View && state.Clicks && state.Menu && state.Actions)
            {
                var menu = MapMenu.Add(new MapMenuEntry("Teleport here", OnMenuSelect)
                {
                    Scope = MapScope.Ground,
                });
                if (menu.Ok)
                {
                    _menu = menu;
                    _nativeBinding = MapGameMenu.Rebind(MapTrigger.RightClickWith(KeyMods.Shift));
                    _log.Info($"Native menu Shift+right-click binding={_nativeBinding.Ok}, reason={_nativeBinding.Reason}.");
                }
                else
                {
                    menu.Dispose();
                }
                _log.Info($"Teleport map menu registered={menu.Ok}. {menu.Reason}");
            }
            else if (_rebind && _menu is null)
            {
                _log.Info("Teleport map menu unavailable on this client.");
            }
        }

        if (screenMap && !state.View && session != 0 && _unsupportedToastSession != session && Ui.Available)
        {
            _unsupportedToastSession = session;
            Hud.Toast("Embervale Teleport needs Kiln map support. Admins can run /embervale-preflight in chat.", ToastKind.Warning);
        }
    }

    private void OnMapClicked(MapClick click)
    {
        var session = Client.ClientWorldSession;
        var modifiedLeft = click.Button == MapButton.Left && click.Mods == MouseModifier();
        if (modifiedLeft || _firstClickSession != session)
        {
            _firstClickSession = session;
            _log.Info($"Map.Clicked observed button={click.Button}, modifiers={click.Mods}, reachedGame={click.ReachedGame}, clipped={click.View.HasVisibleFrame}.");
        }
        if (!modifiedLeft) return;

        lock (_gate)
        {
            if (_disposed) return;
            RefreshMouseBinding();
            var now = _clock();
            if (!_hold.AwaitingClick(session, now, click.Pixel))
            {
                _log.Info("Hold did not start. No matching KeyInput press in this session.");
                return;
            }
            var rejection = !HoldMapOpen() ? "Map or world closed." :
                !click.ReachedGame || click.OpenedMenu ? "The map click was consumed." : TargetRejection(click);
            if (!_hold.Capture(click, session, now, click.Pixel, rejection))
            {
                _log.Info(FormattableString.Invariant(
                    $"Hold id={_holdId} did not start. {rejection} Map.Clicked X={click.Position.X:F1}, Z={click.Position.Z:F1}, session={session}."));
                return;
            }

            _log.Info(FormattableString.Invariant(
                $"Hold id={_holdId} initial target captured from Map.Clicked X={click.Position.X:F1}, Z={click.Position.Z:F1}, session={session}, unclippedFallback={!click.View.HasVisibleFrame}."));
        }
    }

    private string? TargetRejection(MapClick click)
    {
        var view = click.View;
        if (!view.TryScreenToWorld(click.Pixel, out var projected) ||
            Math.Abs(projected.X - click.Position.X) > 0.1 || Math.Abs(projected.Z - click.Position.Z) > 0.1)
            return "The captured map pixel and destination disagree.";
        var clientArea = new MapRect(0, 0, view.ClientSize.X, view.ClientSize.Y);
        return MapTarget.Rejection(click.OnGround, click.Height.HasValue, click.Position.X, click.Position.Z,
            view.HasVisibleFrame, view.Visible.Contains(click.Pixel), clientArea.Contains(click.Pixel),
            _allowUnclipped, PopupOpen());
    }

    private static bool PopupOpen() => MapMenu.IsOpen || Ui.Screens.Current.PopupOpen;

    private static bool HoldMapOpen() => Client.InGame && Map.IsOpen && Capabilities.Is("map.clicks");

    private void OnMenuSelect(MapClick click)
    {
        if (!Client.InGame || !Map.IsOpen || !Capabilities.Is("map.menu") || TargetRejection(click) is not null)
        {
            _log.Info("Teleport map menu selected without a usable map target.");
            return;
        }
        _log.Info("Teleport map menu entry selected.");
        lock (_gate) Dispatch(click, Client.ClientWorldSession, "menu");
    }

    private bool OnPointer(KeyPress press)
    {
        if (!press.IsPointer) return false;
        if (press.VirtualKey == Right)
        {
            if (press.Down) Cancel("right-click");
            return false;
        }
        if (press.VirtualKey != Left) return false;
        if (press.Ended != KeyOwnEnd.None || !press.Down || press.Leaked)
        {
            Cancel(press.Ended != KeyOwnEnd.None ? press.Ended.ToString() :
                press.Leaked ? "input leaked to game" : "left mouse released");
            return false;
        }
        if (press.Owned || press.Repeat) return false;

        var session = Client.ClientWorldSession;
        var modifiedLeft = press.Mods == MouseModifier();
        if (modifiedLeft || _firstPointerSession != session)
        {
            _firstPointerSession = session;
            var detail = $"KeyInput left press modifiers={press.Mods}, captured={press.Captured}, position={press.Position.HasValue}.";
            Client.Post(() => _log.Info(detail));
        }

        lock (_gate)
        {
            if (_disposed) return false;
            RefreshMouseBinding();
            if (press.Mods != _modifier || !HoldMapOpen() || press.Captured || press.TextInput || !Client.InGame || PopupOpen() || press.Position is not { } pixel)
            {
                _hold.Cancel();
                return false;
            }

            if (_hold.RecordPress(session, _clock(), pixel) is { } candidate)
            {
                _holdId = Guid.NewGuid().ToString("N");
                // This goes ahead of Kiln's posted Map.Clicked dispatch for this press. A newer
                // press invalidates this candidate immediately, before either posted callback runs.
                Client.Post(() =>
                {
                    lock (_gate)
                        _hold.Arm(candidate);
                });
            }
        }

        // Kiln's map listener and the game both need to see this press.
        return false;
    }

    private bool OnKeyboard(KeyPress press)
    {
        if (press.VirtualKey == Escape && press.Down) Cancel("Escape");
        if (!press.Down && (_modifier, press.VirtualKey) is
            (KeyMods.Shift, 0x10 or 0xa0 or 0xa1) or (KeyMods.Ctrl, 0x11 or 0xa2 or 0xa3) or (KeyMods.Alt, 0x12 or 0xa4 or 0xa5))
            Cancel("modifier released");
        return false;
    }

    private void Cancel(string reason)
    {
        lock (_gate)
        {
            if (!_hold.Cancel()) return;
            var message = $"Hold id={_holdId} cancelled. {reason}.";
            Client.Post(() => _log.Info(message));
        }
    }

    private void OnUiFrame(UiDraw draw)
    {
        lock (_gate)
        {
            RefreshMouseBinding();
            if (_disposed || !_hold.Active) return;
            // Kiln delivers pointer releases and Focus end records only to the press owner.
            // These overlay queries also track input that passed through to the game.
            if (draw.Capturing || PopupOpen() || draw.ButtonHeld(UiMouseButton.Right))
            {
                Cancel("popup, captured input or right mouse");
                return;
            }
            if (_hold.ObserveInput(draw.ButtonHeld(), (draw.HeldMods & _modifier) != 0, _clock()))
            {
                var message = $"Hold id={_holdId} cancelled. Held input stopped or became stale.";
                Client.Post(() => _log.Info(message));
            }
        }
    }

    private string CountdownText()
    {
        if (!HoldMapOpen() || PopupOpen()) return "";
        lock (_gate)
        {
            var progress = _hold.Progress(Client.ClientWorldSession, _clock());
            return !_disposed && progress is { } percent ? $"Teleport · {percent}%" : "";
        }
    }

    private void OnClientTick(in TickInfo tick)
    {
        RefreshSettings();
        var observationTime = _clock();
        if (observationTime >= _nextMapObservation)
        {
            _nextMapObservation = observationTime + 250;
            ObserveMap();
        }

        lock (_gate)
        {
            if (_disposed) return;
            var session = Client.ClientWorldSession;
            var now = _clock();
            if (_noticeDeadline != 0 && now >= _noticeDeadline && _pendingId is { } missing)
                TripFinished(missing, false, "Timed out waiting for the protected trip result. Check your position before retrying.");
            if (_trace is { } trace && !trace.Observe(session, now)) { trace.Dispose(); _trace = null; }
            if (_deferredClose is { } close)
            {
                if (close.Screen != Map.State.Handle || now >= close.Until)
                {
                    _log.Info($"Map close id={close.Id} skipped: stale screen or controller input held.");
                    _deferredClose = null;
                }
                else if ((PadInput.Read(close.Pad).Buttons & close.Buttons) == 0)
                {
                    _deferredClose = null;
                    _ = Close(close.Id, close.Screen);
                }
            }
            if (_controller?.Take(session, now) is { } pad)
            {
                if (_pendingSession != session && _deferredClose is null)
                {
                    _padClose = (pad.Id, pad.Pad, pad.Buttons);
                    Dispatch(pad.Target, session, "controller", pad.Id);
                }
                else
                {
                    _log.Info($"Controller request id={pad.Id} skipped: previous request or close pending.");
                    Hud.Toast("Embervale Teleport: a request is already in progress.", ToastKind.Warning);
                }
            }
            if (!_hold.Tracking) return;
            var active = _hold.Active;
            if (_hold.CancelIfInvalid(session, now, HoldMapOpen() && !PopupOpen()))
            {
                if (active) _log.Info($"Hold id={_holdId} cancelled on client tick. Map, world session or held input is no longer current.");
                return;
            }

            if (_hold.Take(session, now) is { } target)
            {
                _log.Info($"Hold id={_holdId} countdown completed, session={session}.");
                Dispatch(target, session, "hold", _holdId);
            }
        }
    }

    private void Dispatch(MapClick target, uint session, string method, string? id = null)
    {
        var requestId = id ?? Guid.NewGuid().ToString("N");
        _log.Info($"Activation id={requestId}, method={method}, world={target.Position}, screen={target.View.Screen}, session={session}.");
        var map = Map.State;
        if (_disposed || !Map.IsOpen || map.Closing || method == "controller" && !ControllerAim.MapReady(map) || session == 0 || !Client.InGame || Client.ClientWorldSession != session ||
            !target.View.Screen.IsNone && target.View.Screen != map.Handle)
        {
            _log.Info($"Request id={requestId} skipped before movement and close: stale world or map.");
            return;
        }
        const string action = TravelRequest.Action;
        if (_pendingSession == session)
        {
            _log.Info($"Client dispatch id={requestId} refused for action={action}. Another request is pending.");
            Hud.Toast("Embervale Teleport: a request is already in progress.", ToastKind.Warning);
            return;
        }
        if (!Capabilities.Is("map.actions") || (!Client.IsHosting && !Network.ServerHasKiln))
        {
            _log.Info($"Client dispatch id={requestId} refused for action={action}. {Capabilities.Why("map.actions")} Hosting={Client.IsHosting}, serverHasKiln={Network.ServerHasKiln}.");
            Hud.Toast("Embervale Teleport: this session has no Kiln map-action server.", ToastKind.Warning);
            return;
        }
        _pendingSession = session;
        _pendingId = requestId;
        _noticeDeadline = 0;
        _trace?.Dispose();
        _trace = ClientPositionTrace.Start(_log, session, requestId);
        _log.Info($"Map selection id={requestId}, pixel={target.Pixel}, rect={target.View.WorldRect}, dimensions={target.View.WorldWidth}x{target.View.WorldDepth}, world={target.Position}, metresPerPixel={target.View.MetresPerPixel}, zoom={target.View.Zoom}.");
        var marker = method != "controller" && target.OnGround ? target.View.GameMarker : null;
        var hint = marker is null || !double.IsFinite(marker.Position.X) || !double.IsFinite(marker.Position.Z) ||
            !double.IsFinite(marker.Position.Y) ? null : new MarkerHint(marker.MarkerId, marker.Position.X, marker.Position.Z, marker.Height, MarkerHint.SelectionRadius(target.View.MetresPerPixel));
        _log.Info($"Marker snapshot id={requestId}, available={Map.GameMarkersAvailable}, nativeMarker={hint}, prefer={_config.Value.PreferNativeMarkerHeight}.");
        if (hint is not null && (!hint.Usable(target.Position.X, target.Position.Z) ||
            System.Numerics.Vector2.Distance(target.Pixel, target.View.WorldToScreen(marker!.Position)) >
                Math.Max(14, target.View.MetresToPixels(2))))
        {
            _log.Info($"Marker id={requestId} discarded: height, world bounds or initiating icon offset.");
            hint = null;
        }
        if (_config.Value.CloseMapOnTeleport && !target.View.Screen.IsNone)
            _close.Arm(requestId, session, target.View.Screen);
        else _log.Info($"Map close id={requestId}, skipped (disabled or missing handle).");
        var request = new TravelRequest(Guid.Parse(requestId), method, _config.Value.PreferNativeMarkerHeight ? hint : null);
        _ = Send(target, session, action, requestId, System.Text.Json.JsonSerializer.Serialize(request));
    }

    private async Task Send(MapClick target, uint session, string action, string requestId, string argument)
    {
        MapActionResult result;
        try
        {
            _log.Info($"MapActions.Run dispatch id={requestId}, action={action}, session={session}.");
            result = await MapActions.Run(action, target, argument).ConfigureAwait(false);
        }
        catch (Exception error)
        {
            _log.Error(error, $"MapActions.Run threw for id={requestId}.");
            result = MapActionResult.Fail("The request could not be sent.");
        }

        Client.Post(() =>
        {
            lock (_gate)
            {
                if (session != Client.ClientWorldSession || requestId != _pendingId) return;
                _log.Info($"MapActions.Run reply id={requestId}, status={result.Status}. {result.Reason ?? result.Message}");
                if (result.Reason == "no answer from the server")
                {
                    // Kiln's map transport expired. The host still owns the trip and its recovery.
                    _noticeDeadline = _clock() + 90_000;
                    if (!_disposed && Client.InGame && Ui.Available)
                        Hud.Toast("Embervale Teleport: map reply timed out. Waiting for the protected trip result.", ToastKind.Warning);
                    return;
                }
                TripFinished(requestId, result.Ok, result.Message ?? TravelRequest.RefusalMessage(result.Reason));
            }
        });
    }

    internal void TripFinished(string id, bool arrived, string message)
    {
        lock (_gate)
        {
            if (_disposed || !Client.InGame || id != _pendingId || _pendingSession != Client.ClientWorldSession) return;
            var captured = _close.Take(id, _pendingSession);
            _trace?.ReplyReceived(id, _clock());
            _pendingSession = 0;
            _pendingId = null;
            _noticeDeadline = 0;
            _log.Info($"Protected trip reply id={id}, arrived={arrived}. {message}");
            if (Ui.Available) Hud.Toast($"Embervale Teleport: {message}", arrived ? ToastKind.Success : ToastKind.Warning);
            if (!arrived || captured is not { } screen) return;
            if (_padClose is { } held && held.Id == id && (PadInput.Read(held.Pad).Buttons & held.Buttons) != 0)
                _deferredClose = (id, screen, held.Pad, held.Buttons, _clock() + 5000);
            else _ = Close(id, screen);
        }
    }

    private async Task Close(string id, MapScreen screen)
    {
        try
        {
            var result = await Map.Close(screen);
            _log.Info($"Map close id={id}, screen={screen}, result={result}.");
        }
        catch (Exception error) { _log.Error(error, $"Map close id={id} failed."); }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _trace?.Dispose();
            if (_hold.Active) _log.Info($"Hold id={_holdId} cancelled on unload.");
            _hold.Cancel();
            _pendingSession = 0;
        }
        if (_pointer is not null) Ui.Frame -= OnUiFrame;
        Client.Tick -= OnClientTick;
        Map.Clicked -= OnMapClicked;
        _controller?.Dispose();
        _nativeBinding?.Dispose();
        _menu?.Dispose();
        _countdown?.Dispose();
        _keyboard?.Dispose();
        _pointer?.Dispose();
    }
}
