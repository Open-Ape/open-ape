namespace OpenApe;

/// <summary>What was tried in the version on this PC and what was not, in the words of those who make the port.</summary>
sealed class TestedPage : Page
{
    public const string FileName = "TESTED.txt";

    readonly Port port;
    readonly Label version = new() { AutoSize = true, UseMnemonic = false, Margin = new Padding(0, 0, 12, 0) };
    readonly TextBox text = new()
    {
        Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.None, Dock = DockStyle.Fill, MaxLength = 0,
        BackColor = SystemColors.Window, ForeColor = SystemColors.WindowText, AccessibleName = "What has been tested", Margin = new Padding(3, 8, 0, 0),
    };

    public TestedPage(Game game, Port port) : base("What has been tested")
    {
        this.port = port;
        var about = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Margin = Padding.Empty, TabIndex = 1 };
        about.Controls.AddRange(version, new TextLink("The &source of this version", () => TextLink.Open(this, port.Versions.Current!.Source)), TextLink.ToPage("The &page of the port", game.Page));
        var content = Table(1);
        content.AutoSize = false;
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        content.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        content.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        content.Controls.Add(about, 0, 0);
        content.Controls.Add(text, 0, 1);
        text.TabIndex = 0;
        Fill(content);
    }

    public override void Appear()
    {
        base.Appear();
        version.Text = GameCard.About(port.Versions.Current!, port.Versions.IsTest);
        text.Text = "The list of this version cannot be read.";
        Try(() => text.Text = File.ReadAllText(port.Versions.Find(FileName) ?? FileName).ReplaceLineEndings("\r\n"));
        text.Select(0, 0);
    }
}
