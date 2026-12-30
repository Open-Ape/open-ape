namespace OpenApe;

/// <summary>Something in the American game that the player can take from another disc: its name in the settings of the port, and what can stand there.</summary>
sealed record Replacement(string Key, string Name, (string Code, string Text)[] Values)
{
    /// <summary>What the American disc itself has.</summary>
    public string Own => Values[0].Code;
}

/// <summary>A disc that a replacement can come from: the setting with the place of its image, and how its boot program begins.</summary>
sealed record SecondDisc(string Key, string Name, string Boot);

/// <summary>A second image that the settings need, but that cannot be used now.</summary>
/// <param name="Path">Where it should be. Empty: nobody has said it.</param>
/// <param name="IsThere">There is a file, but it is not whole.</param>
sealed record LostDisc(SecondDisc Disc, string Path, bool IsThere);

/// <summary>
/// What a game that starts from the American disc can take from the player's own image of the European or Japanese one. The port reads
/// these settings in its part [game] (platform/settings.cpp and runtime/program/regional_disc.cpp there). While all of it is American it
/// opens no second image, and with another disc in use it ignores them.
/// </summary>
static class RegionalContent
{
    public static readonly SecondDisc European = new("pal_disc", "European", "SCES_"), Japanese = new("jp_disc", "Japanese", "SCPS_");

    const string FromEurope = " (European disc)", FromJapan = " (Japanese disc)";

    static readonly (string, string)[] FiveLanguages =
        [("uk", "British English" + FromEurope), ("fr", "French" + FromEurope), ("de", "German" + FromEurope), ("es", "Spanish" + FromEurope), ("it", "Italian" + FromEurope)];

    public static readonly Replacement Costumes = new("jp_costumes", "Japanese costumes", [("no", "American"), ("yes", "Japanese")]);

    /// <summary>In the order in which they are shown. The costumes are a box to tick and stand for themselves.</summary>
    public static readonly Replacement[] Choices =
    [
        new("voices", "Voices of the characters", [("us", "American English"), .. FiveLanguages, ("jp", "Japanese" + FromJapan)]),
        new("dialogue", "Dialogue and character songs", [("us", "American English"), .. FiveLanguages, ("jp", "Japanese" + FromJapan)]),
        new("monkey_text", "Names and notes of the monkeys", [("us", "American English"), .. FiveLanguages]),
        // The European films have 25 pictures a second, which the American game cannot show.
        new("films", "Films and cutscenes", [("us", "American English"), ("jp", "Japanese" + FromJapan)]),
        new("title", "Title screen logo and song", [("us", "American"), ("jp", "Japanese" + FromJapan)]),
        new("ratchet", "Monkey in the secret room", [("us", "SAL-3000 (American)"), ("uk", "Ape Ratchet" + FromEurope), ("jp", "Ape Ratchet" + FromJapan)]),
        // The European disc has another film in this place, so it is not offered.
        new("tape30", "Tape 30 in the Home Theater", [("us", "Ape Escape Academy (American)"), ("jp", "Ratchet & Clank 4" + FromJapan)]),
    ];

    /// <summary>Whether the port on this PC can do this at all. A player's settings can be newer than the port.</summary>
    public static bool IsIn(PortSettings settings) => settings.Usual("game", "ratchet") is not null;

    /// <summary>What counts: the last value that the port understands, or else the American one.</summary>
    public static string Now(PortSettings settings, Replacement what)
    {
        var word = PortSettings.Word(settings.Get("game", what.Key, value => what.Values.Any(v => v.Code == PortSettings.Word(value))));
        return what.Values.Any(v => v.Code == word) ? word! : what.Own;
    }

    /// <summary>The disc that such a value comes from, or nothing for the American one.</summary>
    public static SecondDisc? From(string code) => code switch { "us" or "no" => null, "jp" or "yes" => Japanese, _ => European };

    /// <summary>Which version of the game this disc is.</summary>
    public static Disc? In(Game game, SecondDisc second) =>
        game.Discs.FirstOrDefault(d => d.Runs != Runs.Never && d.Boot.StartsWith(second.Boot, StringComparison.Ordinal));

    /// <summary>Whether this is a whole image of that disc, as far as the quick look can tell. The port looks again at each start.</summary>
    public static bool IsOf(Game game, SecondDisc second, DiscImage image) => image.State == DiscState.Recognised && image.Disc == In(game, second);

    /// <summary>What a file is that cannot be taken, and what is needed.</summary>
    public static Trouble IsNot(Game game, DiscImage image, params SecondDisc[] wanted)
    {
        const double mega = 1 << 20;
        string what = image.State switch
        {
            DiscState.Recognised => $"This is the {image.Disc!.Name}.",
            DiscState.Damaged when image.Size < image.Disc!.Size => $"This image of the {image.Disc.Name} is not complete: {image.Size / mega:N0} of {image.Disc.Size / mega:N0} MB are there.",
            _ => GameCard.Describe(game, image, null).Answer,
        };
        return new(what, $"Choose a complete image of the {string.Join(" or the ", wanted.Select(w => w.Name))} version. Nothing was changed.");
    }

    /// <summary>
    /// The first image that the settings need and that is not there, or not whole. It only asks for the size of the file: the port looks closer.
    /// The image can be on a drive that is asleep or on a computer that does not answer, so the answer can take half a minute. The settings are read
    /// at once: a look at their file in the background would be in the way of the player who changes something meanwhile.
    /// </summary>
    public static Task<LostDisc?> LostAsync(Game game, PortSettings settings)
    {
        if (!IsIn(settings)) return Task.FromResult<LostDisc?>(null);
        var needed = Choices.Append(Costumes).Where(c => settings.Usual("game", c.Key) is not null).Select(c => From(Now(settings, c))).OfType<SecondDisc>().Distinct()
            .Select(second => (Disc: second, Path: settings.Get("game", second.Key) ?? "")).ToArray();
        return needed.Length == 0 ? Task.FromResult<LostDisc?>(null)
            : Task.Run(() => needed.Select(n => Look(game, settings.Folder, n.Disc, n.Path)).FirstOrDefault(lost => lost is not null));
    }

    static LostDisc? Look(Game game, string folder, SecondDisc second, string path)
    {
        try
        {
            if (path == "") return new(second, path, IsThere: false);
            path = Path.GetFullPath(path, folder);  // as the port does it with a path without a drive
            var file = new FileInfo(path);
            if (!file.Exists) return new(second, path, IsThere: false);
            return file.Length < In(game, second)?.Size ? new(second, path, IsThere: true) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return new(second, path, IsThere: false); }
    }

    /// <summary>Everything as on the American disc. The places of the other images stay for the next time.</summary>
    public static void UseAmerican(PortSettings settings)
    {
        settings.SetAll(Choices.Append(Costumes).Where(what => settings.Get("game", what.Key) is string now && now != what.Own)
            .Select(what => ("game", what.Key, (string?)what.Own)));
    }
}
