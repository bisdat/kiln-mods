namespace EmbervaleTeleport;

internal enum Admission { Accepted, Closed, Duplicate, Busy, Full, Uncertain }

internal sealed class RequestLedger<T> where T : notnull
{
    // Keep every admitted sender's nonce for this world. A full ledger refuses new
    // work instead of evicting a nonce that could be replayed.
    private const int Capacity = 4_096;
    private readonly object _gate = new();
    private readonly HashSet<(T Sender, Guid Nonce)> _seen = [];
    private readonly HashSet<T> _active = [];
    private readonly HashSet<T> _uncertainMovement = [];
    private uint _session;
    private bool _closed;

    internal Admission Admit(uint session, T sender, Guid nonce, bool movement = false)
    {
        lock (_gate)
        {
            if (_closed || session == 0 || session < _session) return Admission.Closed;
            if (session != _session)
            {
                _session = session;
                _seen.Clear();
                _active.Clear();
                _uncertainMovement.Clear();
            }

            if (_seen.Contains((sender, nonce))) return Admission.Duplicate;
            if (_seen.Count >= Capacity) return Admission.Full;
            _seen.Add((sender, nonce));
            if (_active.Contains(sender)) return Admission.Busy;
            if (movement && _uncertainMovement.Contains(sender)) return Admission.Uncertain;
            _active.Add(sender);
            return Admission.Accepted;
        }
    }

    internal void Finish(uint session, T sender, bool movementUncertain = false)
    {
        lock (_gate)
        {
            if (session != _session || !_active.Remove(sender)) return;
            if (movementUncertain) _uncertainMovement.Add(sender);
        }
    }

    internal void Close()
    {
        lock (_gate)
        {
            _closed = true;
            _seen.Clear();
            _active.Clear();
            _uncertainMovement.Clear();
        }
    }
}
