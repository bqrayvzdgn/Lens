namespace Lens.Core.Imaging;

public static class FrameScaler
{
    /// <summary>
    /// Doubles the frame with nearest-neighbour sampling. Small game fonts OCR noticeably better
    /// at 2x, and pixel duplication is cheap and keeps edges sharp.
    /// Returns the original frame when 2x would exceed <paramref name="maxDimension"/>.
    /// </summary>
    public static Frame Upscale2x(Frame source, int maxDimension)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxDimension, 1);

        var width = source.Width * 2;
        var height = source.Height * 2;
        if (width > maxDimension || height > maxDimension)
        {
            return source;
        }

        var stride = width * Frame.BytesPerPixel;
        var target = new byte[stride * height];
        var src = source.Bgra.Span;

        for (var y = 0; y < source.Height; y++)
        {
            var sourceRow = src.Slice(y * source.Stride, source.Width * Frame.BytesPerPixel);
            var targetRow = target.AsSpan(y * 2 * stride, stride);

            for (var x = 0; x < source.Width; x++)
            {
                var pixel = sourceRow.Slice(x * Frame.BytesPerPixel, Frame.BytesPerPixel);
                pixel.CopyTo(targetRow[(x * 2 * Frame.BytesPerPixel)..]);
                pixel.CopyTo(targetRow[(((x * 2) + 1) * Frame.BytesPerPixel)..]);
            }

            targetRow.CopyTo(target.AsSpan(((y * 2) + 1) * stride, stride));
        }

        return new Frame(width, height, stride, target);
    }
}
