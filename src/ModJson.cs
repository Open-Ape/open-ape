using System.Text;
using System.Text.Json;

namespace OpenApe;

/// <summary>The same dialect for the maker's files, the player's list and each line from the port. The last of equal names counts.</summary>
static class ModJson
{
    static readonly UTF8Encoding Utf8 = new(false, true);
    static readonly JsonDocumentOptions Options = new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip, MaxDepth = 32 };

    public static byte[] Bytes(string file)
    {
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        if (stream.Length > Manifest.Limit) throw new InvalidDataException();
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }

    public static JsonElement Read(byte[] bytes)
    {
        if (bytes.Length > Manifest.Limit) throw new InvalidDataException();
        try { return Parse(Utf8.GetString(bytes)); }
        catch (DecoderFallbackException e) { throw new InvalidDataException(null, e); }
    }

    public static JsonElement Parse(string text)
    {
        try
        {
            using var document = JsonDocument.Parse(text.StartsWith('\uFEFF') ? text[1..] : text, Options);
            Visit(document.RootElement);
            return document.RootElement.Clone();
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException) { throw new InvalidDataException(null, e); }
    }

    // JsonDocument only decodes words when asked. Visit unknown entries too, including their names.
    static void Visit(JsonElement item)
    {
        switch (item.ValueKind)
        {
            case JsonValueKind.Array:
                foreach (var child in item.EnumerateArray()) Visit(child);
                break;
            case JsonValueKind.Object:
                foreach (var pair in item.EnumerateObject())
                {
                    if (pair.Name.Contains('\0')) throw new InvalidDataException();
                    Visit(pair.Value);
                }
                break;
            case JsonValueKind.String:
                if (item.GetString()!.Contains('\0')) throw new InvalidDataException();
                break;
            case JsonValueKind.Number:
                double number = item.GetDouble();
                if (!double.IsFinite(number) || number == 0 && item.GetRawText().Split('e', 'E')[0].Any(c => c is >= '1' and <= '9'))
                    throw new InvalidDataException();
                break;
        }
    }

    public static JsonElement Field(this JsonElement item, string key) =>
        item.ValueKind == JsonValueKind.Object && item.TryGetProperty(key, out var value) ? value : default;

    public static string Text(this JsonElement item, string key, string? fallback = null) =>
        item.Field(key) is { ValueKind: JsonValueKind.String } value ? value.GetString()! : fallback ?? throw new InvalidDataException();

    // Signs that end a line or turn the direction of writing, so that a sentence would be read as another one than it is.
    static bool Misleads(char c) => char.IsControl(c) || c is '\u2028' or '\u2029' or >= '\u202A' and <= '\u202E' or >= '\u2066' and <= '\u2069';

    /// <summary>Any text of a stranger as one harmless line, cut off where it gets too long.</summary>
    public static string Line(string text, int limit = 160)
    {
        if (text.Length > limit) text = text[..(char.IsHighSurrogate(text[limit - 1]) ? limit - 1 : limit)] + "…";
        return string.Concat(text.Select(c => Misleads(c) ? ' ' : c)).Trim();
    }

    /// <summary>A name as the port allows it: one line with something in it. Nothing for any other text.</summary>
    public static string? Name(string text) => string.IsNullOrWhiteSpace(text) || text.Any(Misleads) ? null : Line(text);

    /// <summary>A name inside of a sentence. What it says must not be taken for words of the launcher, so it cannot end the quotes itself.</summary>
    public static string Quoted(string name) => $"“{name.Replace('“', '\'').Replace('”', '\'').Replace('"', '\'')}”";
}
