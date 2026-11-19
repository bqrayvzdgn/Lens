using Lens.Core.Pipeline;

namespace Lens.Core.Tests.Pipeline;

public class PollingPolicyTests
{
    private readonly PollingPolicy _sut = new();

    [Fact]
    public void NextInterval_LineIsSettling_PollsFast()
    {
        Assert.Equal(TimeSpan.FromMilliseconds(50), _sut.NextInterval(TickOutcome.Pending, TimeSpan.Zero));
    }

    [Theory]
    [InlineData(TickOutcome.Translated)]
    [InlineData(TickOutcome.NoiseIgnored)]
    [InlineData(TickOutcome.Lingering)]
    [InlineData(TickOutcome.Hidden)]
    [InlineData(TickOutcome.Unchanged)]
    public void NextInterval_DialogSeenRecently_PollsAtActiveRate(TickOutcome outcome)
    {
        Assert.Equal(TimeSpan.FromMilliseconds(100), _sut.NextInterval(outcome, TimeSpan.FromSeconds(1)));
    }

    [Theory]
    [InlineData(TickOutcome.Hidden)]
    [InlineData(TickOutcome.Unchanged)]
    public void NextInterval_NoDialogForAWhile_PollsSlowly(TickOutcome outcome)
    {
        Assert.Equal(TimeSpan.FromMilliseconds(250), _sut.NextInterval(outcome, TimeSpan.FromSeconds(3)));
    }

    [Fact]
    public void NextInterval_NewTextAppearsWhileIdle_SwitchesToFastAtOnce()
    {
        Assert.Equal(TimeSpan.FromMilliseconds(50), _sut.NextInterval(TickOutcome.Pending, TimeSpan.FromMinutes(5)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(TickOutcome.Inactive)]
    [InlineData(TickOutcome.NoFrame)]
    public void NextInterval_GameNotInForeground_PollsSlowest(TickOutcome? outcome)
    {
        Assert.Equal(TimeSpan.FromMilliseconds(500), _sut.NextInterval(outcome, TimeSpan.Zero));
    }

    [Theory]
    [InlineData(TickOutcome.Pending, true)]
    [InlineData(TickOutcome.Translated, true)]
    [InlineData(TickOutcome.Lingering, true)]
    [InlineData(TickOutcome.Hidden, false)]
    [InlineData(TickOutcome.Unchanged, false)]
    [InlineData(TickOutcome.Inactive, false)]
    public void IsDialogActivity_ByOutcome(TickOutcome outcome, bool expected)
    {
        Assert.Equal(expected, PollingPolicy.IsDialogActivity(outcome));
    }

    [Fact]
    public void Validate_IdleFasterThanActive_Throws()
    {
        var policy = new PollingPolicy { Idle = TimeSpan.FromMilliseconds(20) };

        Assert.Throws<ArgumentOutOfRangeException>(policy.Validate);
    }
}
