using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Lens.App.Native;
using Lens.Core.Pipeline;

namespace Lens.App.Overlay;

/// <summary>
/// Click-through, never-focused subtitle window that covers the original dialog text in place: centered on it,
/// at least as large as it, font size matched to the original line height (from OCR).
///
/// The box is sized by measuring the Border/TextBlock that actually renders the text. An earlier version
/// measured with FormattedText, which uses different glyph rounding than the TextBlock's Display mode, so
/// some Turkish lines came out wider than measured and overflowed or wrapped at a different word.
///
/// Positioned in physical pixels with SetWindowPos (WPF's DIP coordinates drift on mixed-DPI setups)
/// and excluded from screen capture so we never OCR our own subtitle.
/// </summary>
public partial class OverlayWindow : Window
{
    private const double MinFontSize = 12;
    private const double MaxFontSize = 40;

    /// <summary>OCR line boxes span ascenders to descenders, roughly the font's em size.</summary>
    private const double FontSizePerLineHeight = 0.9;

    /// <summary>How far the box extends past the original text on each side (DIPs), so no English shows.</summary>
    private const double CoverMargin = 6;

    /// <summary>The Turkish line may be a little wider than the English one before it wraps.</summary>
    private const double WidthAllowance = 1.15;

    private const double MinTextWidth = 240;

    /// <summary>Upper limit for the text width, relative to the original text's centre and the screen.</summary>
    private const double MaxTextWidthFraction = 0.8;

    private readonly double _fadedOpacity;
    private nint _hwnd;
    private TextPlacement? _placement;

    public OverlayWindow(string fontFamily, double fadedOpacity)
    {
        InitializeComponent();
        SubtitleText.FontFamily = new FontFamily(fontFamily);
        _fadedOpacity = fadedOpacity;
    }

    /// <summary>False when Windows refused WDA_EXCLUDEFROMCAPTURE (then Lens would read its own subtitles).</summary>
    public bool IsCaptureExcluded { get; private set; }

    /// <summary>Creates the native window up front so capture exclusion is known at startup.</summary>
    public void Initialize() => new WindowInteropHelper(this).EnsureHandle();

    public void ShowSubtitle(string text, TextPlacement? placement)
    {
        if (placement is null)
        {
            return;
        }

        SubtitleText.Text = text;
        _placement = placement;
        Opacity = 1;
        if (!IsVisible)
        {
            Show();
        }

        // Re-applied every time: some borderless games make themselves topmost when focused.
        Layout();
    }

    public void FadeSubtitle()
    {
        if (IsVisible)
        {
            Opacity = _fadedOpacity;
        }
    }

    public void HideSubtitle()
    {
        if (IsVisible)
        {
            Hide();
        }
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;

        var style = NativeMethods.GetWindowLongPtr(_hwnd, NativeMethods.GwlExStyle);
        var clickThrough = NativeMethods.WsExTransparent | NativeMethods.WsExLayered
            | NativeMethods.WsExNoActivate | NativeMethods.WsExToolWindow;
        NativeMethods.SetWindowLongPtr(_hwnd, NativeMethods.GwlExStyle, (nint)((long)style | clickThrough));

        IsCaptureExcluded = NativeMethods.SetWindowDisplayAffinity(_hwnd, NativeMethods.WdaExcludeFromCapture);
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        // WPF resizes the window to its own suggestion on a DPI change; lay it out again.
        if (IsVisible)
        {
            Layout();
        }
    }

    private void Layout()
    {
        if (_placement is not { } placement || _hwnd == 0 || string.IsNullOrEmpty(SubtitleText.Text))
        {
            return;
        }

        var dpi = VisualTreeHelper.GetDpi(this);
        var original = placement.Bounds;

        SubtitleText.FontSize = Math.Clamp(
            placement.LineHeight * FontSizePerLineHeight / dpi.DpiScaleY, MinFontSize, MaxFontSize);

        // Wrap width: a bit wider than the English line, never wider than most of the screen.
        var screenWidth = SystemParameters.PrimaryScreenWidth;
        var preferred = Math.Max(original.Width / dpi.DpiScaleX * WidthAllowance, MinTextWidth);
        SubtitleText.MaxWidth = Math.Min(preferred, screenWidth * MaxTextWidthFraction);

        // Cover at least the original text plus a margin, so no English shows around the edges.
        Panel.MinWidth = (original.Width / dpi.DpiScaleX) + (2 * CoverMargin);
        Panel.MinHeight = (original.Height / dpi.DpiScaleY) + (2 * CoverMargin);

        // Measure the element that renders the text: what we measure is exactly what gets drawn.
        Panel.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var desired = Panel.DesiredSize;
        Width = desired.Width;
        Height = desired.Height;

        var width = (int)Math.Ceiling(desired.Width * dpi.DpiScaleX);
        var height = (int)Math.Ceiling(desired.Height * dpi.DpiScaleY);

        // Centered on the original text, so the Turkish replaces it in place.
        var left = original.X + (original.Width / 2) - (width / 2);
        var top = original.Y + (original.Height / 2) - (height / 2);

        NativeMethods.SetWindowPos(_hwnd, NativeMethods.HwndTopmost, left, top, width, height,
            NativeMethods.SwpNoActivate | NativeMethods.SwpShowWindow);
    }
}
