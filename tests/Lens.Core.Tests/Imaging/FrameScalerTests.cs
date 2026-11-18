using Lens.Core.Imaging;

namespace Lens.Core.Tests.Imaging;

public class FrameScalerTests
{
    [Fact]
    public void Upscale2x_WithinLimit_DoublesSizeAndDuplicatesPixels()
    {
        var source = TestFrames.Build(2, 1, (x, _) => x == 0 ? (byte)10 : (byte)200);

        var scaled = FrameScaler.Upscale2x(source, maxDimension: 100);

        Assert.Equal(4, scaled.Width);
        Assert.Equal(2, scaled.Height);
        Assert.Equal([10, 10, 200, 200], Row(scaled, 0));
        Assert.Equal([10, 10, 200, 200], Row(scaled, 1));
    }

    [Fact]
    public void Upscale2x_WouldExceedMaxDimension_ReturnsSourceUnchanged()
    {
        var source = TestFrames.Solid(600, 100, 50);

        var scaled = FrameScaler.Upscale2x(source, maxDimension: 1000);

        Assert.Same(source, scaled);
    }

    [Fact]
    public void Upscale2x_SourceWithRowPadding_IgnoresPadding()
    {
        // 1x2 frame, stride 8 (4 bytes of padding per row).
        byte[] pixels = [1, 1, 1, 255, 99, 99, 99, 99, 2, 2, 2, 255, 99, 99, 99, 99];
        var source = new Frame(1, 2, 8, pixels);

        var scaled = FrameScaler.Upscale2x(source, maxDimension: 10);

        Assert.Equal([1, 1], Row(scaled, 0));
        Assert.Equal([2, 2], Row(scaled, 2));
    }

    private static byte[] Row(Frame frame, int y) =>
        Enumerable.Range(0, frame.Width).Select(x => frame.LuminanceAt(x, y)).ToArray();
}
