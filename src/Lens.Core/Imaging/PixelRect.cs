using System.Text.Json.Serialization;

namespace Lens.Core.Imaging;

/// <summary>A screen rectangle in physical (device) pixels, independent of DPI scaling.</summary>
public readonly record struct PixelRect(int X, int Y, int Width, int Height)
{
    /// <summary>Smallest region the change detector's grid can sample.</summary>
    public const int MinWidth = 64;

    public const int MinHeight = 16;

    [JsonIgnore]
    public bool IsLargeEnough => Width >= MinWidth && Height >= MinHeight;

    /// <summary>Builds a rectangle from two corners given in any order.</summary>
    public static PixelRect FromCorners(int x1, int y1, int x2, int y2) =>
        new(Math.Min(x1, x2), Math.Min(y1, y2), Math.Abs(x2 - x1), Math.Abs(y2 - y1));
}
