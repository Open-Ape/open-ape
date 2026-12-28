namespace OpenApe;

/// <summary>The settings of a port that a player may want to change. Each change is one line in the port's settings file, at once.</summary>
sealed class SettingsPage : Page
{
    readonly Game game;
    readonly Port port;
    readonly TableLayoutPanel left = Side("Picture and sound"), right = Side("Controls, folders and versions");
    readonly System.Windows.Forms.Timer volumeRests = new() { Interval = 300 };
    readonly List<Action> showAll = [];
    Action saveVolume = () => { };
    bool isShowing;  // what stands in the file: nobody has changed anything

    public SettingsPage(Game game, Port port, Settings settings) : base($"Settings of {game.Name}")
    {
        (this.game, this.port) = (game, port);
        Keys = new KeysPage(port);
        Regional = new RegionalPage(game, port);

        Heading(left, "Picture");
        Tick(left, "&Full screen", "picture", "full_screen");
        Choice("&Window size", "picture", "width", Sizes);
        Choice("&Detail", "picture", "scale", Details);
        Choice("Graphics card", "picture", "card", Cards);
        Tick(left, "S&how the speed in the title", "picture", "show_speed");
        Heading(left, "Sound");
        Volume();
        Tick(left, "&No sound", "sound", "mute");
        // They change the game a little, whichever disc it starts from. An older port has none of them.
        var fixes = Heading(left, "Game fixes");
        Tick(left, "Steady the camera on stage &entry", "game", "steady_intro", installed: true);
        Tick(left, "Shorten pauses in the Space &Station", "game", "quick_station", installed: true);
        Tick(left, "Shorten waits in h&ub and seaside (trial)", "game", "quick_transitions", installed: true);
        Tick(left, "Keep Kei’s &jacket off his knees (trial)", "picture", "kei_jacket", installed: true);
        // The correction knows Kei by the parts of his model, and the Japanese disc has another model of him.
        var onlyTwo = new Label { Text = "The jacket stays as it is with the Japanese disc.", AutoSize = true, Margin = new Padding(19, 0, 0, 2) };
        Whole(left, onlyTwo);
        showAll.Add(() => onlyTwo.Visible = Installed("picture", "kei_jacket"));
        showAll.Add(() => fixes.Visible = Installed("picture", "kei_jacket") || new[] { "steady_intro", "quick_station", "quick_transitions" }.Any(name => Installed("game", name)));

        Heading(right, "Controller and keyboard");
        Tick(right, "&Controller also works in the background", "controllers", "in_background");
        var change = TextButton("Change the &keys…");
        change.Click += (_, _) => Go(Keys);
        Whole(right, change);
        var content = Heading(right, "Voices and texts");
        var regional = TextButton("&Regional content…");
        regional.Click += (_, _) => Go(Regional);
        Whole(right, regional);
        showAll.Add(() => content.Visible = regional.Visible = RegionalContent.IsIn(port.PlayerSettings));
        Heading(right, "Saves and logs");
        Folder("Saves", () => port.PlayerSettings.Cards, "&Open");
        Folder("Logs", () => port.PlayerSettings.Logs, "O&pen");
        var another = TextButton("Use &another folder…");
        another.Click += (_, _) => ChooseFolder();
        Whole(right, another);
        Heading(right, "New versions");
        var ask = new CheckBox { Text = "Ask &GitHub at every start", AutoSize = true, Margin = new Padding(3, 2, 0, 2) };
        ask.CheckedChanged += (_, _) => { if (!isShowing) settings.SetAsks(game, ask.Checked); };
        showAll.Add(() => ask.Checked = settings.AsksFor(game));
        Whole(right, ask);

        var both = Table(2);
        both.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 48));
        both.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 52));
        both.Dock = DockStyle.Top;
        both.Controls.Add(left, 0, 0);
        both.Controls.Add(right, 1, 0);
        var view = new Panel { AutoScroll = true, Margin = Padding.Empty };
        view.Controls.Add(both);
        Fill(view);
        volumeRests.Tick += (_, _) => Disappear();
    }

    public KeysPage Keys { get; }
    public RegionalPage Regional { get; }

    public override void Appear()
    {
        base.Appear();
        isShowing = true;
        Try(() => { foreach (var show in showAll) show(); });
        isShowing = false;
        if (Message.Text == "") Message.Text = "The game reads this when it starts.";
    }

    // The slider may just have come to rest.
    public override void Disappear()
    {
        if (!volumeRests.Enabled) return;
        volumeRests.Stop();
        saveVolume();
    }

    void Set(string section, string name, string value)
    {
        if (!isShowing) Try(() => port.PlayerSettings.Set(section, name, value));
    }

    static TableLayoutPanel Side(string name)
    {
        var side = Table(3);
        side.AccessibleName = name;
        side.Dock = DockStyle.Top;
        side.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        side.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        side.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        return side;
    }

    static Label Heading(TableLayoutPanel side, string text)
    {
        var title = new Label { Text = text, AutoSize = true, Font = MainWindow.Heading(1), Margin = new Padding(0, side.Controls.Count == 0 ? 0 : 12, 0, 4) };
        Whole(side, title);
        return title;
    }

    static void Whole(TableLayoutPanel side, Control control)
    {
        side.Controls.Add(control, 0, side.RowCount++);
        side.SetColumnSpan(control, 3);
    }

    // The controls of a setting are only there if the port in use has it.
    void OnlyIfThere(string section, string name, params Control[] controls) => showAll.Add(() =>
    {
        bool has = port.PlayerSettings.Has(section, name);
        foreach (var control in controls) control.Visible = has;
    });

    // Whether the version of the port on this PC knows it. The settings of the player can be from a newer one.
    bool Installed(string section, string name) => port.PlayerSettings.Usual(section, name) is not null;

    static bool? YesOrNo(string? value) => PortSettings.Word(value) switch { "yes" => true, "no" => false, _ => null };

    static int? Number(string? text, int least, int most) => int.TryParse(text, out int n) && n >= least && n <= most ? n : null;

    void Tick(TableLayoutPanel side, string text, string section, string name, bool installed = false)
    {
        var box = new CheckBox { Text = text, AutoSize = true, Margin = new Padding(3, 2, 0, 2) };
        box.CheckedChanged += (_, _) => Set(section, name, box.Checked ? "yes" : "no");
        if (installed) showAll.Add(() => box.Visible = Installed(section, name));
        else OnlyIfThere(section, name, box);
        showAll.Add(() => box.Checked = YesOrNo(port.PlayerSettings.Get(section, name, v => YesOrNo(v) is not null)) == true);
        Whole(side, box);
    }

    // One of several values.
    sealed record Option(string Text, Action Choose)
    {
        public override string ToString() => Text;
    }

    void Choice(string text, string section, string name, Func<(List<Option> All, int Now)> options)
    {
        var label = new Label { Text = text, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 0, 8, 0) };
        var box = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Anchor = AnchorStyles.Left | AnchorStyles.Right, Margin = new Padding(3, 3, 24, 3), AccessibleName = text.Replace("&", "") };
        box.SelectedIndexChanged += (_, _) => { if (!isShowing) ((Option)box.SelectedItem!).Choose(); };
        showAll.Add(() =>
        {
            var (all, now) = options();
            box.Items.Clear();
            box.Items.AddRange([.. all]);
            box.SelectedIndex = now;
            label.Visible = box.Visible = all.Count > 1 && port.PlayerSettings.Has(section, name);
        });
        left.Controls.Add(label, 0, left.RowCount);
        left.Controls.Add(box, 1, left.RowCount++);
        left.SetColumnSpan(box, 2);
    }

    // In the form of the console's picture. The game itself makes the window wider when its own widescreen setting is on.
    (List<Option>, int) Sizes()
    {
        int Now(string name, int usual) => Number(port.PlayerSettings.Get("picture", name, v => Number(v, 120, 16384) is not null), 120, 16384) ?? usual;
        var now = new Size(Now("width", 960), Now("height", 720));
        // The port enlarges the window as Windows enlarges everything on this screen, and keeps it smaller than the screen.
        var screen = Screen.FromControl(this).WorkingArea.Size;
        var sizes = new[] { 480, 720, 960, 1080, 1200, 1440, 1800, 2160 }.Select(height => new Size(height * 4 / 3, height))
            .Where(s => LogicalToDeviceUnits(s) is var real && real.Width <= screen.Width && real.Height <= screen.Height)
            .Append(now).Distinct().OrderBy(s => s.Height).ThenBy(s => s.Width).ToList();
        return ([.. sizes.Select(s => new Option($"{s.Width} × {s.Height}", () =>
        {
            Set("picture", "width", $"{s.Width}");
            Set("picture", "height", $"{s.Height}");
        }))], sizes.IndexOf(now));
    }

    (List<Option>, int) Details()
    {
        var values = Enumerable.Range(1, 8).Select(n => $"{n}").Prepend("auto").ToList();
        string now = port.PlayerSettings.Get("picture", "scale", v => values.Contains(v.ToLowerInvariant()))?.ToLowerInvariant() ?? "auto";
        return ([.. values.Select(v => new Option(v switch { "auto" => "Automatic", "1" => "As on the console", _ => $"{v} times as fine" },
            () => Set("picture", "scale", v)))], Math.Max(0, values.IndexOf(now)));
    }

    // Only a PC with more than one has a choice.
    (List<Option>, int) Cards()
    {
        string now = port.PlayerSettings.Get("picture", "card") ?? "";
        var names = GraphicsCard.Names();
        var values = new[] { "" }.Concat(names.Length > 1 ? names : []).Append(now).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return ([.. values.Select(v => new Option(v == "" ? "The fastest" : v, () => Set("picture", "card", v)))], values.FindIndex(v => v.Equals(now, StringComparison.OrdinalIgnoreCase)));
    }

    void Volume()
    {
        var label = new Label { Text = "&Volume", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 0, 8, 0) };
        var bar = new TrackBar
        {
            Maximum = 100, TickStyle = TickStyle.None, SmallChange = 1, LargeChange = 10, AutoSize = false, Height = 28,
            Anchor = AnchorStyles.Left | AnchorStyles.Right, AccessibleName = "Volume", Margin = new Padding(0, 2, 0, 2),
        };
        var number = new Label { Size = new Size(36, 20), TextAlign = ContentAlignment.MiddleRight, Anchor = AnchorStyles.Left, Margin = new Padding(0, 0, 24, 0) };
        saveVolume = () => Set("sound", "volume", $"{bar.Value}");
        bar.ValueChanged += (_, _) =>
        {
            number.Text = $"{bar.Value}";
            volumeRests.Stop();
            if (!isShowing) volumeRests.Start();  // not every step on the way is written
        };
        OnlyIfThere("sound", "volume", label, bar, number);
        showAll.Add(() =>
        {
            bar.Value = Number(port.PlayerSettings.Get("sound", "volume", v => Number(v, 0, 100) is not null), 0, 100) ?? 80;
            number.Text = $"{bar.Value}";
        });
        left.Controls.Add(label, 0, left.RowCount);
        left.Controls.Add(bar, 1, left.RowCount);
        left.Controls.Add(number, 2, left.RowCount++);
    }

    // Where something of the player is, and a button that opens the folder.
    void Folder(string text, Func<string> where, string open)
    {
        var path = new PathLabel { Margin = new Padding(0, 6, 0, 6) };
        var button = TextButton(open);
        button.AccessibleName = $"Open the folder of the {text.ToLowerInvariant()}";
        button.Click += (_, _) => Try(() =>
        {
            Directory.CreateDirectory(where());  // it is not there before the first start
            TextLink.Open(where());
        });
        showAll.Add(() => path.Show(where(), onlyName: false));
        right.Controls.Add(new Label { Text = text, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 0, 8, 0) }, 0, right.RowCount);
        right.Controls.Add(path, 1, right.RowCount);
        right.Controls.Add(button, 2, right.RowCount++);
    }

    void ChooseFolder()
    {
        using var dialog = new FolderBrowserDialog { Description = $"Folder for the saves of {game.Name}", UseDescriptionForTitle = true, InitialDirectory = port.PlayerFolder };
        if (dialog.ShowDialog(this) == DialogResult.OK) TakeFolder(dialog.SelectedPath);
    }

    public void TakeFolder(string folder) => Try(() =>
    {
        var said = port.TakeFolder(folder);
        Appear();  // another folder can have other settings
        Message.Text = said;
    });
}
