using System.ComponentModel;
using System.Diagnostics;

namespace OpenApe;

/// <summary>How a game has ended.</summary>
enum End { Normal, NotStarted, Stopped }

/// <summary>A running game, and which version of the port it is. Another one can be put in place while it runs.</summary>
sealed record RunningGame(Process Process, string Version);

/// <summary>The port of a game on this PC: gets it, starts it, and knows where the player's things are. Knows nothing of windows.</summary>
sealed class Port
{
    readonly Game game;
    readonly GitHub github;
    readonly Places places;
    readonly Settings settings;

    public Port(Game game, GitHub github, Places places, Settings settings)
    {
        (this.game, this.github, this.places, this.settings) = (game, github, places, settings);
        Versions = new PortFolder(places.PortOf(game), game.Port);
    }

    public PortFolder Versions { get; }

    /// <summary>The newest version that can be loaded, once GitHub has been asked.</summary>
    public Offer? Newest { get; private set; }

    DateTime asked;

    /// <summary>The same if it is newer than the one that is there.</summary>
    public Offer? Newer => Newest is not null && Versions.Current is not null && Newest.Manifest.Number.CompareTo(Versions.Current.Number) > 0 ? Newest : null;

    /// <summary>The folder of the player. A new version never touches it.</summary>
    public string PlayerFolder => settings.FolderFor(game) ?? places.PlayerOf(game);

    public string SettingsName => game.Port + ".ini";

    /// <summary>The settings file of the player.</summary>
    public PortSettings PlayerSettings => new(Path.Combine(PlayerFolder, SettingsName), Versions.Find(SettingsName));

    public async Task AskAsync(CancellationToken cancel)
    {
        Newest = await github.NewestAsync(game.Repository, cancel);
        asked = DateTime.UtcNow;
    }

    /// <summary>Loads and installs the newest version.</summary>
    public async Task GetAsync(Progress progress, CancellationToken cancel)
    {
        progress.Step = Step.Asking;
        if (Newest is null || DateTime.UtcNow - asked > TimeSpan.FromMinutes(10)) await AskAsync(cancel);
        var offer = Newest!;
        MayReplace(offer.Manifest.Version);
        using (Versions.Lock())
        {
            Versions.CheckSpace(offer.Manifest.Archive!.Size + offer.Manifest.UnpackedSize);
            string file;
            try
            {
                file = Versions.FileFor(offer.Manifest.Archive);
                await Task.Run(() => github.LoadAsync(offer, file, progress, cancel), cancel);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw Trouble.WithFiles(e, Versions.Folder); }
            await Task.Run(() => Versions.Install(file, offer.Manifest, offer.IsTest, progress, cancel), cancel);
        }
    }

    /// <summary>Installs a version from an archive on this PC.</summary>
    public Task InstallAsync(string archive, Progress progress, CancellationToken cancel) => Task.Run(() =>
    {
        progress.Step = Step.Unpacking;
        MayReplace(PortFolder.ManifestIn(archive, game.Port).Version);
        using (Versions.Lock()) Versions.Install(archive, null, isTest: false, progress, cancel);
    }, cancel);

    void MayReplace(string version)
    {
        if (FindRunning() is not RunningGame running) return;
        running.Process.Dispose();
        if (running.Version == version) throw new Trouble($"Version {version} is running.", "Close the game, then try again.");
    }

    /// <summary>Removes what an interrupted start has left.</summary>
    public void CleanUp() => Locked(Versions.CleanUp);

    public void GoBack() => Locked(Versions.GoBack);

    void Locked(Action action)
    {
        if (!Directory.Exists(Versions.Folder)) return;
        try { using (Versions.Lock()) action(); }
        catch (Exception e) when (e is Trouble or IOException or UnauthorizedAccessException) { }  // another window is at it, or Windows does not let us: next time
    }

    public ProcessStartInfo StartOf(DiscImage image, PortSettings with) =>
        new(Versions.Program, ["--settings", with.FilePath, "--disc", image.FilePath]) { WorkingDirectory = Path.GetDirectoryName(Versions.Program) };

    /// <summary>The second image that a start with this disc needs and that cannot be used now, or nothing.</summary>
    public Task<LostDisc?> LostWithAsync(DiscImage? image)
    {
        if (image?.Disc is Disc disc && disc.Boot == game.First.Boot && Versions.Current is not null)
            try { return RegionalContent.LostAsync(game, PlayerSettings); }
            catch (Trouble) { }  // the settings cannot be read now: the port will say so
        return Task.FromResult<LostDisc?>(null);
    }

    // The settings for a single start without content of another disc. The file lies beside the player's own, because their paths count
    // from its folder, so saves and logs stay the same.
    string OnceFile => Path.Combine(PlayerFolder, $"{game.Port} (this time).ini");

    PortSettings OnlyAmerican()
    {
        var once = PlayerSettings.CopyTo(OnceFile);
        RegionalContent.UseAmerican(once);
        return once;
    }

    /// <summary>Starts the game. It is a program of its own and goes on when the launcher is closed.</summary>
    /// <param name="onlyAmerican">This time without what the settings take from another disc. The settings stay as they are.</param>
    public RunningGame Start(DiscImage image, bool onlyAmerican = false)
    {
        if (Versions.Missing is string file) throw IsMissing(file);
        try { Directory.CreateDirectory(PlayerFolder); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw Trouble.WithFiles(e, PlayerFolder); }
        var with = onlyAmerican ? OnlyAmerican() : PlayerSettings;
        try { return new(Process.Start(StartOf(image, with))!, Versions.Current!.Version); }
        catch (Win32Exception e)
        {
            throw e.NativeErrorCode is 225 or 226 ? Trouble.TakenAway(Versions.Current!.Program, e)
                : new Trouble($"Windows could not start the game: {e.Message.TrimEnd('.', ' ')}.", "Get the port again if this does not go away.", e);
        }
    }

    public static Trouble IsMissing(string file) => new($"{file} is missing.", "A virus scanner may have taken it away. Get the port again.");

    /// <summary>A game that is already running, also if an earlier launcher has started it.</summary>
    public RunningGame? FindRunning()
    {
        if (Versions.Current is null) return null;
        RunningGame? found = null;
        foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(Versions.Current.Program)))
        {
            if (found is null && VersionOf(process) is string version) found = new(process, version);
            else process.Dispose();
        }
        return found;

        // Its program lies in the folder with the number of the version. Somebody may have others elsewhere.
        string? VersionOf(Process process)
        {
            try
            {
                if (process.MainModule?.FileName is not string program) return null;  // it is just ending
                var place = Path.GetRelativePath(Versions.Folder, program).Split(Path.DirectorySeparatorChar);
                return place.Length > 1 && PortVersion.From(place[0]) is not null ? place[0] : null;
            }
            catch (Exception e) when (e is Win32Exception or InvalidOperationException) { return null; }  // of another user, or just gone
        }
    }

    /// <summary>Waits for the end of the game and says what kind of end it was.</summary>
    public async Task<End> EndOfAsync(RunningGame running)
    {
        using var process = running.Process;
        await process.WaitForExitAsync();
        int code = process.ExitCode;
        var time = process.ExitTime - process.StartTime;
        if (code == 0) Locked(() => Versions.HasRun(running.Version));
        try { File.Delete(OnceFile); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }  // the next such start writes it anew
        return code == 0 ? End.Normal : code == 1 && time < TimeSpan.FromMinutes(1) ? End.NotStarted : End.Stopped;
    }

    /// <summary>The folder of the last start, with its log. Their names are dates, so the last one is the newest.</summary>
    public string? LastLog
    {
        get
        {
            try
            {
                var logs = PlayerSettings.Logs;
                if (!Directory.Exists(logs)) return null;
                return Directory.GetDirectories(logs).Where(f => File.Exists(Path.Combine(f, game.Port + ".log"))).Order(StringComparer.Ordinal).LastOrDefault() ?? logs;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or Trouble) { return null; }
        }
    }

    /// <summary>
    /// Takes a folder that the player has chosen for the saves. A folder that has been one of a player is used as it is, with
    /// its settings. A folder with memory cards is only used for the saves. Any other one becomes the folder of the
    /// player, and gets a copy of the settings and saves so far.
    /// </summary>
    /// <returns>What has happened, in a sentence.</returns>
    public string TakeFolder(string folder)
    {
        folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        if (Path.GetFileName(folder).ToLowerInvariant() is "card1" or "card2") folder = Path.GetDirectoryName(folder)!;  // one step too far
        try
        {
            if (File.Exists(Path.Combine(folder, SettingsName)))
            {
                settings.SetFolder(game, folder);
                return "The settings, saves and logs in this folder are used from now on.";
            }
            foreach (var cards in new[] { folder, Path.Combine(folder, "cards") })
            {
                if (!HasCards(cards)) continue;
                PlayerSettings.Set("game", "cards", cards);
                return "The saves in this folder are used from now on.";
            }
            var old = PlayerSettings;
            bool hasCards = HasCards(old.Cards);
            string into = Path.Combine(folder, "cards");
            Directory.CreateDirectory(folder);
            if (hasCards) Copy(old.Cards, into);
            if (File.Exists(old.FilePath)) File.Copy(old.FilePath, Path.Combine(folder, SettingsName));
            settings.SetFolder(game, folder);
            // The copies are used, not the old places, wherever these were.
            foreach (var (section, name, usual) in new[] { ("game", "cards", "cards"), ("log", "folder", "logs") })
                if (PlayerSettings.FolderIn(section, name, usual) != Path.Combine(folder, usual)) PlayerSettings.Set(section, name, usual);
            return hasCards ? "Your saves were copied here. The old ones stay where they were." : "New saves come into this folder.";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw Trouble.WithFiles(e, folder); }
    }

    static bool HasCards(string folder) => Directory.Exists(Path.Combine(folder, "card1")) || Directory.Exists(Path.Combine(folder, "card2"));

    static void Copy(string from, string to)
    {
        foreach (var folder in Directory.GetDirectories(from, "*", SearchOption.AllDirectories).Prepend(from))
            Directory.CreateDirectory(Path.Combine(to, Path.GetRelativePath(from, folder)));
        foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
            File.Copy(file, Path.Combine(to, Path.GetRelativePath(from, file)));
    }
}
