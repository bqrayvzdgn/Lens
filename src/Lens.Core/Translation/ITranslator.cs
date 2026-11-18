namespace Lens.Core.Translation;

public interface ITranslator
{
    /// <summary>
    /// Translates <paramref name="text"/>. Expected failures come back as
    /// <see cref="TranslationResult.Failure"/>; cancellation throws <see cref="OperationCanceledException"/>.
    /// </summary>
    Task<TranslationResult> TranslateAsync(string text, CancellationToken cancellationToken);
}
