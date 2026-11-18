using Lens.Core.Imaging;

namespace Lens.Core.Tests.Imaging;

internal static class TestFrames
{
    public static Frame Solid(int width, int height, byte gray) =>
        Build(width, height, (_, _) => gray);

    /// <summary>A solid frame with a filled rectangle, standing in for a word of dialog text.</summary>
    public static Frame WithBlock(int width, int height, byte background, byte block, PixelRect area) =>
        Build(width, height, (x, y) =>
            x >= area.X && x < area.X + area.Width && y >= area.Y && y < area.Y + area.Height ? block : background);

    public static Frame Build(int width, int height, Func<int, int, byte> grayAt)
    {
        var stride = width * Frame.BytesPerPixel;
        var pixels = new byte[stride * height];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var gray = grayAt(x, y);
                var offset = (y * stride) + (x * Frame.BytesPerPixel);
                pixels[offset] = gray;
                pixels[offset + 1] = gray;
                pixels[offset + 2] = gray;
                pixels[offset + 3] = 255;
            }
        }

        return new Frame(width, height, stride, pixels);
    }
}
