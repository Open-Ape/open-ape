namespace OpenApe;

/// <summary>One game: its disc image, its port, and Play.</summary>
sealed class GameCard : Card
{
    readonly Settings settings;
    readonly Button choose = TextButton("&Choose disc image…");
    readonly Button main = new() { Height = 56, Anchor = AnchorStyles.Left | AnchorStyles.Right };
    readonly PathLabel fileName = new() { Margin = Padding.Empty };
    readonly Label answer = LiveLabel(), advice = LiveLabel();
    readonly Label amount = new() { AutoSize = true, Anchor = AnchorStyles.Right, Margin = Padding.Empty };
    readonly ProgressBar checking = Bar("Checking the disc image"), loading = Bar("Getting the port");
    readonly Line state = new("State"), version = new("Version");
    readonly TextLink options, mods, tested, works;
    readonly System.Windows.Forms.Timer clock = new() { Interval = 100 };
    CancellationTokenSource check = new();
    DiscImage? image, before;
    int percent;

    Progress? job;              // of getting or installing a port
    CancellationTokenSource? stop;
    Trouble? trouble;           // with the last job or start
    bool wasStopped;            // the last job, by the player
    bool isRunning => Mods.Running;
    bool isStarting, isAsking;
    bool isWaiting;             // for a drive with a second image, before the start
    TaskCompletionSource skip = new();  // the player does not want to wait for the mods
    LostDisc? lost;             // a second image that the settings need
    int looks;
    End ended;
    bool updated;
    ModLaunch? launch;

    public GameCard(Game game, Settings settings, Port port)
    {
        (Game, this.settings, Port) = (game, settings, port);
        AccessibleName = game.Name;
        AccessibleRole = AccessibleRole.Grouping;
        ColumnCount = 2;
        ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        // Labels begin a few pixels inside their edge, the larger the font the more. The left margins make up for that.
        var title = new Label { Text = game.Name, AutoSize = true, UseMnemonic = false, Font = MainWindow.Heading(1.6f), Margin = new Padding(0, 0, 0, 16) };
        choose.AccessibleName = $"Choose disc image for {game.Name}";
        choose.Margin = new Padding(5, 0, 8, 0);
        answer.Font = MainWindow.Heading(1);
        answer.Margin = new Padding(16, 22, 0, 2);
        advice.Margin = new Padding(16, 0, 0, 0);
        checking.Margin = new Padding(19, 6, 0, 0);
        main.Font = MainWindow.Heading(1.3f);
        main.Margin = new Padding(5, 0, 0, 0);
        var way = new TableLayoutPanel { AccessibleName = "Progress", ColumnCount = 2, Dock = DockStyle.Fill, Margin = new Padding(5, 0, 0, 0) };
        way.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        way.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        loading.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        loading.Margin = new Padding(0, 0, 8, 0);
        way.Controls.Add(loading, 0, 0);
        way.Controls.Add(amount, 1, 0);
        options = new TextLink("&Settings", () => WantsPage?.Invoke(SettingsPage!));
        mods = new TextLink("&Mods", () => WantsPage?.Invoke(ModsPage!));
        tested = new TextLink("&What has been tested", () => WantsPage?.Invoke(TestedPage!));
        works = TextLink.ToPage("&What works so far", game.Page);
        var links = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(2, 12, 0, 0), AccessibleName = "More" };
        links.Controls.AddRange(options, mods, tested, works, new TextLink("&Install from a file…", ChooseArchive));

        Control[] rows = [title, choose, answer, advice, checking, main, way, state, version, links];
        for (int row = 0; row < rows.Length; row++)
        {
            // The progress bars keep their places while they are hidden, so that nothing jumps.
            RowStyles.Add(rows[row] == checking ? new RowStyle(SizeType.Absolute, 30) : rows[row] == way ? new RowStyle(SizeType.Absolute, 26) : new RowStyle(SizeType.AutoSize));
            Controls.Add(rows[row], 0, row);
            if (rows[row] == choose) Controls.Add(fileName, 1, row);
            else SetColumnSpan(rows[row], 2);
        }

        choose.Click += (_, _) => Choose();
        main.Click += (_, _) => { if (Port.Versions.Current is null || NeedsNewer) Get(); else Play(); };
        // The window looks at the work, not the other way round: work that calls a window that is just closing would crash.
        clock.Tick += (_, _) => { checking.Value = percent; ShowJob(); };
        ModsPage = new ModsPage(game, port);
        SettingsPage = new SettingsPage(game, port, settings, ModsPage.Question);
        TestedPage = new TestedPage(game, port);
        // Laying out a hidden card scrolls the active page back to its focused control. Back refreshes the card anyway.
        Mods.Changed += _ => { if (Visible) RefreshPort(); };
        SettingsPage.Closed += Mods.RefreshAnswer;
        SettingsPage.Regional.Closed += Mods.RefreshAnswer;  // a mod may use the same image
        SettingsPage.Regional.UsedByMods = () => Mods.EnabledForPlay ? Mods.Data?.DiscUse ?? "" : "";
        Present(settings.PathFor(game) is string path ? new DiscImage(path, DiscState.Reading) : null);
    }

    public Game Game { get; }

    public Port Port { get; }

    string padModel = "";
    internal void MenuHintFor(string model)
    {
        padModel = model;
        SettingsPage.Picture.MenuHintFor(model);
        SettingsPage.Bindings.MenuHintFor(model);
        RefreshPort();
    }

    internal bool CanPlay => main.Enabled && Port.Versions.Current is not null && !NeedsNewer;

    internal void PlayFromPad()
    {
        if (CanPlay) main.PerformClick();
    }

    public SettingsPage SettingsPage { get; }

    public TestedPage TestedPage { get; }

    public Mods Mods => Port.ModState;
    public ModsPage ModsPage { get; }

    /// <summary>Where the image on the card stands in the order in which files were given to the window.</summary>
    public int Turn;

    public event Action<string>? FileChosen;

    /// <summary>The player has looked for the port and found a mod.</summary>
    public event Action<string>? ModChosen;

    public event Action<Page>? WantsPage;

    /// <summary>What there is to do at the start: look for a running game, tidy up, and ask for a newer version.</summary>
    public async void Begin()
    {
        LookForGame();
        try { await Tidy(Port.CleanUp); }
        catch (Trouble e)
        {
            trouble = e;
            RefreshPort();
            return;
        }
        if (settings.AsksFor(Game)) await Ask(byHand: false);
    }

    // Changes the folder of the port without words. No game starts meanwhile, and it can end with another version.
    async Task Tidy(Action action)
    {
        await Port.ChangeVersionAsync(() => Task.Run(action));
        RefreshPort();
        LookForSecondDisc();
    }

    async Task Ask(bool byHand)
    {
        isAsking = true;
        RefreshPort();
        try { await Port.AskAsync(CancellationToken.None); }
        // Whoever has the port can play without a network. Only somebody who still needs it, or who has asked for a newer one, is told.
        catch (Trouble e) { if ((byHand || Port.Versions.Current is null) && job is null) trouble = e; }
        isAsking = false;
        RefreshPort();
    }

    // Also the image of the second disc can be on a drive that is asleep, so nobody waits for the answer here.
    async void LookForSecondDisc()
    {
        (int turn, var shown) = (++looks, image);
        var found = await Port.LostWithAsync(shown);
        if (turn != looks || found == lost) return;
        lost = found;
        RefreshPort();
    }

    async void Choose()
    {
        using var dialog = new OpenFileDialog { Filter = "Disc images (*.iso)|*.iso|All files (*.*)|*.*" };
        dialog.Title = $"Choose the image of your {Game.Name} disc";
        if (await FilePage.Open(this, dialog, FileKind.Disc)) FileChosen?.Invoke(dialog.FileName);
    }

    /// <summary>Shows the image, and checks the whole file if nobody has done that before.</summary>
    public async void Take(DiscImage? given)
    {
        check.Cancel();
        check = new CancellationTokenSource();
        var cancel = check.Token;
        if (given?.State == DiscState.Recognised && settings.Md5Of(given) is string md5) given = given.Judge(md5);
        Present(given);
        if (given?.State != DiscState.Recognised) return;

        var result = await Task.Run(() => given.Check(value => percent = value, cancel));
        if (!cancel.IsCancellationRequested) Present(result);
    }

    /// <summary>The file that is being read belongs to another card: shows again what was here before.</summary>
    public void GiveBack(DiscImage reading)
    {
        if (image == reading) Take(before);
    }

    void Present(DiscImage? shown)
    {
        image = shown;
        if (Port.Versions.Current is not null) trouble = null;  // it was about another disc
        SettingsPage.Regional.PrimaryDisc = shown?.Disc;
        if (image?.State != DiscState.Reading) before = image;
        if (image?.Game == Game) settings.Remember(Game, image);
        fileName.Visible = image is not null;
        fileName.Show(image?.FilePath, onlyName: true);
        checking.Value = percent = 0;
        lost = null;
        Mods.ForDisc(image);
        RefreshPort();
        LookForSecondDisc();
        if (main.Enabled && choose.Focused) main.Focus();  // Enter now goes on
        Invalidate();
    }

    /// <summary>One sentence about the image, and one that says what follows from it.</summary>
    /// <param name="here">The version of the port on this PC, or nothing.</param>
    /// <param name="newest">The newest one that can be loaded, once GitHub has answered. Without a port on this PC it is the one that counts.</param>
    public static (string Answer, string Advice) Describe(Game game, DiscImage? image, Manifest? here, Manifest? newest = null)
    {
        var port = here ?? newest;
        string playable = game.NamesFor(port);
        string? name = image?.Disc?.Name;
        string chooseThis = $"Choose the .iso file made from your own {game.Name} disc.";
        return image?.State switch
        {
            null => (chooseThis, $"The {playable} will do. You can also drop it on this window."),
            DiscState.Reading => ("The disc image is being read.", "This takes a moment if the drive was asleep."),
            DiscState.Missing => ("This file cannot be found.", "Connect the drive it was on, or choose the image again."),
            DiscState.InUse => ("Another program is using this file.", "Close that program, then choose the image again."),
            DiscState.Unreadable => ("Windows cannot read this file.", "Check the drive it is on, or choose another copy."),
            DiscState.OtherFormat => ($"This is a {Path.GetExtension(image.FilePath).ToLowerInvariant()} file, but a plain .iso file is needed.",
                "Unpack or convert it, then choose the .iso file."),
            DiscState.NotADisc => ("This is not a disc image.", chooseThis),
            DiscState.NoGame => ("There is no PlayStation 2 game in this disc image.", chooseThis),
            DiscState.OtherGame when image.Serial is null => ("This is another game or an unknown version.", chooseThis),
            DiscState.OtherGame => ($"This is another game or an unknown version ({image.Serial}).", chooseThis),
            DiscState.NotForPlay => ($"This is the {name}, not the game from the shops.", $"Choose an image of the {playable}."),
            DiscState.Damaged => ($"This is the {name}, but it is damaged or changed.",
                "Copy the file again, or make a new image from your disc."),
            DiscState.Recognised => (image.Disc!.ProgramSha1 is null ? "It is not certain yet which version this is." : $"This is the {name}.",
                "The whole file is being checked. A good copy needs this only once."),
            DiscState.Complete when image.Disc!.RunsWith(port) == Runs.Now => ($"This is the {name}, and the copy is complete.", "The port runs this version."),
            _ => ($"This is the {name}, and the copy is complete.",
                here is not null && newest is not null && newest.Number.CompareTo(here.Number) > 0 && image.Disc!.RunsWith(newest) == Runs.Now
                    ? $"Version {here.Version} of the port cannot run it yet, but the new version {newest.Version} can."
                : here is not null && newest is null ? $"Version {here.Version} of the port cannot run it. Perhaps a newer one can."
                : $"The port runs the {playable} so far, but not this one."),
        };
    }

    /// <summary>Also called when the player returns to the window, because something may have changed meanwhile.</summary>
    public void LookForGame()
    {
        if (!isRunning && Port.FindRunning() is RunningGame game) Watch(game);
        else RefreshPort();
        LookForSecondDisc();
    }

    bool RunsWith(Manifest? port) => image?.State == DiscState.Complete && image.Disc!.RunsWith(port) == Runs.Now;

    /// <summary>The port on this PC is too old for the disc, and the newest one is not.</summary>
    bool NeedsNewer => Port.Versions.Current is Manifest here && !RunsWith(here) && Port.Newer is Offer newer && RunsWith(newer.Manifest);

    /// <summary>Decides from everything that is known what the card says and which button does what.</summary>
    void RefreshPort()
    {
        var current = Port.Versions.Current;
        (answer.Text, advice.Text) = Describe(Game, image, current, Port.Newest?.Manifest);
        checking.Visible = image?.State == DiscState.Recognised;
        clock.Enabled = checking.Visible || job is not null;

        string? missing = isRunning ? null : Port.Versions.Missing;
        bool isReady = RunsWith(current), needsNewer = NeedsNewer;
        (string text, main.Enabled) = isRunning ? ("Is running", false)
            : needsNewer ? job is not null ? ($"Getting version {Port.Newer!.Manifest.Version}…", false) : ($"&Get version {Port.Newer!.Manifest.Version}{SizeOf(Port.Newer)}", true)
            : current is not null ? (lost is null ? "&Play" : "&Play with American content", isReady && missing is null && !isStarting && job is null)
            : job is not null ? ($"Getting {Game.Name}…", false)
            : ($"&Get {Game.Name}{SizeOf(Port.Newest)}", true);
        main.Text = text;
        main.AccessibleName = current is null ? text.Replace("&", "") : $"{text.Replace("&", "")}: {Game.Name}";
        options.Visible = current is not null;
        mods.Visible = Port.SupportsMods;
        mods.Enabled = job is null;
        mods.Text = Mods.EnabledForPlay && Mods.Data is { Count: > 0 } data ? $"&Mods: {data.Names.Replace("&", "&&")}" : "&Mods";
        tested.Visible = Port.Versions.Find(TestedPage.FileName) is not null;
        works.Visible = !tested.Visible;

        ShowState(current, missing, isReady, needsNewer);
        ShowVersion(current, isReady, needsNewer);
    }

    void ShowState(Manifest? current, string? missing, bool isReady, bool needsNewer)
    {
        if (job is not null) ShowJob();
        else if (trouble is not null) state.Say($"{trouble.Message} {trouble.Advice}", trouble.Page is null ? null : "Open the p&age", () => TextLink.Open(this, trouble.Page!));
        else if (isRunning) state.Say(launch?.Notice ?? "The game is running. It goes on when you close this window.");
        else if (missing is not null) state.Say($"{Port.IsMissing(missing).Message} {Port.IsMissing(missing).Advice}", "Get it &again", Get);
        else if (isWaiting) state.Say(Mods.DriveIsSilent);
        else if (isStarting && !Mods.Looking.IsCompleted) state.Say(Mods.WaitsForDrive ? Mods.DriveIsSilent : "Looking at your mods…", "Play witho&ut mods", () => skip.TrySetResult());
        else if (isReady && lost is not null)
            state.Say(ended == End.Stopped ? $"The game has stopped by itself. {RegionalPage.Sentence(lost)} Choose it again to go on from there, or play without it from your last save."
                : $"{RegionalPage.Sentence(lost)} You can play without it this time, or choose it again.", "C&hoose again", () => WantsPage?.Invoke(SettingsPage.Regional));
        else if (ended == End.Stopped) state.Say("The game has stopped by itself. Press Play again: it may offer to go on from there.", "Open the &log", OpenLog);
        else if (ended == End.NotStarted) state.Say("The game did not start. Its message said why.", "Open the &log", OpenLog);
        else if (wasStopped) state.Say("Stopped. What has arrived is kept for the next try.");
        else if (current is null) state.Say(isAsking || Port.Newest is not null ? "The port is not on this PC yet." : "");
        else if (launch?.OmittedName is string name) state.Say($"It went well without {name}. Switch it off?", "Switch it o&ff", DisableOmitted);
        else if (ShowUpdate) state.Say(Mods.Data!.AfterUpdate(current!.Version), "&OK", () => { updated = false; ShowReady(); });
        else if (isReady && Mods is { EnabledForPlay: true, WaitsForDrive: true, Data: null }) state.Say(Mods.DriveIsSilent);
        else if (isReady && Mods.EnabledForPlay && Mods.HasFailed) state.Say(Mods.Failure);
        else if (isReady)
            state.Say(((Mods.EnabledForPlay ? Mods.Data?.Ready : null) ?? "Ready to play.")
                + (padModel != "" ? Port.PadHint(Port.PlayerSettings, padModel) : Port.MenuKey is string key ? KeyNames.MenuHint(key) : ""));
        else if (needsNewer) state.Say("To play this disc, get the new version.");
        else if (image?.State is DiscState.Reading or DiscState.Recognised) state.Say("You can play when the check is done.");
        else state.Say($"To play, choose a complete {Game.NamesFor(current)}.");
        loading.Visible = amount.Visible = job is not null;
    }

    void ShowVersion(Manifest? current, bool isReady, bool needsNewer)
    {
        if (job is not null) version.Say(Port.Newest is null ? "" : About(Port.Newest.Manifest, Port.Newest.IsTest));
        else if (ShowUpdate && Port.Versions.Before is Manifest previous)
            version.Say(About(current!, Port.Versions.IsTest), $"&Back to {previous.Version}", GoBack);
        else if (current is not null && ended == End.Stopped && Port.Versions.Before is Manifest old && RunsWith(old))
            version.Say($"This was the first time with version {current.Version}.", $"&Back to {old.Version}", GoBack);
        else if (needsNewer) version.Say($"Version {current!.Version} is on this PC. Your saves and settings stay as they are.");
        else if (Port.Newer is Offer newer) version.Say($"There is a newer version: {newer.Manifest.Version}{(newer.IsTest ? ", a test version" : "")}.", $"&Get it{SizeOf(newer)}", Get);
        else if (Port.Newest?.TooNew is PortVersion number && (current is null || number.CompareTo(current.Number) > 0))
            version.Say($"There is a newer version: {number}. It needs a newer launcher.", "Get the lau&ncher", () => TextLink.Open(this, NewerFormat.Launcher));
        else if (current is not null && Port.Newest is null && !isAsking && image?.State == DiscState.Complete && !isReady)
            version.Say(About(current, Port.Versions.IsTest), "Loo&k for a newer one", () => { trouble = null; _ = Ask(byHand: true); });
        else if (current is not null) version.Say(About(current, Port.Versions.IsTest));
        else version.Say(Port.Newest is Offer offer ? About(offer.Manifest, offer.IsTest) : "");
    }

    // The button that was there may be gone. Play is what comes next.
    void ShowReady()
    {
        RefreshPort();
        if (main.Enabled) main.Focus();
    }

    bool ShowUpdate => updated && !isRunning && Port.Versions.Before is not null && Mods.Data?.List.On.Length > 0;

    async void GoBack()
    {
        if (isRunning || job is not null) return;
        (ended, updated) = (End.Normal, false);
        await Tidy(Port.GoBack);
        ShowReady();
    }

    async void DisableOmitted()
    {
        if (launch?.OmittedId is not string id) return;
        trouble = await Mods.Edit(list => list.Switch(id, false));
        if (trouble is null) launch = null;
        if (!IsDisposed) ShowReady();
    }

    static string SizeOf(Offer? offer) => offer is null ? "" : $" ({Trouble.Size(offer.Manifest.Archive!.Size)})";

    public static string About(Manifest port, bool isTest) => $"Version {port.Version} of {port.Day}{(isTest ? ", a test version" : "")}.";

    // How far the work is. Only the sentence is read out, not every percent.
    void ShowJob()
    {
        if (job is null) return;
        state.Say(job.Step switch
        {
            Step.Asking => "Asking GitHub for the newest version.",
            Step.Loading => "Downloading the port.",
            Step.Waiting => "The connection was lost. Trying again.",
            _ => "Unpacking and checking the files.",
        }, "Canc&el", stop!.Cancel);
        long all = job.All, done = Math.Min(job.Done, all);
        loading.Value = all == 0 ? 0 : (int)(done * 100 / all);
        amount.Text = all == 0 ? "" : FormattableString.Invariant($"{done / 1048576.0:0.0} of {Trouble.Size(all)}");
    }

    void Get() => Work(Port.GetAsync);

    async void ChooseArchive()
    {
        if (job is not null) return;
        using var dialog = new OpenFileDialog { Filter = $"{Game.Port} (*.zip)|*.zip|All files (*.*)|*.*" };
        dialog.Title = $"Choose a file {Game.Port}-…-windows-x64.zip";
        if (await FilePage.Open(this, dialog, FileKind.Zip)) Install(dialog.FileName);
    }

    public async void Install(string archive)
    {
        if (await Task.Run(() => ModArchive.Look(archive)) == Given.Mod) ModChosen?.Invoke(archive);
        else Work((progress, cancel) => Port.InstallAsync(archive, progress, cancel));
    }

    /// <summary>The player has a mod, and the port on this PC knows none.</summary>
    public void SayNoMods()
    {
        trouble = new Trouble($"Mods need version {Port.FirstWithMods} of the port or a newer one.",
            Port.Versions.Current is null ? "Get the port first, then drop the mod again." : "Get the newest version, then drop the mod again.");
        RefreshPort();
    }

    /// <summary>The version of the port that is on its way. This ends when it is in use, or when it is clear that it will not be.</summary>
    public Task Working { get; private set; } = Task.CompletedTask;

    async void Work(Func<Progress, CancellationToken, Task> task)
    {
        if (job is null) await (Working = WorkAsync(task));
    }

    async Task WorkAsync(Func<Progress, CancellationToken, Task> task)
    {
        (job, stop, trouble, wasStopped, ended) = (new Progress(), new CancellationTokenSource(), null, false, End.Normal);
        RefreshPort();
        state.Button.Focus();
        try
        {
            await task(job, stop.Token);
        }
        catch (Trouble e) { trouble = e; }
        catch (OperationCanceledException) { wasStopped = true; }
        bool hadFocus = ContainsFocus;
        stop.Dispose();
        (job, stop) = (null, null);
        updated = !wasStopped && trouble is null && Port.Versions.Before is not null;
        RefreshPort();
        LookForSecondDisc();
        if (hadFocus) (main.Enabled ? main : choose).Focus();
    }

    async void Play()
    {
        bool onlyAmerican = lost is not null;  // that is what the button has said
        (trouble, ended, wasStopped, isStarting, skip, launch) = (null, End.Normal, false, true, new(), null);
        RefreshPort();
        var disc = image!;
        await Port.Changing;
        // A drive can have gone since the last look. Then nothing starts, and the button says something else.
        var look = onlyAmerican ? Task.FromResult(lost) : Port.LostWithAsync(disc);
        if (await Task.WhenAny(look, Task.Delay(500)) != look)
        {
            isWaiting = true;
            RefreshPort();
        }
        (lost, isWaiting) = (await look, false);
        if (image == disc && !isRunning && (onlyAmerican || lost is null))
        {
            try
            {
                var next = await ModLaunch.Choose(Port, ModsPage.Question, skip.Task, page => WantsPage?.Invoke(page), OpenLog);
                if (next is not null && !IsDisposed && image == disc && !isRunning && job is null)
                {
                    updated = false;
                    isStarting = false;
                    var game = Port.Start(disc, onlyAmerican, next);
                    launch = next;
                    Watch(game);
                    return;
                }
            }
            catch (Exception e) when (e is Trouble or IOException or UnauthorizedAccessException) { trouble = Trouble.WithFiles(e, Port.PlayerFolder); }
        }
        isStarting = false;
        ShowReady();
    }

    // The game is a program of its own: it goes on when the launcher is closed.
    async void Watch(RunningGame game)
    {
        trouble = null;
        Mods.SetRunning(true);
        RefreshPort();
        ended = await Port.EndOfAsync(game);
        if (ended != End.Normal) launch = null;
        Mods.SetRunning(false);
        Mods.RefreshAnswer();
        RefreshPort();
        // Select Play for the return from the game without bringing this window to the front.
        if (main.Enabled && FindForm() is MainWindow { Current: null } window && (ContainsFocus || window.Pads.InUse))
            window.ActiveControl = main;
    }

    void OpenLog()
    {
        if (Port.LastLog is string folder) TextLink.Open(this, folder);
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        base.OnPaintBackground(e);
        using var mark = new SolidBrush(SystemInformation.HighContrast ? ForeColor : MarkColor);
        e.Graphics.FillRectangle(mark, choose.Left, answer.Top, LogicalToDeviceUnits(4), advice.Bottom - answer.Top);
    }

    // The color only repeats what the text beside it says.
    Color MarkColor => image?.State switch
    {
        null or DiscState.Reading or DiscState.Recognised => SystemColors.ControlDark,
        DiscState.Complete => RunsWith(Port.Versions.Current ?? Port.Newest?.Manifest) ? Color.MediumSeaGreen : Color.CornflowerBlue,
        _ => Color.DarkOrange,
    };

    static ProgressBar Bar(string name)
    {
        var bar = new ProgressBar { Height = 8, Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right, AccessibleName = name, BackColor = SystemColors.ControlDark };
        // In dark mode the framework falls back to the old look, with a white edge. This cuts it off.
        bar.SizeChanged += (_, _) => bar.Region = new Region(new Rectangle(1, 1, bar.Width - 2, bar.Height - 2));
        return bar;
    }
}
