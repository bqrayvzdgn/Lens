namespace Lens.Core.Translation;

public sealed record CircuitBreakerOptions
{
    /// <summary>Consecutive <see cref="TranslationError.ServiceUnavailable"/> results before opening.</summary>
    public int FailureThreshold { get; init; } = 3;

    public TimeSpan OpenDuration { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Rate limiting opens the circuit at once and for longer, to stop provoking the service.</summary>
    public TimeSpan RateLimitOpenDuration { get; init; } = TimeSpan.FromMinutes(2);

    public void Validate()
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(FailureThreshold, 1);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(OpenDuration, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(RateLimitOpenDuration, TimeSpan.Zero);
    }
}

/// <summary>
/// Stops calling the service for a while after repeated failures or rate limiting,
/// so a blocked endpoint is not hammered on every new dialog line.
/// Not thread-safe: the pipeline calls it from a single loop.
/// </summary>
public sealed class CircuitBreakingTranslator : ITranslator
{
    private readonly ITranslator _inner;
    private readonly CircuitBreakerOptions _options;
    private readonly TimeProvider _time;
    private int _consecutiveFailures;

    public CircuitBreakingTranslator(ITranslator inner, CircuitBreakerOptions options, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(inner);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(time);
        options.Validate();

        _inner = inner;
        _options = options;
        _time = time;
    }

    /// <summary>When the circuit is open, the moment it will allow the next trial request.</summary>
    public DateTimeOffset? OpenUntil { get; private set; }

    public async Task<TranslationResult> TranslateAsync(string text, CancellationToken cancellationToken)
    {
        if (OpenUntil is { } until && _time.GetUtcNow() < until)
        {
            return TranslationResult.Failure(TranslationError.CircuitOpen);
        }

        var result = await _inner.TranslateAsync(text, cancellationToken).ConfigureAwait(false);

        switch (result.Error)
        {
            case null:
                _consecutiveFailures = 0;
                OpenUntil = null;
                break;

            case TranslationError.RateLimited:
                Open(_options.RateLimitOpenDuration);
                break;

            case TranslationError.ServiceUnavailable:
                _consecutiveFailures++;
                if (_consecutiveFailures >= _options.FailureThreshold)
                {
                    Open(_options.OpenDuration);
                }

                break;

            default:
                // InvalidResponse / TextTooLong are about this request, not the service's health.
                break;
        }

        return result;
    }

    private void Open(TimeSpan duration)
    {
        OpenUntil = _time.GetUtcNow() + duration;
        _consecutiveFailures = 0;
    }
}
