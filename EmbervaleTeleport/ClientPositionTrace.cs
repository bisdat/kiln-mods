using Kiln;

namespace EmbervaleTeleport;

// Read only Kiln's published client-world transform snapshot. This trace never
// gates movement and never substitutes the host's server position for the client.
internal sealed class ClientPositionTrace : IDisposable
{
    private const long MaxTraceMs = 10_500;
    private const double FixedPointScale = 4_294_967_296.0;
    private readonly UiDemandRegistration _demand;
    private readonly Logger _log;
    private readonly uint _session;
    private readonly EntityId _player;
    private readonly string _requestId;
    private readonly long _started;
    private long _end;
    private long _nextRead;
    private ulong _publication;
    private string? _lastUnavailable;

    private ClientPositionTrace(UiDemandRegistration demand, Logger log, uint session, EntityId player,
        string requestId, long now)
    {
        _demand = demand;
        _log = log;
        _session = session;
        _player = player;
        _requestId = requestId;
        _started = now;
        _end = now + MaxTraceMs;
    }

    internal static ClientPositionTrace? Start(Logger log, uint session, string requestId)
    {
        var player = Client.LocalPlayer;
        if (player.IsNone)
        {
            log.Info($"Client position unavailable id={requestId}. No local player.");
            return null;
        }
        try
        {
            var demand = BlockUi.DemandWorld(UiWorldFields.LocalPosition);
            if (demand.Ok)
                return new ClientPositionTrace(demand, log, session, player, requestId, Environment.TickCount64);
            demand.Dispose();
            log.Info($"Client position unavailable id={requestId}. {demand.Reason}");
        }
        catch (Exception error) when (error is KilnUnavailableException or InvalidOperationException)
        {
            log.Info($"Client position unavailable id={requestId}. {error.Message}");
        }
        return null;
    }

    internal void ReplyReceived(string requestId, long now)
    {
        if (_requestId == requestId) _end = Math.Min(_end, now + 250);
    }

    internal bool Observe(uint session, long now)
    {
        if (now > _end || _session != session || !Client.InGame || Client.LocalPlayer != _player) return false;
        if (now < _nextRead) return true;
        _nextRead = now + 100;

        try
        {
            var read = BlockUi.ReadWorld();
            if (read.Snapshot is { } snapshot && snapshot.Local.Session == session &&
                snapshot.LocalPlayer == _player.Value && snapshot.Has(UiWorldFields.LocalPosition))
            {
                if (_publication == snapshot.Publication) return true;
                _publication = snapshot.Publication;
                _lastUnavailable = null;
                var position = new TerrainPoint(snapshot.XFixed / FixedPointScale, snapshot.YFixed / FixedPointScale,
                    snapshot.ZFixed / FixedPointScale);
                _log.Info($"Client position id={_requestId}, elapsedSinceDispatch={now - _started}ms, " +
                    $"captureTickMs={snapshot.Local.CaptureMs}, step={snapshot.Local.Step}, position={position}.");
            }
            else
            {
                var reason = read.Reason ?? read.Snapshot?.UnavailableReasons.ElementAtOrDefault(1) ?? "No matching position snapshot";
                if (_lastUnavailable != reason)
                    _log.Info($"Client position unavailable id={_requestId}. {reason}.");
                _lastUnavailable = reason;
            }
        }
        catch (Exception error) when (error is KilnUnavailableException or InvalidOperationException)
        {
            _log.Info($"Client position unavailable id={_requestId}. {error.Message}");
            return false;
        }
        return true;
    }

    public void Dispose() => _demand.Dispose();
}
