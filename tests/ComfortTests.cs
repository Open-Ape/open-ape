using System.Text;
using System.Text.Json;

namespace OpenApe.Tests;

/// <summary>The pages that are made from what the installed version says about itself.</summary>
[TestClass]
public sealed partial class ComfortTests
{
    readonly string home = Directory.CreateTempSubdirectory("comfort-launcher-").FullName;
    readonly FalseGitHub server = new();
    string FilePath => Path.Combine(home, TinyDisc.Game.Name, TinyPort.SettingsName);
    string Installed => Path.Combine(home, "ports", TinyPort.Name, "0.3.0");
    string Program => Path.Combine(Installed, TinyPort.Program);

    [TestCleanup]
    public void Clean()
    {
        server.Dispose();
        for (int tries = 0; ; tries++)
            try { Directory.Delete(home, recursive: true); return; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException && tries < 50) { Thread.Sleep(100); }
    }

    /// <param name="json">The answer of the program to the question for its settings.</param>
    /// <param name="hasMenu">Older versions have no menu, and their usual settings say nothing of one.</param>
    void Install(string? json = null, bool hasMenu = true, string version = "0.3.0")
    {
        var port = new TinyPort(version, more: new()
        {
            [TinyPort.SettingsName] = Encoding.UTF8.GetBytes(TinyPort.UsualSettings + (hasMenu ? "\n[menu]\nkey = F1\n[controller]\ncross = cross\n" : "")),
            ["settings.json"] = Encoding.UTF8.GetBytes(json ?? List()),
        });
        var archive = Path.Combine(home, port.ArchiveName);
        File.WriteAllBytes(archive, port.Archive);
        var versions = new PortFolder(Path.Combine(home, "ports", TinyPort.Name), TinyPort.Name);
        using (versions.Lock()) versions.Install(archive, null, false, new(), CancellationToken.None);
    }

    // What makes the false port a slow, failing or stubborn one.
    void Is(string what, string how = "") => File.WriteAllText(Path.Combine(Installed, what), how);

    PortSettings Own(string? text = null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        if (text is not null) File.WriteAllText(FilePath, text);
        return new(FilePath, null);
    }

    void InSettings(Func<Hand, Task> script, SystemColorMode mode = SystemColorMode.Dark) => HiddenDesktop.Run(
        () => new MainWindow([TinyDisc.Game], new Places(home, home), new GitHub(server.Address, TimeSpan.FromSeconds(1), _ => TimeSpan.Zero), null),
        async window =>
        {
            var hand = new Hand(window);
            await hand.Sees("Settings");
            hand.Follow("Settings");
            await script(hand);
        }, mode);

    static async Task Open(Hand hand, string page, string? tab = null)
    {
        await hand.Sees(page + "…");
        hand.Press(page + "…");
        await Until(() => hand.All<TabControl>().Any());
        if (tab is null) return;
        var tabs = hand.All<TabControl>().Single();
        tabs.SelectedTab = tabs.TabPages.Cast<TabPage>().Single(t => t.Text == tab);
    }

    static ComboBox Box(Hand hand, string name) => hand.All<ComboBox>().Single(c => c.AccessibleName == name);

    static string[] Offered(Hand hand, string name) => [.. Box(hand, name).Items.Cast<object>().Select(i => i.ToString()!)];

    // The button of the line whose name begins like this: "Cross, Gadget, controller"
    static KeyButton Binding(Hand hand, string meaning) => hand.All<KeyButton>().Single(b => b.Meaning.StartsWith(meaning) && b.Meaning.EndsWith("controller"));

    static KeyButton Key(Hand hand, string meaning) => hand.All<KeyButton>().Single(b => b.Meaning.StartsWith(meaning) && !b.Meaning.EndsWith("controller"));

    static void Press(KeyButton button)
    {
        button.Focus();
        button.PerformClick();
    }

    static async Task Until(Func<bool> ready)
    {
        for (int i = 0; i < 400; i++)
        {
            if (ready()) return;
            await Task.Delay(20);
        }
        Assert.Fail("No change in eight seconds.");
    }

    // Deliberately different words, limits and defaults from a released version.
    internal static string List(Func<string, string>? other = null)
    {
        var settings = new List<object>();
        void Add(string section, string name, string label, string kind, string usual, string sentence = "Try this setting.",
            int min = 0, int max = 0, string[]? choices = null, bool required = false, string when = "at once") =>
            settings.Add(new { section, name, label, sentence, kind, when, @default = usual, min, max, choices, required });
        Add("picture", "scale", "Detail level", "choice", "auto", "Draw finer edges.", choices: ["auto", "1", "3"]);
        Add("picture", "slanted", "Sloping surfaces", "tick", "no", "Keep the path in focus.");
        Add("picture", "brightness", "Brightness", "number", "90", "Make dark places easier to see.", 0, 180);
        Add("picture", "contrast", "Contrast", "number", "100", "Bring light and shade closer together.", 0, 200);
        Add("picture", "colour", "Colour", "number", "100", "Take the picture down to shades of grey.", 0, 200);
        Add("picture", "television", "Television", "choice", "none", "Try the look of a tube TV.", choices: ["none", "soft", "lines", "curved"]);
        Add("picture", "width", "Window width", "number", "960", "Choose the width.", 160, 16384);
        Add("picture", "height", "Window height", "number", "720", "Choose the height.", 120, 16384);
        Add("picture", "full_screen", "Fill the screen", "tick", "no");
        Add("picture", "card", "Graphics card", "text", "", "Choose a display device.", when: "next start");
        Add("picture", "show_speed", "Speed display", "tick", "no", when: "next start");
        Add("controllers", "player1", "Player 1", "device", "automatic", "The keyboard also works for this player.", choices: ["automatic", "none"]);
        Add("controllers", "player2", "Player 2", "device", "automatic", "Choose a second controller.", choices: ["automatic", "none"]);
        Add("controllers", "stick", "Stick response", "choice", "original", "Try direct for small movements.", choices: ["original", "direct"]);
        Add("controllers", "trigger", "Trigger point", "number", "30", "How far to pull a trigger.", 1, 255);
        Add("controllers", "rumble", "Vibration", "number", "100", "Set the strength of the motors.", 0, 100);
        Add("controllers", "swap_sticks", "Swap sticks", "tick", "no");
        Add("controllers", "dpad_stick", "Directional buttons", "choice", "none", choices: ["none", "left", "right"]);
        Add("controllers", "in_background", "Allow background input", "tick", "no");
        Add("menu", "key", "Menu key", "key", "F1", "Pause to adjust the settings.", required: true);
        Add("menu", "button", "Menu button", "choice", "automatic", choices: ["automatic", "sticks", "none", "cross", "start", "home", "touchpad", "gl", "gr"]);
        Add("menu", "text_size", "Menu text size", "number", "100", "Make the menu easier to read.", 100, 300);
        Add("speed", "key", "Speed key", "key", "Tab", "Speed up while the key is down.");
        Add("speed", "fast", "Top speed", "choice", "2", "Choose how fast to go.", choices: ["2", "4", "unlimited"]);
        Add("speed", "sound", "Sound at speed", "tick", "yes", "Listen while the pace changes.");
        string[] actions = ["cross", "circle", "square", "triangle", "up", "down", "left", "right", "l1", "r1", "l2", "r2", "l3", "r3", "start", "select"];
        string[] keys = ["K", "L", "J", "I", "T", "G", "F", "H", "Q", "E Space", "1", "3", "C", "V", "Enter", "Backspace"];
        foreach (var (i, name) in actions.Index())
        {
            var label = char.ToUpperInvariant(name[0]) + name[1..];
            bool isNeeded = name is "cross" or "circle" or "up" or "down" or "left" or "right" or "start";
            Add("controller", name, label, "buttons", name, "Does this. The menus need it.", required: isNeeded);
            Add("keys", name, label, "keys", keys[i], "Does this. The menus need it.", required: isNeeded);
        }
        Add("keys", "left_stick_up", "Left stick up", "keys", "W");
        var text = JsonSerializer.Serialize(new
        {
            keys = keys.SelectMany(k => k.Split(' ')).Concat(["W", "F1", "F2", "Tab", "Z"]),
            buttons = actions.Concat(["gl", "gr", "touchpad", "home", "mute", "c"]), settings,
        });
        return other?.Invoke(text) ?? text;
    }

    static object Pad(string id, string name = "DualSense", string model = "dualsense", string connection = "usb", string same_as = "", string[]? buttons = null,
        int[]? left = null, int[]? right = null, int l2 = 0, int r2 = 0) =>
        new { id, name, model, connection, same_as, buttons = buttons ?? [], left = left ?? [128, 128], right = right ?? [128, 128], l2, r2 };

    void Report(params object[] controllers) => Send(JsonSerializer.Serialize(new { controllers }));

    void Send(string text)
    {
        string path = Path.Combine(Installed, "controllers.json");
        File.WriteAllText(path + ".new", text);
        for (int tries = 0; ; tries++)
            try { File.Move(path + ".new", path, true); return; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException && tries < 100) { Thread.Sleep(5); }  // it is being read
    }

    int sample;

    Task Arrives(Hand hand, params object[] controllers) => Reports(hand, controllers);

    Task Tap(Hand hand, object pressed, object released) => Reports(hand, [pressed], [released]);

    // Send all edges of a tap in one write. Waiting for the UI between them can turn a tap into a hold.
    // Wait until the UI receives the exact numbered frame, even if an earlier tap ends with identical controls.
    async Task Reports(Hand hand, params object[][] frames)
    {
        var input = ((MainWindow)hand.Window).Pads;
        var stream = hand.Card.Port.Pads;
        var decode = stream.Decode;
        var lines = frames.Select(controllers => JsonSerializer.Serialize(new { controllers, sample = ++sample })).ToArray();
        var final = new TaskCompletionSource<Controller[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        stream.Decode = line =>
        {
            var pads = decode(line);
            if (line != lines[^1]) return pads;
            // Give even an empty array its own identity.
            var last = (Controller[])pads.Clone();
            final.TrySetResult(last);
            return last;
        };
        try
        {
            Send(string.Join("\n", lines));
            var expected = await final.Task.WaitAsync(TimeSpan.FromSeconds(8));
            await Until(() => input.Last == expected);
        }
        finally { stream.Decode = decode; }
    }
}
