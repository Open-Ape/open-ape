namespace OpenApe;

/// <summary>A page that is made from the answer of the installed version: its settings, with its words and limits. Each change is in the player's file at once.</summary>
abstract class OptionsPage : Page
{
    protected readonly TabControl Tabs = new() { Multiline = true, Margin = Padding.Empty };
    readonly List<Action> showAll = [];
    readonly List<TableLayoutPanel> tables = [];
    readonly System.Windows.Forms.Timer rest = new() { Interval = 300 };
    (Setting Row, string Value)? moving;  // a slider that has not come to rest yet

    protected SettingList List { get; private set; } = null!;
    protected PortSettings File { get; private set; } = null!;

    /// <summary>The program that has given the list. No other one is asked: an older version that has come meanwhile would not know the question.</summary>
    protected string Program { get; private set; } = "";

    /// <summary>What stood in the file when it was read last.</summary>
    protected PortSettings.Lookup Values { get; private set; } = null!;

    /// <summary>The controls are getting their values from the file: nobody has changed anything.</summary>
    protected bool Showing { get; private set; }

    protected OptionsPage(string title) : base(title)
    {
        Tabs.AccessibleName = title;
        Fill(Tabs);
        rest.Tick += (_, _) => Rest();
    }

    public void Prepare(SettingList list, string program, PortSettings file)
    {
        (List, Program, File, Values) = (list, program, file, file.ReadValues());
        Tabs.SuspendLayout();
        try
        {
            while (Tabs.TabCount != 0) Tabs.TabPages[0].Dispose();
            showAll.Clear();
            tables.Clear();
            Build();
            Reload();
        }
        finally
        {
            foreach (var table in tables) table.ResumeLayout();
            Tabs.ResumeLayout();
        }
    }

    protected abstract void Build();

    protected void OnReload(Action show) => showAll.Add(show);

    /// <summary>Shows what stands in the file now.</summary>
    protected void Reload()
    {
        Values = File.ReadValues();
        Display(() => { foreach (var show in showAll) show(); });
    }

    protected void Display(Action show)
    {
        bool before = Showing;
        Showing = true;
        foreach (var table in tables) table.SuspendLayout();
        try { show(); }
        finally
        {
            Showing = before;
            foreach (var table in tables) table.ResumeLayout();
        }
    }

    protected string Value(Setting row) => List.Value(Values, row);

    // In a small window with large letters the settings need the room.
    bool IsTight => Height < Font.Height * 20;

    string padModel = "";

    internal void MenuHintFor(string model)
    {
        bool update = Visible && Message.Text == Hint;
        padModel = model;
        if (update) Message.Text = Hint;
    }

    /// <summary>What there is to know as long as nothing has happened on the page.</summary>
    protected string Hint => NextStart
        + (IsTight ? "" : padModel != "" ? Port.PadHint(File, padModel)
            : List.Find("menu", "key") is Setting row && List.Shortcut(Values, row) is { Length: > 0 } key
            ? KeyNames.MenuHint(key) : "");

    public override void Appear()
    {
        HeadingLabel.Visible = !IsTight;
        Padding = new Padding(LogicalToDeviceUnits(IsTight ? 6 : 15));
        Message.Text = Hint;
    }

    public override void LookAgain() => Try(Reload);

    public override void Disappear() => Rest();

    /// <param name="shown">What the player reads for this value, if the setting has other words than the usual ones for it.</param>
    protected void Save(Setting row, string value, string? shown = null)
    {
        if (Showing) return;
        shown ??= row.Kind switch { "tick" => value == "yes" ? "on" : "off", "number" => $"{row.ToPercent(int.Parse(value))}%", _ => Title(row, value) };
        Save([(row.Section, row.Name, value)], $"{row.Label}: {shown} now.");
    }

    /// <param name="said">What is different now.</param>
    protected void Save(IEnumerable<(string Section, string Name, string? Value)> changes, string said) => Try(() =>
    {
        Rest();
        try { File.SetAll(changes); }
        finally { Reload(); }  // what could not be saved must not look as if it were
        Message.Text = said;
    });

    // Not every step on the way of a slider is written.
    void Slide(Setting row, string value)
    {
        if (Showing) return;
        if (moving?.Row != row) Rest();
        moving = (row, value);
        rest.Stop();
        rest.Start();
    }

    protected void Rest()
    {
        rest.Stop();
        if (moving is not var (row, value)) return;
        moving = null;
        Save(row, value);
    }

    /// <summary>A tab with one table for all that stands in it. In a table within a table Windows Forms leaves gaps around long texts.</summary>
    /// <param name="widths">Of its columns, in per cent. There are two for most settings.</param>
    protected TableLayoutPanel Section(string title, int[]? widths = null)
    {
        widths ??= [50, 50];
        var tab = new TabPage(title) { AutoScroll = true, BackColor = BackColor, ForeColor = ForeColor, AccessibleName = title };
        var rows = Table(widths.Length);
        (rows.Dock, rows.Padding) = (DockStyle.Top, this.Spacing(6, 4, 6, 6));
        foreach (int width in widths) rows.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, width));
        // It stands still until the page is complete. Otherwise it would arrange everything anew for each setting that comes, and that takes seconds.
        rows.SuspendLayout();
        tables.Add(rows);
        tab.Controls.Add(rows);
        Tabs.TabPages.Add(tab);
        return rows;
    }

    protected static void Add(TableLayoutPanel table, Control cell, int column = 0, int span = 1)
    {
        cell.TabIndex = table.Controls.Count;
        table.Controls.Add(cell, column, table.RowCount);
        if (span > 1) table.SetColumnSpan(cell, span);
        if (column + span == table.ColumnCount) table.RowCount++;
    }

    protected static void Whole(TableLayoutPanel rows, Control control) => Add(rows, control, 0, rows.ColumnCount);

    protected Label Caption(string text) => new()
    {
        Text = text, AutoSize = true, Anchor = AnchorStyles.Left | AnchorStyles.Right, UseMnemonic = false, Margin = this.Spacing(3, 3, 6, 3),
    };

    /// <summary>The name of a setting and the control for it, and below them what it is about.</summary>
    /// <returns>The sentence, for a page that sometimes has something else to say there.</returns>
    protected Label Row(TableLayoutPanel rows, string label, string sentence, Control control)
    {
        (control.AccessibleName, control.AccessibleDescription) = (label, sentence);
        if (control is CheckBox) Whole(rows, control);
        else
        {
            var name = Caption(label);
            name.Font = MainWindow.Heading(Font.SizeInPoints / DefaultFont.SizeInPoints);
            Add(rows, name);
            Add(rows, control, 1);
        }
        var about = Caption(sentence);
        about.Margin = this.Spacing(control is CheckBox ? 21 : 3, 0, 6, 8);
        Whole(rows, about);
        return about;
    }

    /// <summary>The same for a setting that needs nothing special.</summary>
    protected bool Row(TableLayoutPanel rows, Setting row)
    {
        Control? control = row.Kind switch { "tick" => Tick(row), "number" => Slider(row), "choice" => Choice(row), _ => null };
        if (control is null) return false;
        Row(rows, row.Label, row.Sentence, control);
        return true;
    }

    protected sealed record Item(string Value, string Text)
    {
        public override string ToString() => Text;
    }

    protected static ComboBox Choices(string name, Action<string> chosen)
    {
        var box = ChoiceBox(name);
        box.SelectedIndexChanged += (_, _) => { if (box.SelectedItem is Item item) chosen(item.Value); };
        return box;
    }

    /// <summary>Puts these into a box and chooses one. A list that the player has open stays as it is if nothing in it is different.</summary>
    protected static void Offer(ComboBox box, Item[] items, string value)
    {
        if (!box.Items.Cast<Item>().SequenceEqual(items))
        {
            box.Items.Clear();
            box.Items.AddRange(items);
        }
        box.SelectedIndex = Array.FindIndex(items, i => i.Value == value);
    }

    /// <summary>Use the words of the port when it sends a label for each choice. Keep the old labels for older versions.</summary>
    protected virtual string Title(Setting row, string value)
    {
        if (row.ChoiceLabels is { } labels)
        {
            int index = Array.IndexOf(row.Choices!, value);
            if (index >= 0) return labels[index];
        }
        return char.IsAsciiDigit(value[0]) ? value + "×" : KeyNames.Capital(value);
    }

    /// <summary>What the player can choose at the moment.</summary>
    protected virtual IEnumerable<string> Offered(Setting row) => row.Choices!;

    ComboBox Choice(Setting row)
    {
        var box = Choices(row.Label, value => Save(row, value));
        OnReload(() => Offer(box, [.. Offered(row).Select(v => new Item(v, Title(row, v)))], Value(row)));
        return box;
    }

    CheckBox Tick(Setting row)
    {
        var tick = new CheckBox { Text = row.Label, UseMnemonic = false, AutoSize = true, Anchor = AnchorStyles.Left };
        OnReload(() => tick.Checked = Value(row) == "yes");
        tick.CheckedChanged += (_, _) => Save(row, tick.Checked ? "yes" : "no");
        return tick;
    }

    TableLayoutPanel Slider(Setting row)
    {
        var pair = Table(2);
        pair.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        pair.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        pair.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var number = Caption("");
        (number.MinimumSize, number.TextAlign) = (TextRenderer.MeasureText($"{row.ToPercent(row.Max)}%", Font), ContentAlignment.TopRight);  // the slider keeps its length
        var bar = new PercentBar
        {
            AccessibleName = row.Label, AccessibleDescription = row.Sentence, Minimum = row.ToPercent(row.Min), Maximum = row.ToPercent(row.Max),
            TickStyle = TickStyle.None, AutoSize = false, Height = LogicalToDeviceUnits(30), Anchor = AnchorStyles.Left | AnchorStyles.Right,
        };
        LeaveWheelToPage(bar);
        bar.ValueChanged += (_, _) =>
        {
            number.Text = $"{bar.Value}%";
            if (!PadInput.Previewing(bar)) Slide(row, $"{row.FromPercent(bar.Value)}");
        };
        OnReload(() =>
        {
            bar.Value = row.ToPercent(int.Parse(Value(row)));
            number.Text = $"{bar.Value}%";
        });
        Add(pair, bar);
        Add(pair, number, 1);
        return pair;
    }

    // Windows tells a screen reader how far a slider is between its two ends, from 0 to 100. The player should hear the number that is to be seen.
    sealed class PercentBar : TrackBar
    {
        protected override AccessibleObject CreateAccessibilityInstance() => new Spoken(this);

        sealed class Spoken(TrackBar bar) : ControlAccessibleObject(bar)
        {
            public override string Value => $"{((TrackBar)Owner!).Value}%";
        }
    }
}
