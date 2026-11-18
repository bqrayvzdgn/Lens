using System.ComponentModel;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Lens.Core.Imaging;
using Lens.Core.Pipeline;

namespace Lens.App.Capture;

/// <summary>
/// Copies a screen region with GDI. Windows marked WDA_EXCLUDEFROMCAPTURE (our overlay) are left out
/// by the compositor, so the game's own text is still captured underneath the subtitle.
/// The bitmap and pixel buffer are reused between captures.
/// </summary>
internal sealed class GdiRegionCapture : IFrameSource, IDisposable
{
    private readonly Lock _gate = new();
    private PixelRect? _region;
    private Bitmap? _bitmap;
    private Graphics? _graphics;
    private byte[] _buffer = [];

    public void SetRegion(PixelRect? region)
    {
        lock (_gate)
        {
            _region = region;
        }
    }

    public ValueTask<Frame?> CaptureAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            if (_region is not { } region)
            {
                return ValueTask.FromResult<Frame?>(null);
            }

            EnsureSurface(region.Width, region.Height);

            try
            {
                _graphics!.CopyFromScreen(region.X, region.Y, 0, 0, new Size(region.Width, region.Height),
                    CopyPixelOperation.SourceCopy);
            }
            catch (Win32Exception)
            {
                // The desktop is not capturable right now (UAC prompt, lock screen). Skip this tick.
                return ValueTask.FromResult<Frame?>(null);
            }

            CopyPixels(region.Width, region.Height);
            var stride = region.Width * Frame.BytesPerPixel;
            return ValueTask.FromResult<Frame?>(new Frame(region.Width, region.Height, stride, _buffer, region.X, region.Y));
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _graphics?.Dispose();
            _bitmap?.Dispose();
            _graphics = null;
            _bitmap = null;
        }
    }

    private void EnsureSurface(int width, int height)
    {
        if (_bitmap is not null && _bitmap.Width == width && _bitmap.Height == height)
        {
            return;
        }

        _graphics?.Dispose();
        _bitmap?.Dispose();
        _bitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        _graphics = Graphics.FromImage(_bitmap);
        _buffer = new byte[width * height * Frame.BytesPerPixel];
    }

    private void CopyPixels(int width, int height)
    {
        var data = _bitmap!.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadOnly,
            PixelFormat.Format32bppArgb);
        try
        {
            var rowBytes = width * Frame.BytesPerPixel;
            for (var y = 0; y < height; y++)
            {
                Marshal.Copy(data.Scan0 + (y * data.Stride), _buffer, y * rowBytes, rowBytes);
            }
        }
        finally
        {
            _bitmap.UnlockBits(data);
        }
    }
}
