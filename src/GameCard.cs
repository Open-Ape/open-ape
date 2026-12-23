using System.ComponentModel;
using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Windows.Forms.Automation;

namespace OpenApe;

/// <summary>One game: its disc image, what is known about it, and Play.</summary>
sealed class GameCard : TableLayoutPanel
{
    readonly Settings settings;
    readonly Button choose = new() { Text = "&Choose disc image…", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(8, 3, 8, 3) };
    readonly Button play = new() { Text = "&Play", Height = 56, Anchor = AnchorStyles.Left | AnchorStyles.Right };
    readonly Label fileName = new FileLabel { AutoSize = true, AutoEllipsis = true, UseMnemonic = false, Anchor = AnchorStyles.Left | AnchorStyles.Right };
    readonly Label answer = LiveLabel(), advice = LiveLabel(), note = LiveLabel();
    readonly ProgressBar progress = new() { Height = 8, Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right, AccessibleName = "Checking the disc image" };
    readonly ToolTip fullPath = new();
    readonly System.Windows.Forms.Timer clock = new() { Interval = 100 };
    CancellationTokenSource check = new();
    DiscImage? image, before;
    int percent;
    bool running;

    public GameCard(Game game, Settings settings)
    {
        Game = game;
        this.settings = settings;
        AccessibleName = game.Name;
        AccessibleRole = AccessibleRole.Grouping;
        BackColor = SystemColors.Window;
        ForeColor = SystemColors.WindowText;
        DoubleBuffered = true;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(15, 16, 20, 16);
        ColumnCount = 2;
        ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        // Labels begin a few pixels inside their edge, the larger the font the more. The left margins make up for that.
        var title = new Label { Text = game.Name, AutoSize = true, UseMnemonic = false, Font = MainWindow.Heading(1.6f), Margin = new Padding(0, 0, 0, 16) };
        choose.AccessibleName = $"Choose disc image for {game.Name}";
        choose.Margin = new Padding(5, 0, 8, 0);
        fileName.Margin = Padding.Empty;
        answer.Font = MainWindow.Heading(1);
        answer.Margin = new Padding(16, 22, 0, 2);
        advice.Margin = new Padding(16, 0, 0, 0);
        progress.Margin = new Padding(19, 6, 0, 0);
        progress.BackColor = SystemColors.ControlDark;
        // In dark mode the framework falls back to the old look, with a white edge. This cuts it off.
        progress.SizeChanged += (_, _) => progress.Region = new Region(new Rectangle(1, 1, progress.Width - 2, progress.Height - 2));
        play.AccessibleName = $"Play {game.Name}";
        play.Font = MainWindow.Heading(1.3f);
        play.Margin = new Padding(5, 0, 0, 8);
        note.Margin = Padding.Empty;
        var state = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(2, 0, 0, 0), AccessibleName = "State of the port" };
        state.Controls.AddRange(note, new Link("&What works so far", game.Page));

        Control[] rows = [title, choose, answer, advice, progress, play, state];
        for (int row = 0; row < rows.Length; row++)
        {
            // The progress bar keeps its place while it is hidden, so that nothing jumps.
            RowStyles.Add(rows[row] == progress ? new RowStyle(SizeType.Absolute, 30) : new RowStyle(SizeType.AutoSize));
            Controls.Add(rows[row], 0, row);
            if (rows[row] == choose) Controls.Add(fileName, 1, row);
            else SetColumnSpan(rows[row], 2);
        }

        choose.Click += (_, _) => Choose();
        play.Click += (_, _) => Play();
        // The window looks at the check, not the other way round: a check that calls a window that is just closing would crash.
        clock.Tick += (_, _) => progress.Value = percent;
        Present(settings.PathFor(game) is string path ? new DiscImage(path, DiscState.Reading) : null);
    }

    public Game Game { get; }

    /// <summary>Where the image on the card stands in the order in which files were given to the window.</summary>
    public int Turn;

    public event Action<string>? FileChosen;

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
        fileName.Text = Path.GetFileName(image?.FilePath);
        fileName.AccessibleDescription = image?.FilePath;
        fullPath.SetToolTip(fileName, image?.FilePath);
        (answer.Text, advice.Text) = Describe(Game, image);
        progress.Value = percent = 0;
        progress.Visible = clock.Enabled = image?.State == DiscState.Recognised;
        RefreshPlay();
        if (play.Enabled && choose.Focused) play.Focus();  // Enter now starts the game
        Invalidate();
    }

    /// <summary>One sentence about the image, and one that says what follows from it.</summary>
    public static (string Answer, string Advice) Describe(Game game, DiscImage? image)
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
            DiscState.Complete when image.Disc!.Runs == Runs.Now => ($"This is the {name}, and the copy is complete.",
                "The port is made for this version first."),
            _ => ($"This is the {name}, and the copy is complete.", $"The port is made for the {first} first. This one comes later."),
        };
    }

    /// <summary>Also called when the player returns to the window, because the port may have been put in place meanwhile.</summary>
    public void RefreshPlay()
    {
        bool installed = File.Exists(ProgramOf(Game));
        bool ready = image is { State: DiscState.Complete, Disc.Runs: Runs.Now };
        play.Enabled = installed && ready && !running;
        note.Text = !installed ? "The game cannot be played yet."
            : running ? "The game is running."
            : ready ? "Ready to play."
            : $"To play, choose a complete {Game.First.Name}.";
    }

    static string ProgramOf(Game game) => Path.GetFullPath(game.Program, AppContext.BaseDirectory);

    public static ProcessStartInfo StartOf(Game game, DiscImage image) => new(ProgramOf(game), ["--disc", image.FilePath])
    {
        WorkingDirectory = Path.GetDirectoryName(ProgramOf(game)),
    };

    // The game is a program of its own: it goes on when the launcher is closed.
    async void Play()
    {
        try
        {
            using var game = Process.Start(StartOf(Game, image!))!;
            running = true;
            RefreshPlay();
            await game.WaitForExitAsync();
            running = false;
            RefreshPlay();
        }
        catch (Win32Exception)
        {
            note.Text = "Windows could not start the game.";
        }
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        bool contrast = SystemInformation.HighContrast;
        var edge = new Rectangle(0, 0, Width - 1, Height - 1);
        var corner = LogicalToDeviceUnits(new Size(16, 16));
        using var fill = new SolidBrush(BackColor);
        using var line = new Pen(contrast ? ForeColor : SystemColors.ControlLight);
        using var mark = new SolidBrush(contrast ? ForeColor : MarkColor);
        e.Graphics.Clear(Parent!.BackColor);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        e.Graphics.FillRoundedRectangle(fill, edge, corner);
        e.Graphics.DrawRoundedRectangle(line, edge, corner);
        e.Graphics.SmoothingMode = SmoothingMode.None;
        e.Graphics.FillRectangle(mark, choose.Left, answer.Top, LogicalToDeviceUnits(4), advice.Bottom - answer.Top);
    }

    // The colour only repeats what the text beside it says.
    Color MarkColor => image?.State switch
    {
        null or DiscState.Reading or DiscState.Recognised => SystemColors.ControlDark,
        DiscState.Complete => image.Disc!.Runs == Runs.Now ? Color.MediumSeaGreen : Color.CornflowerBlue,
        _ => Color.DarkOrange,
    };

    // A changed text is read out only if the object for screen readers exists by then, so it is made at once.
    static Label LiveLabel()
    {
        var label = new Label { AutoSize = true, UseMnemonic = false, LiveSetting = AutomationLiveSetting.Polite };
        _ = label.AccessibilityObject;
        return label;
    }

    // One line that is cut off where the card ends. By itself such a label would show a second tool tip.
    sealed class FileLabel : Label
    {
        public override Size GetPreferredSize(Size proposed) => new(0, base.GetPreferredSize(Size.Empty).Height);

        protected override void OnMouseEnter(EventArgs e) { }
    }
}

/// <summary>A link to a web page. The framework gives it no access key, and in dark mode a blue that is hard to read.</summary>
sealed class Link : LinkLabel
{
    public Link(string text, string page)
    {
        Text = text;
        AutoSize = true;
        Margin = Padding.Empty;
        LinkColor = ActiveLinkColor = Application.IsDarkModeEnabled ? Color.LightSkyBlue : SystemColors.HotTrack;
        LinkClicked += (_, _) =>
        {
            try { Process.Start(new ProcessStartInfo(page) { UseShellExecute = true })?.Dispose(); }
            catch (Win32Exception) { }  // no browser: Windows has already said so
        };
    }

    protected override bool ProcessMnemonic(char key)
    {
        if (!CanSelect || !IsMnemonic(key, Text)) return false;
        OnLinkClicked(new LinkLabelLinkClickedEventArgs(Links[0]));
        return true;
    }
}
