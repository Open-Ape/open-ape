namespace OpenApe;

/// <summary>Only the player can say whether what is there may go. The same call with <see cref="Token"/> replaces it.</summary>
sealed class MayReplace(string title, string what, string question, string token) : Trouble(what, question)
{
    public string Title => title;

    /// <summary>Stands for what was there when the question came, so that an answer never counts for something else.</summary>
    public string Token => token;
}

/// <summary>A mod that has just been put in place.</summary>
/// <param name="IsUpdate">There was one already, so the player's choices for it stay as they are.</param>
sealed record AddedMod(ModInfo Info, bool Code, bool IsUpdate);

/// <summary>The player's folder. A second launcher may be opening it while the first is unpacking.</summary>
/// <param name="included">The folder with the mods of the port.</param>
/// <param name="release">Says which of those are really its own. Without it all of them are.</param>
/// <param name="beforeAChange">Throws if a game is running, because that may have files of a mod open. A new mod disturbs nobody.</param>
sealed class ModFolder(string folder, string included, Manifest? release = null, ModSaves? saves = null, Action? beforeAChange = null)
{
    // Each change has a folder of its own in here, so what Windows does not let go of is in nobody's way later.
    const string Changes = ".new", Done = "done";

    bool IsOfPort(string id) => release?.HasMod(id) ?? Directory.Exists(Path.Combine(included, id));

    public bool CanOpen(Mod mod) => CanOpen(mod, removing: false);

    bool CanOpen(Mod mod, bool removing)
    {
        try
        {
            if (!Path.IsPathFullyQualified(mod.Folder)) return false;
            var name = Path.GetFileName(mod.Folder);
            if (name.StartsWith('.') || !Manifest.SafePath(name)) return false;
            string full = Path.GetFullPath(mod.Folder);
            var parent = Path.GetDirectoryName(full);
            if (string.Equals(parent, included, StringComparison.OrdinalIgnoreCase))
            {
                // A player may also have added a folder beside the program. A shipped folder cannot be removed.
                if (!mod.ComesWithPort && IsOfPort(name)) return false;
            }
            else if (mod.ComesWithPort || !string.Equals(parent, folder, StringComparison.OrdinalIgnoreCase)) return false;
            CheckSaves([full], slots: removing);
            return Directory.Exists(full);
        }
        catch (Trouble) when (!removing) { return false; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return false; }
    }

    public bool CanRemove(Mod mod) => CanRemove(mod, removing: false);

    bool CanRemove(Mod mod, bool removing) => !mod.ComesWithPort && CanOpen(mod, removing)
        && (Files.IsLink(mod.Folder) || File.Exists(Path.Combine(mod.Folder, "mod.json")));

    // A move takes the last entry itself, not the target of a mod shortcut. Saves, on the other hand,
    // need every link on their way to the data. Walk the slots only under the change lock, never for each row.
    void CheckSaves(string[] changing, bool slots = true, bool restoring = false)
    {
        if (saves is null || saves.Normal == "") return;
        try
        {
            var entries = changing.Select(path => Path.Combine(Follow(Path.GetDirectoryName(path)!), Path.GetFileName(path))).ToArray();
            var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Protect(saves.Before);
            Cards(saves.Normal);
            Cards(saves.Apart);
            if (!slots) return;
            Cards(Path.Combine(saves.Before, "whole"));
            foreach (var copy in saves.Copies()) Cards(copy.Folder);

            void Cards(string root)
            {
                string real = Protect(root);
                if (!slots || !Attributes(real).HasFlag(FileAttributes.Directory)) return;
                foreach (string slot in new[] { "card1", "card2" })
                    Inspect(Protect(Path.Combine(real, slot)), 1);
            }

            void Inspect(string path, int depth)
            {
                if (!Attributes(path).HasFlag(FileAttributes.Directory) || !visited.Add(path)) return;
                if (depth > 16) throw new IOException(); // same limit as FolderCopy
                foreach (var item in new DirectoryInfo(path).EnumerateFileSystemInfos())
                    if (item.Attributes.HasFlag(FileAttributes.ReparsePoint)) Inspect(Protect(item.FullName), depth + 1);
                    else if (item is DirectoryInfo) Inspect(item.FullName, depth + 1);
            }

            string Protect(string path)
            {
                string real = Follow(path, Check);
                Check(real);
                return real;
            }

            void Check(string path)
            {
                for (int i = 0; i < entries.Length; i++)
                    if (Overlap(entries[i], path))
                        throw new Trouble($"Changing {changing[i]} could put your saves out of reach.",
                            "Move the saves to a separate folder and update any links to them first.");
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw new Trouble($"Open-Ape cannot check your saves in {saves.Normal} or the folders beside it.",
                "Check that the folders and their links can be opened, then try again.", e);
        }

        static bool Overlap(string a, string b)
        {
            if (!Path.EndsInDirectorySeparator(a)) a += Path.DirectorySeparatorChar;
            if (!Path.EndsInDirectorySeparator(b)) b += Path.DirectorySeparatorChar;
            return a.StartsWith(b, StringComparison.OrdinalIgnoreCase) || b.StartsWith(a, StringComparison.OrdinalIgnoreCase);
        }

        static FileAttributes Attributes(string path)
        {
            try { return File.GetAttributes(path); }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return 0; }
        }

        string Follow(string path, Action<string>? visit = null)
        {
            int left = 32;
            return Walk(path);

            string Walk(string full)
            {
                string here = Path.GetPathRoot(full)!;
                foreach (string name in full[here.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
                {
                    here = Path.Combine(here, name);
                    var attributes = Attributes(here);
                    if (!attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
                    if (--left < 0) throw new IOException();
                    visit?.Invoke(here);
                    FileSystemInfo link = attributes.HasFlag(FileAttributes.Directory) ? new DirectoryInfo(here) : new FileInfo(here);
                    here = Walk(link.ResolveLinkTarget(false)?.FullName ?? throw new IOException());
                    // A slot pointing into an interrupted update can start working again as soon as we put the mod back.
                    if (!restoring && Attributes(here) == 0) throw new IOException();
                }
                return here;
            }
        }
    }

    // One change at a time. It gets a folder for what it unpacks and takes away, and whatever happens in it, no mod is lost.
    T Change<T>(Func<string, T> action)
    {
        try
        {
            Directory.CreateDirectory(folder);
            using var turn = Files.TakeTurn(Path.Combine(folder, ".install"), "Another window of Open-Ape is changing your mods.", "Try again in a moment.");
            Recover();
            try { return action(Guid.NewGuid().ToString("N")[..8]); }
            finally { Recover(); }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw Trouble.WithFiles(e, folder); }
    }

    void Recover()
    {
        // Restore missing mods first. Check the resulting save paths before removing anything from either work folder.
        string[] work = [Path.Combine(folder, Changes), Path.Combine(included, Changes)];
        var ready = new List<string>();
        foreach (var all in work)
            if (!Files.IsLink(all) && Directory.Exists(all))
                foreach (var change in Directory.GetDirectories(all))
                    if (all == work[0] ? Files.IsLink(change) || BringBack(change) : IsRemoval(change))
                        ready.Add(change);
        CheckSaves(work);
        foreach (var change in ready)
        {
            if (Files.IsLink(change) || Files.Delete(Path.Combine(change, "old")))
                Files.Delete(change);  // the completion note goes last
            else
            {
                // If the second rename succeeded just before shutdown, there may be no completion
                // note yet. A locked old copy must not return after the new one is removed.
                string done = Path.Combine(change, Done);
                if (!File.Exists(done))
                {
                    using var note = new FileStream(done, FileMode.CreateNew, FileAccess.Write);
                }
            }
        }
        foreach (var all in work)
        {
            if (Files.IsLink(all)) Directory.Delete(all);
            else if (Directory.Exists(all) && !Directory.EnumerateFileSystemEntries(all).Any()) Files.Delete(all);
        }
    }

    // Only Remove works beside the port. Never restore a player mod from there or discard other files.
    static bool IsRemoval(string change)
    {
        string name = Path.GetFileName(change);
        return name.Length == 8 && name.All(char.IsAsciiHexDigitLower) && !Files.IsLink(change)
            && Directory.EnumerateFileSystemEntries(change).All(item => Path.GetFileName(item) == "removed" && Directory.Exists(item));
    }

    // If the launcher was closed between the two renames of an update, the previous mod still lies in here.
    bool BringBack(string change)
    {
        string old = Path.Combine(change, "old");
        if (Files.IsLink(old) || !Directory.Exists(old) || File.Exists(Path.Combine(change, Done))) return true;
        foreach (var previous in Directory.GetDirectories(old))
        {
            string name = Path.GetFileName(previous), place = Path.Combine(folder, name);
            if (!Manifest.IsModId(name) || Files.IsLink(previous) || !File.Exists(Path.Combine(previous, "mod.json"))) return false;
            if (Path.Exists(place))
            {
                if (Files.IsLink(place) || ModInfo.In(place, readSettings: false)?.Id != name) return false;
                continue;
            }
            CheckSaves([previous], restoring: true);
            try { Files.Restore(previous, place); }
            catch (Exception e) when (e is Trouble or IOException or UnauthorizedAccessException) { return false; }  // the next try may do it, and other mods do not have to wait for that
        }
        return true;
    }

    public void CleanUp()
    {
        if (Rest is not null) Change(_ => true);
    }

    /// <summary>The folder with what could not be deleted, or nothing. It does no harm, but only the player can do something about it.</summary>
    public string? Rest => Path.Combine(folder, Changes) is var rest && Directory.Exists(rest) ? rest : null;

    /// <param name="replace">The token of the question that the player has answered.</param>
    public AddedMod Install(string archive, string? replace = null, CancellationToken cancel = default) => Change(name =>
    {
        string change = Path.Combine(folder, Changes, name), unpacked = Path.Combine(change, "unpacked");
        var (mod, code) = ModArchive.Unpack(archive, unpacked, cancel);
        string place = Path.Combine(folder, mod.Id);
        CheckSaves([place]);
        if (IsOfPort(mod.Id)) throw new Trouble("This one is part of the port already.", "You can choose it in the list.");
        bool isUpdate = Path.Exists(place);
        if (isUpdate)
        {
            if (Files.IsLink(place)) throw new Trouble($"The folder {mod.Id} is a link to another place.", "Remove it from the list first, or change the mod there.");
            if (!File.Exists(Path.Combine(place, "mod.json")))
                throw new Trouble($"The folder {mod.Id} is already there.", "Move it out of the mods folder before adding this mod.");
            var old = ModInfo.In(place, readSettings: false);
            if (old is not null && old.Id != mod.Id) throw new Trouble($"The folder {mod.Id} belongs to another mod.", "Move it out of the mods folder first.");
            var question = old is null ? new MayReplace("A damaged copy", $"There is a damaged copy of {mod.Quoted}.", "Replace it?", "damaged")
                : old.Version.CompareTo(mod.Version) <= 0 ? null
                : new MayReplace("An older version", $"You have version {old.Version} of {mod.Quoted}.", $"Replace it with the older version {mod.Version}?", old.Version.ToString());
            if (question is not null && question.Token != replace) throw question;
            beforeAChange?.Invoke();
            Directory.CreateDirectory(Path.Combine(change, "old"));
        }
        cancel.ThrowIfCancellationRequested();
        if (isUpdate)
        {
            Files.Exchange(unpacked, place, Path.Combine(change, "old", mod.Id));
            // A locked file left in the old copy must never bring a removed mod back later.
            File.WriteAllText(Path.Combine(change, Done), "");
            return new AddedMod(mod, code, true);
        }
        Files.Move(unpacked, place);
        try
        {
            ModList.Change(folder, list =>
            {
                list.Switch(mod.Id, !code);
                if (!code) list.PutAbove(mod.Id, mod.Needs);
            });
        }
        catch
        {
            Files.Move(place, unpacked);
            throw;
        }
        return new AddedMod(mod, code, false);
    });

    /// <param name="sharedId">Another folder has the same mod, and the entry in the list belongs to that one.</param>
    public void Remove(Mod mod, bool sharedId) => Change(name =>
    {
        if (!CanRemove(mod, removing: true))
            throw new Trouble("This folder cannot be removed.", "Open the list again.");
        beforeAChange?.Invoke();
        // Beside it, because a mod that lies beside the program can be on another drive than the player's folder.
        string change = Path.Combine(Path.GetDirectoryName(mod.Folder)!, Changes, name), removed = Path.Combine(change, "removed");
        Directory.CreateDirectory(change);
        Files.Move(mod.Folder, removed);
        try { if (!sharedId && Manifest.IsModId(mod.Id)) ModList.Change(folder, list => { if (list.Has(mod.Id)) list.Switch(mod.Id, false); }); }
        catch
        {
            Files.Move(removed, mod.Folder);
            throw;
        }
        return true;
    });
}
