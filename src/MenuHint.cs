namespace OpenApe;

sealed partial class Port
{
    /// <summary>
    /// The key that opens the menu in the game, or nothing if that is not certain. An older version has no menu, and a key that the game needs
    /// as well stays with the game.
    /// </summary>
    public string? MenuKey
    {
        get
        {
            try
            {
                var settings = PlayerSettings;
                if (settings.Usual("menu", "key") is null || KeyNames.Known(settings.Get("menu", "key")!) is not string key) return null;
                return settings.All("keys").Any(keys => KeyNames.In(keys).Contains(key, StringComparer.OrdinalIgnoreCase)) ? null : key;
            }
            catch (Trouble) { return null; }  // the settings cannot be read now: the port will say so
        }
    }

    // Menu::shortcut in runtime/program/menu.cpp. In automatic mode a free touchpad takes the place of the stick chord.
    public static string PadHint(PortSettings file, string model)
    {
        try
        {
            if (file.Usual("menu", "key") is null) return "";
            string button = PortSettings.Word(file.Get("menu", "button")) ?? "automatic";
            bool Free(string name) => Controller.Has(model, name) && !file.All("controller", $"controller {model}")
                .Any(line => KeyNames.In(line).Contains(name, StringComparer.OrdinalIgnoreCase));
            return button switch
            {
                "automatic" when model is "dualsense" or "dualshock4" && Free("touchpad") => " Click the touchpad for the in-game menu.",
                "automatic" or "sticks" => " Press both sticks for one second for the in-game menu.",
                "" or "none" => "",
                _ when SettingList.Token(button) && Free(button) => $" Press {KeyNames.OfButtons(button, model)} for the in-game menu.",
                _ => "",
            };
        }
        catch (Trouble) { return ""; }
    }
}
