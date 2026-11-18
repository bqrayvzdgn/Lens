namespace Lens.Core.Imaging;

/// <summary>
/// A captured region as raw 32-bit BGRA pixels (Windows' native capture layout).
/// The pixel buffer may be reused by the capturer, so a frame is only valid until the next capture.
/// </summary>
public sealed class Frame
{
    public const int BytesPerPixel = 4;

    /// <param name="originX">Screen X (physical pixels) of the frame's top-left corner.</param>
    /// <param name="originY">Screen Y (physical pixels) of the frame's top-left corner.</param>
    public Frame(int width, int height, int stride, ReadOnlyMemory<byte> bgra, int originX = 0, int originY = 0)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(width, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(height, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(stride, width * BytesPerPixel);
        ArgumentOutOfRangeException.ThrowIfLessThan(bgra.Length, stride * height);

        Width = width;
        Height = height;
        Stride = stride;
        Bgra = bgra;
        OriginX = originX;
        OriginY = originY;
    }

    /// <summary>Where this frame was captured on screen, so OCR positions can be turned into screen positions.</summary>
    public int OriginX { get; }

    public int OriginY { get; }

    public int Width { get; }

    public int Height { get; }

    /// <summary>Bytes per row, including any padding.</summary>
    public int Stride { get; }

    public ReadOnlyMemory<byte> Bgra { get; }

    /// <summary>Rec. 601 luma of the pixel at (x, y), 0..255.</summary>
    public byte LuminanceAt(int x, int y)
    {
        var offset = (y * Stride) + (x * BytesPerPixel);
        var pixel = Bgra.Span.Slice(offset, 3);
        return (byte)(((pixel[2] * 299) + (pixel[1] * 587) + (pixel[0] * 114)) / 1000);
    }
}
