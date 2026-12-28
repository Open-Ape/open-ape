using System.Text.Json.Serialization;

namespace OpenApe;

/// <summary>What a mod takes from the player's own image of another disc. The files stay on that disc, and the port reads them from there.</summary>
/// <param name="What">In the words of its maker: "Eight more places", or "One more place".</param>
/// <param name="Needed">Without that disc the mod is left out.</param>
/// <param name="State">What the port says about the image: own, here, none, gone or wrong. A later version can have other words.</param>
sealed record FromDisc(string Disc, string What, bool Needed, string State)
{
    /// <summary>The port on this PC says nothing about it. Only the launcher uses this word.</summary>
    public const string Unknown = "unknown to the port";

    /// <summary>The sentence of the port about an image that it cannot use, or only in part. The list has a short one for it, so it stands on the page of the mod.</summary>
    [JsonIgnore]
    public string Says { get; init; } = "";

    /// <summary>Whether a sentence of the port is the one about this image. It has the words of the maker in it.</summary>
    public bool IsAbout(string sentence) => (IsMissing || State == "here") && Second is not null && What != "" && sentence.Contains(What) && sentence.Contains($"{Second!.Name} disc");

    /// <summary>The disc, if this launcher knows it and the game does not run from it anyway.</summary>
    public SecondDisc? Second => Disc == "jp" && State != "own" ? RegionalContent.Japanese : null;

    public bool IsMissing => Second is not null && State is "none" or "gone" or "wrong";

    /// <summary>The image is there, and something in it that the mod wants is damaged. Only the port knows that.</summary>
    public bool IsDamaged => State == "here" && Second is not null && Says != "";

    /// <summary>What is wrong with the chosen image, or nothing.</summary>
    public string Trouble => State switch
    {
        "gone" => " Its image cannot be found.",
        "wrong" => " The chosen image cannot be used.",
        "here" when IsDamaged => " A part of its image is damaged.",
        _ => "",
    };

    public bool NeedsImage => IsMissing || IsDamaged;

    /// <summary>The same line on the list and beside the setting, even before the player turns the mod on.</summary>
    public string Invitation
    {
        get
        {
            if (Needed || Disc != "jp" || ModJson.Line(What).TrimEnd('.') is not { Length: > 0 } what) return "";
            if (NeedsImage) return $"Not included without the Japanese disc: {what}. Everything else works with the disc you have.";
            return State is "here" or "own" ? $"With your Japanese disc: {what}." : "";
        }
    }

    /// <summary>For the list of mods, where the page of the mod says the rest. Nothing if all is well.</summary>
    public string Sign => !IsMissing && !IsDamaged ? ""
        : (State == "none" ? $"Runs without the {Second!.Name} disc." : IsDamaged ? $"The image of the {Second!.Name} disc is damaged." : $"The image of the {Second!.Name} disc cannot be used.")
            + " See Settings…";

    /// <summary>For the page of the mod.</summary>
    public string Sentence
    {
        get
        {
            // The words of the maker can be one thing or several, so they stand for themselves.
            string from = $"From {(State is "here" or "gone" ? "your" : "the")} {Second?.Name} disc: {ModJson.Line(What, 80)}.{Trouble}";
            string without = Needed ? "" : " The mod also runs without that disc.";
            return State switch
            {
                Unknown => $"{from} That needs a newer version of the port.",
                "none" => $"{from}{without} If you own the disc, choose your image of it.",
                // The port also knows what the image is instead, which part is missing, and whether the drive is there and does not answer.
                "gone" => $"{(Says == "" ? from : Says)}{(Says.Contains("does not answer") ? "" : " It was moved or renamed, or its drive is not connected.")}{without}",
                "wrong" => $"{(Says == "" ? from : Says)}{without}",
                "here" when IsDamaged => $"{Says}{without}",
                _ => from,
            };
        }
    }
}
