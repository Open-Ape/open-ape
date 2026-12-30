using System.Globalization;
using System.Text;
using System.Text.Json;

namespace OpenApe;

/// <summary>A setting as the port describes it. Its words stand on the page as they are here, and its values in the file.</summary>
sealed record Setting(string Section, string Name, string Label, string Sentence, string Kind, string Default,
    int Min = 0, int Max = 0, string[]? Choices = null, bool Required = false, string[]? ChoiceLabels = null)
{
    /// <summary>A value of the file as the port itself would write it, or nothing if the port would not take it (platform/settings.cpp there).</summary>
    public string? Read(string value, SettingList list)
    {
        switch (Kind)
        {
            // See farther has two labels, but the port still reads it as a flag.
            case "choice" when Section == "picture" && Name == "see_farther" && Choices is ["no", "yes"]:
            case "tick":
                var tick = PortSettings.Word(value);
                return tick is "yes" or "no" ? tick : null;
            case "number":
                return int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n >= Min && n <= Max
                    ? n.ToString(CultureInfo.InvariantCulture) : null;
            case "choice":
                // The port keeps this one as a number, and a number may begin with zeros.
                if (Section == "picture" && Name == "scale" && value.All(char.IsAsciiDigit)) value = value.TrimStart('0');
                return Known(Choices!, value);
            case "device":
                return IsId(value) ? Known(Choices!, value) ?? value : null;
            case "key":
                return value == "" ? "" : Known(list.Keys, value);
            case "keys" or "buttons":
                var names = KeyNames.In(value).Select(v => Known(Kind == "keys" ? list.Keys : list.Buttons, v)).Distinct().ToArray();
                // Without a button the port goes back to the usual ones. A key may be missing in the file, only the pages take none away that the menus need.
                return names.Contains(null) || Required && Kind == "buttons" && names.Length == 0 ? null : string.Join(' ', names);
            case "text":  // a name may stand in quotes, and what follows them is a note
                return value.StartsWith('"') && value.IndexOf('"', 1) is > 0 and var end ? value[1..end] : value;
            default:
                return value;
        }
    }

    static string? Known(string[] options, string value) => options.FirstOrDefault(o => o.Equals(value, StringComparison.OrdinalIgnoreCase));

    /// <summary>A trigger that is pulled all the way says 255. The player sees per cent, as everywhere else and as in the menu of the port.</summary>
    public static int OfTrigger(int pulled) => (pulled * 100 + 127) / 255;

    public int ToPercent(int number) => Name == "trigger" ? OfTrigger(number) : number;

    public int FromPercent(int percent) => Name == "trigger" ? Math.Max(Min, percent * 255 / 100) : percent;

    /// <summary>Whether this can be the name of a controller in the file.</summary>
    public static bool IsId(string? id) => id is { Length: > 0 } && id == id.Trim() && Encoding.UTF8.GetByteCount(id) <= 256 &&
        !id.Any(c => char.IsControl(c) || c is ';' or '#');
}

/// <summary>All settings of the installed version, and the names it has for keys and for the buttons of controllers.</summary>
sealed record SettingList(string[] Keys, string[] Buttons, Setting[] Settings)
{
    /// <summary>Asks the program, or gives nothing if its answer is of no use.</summary>
    public static async Task<SettingList?> AskAsync(string program, CancellationToken stop)
    {
        SettingList? list = null;
        bool answered = await PortAnswers.ReadAsync(program, PortAnswers.Settings, line =>
        {
            list = JsonSerializer.Deserialize<SettingList>(line, PortAnswers.Json);
            return Task.CompletedTask;
        }, stop);
        return answered && list is not null && list.Valid() ? list : null;
    }

    public static bool Token(string? name) => name is { Length: > 0 and <= 64 } && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-');

    static bool Words(string text, int most) => text.Length <= most && !text.Any(char.IsControl);

    bool Valid()
    {
        if (Settings.Length > 512 || Keys.Length > 256 || Buttons.Length > 64 || !Keys.All(Token) || !Buttons.All(Token)) return false;
        var seen = new HashSet<(string, string)>();
        foreach (var row in Settings)
        {
            if (row is null || !Token(row.Section) || !Token(row.Name) || !seen.Add((row.Section, row.Name))) return false;
            if (row.Label == "" || !Words(row.Label, 80) || !Words(row.Sentence, 400)) return false;
            if (row.Kind is "keys" && row.Section != "keys" || row.Kind is "buttons" && row.Section != "controller") return false;
            if (row.Kind is "choice" or "device" && (row.Choices is not { Length: > 0 and <= 256 } || !row.Choices.All(Setting.IsId))) return false;
            if (row.ChoiceLabels is { } labels && (row.Kind != "choice" || labels.Length != row.Choices?.Length ||
                labels.Any(label => string.IsNullOrWhiteSpace(label) || !Words(label, 80)))) return false;
            if (row.Kind == "number" && (row.Min < 0 || row.Max > 1000000)) return false;
            if (row.Read(row.Default, this) is null) return false;
        }
        // The two pages cannot do without these, and they calculate with the numbers.
        return Settings.Any(s => s.Section == "picture") && Find("controller", "cross") is { Kind: "buttons" } && Find("controller", "r2") is { Kind: "buttons" }
            && new[] { Find("picture", "width"), Find("picture", "height"), Find("controllers", "trigger") }.All(s => s is null or { Kind: "number" });
    }

    public Setting? Find(string section, string name) => Settings.FirstOrDefault(s => s.Section == section && s.Name == name);

    /// <summary>What counts in the game: the choice for this model of controller, or the one for all, or the usual one.</summary>
    public string Value(PortSettings.Lookup lookup, Setting row, string? model = null)
    {
        string? From(string section) => lookup(section, row.Name, v => row.Read(v, this) is not null);
        var value = (model is null ? null : From("controller " + model)) ?? From(row.Section);
        return value is null ? row.Default : row.Read(value, this) ?? row.Default;
    }

    /// <summary>A key of the port itself, or nothing if it has something else to do. The game comes first, then the menu, then fast forward.</summary>
    public string Shortcut(PortSettings.Lookup lookup, Setting row)
    {
        var key = Value(lookup, row);
        bool isTaken = Settings.Any(s => s.Kind == "keys" && KeyNames.In(Value(lookup, s)).Contains(key))
            || row.Section != "menu" && Find("menu", "key") is Setting menu && Shortcut(lookup, menu) == key;
        return isTaken ? "" : key;
    }
}
