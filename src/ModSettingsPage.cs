namespace OpenApe;

/// <summary>What there is to know about a single mod, and its settings. Each change is saved immediately.</summary>
sealed class ModSettingsPage : ScrollingPage
{
    readonly Game game;
    readonly Port port;
    readonly TableLayoutPanel rows = Table(2);
    readonly List<Action<ModList>> read = [];
    readonly Button up = TextButton("&Up"), down = TextButton("&Down"), folder = TextButton("Show its &folder"), remove = TextButton("&Remove");
    readonly FlowLayoutPanel actions = new() { AutoSize = true, Dock = DockStyle.Top, AccessibleName = "Manage this mod" };
    readonly Label order;
    readonly Label from = LiveLabel();
    readonly PathLabel image = new();
    readonly Button choose = TextButton();
    readonly TableLayoutPanel imageRow = Table(2);
    bool showing, canForget;
    ModRow? shown;

    public event Action<ModRow, int>? MoveBy;
    public event Action<ModRow>? Remove;
    Mods Model => port.ModState;
    string Hint => Model.Hint;

    public void ShowHint() => Message.Text = Hint;
    public void ReturnToMods() => Back();

    public ModSettingsPage(Game game, Port port) : base("Mod settings")
    {
        (this.game, this.port) = (game, port);
        order = Words("Goes first when two mods change the same thing");
        from.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        imageRow.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        imageRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        imageRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        imageRow.Controls.Add(image, 0, 0);
        imageRow.Controls.Add(choose, 1, 0);
        imageRow.ClientSizeChanged += (_, _) => FitImage();
        choose.Click += async (_, _) =>
        {
            if (Second is not SecondDisc second) return;
            if (canForget)
            {
                Try(() =>
                {
                    port.ForgetImage(second);
                    Message.Text = "The game will use just your own disc for this mod.";
                    Model.RefreshAnswer();
                });
                return;
            }
            using var dialog = RegionalPage.ImageDialog(game, second);
            if (await FilePage.Open(this, dialog, FileKind.Disc)) await TakeDiscAsync(dialog.FileName);
        };
        rows.Dock = DockStyle.Top;
        rows.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        rows.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        rows.ClientSizeChanged += (_, _) => FitTicks(rows);
        view.Controls.Add(rows);
        actions.Controls.AddRange(up, down, folder, remove);
        up.Click += (_, _) => MoveBy?.Invoke(shown!, -1);
        down.Click += (_, _) => MoveBy?.Invoke(shown!, 1);
        folder.Click += (_, _) => Try(() =>
        {
            if (shown is { Mod: var mod } && port.Mods.CanOpen(mod)) TextLink.Open(this, mod.Folder, reveal: true);
            else Message.Text = "This folder is no longer here. Reopen the list of mods.";
        });
        remove.Click += (_, _) => Remove?.Invoke(shown!);
    }

    protected override void Dispose(bool disposing)
    {
        // These controls stay alive between mods, even when the current page does not include them.
        if (disposing)
            foreach (var control in new Control[] { from, imageRow, actions, order })
                if (control.Parent is null) control.Dispose();
        base.Dispose(disposing);
    }

    public override void Appear()
    {
        base.Appear();
        view.AutoScrollPosition = Point.Empty;
        Message.Text = Hint;
    }

    public override void LookAgain()
    {
        Model.LookAgain();
    }

    // The disc that something of this mod comes from. A second copy of a mod has no choices, and an older port cannot use the image.
    SecondDisc? Second => shown is { CanChoose: true, Mod.FromDisc: { State: not FromDisc.Unknown } disc } ? disc.Second : null;

    /// <summary>Whether a disc image that is dropped on the window belongs to this page.</summary>
    public bool TakesDiscs => Visible && Second is not null;
    public override Task? DropDisc(string file) => TakesDiscs ? TakeDiscAsync(file) : null;

    /// <summary>Takes an image for this mod. The setting is the same one as on the page Regional content.</summary>
    public async Task TakeDiscAsync(string path)
    {
        if (Second is not SecondDisc second || await ChooseImageAsync(port, second, path) is null) return;
        Message.Text = Model.Running ? Hint : "Saved.";
        Model.RefreshAnswer();
    }

    ModSetting? DiscSetting => shown is { Mod.FromDisc.Invitation.Length: > 0 } ? shown.Info?.Settings.FirstOrDefault(s => s.FromDisc) : null;

    void ShowDisc()
    {
        if (shown?.Mod.FromDisc is not FromDisc disc) return;
        bool besideSetting = DiscSetting is not null;
        from.Text = besideSetting ? disc.Invitation : disc.Sentence;
        from.Visible = from.Text != "";
        int indent = besideSetting ? 17 : 3;
        from.Margin = this.Spacing(indent, 3, 6, 5);
        imageRow.Margin = this.Spacing(indent, 0, 0, 8);
        if (disc.Second is not SecondDisc second) return;

        string? path = null;
        Try(() => path = port.PlayerSettings.Get("game", second.Key));
        canForget = besideSetting && !disc.NeedsImage && !string.IsNullOrEmpty(path);
        bool showName = !besideSetting || canForget;
        image.Visible = showName;
        imageRow.ColumnStyles[0].SizeType = showName ? SizeType.Percent : SizeType.AutoSize;
        image.Show(path is { Length: > 0 } ? path : "Not chosen", onlyName: besideSetting);
        image.AccessibleName = $"Image of the {second.Name} disc";
        choose.Text = besideSetting ? (canForget ? "&Forget" : "Choose the &disc…")
            : disc.State == "none" ? "Choose the &image…" : "Choose another &image…";
        choose.AccessibleName = $"{(canForget ? "Forget" : "Choose")} the image of the {second.Name} disc";
        FitImage();
    }

    void FitImage()
    {
        int width = imageRow.ClientSize.Width;
        if (width <= 0) return;
        choose.MaximumSize = new Size(Math.Max(1, width - choose.Margin.Horizontal), 0);
        int button = choose.GetPreferredSize(Size.Empty).Width + choose.Margin.Horizontal;
        int path = TextRenderer.MeasureText("Not chosen", image.Font).Width + image.Margin.Horizontal;
        bool stack = imageRow.ColumnStyles[0].SizeType == SizeType.Percent && width < button + path;
        if (stack == (imageRow.GetRow(choose) == 1)) return;
        imageRow.SuspendLayout();
        imageRow.SetCellPosition(choose, stack ? new(0, 1) : new(1, 0));
        imageRow.SetColumnSpan(choose, stack ? 2 : 1);
        imageRow.SetColumnSpan(image, stack ? 2 : 1);
        imageRow.ResumeLayout();
    }

    /// <summary>The port has looked at the mods again. If it says something else about this one now, the page does too.</summary>
    public void Refresh(ModSnapshot data)
    {
        if (!Visible || shown is null || data.Rows.FirstOrDefault(r => r.Mod.Id == shown.Mod.Id && r.Mod.Folder == shown.Mod.Folder) is not ModRow now) return;
        if (Said(now) == Said(shown))
        {
            shown = now;
            ShowValues(data.List);
            if (Second is not null) ShowDisc();
            if (!now.Mod.ComesWithPort) UpdateActions(now, data);
            return;
        }
        (bool hadFocus, var place, string message) = (rows.ContainsFocus, view.AutoScrollPosition, Message.Text);
        Prepare(now, data);
        view.AutoScrollPosition = new Point(0, -place.Y);
        if (hadFocus) (Second is null ? back : choose).Focus();
        Message.Text = message;

        static (string, string, string, FromDisc?) Said(ModRow row) => (row.Mod.Version, row.Mod.CodeSum, row.Notices, row.Mod.FromDisc);
    }

    Label Words(string text) => new()
    {
        Text = text, UseMnemonic = false, AutoSize = true, Anchor = AnchorStyles.Left | AnchorStyles.Right, Margin = this.Spacing(3, 3, 6, 5),
    };

    // The same letters as on the pages with the settings of the port.
    Label Bold(string text, float size = 1)
    {
        var label = Words(text);
        label.Font = MainWindow.Heading(size * Font.SizeInPoints / DefaultFont.SizeInPoints);
        label.Disposed += (_, _) => label.Font.Dispose();
        if (size > 1) label.Margin = this.Spacing(3, 12, 6, 4);
        return label;
    }

    void Whole(Control control)
    {
        rows.Controls.Add(control, 0, rows.RowCount++);
        rows.SetColumnSpan(control, 2);
    }

    void About(string text, CheckBox? tick = null)
    {
        if (text == "") return;
        var about = Words(text);
        about.Margin = this.Spacing(tick is not null ? 17 : 3, 0, 6, 8);
        if (tick is not null) about.Click += (_, _) => { if (tick.Focus()) tick.Checked = !tick.Checked; };
        Whole(about);
    }

    void ShowValues(ModList list)
    {
        showing = true;
        try { foreach (var show in read) show(list); }
        finally { showing = false; }
    }

    async void Save(Action<ModList> edit)
    {
        if (showing) return;
        var problem = await Model.Edit(edit);
        if (IsDisposed) return;
        if (problem is not null && Model.Data is { } data) ShowValues(data.List);
        Message.Text = problem is null ? Hint : $"{problem.Message} {problem.Advice}";
    }

    void UpdateActions(ModRow row, ModSnapshot data)
    {
        bool hadUp = up.Focused, hadDown = down.Focused;
        up.Enabled = data.Beside(row, -1) >= 0;
        down.Enabled = data.Beside(row, 1) >= 0;
        order.Visible = up.Visible = down.Visible = up.Enabled || down.Enabled;
        folder.Visible = row.Mod.Folder != "";
        remove.Visible = row.Mod.Folder == "" ? row.CanChoose : port.Mods.CanRemove(row.Mod);
        if (hadUp && !up.Enabled) down.Focus();
        if (hadDown && !down.Enabled) up.Focus();
    }

    public void Prepare(ModRow row, ModSnapshot data)
    {
        shown = row;
        rows.SuspendLayout();
        try
        {
            foreach (var kept in new Control[] { from, imageRow, actions, order }) rows.Controls.Remove(kept);
            while (rows.Controls.Count > 0) rows.Controls[0].Dispose();
            read.Clear();
            rows.RowCount = 0;
            HeadingLabel.Text = row.Mod.Title;
            AccessibleName = $"Settings of {row.Mod.Title}";
            foreach (var text in new[] { row.Description, row.Credit, row.Notices }.Where(text => text != "")) Whole(Words(text));
            if (!row.Mod.ComesWithPort && row.Mod.CodeSum != "") Whole(Words($"Program code (SHA-256)\n{row.Mod.CodeSum}"));
            if (row.Info?.Page is { Length: > 0 } page) Whole(new TextLink(page, () => TextLink.Open(this, page)) { UseMnemonic = false, Margin = this.Spacing(3, 3, 6, 5) });
            if (row.CanChoose) AddSettings(row, data.List);
            if (!row.Mod.ComesWithPort)
            {
                UpdateActions(row, data);
                Whole(order);
                Whole(actions);
            }
        }
        finally { rows.ResumeLayout(); }
        FitTicks(rows);
    }

    void AddSettings(ModRow row, ModList list)
    {
        string id = row.Mod.Id, group = "";
        var settings = row.Info?.Settings ?? [];
        var beside = DiscSetting;
        if (beside is null && row.Mod.FromDisc?.Second is not null) DiscRow();
        foreach (var setting in settings)
        {
            if (setting.Group != group && setting.Group != "") Whole(Bold(setting.Group, 1.2f));
            group = setting.Group;
            AddSetting(id, beside is not null && setting.FromDisc ? setting with { About = row.Mod.FromDisc!.Invitation } : setting);
            if (setting == beside) DiscRow();
        }

        // A mode shares normal saves. A player who chose separate saves in an earlier release can still change that.
        bool mode = row.Mod.Changes == "mode";
        bool choice = row.Mod.Changes != "progress" && (!mode || list.Apart(id));
        if (choice)
        {
            if (group != "") Whole(Bold("Saves", 1.2f));
            string times = row.Mod.Changes == "play" ? " If you use normal saves, the game shows new best times but won’t save them." : "";
            Tick("Keep saves apart", "With this on, the game leaves your normal saves alone." + times,
                saved => saved.Apart(id), (saved, on) => saved.KeepApart(id, on));
        }
        else if (mode) Whole(Words("On its own, this mod uses your normal saves and keeps best times. The game copies your saves once before you play."));
        else Whole(Words("This mod uses separate saves. Your normal saves stay as they are."));
        if (settings.Length > 0 || choice)
        {
            var reset = TextButton("Back to the &usual settings");
            reset.Margin = this.Spacing(3, 10, 3, 3);
            reset.Click += (_, _) => Save(saved =>
            {
                foreach (var setting in settings) saved.Set(id, setting.Key, setting.Usual);
                if (choice) saved.KeepApart(id, false);
            });
            read.Add(saved => reset.Visible = choice && saved.Apart(id) || settings.Any(s => !Equals(saved.Value(id, s), s.Usual)));
            Whole(reset);
        }
        ShowValues(list);

        void DiscRow()
        {
            ShowDisc();
            if (beside is null) Whole(from);
            if (Second is not null) Whole(imageRow);
        }
    }

    void Tick(string name, string about, Func<ModList, bool> value, Action<ModList, bool> set)
    {
        var tick = new CheckBox
        {
            Text = name, UseMnemonic = false, AutoSize = true, Anchor = AnchorStyles.Left | AnchorStyles.Right, AccessibleName = name, AccessibleDescription = about,
        };
        tick.Font = new Font(Font.FontFamily, Font.Size * 1.05f, FontStyle.Bold);
        tick.Disposed += (_, _) => tick.Font.Dispose();
        tick.CheckedChanged += (_, _) => { bool on = tick.Checked; Save(list => set(list, on)); };
        read.Add(list => tick.Checked = value(list));
        Whole(tick);
        About(about, tick);
    }

    void AddSetting(string id, ModSetting setting)
    {
        if (setting.Kind == "tick")
        {
            Tick(setting.Name, setting.About, list => (bool)list.Value(id, setting), (list, on) => list.Set(id, setting.Key, on));
            return;
        }
        var (control, limits) = setting.Kind == "choice" ? (Choice(id, setting), "") : Number(id, setting);
        (control.AccessibleName, control.AccessibleDescription) = (setting.Name, $"{setting.About} {limits}".Trim());
        control.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        if (setting.Kind == "choice")
        {
            Whole(Bold(setting.Name));
            Whole(control);
        }
        else
        {
            rows.Controls.Add(Bold(setting.Name), 0, rows.RowCount);
            rows.Controls.Add(control, 1, rows.RowCount++);
        }
        About($"{setting.About} {limits}".Trim());
    }

    Control Choice(string id, ModSetting setting)
    {
        var box = ChoiceBox(setting.Name);
        box.Items.AddRange(setting.Choices);
        box.SelectedIndexChanged += (_, _) => { if (box.SelectedItem is ModChoice choice) Save(list => list.Set(id, setting.Key, choice.Key)); };
        read.Add(list =>
        {
            if (!PadInput.Previewing(box))
                box.SelectedIndex = Array.FindIndex(setting.Choices, c => c.Key == (string)list.Value(id, setting));
        });
        return box;
    }

    (Control Control, string Limits) Number(string id, ModSetting setting)
    {
        int places = new[] { setting.Step, setting.From, setting.To, (decimal)setting.Usual }.Max(value => value.Scale);
        var number = new NumericUpDown { Minimum = setting.From, Maximum = setting.To, Increment = setting.Step, DecimalPlaces = places };
        // Somebody can type more digits than the field shows. What it shows counts.
        LeaveWheelToPage(number);
        number.ValueChanged += (_, _) =>
        {
            decimal value = decimal.Round(number.Value, places);
            Save(list => list.Set(id, setting.Key, value));
        };
        number.Leave += (_, _) => { if (number.Text == "") number.Text = number.Value.ToString($"F{places}"); };  // the value is still there
        read.Add(list => number.Value = (decimal)list.Value(id, setting));
        // Its text is a control of its own, and that is the one a screen reader comes to.
        (number.Controls[1].AccessibleName, number.Controls[1].AccessibleDescription) = (setting.Name, setting.About);
        return (number, $"From {setting.From.ToString($"F{places}")} to {setting.To.ToString($"F{places}")}.");
    }
}
