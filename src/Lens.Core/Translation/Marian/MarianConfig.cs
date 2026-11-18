using System.Text.Json;

namespace Lens.Core.Translation.Marian;

/// <summary>The values from a MarianMT config.json that decoding needs.</summary>
public sealed record MarianConfig(
    int DecoderStartTokenId,
    int EosTokenId,
    int PadTokenId,
    int DecoderLayers,
    int DecoderAttentionHeads,
    int ModelDimension,
    int MaxLength)
{
    public int HeadDimension => ModelDimension / DecoderAttentionHeads;

    public static MarianConfig Parse(string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;

        var config = new MarianConfig(
            Read(root, "decoder_start_token_id"),
            Read(root, "eos_token_id"),
            Read(root, "pad_token_id"),
            Read(root, "decoder_layers"),
            Read(root, "decoder_attention_heads"),
            Read(root, "d_model"),
            Read(root, "max_length"));

        if (config.ModelDimension % config.DecoderAttentionHeads != 0)
        {
            throw new InvalidDataException("d_model must be divisible by decoder_attention_heads.");
        }

        return config;
    }

    private static int Read(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.TryGetInt32(out var number) && number >= 0
            ? number
            : throw new InvalidDataException($"config.json is missing a valid '{name}'.");
}
