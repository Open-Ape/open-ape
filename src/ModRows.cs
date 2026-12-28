namespace OpenApe;

/// <param name="CanChoose">Whether it has a tick of its own. A second folder with the same mod has none.</param>
sealed record ModRow(Mod Mod, ModInfo? Info, bool On, bool Apart, string Notices, bool CanChoose, string? Allowed = null)
{
    public string Description => Info?.About ?? "";

    public string Credit
    {
        get
        {
            if (Mod.ComesWithPort) return "";
            string version = Mod.Version == "" ? "" : $"Version {ModJson.Line(Mod.Version, 40)}";
            if (Info?.Author is not { Length: > 0 } author) return version;
            return version == "" ? $"By {author}" : $"{version}, by {author}";
        }
    }

    public bool HasSettings => !Mod.ComesWithPort || Info?.Settings.Length > 0 || Mod.FromDisc?.Second is not null;

    public string Invitation => CanChoose && !Mod.IsLeftOut ? Mod.FromDisc?.Invitation ?? "" : "";

    public string Below => On && !Mod.IsLeftOut && Invitation == "" && Mod.FromDisc?.Sign is { Length: > 0 } sign
        ? $"{Notices} {sign}".TrimStart() : Notices;
}

/// <summary>Keep the same native controls on a new answer. A tick, a mouse and the keyboard all keep their places.</summary>
sealed class ModRows : TableLayoutPanel
{
    readonly List<Entry> entries = [];
    Font? bold, compactFont;
    int gap;
    bool compact;
    Label? heading;

    public event Action<ModRow>? Ticked, Opened, ChooseDisc;
    public event Action<ModRow, int>? MoveBy;

    public ModRows()
    {
        AccessibleName = "Your mods";
        Dock = DockStyle.Top;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Margin = Padding.Empty;
        ColumnCount = 2;
        ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
    }

    sealed class Entry(ModRows owner, ModRow row)
    {
        public ModRow Row = row;
        public readonly CheckBox Tick = new() { UseMnemonic = false, AutoSize = true, Anchor = AnchorStyles.Left | AnchorStyles.Right };
        public readonly Label About = Words(), Credit = Words(), Notice = Words(), Disc = Words();
        public readonly Button Settings = Card.TextButton("&Settings…"), Choose = Card.TextButton("Choose the &disc…");

        public bool Focused => Tick.Focused || Settings.Focused || Choose.Focused;

        public void Add()
        {
            // UI Automation changes Checked directly. Keep the old state until the player has answered and the list is saved.
            Tick.CheckedChanged += (_, _) =>
            {
                if (Tick.Checked == Row.On) return;
                Tick.Checked = Row.On;
                if (Tick.Enabled) owner.Ticked?.Invoke(Row);
            };
            About.Click += (_, _) => { if (Tick.Focus()) owner.Ticked?.Invoke(Row); };
            Settings.Click += (_, _) => owner.Opened?.Invoke(Row);
            Choose.Click += (_, _) => owner.ChooseDisc?.Invoke(Row);
            Settings.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            Choose.Anchor = AnchorStyles.Right;
            Notice.LiveSetting = System.Windows.Forms.Automation.AutomationLiveSetting.Polite;
            int start = owner.RowCount;
            owner.Controls.Add(Tick, 0, owner.RowCount++);
            owner.Controls.Add(About, 0, owner.RowCount++);
            owner.Controls.Add(Settings, 1, start);
            if (owner.compact) owner.SetColumnSpan(About, 2);
            else owner.SetRowSpan(Settings, 2);
            owner.Controls.Add(Credit, 0, owner.RowCount++);
            owner.Controls.Add(Notice, 0, owner.RowCount++);
            owner.Controls.Add(Disc, 0, owner.RowCount);
            owner.Controls.Add(Choose, 1, owner.RowCount++);
        }

        public void Update(ModRow row)
        {
            Row = row;
            Tick.Text = Tick.AccessibleName = row.Mod.Title;
            Tick.AccessibleDescription = string.Join(" ", new[] { row.Description, row.Credit, row.Below, row.Invitation }.Where(s => s != ""));
            Tick.Checked = row.On;
            Tick.Enabled = row.CanChoose;
            Settings.Visible = row.HasSettings;
            Settings.AccessibleName = $"Settings of {row.Mod.Title}";
            Choose.Visible = row.Invitation != "" && row.Mod.FromDisc!.NeedsImage;
            Choose.AccessibleName = $"Choose the Japanese disc for {row.Mod.Title}";
            Say(About, row.Description);
            Say(Credit, row.Credit);
            Say(Notice, row.Below);
            Say(Disc, row.Invitation);

            static void Say(Label label, string text)
            {
                label.Visible = text != "";
                if (label.Text != text) label.Text = text;
            }
        }

        public void SizeForText(int column)
        {
            int indent = owner.LogicalToDeviceUnits(17);
            Tick.Font = owner.bold;
            Tick.Margin = new Padding(owner.LogicalToDeviceUnits(2), owner.gap, owner.LogicalToDeviceUnits(4), 0);
            Settings.Margin = new Padding(owner.LogicalToDeviceUnits(8), owner.gap, owner.LogicalToDeviceUnits(3), 0);
            Settings.Padding = owner.compact ? owner.Spacing(4, 0, 4, 0) : owner.Spacing(8, 2, 8, 2);
            Choose.Margin = owner.Spacing(8, 4, 3, 0);
            Choose.Padding = owner.Spacing(6, 1, 6, 1);
            About.Margin = new Padding(indent, 0, 0, 0);
            Disc.Margin = Credit.Margin = Notice.Margin = owner.Spacing(17, 4, 0, 0);
            // Use regular text or, on a narrow page, whole pixels. Windows stretches spaces at fractional sizes.
            Choose.Font = Disc.Font = owner.compact ? owner.compactFont : owner.Font;
            Disc.ForeColor = Credit.ForeColor = SystemInformation.HighContrast ? owner.ForeColor
                : Application.IsDarkModeEnabled ? Color.Gainsboro : Color.FromArgb(72, 72, 72);
            int width = column - 2 * indent;
            if (width > 0)
            {
                var words = TextRenderer.MeasureText(Tick.Text, Tick.Font, new Size(width, 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
                Tick.MinimumSize = new Size(0, words.Height + owner.LogicalToDeviceUnits(3));
            }
        }
    }

    static Label Words() => new() { AutoSize = true, UseMnemonic = false, Anchor = AnchorStyles.Left, TextAlign = ContentAlignment.TopLeft };

    public void ShowRows(ModRow[] rows, int spacing, bool narrow)
    {
        SuspendLayout();
        try
        {
            gap = spacing;
            if (compact != narrow || !entries.Select(e => (e.Row.Mod.Id, e.Row.Mod.Folder, e.Row.Mod.From))
                    .SequenceEqual(rows.Select(r => (r.Mod.Id, r.Mod.Folder, r.Mod.From))))
            {
                while (Controls.Count > 0) Controls[0].Dispose();
                RowCount = 0;
                entries.Clear();
                compact = narrow;
                heading = null;
                foreach (var row in rows)
                {
                    if (heading is null && !row.Mod.ComesWithPort)
                    {
                        heading = Words();
                        heading.Text = "Added by you";
                        heading.Margin = new Padding(0, gap, 0, 0);
                        Controls.Add(heading, 0, RowCount++);
                        SetColumnSpan(heading, 2);
                    }
                    var entry = new Entry(this, row);
                    entries.Add(entry);
                    entry.Add();
                }
            }
            foreach (var (i, row) in rows.Index()) entries[i].Update(row);
            Fit();
        }
        finally { ResumeLayout(); }
    }

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        Fit();
    }

    protected override void OnSystemColorsChanged(EventArgs e)
    {
        base.OnSystemColorsChanged(e);
        Fit();
    }

    protected override void OnClientSizeChanged(EventArgs e)
    {
        base.OnClientSizeChanged(e);
        Fit();
    }

    void Fit()
    {
        if (entries.Count == 0 || IsDisposed || Disposing) return;
        SuspendLayout();
        try
        {
            if (bold?.Size != Font.Size * 1.12f)
            {
                bold?.Dispose();
                compactFont?.Dispose();
                float pixels = MathF.Round(Font.SizeInPoints * DeviceDpi / 72f * 0.90f);
                compactFont = new Font(Font.FontFamily, pixels, GraphicsUnit.Pixel);
                bold = new Font(Font.FontFamily, Font.Size * 1.12f, FontStyle.Bold);
            }
            if (heading is not null) heading.Font = bold;
            int column = ClientSize.Width - GetColumnWidths().ElementAtOrDefault(1);
            foreach (var entry in entries) entry.SizeForText(column);
        }
        finally { ResumeLayout(); }
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing) { bold?.Dispose(); compactFont?.Dispose(); }
    }

    public void FocusMod(string id) => entries.FirstOrDefault(e => e.Row.Mod.Id == id)?.Tick.Focus();

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (entries.Find(e => e.Focused) is Entry entry)
        {
            if (keyData is (Keys.Alt | Keys.Up) or (Keys.Alt | Keys.Down))
            {
                MoveBy?.Invoke(entry.Row, keyData == (Keys.Alt | Keys.Up) ? -1 : 1);
                return true;
            }
            if (entry.Settings.Visible && (keyData == (Keys.Alt | Keys.S) || keyData == Keys.Enter && entry.Tick.Focused))
            {
                Opened?.Invoke(entry.Row);
                return true;
            }
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }
}
