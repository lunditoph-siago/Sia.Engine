using Sia.Engine.Scheduling;
using Xunit;

namespace Sia.Rendering.Debug.Tests;

public sealed class FrameWorkBudgetTests
{
    private sealed class Clock : TimeProvider
    {
        public long Ticks { get; set; }
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Ticks;
    }

    [Fact]
    public void TheDeadlineStopsAdmissionsBeforeAnOverrun()
    {
        var clock = new Clock { Ticks = 10 };
        var budget = FrameWorkBudget.Start(TimeSpan.FromTicks(4), clock);
        clock.Ticks = 13;
        Assert.True(budget.CanStart(TimeSpan.FromTicks(1)));
        Assert.False(budget.CanStart(TimeSpan.FromTicks(2)));
        clock.Ticks = 14;
        Assert.True(budget.IsExpired);
        Assert.False(budget.IsExceeded);
        Assert.False(budget.CanStart());
        clock.Ticks = 15;
        Assert.True(budget.IsExceeded);
        Assert.Equal(TimeSpan.Zero, budget.Remaining);
    }
}
