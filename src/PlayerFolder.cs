namespace OpenApe;

sealed partial class Port
{
    /// <summary>
    /// Takes a folder that the player has chosen for the saves. A folder that has been one of a player is used as it is, with
    /// its settings. A folder with memory cards is only used for the saves. Any other one becomes the folder of the
    /// player, and gets a copy of the settings, saves and mods so far.
    /// </summary>
    /// <returns>What has happened, in a sentence.</returns>
    public async Task<string> TakeFolderAsync(string folder)
    {
        folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        if (Path.GetFileName(folder).ToLowerInvariant() is "card1" or "card2") folder = Path.GetDirectoryName(folder)!;  // one step too far
        string said = "";
        bool isPlayers = false;
        await WithSavesAsync("Close the game before choosing another folder.", saves =>
        {
            try { (isPlayers, said) = Take(folder, saves); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw Trouble.WithFiles(e, folder); }
        }, () => { if (isPlayers) settings.SetFolder(game, folder); });
        return said;
    }

    (bool IsPlayers, string Said) Take(string folder, ModSaves saves)
    {
        // Everything is put together in here. What an interrupted try has left must never be taken for the saves of a player.
        string fresh = Path.Combine(folder, ".open-ape-new");
        string ready = Path.Combine(fresh, "ready");
        if (Files.IsLink(fresh)) throw Ambiguous();
        if (File.Exists(ready))
        {
            // A stop after a rename leaves the completed copy partly here and partly in its final place.
            if (new FileInfo(ready).Length > 128 * 1024 || File.ReadAllLines(ready) is not [var source, var stamp, .. var pending]
                || source != PlayerFolder || !Guid.TryParseExact(stamp, "N", out _)) throw Ambiguous();
            string[] known = ["mods", "cards with mods", "cards before mods", "cards", SettingsName];
            if (!known.Where(pending.Contains).SequenceEqual(pending)) throw Ambiguous();
            Finish(pending, stamp);
            return (true, "The settings, saves and logs in this folder are used from now on.");
        }
        if (!Files.Delete(fresh)) throw new Trouble($"Windows does not delete {fresh}.", "Close the program that uses it, then try again.");
        if (File.Exists(Path.Combine(folder, SettingsName)) || folder.Equals(PlayerFolder, StringComparison.OrdinalIgnoreCase))
            return (true, "The settings, saves and logs in this folder are used from now on.");
        foreach (var cards in new[] { folder, Path.Combine(folder, "cards") })
        {
            if (!HasCards(cards)) continue;
            // A start with separate saves copies this folder. Never copy a whole drive or a disc image with it.
            if (Path.GetPathRoot(cards) == cards || new DirectoryInfo(cards).EnumerateFileSystemInfos().Any(entry =>
                entry is FileInfo { Length: > 1 << 20 } || entry is DirectoryInfo && entry.Name.ToLowerInvariant() is not ("card1" or "card2" or "mods")))
                throw new Trouble("There are other things beside the saves in this folder.", "Put card1 and card2 into a folder of their own, then choose that one.");
            string others = saves.HasOthers && !cards.Equals(saves.Normal, StringComparison.OrdinalIgnoreCase)
                ? $" Your saves with mods and the copies stay where they were, in {Path.GetDirectoryName(saves.Normal)}." : "";
            PlayerSettings.Set("game", "cards", cards);
            return (false, "The saves in this folder are used from now on." + others);
        }

        var player = PlayerSettings;
        using var installing = Directory.Exists(player.Mods) ? Files.TakeTurn(Path.Combine(player.Mods, ".install")) : null;
        using var editing = Directory.Exists(player.Mods) ? Files.TakeTurn(Path.Combine(player.Mods, ModList.FileName)) : null;
        bool hasSaves = saves.HasNormal || saves.HasOthers;
        bool hasMods = Directory.Exists(player.Mods) && Directory.EnumerateDirectories(player.Mods).Any(mod => !Path.GetFileName(mod).StartsWith('.'));
        // In this order they come out of the folder in the end. Without the settings none of the others is used, except for a whole folder with cards.
        var parts = new List<string>();
        var copy = new FolderCopy();
        void Add(string name, string from, Action<string, string> add)
        {
            if (!Directory.Exists(from)) return;
            parts.Add(name);
            add(from, Path.Combine(fresh, name));
        }
        Add("mods", player.Mods, copy.AddMods);
        Add("cards with mods", saves.Apart, copy.AddSaves);
        Add("cards before mods", saves.Before, copy.AddSaves);
        Add("cards", saves.Normal, copy.AddSaves);
        if (File.Exists(player.FilePath)) parts.Add(SettingsName);
        foreach (var name in parts)
        {
            string place = Path.Combine(folder, name);
            if (Directory.Exists(place) && !Directory.EnumerateFileSystemEntries(place).Any()) Directory.Delete(place);
            if (Path.Exists(place)) throw new Trouble($"There is already something called “{name}” in this folder.", "Choose another folder, or an empty one.");
        }

        try
        {
            copy.Write();
            Directory.CreateDirectory(fresh);
            if (parts.Contains(SettingsName)) File.WriteAllBytes(Path.Combine(fresh, SettingsName), File.ReadAllBytes(player.FilePath));
            var next = new PortSettings(Path.Combine(fresh, SettingsName), Versions.Find(SettingsName));
            (string Section, string Name, string? Usual)[] usual = [("game", "cards", "cards"), ("log", "folder", "logs"), ("mods", "folder", "mods")];
            next.SetAll([.. usual.Where(part => next.FolderIn(part.Section, part.Name, part.Usual!) != Path.Combine(fresh, part.Usual!))]);
            string stamp = Guid.NewGuid().ToString("N");
            foreach (string name in parts.Where(name => name != SettingsName))
                File.Create(Path.Combine(fresh, name, ".open-ape-" + stamp)).Dispose();
            File.WriteAllLines(ready + ".new", [PlayerFolder, stamp, .. parts]);
            File.Move(ready + ".new", ready);
            Finish(parts, stamp);
        }
        finally { if (!File.Exists(ready)) Files.Delete(fresh); }
        return (true, (hasSaves, hasMods) switch
        {
            (true, true) => "Your saves and mods were copied here. The old ones stay where they were.",
            (true, false) => "Your saves were copied here. The old ones stay where they were.",
            (false, true) => "Your mods were copied here, and new saves come into this folder.",
            _ => "New saves come into this folder.",
        } + (copy.LeftOutLinks ? " A link inside a mod was left out." : ""));

        Trouble Ambiguous() => new("There is another unfinished copy in this folder.", "Choose an empty folder.");

        void Finish(IEnumerable<string> names, string stamp)
        {
            var moved = new Stack<string>();
            string marker = ".open-ape-" + stamp;
            try
            {
                foreach (string name in names)
                {
                    string from = Path.Combine(fresh, name), to = Path.Combine(folder, name);
                    bool waiting = Path.Exists(from);
                    string place = waiting ? from : to;
                    if (Files.IsLink(place) || (name == SettingsName ? !File.Exists(place) : !File.Exists(Path.Combine(place, marker)))) throw Ambiguous();
                    if (!waiting) continue;
                    Files.Move(from, to);
                    moved.Push(name);
                }
            }
            catch
            {
                while (moved.TryPop(out string? name)) Files.Move(Path.Combine(folder, name), Path.Combine(fresh, name));
                throw;
            }
            File.Delete(ready);
            foreach (string name in names.Where(name => name != SettingsName)) File.Delete(Path.Combine(folder, name, marker));
            Directory.Delete(fresh);
        }
    }

    static bool HasCards(string folder) => Directory.Exists(Path.Combine(folder, "card1")) || Directory.Exists(Path.Combine(folder, "card2"));
}
