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

    // A root can be a junction, and a slot can leave that root through another one.
    // Check every spelling on the way, including a link inside work that leads back out.
    internal static string Resolve(string path, Action<string>? check = null)
    {
        // A Windows link can report an extended name for the same drive or share.
        static string Full(string value)
        {
            if (value.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) value = @"\\" + value[8..];
            else if (value.StartsWith(@"\\?\", StringComparison.Ordinal) && value.Length > 6 && value[5] == ':') value = value[4..];
            return Path.TrimEndingDirectorySeparator(Path.GetFullPath(value));
        }

        string full = Full(path);
        for (int links = 0; links <= 32; links++)
        {
            check?.Invoke(full);
            string here = Path.GetPathRoot(full)!;
            string[] names = full[here.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);
            bool followed = false;
            for (int i = 0; i < names.Length; i++)
            {
                here = Path.Combine(here, names[i]);
                FileAttributes attributes;
                try { attributes = File.GetAttributes(here); }
                catch (Exception e) when (e is DirectoryNotFoundException or FileNotFoundException) { return full; }
                if (!attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
                FileSystemInfo entry = attributes.HasFlag(FileAttributes.Directory) ? new DirectoryInfo(here) : new FileInfo(here);
                // A synced file can have the attribute without being a link.
                if (entry.ResolveLinkTarget(false) is not { } target) continue;
                full = Full(Path.Combine(target.FullName, string.Join(Path.DirectorySeparatorChar, names[(i + 1)..])));
                followed = true;
                break;
            }
            if (!followed) return full;
        }
        throw Linked();
    }

    static IEnumerable<string> Slots(string root) => [root, Path.Combine(root, "card1"), Path.Combine(root, "card2")];

    public IEnumerable<string> Locations() => Normal == "" ? [] : Slots(Normal).Concat(Slots(Apart)).Append(Before);

    // A link inside a saved copy can still depend on installer work, even when its parent is elsewhere.
    public IEnumerable<string> CopyLocations()
    {
        if (Normal == "") yield break;
        foreach (string root in new[] { Whole, Unfinished, UnfinishedApart }.Concat(Copies().Select(copy => copy.Folder)))
            if (Directory.Exists(root))
                foreach (var path in Slots(root)) yield return path;
    }

    // A link under a slot can lead back into staging even when the slot itself is elsewhere.
    // Visit the dependency before following it, including each intermediate link checked by Resolve.
    public IEnumerable<string> InstallerLocations()
    {
        if (Normal == "") return [];
        string[] roots = [Normal, Apart, Before, Whole, Unfinished, UnfinishedApart];
        return Dependencies(roots.Concat(History()));
    }

    IEnumerable<string> History()
    {
        string folder = Resolve(Before);
        if (!IsDirectory(folder)) yield break;
        CheckVolume(folder);
        foreach (string path in Directory.EnumerateDirectories(folder))
            if (CopyIn(path) is not null) yield return path;
    }

    static bool IsDirectory(string path)
    {
        try { return File.GetAttributes(path).HasFlag(FileAttributes.Directory); }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return false; }
    }

    static IEnumerable<string> Dependencies(IEnumerable<string> roots)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string root in roots)
        {
            yield return root;
            foreach (string path in Inspect(Resolve(root), 0)) yield return path;
        }

        IEnumerable<string> Inspect(string folder, int depth)
        {
            if (!IsDirectory(folder) || depth > 0 && !seen.Add(folder)) yield break;
            if (Path.GetPathRoot(folder) == folder) throw Mixed();
            if (depth > 16) throw Linked();  // same limit as FolderCopy
            foreach (var entry in new DirectoryInfo(folder).EnumerateFileSystemInfos())
            {
                bool linked = entry.Attributes.HasFlag(FileAttributes.ReparsePoint);
                if (linked) yield return entry.FullName;
                if (entry is not DirectoryInfo) continue;
                // Restrict the walk to save data. History supplies the dated roots separately.
                if (depth == 0 && entry.Name.ToLowerInvariant() is not ("card1" or "card2" or "mods")) continue;
                foreach (string path in Inspect(linked ? Resolve(entry.FullName) : entry.FullName, depth + 1))
                    yield return path;
            }
        }
    }

    void CheckIndependent()
    {
        // Compare across sets only. A player can use a single synchronized card for both normal slots.
        string[] Targets(string root) => [.. Slots(root).Select(path => Resolve(path) + Path.DirectorySeparatorChar)];
        var normal = Targets(Normal);
        foreach (var apart in Targets(Apart))
            if (normal.Any(path => path.StartsWith(apart, StringComparison.OrdinalIgnoreCase)
                || apart.StartsWith(path, StringComparison.OrdinalIgnoreCase)))
                throw new Trouble("Normal saves and saves with mods lead to the same place.",
                    "Keep both sets of saves and choose separate folders for them. Check the links for card1 and card2 as well.");
    }

    // A player can also pick a copy from another game's log folder.
    static readonly string[] SessionLogs = [.. Game.All.Select(game => game.Port + ".log")];

    // The port also retires old log sessions and automatic copies, but never copies marked "put back".
    public static bool SubjectToCleanup(string folder, string? logName = null)
    {
        string[] logs = logName is null || SessionLogs.Contains(logName) ? SessionLogs : [.. SessionLogs, logName];
        bool InCopy(string path)
        {
            for (DirectoryInfo? here = new(path); here is not null; here = here.Parent)
            {
                // Rotation considers child folders, never the root of a drive or share.
                if (here.Parent is not null)
                    foreach (string log in logs)
                        if (File.Exists(Path.Combine(here.FullName, log))) return true;
                if (here.Name.EndsWith(" with mods.unfinished", StringComparison.OrdinalIgnoreCase)) return true;
                if (here.Parent?.Name.EndsWith(" before mods", StringComparison.OrdinalIgnoreCase) == true
                    && (here.Name.ToLowerInvariant() is "unfinished" or "whole" || CopyIn(here.FullName) is { FromPutBack: false })) return true;
            }
            return false;
        }

        bool unsafePath = false;
        Resolve(folder, path => unsafePath |= InCopy(path));
        return unsafePath;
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
    public bool NeedsChoice(string next)
    {
        if (Normal == "" || !next.Equals(Path.GetFileName(Apart), StringComparison.OrdinalIgnoreCase)) return false;
        // The port skips the first-copy question if the second folder is already there.
        CheckIndependent();
        if (Directory.Exists(Apart)) return false;
        CheckRoot(Normal);
        return HasNormal;
    }

    public void Begin(bool withCopy)
    {
        if (Normal == "") return;
        CheckRestore();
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
        CheckRoot(copy, Kind.Snapshot);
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

    enum Kind { Live, Snapshot, Work }

    // A replacement is renamed into place. A dated snapshot is copied, so its independent slot links are safe.
    public void CheckRestore()
    {
        if (Normal == "") return;
        CheckIndependent();
        CheckRoot(Normal);
        CheckRoot(Apart);
        CheckRoot(Whole, Kind.Work);
        CheckRoot(Unfinished, Kind.Work);
        CheckRoot(UnfinishedApart, Kind.Work);

        // Even an unselected dated copy may use files that cleanup would remove.
        string[] work = [Whole, Unfinished, UnfinishedApart];
        var targets = work.Select(path => Resolve(path) + Path.DirectorySeparatorChar).ToArray();
        foreach (string dependency in Dependencies(History()))
            Resolve(dependency, candidate =>
            {
                string path = candidate + Path.DirectorySeparatorChar;
                if (targets.Any(root => path.StartsWith(root, StringComparison.OrdinalIgnoreCase)
                                     || root.StartsWith(path, StringComparison.OrdinalIgnoreCase)))
                    throw new Trouble("A saved copy uses a temporary save folder.",
                        "Keep both copies. Move the linked saves to a separate folder and update the link before trying again.");
            });
    }

    // Only a profile transfer copies the entire history, including interrupted work.
    public void CheckCopies()
    {
        if (Normal == "" || !Directory.Exists(Before)) return;
        CheckVolume(Before);
        foreach (var entry in new DirectoryInfo(Before).EnumerateFileSystemInfos())
        {
            if (entry is DirectoryInfo && (entry.Name.ToLowerInvariant() is "whole" or "unfinished")) continue;  // checked by CheckRestore
            if (entry is DirectoryInfo && CopyIn(entry.FullName) is not null) CheckRoot(entry.FullName, Kind.Snapshot);
            else CheckEntry(entry, Kind.Work);
        }
    }

    static void CheckVolume(string path)
    {
        string target = Resolve(path);
        if (Path.GetPathRoot(target) == target) throw Mixed();
    }

    static void CheckRoot(string path, Kind kind = Kind.Live)
    {
        CheckVolume(path);
        FileAttributes attributes;
        try { attributes = File.GetAttributes(path); }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return; }
        if (!attributes.HasFlag(FileAttributes.Directory)) throw Mixed();
        if (attributes.HasFlag(FileAttributes.ReparsePoint) &&
            (kind == Kind.Work || !Directory.Exists(path) || kind == Kind.Live && SubjectToCleanup(path))) throw Linked();
        foreach (var entry in new DirectoryInfo(path).EnumerateFileSystemInfos())
            CheckEntry(entry, kind);
    }

    static void CheckEntry(FileSystemInfo entry, Kind kind)
    {
        bool linked = entry.Attributes.HasFlag(FileAttributes.ReparsePoint);
        if (entry is FileInfo file)
        {
            if (linked) throw Linked();
            if (file.Length > 1 << 20) throw Mixed();
            return;
        }
        string name = entry.Name.ToLowerInvariant();
        if (name is not ("card1" or "card2" or "mods")) throw Mixed();
        if (linked)
        {
            if (kind == Kind.Work || name == "mods" || !Directory.Exists(entry.FullName) ||
                kind == Kind.Live && SubjectToCleanup(entry.FullName)) throw Linked();
            CheckVolume(entry.FullName);
        }
        foreach (var item in ((DirectoryInfo)entry).EnumerateFileSystemInfos("*", SearchOption.AllDirectories))
            if (item.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw Linked();
    }

    static Trouble Mixed() => new("There are other things beside the saves in this folder.",
        "Put card1 and card2 into a folder of their own, then choose that one.");

    static Trouble Linked() => new("The saves contain a link that could be lost when putting them back.",
        "Keep both copies and move the saves to a separate folder before trying again.");

    /// <summary>Finishes or removes what an interrupted try has left. No game may run: the port makes its copies here, too.</summary>
    public void CleanUp()
    {
        if (Normal == "" || Files.IsLink(Normal) || Files.IsLink(Before)) return;
        CheckRestore();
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
