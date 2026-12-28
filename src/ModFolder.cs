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

    public bool CanOpen(Mod mod)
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
            return !ContainsSaves(full) && Directory.Exists(full);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return false; }
    }

    public bool CanRemove(Mod mod) => !mod.ComesWithPort && CanOpen(mod)
        && (Files.IsLink(mod.Folder) || File.Exists(Path.Combine(mod.Folder, "mod.json")));

    bool ContainsSaves(string path)
    {
        if (saves is null) return false;
        // A move takes the last entry itself, not the target of a mod shortcut. Its parents can be aliases.
        string physical = Path.Combine(Resolve(Path.GetDirectoryName(path)!), Path.GetFileName(path));
        foreach (string place in new[] { saves.Normal, saves.Apart, saves.Before })
            if (Overlap(path, place) || Overlap(physical, Resolve(place))) return true;
        return false;

        static bool Overlap(string a, string b)
        {
            a += Path.DirectorySeparatorChar;
            b += Path.DirectorySeparatorChar;
            return a.StartsWith(b, StringComparison.OrdinalIgnoreCase) || b.StartsWith(a, StringComparison.OrdinalIgnoreCase);
        }

        static string Resolve(string full)
        {
            for (var part = new DirectoryInfo(full); part is not null; part = part.Parent)
                if (Files.IsLink(part.FullName))
                {
                    var target = part.ResolveLinkTarget(true) ?? throw new IOException("The folder link cannot be followed.");
                    return Path.GetFullPath(Path.GetRelativePath(part.FullName, full), target.FullName);
                }
            return full;
        }
    }

    // One change at a time. It gets a folder for what it unpacks and takes away, and whatever happens in it, no mod is lost.
    T Change<T>(Func<string, T> action)
    {
        try
        {
            if (ContainsSaves(Path.Combine(folder, Changes))) throw new Trouble("The mods and saves share a folder.", "Choose a separate folder for saves.");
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
        foreach (var mods in new[] { folder, included })
        {
            string all = Path.Combine(mods, Changes);
            if (Files.IsLink(all)) Directory.Delete(all);
            if (!Directory.Exists(all)) continue;
            foreach (var change in Directory.GetDirectories(all))
                if (Files.IsLink(change) || BringBack(change) && Files.Delete(Path.Combine(change, "old")))
                    Files.Delete(change);  // the completion note goes last
            if (!Directory.EnumerateDirectories(all).Any()) Files.Delete(all);
        }
    }

    // If the launcher was closed between the two renames of an update, the previous mod still lies in here.
    bool BringBack(string change)
    {
        string old = Path.Combine(change, "old");
        if (Files.IsLink(old) || !Directory.Exists(old) || File.Exists(Path.Combine(change, Done))) return true;
        foreach (var previous in Directory.GetDirectories(old))
        {
            string place = Path.Combine(folder, Path.GetFileName(previous));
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
        if (ContainsSaves(place)) throw new Trouble("This folder holds your saves.", "Choose a separate folder for saves.");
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
        if (!CanRemove(mod))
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
