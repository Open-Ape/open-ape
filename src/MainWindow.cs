using System.Reflection;

namespace OpenApe;

/// <summary>The only window: what this is on the left, one card per game on the right. A page can take the place of both.</summary>
sealed class MainWindow : Form
{
    readonly GameCard[] cards;
    readonly TableLayoutPanel start = Table();
    readonly Stack<(Page Page, Control? From)> open = [];
    int turns;

    public MainWindow(Game[] games, Places places, GitHub github, string? firstFile)
    {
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
        links.Controls.AddRange(newer, discord);

        var list = Table();
        list.Dock = DockStyle.Fill;
        list.Margin = new Padding(24, 0, 0, 0);
        list.AccessibleName = "Games";  // a panel without a name is called after the label before it
        list.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        cards = [.. games.Select(game => new GameCard(game, settings, new Port(game, github, places, settings)) { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 16) })];
        cards[^1].Margin = Padding.Empty;
        list.Controls.AddRange(cards);

        start.Padding = new Padding(18, 24, 24, 24);
        start.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        start.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 504));
        for (int row = 0; row < 4; row++) start.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        start.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        start.Controls.Add(logo, 0, 0);
        start.Controls.Add(title, 0, 1);
        start.Controls.Add(purpose, 0, 2);
        start.Controls.Add(version, 0, 3);
        start.Controls.Add(list, 1, 0);  // before the links, because this is also the order of the Tab key
        start.Controls.Add(links, 0, 4);
        start.SetRowSpan(list, 5);
        Controls.Add(start);
        foreach (var card in cards)
        {
            card.FileChosen += path => Open(path, card, games);
            card.WantsPage += Show;
            foreach (var page in new Page[] { card.SettingsPage, card.SettingsPage.Keys, card.SettingsPage.Regional, card.TestedPage })
            {
                page.WantsBack += Back;
                page.WantsPage += Show;
                Controls.Add(page);
            }
        }
        ResumeLayout(true);

        Activated += (_, _) => { foreach (var card in cards) card.LookForGame(); };
        FormClosing += (_, _) => { foreach (var (page, _) in open) page.Disappear(); };
        DragEnter += (_, e) => { if (e.Data?.GetDataPresent(DataFormats.FileDrop) == true) e.Effect = DragDropEffects.Copy; };
        DragDrop += (_, e) =>
        {
            if (e.Data?.GetData(DataFormats.FileDrop) is not string[] { Length: > 0 } files) return;
            if (open.TryPeek(out var last) && last.Page is RegionalPage { TakesDiscs: true } page)
            {
                page.TakeDisc(null, files[0]);
                return;
            }
            while (open.Count > 0) Back();
            Open(files[0], cards.FirstOrDefault(c => c.RectangleToScreen(c.ClientRectangle).Contains(e.X, e.Y)) ?? cards[0], games);
        };
        Load += (_, _) =>
        {
            // Many games on a small screen: the window ends at the edge of the screen and can be scrolled.
            MaximumSize = Screen.FromControl(this).WorkingArea.Size;
            AutoScroll = true;
            foreach (var card in cards)
                if (settings.PathFor(card.Game) is string path) Open(path, card, [card.Game]);
            if (firstFile is not null) Open(firstFile, cards[0], games);
            foreach (var card in cards) card.Begin();
            if (cards.Any(card => settings.AsksFor(card.Game))) LookForNewer();
        };

        async void LookForNewer()
        {
            try
            {
                if (await github.NewestNumberAsync("Open-Ape/open-ape", CancellationToken.None) is not PortVersion newest || newest.CompareTo(number) <= 0) return;
                (newer.Text, newer.Visible) = ($"Open-Ape {newest} is out", true);
            }
            catch (Trouble) { }  // nobody needs that in order to play
        }
    }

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
        Control before = open.TryPeek(out var last) ? last.Page : start;
        open.Push((page, ActiveControl));
        page.Appear();
        int edge = LogicalToDeviceUnits(18);
        page.Bounds = Rectangle.Inflate(new Rectangle(Point.Empty, ClientSize), -edge, -edge);
        MinimumSize = Size;
        page.Visible = true;
        before.Visible = false;
        page.SelectNextControl(null, forward: true, tabStopOnly: true, nested: true, wrap: false);
    }

    void Back()
    {
        var (page, from) = open.Pop();
        page.Disappear();
        Control before = open.TryPeek(out var last) ? last.Page : start;
        before.Visible = true;
        page.Visible = false;
        if (before == start) MinimumSize = Size.Empty;
        ActiveControl = from;
        // The card says other things after some settings.
        if (before == start) foreach (var card in cards) card.LookForGame();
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
