using Microsoft.Extensions.Time.Testing;

namespace Bitwarden.AutoType.Desktop.Tests;

/// <summary>A clock on which the time on the wall, the timers and the time since the start can part, as on a real PC.</summary>
internal sealed class TestClock(DateTimeOffset start) : TimeProvider
{
    private readonly FakeTimeProvider _timers = new(start);
    private TimeSpan _wallOffset;
    private TimeSpan _slept;

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override DateTimeOffset GetUtcNow() => _timers.GetUtcNow() + _slept + _wallOffset;

    public override long GetTimestamp() => (_timers.GetUtcNow() - start + _slept).Ticks;

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        return _timers.CreateTimer(callback, state, dueTime, period);
    }

    public void Advance(TimeSpan time) => _timers.Advance(time);

    /// <summary>Somebody sets the clock on the wall.</summary>
    public void SetWallClock(TimeSpan change) => _wallOffset += change;

    /// <summary>The PC sleeps: timers stand still, everything else goes on.</summary>
    public void Sleep(TimeSpan time) => _slept += time;
}
