using System.Globalization;

namespace OpenApe;

/// <summary>A copy of the normal saves. The port makes one before they are used with mods, the launcher before it puts another one back.</summary>
sealed record SavesCopy(string Folder, DateTime Time, bool FromPutBack);

/// <summary>
/// The saves of a player: the normal ones, beside them those of mods that keep them apart, and the copies. Only one at a time may
/// change something here, so whoever calls a method that does has to hold the turn.
/// </summary>
sealed class ModSaves(string cards)
{
    const string Date = "yyyy-MM-dd HH-mm-ss", PutBackMark = " put back";

    /// <summary>What there is to say when a start uses the normal saves although the last one had those with mods.</summary>
    public const string Return = " The game then has your normal saves, and those with mods stay as they are.";

    public string Normal { get; } = Path.TrimEndingDirectorySeparator(cards);
    public string Apart => Normal == "" ? "" : Normal + " with mods";
    public string Before => Normal == "" ? "" : Normal + " before mods";

    // A copy that is not complete yet. The port has the same name for its own, and removes what is left of one.
    string Unfinished => Path.Combine(Before, "unfinished");

    // A complete one that is about to become the normal saves.
    string Whole => Path.Combine(Before, "whole");

    string UnfinishedApart => Apart + ".unfinished";

    /// <summary>Nothing if there is no place for saves yet.</summary>
    public IDisposable? TakeTurn() => Directory.Exists(Path.GetDirectoryName(Normal))
        ? Files.TakeTurn(Apart, "Your saves are being copied at the moment.", "Try again when that is done.") : null;

    /// <summary>The newest first.</summary>
    public SavesCopy[] Copies() => !Directory.Exists(Before) ? [] :
        [.. Directory.GetDirectories(Before).Select(CopyIn).OfType<SavesCopy>().OrderByDescending(copy => copy.Time)];

    static SavesCopy? CopyIn(string folder)
    {
        string name = Path.GetFileName(folder);
        bool isMarked = name.EndsWith(PutBackMark, StringComparison.Ordinal);
        if (isMarked) name = name[..^PutBackMark.Length];
        return DateTime.TryParseExact(name, Date, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) ? new(folder, time, isMarked) : null;
    }

    // The port clears up copies whose whole name is a date. What this one holds exists nowhere else, so its name says more.
    string NextCopy()
    {
        var time = DateTime.Now;
        // If the clock was set back, the newest copy still gets the latest date.
        if (Copies() is [{ Time: { Year: < 9999 } last }, ..] && last.AddSeconds(1) > time) time = last.AddSeconds(1);
        return Path.Combine(Before, time.ToString(Date, CultureInfo.InvariantCulture) + PutBackMark);
    }

    static bool HasFiles(string folder) => Directory.Exists(folder) && Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Any();

    public bool HasNormal => HasFiles(Normal);

    /// <summary>Whether there is anything that belongs to playing with mods.</summary>
    public bool HasOthers => HasFiles(Apart) || HasFiles(Before);

    /// <summary>Whether the next start is the first one that uses the saves with mods, and there are normal ones that it could begin with.</summary>
    public bool NeedsChoice(string next) => Normal != "" && next == Path.GetFileName(Apart) && !Directory.Exists(Apart) && HasNormal;

    public void Begin(bool withCopy)
    {
        if (Normal == "") return;
        if (Directory.Exists(Apart)) return;
        if (!withCopy) { Directory.CreateDirectory(Apart); return; }
        Files.Delete(UnfinishedApart);
        try
        {
            Copy(Normal, UnfinishedApart);
            Files.Move(UnfinishedApart, Apart);
        }
        finally { Files.Delete(UnfinishedApart); }
    }

    /// <summary>Makes a copy the normal saves again. Those of now become a copy themselves, so nothing is lost at any moment.</summary>
    /// <returns>Whether there were any now.</returns>
    public bool PutBack(string copy)
    {
        if (!Copies().Any(c => c.Folder == copy)) throw new Trouble("That copy is no longer here.", "Open Saves again.");
        if (Files.IsLink(Normal) || Files.IsLink(Before)) throw new Trouble("Your saves folder is a link to another place.", "Copy the saves there by hand.");
        CleanUp();
        bool hadSaves = HasNormal;
        string now = NextCopy();
        try
        {
            Copy(copy, Unfinished);
            Files.Move(Unfinished, Whole);
            if (!hadSaves && Directory.Exists(Normal)) Directory.Delete(Normal, recursive: true);  // only empty folders
            Files.Exchange(Whole, Normal, now);
        }
        finally { CleanUp(); }
        return hadSaves;
    }

    /// <summary>Finishes or removes what an interrupted try has left. No game may run: the port makes its copies here, too.</summary>
    public void CleanUp()
    {
        if (Normal == "" || Files.IsLink(Normal) || Files.IsLink(Before)) return;
        // The launcher was closed when the saves of then were away already.
        Files.Restore(Whole, Normal);
        foreach (var rest in new[] { Whole, Unfinished, UnfinishedApart }) Files.Delete(rest);
    }

    static void Copy(string from, string to)
    {
        // Cleanup is best effort. Never mix a slot from a failed attempt into this copy.
        if (Path.Exists(to))
            throw new Trouble("An unfinished copy of your saves is still in use.", "Close any program using it and try again.");
        var copy = new FolderCopy();
        copy.AddSaves(from, to);
        copy.Write();
    }
}
