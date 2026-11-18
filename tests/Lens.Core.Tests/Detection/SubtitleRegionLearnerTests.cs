using Lens.Core.Detection;
using Lens.Core.Imaging;
using Microsoft.Extensions.Time.Testing;

namespace Lens.Core.Tests.Detection;

public class SubtitleRegionLearnerTests
{
    // A 1920x1080 borderless game on the primary monitor.
    private static readonly PixelRect Client = new(0, 0, 1920, 1080);

    // Where NFS Heat drew "You expect Mercer's buddies to play fair?" (approximate, 1080p).
    private static readonly PixelRect SubtitleLine = new(560, 960, 800, 36);

    private readonly FakeTimeProvider _time = new();

    [Fact]
    public void RegionFor_NothingLearned_ReturnsLowerMiddleSearchArea()
    {
        var sut = new SubtitleRegionLearner(_time, TimeSpan.FromMinutes(2), learned: null);

        var region = sut.RegionFor(Client);

        Assert.Equal(new PixelRect(192, 648, 1536, 400), region);
    }

    [Fact]
    public void Observe_FirstLine_DoesNotNarrowYet()
    {
        var sut = new SubtitleRegionLearner(_time, TimeSpan.FromMinutes(2), learned: null);

        Assert.False(sut.Observe(Client, SubtitleLine, lineHeight: 36));
        Assert.Null(sut.Band);
    }

    [Fact]
    public void Observe_TwoLines_NarrowsToBandAroundThem()
    {
        var sut = new SubtitleRegionLearner(_time, TimeSpan.FromMinutes(2), learned: null);

        sut.Observe(Client, SubtitleLine, lineHeight: 36);
        Assert.True(sut.Observe(Client, SubtitleLine with { Y = 930, Height = 70 }, lineHeight: 35));

        var region = sut.RegionFor(Client);
        Assert.True(region.Height < 250, $"band should be narrow, was {region.Height}px");
        Assert.True(region.Y <= 930 && region.Y + region.Height >= 1000, "band must contain both lines");
    }

    [Fact]
    public void Observe_BandStaysInsideSearchArea()
    {
        var sut = new SubtitleRegionLearner(_time, TimeSpan.FromMinutes(2), learned: null);

        sut.Observe(Client, new PixelRect(500, 1030, 900, 30), lineHeight: 30);
        sut.Observe(Client, new PixelRect(500, 1030, 900, 30), lineHeight: 30);

        Assert.True(sut.Band!.Bottom <= SubtitleRegionLearner.SearchBottom);
    }

    [Fact]
    public void RegionFor_NoDialogForForgetPeriod_SearchesWideAgain()
    {
        var sut = new SubtitleRegionLearner(_time, TimeSpan.FromMinutes(2), new SubtitleBand(0.85, 0.95));

        _time.Advance(TimeSpan.FromMinutes(2));

        Assert.Equal(400, sut.RegionFor(Client).Height);
        Assert.Null(sut.Band);
    }

    [Fact]
    public void Constructor_SavedBand_IsUsedImmediately()
    {
        var sut = new SubtitleRegionLearner(_time, TimeSpan.FromMinutes(2), new SubtitleBand(0.85, 0.95));

        var region = sut.RegionFor(Client);

        Assert.Equal(918, region.Y);
        Assert.Equal(108, region.Height);
    }

    [Fact]
    public void RegionFor_WindowedGameNotAtOrigin_IsRelativeToClientArea()
    {
        var sut = new SubtitleRegionLearner(_time, TimeSpan.FromMinutes(2), learned: null);

        var region = sut.RegionFor(new PixelRect(100, 50, 1280, 720));

        Assert.Equal(new PixelRect(228, 482, 1024, 267), region);
    }
}
