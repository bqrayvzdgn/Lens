using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;
using Lens.App.Native;
using Lens.App.Settings;

namespace Lens.App.Tray;

/// <summary>System tray icon and menu (WinForms NotifyIcon; WPF has none). User-facing text is Turkish.</summary>
internal sealed class TrayIcon : IDisposable
{
    private readonly NotifyIcon _icon;
    private readonly ContextMenuStrip _menu;
    private readonly Icon _iconImage;
    private readonly ToolStripMenuItem _toggleItem;
    private readonly ToolStripMenuItem _pauseItem;

    public TrayIcon(HotkeySettings hotkeys)
    {
        ArgumentNullException.ThrowIfNull(hotkeys);

        _menu = new ContextMenuStrip();
        _menu.Items.Add(new ToolStripMenuItem($"Bu oyunda aç/kapat: oyundayken {hotkeys.ToggleGame}", null,
            (_, _) => ToggleGameRequested?.Invoke()));
        _toggleItem = new ToolStripMenuItem($"Alt yazıyı gizle ({hotkeys.ToggleOverlay})", null,
            (_, _) => ToggleOverlayRequested?.Invoke());
        _pauseItem = new ToolStripMenuItem($"Duraklat ({hotkeys.Pause})", null, (_, _) => PauseRequested?.Invoke());
        _menu.Items.Add(_toggleItem);
        _menu.Items.Add(_pauseItem);
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(new ToolStripMenuItem("Ayar klasörünü aç", null, (_, _) => OpenFolderRequested?.Invoke()));
        _menu.Items.Add(new ToolStripMenuItem("Çıkış", null, (_, _) => ExitRequested?.Invoke()));

        _iconImage = CreateIcon();
        _icon = new NotifyIcon
        {
            Icon = _iconImage,
            Text = "Lens - Türkçe alt yazı",
            ContextMenuStrip = _menu,
            Visible = true,
        };
    }

    public event Action? ToggleGameRequested;

    public event Action? ToggleOverlayRequested;

    public event Action? PauseRequested;

    public event Action? OpenFolderRequested;

    public event Action? ExitRequested;

    public void SetOverlayVisible(bool visible) =>
        _toggleItem.Text = (visible ? "Alt yazıyı gizle" : "Alt yazıyı göster") + Suffix(_toggleItem.Text ?? string.Empty);

    public void SetPaused(bool paused) =>
        _pauseItem.Text = (paused ? "Devam et" : "Duraklat") + Suffix(_pauseItem.Text ?? string.Empty);

    public void ShowInfo(string title, string text) => _icon.ShowBalloonTip(4000, title, text, ToolTipIcon.Info);

    public void ShowWarning(string title, string text) => _icon.ShowBalloonTip(6000, title, text, ToolTipIcon.Warning);

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        _menu.Dispose();
        _iconImage.Dispose();
    }

    /// <summary>Keeps the " (Ctrl+Shift+..)" part of a menu label.</summary>
    private static string Suffix(string label)
    {
        var index = label.LastIndexOf(" (", StringComparison.Ordinal);
        return index >= 0 ? label[index..] : string.Empty;
    }

    /// <summary>Draws a simple "L" badge so the app needs no .ico asset.</summary>
    private static Icon CreateIcon()
    {
        using var bitmap = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            using var background = new SolidBrush(Color.FromArgb(255, 255, 200, 87));
            g.FillEllipse(background, 1, 1, 30, 30);
            using var font = new Font("Segoe UI", 17, System.Drawing.FontStyle.Bold, GraphicsUnit.Pixel);
            using var ink = new SolidBrush(Color.FromArgb(255, 20, 18, 28));
            using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString("L", font, ink, new RectangleF(0, 0, 32, 32), format);
        }

        var handle = bitmap.GetHicon();
        try
        {
            using var temporary = Icon.FromHandle(handle);
            return (Icon)temporary.Clone();
        }
        finally
        {
            NativeMethods.DestroyIcon(handle);
        }
    }
}
