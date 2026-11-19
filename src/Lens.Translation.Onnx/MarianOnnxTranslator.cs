using Lens.Core.Translation;
using Lens.Core.Translation.Marian;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.Tokenizers;

namespace Lens.Translation.Onnx;

/// <summary>
/// Fully local English -> Turkish translation: Helsinki-NLP opus-mt-tc-big-en-tr (CC-BY-4.0) exported to
/// ONNX int8 by onnx-community, run in-process on the CPU with ONNX Runtime. Greedy decoding.
///
/// Three graphs, chosen by measurement on a Ryzen 5 5500 (22 decoding steps, 4 threads):
///   merged decoder, cached branch every step ......... ~1785 ms (its If-node cache branch is slow)
///   merged decoder, uncached every step .............. ~1078 ms
///   merged uncached first step + with-past decoder ... ~578 ms  &lt;- used here
/// The first step runs the merged decoder's uncached branch, which also computes the cross-attention
/// (encoder) keys/values; every later step runs the dedicated with-past decoder, reusing those.
/// One translation at a time; the pipeline calls it from a single loop anyway.
/// </summary>
public sealed class MarianOnnxTranslator : ITranslator, IDisposable
{
    public const string EncoderFile = "onnx/encoder_model_int8.onnx";
    public const string FirstStepDecoderFile = "onnx/decoder_model_merged_int8.onnx";
    public const string WithPastDecoderFile = "onnx/decoder_with_past_model_int8.onnx";
    public const string SourceSpmFile = "source.spm";
    public const string VocabularyFile = "vocab.json";
    public const string ConfigFile = "config.json";

    public static readonly IReadOnlyList<string> RequiredFiles =
        [ConfigFile, SourceSpmFile, VocabularyFile, EncoderFile, FirstStepDecoderFile, WithPastDecoderFile];

    private const string PastPrefix = "past_key_values.";
    private const string PresentPrefix = "present.";

    /// <summary>use_cache_branch = false. Read-only for ONNX Runtime, so one shared array is safe.</summary>
    private static readonly bool[] NoCacheFlag = [false];

    private readonly InferenceSession _encoder;
    private readonly InferenceSession _firstStep;
    private readonly InferenceSession _withPast;
    private readonly RunOptions _runOptions = new();
    private readonly Tokenizer _tokenizer;
    private readonly MarianVocabulary _vocabulary;
    private readonly MarianConfig _config;
    private readonly HashSet<int> _skipIds;
    private readonly int _maxTextLength;
    private readonly Lock _gate = new();

    private readonly string[] _firstInputNames;
    private readonly string[] _firstOutputNames;
    private readonly int _firstLogitsIndex;

    private readonly string[] _pastInputNames;
    private readonly string[] _pastOutputNames;
    private readonly int _pastLogitsIndex;

    /// <summary>For each with-past input: index of the first-step output that holds the same present tensor.</summary>
    private readonly int[] _pastInputFromFirst;

    /// <summary>For each with-past input: index of its own output on the previous step, or -1 (encoder past).</summary>
    private readonly int[] _pastInputFromPrevious;

    private MarianOnnxTranslator(
        InferenceSession encoder,
        InferenceSession firstStep,
        InferenceSession withPast,
        Tokenizer tokenizer,
        MarianVocabulary vocabulary,
        MarianConfig config,
        int maxTextLength)
    {
        _encoder = encoder;
        _firstStep = firstStep;
        _withPast = withPast;
        _tokenizer = tokenizer;
        _vocabulary = vocabulary;
        _config = config;
        _maxTextLength = maxTextLength;
        _skipIds = [config.EosTokenId, config.PadTokenId, vocabulary.UnknownId];

        _firstInputNames = [.. firstStep.InputMetadata.Keys];
        _firstOutputNames = [.. firstStep.OutputMetadata.Keys];
        _firstLogitsIndex = RequireIndex(_firstOutputNames, "logits", FirstStepDecoderFile);

        _pastInputNames = [.. withPast.InputMetadata.Keys];
        _pastOutputNames = [.. withPast.OutputMetadata.Keys];
        _pastLogitsIndex = RequireIndex(_pastOutputNames, "logits", WithPastDecoderFile);

        _pastInputFromFirst = _pastInputNames
            .Select(name => name.StartsWith(PastPrefix, StringComparison.Ordinal)
                ? RequireIndex(_firstOutputNames, PresentFor(name), FirstStepDecoderFile)
                : -1)
            .ToArray();
        _pastInputFromPrevious = _pastInputNames
            .Select(name => name.StartsWith(PastPrefix, StringComparison.Ordinal)
                ? Array.IndexOf(_pastOutputNames, PresentFor(name))
                : -1)
            .ToArray();
    }

    /// <summary>The model files missing from <paramref name="modelDirectory"/>, relative to it.</summary>
    public static IReadOnlyList<string> FindMissingFiles(string modelDirectory) =>
        RequiredFiles.Where(file => !File.Exists(Path.Combine(modelDirectory, file))).ToArray();

    /// <exception cref="FileNotFoundException">A model file is missing.</exception>
    /// <param name="allowSpinning">
    /// Whether ONNX Runtime worker threads busy-wait for the next piece of work. Spinning makes each decoder
    /// step start sooner but keeps the threads burning CPU between steps, which a game running next to us pays for.
    /// </param>
    public static MarianOnnxTranslator Load(
        string modelDirectory, int threads, int maxTextLength = 1500, bool allowSpinning = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelDirectory);
        ArgumentOutOfRangeException.ThrowIfLessThan(threads, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxTextLength, 1);

        var missing = FindMissingFiles(modelDirectory);
        if (missing.Count > 0)
        {
            throw new FileNotFoundException(
                $"Translation model files are missing in {modelDirectory}: {string.Join(", ", missing)}");
        }

        var config = MarianConfig.Parse(File.ReadAllText(Path.Combine(modelDirectory, ConfigFile)));
        var vocabulary = MarianVocabulary.Parse(File.ReadAllText(Path.Combine(modelDirectory, VocabularyFile)));

        Tokenizer tokenizer;
        using (var spm = File.OpenRead(Path.Combine(modelDirectory, SourceSpmFile)))
        {
            tokenizer = SentencePieceTokenizer.Create(spm, addBeginningOfSentence: false, addEndOfSentence: false);
        }

        using var options = new SessionOptions
        {
            IntraOpNumThreads = threads,
            InterOpNumThreads = 1,
            ExecutionMode = ExecutionMode.ORT_SEQUENTIAL,
            GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
        };
        options.AddSessionConfigEntry("session.intra_op.allow_spinning", allowSpinning ? "1" : "0");

        var sessions = new List<InferenceSession>(3);
        try
        {
            foreach (var file in new[] { EncoderFile, FirstStepDecoderFile, WithPastDecoderFile })
            {
                sessions.Add(new InferenceSession(Path.Combine(modelDirectory, file), options));
            }

            return new MarianOnnxTranslator(sessions[0], sessions[1], sessions[2], tokenizer, vocabulary, config,
                maxTextLength);
        }
        catch
        {
            foreach (var session in sessions)
            {
                session.Dispose();
            }

            throw;
        }
    }

    public Task<TranslationResult> TranslateAsync(string text, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);

        if (text.Length > _maxTextLength)
        {
            return Task.FromResult(TranslationResult.Failure(TranslationError.TextTooLong));
        }

        lock (_gate)
        {
            return Task.FromResult(Translate(text, cancellationToken));
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _withPast.Dispose();
            _firstStep.Dispose();
            _encoder.Dispose();
            _runOptions.Dispose();
        }
    }

    private static string PresentFor(string pastName) => PresentPrefix + pastName[PastPrefix.Length..];

    private static int RequireIndex(string[] names, string name, string file)
    {
        var index = Array.IndexOf(names, name);
        return index >= 0 ? index : throw new InvalidDataException($"{file} has no '{name}' tensor.");
    }

    private TranslationResult Translate(string text, CancellationToken cancellationToken)
    {
        var sourceIds = Encode(text);
        var length = sourceIds.Length;

        using var inputIds = OrtValue.CreateTensorValueFromMemory(sourceIds, [1, length]);
        using var attentionMask =
            OrtValue.CreateTensorValueFromMemory(Enumerable.Repeat(1L, length).ToArray(), [1, length]);
        using var encoderOutputs = _encoder.Run(
            _runOptions, ["input_ids", "attention_mask"], [inputIds, attentionMask], ["last_hidden_state"]);

        var maxSteps = Math.Min(_config.MaxLength, (length * 2) + 16);
        var generated = DecodeGreedy(encoderOutputs[0], attentionMask, maxSteps, cancellationToken);

        var translated = _vocabulary.Decode(generated, _skipIds);
        return translated.Length == 0
            ? TranslationResult.Failure(TranslationError.InvalidResponse)
            : TranslationResult.Success(translated);
    }

    private long[] Encode(string text)
    {
        var tokens = _tokenizer.EncodeToTokens(text, out _);
        var count = Math.Min(tokens.Count, _config.MaxLength - 1);
        var ids = new long[count + 1];
        for (var i = 0; i < count; i++)
        {
            ids[i] = _vocabulary.ToId(tokens[i].Value);
        }

        ids[count] = _config.EosTokenId;
        return ids;
    }

    private List<int> DecodeGreedy(OrtValue hiddenStates, OrtValue attentionMask, int maxSteps,
        CancellationToken cancellationToken)
    {
        var generated = new List<int>();

        using var first = RunFirstStep(hiddenStates, attentionMask);
        var next = NextToken(first[_firstLogitsIndex]);

        IDisposableReadOnlyCollection<OrtValue>? previous = null;
        try
        {
            for (var step = 1; step < maxSteps && next != _config.EosTokenId; step++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                generated.Add((int)next);

                using var stepIds = OrtValue.CreateTensorValueFromMemory(new[] { next }, [1, 1]);
                var inputs = new OrtValue[_pastInputNames.Length];
                for (var i = 0; i < inputs.Length; i++)
                {
                    inputs[i] = _pastInputNames[i] switch
                    {
                        "input_ids" => stepIds,
                        "encoder_attention_mask" => attentionMask,
                        "encoder_hidden_states" => hiddenStates,
                        // Decoder self-attention past: from the previous step; on step 1 that is the first step.
                        _ when _pastInputFromPrevious[i] >= 0 && previous is not null => previous[_pastInputFromPrevious[i]],
                        // Cross-attention (encoder) past, and the decoder past on step 1: from the first step.
                        _ when _pastInputFromFirst[i] >= 0 => first[_pastInputFromFirst[i]],
                        var name => throw new InvalidDataException($"Unexpected decoder input '{name}'."),
                    };
                }

                var outputs = _withPast.Run(_runOptions, _pastInputNames, inputs, _pastOutputNames);
                previous?.Dispose();
                previous = outputs;
                next = NextToken(outputs[_pastLogitsIndex]);
            }
        }
        finally
        {
            previous?.Dispose();
        }

        return generated;
    }

    /// <summary>The merged decoder's uncached branch: no history yet, computes the encoder keys/values.</summary>
    private IDisposableReadOnlyCollection<OrtValue> RunFirstStep(OrtValue hiddenStates, OrtValue attentionMask)
    {
        using var startToken = OrtValue.CreateTensorValueFromMemory(new long[] { _config.DecoderStartTokenId }, [1, 1]);
        using var useCache = OrtValue.CreateTensorValueFromMemory(NoCacheFlag, [1]);
        using var emptyPast = OrtValue.CreateTensorValueFromMemory(Array.Empty<float>(),
            [1, _config.DecoderAttentionHeads, 0, _config.HeadDimension]);

        var inputs = _firstInputNames.Select(name => name switch
        {
            "input_ids" => startToken,
            "encoder_attention_mask" => attentionMask,
            "encoder_hidden_states" => hiddenStates,
            "use_cache_branch" => useCache,
            _ when name.StartsWith(PastPrefix, StringComparison.Ordinal) => emptyPast,
            _ => throw new InvalidDataException($"Unexpected first-step decoder input '{name}'."),
        }).ToArray();

        return _firstStep.Run(_runOptions, _firstInputNames, inputs, _firstOutputNames);
    }

    private long NextToken(OrtValue logits)
    {
        var vocabularySize = (int)logits.GetTensorTypeAndShape().Shape[^1];
        var span = logits.GetTensorDataAsSpan<float>();
        return Logits.ArgMax(span[^vocabularySize..], bannedId: _config.PadTokenId);
    }
}
