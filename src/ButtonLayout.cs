namespace OpenApe;

/// <summary>Which keys and which buttons of a controller do what in the game. A model of controller can have lines of its own where it differs from the others.</summary>
/// <param name="own">What the player had made before one of the ready layouts took its place, by part of the file and name of the button.</param>
sealed class ButtonLayout(SettingList list, PortSettings file, PortSettings.Lookup values, Dictionary<string, Dictionary<string, string>> own)
{
    public const string Usual = "Usual", Modern = "Like modern games", Own = "My own";

    readonly Setting[] buttons = [.. list.Settings.Where(s => s.Kind == "buttons")];
    readonly Setting[] keys = [.. list.Settings.Where(s => s.Kind == "keys")];
    readonly Setting[] shortcuts = [.. list.Settings.Where(s => s.Kind == "key")];

    /// <summary>What stands in the file. A change begins with the newest state of it.</summary>
    public PortSettings.Lookup Values { get; set; } = values;

    /// <summary>The model whose buttons are shown and changed, or nothing for the layout that counts for all.</summary>
    public string? Model { get; set; }

    /// <summary>The model that the player has in the hands, or nothing yet.</summary>
    public string InHand { get; set; } = "";

    string Section => Model is null ? "controller" : $"controller {Model}";

    /// <summary>What the player reads on the buttons.</summary>
    public string Printed(string names) => KeyNames.OfButtons(names, Model ?? InHand);

    public string Value(Setting row) => row.Kind switch
    {
        "key" => list.Shortcut(Values, row), "buttons" => InGame(row, Model), _ => list.Value(Values, row),
    };

    // A line for all controllers can name a button that this model does not have. If the game's menus need it, the port gives the model the usual
    // buttons instead of all these lines (usable in platform/layout.cpp there).
    bool IsUsable(string? model) => model is null || buttons.All(s => !s.Required || KeyNames.In(list.Value(Values, s, model)).Any(b => Controller.Has(model, b)));

    string InGame(Setting row, string? model) => IsUsable(model) ? list.Value(Values, row, model) : row.Default;

    // The lower button jumps, as almost everywhere today. R2 gets the gadget that lies there. R1 still jumps as well, while the right thumb swings a gadget.
    // The menu of the port has the same (modern in runtime/program/menu.cpp there).
    static string ModernValue(Setting s) => s.Name switch { "cross" => "r2", "r2" => "cross", _ => s.Default };

    public string Preset => buttons.All(s => Value(s) == s.Default) ? Usual : buttons.All(s => Value(s) == ModernValue(s)) ? Modern : Own;

    /// <summary>The layouts to choose from. The player's own is one of them as soon as there is one.</summary>
    public string[] Presets => Preset == Own || own.ContainsKey(Section) ? [Usual, Modern, Own] : [Usual, Modern];

    // What the player has made can be chosen again later.
    void Keep()
    {
        if (Preset == Own) own[Section] = buttons.ToDictionary(s => s.Name, Value);
    }

    public void Choose(string preset)
    {
        Keep();
        var changes = buttons.ToDictionary(s => s, s => preset switch { Own => own[Section].GetValueOrDefault(s.Name, s.Default), Modern => ModernValue(s), _ => s.Default });
        CheckMenu(changes);
        Write(changes);
    }

    /// <summary>Whether this model has buttons of its own.</summary>
    public bool IsSpecial => Model is not null && buttons.Any(s => Values(Section, s.Name, _ => true) is not null);

    public void Inherit()
    {
        Keep();
        CheckMenu(null);
        file.SetAll(buttons.Select(s => (Section, s.Name, (string?)null)));
    }

    // Check what the port will actually use, including fallback when this model lacks a required button.
    void CheckMenu(Dictionary<Setting, string>? preset)
    {
        if (list.Find("menu", "button") is not Setting menu) return;
        string reserved = Value(menu) is "automatic" ? "touchpad" : Value(menu);
        string? After(string section, string name, Func<string, bool> valid) =>
            section == Section && list.Find("controller", name) is Setting row ? preset?[row] : Values(section, name, valid);
        var proposed = new ButtonLayout(list, file, After, own);
        if (proposed.InUse(Model is null ? file.ControllerModels().Cast<string?>().Prepend(null) : [Model]).Contains(reserved))
            throw new Trouble($"{Printed(reserved)} opens the port's menu.", "Choose another one, or change that first.");
    }

    /// <summary>Also the keys of the port itself, or one of them could be in the way.</summary>
    public void UsualKeys() => Write(keys.Concat(shortcuts).ToDictionary(s => s, s => s.Default));

    /// <summary>The buttons that the game needs, on any of these models.</summary>
    public HashSet<string> InUse(IEnumerable<string?> models) =>
        [.. models.SelectMany(model => buttons.SelectMany(s => KeyNames.In(InGame(s, model))))];

    /// <summary>Gives a key or a button to a line, or takes away what it has if there is no name.</summary>
    /// <returns>What is different now, also in other lines.</returns>
    public string Assign(Setting row, string name, bool add)
    {
        if (row.Kind == "keys") MustBeFree(name, shortcuts);
        if (row.Kind == "key") MustBeFree(name, keys.Concat(shortcuts).Where(s => s != row));
        if (row.Kind == "buttons" && list.Find("menu", "button") is Setting menu && Value(menu) is var opens && name == (opens == "automatic" ? "touchpad" : opens))
            throw new Trouble($"{Printed(name)} opens the port's menu.", "Choose another one, or change that first.");
        var old = KeyNames.In(Value(row));
        var changes = new Dictionary<Setting, string> { [row] = add && name != "" ? string.Join(' ', old.Append(name).Distinct()) : name };
        foreach (var other in row.Kind switch { "keys" => keys, "buttons" => buttons, _ => [] })
        {
            var held = KeyNames.In(Value(other));
            if (other == row || !held.Contains(name)) continue;
            // One for one: the two change places, so that a line which the menus need never has to be without.
            changes[other] = !add && held.Length == 1 && old is [var one] && one != name ? one : string.Join(' ', held.Where(k => k != name));
        }
        Write(changes);
        return string.Join(' ', changes.Select(c => $"{c.Key.Label} " + (row.Kind == "buttons", c.Value) switch
        {
            (true, "") => "has no button now.", (false, "") => "has no key now.",
            (true, _) => $"is {Printed(c.Value)} now.", _ => $"is {KeyNames.ForPeople(c.Value)} now.",
        }));
    }

    // The game and the port itself cannot both use a key.
    void MustBeFree(string key, IEnumerable<Setting> of)
    {
        if (of.FirstOrDefault(s => KeyNames.In(Value(s)).Contains(key)) is Setting holder)
            throw new Trouble($"{KeyNames.ForPeople(key)} is already used for \"{holder.Label}\".", "Choose another one, or change that first.");
    }

    void Write(Dictionary<Setting, string> changes)
    {
        // As long as the port does not take the lines of this model, one more would change nothing. So all that the page shows goes into the file.
        if (!IsUsable(Model) && changes.Keys.Any(s => s.Kind == "buttons"))
            changes = buttons.ToDictionary(s => s, s => changes.GetValueOrDefault(s, s.Default));
        var edits = new List<(string, string, string?)>();
        foreach (var (row, value) in changes)
        {
            if ((row.Kind == "buttons" ? list.Value(Values, row, Model) : Value(row)) == value) continue;
            if (row.Required && value == "")
                throw new Trouble($"{row.Label} needs a {(row.Kind == "buttons" ? "button" : "key")}{(row.Kind == "key" ? "" : " for the game's menus")}.", "It stays as it was.");
            if (row.Kind == "buttons") edits.Add((Section, row.Name, Model is not null && value == list.Value(Values, row) ? null : value));
            else edits.Add((row.Section, row.Name, value));
        }
        file.SetAll(edits);
    }
}
