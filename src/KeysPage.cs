using System.ComponentModel;

namespace OpenApe;

/// <summary>Which key of the keyboard is which button of the controller.</summary>
sealed class KeysPage : Page
{
    // As the port calls them in its settings file (platform/keyboard.cpp there), in the order in which they are shown.
    static readonly (string Setting, string Meaning)[][] Columns =
    [
        [("cross", "Cross"), ("circle", "Circle"), ("square", "Square"), ("triangle", "Triangle"), ("l1", "L1"), ("r1", "R1"), ("l2", "L2"), ("r2", "R2"), ("start", "Start")],
        [("up", "Up"), ("down", "Down"), ("left", "Left"), ("right", "Right"), ("l3", "L3"), ("r3", "R3"), ("select", "Select"), ("slowly", "Walk slowly")],
        [("left_stick_up", "Left stick up"), ("left_stick_down", "Left stick down"), ("left_stick_left", "Left stick left"), ("left_stick_right", "Left stick right"),
            ("right_stick_up", "Right stick up"), ("right_stick_down", "Right stick down"), ("right_stick_left", "Right stick left"), ("right_stick_right", "Right stick right")],
    ];

    readonly Port port;
    readonly List<KeyButton> buttons = [];

    public KeysPage(Port port) : base("Keys")
    {
        this.port = port;
        var all = Table(6);
        all.Dock = DockStyle.Top;
        for (int column = 0; column < Columns.Length; column++)
        {
            all.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            all.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33));
            for (int row = 0; row < Columns[column].Length; row++)
            {
                var (setting, meaning) = Columns[column][row];
                var button = new KeyButton(setting, meaning) { TabIndex = buttons.Count };
                button.Asks += () => Message.Text = $"Press the key for {meaning}. Esc leaves it as it is, Delete takes it away.";
                button.LeftAlone += () => Message.Text = "It stays as it was.";
                button.Unknown += () => Message.Text = "The port does not know this key. Press another one, or Esc.";
                button.Pressed += key => Give(button, key);
                buttons.Add(button);
                all.Controls.Add(new Label { Text = meaning, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(column == 0 ? 0 : 8, 0, 4, 0) }, column * 2, row);
                all.Controls.Add(button, column * 2 + 1, row);
            }
        }
        var usual = TextButton("&Usual keys");
        usual.Margin = new Padding(3, 1, 6, 1);
        usual.Anchor = AnchorStyles.Right;
        usual.TabIndex = buttons.Count;
        usual.Click += (_, _) => UseUsual();
        all.Controls.Add(usual, 4, 8);
        all.SetColumnSpan(usual, 2);
        var view = new Panel { AutoScroll = true, Margin = Padding.Empty };
        view.Controls.Add(all);
        Fill(view);
    }

    public override void Appear()
    {
        base.Appear();
        Message.Text = "Choose a button, then press the key for it.";
        Try(() => { foreach (var button in buttons) button.Keys = port.PlayerSettings.Get("keys", button.Setting) ?? ""; });
    }

    // Two buttons of the controller with the same key are seldom meant, so the other one gives it up.
    void Give(KeyButton to, string key) => Try(() =>
    {
        string said = key == "" ? $"{to.Meaning} has no key now." : $"{to.Meaning} is {KeyNames.ForPeople(key)} now.";
        foreach (var other in buttons.Where(b => b != to && key != "" && KeyNames.In(b.Keys).Contains(key, StringComparer.OrdinalIgnoreCase)))
        {
            var rest = string.Join(' ', KeyNames.In(other.Keys).Where(k => !k.Equals(key, StringComparison.OrdinalIgnoreCase)));
            port.PlayerSettings.Set("keys", other.Setting, rest);
            other.Keys = rest;
            said += rest == "" ? $" {other.Meaning} has none any more." : $" {other.Meaning} is still {KeyNames.ForPeople(rest)}.";
        }
        port.PlayerSettings.Set("keys", to.Setting, key);
        to.Keys = key;
        Message.Text = said;
    });

    void UseUsual() => Try(() =>
    {
        foreach (var button in buttons)
            if (port.PlayerSettings.Usual("keys", button.Setting) is string usual && usual != port.PlayerSettings.Get("keys", button.Setting))
                port.PlayerSettings.Set("keys", button.Setting, usual);
        Appear();
        Message.Text = "The usual keys are back.";
    });
}

/// <summary>Shows the key for something. When it is pressed, the next key of the keyboard takes that place, or the next button of a controller.</summary>
sealed class KeyButton : Button
{
    readonly Func<string, string>? ofButtons;
    string keys = "";
    bool isWaiting;

    /// <param name="ofButtons">Only for a controller: what its buttons are called.</param>
    public KeyButton(string setting, string meaning, Func<string, string>? ofButtons = null, bool canClear = false)
    {
        (Setting, Meaning, this.ofButtons, CanClear) = (setting, meaning, ofButtons, canClear);
        (AutoSize, AutoSizeMode, MinimumSize) = (true, AutoSizeMode.GrowAndShrink, new Size(0, 27));
        UseMnemonic = false;
        Anchor = AnchorStyles.Left | AnchorStyles.Right;
        Margin = new Padding(3, 1, 6, 1);
        Click += (_, _) =>
        {
            if (isWaiting && IsForController) ShowList();
            else { isWaiting = true; Say(); Asks?.Invoke(); }
        };
        LostFocus += (_, _) => { if (isWaiting) Stop(); };
    }

    public string Setting { get; }

    public string Meaning { get; }

    public bool Waiting => isWaiting;

    public bool CanClear { get; }

    public bool IsForController => ofButtons is not null;

    /// <summary>As in the settings file: several names with blanks between them, or none.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string Keys
    {
        get => keys;
        set { (keys, isWaiting) = (value, false); Say(); }
    }

    public event Action? Asks, LeftAlone, Unknown;
    public event Action<string>? Pressed;

    /// <summary>A button of a controller has been pressed or chosen for this.</summary>
    public void Receive(string name) => Pressed?.Invoke(name);

    void Say()
    {
        string what = IsForController ? "button" : "key";
        Text = isWaiting ? $"Press a {what}" : keys == "" ? "–" : (ofButtons ?? KeyNames.ForPeople)(keys);
        AccessibleName = $"{Meaning}: {(keys == "" && !isWaiting ? $"no {what}" : Text)}";
    }

    /// <summary>Nothing is pressed for it, and everything stays as it is.</summary>
    public void Stop()
    {
        isWaiting = false;
        Say();
        LeftAlone?.Invoke();
    }

    // Windows Forms writes a long text on several lines, but only asks for the height of one.
    public override Size GetPreferredSize(Size proposed)
    {
        var size = base.GetPreferredSize(Size.Empty);
        if (proposed.Width <= 0 || proposed.Width >= size.Width) return size;
        var line = TextRenderer.MeasureText(Text, Font);
        var room = new Size(Math.Max(1, proposed.Width - size.Width + line.Width), int.MaxValue);
        return new Size(proposed.Width, size.Height - line.Height + TextRenderer.MeasureText(Text, Font, room, TextFormatFlags.WordBreak).Height);
    }

    // For whoever has no controller at hand.
    void ShowList() => ContextMenuStrip?.Show(this, new Point(0, Height));

    // Every key comes here first, also those that would otherwise move the focus or press a button.
    protected override bool ProcessCmdKey(ref Message message, Keys key)
    {
        if (!isWaiting) return base.ProcessCmdKey(ref message, key);
        const int keyDown = 0x100;
        if (message.Msg != keyDown) return true;
        var pressed = KeyNames.Side((Keys)message.WParam, (int)(message.LParam >> 16) & 0x1FF);
        if (pressed == System.Windows.Forms.Keys.Escape) Stop();
        else if (pressed == System.Windows.Forms.Keys.Delete) Pressed?.Invoke("");
        else if (IsForController)
        {
            if (pressed != System.Windows.Forms.Keys.Down) return base.ProcessCmdKey(ref message, key);
            ShowList();
        }
        else if (KeyNames.Of(pressed) is string name) Pressed?.Invoke(name);
        else Unknown?.Invoke();
        return true;
    }
}
