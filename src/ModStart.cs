using System.Globalization;
using System.Text;

namespace OpenApe;

/// <summary>The port alone writes start.txt. A power cut may have left the last line unfinished.</summary>
sealed record ModStart(string State, string Id, int BadStarts, bool Loaded)
{
    static readonly ModStart None = new("none", "", 0, false);

    public bool Forced => BadStarts >= 2;
    public bool Asks => BadStarts == 1 || BadStarts == 0 && State == "stopped" && Id != "";
    public string Without => BadStarts > 0 ? "all" : Asks ? Id : "";

    public string Sentence(string name)
    {
        if (Forced) return "The last starts with mods did not get going, so this one goes without them.";
        if (!Asks) return "";
        if (BadStarts == 0) return $"The game stopped in the mod {name}. Start without it this time?";
        var detail = Id == "" ? "" : Loaded ? $" (It stopped in {name}.)" : $" ({name} was being loaded.)";
        return $"The last start with mods did not get going.{detail} Start without mods this time?";
    }

    public static ModStart Read(string file)
    {
        try
        {
            var bytes = ModJson.Bytes(file);
            var lines = new UTF8Encoding(false, true).GetString(bytes, 0, Math.Max(0, Array.LastIndexOf(bytes, (byte)'\n'))).Split('\n').Select(line => line.TrimEnd('\r')).ToArray();
            const string prefix = "bad starts ";
            if (lines.Length < 4 || !lines[0].StartsWith(prefix, StringComparison.Ordinal)
                || !int.TryParse(lines[0].AsSpan(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out int previous) || previous > 999999
                || !lines[1].StartsWith("port ", StringComparison.Ordinal) || !lines[2].StartsWith("mods ", StringComparison.Ordinal)) return None;
            var (state, id) = (None.State, "");
            foreach (var line in lines.Skip(3))
                (state, id) = line.Split(' ') switch
                {
                    ["begins" or "loaded" or "runs" or "ended"] => (line, ""),
                    ["stopped", "-"] => ("stopped", ""),
                    [var what and ("loads" or "stopped"), var mod] when Manifest.IsModId(mod) => (what, mod),
                    _ => (None.State, ""),  // a later version of the port knows more, and only the last line counts
                };
            return state == None.State ? None : new(state, id, lines.Contains("runs") || state == "ended" ? 0 : previous + 1, lines.Contains("loaded"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or DecoderFallbackException) { return None; }
    }
}
