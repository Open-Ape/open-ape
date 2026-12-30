using System.ComponentModel;
using System.Diagnostics;

namespace OpenApe;

/// <summary>How a game has ended.</summary>
enum End { Normal, NotStarted, Stopped }

/// <summary>A running game, and which version of the port it is. Another one can be put in place while it runs.</summary>
sealed record RunningGame(Process Process, string Version, string? TemporarySettings = null);

/// <summary>The port of a game on this PC: gets it, starts it, and knows where the player's things are. Knows nothing of windows.</summary>
sealed partial class Port
{
    readonly Game game;
    readonly GitHub github;
    readonly Places places;
    readonly Settings settings;

    public Port(Game game, GitHub github, Places places, Settings settings)
    {
        (this.game, this.github, this.places, this.settings) = (game, github, places, settings);
        ModState = new Mods(game, this);
        Versions = new PortFolder(places.PortOf(game), game.Port, InstallerProfiles);
    }

    // This window can still be using one profile after another window has chosen a different one.
    // Reading launcher.json again protects both without switching the player under a running game.
    PortSettings[] InstallerProfiles()
    {
        var latest = new Settings(places.Settings);
        if (latest.ReadProblem is Trouble problem) throw problem;

        var current = PlayerSettings;
        string next = Path.Combine(latest.FolderFor(game) ?? places.PlayerOf(game), SettingsName);
        if (next == current.FilePath) return [current];
        string? template = Versions.Current is { } version ? Path.Combine(Versions.FolderOf(version), SettingsName) : null;
        return [current, new PortSettings(next, template)];
    }

    public Mods ModState { get; }
    public PortFolder Versions { get; }
    public PadStream Pads { get; } = new();

    /// <summary>The newest version that can be loaded, once GitHub has been asked.</summary>
    public Offer? Newest { get; private set; }

    DateTime asked;

    /// <summary>The same if it is newer than the one that is there.</summary>
    public Offer? Newer => Newest is not null && Versions.Current is not null && Newest.Manifest.Number.CompareTo(Versions.Current.Number) > 0 ? Newest : null;

    /// <summary>The folder of the player. A new version never touches it.</summary>
    public string PlayerFolder => settings.FolderFor(game) ?? places.PlayerOf(game);

    public string SettingsName => game.Port + ".ini";

    sealed record Installation(Manifest? Version, PortSettings Settings);
    volatile Installation? installation;

    /// <summary>The installed template, shared by every page until the version or the player's folder changes.</summary>
    public PortSettings PlayerSettings
    {
        get
        {
            var current = Versions.Current;
            string path = Path.Combine(PlayerFolder, SettingsName);
            var here = installation;
            if (here is null || !ReferenceEquals(here.Version, current) || here.Settings.FilePath != path)
                installation = here = new(current, new(path, current is null ? null : Path.Combine(Versions.FolderOf(current), SettingsName)));
            return here.Settings;
        }
    }

    public async Task AskAsync(CancellationToken cancel)
    {
        Newest = await github.NewestAsync(game.Repository, cancel);
        asked = DateTime.UtcNow;
    }

    /// <summary>Loads and installs the newest version.</summary>
    public Task GetAsync(Progress progress, CancellationToken cancel) => ChangeVersionAsync(async () =>
    {
        progress.Step = Step.Asking;
        if (Newest is null || DateTime.UtcNow - asked > TimeSpan.FromMinutes(10)) await AskAsync(cancel);
        var offer = Newest!;
        MayReplace(offer.Manifest.Version);
        using (Versions.Lock())
        {
            Files.CheckSpace(Versions.Folder, offer.Manifest.Archive!.Size + offer.Manifest.UnpackedSize);
            string file;
            try
            {
                file = Versions.FileFor(offer.Manifest.Archive);
                await Task.Run(() => github.LoadAsync(offer, file, progress, cancel), cancel);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw Trouble.WithFiles(e, Versions.Folder); }
            await Task.Run(() => Versions.Install(file, offer.Manifest, offer.IsTest, progress, cancel), cancel);
        }
    });

    /// <summary>Installs a version from an archive on this PC.</summary>
    public Task InstallAsync(string archive, Progress progress, CancellationToken cancel) => ChangeVersionAsync(() => Task.Run(() =>
    {
        progress.Step = Step.Unpacking;
        MayReplace(PortFolder.ManifestIn(archive, game.Port).Version);
        using (Versions.Lock()) Versions.Install(archive, null, isTest: false, progress, cancel);
    }, cancel));

    /// <summary>Play and new mod checks wait here while an installer or cleanup has the program.</summary>
    public Task Changing { get; private set; } = Task.CompletedTask;

    public async Task ChangeVersionAsync(Func<Task> work)
    {
        var (previous, done) = (Changing, new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
        Changing = done.Task;
        try
        {
            ModState.StartOver();
            await previous;
            await Task.WhenAny(ModState.Looking);
            await Pads.Pause();
            try { await work(); }
            finally { Pads.Resume(); }
        }
        finally { done.SetResult(); }
    }

    void MayReplace(string version)
    {
        if (FindRunning() is not RunningGame running) return;
        running.Process.Dispose();
        if (running.Version == version) throw new Trouble($"Version {version} is running.", "Close the game, then try again.");
    }

    // Some things would pull the ground from under a running game.
    void NotWhileRunning(string what, string advice = "Try again once it has closed.")
    {
        if (FindRunning() is not RunningGame running) return;
        running.Process.Dispose();
        throw new Trouble(what, advice);
    }

    /// <summary>Removes what an interrupted start has left.</summary>
    public void CleanUp()
    {
        // The Settings page already explains a failed read. The default folder cannot vouch for the missing selection.
        if (settings.ReadProblem is not null) return;
        Versions.CheckPlayer();  // report a conflict before any of the startup cleanup
        Locked(Versions.CleanUp);
        // Another window's new selection could even be inside this profile's previous work.
        if (InstallerProfiles().Length > 1) return;
        foreach (var next in new Action[] { () => { if (SupportsMods) Mods.CleanUp(); }, CleanUpSaves })
            try { next(); }
            catch (Exception e) when (e is Trouble or IOException or UnauthorizedAccessException or ArgumentException) { }  // next time

        void CleanUpSaves()
        {
            var saves = new ModSaves(PlayerSettings.Cards);
            using var turn = saves.TakeTurn();
            NotWhileRunning("The game may be copying them.");
            saves.CleanUp();
        }
    }

    /// <summary>The work with the saves that is going on. The window stays open until it has come to its end.</summary>
    public Task Saving { get; private set; } = Task.CompletedTask;

    /// <summary>Does something with the saves, on a thread of its own. No game may run then, and none starts before it is done.</summary>
    /// <param name="close">What to say if one runs.</param>
    /// <param name="last">What there is to do on the thread of the caller before a game can start again.</param>
    public Task WithSavesAsync(string close, Action<ModSaves> action, Action? last = null)
    {
        var work = Work();
        Saving = Task.WhenAll(Saving, work);
        return work;

        async Task Work()
        {
            var saves = new ModSaves(PlayerSettings.Cards);
            try
            {
                using var turn = await Task.Run(saves.TakeTurn);
                await Task.Run(() =>
                {
                    NotWhileRunning(close);
                    action(saves);
                });
                last?.Invoke();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw Trouble.WithFiles(e, saves.Normal); }
        }
    }

    public static readonly PortVersion FirstWithMods = new(0, 1, 4, "");

    // The player's own file can come from a newer version. Only the template of this release counts.
    public bool SupportsMods
    {
        get
        {
            try
            {
                return Versions.Current is Manifest release && release.Number.CompareTo(FirstWithMods) >= 0
                    && PlayerSettings.Usual("mods", "on") is not null;
            }
            catch (Trouble) { return false; }
        }
    }

    public ModFolder Mods
    {
        get
        {
            var settings = PlayerSettings;
            var version = Versions.Current ?? throw new Trouble("The port is no longer here.", "Get it again.");
            return new(settings.Mods, Path.Combine(Versions.FolderOf(version), "mods"), version, new ModSaves(settings.FolderIn("game", "cards", "cards")),
                () => NotWhileRunning("The game is using this mod.", "Close the game, then try again."));
        }
    }

    /// <summary>Asks the port about all mods.</summary>
    /// <param name="without">A mod to leave out for this check. The answer says which saves it would use.</param>
    /// <returns>Nothing if there was no answer.</returns>
    public async Task<ModCheck?> CheckModsAsync(DiscImage? disc, CancellationToken stop, string? without = null)
    {
        if (!SupportsMods) return null;
        var start = StartOf(disc, PlayerSettings, without is null ? null : new ModLaunch(ModUse.Omit, OmittedId: without));
        var lines = new List<string>();
        int size = 0;
        bool complete = await PortAnswers.ReadAsync(start, PortAnswers.Mods, line =>
        {
            if ((size += line.Length) > PortAnswers.MostText || lines.Count > 20000) throw new InvalidDataException();
            lines.Add(line);
            return Task.CompletedTask;
        }, stop).ConfigureAwait(false);
        if (!complete) return null;
        try { return ModCheck.Read(lines); }
        catch (InvalidDataException) { return null; }
    }

    public void GoBack() => Locked(Versions.GoBack);

    void Locked(Action action)
    {
        if (!Directory.Exists(Versions.Folder)) return;
        Pads.Pause().GetAwaiter().GetResult();
        try { using (Versions.Lock()) action(); }
        catch (Exception e) when (e is Trouble or IOException or UnauthorizedAccessException) { }  // another window is at it, or Windows does not let us: next time
        finally { Pads.Resume(); }
    }

    public ProcessStartInfo StartOf(DiscImage? image, PortSettings with, ModLaunch? launch = null)
    {
        var start = new ProcessStartInfo(Versions.Program, ["--settings", with.FilePath, "--disc", image?.FilePath ?? ""])
        {
            WorkingDirectory = Path.GetDirectoryName(Versions.Program),
        };
        if (launch is { Use: not ModUse.Normal })
        {
            start.ArgumentList.Add(launch.Use == ModUse.Off ? "--mods" : "--without");
            start.ArgumentList.Add(launch.Use switch { ModUse.Off => "off", ModUse.Retry => "-", _ => launch.OmittedId! });
        }
        return start;
    }

    public Func<Game, PortSettings, Task<LostDisc?>> LookForDisc = RegionalContent.LostAsync;

    /// <summary>The second image that a start with this disc needs and that cannot be used now, or nothing.</summary>
    public Task<LostDisc?> LostWithAsync(DiscImage? image)
    {
        if (image?.Disc is Disc disc && disc.Boot == game.First.Boot && Versions.Current is not null)
            try { return LookForDisc(game, PlayerSettings); }
            catch (Trouble) { }  // the settings cannot be read now: the port will say so
        return Task.FromResult<LostDisc?>(null);
    }

    /// <summary>Where the launcher has seen a complete image of this disc before, or nothing.</summary>
    public string? KnownImageOf(SecondDisc second) => RegionalContent.In(game, second) is Disc disc ? settings.PathOf(game, disc) : null;

    // The list and a mod's settings both choose the same image as Regional content.
    // Use the same validation on all three pages. A read from a sleeping drive can outlive the choice.
    public async Task<SecondDisc?> ChooseImageAsync(SecondDisc? wanted, string path, Func<bool> current)
    {
        SecondDisc[] fitting = wanted is null ? [RegionalContent.European, RegionalContent.Japanese] : [wanted];
        var settings = PlayerSettings;
        var before = fitting.ToDictionary(s => s.Key, s => settings.Get("game", s.Key));
        var image = await Task.Run(() => DiscImage.Read(path, [game]));
        if (!current() || PlayerFolder != settings.Folder) return null;
        var second = fitting.FirstOrDefault(s => RegionalContent.IsOf(game, s, image));
        if (second is null) throw RegionalContent.IsNot(game, image, fitting);
        if (settings.Get("game", second.Key) != before[second.Key]) return null;
        settings.Set("game", second.Key, image.FilePath);
        return second;
    }

    public void ForgetImage(SecondDisc second)
    {
        var player = PlayerSettings;
        if (RegionalContent.Choices.Append(RegionalContent.Costumes).Any(c => player.Usual("game", c.Key) is not null
            && RegionalContent.From(RegionalContent.Now(player, c)) == second))
            throw new Trouble("Other choices still use this disc.", "Change them in Regional content first.");
        // Never clear the choice while the next mod check could restore it from history.
        if (RegionalContent.In(game, second) is Disc disc) settings.ForgetEarlier(game, disc);
        try { player.Set("game", second.Key, ""); }
        catch (Trouble e)
        {
            throw new Trouble("The disc is out of the launcher history but still in the game settings.", $"{e.Message} {e.Advice}", e);
        }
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
    public RunningGame Start(DiscImage image, bool onlyAmerican = false, ModLaunch? launch = null)
    {
        if (Versions.Missing is string file) throw IsMissing(file);
        try { Directory.CreateDirectory(PlayerFolder); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw Trouble.WithFiles(e, PlayerFolder); }
        bool regionalOff = onlyAmerican && Versions.Current!.Number.CompareTo(FirstWithMods) >= 0;
        var with = onlyAmerican && !regionalOff ? OnlyAmerican() : PlayerSettings;
        var start = StartOf(image, with, launch);
        if (regionalOff)
        {
            start.ArgumentList.Add("--regional");
            start.ArgumentList.Add("off");
        }
        try
        {
            using var turn = TurnForStart();
            Pads.Pause().GetAwaiter().GetResult();
            try { return new(Process.Start(start)!, Versions.Current!.Version, onlyAmerican && !regionalOff ? with.FilePath : null); }
            finally { Pads.Resume(); }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw Trouble.WithFiles(e, PlayerFolder); }
        catch (Win32Exception e)
        {
            throw e.NativeErrorCode is 225 or 226 ? Trouble.TakenAway(Versions.Current!.Program, e)
                : new Trouble($"Windows could not start the game: {e.Message.TrimEnd('.', ' ')}.", "Get the port again if this does not go away.", e);
        }

        // Nobody may be copying the saves now, nor begin with it before the game can be found. What else is wrong with their folder the port says itself.
        IDisposable? TurnForStart()
        {
            try { return new ModSaves(with.Cards).TakeTurn(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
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
                _ = process.SafeHandle;  // kept open from now on, or nobody could ask how it has ended
                // There is no main module in the first moments of a program.
                if (process.MainModule?.FileName is not string program || PortAnswers.IsQuestion(process)) return null;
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
        await Pads.Pause(playing: true);
        try { await process.WaitForExitAsync(); }
        finally { Pads.Resume(played: true); }
        int code = process.ExitCode;
        var time = process.ExitTime - process.StartTime;
        if (code == 0) await ChangeVersionAsync(() => Task.Run(() => Locked(() => Versions.HasRun(running.Version))));
        try { if (running.TemporarySettings is string once) File.Delete(once); }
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
}
