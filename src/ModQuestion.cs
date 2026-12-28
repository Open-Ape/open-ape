namespace OpenApe;

/// <summary>A choice in the same window as the page that asked it. Back, Escape and closing the window always cancel.</summary>
sealed class ModQuestion : ScrollingPage
{
    readonly TableLayoutPanel rows = Table(1);

    // Beside Cancel and not in the middle. A double click would otherwise also hit what appears on the page behind.
    readonly FlowLayoutPanel buttons = new()
    {
        AutoSize = true, Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right, Margin = new Padding(5, 10, 0, 0), TabIndex = 2, AccessibleName = "Answers",
    };
    TaskCompletionSource<int?>? pending;
    bool consent;
    int? choice;

    public ModQuestion() : base("A choice")
    {
        rows.Dock = DockStyle.Top;
        rows.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        view.Controls.Add(rows);
        back.Text = "&Cancel";
        back.Anchor = AnchorStyles.Left | AnchorStyles.Top;  // beside the first answers, also if they need several lines
        Controls.Remove(Message);  // below the text, or there would be no room for the answers
        Message.Margin = new Padding(3);
        Controls.Add(buttons, 1, 2);
    }

    /// <param name="options">The answers beside Cancel. Those to a question about program code are never the usual ones.</param>
    /// <returns>The index of the answer, or nothing if the player has cancelled.</returns>
    public async Task<int?> Ask(Action<Page> show, string title, string text, string[] options, bool code = false, Action? log = null)
    {
        while (pending is not null) await pending.Task;
        if (IsDisposed) return null;
        (consent, choice) = (code, null);
        HeadingLabel.Text = AccessibleName = title;
        rows.SuspendLayout();
        rows.Controls.Remove(Message);
        while (rows.Controls.Count != 0) rows.Controls[0].Dispose();
        while (buttons.Controls.Count != 0) buttons.Controls[0].Dispose();
        rows.RowCount = 0;
        foreach (var paragraph in text.Split('\n'))
            rows.Controls.Add(new Label
            {
                Text = paragraph, UseMnemonic = false, AutoSize = true, Anchor = AnchorStyles.Left | AnchorStyles.Right,
                Margin = new Padding(3, 3, 3, 10),
            }, 0, rows.RowCount++);
        if (log is not null) rows.Controls.Add(new TextLink("Open the &log", log) { Margin = new Padding(3, 0, 0, 0) }, 0, rows.RowCount++);
        rows.Controls.Add(Message, 0, rows.RowCount++);
        rows.ResumeLayout();
        // The player hears the question with every button, and not only what it says itself.
        back.AccessibleDescription = text.Replace('\n', ' ');
        foreach (var (index, option) in options.Index())
        {
            var button = TextButton(option);
            button.Margin = new Padding(3, 0, 5, 4);
            button.Padding = back.Padding;
            button.AccessibleDescription = back.AccessibleDescription;
            button.Click += (_, _) => { choice = index; Back(); };
            buttons.Controls.Add(button);
        }
        var answer = pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        show(this);
        (code || options.Length == 1 || FindForm() is MainWindow { Pads.InUse: true } ? back : buttons.Controls[0]).Focus();
        view.AutoScrollPosition = Point.Empty;
        return await answer.Task;
    }

    /// <summary>Somebody wants something else before there is an answer.</summary>
    public override bool RejectDrop()
    {
        Message.Text = "Answer the question first, then drop the file again.";
        return true;
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (!consent || keyData != Keys.Enter) return base.ProcessCmdKey(ref msg, keyData);
        Back();
        return true;
    }

    public override void Disappear()
    {
        pending?.TrySetResult(choice);
        pending = null;
    }
}
