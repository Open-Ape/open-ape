using System.ComponentModel;
using System.Runtime.InteropServices;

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

/// <summary>Shows the key for something. When it is pressed, the next key of the keyboard takes that place.</summary>
sealed class KeyButton : Button
{
    string keys = "";
    bool isWaiting;

    public KeyButton(string setting, string meaning)
    {
        (Setting, Meaning) = (setting, meaning);
        AutoEllipsis = true;
        UseMnemonic = false;
        Height = 27;
        Anchor = AnchorStyles.Left | AnchorStyles.Right;
        Margin = new Padding(3, 1, 6, 1);
        Click += (_, _) => { isWaiting = true; Say(); Asks?.Invoke(); };
        LostFocus += (_, _) => { if (isWaiting) Stop(); };
    }

    public string Setting { get; }

    public string Meaning { get; }

    /// <summary>As in the settings file: several names with blanks between them, or none.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string Keys
    {
        get => keys;
        set { (keys, isWaiting) = (value, false); Say(); }
    }

    public event Action? Asks, LeftAlone, Unknown;
    public event Action<string>? Pressed;

    void Say()
    {
        Text = isWaiting ? "Press a key" : keys == "" ? "–" : KeyNames.ForPeople(keys);
        AccessibleName = $"{Meaning}: {(isWaiting ? "press a key" : keys == "" ? "no key" : Text)}";
    }

    void Stop()
    {
        isWaiting = false;
        Say();
        LeftAlone?.Invoke();
    }

    // Every key comes here first, also those that would otherwise move the focus or press a button.
    protected override bool ProcessCmdKey(ref Message message, Keys key)
    {
        if (!isWaiting) return base.ProcessCmdKey(ref message, key);
        const int keyDown = 0x100;
        if (message.Msg != keyDown) return true;
        var pressed = KeyNames.Side((Keys)message.WParam, (int)(message.LParam >> 16) & 0x1FF);
        if (pressed == System.Windows.Forms.Keys.Escape) Stop();
        else if (pressed == System.Windows.Forms.Keys.Delete) Pressed?.Invoke("");
        else if (KeyNames.Of(pressed) is string name) Pressed?.Invoke(name);
        else Unknown?.Invoke();
        return true;
    }
}

/// <summary>The keys as the settings file of the port names them.</summary>
static class KeyNames
{
    static readonly Dictionary<Keys, string> Names = new()
    {
        [Keys.Up] = "Up", [Keys.Down] = "Down", [Keys.Left] = "Left", [Keys.Right] = "Right", [Keys.Enter] = "Enter", [Keys.Space] = "Space",
        [Keys.Back] = "Backspace", [Keys.Tab] = "Tab", [Keys.Escape] = "Escape", [Keys.LShiftKey] = "LeftShift", [Keys.RShiftKey] = "RightShift",
        [Keys.LControlKey] = "LeftCtrl", [Keys.RControlKey] = "RightCtrl", [Keys.CapsLock] = "CapsLock", [Keys.Insert] = "Insert", [Keys.Delete] = "Delete",
        [Keys.Home] = "Home", [Keys.End] = "End", [Keys.PageUp] = "PageUp", [Keys.PageDown] = "PageDown",
        [Keys.Add] = "NumPlus", [Keys.Subtract] = "NumMinus", [Keys.Multiply] = "NumTimes", [Keys.Divide] = "NumDivide", [Keys.Decimal] = "NumPoint",
        [Keys.Oemcomma] = "Comma", [Keys.OemPeriod] = "Period", [Keys.OemMinus] = "Minus", [Keys.Oemplus] = "Plus",
        [Keys.Oem1] = "Semicolon", [Keys.Oem2] = "Slash", [Keys.Oem3] = "Backquote", [Keys.Oem4] = "LeftBracket", [Keys.Oem5] = "Backslash",
        [Keys.Oem6] = "RightBracket", [Keys.Oem7] = "Quote", [Keys.Oem102] = "Angle",
    };

    public static string? Of(Keys key) => key switch
    {
        >= Keys.A and <= Keys.Z or >= Keys.D0 and <= Keys.D9 => $"{(char)key}",
        >= Keys.NumPad0 and <= Keys.NumPad9 => $"Num{key - Keys.NumPad0}",
        >= Keys.F1 and <= Keys.F12 => $"F{key - Keys.F1 + 1}",
        _ => Names.GetValueOrDefault(key),
    };

    public static string[] In(string keys) => keys.Split([' ', '\t', ','], StringSplitOptions.RemoveEmptyEntries);

    /// <summary>LeftShift is Left Shift. A key with a sign that lies elsewhere in other countries is called as on this keyboard.</summary>
    public static string ForPeople(string keys) => string.Join(", ", In(keys).Select(name =>
    {
        var key = Names.FirstOrDefault(n => n.Value.Equals(name, StringComparison.OrdinalIgnoreCase)).Key;
        const uint toSign = 2;
        if (key is >= Keys.Oem1 and <= Keys.Oem102 && (char)MapVirtualKeyW((uint)key, toSign) is > ' ' and var sign) return $"{char.ToUpperInvariant(sign)}";
        return string.Concat(name.Select((c, i) => i > 0 && char.IsUpper(c) ? $" {c}" : $"{c}"));
    }));

    /// <summary>Windows reports both Shift keys as the same one. Where the key lies tells which one it is.</summary>
    public static Keys Side(Keys key, int place)
    {
        const uint toKeyWithSide = 3;
        const int extended = 0x100;
        return key switch
        {
            Keys.ShiftKey => (Keys)MapVirtualKeyW((uint)place & 0xFF, toKeyWithSide),
            Keys.ControlKey => (place & extended) != 0 ? Keys.RControlKey : Keys.LControlKey,
            _ => key,
        };
    }

    [DllImport("user32")]
    static extern uint MapVirtualKeyW(uint code, uint kind);
}
