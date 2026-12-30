namespace OpenApe;

/// <summary>The settings of a port that a player may want to change. Each change is one line in the port's settings file, at once.</summary>
sealed class SettingsPage : ScrollingPage
{
    readonly Game game;
    readonly Port port;
    readonly ModQuestion question;
    readonly TableLayoutPanel left = Side("Picture and sound"), right = Side("Controls, folders and versions");
    readonly System.Windows.Forms.Timer volumeRests = new() { Interval = 300 };
    readonly List<Action> showAll = [];
    Action saveVolume = () => { };
    bool isShowing;  // what stands in the file: nobody has changed anything

    // A version that lists its settings has pages of its own for the picture and the controls. The others keep what stands here.
    readonly Button picture = TextButton("P&icture…"), controls = TextButton("&Controls…"), keys = TextButton("Change the &keys…");
    readonly List<Control> forOthers = [];
    bool hasPages;
    string program = "";  // the one that is asked
    CancellationTokenSource asking = new();
    Task<SettingList?> answer = Task.FromResult<SettingList?>(null);

    public SettingsPage(Game game, Port port, Settings settings, ModQuestion question) : base($"Settings of {game.Name}")
    {
        (this.game, this.port, this.question) = (game, port, question);
        Keys = new KeysPage(port);
        Regional = new RegionalPage(game, port);

        Heading(left, "Picture");
        picture.Click += (_, _) => Open(Picture);
        Whole(left, picture);
        int first = left.Controls.Count;
        Tick(left, "&Full screen", "picture", "full_screen");
        Choice("&Window size", "picture", "width", Sizes);
        Choice("&Detail", "picture", "scale", Details);
        Choice("Graphics card", "picture", "card", Cards);
        Tick(left, "S&how game speed in the title bar", "picture", "show_speed");
        forOthers.AddRange(left.Controls.Cast<Control>().Skip(first));
        Heading(left, "Sound");
        Volume();
        Tick(left, "&No sound", "sound", "mute");
        // They change the game a little, whichever disc it starts from. An older port has none of them.
        var fixes = Heading(left, "Game fixes");
        Tick(left, "Steady the camera on stage &entry", "game", "steady_intro", installed: true);
        Tick(left, "Shorten pauses in the Space &Station", "game", "quick_station", installed: true);
        Tick(left, "Shorten waits in h&ub and seaside (trial)", "game", "quick_transitions", installed: true);
        Tick(left, "Kei’s &jacket fix", "picture", "kei_jacket", installed: true);
        // The correction knows Kei by the parts of his model, and the Japanese disc has another model of him.
        var onlyTwo = new Label { Text = "Keeps his knees and undershirt from poking through in most poses. No change on the Japanese disc.", AutoSize = true, Margin = new Padding(19, 0, 0, 2) };
        Whole(left, onlyTwo);
        showAll.Add(() => onlyTwo.Visible = Installed("picture", "kei_jacket"));
        showAll.Add(() => fixes.Visible = Installed("picture", "kei_jacket") || new[] { "steady_intro", "quick_station", "quick_transitions" }.Any(name => Installed("game", name)));

        Heading(right, "Controller and keyboard");
        controls.Click += (_, _) => Open(Bindings);
        Whole(right, controls);
        forOthers.Add(Tick(right, "&Controller also works in the background", "controllers", "in_background"));
        keys.Click += (_, _) => Go(Keys);
        Whole(right, keys);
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
        ask.CheckedChanged += (_, _) =>
        {
            if (isShowing) return;
            try
            {
                settings.SetAsks(game, ask.Checked);
                Message.Text = "Saved.";
            }
            catch (Trouble e)
            {
                isShowing = true;
                try { ask.Checked = settings.AsksFor(game); }
                finally { isShowing = false; }
                Message.Text = $"The update setting was not saved. {e.Message} {e.Advice}";
            }
        };
        showAll.Insert(0, () =>  // independent of being able to read the port's settings
        {
            ask.Checked = settings.AsksFor(game);
            if (settings.ReadProblem is Trouble e && Message.Text == "")
                Message.Text = $"Automatic update checks are off for now. {e.Message} {e.Advice}";
        });
        Whole(right, ask);

        var both = Table(2);
        both.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 48));
        both.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 52));
        both.Dock = DockStyle.Top;
        both.Controls.Add(left, 0, 0);
        both.Controls.Add(right, 1, 0);
        // When two columns leave no room for the volume slider, put the second one below the first.
        void Arrange()
        {
            bool narrow = view.ClientSize.Width < Font.Height * 30;
            both.SuspendLayout();
            both.SetColumnSpan(left, narrow ? 2 : 1);
            both.SetCellPosition(right, narrow ? new(0, 1) : new(1, 0));
            both.SetColumnSpan(right, narrow ? 2 : 1);
            right.Margin = narrow ? new Padding(0, LogicalToDeviceUnits(12), 0, 0) : Padding.Empty;
            both.ResumeLayout();
            FitTicks(left);
            FitTicks(right);
        }
        view.ClientSizeChanged += (_, _) => Arrange();
        FontChanged += (_, _) => Arrange();
        view.Controls.Add(both);
        volumeRests.Tick += (_, _) => SaveVolume();
    }

    public KeysPage Keys { get; }
    public PicturePage Picture { get; } = new();
    public ControlsPage Bindings { get; } = new();
    public RegionalPage Regional { get; }

    public override async void Appear()
    {
        base.Appear();
        // An old version would open a window with an error for a question that it does not know. Its usual settings have no menu.
        hasPages = false;
        Try(() => hasPages = Installed("menu", "key"));
        ShowAll();
        if (Message.Text == "") Message.Text = NextStart;
        asking.Cancel();
        if (!hasPages) return;
        asking = new();
        var stop = asking.Token;
        answer = SettingList.AskAsync(program = port.Versions.Program, stop);
        if (await answer is not null || stop.IsCancellationRequested || IsDisposed) return;
        hasPages = false;
        ShowAll();
        Message.Text = "The port did not list its settings, so here are only the most important ones.";
    }

    // The answer is usually there before anybody can click.
    async void Open(OptionsPage page)
    {
        var stop = asking.Token;
        if (!answer.IsCompleted) Message.Text = "One moment, the port is listing its settings…";
        if (await answer is not SettingList list || stop.IsCancellationRequested || !Visible) return;
        Message.Text = NextStart;
        Try(() =>
        {
            page.Prepare(list, program, port.PlayerSettings);
            Go(page);
        });
    }

    void ShowAll()
    {
        isShowing = true;
        Try(() => { foreach (var show in showAll) show(); });
        isShowing = false;
        picture.Visible = controls.Visible = hasPages;
        keys.Visible = !hasPages;
        if (hasPages) foreach (var other in forOthers) other.Visible = false;
    }

    public override void LookAgain()
    {
        SaveVolume();
        ShowAll();
    }

    // The slider may just have come to rest.
    public override void Disappear()
    {
        asking.Cancel();
        SaveVolume();
    }

    void SaveVolume()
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

    CheckBox Tick(TableLayoutPanel side, string text, string section, string name, bool installed = false)
    {
        var box = new CheckBox { Text = text, AutoSize = true, Margin = new Padding(3, 2, 0, 2) };
        box.CheckedChanged += (_, _) => Set(section, name, box.Checked ? "yes" : "no");
        if (installed) showAll.Add(() => box.Visible = Installed(section, name));
        else OnlyIfThere(section, name, box);
        showAll.Add(() => box.Checked = YesOrNo(port.PlayerSettings.Get(section, name, v => YesOrNo(v) is not null)) == true);
        Whole(side, box);
        return box;
    }

    // One of several values.
    sealed record Option(string Text, Action Choose)
    {
        public override string ToString() => Text;
    }

    void Choice(string text, string section, string name, Func<(List<Option> All, int Now)> options)
    {
        var label = new Label { Text = text, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 0, 8, 0) };
        var box = ChoiceBox(text.Replace("&", ""));
        box.Margin = new Padding(3, 3, 24, 3);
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
        var sizes = PicturePage.Sizes(this, now);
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
        var number = new Label { AutoSize = true, MinimumSize = new Size(36, 20), TextAlign = ContentAlignment.MiddleRight, Anchor = AnchorStyles.Left, Margin = new Padding(0, 0, 24, 0) };
        LeaveWheelToPage(bar);
        saveVolume = () => Set("sound", "volume", $"{bar.Value}");
        bar.ValueChanged += (_, _) =>
        {
            number.Text = $"{bar.Value}%";
            volumeRests.Stop();
            if (!isShowing) volumeRests.Start();  // not every step on the way is written
        };
        OnlyIfThere("sound", "volume", label, bar, number);
        showAll.Add(() =>
        {
            bar.Value = Number(port.PlayerSettings.Get("sound", "volume", v => Number(v, 0, 100) is not null), 0, 100) ?? 80;
            number.Text = $"{bar.Value}%";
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
        string ShowFolder()
        {
            string folder = where();
            button.Enabled = folder != "";
            path.Show(folder == "" ? "Switched off" : folder, onlyName: false);
            return folder;
        }
        button.Click += (_, _) => Try(() =>
        {
            string folder = ShowFolder();
            if (folder == "") return;
            Directory.CreateDirectory(folder);  // it is not there before the first start
            TextLink.Open(this, folder);
        });
        showAll.Add(() => ShowFolder());
        right.Controls.Add(new Label { Text = text, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 0, 8, 0) }, 0, right.RowCount);
        right.Controls.Add(path, 1, right.RowCount);
        right.Controls.Add(button, 2, right.RowCount++);
    }

    async void ChooseFolder()
    {
        using var dialog = new FolderBrowserDialog { Description = $"Folder for the saves of {game.Name}", UseDescriptionForTitle = true, InitialDirectory = port.PlayerFolder };
        if (await FilePage.Folder(this, dialog) is string folder) TakeFolder(folder);
    }

    public async void TakeFolder(string folder)
    {
        left.Parent!.Enabled = false;
        Message.Text = "Copying your saves and mods…";
        string said;
        try { said = await port.ModState.ChangeFolderAsync(() => ChangeFolder(folder)); }
        catch (Trouble e) { said = $"{e.Message} {e.Advice}"; }
        catch (OperationCanceledException) when (port.ModState.Closing.IsCancellationRequested) { return; }
        if (IsDisposed) return;
        left.Parent.Enabled = true;
        if (Visible) Appear();  // another folder can have other settings
        SayAtTheEnd(said);
    }

    async Task<string> ChangeFolder(string folder)
    {
        try { return await port.TakeFolderAsync(folder); }
        catch (ProfilePermissions profile) when (Visible)
        {
            const string trust = "&Trust these settings";
            string text = "These settings let mods run program code when you play, without asking you again.\n"
                + "That code can read and change your files and use the internet. Only trust these settings if you trust the person who gave you this folder.";
            if (profile.Cards is not null) text += "\nUse saves only to keep your own settings, mods and permissions.";
            string[] answers = profile.Cards is null ? [trust] : ["Use &saves only", trust];
            var answer = await question.Ask(Go, "Trust these settings?", text, answers, code: true);
            if (answer is null || IsDisposed) return "Your saves and settings stay as they were.";
            if (answer == 0 && profile.Cards is string cards) return await port.TakeFolderAsync(cards, cardsOnly: true);
            return await port.TakeFolderAsync(folder, approved: profile);
        }
    }
}
