using System.Numerics;

namespace EmbervaleTeleport;

// The caller serializes transitions from the window, render and client threads.
internal sealed class HoldCountdown<T> where T : class
{
    internal sealed record Press(uint Session, long Time, Vector2 Pixel);

    private const int ClickWindowMs = 250;
    private const int InputFreshMs = 250;
    private const int HoldMs = 1_000;
    private Press? _press;
    private bool _armed;
    private T? _target;
    private long? _lastHeld;

    internal bool Tracking => _press is not null;
    internal bool Active => _target is not null;

    internal Press? RecordPress(uint session, long now, Vector2 pixel)
    {
        Cancel();
        if (session == 0 || !float.IsFinite(pixel.X) || !float.IsFinite(pixel.Y)) return null;
        return _press = new Press(session, now, pixel);
    }

    internal void Arm(Press press)
    {
        if (ReferenceEquals(_press, press)) _armed = true;
    }

    internal bool AwaitingClick(uint session, long now, Vector2 pixel) =>
        _armed && _press is { } press && press.Session == session && press.Pixel == pixel &&
        now >= press.Time && now - press.Time <= ClickWindowMs;

    internal bool Capture(T target, uint session, long now, Vector2 pixel, string? rejection)
    {
        if (!AwaitingClick(session, now, pixel)) return false;
        _armed = false;
        if (rejection is not null)
        {
            Cancel();
            return false;
        }
        _target = target;
        return true;
    }

    internal bool Cancel()
    {
        var tracking = Tracking;
        _press = null;
        _armed = false;
        _target = null;
        _lastHeld = null;
        return tracking;
    }

    internal bool ObserveInput(bool leftHeld, bool shiftHeld, long now)
    {
        if (!Active || _press is not { } press) return false;
        if (!leftHeld || !shiftHeld || !IsCurrent(press.Session, now)) return Cancel();
        _lastHeld = now;
        return false;
    }

    internal bool CancelIfInvalid(uint session, long now, bool mapOpen) =>
        (!mapOpen || !IsCurrent(session, now)) && Cancel();

    internal bool IsCurrent(uint session, long now) =>
        _press is { } press && press.Session == session &&
        now - (_lastHeld ?? press.Time) <= (Active ? InputFreshMs : ClickWindowMs);

    internal int? Progress(uint session, long now) =>
        Active && IsCurrent(session, now) && _press is { } press
            ? (int)(Math.Clamp(now - press.Time, 0, HoldMs) / 10)
            : null;

    internal T? Take(uint session, long now)
    {
        if (!Active || !IsCurrent(session, now) || _press is not { } press ||
            _lastHeld is not { } held || held - press.Time < HoldMs)
            return null;
        var target = _target;
        Cancel();
        return target;
    }
}
