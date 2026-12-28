namespace OpenApe;

/// <summary>How the picture of the game looks, and the window that it is in.</summary>
sealed class PicturePage() : OptionsPage("Picture")
{
    protected override void Build()
    {
        var look = Section("Detail and color");
        var window = Section("Window");
        var inLook = new List<Setting>();
        // The correction of the jacket stands with the other ones, on the page with all settings.
        foreach (var row in List.Settings.Where(s => s.Section == "picture" && s.Name != "kei_jacket"))
        {
            if (row.Name == "width" && List.Find("picture", "height") is Setting height) WindowSize(window, row, height);
            else if (row.Name == "card") Cards(window, row);
            else if (row.Name is "full_screen" or "show_speed") Row(window, row);
            else if (row.Name != "height" && Row(look, row)) inLook.Add(row);
        }
        var usual = TextButton(UsualValues);
        usual.Click += (_, _) => Save(inLook.Select(s => (s.Section, s.Name, (string?)s.Default)), "The picture is as usual again.");
        Whole(look, usual);
    }

    void WindowSize(TableLayoutPanel window, Setting width, Setting height)
    {
        var box = Choices("Window size", size =>
        {
            if (!Showing && size.Split(' ') is [var across, var down])
                Save([(width.Section, width.Name, across), (height.Section, height.Name, down)], $"Window size: {across} × {down} now.");
        });
        OnReload(() =>
        {
            var now = new Size(int.Parse(Value(width)), int.Parse(Value(height)));
            Offer(box, [.. Sizes(this, now).Select(s => new Item($"{s.Width} {s.Height}", $"{s.Width} × {s.Height}"))], $"{now.Width} {now.Height}");
        });
        Row(window, "Window size", "It gets wider by itself when you turn on widescreen in the game's own options.", box);
    }

    /// <summary>
    /// The sizes of the window that a player may want, in the form of the console's picture, and the one that is chosen now. The port enlarges
    /// the window as Windows enlarges everything on this screen, and keeps it smaller than the screen.
    /// </summary>
    public static List<Size> Sizes(Control page, Size now)
    {
        var screen = Screen.FromControl(page).WorkingArea.Size;
        return [.. new[] { 480, 720, 960, 1080, 1200, 1440, 1800, 2160 }.Select(height => new Size(height * 4 / 3, height))
            .Where(s => page.LogicalToDeviceUnits(s) is var real && real.Width <= screen.Width && real.Height <= screen.Height)
            .Append(now).Distinct().OrderBy(s => s.Height).ThenBy(s => s.Width)];
    }

    // Only a PC with more than one has a choice.
    void Cards(TableLayoutPanel window, Setting row)
    {
        var names = GraphicsCard.Names();
        if (names.Length < 2 && Value(row) == "") return;
        static string Called(string card) => card.ToLowerInvariant() switch { "" => "Automatic", "processor" => "Processor (slow)", _ => card };
        var box = Choices(row.Label, name => Save(row, name, Called(name)));
        OnReload(() =>
        {
            var now = Value(row);
            now = names.FirstOrDefault(n => n.Equals(now, StringComparison.OrdinalIgnoreCase)) ?? now;
            Offer(box, [.. names.Prepend("").Append(now).Distinct().Select(v => new Item(v, Called(v)))], now);
        });
        Row(window, row.Label, row.Sentence, box);
    }
}
