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
    static readonly string[] WithTexts = ["game", "log", "tests"];

    // One letter for each byte, so that a broken letter in the file comes out as it was.
    static readonly Encoding Bytes = Encoding.Latin1;
    const string Mark = "\u00EF\u00BB\u00BF";  // of UTF-8, as some editors write it

    sealed record Line(string Section, string Name, string Before, string Value, string After);

    readonly string? template;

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
    public bool Has(string section, string name) => Find(Lines(ReadOwn()), section, name, null) is not null || Find(Lines(ReadUsual()), section, name, null) is not null;

    /// <summary>The value that counts: the last one of the player that makes sense, or else the usual one.</summary>
    public string? Get(string section, string name, Func<string, bool>? makesSense = null) =>
        Find(Lines(ReadOwn()), section, name, makesSense)?.Value ?? Usual(section, name);

    public string? Usual(string section, string name) => Find(Lines(ReadUsual()), section, name, null)?.Value;

    /// <summary>A value that is a single word, as the port reads it: a note may stand behind it, and for yes and no there are several words.</summary>
    public static string? Word(string? value) => value?.Split(';', '#')[0].Trim().ToLowerInvariant() switch
    {
        "on" or "true" or "1" => "yes",
        "off" or "false" or "0" => "no",
        var word => word,
    };

    /// <summary>A folder in the file counts from the folder of the file.</summary>
    public string FolderIn(string section, string name, string usual) =>
        Path.GetFullPath(Get(section, name) is { Length: > 0 } value ? value : usual, Folder);

    public string Cards => FolderIn("game", "cards", "cards");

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

    public void Set(string section, string name, string value)
    {
        try
        {
            // Read again each time: the player may have the same file open in an editor.
            var fresh = FilePath + ".new";
            Directory.CreateDirectory(Folder);
            File.WriteAllBytes(fresh, Bytes.GetBytes(Change(ReadOwn() ?? ReadUsual() ?? "", section, name, value)));
            File.Move(fresh, FilePath, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw Trouble.WithFiles(e, Folder);
        }
    }

    /// <summary>The same text with another value. The last line with this name counts, so that one is changed.</summary>
    static string Change(string text, string section, string name, string value)
    {
        var lines = Lines(text);
        var all = text.Split('\n').ToList();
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

    string? ReadUsual() => template is null ? null : Read(template);

    static string? Read(string file)
    {
        byte[] bytes;
        try { bytes = File.ReadAllBytes(file); }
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
            while (from < stop && whole[from] is ' ' or '\t') from++;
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
