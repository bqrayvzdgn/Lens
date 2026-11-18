using Lens.Core.Detection;
using Lens.Core.Imaging;
using Lens.Core.Tests.Imaging;

namespace Lens.Core.Tests.Detection;

public class FrameChangeDetectorTests
{
    private const int Width = 800;
    private const int Height = 150;

    private readonly FrameChangeDetector _sut = new(cellThreshold: 12);

    [Fact]
    public void HasChanged_FirstFrame_ReturnsTrue()
    {
        Assert.True(_sut.HasChanged(TestFrames.Solid(Width, Height, 30)));
    }

    [Fact]
    public void HasChanged_IdenticalFrame_ReturnsFalse()
    {
        _sut.HasChanged(TestFrames.Solid(Width, Height, 30));

        Assert.False(_sut.HasChanged(TestFrames.Solid(Width, Height, 30)));
    }

    [Fact]
    public void HasChanged_SmallBrightnessNoise_ReturnsFalse()
    {
        _sut.HasChanged(TestFrames.Solid(Width, Height, 30));

        Assert.False(_sut.HasChanged(TestFrames.Solid(Width, Height, 38)));
    }

    [Fact]
    public void HasChanged_OneNewWordInWideBox_ReturnsTrue()
    {
        _sut.HasChanged(TestFrames.Solid(Width, Height, 30));

        // A 40x20 "word" covers only a couple of the 256 grid cells.
        var withWord = TestFrames.WithBlock(Width, Height, 30, 220, new PixelRect(500, 60, 40, 20));

        Assert.True(_sut.HasChanged(withWord));
    }

    [Fact]
    public void Reset_AfterIdenticalFrames_NextFrameCountsAsChanged()
    {
        _sut.HasChanged(TestFrames.Solid(Width, Height, 30));
        _sut.Reset();

        Assert.True(_sut.HasChanged(TestFrames.Solid(Width, Height, 30)));
    }

    [Fact]
    public void HasChanged_FrameSmallerThanGrid_Throws()
    {
        Assert.Throws<ArgumentException>(() => _sut.HasChanged(TestFrames.Solid(10, 4, 0)));
    }
}
