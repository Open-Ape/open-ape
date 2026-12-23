using System.Drawing.Drawing2D;

namespace OpenApe;

/// <summary>The only window: what this is on the left, one card per game on the right.</summary>
sealed class MainWindow : Form
{
    readonly GameCard[] cards;
    int turns;

    public MainWindow(Game[] games, Settings settings, string? firstFile)
    {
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

        var logo = new Logo
        {
            Image = Image.FromStream(Resource("logo.png")), SizeMode = PictureBoxSizeMode.Zoom, Size = new Size(168, 168),
            Margin = new Padding(6, 0, 0, 0), AccessibleName = "Open-Ape logo", AccessibleRole = AccessibleRole.Graphic,
        };
        var title = new Label { Text = "Open-Ape", AutoSize = true, Font = Heading(2), Margin = new Padding(0, 8, 0, 4) };
        var purpose = new Label { Text = "The launcher for PC ports of Ape Escape games", AutoSize = true, MaximumSize = new Size(180, 0), Margin = new Padding(3, 0, 0, 0) };
        var discord = new Link("Join us on &Discord", "https://discord.gg/NeUzz78wzC")
        {
            Anchor = AnchorStyles.Left | AnchorStyles.Bottom, Margin = new Padding(3, 16, 0, 0),
        };

        var list = Table();
        list.Dock = DockStyle.Fill;
        list.Margin = new Padding(24, 0, 0, 0);
        list.AccessibleName = "Games";
        list.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        cards = [.. games.Select(game => new GameCard(game, settings) { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 16) })];
        cards[^1].Margin = Padding.Empty;
        list.Controls.AddRange(cards);

        var page = Table();
        page.Padding = new Padding(18, 24, 24, 24);
        page.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        page.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 504));
        for (int row = 0; row < 3; row++) page.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        page.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        page.Controls.Add(logo, 0, 0);
        page.Controls.Add(title, 0, 1);
        page.Controls.Add(purpose, 0, 2);
        page.Controls.Add(list, 1, 0);  // before the link, because this is also the order of the Tab key
        page.Controls.Add(discord, 0, 3);
        page.SetRowSpan(list, 4);
        Controls.Add(page);
        ResumeLayout(true);

        foreach (var card in cards) card.FileChosen += path => Open(path, card, games);
        Activated += (_, _) => { foreach (var card in cards) card.RefreshPlay(); };
        DragEnter += (_, e) => { if (e.Data?.GetDataPresent(DataFormats.FileDrop) == true) e.Effect = DragDropEffects.Copy; };
        DragDrop += (_, e) =>
        {
            if (e.Data?.GetData(DataFormats.FileDrop) is not string[] { Length: > 0 } files) return;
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
        };
    }

    // Shows a file on the card of its game, or else on the card it was given to.
    async void Open(string path, GameCard given, Game[] among)
    {
        int turn = ++turns;
        Cursor = Cursors.AppStarting;  // a sleeping hard disk needs seconds to answer
        var image = await Task.Run(() => DiscImage.Read(path, among));
        Cursor = Cursors.Default;
        var card = cards.FirstOrDefault(c => c.Game == image.Game) ?? given;
        if (turn < card.Turn) return;  // a file that was chosen later has answered first
        card.Turn = turn;
        card.Take(image);
    }

    protected override bool ProcessDialogKey(Keys key)
    {
        if (key != Keys.Escape) return base.ProcessDialogKey(key);
        Close();
        return true;
    }

    public static Font Heading(float size) => new("Segoe UI Semibold", DefaultFont.SizeInPoints * size);

    static TableLayoutPanel Table() => new() { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };

    static Stream Resource(string name) => typeof(MainWindow).Assembly.GetManifestResourceStream(name)!;

    sealed class Logo : PictureBox
    {
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;  // smooth lines when it is made smaller
            base.OnPaint(e);
        }
    }
}
