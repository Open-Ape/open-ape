namespace OpenApe;

/// <summary>A page that takes the place of the games for a while: a title, what it is about, and the way back.</summary>
abstract class Page : Card
{
    protected readonly Label Message = LiveLabel();
    readonly Button back = TextButton("&Back");

    protected Page(string title)
    {
        AccessibleName = title;
        AccessibleRole = AccessibleRole.Grouping;
        AutoSize = false;
        Visible = false;
        ColumnCount = 2;
        ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        RowStyles.Add(new RowStyle(SizeType.AutoSize));
        RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var heading = new Label { Text = title, AutoSize = true, UseMnemonic = false, Font = MainWindow.Heading(1.6f), Margin = new Padding(0, 0, 0, 10) };
        Message.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        Message.Margin = new Padding(12, 10, 0, 0);
        back.Margin = new Padding(5, 10, 0, 0);
        back.TabIndex = 1;
        back.Click += (_, _) => WantsBack?.Invoke();
        Controls.Add(heading, 0, 0);
        SetColumnSpan(heading, 2);
        Controls.Add(back, 0, 2);
        Controls.Add(Message, 1, 2);
    }

    /// <summary>The player wants to go back.</summary>
    public event Action? WantsBack;

    public event Action<Page>? WantsPage;

    protected void Go(Page page) => WantsPage?.Invoke(page);

    protected void Fill(Control content)
    {
        content.Dock = DockStyle.Fill;
        content.TabIndex = 0;
        Controls.Add(content, 0, 1);
        SetColumnSpan(content, 2);
    }

    /// <summary>Called each time the page is about to be shown.</summary>
    public virtual void Appear() => Message.Text = "";

    /// <summary>Called when the player has left the page or closes the window.</summary>
    public virtual void Disappear() { }

    /// <summary>Does something that can go wrong, and says so at the bottom of the page.</summary>
    protected void Try(Action action)
    {
        try { action(); }
        catch (Trouble e) { Message.Text = $"{e.Message} {e.Advice}"; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Message.Text = $"Windows says: {e.Message}"; }
    }

    protected static TableLayoutPanel Table(int columns) => new()
    {
        AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = columns, Margin = Padding.Empty,
    };
}
