namespace OpenApe;

/// <summary>Keys and buttons, controllers and players. The port reports what its controllers do for as long as the page is open.</summary>
sealed class ControlsPage : OptionsPage
{
    readonly ContextMenuStrip all = new();  // every button there is, for whoever has no controller at hand
    readonly Dictionary<Setting, KeyButton> bindings = [];
    readonly Dictionary<Setting, (ComboBox Box, Label Sentence)> players = [];
    readonly Dictionary<string, Dictionary<string, string>> own = [];  // for as long as the launcher runs, so that another layout can be tried in the game
    ButtonLayout layout = null!;
    ComboBox model = null!, preset = null!;
    CheckBox add = null!;
    Label explanation = null!, shownName = null!, aboutSticks = null!;
    Button common = null!;
    LiveSticks sticks = null!;
    readonly System.Windows.Forms.Timer timeout = new() { Interval = 10000 };
    KeyButton? clearing;
    KeyButton? listening;  // for the next key, or the next button of a controller
    Controller[]? connected;  // nothing as long as the port has not reported
    Controller[] Pads => connected ?? [];
    string noReport = "", shown = "";

    public ControlsPage() : base("Controls")
    {
        all.Opening += (_, e) =>
        {
            if (all.SourceControl is not KeyButton button) return;
            (all.Font, all.AccessibleName) = (Font, $"Button for {button.Meaning}");
            all.Items.Clear();
            // One that this model does not have would leave the game without it, and for the game's menus the port would then take all the usual buttons.
            foreach (var name in List.Buttons.Where(b => layout.Model is null || Controller.Has(layout.Model, b)))
                all.Items.Add(layout.Printed(name), null, (_, _) => button.Receive(name));
            all.Items.Add("None", null, (_, _) => button.Receive(""));
            e.Cancel = false;  // as it would be with an empty list
        };
        timeout.Tick += (_, _) =>
        {
            timeout.Stop();
            if (listening is { Waiting: true, IsForController: true }) listening.Stop();
        };
        Disposed += (_, _) => { timeout.Dispose(); all.Dispose(); };
    }

    protected override void Build()
    {
        layout = new ButtonLayout(List, File, Values, own);
        OnReload(() => { CancelEdit(); layout.Values = Values; });
        bindings.Clear();
        players.Clear();
        (connected, noReport) = (null, "Looking for controllers…");
        Buttons();
        Players();
        var more = Section("Menu and speed");
        foreach (var row in List.Settings.Where(s => s.Section is "menu" or "speed").OrderBy(s => s.Section == "speed"))
        {
            if (row.Kind == "key") Row(more, row.Label, row.Sentence, Binding(row));
            else Row(more, row);
        }
        OnReload(ShowButtons);
    }

    void Buttons()
    {
        int available = (FindForm()?.ClientSize.Width ?? Width) - LogicalToDeviceUnits(64) - SystemInformation.VerticalScrollBarWidth;
        bool stack = List.Settings.Where(s => s.Kind is "keys" or "buttons").SelectMany(s =>
            (s.Kind == "keys" ? KeyNames.ForPeople(layout.Value(s)) : layout.Printed(layout.Value(s))).Split(' '))
            .Any(word => TextRenderer.MeasureText(word, Font).Width + LogicalToDeviceUnits(12) > available * .27);
        var rows = Section("Buttons", stack ? [50, 50] : [46, 27, 27]);
        model = Choices("Layout for", name =>
        {
            if (Showing) return;
            layout.Model = name == "" ? null : name;
            ShowButtons();
        });
        model.Items.Add(new Item("", "All controllers"));
        foreach (var name in File.ControllerModels()) AddModel(name);
        Display(() => model.SelectedIndex = 0);
        preset = Choices("Button layout", which => { if (!Showing) Change(() => { layout.Choose(which); return Hint; }); });
        Add(rows, Caption("Layout for"));
        Add(rows, model, 1, rows.ColumnCount - 1);
        Add(rows, Caption("Button layout"));
        Add(rows, preset, 1, rows.ColumnCount - 1);
        common = TextButton("Use &common buttons");
        common.Click += (_, _) => Change(() => { layout.Inherit(); return "It has the same buttons as all others now."; });
        Whole(rows, common);
        explanation = Caption("");
        Whole(rows, explanation);
        add = new CheckBox { Text = "&Add instead of replacing", AutoSize = true, Anchor = AnchorStyles.Left };
        Whole(rows, add);

        int keyboard = rows.ColumnCount - 2;
        Add(rows, Caption("In the game"), 0, stack ? 2 : 1);
        Add(rows, Caption("Keyboard"), keyboard);
        Add(rows, Caption("Controller"), keyboard + 1);
        foreach (var action in List.Settings.Where(s => s.Kind is "buttons" or "keys").GroupBy(s => s.Name))
        {
            var row = action.First();
            string does = row.Sentence.Split(". ")[0].TrimEnd('.');
            Add(rows, Caption(row.Label + (does == "" ? "" : $" · {does}")), 0, stack ? 2 : 1);
            if (action.FirstOrDefault(s => s.Kind == "keys") is Setting key) Add(rows, Binding(key), keyboard);
            if (action.FirstOrDefault(s => s.Kind == "buttons") is Setting button) Add(rows, Binding(button), keyboard + 1);
            else rows.RowCount++;
        }
        var usual = TextButton("&Usual keys");
        usual.Click += (_, _) => Change(() => { layout.UsualKeys(); return "The usual keys are back, also for the port's menu and fast forward."; });
        Whole(rows, usual);
    }

    void AddModel(string name)
    {
        if (SettingList.Token(name) && model.Items.Cast<Item>().All(i => i.Value != name)) model.Items.Add(new Item(name, Controller.NameOf(name)));
    }

    // A change of the buttons or keys. It says what is different now.
    void Change(Func<string> edit) => Try(() =>
    {
        Rest();
        string said;
        try
        {
            layout.Values = File.ReadValues();
            said = edit();
        }
        finally { Reload(); }
        Message.Text = said;
    });

    void ShowButtons()
    {
        timeout.Stop();
        clearing = listening = null;
        foreach (var (row, button) in bindings) button.Keys = layout.Value(row);
        Display(() => Offer(preset, [.. layout.Presets.Select(p => new Item(p, p))], layout.Preset));
        common.Visible = layout.IsSpecial;
        preset.AccessibleDescription = explanation.Text = (layout.Preset == ButtonLayout.Modern
            ? $"The lower button jumps, and so does {layout.Printed("r1")}. {layout.Printed("r2")} uses the gadget of the lower button. "
                + "In the game's menus the right button says yes. "
            : "Choose an entry, then press the key or button for it. ") + "The game's hints still show the original buttons.";
    }

    // In the player's words, as in the menu of the port.
    protected override string Title(Setting row, string value) => (row.Name, value) switch
    {
        ("dpad_stick", "none") => "As usual",
        ("dpad_stick", _) => $"{base.Title(row, value)} stick",
        ("button", "sticks") => "Both sticks",
        ("button", not ("automatic" or "none")) => KeyNames.OfButtons(value, layout.InHand),
        _ => base.Title(row, value),
    };

    // A button that the game needs cannot open the menu as well.
    protected override IEnumerable<string> Offered(Setting row)
    {
        if (row.Name != "button") return base.Offered(row);
        var inUse = layout.InUse(model.Items.Cast<Item>().Select(i => i.Value == "" ? null : i.Value));
        return base.Offered(row).Where(c => !inUse.Contains(c) || c == Value(row));
    }

    KeyButton Binding(Setting row)
    {
        bool isForController = row.Kind == "buttons";
        string meaning = row.Kind == "key" ? row.Label : $"{row.Label}, {(isForController ? "controller" : "keyboard")}";
        var button = new KeyButton(row.Name, meaning, isForController ? layout.Printed : null, canClear: !row.Required)
        {
            AccessibleDescription = row.Sentence, ContextMenuStrip = isForController ? all : null,
        };
        bindings.Add(row, button);
        button.Asks += () =>
        {
            listening = button;
            string which = layout.Model is null or "other" ? "controller" : Controller.NameOf(layout.Model);
            if (isForController) timeout.Start();
            Message.Text = isForController && FindForm() is MainWindow { Pads.InUse: true }
                ? $"Press a button on the {which}. Wait: stays as it was."
                : (isForController ? $"Press a button on the {which}. The down arrow or another click shows them all. " : "Press a key. ")
                + (row.Required ? "" : "Delete clears it, ") + "Esc leaves it as it is.";
            Tabs.SelectedTab?.ScrollControlIntoView(button);
        };
        button.LeftAlone += () => { timeout.Stop(); listening = null; Message.Text = Hint; };
        button.LostFocus += (_, _) => { if (clearing == button) { clearing = null; Message.Text = Hint; } };
        button.Unknown += () => Message.Text = "The port does not know this key. Press another one, or Esc.";
        button.Pressed += name =>
        {
            all.Close();
            // An unknown name can only come from a port that knows fewer keys than this launcher.
            if (name != "" && row.Read(name, List) is null)
                Message.Text = isForController ? "The port does not know this button. Press another one or wait."
                    : "The port does not know this key. Press another one, or Esc.";
            else Change(() => layout.Assign(row, name, add.Checked && row.Kind != "key"));
        };
        return button;
    }

    void Players()
    {
        var rows = Section("Players and sticks");
        shownName = LiveLabel();
        shownName.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        shownName.Font = MainWindow.Heading(Font.SizeInPoints / DefaultFont.SizeInPoints);
        sticks = new LiveSticks();
        aboutSticks = Caption("Move the sticks to try them. Inside the dotted ring the game does nothing.");
        var tab = (TabPage)rows.Parent!;
        tab.ClientSizeChanged += (_, _) => sticks.Height = Math.Clamp(tab.ClientSize.Height - 8, Font.Height * 3, Font.Height * 6);  // to be seen as a whole
        Whole(rows, shownName);
        Whole(rows, sticks);
        Whole(rows, aboutSticks);
        foreach (var row in List.Settings.Where(s => s.Section == "controllers").OrderBy(s => s.Name == "in_background"))
        {
            if (row.Kind != "device") { Row(rows, row); continue; }
            var box = Choices(row.Label, id => Give(row, id));
            players.Add(row, (box, Row(rows, row.Label, row.Sentence, box)));
        }
        OnReload(ShowPlayers);
        OnReload(ShowSticks);

        void Give(Setting row, string id)
        {
            if (Showing) return;
            // The port would leave the second one without a controller.
            if (row.Choices!.Contains(id) || players.All(p => p.Key == row || (p.Value.Box.SelectedItem as Item)?.Value != id)) Save(row, id, players[row].Box.Text);
            else
            {
                ShowPlayers();
                Message.Text = "The other player has this controller. Choose another one, or change that first.";
            }
        }
    }

    // Two of a kind have numbers, the same as in the menu of the port. Which one is which can be seen by pressing a button on it.
    string NameOf(Controller pad)
    {
        var same = Pads.Where(c => c.Kind == pad.Kind).ToList();
        return pad.Kind + (same.Count > 1 ? $" {same.IndexOf(pad) + 1}" : "") + pad.Way;
    }

    void ShowPlayers() => Display(() =>
    {
        CancelEdit();  // the lists can be other ones now
        foreach (var (row, (box, sentence)) in players)
        {
            string chosen = Value(row);
            var items = row.Choices!.Select(c => new Item(c, Title(row, c))).Concat(Pads.Select(c => new Item(c.Id, NameOf(c)))).ToList();
            bool isMissing = items.All(i => i.Value != chosen);
            if (isMissing) items.Add(new Item(chosen, Controller.NameFrom(chosen) + (connected is null ? "" : " (not connected)")));
            Offer(box, [.. items], chosen);
            // The menu of the port says the same (Menu::about in runtime/program/menu.cpp there).
            box.AccessibleDescription = sentence.Text = chosen switch
            {
                "automatic" => row.Sentence,
                "none" when row.Name != "player1" => "Nobody. Good for a controller that shows up twice.",
                "none" => "Only the keyboard." + (players.Any(p => p.Key != row && Value(p.Key) == "none") ? "" : " Your controller is player 2 then."),
                _ when isMissing && connected is not null => "It is not connected. Until it is back, the next controller that you use takes this place.",
                _ => "Only this controller. While it is not there, any other one works.",
            };
        }
    });

    void ShowSticks()
    {
        var pad = Pads.FirstOrDefault(c => c.Id == shown) ?? Pads.FirstOrDefault();
        shown = pad?.Id ?? "";
        string name = pad is not null ? NameOf(pad) : connected is null ? noReport : "No controller is connected. It appears here as soon as you plug it in or turn it on.";
        if (shownName.Text != name) (shownName.Text, sticks.Visible, aboutSticks.Visible) = (name, pad is not null, pad is not null);
        // The rings are those of the port (dead_zone in platform/layout.cpp there).
        sticks.Update(pad, List.Find("controllers", "stick") is Setting stick && Value(stick) == "direct" ? 10 : 45,
            List.Find("controllers", "trigger") is Setting trigger ? int.Parse(Value(trigger)) : 1);
    }

    // On the window's thread, up to sixty times a second while a stick moves. The lists are only made again when a controller comes or goes.
    public override bool ShowsControllers => true;
    public override string? AskedModel => listening is { IsForController: true } ? layout.Model : null;
    public override bool ConfirmsSliders => true;

    public override void Report(Controller[]? now, Controller? pressed = null)
    {
        if (now is null) { NoReport(); return; }
        var before = connected;
        connected = now;
        if (before is null || !now.Select(c => (c.Id, c.Kind, c.Way)).SequenceEqual(before.Select(c => (c.Id, c.Kind, c.Way))))
        {
            foreach (var pad in now) AddModel(pad.Model);
            ShowPlayers();
        }
        // The controller in the hands of the player is the one to show: the last one with a press, or the first one that moves after all of them were at rest.
        if (pressed is not null) shown = pressed.Id;
        else if (before?.Any(c => c.IsUsed) != true && now.FirstOrDefault(c => c.IsUsed) is Controller used) shown = used.Id;
        ShowSticks();
        // The buttons are called as on this controller. Not while one is asked for: that would end the question.
        if (listening is null && now.FirstOrDefault(c => c.Id == shown)?.Model is string model && model != layout.InHand)
        {
            layout.InHand = model;
            LookAgain();
        }
    }

    public override bool Captures(PadPress press)
    {
        string button = press.Action;
        var previous = clearing;
        clearing = null;
        if (previous is not null) Message.Text = Hint;
        if (listening is not null)
        {
            if (listening.IsForController && (layout.Model is null || layout.Model == press.Model))
            {
                // A button being assigned is never also a command to the launcher.
                if (!press.Stick)
                {
                    layout.InHand = press.Model;
                    listening.Receive(press.Button);
                }
            }
            else if (button == "circle") listening.Stop();
            return true;
        }
        if (button == "left" && !press.Stick && FindForm()?.ActiveControl is KeyButton { CanClear: true, Keys.Length: > 0 } key)
        {
            if (previous == key) key.Receive("");
            else
            {
                clearing = key;
                Message.Text = $"Press Left again to clear {key.Meaning}.";
            }
            return true;
        }
        return false;
    }

    void CancelEdit()
    {
        if (Visible && FindForm() is MainWindow window) window.Pads.CancelEdit();
    }

    public override void EditHint(string? model)
    {
        string On(string button) => PadPress.Printed(button, model!);
        Message.Text = model is null ? Hint : $"Up and Down choose, {On("cross")} takes it, {On("circle")} leaves it as it was.";
    }

    public override void AcceptEdit() => Rest();

    void NoReport()
    {
        (connected, noReport) = (null, "The controllers cannot be shown at the moment. Open this page again to try once more.");
        ShowPlayers();
        ShowSticks();
    }
}
