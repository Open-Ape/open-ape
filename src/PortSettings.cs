using System.Text;

namespace OpenApe;

/// <summary>
/// The settings file of a port. It belongs to the player and is a text for people, so only the value of a single line is ever
/// changed: notes, the order, and whatever this launcher does not know stay as they are, byte by byte. It is read as the port
/// itself reads it (platform/settings.cpp there).
/// </summary>
sealed class PortSettings
{
    // What follows a value is a note, but not in these parts: folders may have such letters in their names.
    static readonly string[] WithTexts = ["game", "log", "mods", "tests"];

    // One letter for each byte, so that a broken letter in the file comes out as it was.
    static readonly Encoding Bytes = Encoding.Latin1;
    const string Mark = "\u00EF\u00BB\u00BF";  // of UTF-8, as some editors write it

    sealed record Line(string Section, string Name, string Before, string Value, string After);

    readonly string? template;
    string? usual;
    List<Line>? defaults;

    /// <param name="file">The file of the player. It does not have to be there yet.</param>
    /// <param name="template">The file with all usual settings that comes with the port.</param>
    public PortSettings(string file, string? template)
    {
        FilePath = file;
        this.template = template;
    }

    public string FilePath { get; }

    public string Folder => Path.GetDirectoryName(FilePath)!;

    /// <summary>Whether the port has such a setting. An older or newer version can have fewer or others.</summary>
    public bool Has(string section, string name) => Find(Lines(ReadOwn()), section, name, null) is not null || Find(Defaults, section, name, null) is not null;

    /// <summary>The value that counts: the last one of the player that makes sense, or else the usual one.</summary>
    public string? Get(string section, string name, Func<string, bool>? makesSense = null) =>
        Find(Lines(ReadOwn()), section, name, makesSense)?.Value ?? Usual(section, name);

    public string? Usual(string section, string name) => Find(Defaults, section, name, null)?.Value;

    /// <summary>One value for each name. A controller's own lines override those for all controllers, regardless of order.</summary>
    public IEnumerable<string> All(string section, string? specific = null) => Defaults.Concat(Lines(ReadOwn()))
        .Where(l => l.Name != "" && (l.Section == section || l.Section == specific))
        .GroupBy(l => l.Name).Select(lines => (lines.LastOrDefault(l => l.Section == specific) ?? lines.Last()).Value);

    /// <summary>The last value in the file of the player that makes sense, or nothing.</summary>
    public delegate string? Lookup(string section, string name, Func<string, bool> makesSense);

    /// <summary>The file as it is now, for many questions in a row. The usual values are not in it: the program itself lists them.</summary>
    public Lookup ReadValues()
    {
        var lines = Lines(ReadOwn());
        return (section, name, makesSense) => Find(lines, section, name, makesSense)?.Value;
    }

    /// <summary>The models of controllers that have a part of their own, [controller dualsense].</summary>
    public IEnumerable<string> ControllerModels() => Lines(ReadOwn()).Select(l => l.Section).Distinct()
        .Where(s => s.StartsWith("controller ", StringComparison.Ordinal)).Select(s => s["controller ".Length..].Trim());

    /// <summary>A value that is a single word, as the port reads it: a note may stand behind it, and for yes and no there are several words.</summary>
    public static string? Word(string? value) => value?.Split(';', '#')[0].Trim().ToLowerInvariant() switch
    {
        "on" or "true" or "1" => "yes",
        "off" or "false" or "0" => "no",
        var word => word,
    };

    /// <summary>A folder in the file counts from the folder of the file.</summary>
    public string FolderIn(string section, string name, string usual, bool allowEmpty = false) =>
        ResolveFolder(section, name, Get(section, name), usual, allowEmpty);

    string ResolveFolder(string section, string name, string? value, string usual, bool allowEmpty)
    {
        if (allowEmpty && value == "") return "";
        try { return Path.GetFullPath(string.IsNullOrEmpty(value) ? usual : value, Folder); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new Trouble($"The folder name in [{section}] {name} is invalid.", $"Check that line in {FilePath}.", e);
        }
    }

    // Empty explicitly disables memory cards. Only a missing setting gets the default.
    public string Cards => FolderIn("game", "cards", "cards", allowEmpty: true);

    public string Mods => Path.TrimEndingDirectorySeparator(FolderIn("mods", "folder", "mods"));

    public bool ModsOn => Word(Get("mods", "on", word => Word(word) is "yes" or "no")) != "no";

    public string Logs => FolderIn("log", "folder", "logs");

    /// <summary>The same settings in another file, which is written anew. A player who has none yet has the usual ones.</summary>
    public PortSettings CopyTo(string file)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllBytes(file, Bytes.GetBytes(ReadOwn() ?? ReadUsual() ?? ""));
            return new(file, template);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw Trouble.WithFiles(e, Path.GetDirectoryName(file)!); }
    }

    static byte[] ForGame(string text)
    {
        var data = Bytes.GetBytes(text);
        if (data.Length > 1 << 20)
            throw new Trouble("This change would make the settings too long for the game to read.",
                "Shorten the settings file to 1 MB or less and try again.");
        return data;
    }

    public void Set(string section, string name, string value) => SetAll([(section, name, value)]);

    /// <summary>Several values in one go: afterwards either all of them stand in the file or none.</summary>
    public void SetAll(IEnumerable<(string Section, string Name, string? Value)> changes)
    {
        var edits = changes.ToArray();
        string Edited(string text) => edits.Aggregate(text, (now, edit) => Change(now, edit.Section, edit.Name, edit.Value));
        if (edits.Length == 0 || ReadOwn() is string same && Edited(same) == same) return;
        try
        {
            Directory.CreateDirectory(Folder);
            using var turn = Files.TakeTurn(FilePath);
            // Read again under the lock. The game may just have changed other lines.
            Files.Replace(FilePath, ForGame(Edited(ReadOwn() ?? ReadUsual() ?? "")));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw Trouble.WithFiles(e, Folder); }
    }

    // The caller holds the list lock. Roll permission back on a failed tick, even if a list from outside already said "on".
    public void AllowCode(Mod mod, Action writeList)
    {
        if (!mod.Asks || !Manifest.IsModId(mod.Id) || !IsCodeSum(mod.CodeSum)) throw new InvalidDataException();
        Directory.CreateDirectory(Folder);
        using var turn = Files.TakeTurn(FilePath);
        string? previous = ReadOwn();
        string text = Change(previous ?? ReadUsual() ?? "", "allowed code", mod.Id, mod.CodeSum);
        Files.Replace(FilePath, ForGame(text));
        try { writeList(); }
        catch
        {
            if (previous is null) File.Delete(FilePath);
            else Files.Replace(FilePath, Bytes.GetBytes(previous));
            throw;
        }
    }

    public static bool IsCodeSum(string value) => value.Length == 64 && value.All(char.IsAsciiHexDigitLower);

    // Check the saves and permissions against the same bytes. A later invalid sum cannot revoke an earlier grant.
    public (string Cards, (string Id, string Sum)[] Permissions) ReadProfile(string? stagedFile = null)
    {
        var lines = Lines(Read(stagedFile ?? FilePath, importing: true));
        string? cards = Find(lines, "game", "cards", null)?.Value ?? Usual("game", "cards");
        return (ResolveFolder("game", "cards", cards, "cards", allowEmpty: true),
            [.. lines.Where(line => line.Section == "allowed code" && line.Name != "" && IsCodeSum(line.Value))
                .GroupBy(line => line.Name).Select(group => (group.Key, group.Last().Value))]);
    }

    /// <summary>The same text with another value. The last line with this name counts, so that one is changed.</summary>
    static string Change(string text, string section, string name, string? value)
    {
        var lines = Lines(text);
        var all = text.Split('\n').ToList();
        // Without a value the usual one counts again, so no line with this name may stay. What the player has noted behind it does.
        if (value is null)
        {
            for (int i = lines.Count - 1; i >= 0; i--)
            {
                if (lines[i].Section != section || lines[i].Name != name) continue;
                if (lines[i].After.Trim() != "") all[i] = lines[i].After.TrimStart(' ', '\t');
                else if (i < all.Count - 1) all.RemoveAt(i);
                else all[i] = "";  // the last line, and nothing ends it
            }
            return string.Join('\n', all);
        }
        string end = text.Contains('\n') && !text.Contains("\r\n") ? "" : "\r";  // what stands before the \n
        value = Bytes.GetString(Encoding.UTF8.GetBytes(value));
        if (lines.FindLastIndex(l => l.Section == section && l.Name == name) is >= 0 and var at)
        {
            var line = lines[at];
            bool hasNote = line.After.Trim() != "";
            if (hasNote && WithTexts.Contains(section)) value = $"\"{value}\"";
            string gap = line.Value == "" && line.Before.EndsWith('=') ? " " : "";
            all[at] = line.Before + gap + value + (hasNote ? line.After : line.After.EndsWith('\r') ? "\r" : "");
        }
        else if (lines.FindLastIndex(l => l.Section == section) is >= 0 and var last && section != "")
        {
            while (all[last].Trim() == "") last--;  // behind the last line of its part that is not empty
            bool isEnd = last == all.Count - 1;
            if (isEnd) all[last] += end;
            all.Insert(last + 1, $"{name} = {value}{(isEnd ? "" : end)}");
        }
        else
        {
            if (all[^1] != "") { all[^1] += end; all.Add(""); }
            if (all.Count > 1) { all[^1] = end; all.Add(""); }  // an empty line between
            all.InsertRange(all.Count - 1, [$"[{section}]{end}", $"{name} = {value}{end}"]);
        }
        return string.Join('\n', all);
    }

    string? ReadOwn() => Read(FilePath);

    // The template belongs to a single installation. Only the player's file can change while that version is in use.
    string? ReadUsual() => template is null ? null : usual ??= Read(template);
    List<Line> Defaults => defaults ??= Lines(ReadUsual());

    static string? Read(string file, bool importing = false)
    {
        byte[] bytes;
        try
        {
            bytes = Files.Patiently(() =>
            {
                if (!importing) return File.ReadAllBytes(file);
                // The port stops at 1 MiB, even in the middle of a value. Never approve a different reading.
                using var input = File.OpenRead(file);
                long size = input.Length;
                if (size > 1 << 20)
                    throw new Trouble("This settings file is too large for the game to read in full.", "Choose another folder or shorten the file to 1 MB or less.");
                var data = new byte[size];
                input.ReadExactly(data);
                return data;
            });
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new Trouble($"Windows cannot read the settings file {file}.", "Close the program that uses it, then try again.", e);
        }
        if (bytes is [0xFF, 0xFE, ..] or [0xFE, 0xFF, ..])
            throw new Trouble("The settings file is stored as UTF-16, and the port cannot read that.", "Store it as UTF-8, or delete it to get the usual settings back.");
        return Bytes.GetString(bytes);
    }

    static Line? Find(List<Line> lines, string section, string name, Func<string, bool>? makesSense) =>
        lines.FindLast(l => l.Section == section && l.Name == name && makesSense?.Invoke(l.Value) != false);

    // Takes the file apart. Every line of the file is one here, so their numbers are the same.
    static List<Line> Lines(string? text)
    {
        var lines = new List<Line>();
        string section = "";
        foreach (var whole in text?.Split('\n') ?? [])
        {
            int start = lines.Count == 0 && whole.StartsWith(Mark) ? Mark.Length : 0;
            var trimmed = whole[start..].Trim(' ', '\t', '\r');
            bool mayBeText = WithTexts.Contains(section) && !(trimmed is ['[' or ';' or '#', ..]);
            int note = mayBeText ? -1 : whole.IndexOfAny([';', '#'], start);
            int stop = (note < 0 ? whole : whole[..note]).TrimEnd(' ', '\t', '\r').Length;
            var content = stop > start ? whole[start..stop].Trim(' ', '\t', '\r') : "";
            if (content is ['[', ..])
            {
                section = content.EndsWith(']') ? content[1..^1].Trim(' ', '\t', '\r').ToLowerInvariant() : "";
                if (section.StartsWith("controller ", StringComparison.Ordinal)) section = "controller " + section["controller ".Length..].TrimStart(' ', '\t');
                lines.Add(new(section, "", whole, "", ""));
                continue;
            }
            int equal = content == "" ? -1 : whole.IndexOf('=', start);
            if (equal < 0 || equal >= Math.Max(stop, start))
            {
                lines.Add(new(section, "", whole, "", ""));
                continue;
            }
            int from = equal + 1;
            while (from < stop && whole[from] is ' ' or '\t' or '\r') from++;
            string value = whole[from..Math.Max(from, stop)], after = whole[Math.Max(from, stop)..];
            // Windows copies paths with quotes around them. What follows the second one is a note.
            if (mayBeText && value.StartsWith('"') && value.IndexOf('"', 1) is > 0 and var second)
            {
                after = value[(second + 1)..] + after;
                value = value[1..second];
            }
            lines.Add(new(section, whole[start..equal].Trim(' ', '\t', '\r').ToLowerInvariant(), whole[..from], Encoding.UTF8.GetString(Bytes.GetBytes(value)), after));
        }
        return lines;
    }
}
