using System.Reflection;

namespace OpenApe;

/// <summary>The only window: what this is on the left, one card per game on the right. A page can take the place of both.</summary>
sealed class MainWindow : Form
{
    readonly GameCard[] cards;
    readonly TableLayoutPanel start = Table();
    readonly Control home;
    readonly Button exit = Card.TextButton("E&xit");
    readonly Stack<(Page Page, Control? From)> open = [];
    int turns;
    internal PadInput Pads { get; }
    internal Page? Current => open.TryPeek(out var top) ? top.Page : null;
    internal readonly PadLegend Legend = new();
    internal readonly PadFrame Frame = new();
    readonly Rectangle? screen;
    readonly FilePage files;
    readonly ModQuestion outside = new();
    internal FileSearch Search { get; }
    internal Action<string?> AnotherStart { get; }

    public MainWindow(Game[] games, Places places, GitHub github, string? firstFile, Rectangle? screen = null)
    {
        this.screen = screen;
        var settings = new Settings(places.Settings);
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96, 96);  // all sizes below are for 100 %
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = "Open-Ape";
        Icon = new Icon(Resource("open-ape.ico"));
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        AllowDrop = true;
        if (screen is Rectangle bounds)
        {
            AutoSize = false;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            Bounds = bounds;
            Font = new Font("Segoe UI", Math.Max(11f, 14f * 96 / DeviceDpi));
        }

        var logo = new PictureBox
        {
            Image = Image.FromStream(Resource("logo.png")), SizeMode = PictureBoxSizeMode.Zoom, Size = new Size(168, 168),
            Margin = new Padding(6, 0, 0, 0), AccessibleName = "Open-Ape logo", AccessibleRole = AccessibleRole.Graphic,
        };
        var title = new Label { Text = "Open-Ape", AutoSize = true, Font = Heading(2), Margin = new Padding(0, 8, 0, 4) };
        var purpose = new Label { Text = "The launcher for PC ports of Ape Escape games", AutoSize = true, MaximumSize = new Size(180, 0), Margin = new Padding(3, 0, 0, 0) };
        var number = PortVersion.From(typeof(MainWindow).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0]);
        var version = new Label { Text = $"Version {number}", AutoSize = true, Margin = new Padding(3, 8, 0, 0) };
        var newer = TextLink.ToPage("", NewerFormat.Launcher);
        var discord = TextLink.ToPage("Join us on &Discord", "https://discord.gg/NeUzz78wzC");
        (newer.Visible, newer.Margin, discord.Margin) = (false, new Padding(3, 8, 0, 0), new Padding(3, 8, 0, 0));
        var links = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown, AutoSize = true, Anchor = AnchorStyles.Left | AnchorStyles.Bottom, Margin = Padding.Empty, AccessibleName = "About Open-Ape",
        };
        exit.Click += (_, _) => Close();
        exit.Visible = screen is not null;
        exit.Margin = new Padding(0, 16, 0, 0);
        links.Controls.AddRange(newer, discord, exit);

        var list = Table();
        list.Dock = DockStyle.Fill;
        list.Margin = new Padding(24, 0, 0, 0);
        list.AccessibleName = "Games";  // a panel without a name is called after the label before it
        list.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        cards = [.. games.Select(game => new GameCard(game, settings, new Port(game, github, places, settings)) { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 16) })];
        cards[^1].Margin = Padding.Empty;
        list.Controls.AddRange(cards);

        var about = Table();
        about.Dock = DockStyle.Fill;
        about.Margin = Padding.Empty;
        for (int row = 0; row < 4; row++) about.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        about.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        about.Controls.Add(logo, 0, 0);
        about.Controls.Add(title, 0, 1);
        about.Controls.Add(purpose, 0, 2);
        about.Controls.Add(version, 0, 3);
        about.Controls.Add(links, 0, 4);
        start.Padding = new Padding(18, 24, 24, 24);
        start.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        start.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 504));
        start.Controls.Add(list, 1, 0);  // before the links, because this is also the order of the Tab key
        start.Controls.Add(about, 0, 0);
        home = start;
        if (screen is not null)
        {
            home = new Panel { AutoScroll = true, Dock = DockStyle.Fill };
            home.Controls.Add(start);
            home.ClientSizeChanged += (_, _) => CenterCard();
        }
        Controls.Add(home);
        Search = new FileSearch(games);
        if (settings.PathFor(games[0]) is string last) Search.Remember(Path.GetDirectoryName(last));
        files = new FilePage(Search);
        files.WantsBack += Back;
        outside.WantsBack += Back;
        Controls.AddRange(files, outside);
        foreach (var card in cards)
        {
            card.FileChosen += path => Open(path, card, games);
            card.ModChosen += path => Take([path], card);
            card.WantsPage += Show;
            var options = card.SettingsPage;
            var mods = card.ModsPage;
            foreach (var page in new Page[] { options, options.Keys, options.Regional, options.Picture, options.Bindings,
                card.TestedPage, mods, mods.Options, mods.Copies, mods.Question })
            {
                page.WantsBack += Back;
                page.WantsPage += Show;
                Controls.Add(page);
            }
        }
        if (screen is not null)
        {
            void Larger(Control control)
            {
                if (control.Font.Name == "Segoe UI Semibold")
                    control.Font = new Font(control.Font.FontFamily, control.Font.SizeInPoints * Font.SizeInPoints / DefaultFont.SizeInPoints);
                foreach (Control child in control.Controls) Larger(child);
            }
            Larger(this);
            start.SizeChanged += (_, _) => CenterCard();
        }
        Controls.AddRange(Legend, Frame);
        if (screen is null)
        {
            // This window scrolls and measures its own contents: a docked line would count as more of them.
            (Legend.Dock, Legend.Margin) = (DockStyle.None, Padding.Empty);
            Legend.BringToFront();
            start.SizeChanged += (_, _) => PlaceLegend();
            ClientSizeChanged += (_, _) => PlaceLegend();
        }
        Pads = new PadInput(this, cards);
        ResumeLayout(true);

        Activated += (_, _) =>
        {
            foreach (var card in cards) card.LookForGame();
            if (open.TryPeek(out var last)) last.Page.LookAgain();
        };
        FormClosing += async (_, e) =>
        {
            // Closed in the middle of it, the launcher would leave half of the saves, and nobody would say so.
            var saving = Task.WhenAll(cards.Select(card => Task.WhenAll(card.Port.Saving, card.Mods.Saving)));
            if (!saving.IsCompleted && e.CloseReason is not (CloseReason.WindowsShutDown or CloseReason.TaskManagerClosing))
            {
                e.Cancel = true;
                Text = "Open-Ape closes when your saves are copied";
                var notice = new Label { Dock = DockStyle.Fill, Text = Text + ".", TextAlign = ContentAlignment.MiddleCenter };
                Controls.Add(notice);
                notice.BringToFront();
                Enabled = false;
                await Task.WhenAny(saving);
                Close();
                return;
            }
            foreach (var card in cards) card.Mods.ClosePage();
            foreach (var (page, _) in open) page.Disappear();
        };
        DragEnter += (_, e) => { if (e.Data?.GetDataPresent(DataFormats.FileDrop) == true) e.Effect = DragDropEffects.Copy; };
        DragDrop += (_, e) =>
        {
            if (e.Data?.GetData(DataFormats.FileDrop) is not string[] { Length: > 0 } files) return;
            Take(files, cards.FirstOrDefault(c => c.RectangleToScreen(c.ClientRectangle).Contains(e.X, e.Y)) ?? cards[0]);
        };
        Load += (_, _) =>
        {
            // Many games on a small screen: the window ends at the edge of the screen and can be scrolled.
            MaximumSize = screen?.Size ?? Screen.FromControl(this).WorkingArea.Size;
            if (screen is Rectangle bounds) Bounds = bounds;
            SizeChanged += (_, _) => FitCards();
            FontChanged += (_, _) => FitCards();
            FitCards();
            AutoScroll = screen is null;
            foreach (var card in cards)
                if (settings.PathFor(card.Game) is string path) Open(path, card, [card.Game]);
            foreach (var card in cards) card.Begin();
            if (cards.Any(card => settings.AsksFor(card.Game))) LookForNewer();
        };
        Shown += (_, _) => { if (firstFile is not null) Take([firstFile], cards[0]); };
        AnotherStart = file =>
        {
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
            if (file is not null) Take([file], cards[0]);
        };

        // On a narrow screen put the launcher information below the games. Leave room for the vertical scroll bar.
        void FitCards()
        {
            int width = (AutoSize ? MaximumSize.Width : Width) - (Width - ClientSize.Width) - start.Padding.Horizontal;
            int usual = screen is null ? LogicalToDeviceUnits(504) : Math.Min(LogicalToDeviceUnits(760), (int)(width * 0.72));
            bool narrow = width < about.PreferredSize.Width + usual;
            start.SuspendLayout();
            start.SetCellPosition(about, narrow ? new(1, 1) : new(0, 0));
            start.ColumnStyles[1].Width = narrow ? Math.Max(1, width - SystemInformation.VerticalScrollBarWidth) : usual;
            list.Margin = narrow ? new Padding(0, 0, 0, LogicalToDeviceUnits(16)) : new Padding(LogicalToDeviceUnits(24), 0, 0, 0);
            start.ResumeLayout();
            CenterCard();
        }

        async void LookForNewer()
        {
            try
            {
                if (await github.NewestNumberAsync("Open-Ape/open-ape", CancellationToken.None) is not PortVersion newest || newest.CompareTo(number) <= 0) return;
                (newer.Text, newer.Visible) = ($"Open-Ape {newest} is out", true);
            }
            catch (Trouble) { }  // nobody needs that in order to play
        }

        // Files that somebody has dropped here or on the program itself. Only mods can come in numbers.
        async void Take(string[] files, GameCard card)
        {
            var mods = card.ModsPage;
            bool IsDisc() => Path.GetExtension(files[0]).Equals(".iso", StringComparison.OrdinalIgnoreCase);
            var given = IsDisc() ? Given.Other
                : await Task.Run(() => files.Any(file => ModArchive.Look(file) == Given.Mod) ? Given.Mod : ModArchive.Look(files[0]));
            // The version that is on its way may be the first one with mods.
            if (given == Given.Mod && !card.Port.SupportsMods) await card.Working;
            if (IsDisposed) return;
            if (Current?.RejectDrop() == true) return;
            // On that page a file is meant as a mod, whatever is in it.
            if (card.Port.SupportsMods && (given is Given.Mod or Given.Zip || !IsDisc() && open.Any(o => o.Page == mods)))
            {
                while (open.TryPeek(out var here) && here.Page != mods) Back();
                if (open.Count == 0) Show(mods);
                await mods.AddAsync(files);
                return;
            }
            if (given != Given.Mod && Current?.DropDisc(files[0]) is Task accepted)
            {
                await accepted;
                return;
            }
            while (open.Count > 0) Back();
            if (given == Given.Mod) card.SayNoMods();
            else Open(files[0], card, games);
        }
    }

    void CenterCard()
    {
        if (screen is not null && start.Visible)
            start.Location = new Point(Math.Max(0, (home.ClientSize.Width - start.Width) / 2), Math.Max(0, (home.ClientSize.Height - start.Height) / 2));
    }

    internal void Hints(bool visible)
    {
        if (Legend.Visible == visible) return;
        Legend.Height = Font.Height + LogicalToDeviceUnits(18);
        Legend.Visible = visible;
        if (screen is null)
        {
            exit.Visible = visible;
            start.Padding = start.Padding with { Bottom = LogicalToDeviceUnits(24) + (visible ? Legend.Height : 0) };
        }
        PlaceLegend();
        foreach (var (page, _) in open) FitPage(page);
        CenterCard();
    }

    void PlaceLegend()
    {
        if (screen is null) Legend.Bounds = new Rectangle(0, Math.Min(start.Height, ClientSize.Height) - Legend.Height, Math.Min(start.Width, ClientSize.Width), Legend.Height);
    }

    void FitPage(Page page)
    {
        int edge = LogicalToDeviceUnits(ClientSize.Height < Font.Height * 20 ? 5 : 18);
        int bottom = Legend.Visible ? Legend.Height - edge / 2 : 0;
        page.Bounds = Rectangle.Inflate(new Rectangle(0, 0, ClientSize.Width, ClientSize.Height - bottom), -edge, -edge);
    }

    internal Action<string, bool> Launch = TextLink.Start;
    internal async void OpenOutside(string target, bool reveal)
    {
        if (Pads.InUse)
        {
            bool web = Uri.TryCreate(target, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https";
            string question = web ? "Open in your browser?" : "Open in File Explorer?";
            if (await outside.Ask(Show, question, $"You may need a mouse to come back to Open-Ape.\n{target}", ["&Open"]) != 0) return;
        }
        if (!IsDisposed) Launch(target, reveal);
    }

    internal Task<string?> Choose(FileKind kind, string? initial = null, string? title = null) => files.Ask(kind, initial, Show, title);

    // Shows a file on the card of its game, or else on the card it was given to.
    async void Open(string path, GameCard given, Game[] among)
    {
        int turn = ++turns;
        var reading = Task.Run(() => DiscImage.Read(path, among));
        // A sleeping hard disk or another computer needs seconds to answer. The card says so meanwhile.
        var waiting = new DiscImage(path, DiscState.Reading);
        if (await Task.WhenAny(reading, Task.Delay(500)) != reading && turn > given.Turn) given.Take(waiting);
        var image = await reading;
        var card = cards.FirstOrDefault(c => c.Game == image.Game) ?? given;
        if (card != given) given.GiveBack(waiting);
        if (turn < card.Turn) return;  // a file that was chosen later has answered first
        card.Turn = turn;
        card.Take(image);
    }

    // A page has the place that the games had, so the window keeps its size.
    void Show(Page page)
    {
        Control before = open.TryPeek(out var last) ? last.Page : home;
        open.Push((page, ActiveControl));
        // A scrolled parent would otherwise move the next page sideways. Each page scrolls its own contents.
        AutoScrollPosition = Point.Empty;
        AutoScroll = false;
        FitPage(page);
        page.Appear();
        MinimumSize = Size;
        page.Visible = true;
        before.Visible = false;
        page.SelectFirst();
        Pads.ChangedPage();
    }

    internal void Back()
    {
        if (Current == files && files.Up()) return;
        var (page, from) = open.Pop();
        page.Close();
        Control before = open.TryPeek(out var last) ? last.Page : home;
        before.Visible = true;
        page.Visible = false;
        if (before == home) { MinimumSize = Size.Empty; AutoScroll = screen is null; CenterCard(); }
        // A mod may have moved or gone while its settings were open.
        if (from is { CanSelect: true }) ActiveControl = from;
        else if (before is Page previous) previous.SelectFirst();
        // The card says other things after some settings.
        if (before == home) foreach (var card in cards) card.LookForGame();
        Pads.ChangedPage();
    }

    protected override bool ProcessDialogKey(Keys key)
    {
        if (key != Keys.Escape) return base.ProcessDialogKey(key);
        if (open.Count > 0) Back();
        else Close();
        return true;
    }

    public static Font Heading(float size) => new("Segoe UI Semibold", DefaultFont.SizeInPoints * size);

    static TableLayoutPanel Table() => new() { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };

    static Stream Resource(string name) => typeof(MainWindow).Assembly.GetManifestResourceStream(name)!;
}
