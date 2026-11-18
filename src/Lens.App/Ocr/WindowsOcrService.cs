using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Lens.Core.Imaging;
using Lens.Core.Pipeline;
using OcrLine = Lens.Core.Text.OcrLine;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace Lens.App.Ocr;

/// <summary>Built-in Windows OCR: free, offline, needs the language's OCR pack installed.</summary>
internal sealed class WindowsOcrService : ITextRecognizer
{
    private readonly OcrEngine _engine;
    private readonly bool _upscale;

    private WindowsOcrService(OcrEngine engine, bool upscale)
    {
        _engine = engine;
        _upscale = upscale;
    }

    /// <exception cref="InvalidOperationException">The OCR language pack is not installed.</exception>
    public static WindowsOcrService Create(string languageTag, bool upscale)
    {
        var language = new Language(languageTag);
        if (!OcrEngine.IsLanguageSupported(language))
        {
            throw new InvalidOperationException($"Windows OCR language '{languageTag}' is not installed.");
        }

        var engine = OcrEngine.TryCreateFromLanguage(language)
            ?? throw new InvalidOperationException($"Windows OCR engine for '{languageTag}' could not be created.");

        return new WindowsOcrService(engine, upscale);
    }

    public async Task<IReadOnlyList<OcrLine>> RecognizeAsync(Frame frame, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(frame);

        var maxDimension = (int)OcrEngine.MaxImageDimension;
        var input = _upscale ? FrameScaler.Upscale2x(frame, maxDimension) : frame;
        if (input.Width > maxDimension || input.Height > maxDimension)
        {
            return [];
        }

        // Word boxes come back in the (possibly upscaled) image's pixels; map them back to the region.
        var scale = (double)input.Width / frame.Width;

        using var bitmap = SoftwareBitmap.CreateCopyFromBuffer(
            ToBuffer(input), BitmapPixelFormat.Bgra8, input.Width, input.Height, BitmapAlphaMode.Premultiplied);

        var result = await _engine.RecognizeAsync(bitmap).AsTask(cancellationToken).ConfigureAwait(false);

        var lines = new List<OcrLine>(result.Lines.Count);
        foreach (var line in result.Lines)
        {
            if (line.Words.Count == 0)
            {
                continue;
            }

            var left = line.Words.Min(word => word.BoundingRect.X);
            var top = line.Words.Min(word => word.BoundingRect.Y);
            var right = line.Words.Max(word => word.BoundingRect.X + word.BoundingRect.Width);
            var bottom = line.Words.Max(word => word.BoundingRect.Y + word.BoundingRect.Height);

            lines.Add(new OcrLine(line.Text, new PixelRect(
                (int)(left / scale),
                (int)(top / scale),
                (int)Math.Ceiling((right - left) / scale),
                (int)Math.Ceiling((bottom - top) / scale))));
        }

        return lines;
    }

    private static Windows.Storage.Streams.IBuffer ToBuffer(Frame frame)
    {
        var length = frame.Width * frame.Height * Frame.BytesPerPixel;

        if (frame.Stride == frame.Width * Frame.BytesPerPixel
            && MemoryMarshal.TryGetArray(frame.Bgra, out var segment)
            && segment.Array is not null)
        {
            return segment.Array.AsBuffer(segment.Offset, length);
        }

        // Padded rows: repack tightly, as SoftwareBitmap expects.
        var packed = new byte[length];
        var rowBytes = frame.Width * Frame.BytesPerPixel;
        for (var y = 0; y < frame.Height; y++)
        {
            frame.Bgra.Span.Slice(y * frame.Stride, rowBytes).CopyTo(packed.AsSpan(y * rowBytes));
        }

        return packed.AsBuffer();
    }
}
