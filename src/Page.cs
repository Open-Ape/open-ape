namespace OpenApe;

/// <summary>A page that takes the place of the games for a while: a title, what it is about, and the way back.</summary>
abstract class Page : Card
{
    protected const string NextStart = "Changes apply the next time you play.";
    protected const string UsualValues = "Back to the &usual values";

    protected readonly Label Message = LiveLabel();
    protected readonly Button back = TextButton("&Back");
    protected readonly Label HeadingLabel;
    string news = "";
    int imageRequest;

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
        HeadingLabel = new Label { Text = title, AutoSize = true, UseMnemonic = false, Font = MainWindow.Heading(1.6f), Margin = new Padding(0, 0, 0, 10) };
        Message.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        Message.Margin = new Padding(12, 10, 0, 0);
        back.Margin = new Padding(5, 10, 0, 0);
        back.TabIndex = 1;
        back.Click += (_, _) => Back();
        Controls.Add(HeadingLabel, 0, 0);
        SetColumnSpan(HeadingLabel, 2);
        Controls.Add(back, 0, 2);
        Controls.Add(Message, 1, 2);
    }

    /// <summary>Whether the current question must be answered before any drop can be handled.</summary>
    public virtual bool RejectDrop() => false;

    /// <summary>Take a disc meant for this page, or let the game card handle it.</summary>
    public virtual Task? DropDisc(string file) => null;

    // Most pages need only the ordinary focus and button commands.
    public virtual bool ShowsControllers => false;
    public virtual string? AskedModel => null;
    public virtual void Report(Controller[]? pads, Controller? pressed = null) { }
    public virtual bool Captures(PadPress press) => false;
    public virtual bool ConfirmsSliders => false;
    public virtual void EditHint(string? model) { }
    public virtual void AcceptEdit() { }

    /// <summary>The player wants to go back.</summary>
    public event Action? WantsBack;

    protected void Back() => WantsBack?.Invoke();

    /// <summary>After leaving this page by any route, except closing the whole window.</summary>
    public event Action? Closed;

    public void Close()
    {
        imageRequest++;
        Disappear();
        Closed?.Invoke();
    }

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
    public virtual void Appear() => Message.Text = news;

    /// <summary>For the end of something that takes a while. If the player has closed the page meanwhile, he reads it when he opens it again.</summary>
    protected void SayAtTheEnd(string words)
    {
        Message.Text = words;
        if (!Visible) news = words;
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (Visible) news = "";
    }

    public virtual void SelectFirst() => SelectNextControl(null, forward: true, tabStopOnly: true, nested: true, wrap: false);

    /// <summary>Called when the player comes back to the window. The game may have changed its settings meanwhile.</summary>
    public virtual void LookAgain() { }

    /// <summary>Called when the player has left the page or closes the window.</summary>
    public virtual void Disappear() { }

    /// <summary>Does something that can go wrong, and says so at the bottom of the page.</summary>
    protected void Try(Action action)
    {
        try { action(); }
        catch (Trouble e) { Message.Text = $"{e.Message} {e.Advice}"; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Message.Text = $"Windows says: {e.Message}"; }
    }

    protected async Task<SecondDisc?> ChooseImageAsync(Port port, SecondDisc? wanted, string path)
    {
        Message.Text = "Looking at the image…";
        int request = ++imageRequest;
        try { return await port.ChooseImageAsync(wanted, path, () => !IsDisposed && Visible && imageRequest == request); }
        catch (Trouble e) { if (!IsDisposed) Message.Text = $"{e.Message} {e.Advice}"; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { if (!IsDisposed) Message.Text = $"Windows says: {e.Message}"; }
        return null;
    }

    // A drop-down list only measures large letters before its page has been shown if it may set its own size.
    protected static ComboBox ChoiceBox(string name)
    {
        var box = new PadChoice
        {
            AccessibleName = name, DropDownStyle = ComboBoxStyle.DropDownList, Anchor = AnchorStyles.Left | AnchorStyles.Right, AutoSize = true,
        };
        LeaveWheelToPage(box);
        return box;
    }

    // The wheel moves the page. Otherwise it would change whatever setting comes to lie under the pointer.
    protected static void LeaveWheelToPage(Control control) => control.MouseWheel += (_, e) =>
    {
        if (control is ComboBox { DroppedDown: true }) return;
        ((HandledMouseEventArgs)e).Handled = true;
        Control? above = control.Parent;
        while (above is not (null or ScrollableControl { AutoScroll: true })) above = above.Parent;
        if (above is ScrollableControl view) view.AutoScrollPosition = new Point(0, -view.AutoScrollPosition.Y - e.Delta);
    };

    // Windows Forms wraps a check box only if it has enough height for every line.
    protected static void FitTicks(TableLayoutPanel table)
    {
        foreach (var tick in table.Controls.OfType<CheckBox>())
        {
            int width = table.ClientSize.Width - tick.Margin.Horizontal - tick.LogicalToDeviceUnits(20) - tick.Font.Height / 2;
            if (width <= 0) continue;
            var flags = TextFormatFlags.WordBreak | (tick.UseMnemonic ? TextFormatFlags.HidePrefix : TextFormatFlags.NoPrefix);
            var words = TextRenderer.MeasureText(tick.Text, tick.Font, new Size(width, 0), flags);
            tick.MinimumSize = new Size(0, words.Height + tick.LogicalToDeviceUnits(5));
        }
    }

    protected static TableLayoutPanel Table(int columns) => new()
    {
        AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = columns, Margin = Padding.Empty,
    };
}
