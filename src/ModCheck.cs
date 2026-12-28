using System.Text.Json;

namespace OpenApe;

sealed record Win(string Over, string In);

/// <summary>One line of the installed port's answer, including for a mod that is off or has lost its folder.</summary>
sealed record Mod(string Id, string Folder, string Name, string Version, string From, string State, string[] Kinds, string Changes,
    bool Source, string Sum, string CodeSum, Win[] Wins, string[] Says, string? Why = null, FromDisc? FromDisc = null)
{
    public bool Fits => State == "fits";
    public bool Asks => State == "asks";
    public bool IsLeftOut => !Fits && !Asks;  // also with a word of a later version of the port
    public bool ComesWithPort => From == "port";
    public string Title => ModJson.Line(Name, 72);
    public string Quoted => ModJson.Quoted(Title);

    public string Reason => Says.Length == 0 ? "" : ModJson.Line(Says[0], 240);
}

/// <summary>Only the port decides which mods can run together and which saves they use.</summary>
sealed record ModCheck(string Disc, string Cards, string[] Says, Mod[] Mods)
{
    sealed record Header(int Format, string Port, string Disc, string Cards, string[] Says);

    public static ModCheck Read(IEnumerable<string> lines)
    {
        try
        {
            using var reader = lines.GetEnumerator();
            if (!reader.MoveNext()) throw new InvalidDataException();
            var first = ModJson.Parse(reader.Current).Deserialize<Header>(PortAnswers.Json);
            if (first is not { Format: 1 } || PortVersion.From(first.Port) is null || first.Says.Contains(null)) throw new InvalidDataException();
            var mods = new List<Mod>();
            while (reader.MoveNext())
            {
                var mod = ModJson.Parse(reader.Current).Deserialize<Mod>(PortAnswers.Json);
                if (mod?.Id == "") continue;  // an entry of the list without an id, which nobody can switch or remove
                if (mod?.From is not (null or "player" or "port")) continue;  // an origin added in a later port
                if (mod is null || mod.Says.Contains(null) || mod.Kinds.Contains(null)
                    || mod.Wins.Contains(null) || !IsSum(mod.CodeSum) || !IsSum(mod.Sum) || mod.Asks && (mod.CodeSum == "" || mod.ComesWithPort))
                    throw new InvalidDataException();
                mods.Add(mod);
            }
            return new(first.Disc, first.Cards, first.Says, [.. mods]);
        }
        catch (JsonException e) { throw new InvalidDataException(null, e); }

        static bool IsSum(string text) => text == "" || PortSettings.IsCodeSum(text);
    }
}
