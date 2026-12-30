using System.Runtime.InteropServices;

namespace OpenApe;

/// <summary>The keys as the settings file of the port names them.</summary>
static class KeyNames
{
    public static string MenuHint(string key) => $" While you play, {ForPeople(key)} opens the menu.";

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

    /// <summary>The name of a key as the port writes it, however it is written in the file. Nothing if no key has this name.</summary>
    public static string? Known(string name) => Enum.GetValues<Keys>().Select(Of).FirstOrDefault(known => name.Equals(known, StringComparison.OrdinalIgnoreCase));

    public static string[] In(string keys) => keys.Split([' ', '\t', ','], StringSplitOptions.RemoveEmptyEntries);

    // What stands on the buttons in the same places, as the menu of the port shows them (runtime/program/menu.cpp there). Those that are not here are called
    // the same everywhere.
    static readonly Dictionary<string, (string Sony, string Xbox, string Nintendo)> OnButtons = new()
    {
        ["cross"] = ("Cross", "A", "B"), ["circle"] = ("Circle", "B", "A"), ["square"] = ("Square", "X", "Y"), ["triangle"] = ("Triangle", "Y", "X"),
        ["l1"] = ("L1", "LB", "L"), ["r1"] = ("R1", "RB", "R"), ["l2"] = ("L2", "LT", "ZL"), ["r2"] = ("R2", "RT", "ZR"),
        ["l3"] = ("L3", "Left stick pressed", "Left stick pressed"), ["r3"] = ("R3", "Right stick pressed", "Right stick pressed"),
        ["start"] = ("Options", "Menu", "Plus"), ["select"] = ("Create", "View", "Minus"), ["home"] = ("PS", "Home", "Home"),
        ["c"] = ("C", "C", "C"), ["gl"] = ("GL", "GL", "GL"), ["gr"] = ("GR", "GR", "GR"),
    };

    /// <summary>The buttons of a controller as they are printed on this model of it.</summary>
    public static string OfButtons(string names, string model) => string.Join(", ", In(names).Select(name => (OnButtons.TryGetValue(name, out var on), model) switch
    {
        (false, _) => Capital(name), (_, "xbox") => on.Xbox, (_, "switch2") => on.Nintendo,
        (_, "dualshock4") when name == "select" => "Share",
        (_, "" or "dualshock4" or "dualsense") => on.Sony,
        _ => name switch
        {
            "cross" => "Bottom face", "circle" => "Right face", "square" => "Left face", "triangle" => "Top face", _ => on.Sony,
        },
    }));

    public static string Capital(string word) => char.ToUpperInvariant(word[0]) + word[1..];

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
