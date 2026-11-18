using System.Windows.Threading;
using Lens.Core.Imaging;
using Lens.Core.Pipeline;

namespace Lens.App.Overlay;

/// <summary>
/// Bridges the pipeline (background loop) to the overlay window (UI thread) and applies the user's
/// show/hide toggle and pause on top of what the pipeline asks for.
/// </summary>
internal sealed class OverlaySink : IOverlaySink
{
    private enum PipelineState
    {
        Hidden,
        Shown,
        Faded,
    }

    private readonly OverlayWindow _window;
    private readonly Dispatcher _dispatcher;
    private readonly Lock _gate = new();

    private PipelineState _state = PipelineState.Hidden;
    private string? _text;
    private TextPlacement? _placement;
    private bool _userVisible = true;
    private bool _paused;

    public OverlaySink(OverlayWindow window, Dispatcher dispatcher)
    {
        _window = window;
        _dispatcher = dispatcher;
    }

    public bool IsUserVisible
    {
        get
        {
            lock (_gate)
            {
                return _userVisible;
            }
        }
    }

    public void Show(string text, TextPlacement? placement) => Update(() =>
    {
        _state = PipelineState.Shown;
        _text = text;
        _placement = placement;
    });

    public void Fade() => Update(() =>
    {
        if (_state == PipelineState.Shown)
        {
            _state = PipelineState.Faded;
        }
    });

    public void Hide() => Update(() => _state = PipelineState.Hidden);

    public void SetUserVisible(bool visible) => Update(() => _userVisible = visible);

    public void SetPaused(bool paused) => Update(() => _paused = paused);

    private void Update(Action change)
    {
        PipelineState state;
        string? text;
        TextPlacement? placement;
        bool suppressed;

        lock (_gate)
        {
            change();
            state = _state;
            text = _text;
            placement = _placement;
            suppressed = !_userVisible || _paused;
        }

        _dispatcher.BeginInvoke(() =>
        {
            if (suppressed || state == PipelineState.Hidden || text is null)
            {
                _window.HideSubtitle();
                return;
            }

            _window.ShowSubtitle(text, placement);
            if (state == PipelineState.Faded)
            {
                _window.FadeSubtitle();
            }
        });
    }
}
