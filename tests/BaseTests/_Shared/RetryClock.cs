using System.Threading.Channels;

namespace Reaparr.BaseTests;

public sealed class RetryClock : TimeProvider
{
    private readonly Channel<RetryTimer> _timers = Channel.CreateUnbounded<RetryTimer>();

    public Task<RetryTimer> NextTimerAsync(CancellationToken cancellationToken) =>
        _timers.Reader.ReadAsync(cancellationToken).AsTask().WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = new RetryTimer(_timers.Writer, callback, state);
        timer.Change(dueTime, period);
        return timer;
    }

    public sealed class RetryTimer(ChannelWriter<RetryTimer> timers, TimerCallback callback, object? state) : ITimer
    {
        private TimeSpan _elapsed;
        private int _inactive;

        public TimeSpan DueTime { get; private set; }

        public void Advance(TimeSpan amount)
        {
            _elapsed += amount;
            if (_elapsed >= DueTime && Interlocked.Exchange(ref _inactive, 1) == 0)
                callback(state);
        }

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            period.ShouldBe(Timeout.InfiniteTimeSpan);
            _elapsed = TimeSpan.Zero;
            DueTime = dueTime;
            if (dueTime == Timeout.InfiniteTimeSpan)
            {
                Interlocked.Exchange(ref _inactive, 1);
                return true;
            }

            Interlocked.Exchange(ref _inactive, 0);
            return timers.TryWrite(this);
        }

        public void Dispose() => Interlocked.Exchange(ref _inactive, 1);

        public ValueTask DisposeAsync()
        {
            Interlocked.Exchange(ref _inactive, 1);
            return ValueTask.CompletedTask;
        }
    }
}
