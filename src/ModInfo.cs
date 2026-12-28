using System.Text.Json;

namespace OpenApe;

/// <summary>Only the words and controls used on the page. A broken description must not hide what the port said.</summary>
sealed record ModInfo(string Id, string Name, PortVersion Version, string Author, string About, string Page, string[] Needs, ModSetting[] Settings, FromDisc? FromDisc)
{
    public const string Game = "ape-escape-3";

    public string Quoted => ModJson.Quoted(ModJson.Line(Name, 72));

    public static ModInfo? In(string folder, bool readSettings = true)
    {
        try
        {
            var file = Path.Combine(folder, "mod.json");
            if (File.GetAttributes(file).HasFlag(FileAttributes.ReparsePoint)) return null;  // the folder itself can be a link
            var root = ModJson.Read(ModJson.Bytes(file));
            string id = root.Text("id");
            if (!Manifest.IsModId(id) || PortVersion.From(root.Text("version")) is not PortVersion version
                || root.Text("game") != Game || root.Field("format").ValueKind != JsonValueKind.Number) return null;
            // Unpacking only needs the identity. Let the installed port explain an unfamiliar format, name or setting.
            if (readSettings && root.Field("format").GetDouble() != 1) return null;
            var settings = new List<ModSetting>();
            if (readSettings && root.TryGetProperty("settings", out var rows))
            {
                if (rows.GetArrayLength() > 100) return null;
                foreach (var row in rows.EnumerateArray())
                {
                    var setting = ModSetting.Read(row);
                    if (settings.Any(s => s.Key == setting.Key)) return null;
                    settings.Add(setting);
                }
            }
            string[] needs = root.Field("needs") is { ValueKind: JsonValueKind.Array } required
                ? [.. required.EnumerateArray().Select(n => n.Text("id", "")).Where(Manifest.IsModId).Distinct()] : [];
            string page = root.Text("page", "");
            // What stands before an @ looks like the address of a page and is not.
            if (page.Length > 2048 || !page.StartsWith("https://", StringComparison.Ordinal) || ModJson.Line(page, 2048) != page
                || !Uri.IsWellFormedUriString(page, UriKind.Absolute) || new Uri(page).UserInfo != "") page = "";
            string? name = ModJson.Name(root.Text("name", "")) ?? (readSettings ? null : id);
            if (name is null) return null;
            return new(id, name, version, ModJson.Line(root.Text("author", ""), 80), ModJson.Line(root.Text("about", ""), 400), page, needs, [.. settings], OtherDisc(root.Field("from_disc")));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException
            or ArgumentException or FormatException or OverflowException) { return null; }
    }

    // What counts is the answer of the port. This is for one that is too old to say anything about it.
    static FromDisc? OtherDisc(JsonElement entry) =>
        ModJson.Name(entry.Text("what", "")) is string what ? new(entry.Text("disc", ""), what, false, FromDisc.Unknown) : null;
}

sealed record ModChoice(string Key, string Name)
{
    public override string ToString() => Name;
}

/// <param name="Group">A heading. It stands once above those that follow each other with the same one.</param>
sealed record ModSetting(string Key, string Kind, string Name, string Group, string About, object Usual, decimal From, decimal To,
    decimal Step, ModChoice[] Choices, bool FromDisc = false)
{
    static string NameOf(string text) => ModJson.Name(text) ?? throw new InvalidDataException();

    static string KeyOf(string key) => key.Length is >= 1 and <= 40 && char.IsAsciiLetterLower(key[0])
        && key.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '_') ? key : throw new InvalidDataException();

    static decimal Number(JsonElement row, string key)
    {
        var number = row.Field(key);
        if (!number.TryGetDecimal(out var value) || Math.Abs(value) >= 1_000_000_000m || decimal.Round(value, 6) != value
            || (double)value != number.GetDouble()) throw new InvalidDataException();
        return value;
    }

    public static ModSetting Read(JsonElement row)
    {
        var kind = row.Text("kind");
        decimal from = 0, to = 0, step = 0;
        var choices = new List<ModChoice>();
        object usual;
        switch (kind)
        {
            case "number":
                (from, to, step) = (Number(row, "from"), Number(row, "to"), Number(row, "step"));
                var value = Number(row, "usual");
                if (from >= to || step <= 0 || value < from || value > to) throw new InvalidDataException();
                usual = value;
                break;
            case "choice":
                var pairs = row.Field("choices");
                if (pairs.GetArrayLength() is < 1 or > 100) throw new InvalidDataException();
                foreach (var pair in pairs.EnumerateArray())
                {
                    if (pair.GetArrayLength() != 2) throw new InvalidDataException();
                    string key = KeyOf(pair[0].GetString() ?? "");
                    if (choices.Any(c => c.Key == key)) throw new InvalidDataException();
                    choices.Add(new(key, NameOf(pair[1].GetString() ?? "")));
                }
                string choice = row.Text("usual");
                if (!choices.Any(c => c.Key == choice)) throw new InvalidDataException();
                usual = choice;
                break;
            case "tick": usual = row.Field("usual").GetBoolean(); break;
            default: throw new InvalidDataException();
        }
        string group = row.Field("group").ValueKind == JsonValueKind.Undefined ? "" : NameOf(row.Text("group"));
        return new(KeyOf(row.Text("key")), kind, NameOf(row.Text("name")), group, ModJson.Line(row.Text("about", ""), 300),
            usual, from, to, step, [.. choices], row.Field("from_disc").ValueKind == JsonValueKind.True);
    }

    public object Value(JsonElement saved) => saved.ValueKind switch
    {
        JsonValueKind.True or JsonValueKind.False when Kind == "tick" => saved.GetBoolean(),
        JsonValueKind.Number when Kind == "number" && saved.TryGetDecimal(out var value) && value >= From && value <= To => value,
        JsonValueKind.String when Kind == "choice" && Choices.Any(c => c.Key == saved.GetString()) => saved.GetString()!,
        _ => Usual,
    };
}
