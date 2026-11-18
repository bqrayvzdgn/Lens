using System.Text;
using System.Text.Json;

namespace Lens.Core.Translation.Marian;

/// <summary>
/// Marian's shared vocabulary (vocab.json: SentencePiece piece -> model id).
/// Note the model ids are NOT the SentencePiece model's own ids, so tokens are mapped by piece text.
/// </summary>
public sealed class MarianVocabulary
{
    public const string UnknownPiece = "<unk>";

    /// <summary>SentencePiece's word-boundary marker (U+2581).</summary>
    private const char WordBoundary = '▁';

    private readonly Dictionary<string, int> _pieceToId;
    private readonly string?[] _idToPiece;

    public MarianVocabulary(IReadOnlyDictionary<string, int> pieceToId)
    {
        ArgumentNullException.ThrowIfNull(pieceToId);
        if (!pieceToId.TryGetValue(UnknownPiece, out var unknownId))
        {
            throw new InvalidDataException($"Vocabulary has no '{UnknownPiece}' entry.");
        }

        _pieceToId = new Dictionary<string, int>(pieceToId, StringComparer.Ordinal);
        UnknownId = unknownId;

        _idToPiece = new string?[pieceToId.Values.Max() + 1];
        foreach (var (piece, id) in pieceToId)
        {
            _idToPiece[id] = piece;
        }
    }

    public int UnknownId { get; }

    public int Count => _pieceToId.Count;

    public static MarianVocabulary Parse(string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);

        // Read with JsonDocument rather than reflection-based deserialization (trim/AOT safe, no type info needed).
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException("vocab.json must be a JSON object of piece -> id.");
        }

        var map = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var property in document.RootElement.EnumerateObject())
        {
            map[property.Name] = property.Value.TryGetInt32(out var id) && id >= 0
                ? id
                : throw new InvalidDataException($"vocab.json has an invalid id for '{property.Name}'.");
        }

        return new MarianVocabulary(map);
    }

    public int ToId(string piece) => _pieceToId.GetValueOrDefault(piece, UnknownId);

    /// <summary>Turns generated ids back into text, skipping the given special ids.</summary>
    public string Decode(IEnumerable<int> ids, IReadOnlySet<int> skipIds)
    {
        ArgumentNullException.ThrowIfNull(ids);
        ArgumentNullException.ThrowIfNull(skipIds);

        var builder = new StringBuilder();
        foreach (var id in ids)
        {
            if (skipIds.Contains(id) || id < 0 || id >= _idToPiece.Length || _idToPiece[id] is not { } piece)
            {
                continue;
            }

            builder.Append(piece);
        }

        return builder.Replace(WordBoundary, ' ').ToString().Trim();
    }
}
