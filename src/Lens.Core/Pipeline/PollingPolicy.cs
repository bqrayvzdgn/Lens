namespace Lens.Core.Pipeline;

/// <summary>
/// How long to wait before the next tick, based on what the last tick saw.
/// Measured on NFS Heat (2026-11-18): after the first clean reading, a line waited one full tick (~100 ms)
/// just to be confirmed, so ticks are faster while a line is settling. With no dialog on screen the moving
/// scene made OCR run on every tick for nothing, so ticks are slower then.
/// </summary>
public sealed record PollingPolicy
{
    /// <summary>A line is settling or its end is being confirmed.</summary>
    public TimeSpan Settling { get; init; } = TimeSpan.FromMilliseconds(50);

    /// <summary>Dialog is on screen or was recently.</summary>
    public TimeSpan Active { get; init; } = TimeSpan.FromMilliseconds(100);

    /// <summary>No dialog for longer than <see cref="IdleAfter"/>.</summary>
    public TimeSpan Idle { get; init; } = TimeSpan.FromMilliseconds(250);

    /// <summary>The game is not in the foreground, or no game is active.</summary>
    public TimeSpan Inactive { get; init; } = TimeSpan.FromMilliseconds(500);

    public TimeSpan IdleAfter { get; init; } = TimeSpan.FromSeconds(3);

    /// <summary>True when the outcome means dialog text is on screen right now.</summary>
    public static bool IsDialogActivity(TickOutcome outcome) => outcome is
        TickOutcome.Pending or TickOutcome.NoiseIgnored or TickOutcome.Restored or
        TickOutcome.CacheHit or TickOutcome.Translated or TickOutcome.TranslationFailed or TickOutcome.Lingering;

    /// <param name="outcome">Result of the tick that just ran; null when no game session is active.</param>
    /// <param name="sinceLastDialog">Time since a tick last saw dialog activity.</param>
    public TimeSpan NextInterval(TickOutcome? outcome, TimeSpan sinceLastDialog) => outcome switch
    {
        null or TickOutcome.Inactive or TickOutcome.NoFrame => Inactive,
        TickOutcome.Pending => Settling,
        _ when sinceLastDialog < IdleAfter => Active,
        _ => Idle,
    };

    public void Validate()
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(Settling, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThan(Active, Settling);
        ArgumentOutOfRangeException.ThrowIfLessThan(Idle, Active);
        ArgumentOutOfRangeException.ThrowIfLessThan(Inactive, Active);
        ArgumentOutOfRangeException.ThrowIfLessThan(IdleAfter, TimeSpan.Zero);
    }
}
