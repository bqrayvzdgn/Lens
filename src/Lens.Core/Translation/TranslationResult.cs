using System.Diagnostics.CodeAnalysis;

namespace Lens.Core.Translation;

/// <summary>Expected failure reasons; these are returned as values, not thrown.</summary>
public enum TranslationError
{
    /// <summary>The service refused us (HTTP 429/403, "unusual traffic").</summary>
    RateLimited,

    /// <summary>Network error, timeout or 5xx after all retries.</summary>
    ServiceUnavailable,

    /// <summary>The response could not be parsed into a translation.</summary>
    InvalidResponse,

    /// <summary>The text exceeds the configured maximum length.</summary>
    TextTooLong,

    /// <summary>The circuit breaker is open; no request was sent.</summary>
    CircuitOpen,
}

public sealed record TranslationResult
{
    private TranslationResult(string? text, TranslationError? error)
    {
        Text = text;
        Error = error;
    }

    public string? Text { get; }

    public TranslationError? Error { get; }

    [MemberNotNullWhen(true, nameof(Text))]
    [MemberNotNullWhen(false, nameof(Error))]
    public bool IsSuccess => Error is null;

    public static TranslationResult Success(string text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        return new TranslationResult(text, null);
    }

    public static TranslationResult Failure(TranslationError error) => new(null, error);
}
