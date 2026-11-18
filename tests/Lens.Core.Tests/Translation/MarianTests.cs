using Lens.Core.Translation.Marian;

namespace Lens.Core.Tests.Translation;

public class MarianTests
{
    // Values from onnx-community/opus-mt-tc-big-en-tr config.json (revision ce128ea8).
    private const string ConfigJson = """
        {"d_model":1024,"decoder_attention_heads":16,"decoder_layers":6,"decoder_start_token_id":57059,
         "eos_token_id":43741,"pad_token_id":57059,"max_length":512,"vocab_size":57060}
        """;

    private static readonly MarianVocabulary Vocabulary = new(new Dictionary<string, int>
    {
        ["<unk>"] = 1,
        ["</s>"] = 2,
        ["<pad>"] = 3,
        ["▁Kuzey"] = 10,
        ["▁geç"] = 11,
        ["idini"] = 12,
        ["."] = 13,
    });

    [Fact]
    public void Parse_RealConfig_ReadsDecodingValues()
    {
        var config = MarianConfig.Parse(ConfigJson);

        Assert.Equal(57059, config.DecoderStartTokenId);
        Assert.Equal(43741, config.EosTokenId);
        Assert.Equal(6, config.DecoderLayers);
        Assert.Equal(64, config.HeadDimension);
    }

    [Fact]
    public void Parse_MissingField_Throws()
    {
        Assert.Throws<InvalidDataException>(() => MarianConfig.Parse("""{"d_model":1024}"""));
    }

    [Fact]
    public void ToId_UnknownPiece_ReturnsUnknownId()
    {
        Assert.Equal(10, Vocabulary.ToId("▁Kuzey"));
        Assert.Equal(1, Vocabulary.ToId("▁Zzyzx"));
    }

    [Fact]
    public void Decode_PiecesWithWordBoundaries_JoinsIntoText()
    {
        var text = Vocabulary.Decode([10, 11, 12, 13, 2], new HashSet<int> { 2, 3 });

        Assert.Equal("Kuzey geçidini.", text);
    }

    [Fact]
    public void Decode_SpecialAndOutOfRangeIds_AreSkipped()
    {
        Assert.Equal("Kuzey", Vocabulary.Decode([3, 10, 999, -1, 2], new HashSet<int> { 2, 3 }));
    }

    [Fact]
    public void Constructor_NoUnknownPiece_Throws()
    {
        Assert.Throws<InvalidDataException>(() => new MarianVocabulary(new Dictionary<string, int> { ["a"] = 0 }));
    }

    [Fact]
    public void ArgMax_HighestIsBanned_ReturnsNextHighest()
    {
        float[] logits = [0.1f, 5f, 9f, 2f];

        Assert.Equal(1, Logits.ArgMax(logits, bannedId: 2));
    }

    [Fact]
    public void ArgMax_NoBan_ReturnsHighest()
    {
        float[] logits = [-3f, -1f, -2f];

        Assert.Equal(1, Logits.ArgMax(logits, bannedId: -1));
    }
}
