using Lens.Core.Translation;
using Microsoft.Extensions.Time.Testing;

namespace Lens.Core.Tests.Translation;

public class CircuitBreakingTranslatorTests
{
    private readonly FakeTimeProvider _time = new();
    private readonly ScriptedTranslator _inner = new();
    private readonly CircuitBreakingTranslator _sut;

    public CircuitBreakingTranslatorTests()
    {
        _sut = new CircuitBreakingTranslator(
            _inner,
            new CircuitBreakerOptions
            {
                FailureThreshold = 3,
                OpenDuration = TimeSpan.FromSeconds(30),
                RateLimitOpenDuration = TimeSpan.FromMinutes(2),
            },
            _time);
    }

    [Fact]
    public async Task TranslateAsync_RateLimited_OpensImmediatelyAndSkipsInnerCalls()
    {
        _inner.Enqueue(TranslationResult.Failure(TranslationError.RateLimited));

        await _sut.TranslateAsync("a", CancellationToken.None);
        var second = await _sut.TranslateAsync("b", CancellationToken.None);

        Assert.Equal(TranslationError.CircuitOpen, second.Error);
        Assert.Equal(1, _inner.Calls);
    }

    [Fact]
    public async Task TranslateAsync_UnavailableBelowThreshold_StaysClosed()
    {
        _inner.Enqueue(TranslationResult.Failure(TranslationError.ServiceUnavailable));
        _inner.Enqueue(TranslationResult.Failure(TranslationError.ServiceUnavailable));
        _inner.Enqueue(TranslationResult.Success("ok"));

        await _sut.TranslateAsync("a", CancellationToken.None);
        await _sut.TranslateAsync("b", CancellationToken.None);
        var third = await _sut.TranslateAsync("c", CancellationToken.None);

        Assert.True(third.IsSuccess);
        Assert.Null(_sut.OpenUntil);
    }

    [Fact]
    public async Task TranslateAsync_UnavailableAtThreshold_OpensForOpenDuration()
    {
        for (var i = 0; i < 3; i++)
        {
            _inner.Enqueue(TranslationResult.Failure(TranslationError.ServiceUnavailable));
            await _sut.TranslateAsync("x", CancellationToken.None);
        }

        Assert.Equal(_time.GetUtcNow() + TimeSpan.FromSeconds(30), _sut.OpenUntil);
        Assert.Equal(TranslationError.CircuitOpen, (await _sut.TranslateAsync("y", CancellationToken.None)).Error);
    }

    [Fact]
    public async Task TranslateAsync_AfterOpenDurationElapses_AllowsTrialAndClosesOnSuccess()
    {
        _inner.Enqueue(TranslationResult.Failure(TranslationError.RateLimited));
        await _sut.TranslateAsync("a", CancellationToken.None);

        _time.Advance(TimeSpan.FromMinutes(2));
        _inner.Enqueue(TranslationResult.Success("tamam"));
        var trial = await _sut.TranslateAsync("b", CancellationToken.None);

        Assert.True(trial.IsSuccess);
        Assert.Null(_sut.OpenUntil);
    }

    [Theory]
    [InlineData(TranslationError.InvalidResponse)]
    [InlineData(TranslationError.TextTooLong)]
    public async Task TranslateAsync_RequestSpecificError_NeverOpens(TranslationError error)
    {
        for (var i = 0; i < 5; i++)
        {
            _inner.Enqueue(TranslationResult.Failure(error));
            await _sut.TranslateAsync("x", CancellationToken.None);
        }

        Assert.Null(_sut.OpenUntil);
    }

    private sealed class ScriptedTranslator : ITranslator
    {
        private readonly Queue<TranslationResult> _results = new();

        public int Calls { get; private set; }

        public void Enqueue(TranslationResult result) => _results.Enqueue(result);

        public Task<TranslationResult> TranslateAsync(string text, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(_results.Dequeue());
        }
    }
}
