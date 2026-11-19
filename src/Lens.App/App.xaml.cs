using System.Diagnostics;
using System.Net.Http;
using System.Windows;
using System.Windows.Threading;
using Lens.App.Capture;
using Lens.App.Input;
using Lens.App.Logging;
using Lens.App.Native;
using Lens.App.Ocr;
using Lens.App.Overlay;
using Lens.App.Profiles;
using Lens.App.Settings;
using Lens.App.Tray;
using Lens.Core.Translation;
using Lens.Translation.Onnx;

namespace Lens.App;

/// <summary>Composition root: builds every component by hand (no DI container) and wires hotkeys and tray.</summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable",
    Justification = "Application lifetime equals process lifetime; ExitAsync disposes everything before Shutdown.")]
public partial class App : Application
{
    private const string MessageTitle = "Lens";

    private static readonly HashSet<string> NotAGame = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer", "ShellExperienceHost", "StartMenuExperienceHost", "SearchHost",
    };

    private Mutex? _singleInstance;
    private FileLog? _log;
    private MarianOnnxTranslator? _onnx;
    private GdiRegionCapture? _capture;
    private OverlaySink? _overlay;
    private GlobalHotkeys? _hotkeys;
    private TrayIcon? _tray;
    private LensController? _controller;
    private ForegroundProcess? _foreground;
    private LensSettings? _settings;
    private bool _toggling;
    private bool _exiting;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstance = new Mutex(initiallyOwned: true, "Lens.SingleInstance.v1", out var isFirstInstance);
        if (!isFirstInstance)
        {
            MessageBox.Show("Lens zaten çalışıyor (sistem tepsisine bak).", MessageTitle);
            Shutdown(0);
            return;
        }

        try
        {
            await StartAsync();
        }
#pragma warning disable CA1031 // Startup failures are shown to the user instead of crashing silently.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            _log?.Error("startup.failed", ex);
            MessageBox.Show($"Lens başlatılamadı:{Environment.NewLine}{Environment.NewLine}{ex.Message}", MessageTitle,
                MessageBoxButton.OK, MessageBoxImage.Error);
            await ExitAsync(exitCode: 1);
        }
    }

    private async Task StartAsync()
    {
        _settings = await SettingsStore.LoadOrCreateAsync(LensPaths.SettingsFile, CancellationToken.None);
        _log = new FileLog(LensPaths.LogsDirectory);
        _log.Info("startup", ("settings", LensPaths.SettingsFile), ("os", Environment.OSVersion.VersionString));

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        TaskScheduler.UnobservedTaskException += (_, args) => _log.Error("task.unobserved", args.Exception);

        WindowsOcrService ocr;
        try
        {
            ocr = WindowsOcrService.Create(_settings.OcrLanguage, _settings.OcrUpscale);
        }
        catch (InvalidOperationException ex)
        {
            throw new InvalidOperationException(
                $"Windows'ta '{_settings.OcrLanguage}' OCR dil paketi yok. Ayarlar > Saat ve dil > Dil bölümünden İngilizce dilini ekleyip tekrar dene. ({ex.Message})",
                ex);
        }

        var modelDirectory = _settings.ModelDirectory ?? LensPaths.DefaultModelDirectory;
        var missing = MarianOnnxTranslator.FindMissingFiles(modelDirectory);
        if (missing.Count > 0)
        {
            throw new InvalidOperationException(
                $"Çeviri modeli bulunamadı ({modelDirectory}). README'deki model indirme adımını çalıştır. Eksik dosyalar: {string.Join(", ", missing)}");
        }

        // Loading ~530 MB of model takes a few seconds; keep the UI thread free.
        var threads = _settings.TranslatorThreads;
        var spinning = _settings.TranslatorSpinning;
        var loadTimer = Stopwatch.StartNew();
        _onnx = await Task.Run(() => MarianOnnxTranslator.Load(modelDirectory, threads, allowSpinning: spinning));
        var warmUp = await _onnx.TranslateAsync("Hello there.", CancellationToken.None);
        _log.Info("translator.loaded", ("model", modelDirectory), ("threads", threads), ("spinning", spinning),
            ("loadMs", loadTimer.ElapsedMilliseconds), ("warmUpOk", warmUp.IsSuccess));

        var translator = new CircuitBreakingTranslator(_onnx, new CircuitBreakerOptions(), TimeProvider.System);

        var overlayWindow = new OverlayWindow(_settings.FontFamily, _settings.FadedOpacity);
        overlayWindow.Initialize();
        _log.Info("overlay.capture_exclusion", ("active", overlayWindow.IsCaptureExcluded));
        _overlay = new OverlaySink(overlayWindow, Dispatcher);

        _capture = new GdiRegionCapture();
        _foreground = new ForegroundProcess();
        var profiles = await GameProfileStore.LoadAsync(LensPaths.ProfilesDirectory, _log, CancellationToken.None);

        _controller = new LensController(_settings, _log, _foreground, profiles, _capture, ocr, translator, _overlay,
            TimeProvider.System);
        _controller.Warning += (title, text) => Dispatcher.BeginInvoke(() => _tray?.ShowWarning(title, text));

        _tray = new TrayIcon(_settings.Hotkeys);
        _tray.ToggleGameRequested += OnToggleGame;
        _tray.ToggleOverlayRequested += ToggleOverlay;
        _tray.PauseRequested += TogglePause;
        _tray.OpenFolderRequested += OpenSettingsFolder;
        _tray.ExitRequested += OnExit;

        RegisterHotkeys(_settings.Hotkeys);

        if (!overlayWindow.IsCaptureExcluded)
        {
            _tray.ShowWarning("Alt yazı ekran yakalamadan gizlenemedi",
                "Windows bu özelliği reddetti; Lens kendi alt yazısını okuyabilir. Log dosyasına bak.");
        }

        _controller.Start();
        _tray.ShowInfo("Lens çalışıyor",
            $"Yeni bir oyunda bir kez {_settings.Hotkeys.ToggleGame} bas; alt yazıyı Lens kendisi bulur. Oyun kenarlıksız pencere modunda olmalı.");
    }

    private void RegisterHotkeys(HotkeySettings hotkeys)
    {
        _hotkeys = new GlobalHotkeys();
        var failed = new List<string>();

        if (!_hotkeys.TryRegister(hotkeys.ToggleGame, OnToggleGame))
        {
            failed.Add(hotkeys.ToggleGame);
        }

        if (!_hotkeys.TryRegister(hotkeys.ToggleOverlay, ToggleOverlay))
        {
            failed.Add(hotkeys.ToggleOverlay);
        }

        if (!_hotkeys.TryRegister(hotkeys.Pause, TogglePause))
        {
            failed.Add(hotkeys.Pause);
        }

        if (failed.Count > 0)
        {
            _log!.Warn("hotkeys.register_failed", ("gestures", string.Join(",", failed)));
            _tray!.ShowWarning("Kısayol kaydedilemedi",
                $"Başka bir uygulama kullanıyor olabilir: {string.Join(", ", failed)}. settings.json'dan değiştirebilirsin.");
        }
    }

    private async void OnToggleGame()
    {
        try
        {
            await ToggleGameAsync();
        }
#pragma warning disable CA1031 // UI event handler: report instead of crashing the app.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            _log?.Error("game.toggle_failed", ex);
            _tray?.ShowWarning("İşlem yapılamadı", ex.Message);
        }
    }

    /// <summary>Turns Lens on/off for the game in the foreground. No region to draw: subtitles are found automatically.</summary>
    private async Task ToggleGameAsync()
    {
        if (_toggling || _controller is null || _foreground is null)
        {
            return;
        }

        var game = _foreground.GetName();
        var self = Environment.ProcessPath is { } path ? Path.GetFileNameWithoutExtension(path) : null;
        if (game is null || NotAGame.Contains(game) || string.Equals(game, self, StringComparison.OrdinalIgnoreCase))
        {
            _tray!.ShowInfo("Önce oyuna geç",
                $"Oyun penceresi öndeyken {_settings!.Hotkeys.ToggleGame} kısayoluna bas.");
            return;
        }

        _toggling = true;
        try
        {
            var enabled = await _controller.ToggleGameAsync(game, CancellationToken.None);
            if (enabled)
            {
                _tray!.ShowInfo("Lens açıldı", $"{game}: alt yazılar otomatik bulunup Türkçeye çevrilecek.");
            }
            else
            {
                _tray!.ShowInfo("Lens kapatıldı", $"{game} için çeviri kapatıldı. Tekrar açmak için yine {_settings!.Hotkeys.ToggleGame}.");
            }
        }
        finally
        {
            _toggling = false;
        }
    }

    private void ToggleOverlay()
    {
        if (_overlay is null)
        {
            return;
        }

        var visible = !_overlay.IsUserVisible;
        _overlay.SetUserVisible(visible);
        _tray?.SetOverlayVisible(visible);
    }

    private void TogglePause()
    {
        if (_controller is null)
        {
            return;
        }

        var paused = !_controller.IsPaused;
        _controller.SetPaused(paused);
        _tray?.SetPaused(paused);
    }

    private static void OpenSettingsFolder()
    {
        Directory.CreateDirectory(LensPaths.Root);
        using var _ = Process.Start(new ProcessStartInfo { FileName = LensPaths.Root, UseShellExecute = true });
    }

    private async void OnExit()
    {
        try
        {
            await ExitAsync(exitCode: 0);
        }
#pragma warning disable CA1031 // Shut down even if cleanup fails.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            _log?.Error("shutdown.failed", ex);
            Shutdown(1);
        }
    }

    private async Task ExitAsync(int exitCode)
    {
        if (_exiting)
        {
            return;
        }

        _exiting = true;
        if (_controller is not null)
        {
            await _controller.StopAsync();
            _controller.Dispose();
        }

        _hotkeys?.Dispose();
        _tray?.Dispose();
        _capture?.Dispose();
        _onnx?.Dispose();
        _log?.Info("shutdown");
        _log?.Dispose();
        _singleInstance?.ReleaseMutex();
        _singleInstance?.Dispose();
        Shutdown(exitCode);
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        _log?.Error("ui.unhandled", e.Exception);
        _tray?.ShowWarning("Beklenmeyen hata", e.Exception.Message);
        e.Handled = true;
    }
}
