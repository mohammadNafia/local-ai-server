namespace LocalAiServer.Application.Services;

/// <summary>
/// A fair FIFO gate in front of the model (ADR-005 §queue). Local models handle few parallel generations well; without a queue, five phones
/// asking at once would start five generations, exhaust memory and freeze the host.
/// <list type="bullet">
/// <item>At most <see cref="MaxConcurrent"/> generations run; the rest wait in arrival order.</item>
/// <item>The waiting line is bounded (<c>maxQueued</c>) and each device may hold at most <c>maxPerDevice</c> places (running + waiting),
/// so one client cannot fill the line for everybody.</item>
/// <item>Leaving (cancel, disconnect) at any point frees the place and promotes the next waiter.</item>
/// </list>
/// </summary>
public sealed class InferenceQueue(int maxConcurrent = 1)
{
    private readonly Lock _lock = new();
    private readonly LinkedList<QueueTicket> _waiting = new();
    private readonly List<QueueTicket> _running = new();
    private int _maxConcurrent = Math.Max(1, maxConcurrent);

    public int MaxConcurrent
    {
        get { lock (_lock) return _maxConcurrent; }
        set
        {
            lock (_lock)
            {
                _maxConcurrent = Math.Max(1, value);
                PromoteLocked();
            }
        }
    }

    public int Running { get { lock (_lock) return _running.Count; } }
    public int Waiting { get { lock (_lock) return _waiting.Count; } }

    /// <summary>Takes a place in line. Throws <see cref="AppException"/> (QUEUE_FULL / DEVICE_QUEUE_FULL) when there is no room.</summary>
    public QueueTicket Enter(string deviceId, int maxQueued, int maxPerDevice)
    {
        lock (_lock)
        {
            var mine = _running.Count(t => t.DeviceId == deviceId) + _waiting.Count(t => t.DeviceId == deviceId);
            if (mine >= maxPerDevice) throw new AppException(FriendlyErrors.DeviceQueueFull);
            var ticket = new QueueTicket(this, deviceId);
            if (_running.Count < _maxConcurrent && _waiting.Count == 0)
            {
                _running.Add(ticket);
                ticket.MarkRunning();
                return ticket;
            }
            if (_waiting.Count >= maxQueued) throw new AppException(FriendlyErrors.QueueFull);
            ticket.Node = _waiting.AddLast(ticket);
            return ticket;
        }
    }

    /// <summary>1-based place in the waiting line; 0 when running or gone.</summary>
    internal int PositionOf(QueueTicket ticket)
    {
        lock (_lock)
        {
            if (ticket.Node is null) return 0;
            var i = 1;
            for (var n = _waiting.First; n is not null; n = n.Next, i++)
                if (n == ticket.Node) return i;
            return 0;
        }
    }

    internal void Leave(QueueTicket ticket)
    {
        lock (_lock)
        {
            if (ticket.Node is { } node)
            {
                _waiting.Remove(node);
                ticket.Node = null;
                ticket.MarkAbandoned();
            }
            else _running.Remove(ticket);
            PromoteLocked();
        }
    }

    private void PromoteLocked()
    {
        while (_running.Count < _maxConcurrent && _waiting.First is { } first)
        {
            _waiting.RemoveFirst();
            var t = first.Value;
            t.Node = null;
            _running.Add(t);
            t.MarkRunning();
        }
    }
}

/// <summary>A place in the inference line. Await <see cref="WaitAsync"/> to run; dispose to leave (always, also after running).</summary>
public sealed class QueueTicket : IDisposable
{
    private readonly InferenceQueue _queue;
    private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _disposed;

    internal QueueTicket(InferenceQueue queue, string deviceId)
    {
        _queue = queue;
        DeviceId = deviceId;
    }

    public string DeviceId { get; }
    internal LinkedListNode<QueueTicket>? Node { get; set; }
    public bool IsRunning => _ready.Task.IsCompletedSuccessfully;
    public int Position => _queue.PositionOf(this);
    public Task Ready => _ready.Task;

    internal void MarkRunning() => _ready.TrySetResult();
    internal void MarkAbandoned() => _ready.TrySetCanceled();

    public Task WaitAsync(CancellationToken ct) => _ready.Task.WaitAsync(ct);

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0) _queue.Leave(this);
    }
}
