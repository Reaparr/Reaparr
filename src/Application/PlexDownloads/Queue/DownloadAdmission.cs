using System.Threading.Channels;

namespace Reaparr.Application;

public sealed class DownloadAdmission
{
    private readonly Lock _gate = new();
    private readonly Dictionary<int, Owner> _starts = [];
    private readonly Dictionary<int, Owner> _jobs = [];
    private readonly Dictionary<int, Owner> _controls = [];
    private int _moveControls;
    private bool _moveRecheck;
    private int _moveChecks;
    private TaskCompletionSource? _moveChecksDrained;

    public DownloadAdmission()
    {
        Checks = Channel.CreateUnbounded<ServerCheck>();
    }

    internal readonly record struct ServerCheck(
        int ServerId,
        ActivityContext Parent,
        string? SessionId,
        bool Timed = false
    );

    internal Channel<ServerCheck> Checks { get; }

    internal ValueTask<IDisposable> EnterStartAsync(int serverId, CancellationToken cancellationToken) =>
        EnterAsync(_starts, serverId, cancellationToken);

    // A replacement can fire before its predecessor has finished responding to the handoff pause.
    internal ValueTask<IDisposable> EnterJobAsync(int serverId, CancellationToken cancellationToken) =>
        EnterAsync(_jobs, serverId, cancellationToken);

    // Restart and removal can nest several Stops. Only automatic admission waits for the entire selection.
    internal IDisposable DeferQueue(int serverId)
    {
        lock (_gate)
        {
            if (!_controls.TryGetValue(serverId, out var owner))
                _controls.Add(serverId, owner = new Owner(automatic: false));
            owner.Controls++;
        }
        return System.Reactive.Disposables.Disposable.Create(() =>
        {
            bool recheck;
            lock (_gate)
            {
                var owner = _controls[serverId];
                if (--owner.Controls != 0)
                    return;
                _controls.Remove(serverId);
                recheck = owner.Recheck;
            }
            if (recheck)
                Recheck(serverId);
        });
    }

    // A check already between selection and Quartz dispatch must finish before the first scheduler probe.
    // Manual starts can themselves be interrupted by a user pause and must not be awaited here.
    internal ValueTask<Result> DrainQueueAdmissionAsync(int serverId, CancellationToken cancellationToken)
    {
        Task released;
        lock (_gate)
        {
            if (!_starts.TryGetValue(serverId, out var owner) || !owner.Automatic)
                return ValueTask.FromResult(Result.Ok());

            released = (owner.Released ??= new(TaskCreationOptions.RunContinuationsAsynchronously)).Task;
        }
        return new ValueTask<Result>(Result.Try(() => released.WaitAsync(cancellationToken)));
    }

    internal void Recheck(int serverId)
    {
        lock (_gate)
        {
            if (_controls.TryGetValue(serverId, out var owner) || _starts.TryGetValue(serverId, out owner))
            {
                owner.Recheck = true;
                return;
            }
        }
        Checks.Writer.TryWrite(new ServerCheck(serverId, default, null));
    }

    internal IDisposable? TryEnterQueue(int serverId)
    {
        lock (_gate)
        {
            if (!_controls.TryGetValue(serverId, out var owner) && !_starts.TryGetValue(serverId, out owner))
                return Take(_starts, serverId, automatic: true);

            // Keep the single queue reader free to service other servers during a manual handoff.
            owner.Recheck = true;
            return null;
        }
    }

    internal IAsyncDisposable DeferMoveQueue(Func<Task> onRecheck)
    {
        lock (_gate)
            _moveControls++;

        var disposed = 0;
        return new AsyncActionDisposable(async () =>
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0)
                return;

            bool recheck;
            lock (_gate)
            {
                if (--_moveControls != 0)
                    return;
                recheck = _moveRecheck;
                _moveRecheck = false;
            }
            if (recheck)
                await onRecheck();
        });
    }

    internal IDisposable DeferMoveQueue(Action onRecheck)
    {
        lock (_gate)
            _moveControls++;

        return System.Reactive.Disposables.Disposable.Create(() =>
        {
            bool recheck;
            lock (_gate)
            {
                if (--_moveControls != 0)
                    return;
                recheck = _moveRecheck;
                _moveRecheck = false;
            }
            if (recheck)
                onRecheck();
        });
    }

    internal ValueTask<Result> DrainMoveQueueAdmissionAsync(CancellationToken cancellationToken)
    {
        Task drained;
        lock (_gate)
        {
            if (_moveChecks == 0)
                return ValueTask.FromResult(Result.Ok());

            drained = (_moveChecksDrained ??= new(TaskCreationOptions.RunContinuationsAsynchronously)).Task;
        }
        return new ValueTask<Result>(Result.Try(() => drained.WaitAsync(cancellationToken)));
    }

    internal IDisposable? TryEnterMoveQueue()
    {
        lock (_gate)
        {
            if (_moveControls > 0)
            {
                _moveRecheck = true;
                return null;
            }

            _moveChecks++;
        }

        return System.Reactive.Disposables.Disposable.Create(() =>
        {
            TaskCompletionSource? drained = null;
            lock (_gate)
            {
                if (--_moveChecks == 0)
                {
                    drained = _moveChecksDrained;
                    _moveChecksDrained = null;
                }
            }
            drained?.SetResult();
        });
    }

    private sealed class AsyncActionDisposable : IAsyncDisposable
    {
        private readonly Func<Task> _dispose;

        public AsyncActionDisposable(Func<Task> dispose)
        {
            _dispose = dispose;
        }

        public ValueTask DisposeAsync() => new(_dispose());
    }

    private async ValueTask<IDisposable> EnterAsync(
        Dictionary<int, Owner> owners,
        int serverId,
        CancellationToken cancellationToken
    )
    {
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Task released;
            lock (_gate)
            {
                if (!owners.TryGetValue(serverId, out var owner))
                    return Take(owners, serverId);

                released = (owner.Released ??= new(TaskCreationOptions.RunContinuationsAsynchronously)).Task;
            }
            await released.WaitAsync(cancellationToken);
        }
    }

    private IDisposable Take(Dictionary<int, Owner> owners, int serverId, bool automatic = false)
    {
        var owner = new Owner(automatic);
        owners.Add(serverId, owner);
        return System.Reactive.Disposables.Disposable.Create(() =>
        {
            lock (_gate)
                owners.Remove(serverId);
            owner.Released?.SetResult();
            if (owner.Recheck)
                Recheck(serverId);
        });
    }

    private sealed class Owner
    {
        public Owner(bool automatic)
        {
            Automatic = automatic;
        }

        public int Controls { get; set; }
        public TaskCompletionSource? Released { get; set; }
        public bool Automatic { get; }
        public bool Recheck { get; set; }
    }
}
