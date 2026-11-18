using Lens.Core.Detection;
using Microsoft.Extensions.Time.Testing;

namespace Lens.Core.Tests.Detection;

/// <summary>
/// The shared contract for TextStabilizer. Add tests here for your choice of what happens
/// when a reading stays pending longer than maxPending.
/// </summary>
public class TextStabilizerTests
{
    private readonly FakeTimeProvider _time = new();
    private readonly TextStabilizer _sut;

    public TextStabilizerTests()
    {
        _sut = new TextStabilizer(_time, maxPending: TimeSpan.FromMilliseconds(1500));
    }

    [Theory]
    [InlineData("")]
    [InlineData("|")]
    [InlineData("..")]
    public void Observe_TooShortReading_ReturnsEmpty(string reading)
    {
        Assert.Equal(StabilizerDecision.Empty, _sut.Observe(reading));
    }

    [Fact]
    public void Observe_FirstReading_ReturnsPending()
    {
        Assert.Equal(StabilizerDecision.Pending, _sut.Observe("Gather your things."));
    }

    [Fact]
    public void Observe_SameReadingTwice_ReturnsStable()
    {
        _sut.Observe("Gather your things.");
        _time.Advance(TimeSpan.FromMilliseconds(200));

        Assert.Equal(StabilizerDecision.Stable, _sut.Observe("Gather your things."));
    }

    [Fact]
    public void Observe_TypewriterGrowingText_StaysPendingUntilItStops()
    {
        Assert.Equal(StabilizerDecision.Pending, _sut.Observe("We ca"));
        _time.Advance(TimeSpan.FromMilliseconds(200));
        Assert.Equal(StabilizerDecision.Pending, _sut.Observe("We can only"));
        _time.Advance(TimeSpan.FromMilliseconds(200));
        Assert.Equal(StabilizerDecision.Pending, _sut.Observe("We can only cross."));
        _time.Advance(TimeSpan.FromMilliseconds(200));
        Assert.Equal(StabilizerDecision.Stable, _sut.Observe("We can only cross."));
    }

    [Fact]
    public void Observe_FlickeringReadingsPastMaxPending_AcceptsLatestAsStable()
    {
        Assert.Equal(StabilizerDecision.Pending, _sut.Observe("the northern pass"));
        _time.Advance(TimeSpan.FromMilliseconds(800));
        Assert.Equal(StabilizerDecision.Pending, _sut.Observe("the northem pass"));
        _time.Advance(TimeSpan.FromMilliseconds(800));

        Assert.Equal(StabilizerDecision.Stable, _sut.Observe("the northern pass"));
    }

    [Fact]
    public void Observe_CleanReadingReturnsAfterNoisyOne_IsStableWithoutWaiting()
    {
        // Real NFS Heat sequence while a subtitle faded in (2026-11-18 log).
        const string clean = "Now get rid of that laptop so they can't track us!";

        Assert.Equal(StabilizerDecision.Pending, _sut.Observe(clean));
        Assert.Equal(StabilizerDecision.Pending, _sut.Observe("' Now get rid of that laptop so they can't track us!'"));

        Assert.Equal(StabilizerDecision.Stable, _sut.Observe(clean));
    }

    [Fact]
    public void Observe_RandomSceneNoisePastMaxPending_NeverBecomesStable()
    {
        // Real NFS Heat log: with no subtitle on screen, OCR read 5-6 char fragments every tick.
        foreach (var noise in new[] { "Il 7a:", "rnw ;x", "ESP 4l", "k0 Tqz", "vv. mN" })
        {
            Assert.Equal(StabilizerDecision.Pending, _sut.Observe(noise));
            _time.Advance(TimeSpan.FromMilliseconds(800));
        }
    }

    [Theory]
    [InlineData("1 2 3 4")]
    [InlineData("240 km")]
    [InlineData("- | .")]
    public void Observe_FewerThanThreeLetters_ReturnsEmpty(string reading)
    {
        Assert.Equal(StabilizerDecision.Empty, _sut.Observe(reading));
    }

    [Fact]
    public void Observe_AlmostFinishedTypewriterLine_IsNotStableYet()
    {
        _sut.Observe("Gather your things");
        _time.Advance(TimeSpan.FromMilliseconds(200));

        Assert.Equal(StabilizerDecision.Pending, _sut.Observe("Gather your things."));
    }

    [Fact]
    public void Reset_AfterOneReading_SameReadingIsPendingAgain()
    {
        _sut.Observe("Gather your things.");
        _sut.Reset();

        Assert.Equal(StabilizerDecision.Pending, _sut.Observe("Gather your things."));
    }
}
