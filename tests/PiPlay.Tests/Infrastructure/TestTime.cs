namespace PiPlay.Tests;

/// <summary>The time of a test. It stands still until the test moves it, and then whoever waits for a moment gets it.</summary>
internal sealed class TestTime : TimeProvider
{
    private readonly List<Alarm> _alarms = [];

    /// <summary>In milliseconds.</summary>
    public long Now { get; private set; } = 1_000_000;

    public override long TimestampFrequency => 1_000;
    public override long GetTimestamp() => Now;

    public void Pass(int milliseconds)
    {
        Now += milliseconds;
        foreach (var alarm in _alarms.Where(a => a.Due <= Now).ToArray()) alarm.Ring();
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var alarm = new Alarm(this, () => callback(state));
        alarm.Change(dueTime, period);
        return alarm;
    }

    /// <summary>Rings once; nothing here waits for a second time.</summary>
    private sealed class Alarm(TestTime time, Action ring) : ITimer
    {
        public long Due { get; private set; }

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            time._alarms.Remove(this);
            if (dueTime == Timeout.InfiniteTimeSpan) return true;
            Due = time.Now + (long)dueTime.TotalMilliseconds;
            time._alarms.Add(this);
            return true;
        }

        public void Ring()
        {
            if (time._alarms.Remove(this)) ring();
        }

        public void Dispose() => time._alarms.Remove(this);

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
