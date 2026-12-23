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
    readonly TextLink options, tested, works;
    readonly System.Windows.Forms.Timer clock = new() { Interval = 100 };
    CancellationTokenSource check = new();
    DiscImage? image, before;
    int percent;

    Progress? job;              // of getting or installing a port
    CancellationTokenSource? stop;
    Trouble? trouble;           // with the last job or start
    bool wasStopped;            // the last job, by the player
    bool isRunning, isAsking;
    Task tidying = Task.CompletedTask;
    End ended;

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
        tested = new TextLink("&What has been tested", () => WantsPage?.Invoke(TestedPage!));
        works = TextLink.ToPage("&What works so far", game.Page);
        var links = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(2, 12, 0, 0), AccessibleName = "More" };
        links.Controls.AddRange(options, tested, works, new TextLink("&Install from a file…", ChooseArchive));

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
        main.Click += (_, _) => { if (Port.Versions.Current is null) Get(); else Play(); };
        // The window looks at the work, not the other way round: work that calls a window that is just closing would crash.
        clock.Tick += (_, _) => { checking.Value = percent; ShowJob(); };
        SettingsPage = new SettingsPage(game, port, settings);
        TestedPage = new TestedPage(game, port);
        Present(settings.PathFor(game) is string path ? new DiscImage(path, DiscState.Reading) : null);
    }

    public Game Game { get; }

    public Port Port { get; }

    public SettingsPage SettingsPage { get; }

    public TestedPage TestedPage { get; }

    /// <summary>Where the image on the card stands in the order in which files were given to the window.</summary>
    public int Turn;

    public event Action<string>? FileChosen;

    public event Action<Page>? WantsPage;

    /// <summary>What there is to do at the start: look for a running game, tidy up, and ask for a newer version.</summary>
    public async void Begin()
    {
        LookForGame();
        await (tidying = Task.Run(Port.CleanUp));
        if (!settings.AsksFor(Game)) return;
        isAsking = true;
        try { await Port.AskAsync(CancellationToken.None); }
        // Whoever has the port can play without a network. Only somebody who still needs it is told.
        catch (Trouble e) { if (Port.Versions.Current is null && job is null) trouble = e; }
        isAsking = false;
        RefreshPort();
    }

    void Choose()
    {
        using var dialog = new OpenFileDialog { Filter = "Disc images (*.iso)|*.iso|All files (*.*)|*.*" };
        dialog.Title = $"Choose the image of your {Game.Name} disc";
        if (dialog.ShowDialog(this) == DialogResult.OK) FileChosen?.Invoke(dialog.FileName);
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
        if (image?.State != DiscState.Reading) before = image;
        if (image?.Game == Game) settings.Remember(Game, image);
        fileName.Visible = image is not null;
        fileName.Show(image?.FilePath, onlyName: true);
        checking.Value = percent = 0;
        RefreshPort();
        if (main.Enabled && choose.Focused) main.Focus();  // Enter now goes on
        Invalidate();
    }

    /// <summary>One sentence about the image, and one that says what follows from it.</summary>
    public static (string Answer, string Advice) Describe(Game game, DiscImage? image, Manifest? port)
    {
        string first = game.First.Name;
        string? name = image?.Disc?.Name;
        string chooseThis = $"Choose the .iso file made from your own {game.Name} disc.";
        return image?.State switch
        {
            null => (chooseThis, "You can also drop it on this window."),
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
            DiscState.NotForPlay => ($"This is the {name}, not the game from the shops.", $"Choose an image of the {first}."),
            DiscState.Damaged => ($"This is the {name}, but it is damaged or changed.",
                "Copy the file again, or make a new image from your disc."),
            DiscState.Recognised => (image.Disc!.ProgramSha1 is null ? "It is not certain yet which version this is." : $"This is the {name}.",
                "The whole file is being checked. A good copy needs this only once."),
            DiscState.Complete when image.Disc!.RunsWith(port) == Runs.Now => ($"This is the {name}, and the copy is complete.", "The port runs this version."),
            _ => ($"This is the {name}, and the copy is complete.", $"The port is made for the {first} first. This one comes later."),
        };
    }

    /// <summary>Also called when the player returns to the window, because something may have changed meanwhile.</summary>
    public void LookForGame()
    {
        if (!isRunning && Port.FindRunning() is RunningGame game) Watch(game);
        else RefreshPort();
    }

    /// <summary>Decides from everything that is known what the card says and which button does what.</summary>
    void RefreshPort()
    {
        var current = Port.Versions.Current;
        (answer.Text, advice.Text) = Describe(Game, image, current);
        checking.Visible = image?.State == DiscState.Recognised;
        clock.Enabled = checking.Visible || job is not null;

        string? missing = isRunning ? null : Port.Versions.Missing;
        bool isReady = image?.State == DiscState.Complete && image.Disc!.RunsWith(current) == Runs.Now;
        (string text, main.Enabled) = isRunning ? ("Is running", false)
            : current is not null ? ("&Play", isReady && missing is null)
            : job is not null ? ($"Getting {Game.Name}…", false)
            : ($"&Get {Game.Name}{SizeOf(Port.Newest)}", true);
        main.Text = text;
        main.AccessibleName = current is null ? text.Replace("&", "") : $"{text.Replace("&", "")}: {Game.Name}";
        options.Visible = current is not null;
        tested.Visible = Port.Versions.Find(TestedPage.FileName) is not null;
        works.Visible = !tested.Visible;

        if (job is not null) ShowJob();
        else if (trouble is not null) state.Say($"{trouble.Message} {trouble.Advice}", trouble.Page is null ? null : "&Open the page", () => TextLink.Open(trouble.Page!));
        else if (isRunning) state.Say("The game is running. It goes on when you close this window.");
        else if (missing is not null) state.Say($"{Port.IsMissing(missing).Message} {Port.IsMissing(missing).Advice}", "Get it &again", Get);
        else if (ended == End.Stopped) state.Say("The game has stopped by itself. Press Play again: it may offer to go on from there.", "Open the &log", OpenLog);
        else if (ended == End.NotStarted) state.Say("The game did not start. Its message said why.", "Open the &log", OpenLog);
        else if (wasStopped) state.Say("Stopped. What has arrived is kept for the next try.");
        else if (current is null) state.Say(isAsking || Port.Newest is not null ? "The port is not on this PC yet." : "");
        else state.Say(isReady ? "Ready to play." : $"To play, choose a complete {Game.First.Name}.");
        loading.Visible = amount.Visible = job is not null;

        if (job is not null) version.Say(Port.Newest is null ? "" : About(Port.Newest.Manifest, Port.Newest.IsTest));
        else if (current is not null && ended == End.Stopped && Port.Versions.Before is Manifest old)
            version.Say($"This was the first time with version {current.Version}.", $"&Back to {old.Version}", () => { Port.GoBack(); ended = End.Normal; RefreshPort(); });
        else if (Port.Newer is Offer newer) version.Say($"There is a newer version: {newer.Manifest.Version}{(newer.IsTest ? ", a test version" : "")}.", $"&Get it{SizeOf(newer)}", Get);
        else if (Port.Newest?.TooNew is PortVersion number && (current is null || number.CompareTo(current.Number) > 0))
            version.Say($"There is a newer version: {number}. It needs a newer launcher.", "&Get the launcher", () => TextLink.Open(NewerFormat.Launcher));
        else if (current is not null) version.Say(About(current, Port.Versions.IsTest));
        else version.Say(Port.Newest is Offer offer ? About(offer.Manifest, offer.IsTest) : "");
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

    void ChooseArchive()
    {
        if (job is not null) return;
        using var dialog = new OpenFileDialog { Filter = $"{Game.Port} (*.zip)|*.zip|All files (*.*)|*.*" };
        dialog.Title = $"Choose a file {Game.Port}-…-windows-x64.zip";
        if (dialog.ShowDialog(this) == DialogResult.OK) Install(dialog.FileName);
    }

    public void Install(string archive) => Work((progress, cancel) => Port.InstallAsync(archive, progress, cancel));

    async void Work(Func<Progress, CancellationToken, Task> task)
    {
        if (job is not null) return;
        (job, stop, trouble, wasStopped, ended) = (new Progress(), new CancellationTokenSource(), null, false, End.Normal);
        RefreshPort();
        state.Button.Focus();
        try
        {
            await tidying;
            await task(job, stop.Token);
        }
        catch (Trouble e) { trouble = e; }
        catch (OperationCanceledException) { wasStopped = true; }
        bool hadFocus = ContainsFocus;
        stop.Dispose();
        (job, stop) = (null, null);
        RefreshPort();
        if (hadFocus) (main.Enabled ? main : choose).Focus();
    }

    void Play()
    {
        (trouble, ended, wasStopped) = (null, End.Normal, false);
        try { Watch(Port.Start(image!)); }
        catch (Trouble e)
        {
            trouble = e;
            RefreshPort();
        }
    }

    // The game is a program of its own: it goes on when the launcher is closed.
    async void Watch(RunningGame game)
    {
        (isRunning, trouble) = (true, null);
        RefreshPort();
        ended = await Port.EndOfAsync(game);
        isRunning = false;
        RefreshPort();
        if (ContainsFocus && main.Enabled) main.Focus();
    }

    void OpenLog()
    {
        if (Port.LastLog is string folder) TextLink.Open(folder);
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        base.OnPaintBackground(e);
        using var mark = new SolidBrush(SystemInformation.HighContrast ? ForeColor : MarkColor);
        e.Graphics.FillRectangle(mark, choose.Left, answer.Top, LogicalToDeviceUnits(4), advice.Bottom - answer.Top);
    }

    // The colour only repeats what the text beside it says.
    Color MarkColor => image?.State switch
    {
        null or DiscState.Reading or DiscState.Recognised => SystemColors.ControlDark,
        DiscState.Complete => image.Disc!.RunsWith(Port.Versions.Current) == Runs.Now ? Color.MediumSeaGreen : Color.CornflowerBlue,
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
