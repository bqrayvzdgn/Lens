using Lens.Core.Imaging;

namespace Lens.Core.Detection;

/// <summary>
/// Cheap pre-filter in front of OCR: shrinks each frame to a 32x8 grid of average luminance
/// and reports a change when any cell moved more than a threshold.
/// A max-cell test (not a mean) is used because a single changed word in a wide dialog box
/// only moves one or two cells; averaging over the whole grid would hide it.
/// </summary>
public sealed class FrameChangeDetector
{
    public const int GridColumns = 32;
    public const int GridRows = 8;

    private const int SampleStep = 2;

    private readonly int _cellThreshold;
    private byte[] _previous = new byte[GridColumns * GridRows];
    private byte[] _current = new byte[GridColumns * GridRows];
    private bool _hasPrevious;

    public FrameChangeDetector(int cellThreshold)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(cellThreshold, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(cellThreshold, 255);
        _cellThreshold = cellThreshold;
    }

    public bool HasChanged(Frame frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        if (frame.Width < GridColumns || frame.Height < GridRows)
        {
            throw new ArgumentException(
                $"Frame must be at least {GridColumns}x{GridRows} pixels.", nameof(frame));
        }

        ComputeGrid(frame, _current);

        var changed = !_hasPrevious || AnyCellExceedsThreshold(_previous, _current);

        (_previous, _current) = (_current, _previous);
        _hasPrevious = true;
        return changed;
    }

    /// <summary>Forget the previous frame, so the next one counts as changed.</summary>
    public void Reset() => _hasPrevious = false;

    private bool AnyCellExceedsThreshold(byte[] previous, byte[] current)
    {
        for (var i = 0; i < current.Length; i++)
        {
            if (Math.Abs(current[i] - previous[i]) > _cellThreshold)
            {
                return true;
            }
        }

        return false;
    }

    private static void ComputeGrid(Frame frame, byte[] grid)
    {
        for (var row = 0; row < GridRows; row++)
        {
            var y0 = row * frame.Height / GridRows;
            var y1 = Math.Max(y0 + 1, (row + 1) * frame.Height / GridRows);

            for (var column = 0; column < GridColumns; column++)
            {
                var x0 = column * frame.Width / GridColumns;
                var x1 = Math.Max(x0 + 1, (column + 1) * frame.Width / GridColumns);

                var sum = 0;
                var count = 0;
                for (var y = y0; y < y1; y += SampleStep)
                {
                    for (var x = x0; x < x1; x += SampleStep)
                    {
                        sum += frame.LuminanceAt(x, y);
                        count++;
                    }
                }

                grid[(row * GridColumns) + column] = (byte)(sum / count);
            }
        }
    }
}
