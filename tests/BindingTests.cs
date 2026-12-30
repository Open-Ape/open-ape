using System.Text.Json;

namespace OpenApe.Tests;

public sealed partial class ComfortTests
{
    [TestMethod]
    public void PhysicalNavigationDoesNotFollowTheChangedLayout()
    {
        Install();
        void Holds(params string[] buttons) => Report(Pad("dualsense:1", buttons: buttons));
        Holds("circle");
        InSettings(async hand =>
        {
            await Open(hand, "Controls");
            await Until(() => Offered(hand, "Layout for").Length == 2);
            hand.Choose("Button layout", "Like modern games");
            Binding(hand, "Cross").Focus();
            Holds("cross");
            await hand.Sees("Press a button");
            var legend = ((MainWindow)hand.Window).Legend;
            Assert.AreEqual("Press the button to assign", legend.AccessibleName);
            Holds("gl");
            await hand.Sees("Cross is GL now.");
            Assert.AreEqual("gl", Own().Get("controller", "cross"));
            Assert.Contains("Circle Back", legend.AccessibleName!);

            async Task Goes(string press, Func<bool> there)
            {
                await Tap(hand, Pad("dualsense:1", buttons: [press]), Pad("dualsense:1"));
                await Until(there);
            }
            await Goes("left", () => hand.Focused == Key(hand, "Cross"));
            await Goes("right", () => hand.Focused == Binding(hand, "Cross"));
            await Goes("down", () => hand.Focused == Binding(hand, "Circle"));
            await Goes("up", () => hand.Focused == Binding(hand, "Cross"));
            await Goes("r1", () => hand.All<TabControl>().Single().SelectedIndex == 1);
            await Goes("l1", () => hand.All<TabControl>().Single().SelectedIndex == 0);
            hand.All<TabControl>().Single().Focus();
            await Goes("left", () => hand.All<TabControl>().Single().SelectedIndex == 2);
            // While a key is asked for, no controller changes anything, also not one with other names on its buttons. The right button only ends the question.
            hand.All<TabControl>().Single().SelectedIndex = 0;
            var key = Key(hand, "Circle");
            key.Focus();
            await Goes("cross", () => key.Text == "Press a key");
            foreach (var press in new[] { Array.Empty<string>(), ["down"] })
                await Arrives(hand, Pad("dualsense:1"), Pad("xbox:1", "Xbox controller", "xbox", "other", buttons: press));
            Assert.AreEqual(("Press a key", key), (key.Text, hand.Focused));
            await Goes("circle", () => key.Text == "L");
            Assert.IsTrue(hand.All<TabControl>().Any());
            await Arrives(hand, Pad("dualsense:1"));
            Holds("circle");
            await hand.Sees("Controls…");
            Assert.HasCount(1, Asked, "The launcher still needs the controller on Settings.");
            await Open(hand, "Controls");
            await Until(() => Offered(hand, "Layout for").Length == 2);
            Assert.AreEqual("GL", Binding(hand, "Cross").Text);
        });
        Assert.IsTrue(SpinWait.SpinUntil(() => File.Exists(Path.Combine(Installed, "closed")), TimeSpan.FromSeconds(3)));
    }

    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void LayoutChangesCannotTakeTheMenuButton(bool model, bool inherit)
    {
        string source = Environment.GetEnvironmentVariable("OPEN_APE_SETTINGS_LIST") is string path
            ? File.ReadAllText(path) : List().Replace("\"touchpad\",\"gl\"", "\"touchpad\",\"r2\",\"gl\"");
        var settings = JsonSerializer.Deserialize<SettingList>(source, PortAnswers.Json)!;
        string which = model ? "controller dualsense" : "controller";
        string before = $"[menu]\nbutton = r2\n[{which}]\nr2 =\n";
        var file = Own(before);
        var layout = new ButtonLayout(settings, file, file.ReadValues(), new()) { Model = model ? "dualsense" : null };
        Assert.AreEqual("r2", layout.Value(settings.Find("menu", "button")!));
        Assert.ThrowsExactly<Trouble>(() => { if (inherit) layout.Inherit(); else layout.Choose(ButtonLayout.Usual); });
        Assert.AreEqual(before, File.ReadAllText(FilePath));
    }

    // Whoever plugs a controller in and tries its buttons on this page must not find other settings afterwards.
    [TestMethod]
    public void ControllerChangesOnlyWhatItHasOpened()
    {
        Install();
        object Xbox(params string[] buttons) => Pad("xbox:1", "Xbox controller", "xbox", "other", buttons: buttons);
        Report(Xbox());
        InSettings(async hand =>
        {
            const string hint = "Changes apply the next time you play. Press both sticks for one second for the in-game menu.";
            async Task Presses(params string[] buttons)
            {
                foreach (var button in buttons) await Tap(hand, Xbox(button), Xbox());
            }
            await Open(hand, "Controls", "Players and sticks");
            await hand.Sees("Xbox controller", "Changes apply the next time you play. While you play, F1 opens the menu.");
            var (player, vibration) = (Box(hand, "Player 1"), hand.All<TrackBar>().Single(b => b.AccessibleName == "Vibration"));
            player.Focus();
            await Presses("down", "down", "down", "up", "down", "square", "triangle", "l2", "start");
            Assert.AreEqual(hand.All<TrackBar>().Single(b => b.AccessibleName == "Trigger point"), hand.Focused, "Up and down move one setting at a time.");
            Assert.IsFalse(File.Exists(FilePath));

            // A list opens. What is only tried is not saved, and goes back with the right button.
            player.Focus();
            await Presses("cross");
            Assert.IsTrue(player.DroppedDown);
            await hand.Sees("Up and Down choose, A takes it, B leaves it as it was.");
            await Presses("down", "right", "down");
            Assert.AreEqual(("Xbox controller", player), (hand.Chosen("Player 1"), hand.Focused));
            await Presses("up");
            Assert.AreEqual("None", hand.Chosen("Player 1"));
            await Presses("circle");
            Assert.AreEqual(("Automatic", false), (hand.Chosen("Player 1"), player.DroppedDown));
            await hand.Sees("Xbox controller", hint);
            Assert.IsFalse(File.Exists(FilePath));
            await Presses("cross", "down", "cross");
            await hand.Sees("Player 1: None now.", "Only the keyboard. The controller goes to Player 2.");
            Assert.AreEqual(("none", false), (Own().Get("controllers", "player1"), player.DroppedDown));

            // A slider: Up is more, and it is saved when it is taken, not on the way.
            vibration.Focus();
            var before = File.ReadAllText(FilePath);
            await Presses("cross", "down", "left", "down", "up");
            Assert.AreEqual(90, vibration.Value);
            await Task.Delay(400);
            Assert.AreEqual(before, File.ReadAllText(FilePath));
            await Presses("cross");
            Assert.AreEqual("90", Own().Get("controllers", "rumble"));
            await hand.Sees("Vibration: 90% now.");

            // It also goes back if the player goes on with something else: with the mouse, on another tab, in the game, or without the controller.
            before = File.ReadAllText(FilePath);
            await Presses("cross", "down");
            player.Focus();
            Assert.AreEqual(90, vibration.Value);
            vibration.Focus();
            await Presses("cross", "down", "r1");
            Assert.AreEqual((90, 2), (vibration.Value, hand.All<TabControl>().Single().SelectedIndex));
            await Presses("l1");
            player.Focus();
            await Presses("cross", "up");
            Assert.AreEqual("Automatic", hand.Chosen("Player 1"));
            Activate(hand);
            Assert.AreEqual(("None", false), (hand.Chosen("Player 1"), player.DroppedDown));
            await Presses("cross", "up");
            await Arrives(hand);
            Assert.AreEqual(("None", false), (hand.Chosen("Player 1"), player.DroppedDown));
            await hand.Sees(hint);
            Assert.AreEqual(before, File.ReadAllText(FilePath));

            // Losing the foreground can happen without a control losing focus.
            await Arrives(hand, Xbox());
            vibration.Focus();
            await Presses("cross", "down");
            Assert.AreEqual(85, vibration.Value);
            var input = ((MainWindow)hand.Window).Pads;
            var inFront = input.InFront;
            input.InFront = () => false;
            input.Tick();
            input.InFront = inFront;
            Assert.AreEqual(90, vibration.Value);
            Assert.AreEqual(before, File.ReadAllText(FilePath));

            // A tick needs no second press.
            var swap = hand.All<CheckBox>().Single(c => c.Text == "Swap sticks");
            swap.Focus();
            await Arrives(hand, Xbox());
            await Presses("cross");
            Assert.AreEqual(("yes", true), (Own().Get("controllers", "swap_sticks"), swap.Checked));
            await hand.Sees("Swap sticks: on now.");
        });
    }

    [TestMethod]
    public void LayoutAndKeysWorkWithoutAController()
    {
        Install();
        InSettings(async hand =>
        {
            await Open(hand, "Controls");
            Assert.IsFalse(File.Exists(FilePath));
            Assert.AreEqual("Usual", hand.Chosen("Button layout"));
            CollectionAssert.AreEqual(new[] { "Usual", "Like modern games" }, Offered(hand, "Button layout"));
            hand.Choose("Button layout", "Like modern games");
            await hand.Sees("The lower button jumps, and so does R1. R2 uses the gadget of the lower button. In the original game's menus, the right button says yes. "
                + "The game's hints still show the original buttons.");
            var file = Own();
            Assert.AreEqual(("r2", "cross", "r1"), (file.Get("controller", "cross"), file.Get("controller", "r2"), Binding(hand, "R1").Keys));
            hand.Choose("Button layout", "Usual");
            Assert.AreEqual("cross", file.Get("controller", "cross"));
            var before = File.ReadAllText(FilePath);
            Press(Binding(hand, "Cross"));
            hand.Type(Keys.Delete);
            await hand.Sees("Cross needs a button for the game's menus. It stays as it was.", "Cross · Does this");
            Press(Key(hand, "Cross"));
            await hand.Sees("Press a key. Esc leaves it as it is.");
            hand.Type(Keys.Delete);
            await hand.Sees("Cross needs a key for the game's menus. It stays as it was.");
            Assert.AreEqual(before, File.ReadAllText(FilePath));
            Press(Key(hand, "Cross"));
            hand.Type(Keys.X);  // the port has no such key
            await hand.Sees("The port does not know this key. Press another one, or Esc.");
            hand.Type(Keys.Escape);
            Assert.AreEqual(before, File.ReadAllText(FilePath));
            Press(Key(hand, "Cross"));
            hand.Type(Keys.L);
            await hand.Sees("Cross is L now. Circle is K now.");
            Assert.AreEqual(("L", "K"), (file.Get("keys", "cross"), file.Get("keys", "circle")));
            hand.Tick("Add instead of replacing");
            Press(Key(hand, "Cross"));
            hand.Type(Keys.J);
            await hand.Sees("Cross is L, J now. Square has no key now.");
            // Not from a line that would then have none and that the menus need.
            Press(Key(hand, "Cross"));
            hand.Type(Keys.K);
            await hand.Sees("Circle needs a key for the game's menus. It stays as it was.");
            Assert.AreEqual(("L J", "K"), (file.Get("keys", "cross"), file.Get("keys", "circle")));
            hand.Tick("Add instead of replacing");
            Press(Key(hand, "Square"));
            hand.Type(Keys.L);
            await hand.Sees("Square is L now. Cross is J now.");
            Press(Key(hand, "Square"));
            await hand.Sees("Press a key. Delete clears it, Esc leaves it as it is.");
            hand.Type(Keys.Delete);
            await hand.Sees("Square has no key now.");

            hand.All<TabControl>().Single().SelectedIndex = 2;
            Press(Key(hand, "Menu key"));
            hand.Type(Keys.F2);
            Press(Key(hand, "Speed key"));
            hand.Type(Keys.Z);
            hand.Choose("Top speed", "Unlimited");
            hand.Tick("Sound at speed");
            Assert.AreEqual(("F2", "Z", "unlimited", "no"), (file.Get("menu", "key"), file.Get("speed", "key"), file.Get("speed", "fast"), file.Get("speed", "sound")));
            hand.Press("Back");
            await Open(hand, "Picture");
            await hand.Sees("Changes apply the next time you play. While you play, F2 opens the menu.");
            hand.Press("Back");
            await Open(hand, "Controls");
            hand.Press("Usual keys");
            await hand.Sees("The usual keys are back, also for the port's menu and fast forward.");
            Assert.AreEqual(("K", "J", "F1", "Tab"), (file.Get("keys", "cross"), file.Get("keys", "square"), file.Get("menu", "key"), file.Get("speed", "key")));
        });
    }

    [TestMethod]
    public void KeyHasOnlyOneUse()
    {
        Install();
        InSettings(async hand =>
        {
            await Open(hand, "Controls");
            Press(Key(hand, "Cross"));
            hand.Type(Keys.F1);
            await hand.Sees("F1 is already used for \"Menu key\". Choose another one, or change that first.");
            hand.All<TabControl>().Single().SelectedIndex = 2;
            Press(Key(hand, "Menu key"));
            hand.Type(Keys.K);
            await hand.Sees("K is already used for \"Cross\". Choose another one, or change that first.");
            Press(Key(hand, "Speed key"));
            hand.Type(Keys.F1);
            await hand.Sees("F1 is already used for \"Menu key\". Choose another one, or change that first.");
            Assert.IsFalse(File.Exists(FilePath));

            // A player who has given such a key to the game before there was a menu keeps it there, and the shortcut has none, as in the port.
            Own("[keys]\ncross = F1 K\nr1 = Space\n");
            hand.Type(Keys.Escape);
            await Open(hand, "Controls", "Menu and speed");
            Assert.AreEqual(("–", "Tab"), (Key(hand, "Menu key").Text, Key(hand, "Speed key").Text));
            await hand.Sees("Changes apply the next time you play.");
            Press(Key(hand, "Menu key"));
            await hand.Sees("Press a key. Esc leaves it as it is.");
            hand.Type(Keys.Tab);
            await hand.Sees("Tab is already used for \"Speed key\". Choose another one, or change that first.");
            Press(Key(hand, "Menu key"));
            hand.Type(Keys.E);
            Assert.AreEqual("E", Own().Get("menu", "key"));
            Press(Key(hand, "Menu key"));
            hand.Type(Keys.Delete);
            await hand.Sees("Menu key needs a key. It stays as it was.");
            Press(Key(hand, "Speed key"));
            hand.Type(Keys.Delete);
            await hand.Sees("Speed key has no key now.");
            Assert.AreEqual(("E", ""), (Own().Get("menu", "key"), Own().Get("speed", "key")));
            // The menu comes before fast forward.
            Own("[menu]\nkey = F2\n[speed]\nkey = F2\n");
            Activate(hand);
            Assert.AreEqual(("F2", "–"), (Key(hand, "Menu key").Text, Key(hand, "Speed key").Text));
        });
    }

    [TestMethod]
    public void ModelHasOnlyWhatIsDifferent()
    {
        Install();
        var file = Own("[controller]\nr1 = r1 gr\n[controller switch2]\nl2 = l2 gl ; keep\n[controller nobody_knows]\nl1 = r1");
        Report(Pad("dualsense:1", buttons: ["mute"]));
        InSettings(async hand =>
        {
            await Open(hand, "Controls");
            await Until(() => Offered(hand, "Layout for").Length == 4);
            CollectionAssert.AreEqual(new[] { "All controllers", "Switch 2 Pro Controller", "nobody_knows", "DualSense" }, Offered(hand, "Layout for"));
            Assert.IsNull(hand.Card.Port.FindRunning());
            hand.Choose("Layout for", "DualSense");
            Assert.IsFalse(hand.All<Button>().Any(b => b.Text.Contains("common")), "It has no buttons of its own yet.");
            Press(Binding(hand, "Cross"));
            await hand.Sees("Press a button on the DualSense. The down arrow or another click shows them all. Esc leaves it as it is.");
            Report(Pad("dualsense:1", buttons: ["mute", "home"]));
            await Until(() => file.Get("controller dualsense", "cross") == "home");
            Assert.IsNull(file.Get("controller dualsense", "r1"));
            Assert.AreEqual("l2 gl", file.Get("controller switch2", "l2"));
            hand.Choose("Button layout", "Like modern games");
            Assert.AreEqual(("r1", "cross"), (file.Get("controller dualsense", "r1"), file.Get("controller dualsense", "r2")));
            hand.Choose("Button layout", "My own");
            Assert.AreEqual("home", file.Get("controller dualsense", "cross"));
            // Whoever leaves the page to try another layout in the game finds the own one again.
            hand.Choose("Button layout", "Usual");
            hand.Press("Back");
            await Open(hand, "Controls");
            hand.Choose("Layout for", "DualSense");
            Assert.AreEqual("Usual", hand.Chosen("Button layout"));
            hand.Choose("Button layout", "My own");
            Assert.AreEqual("home", file.Get("controller dualsense", "cross"));
            hand.Press("Use common buttons");
            await hand.Sees("It has the same buttons as all others now.");
            Assert.IsNull(file.Get("controller dualsense", "cross"));
            Assert.AreEqual("[controller]\nr1 = r1 gr\n[controller switch2]\nl2 = l2 gl ; keep\n[controller nobody_knows]\nl1 = r1\n\n[controller dualsense]\n", File.ReadAllText(FilePath));
        });
    }

    [TestMethod]
    public void ModelWithoutAButtonForTheMenusHasTheUsualOnes()
    {
        Install();
        // Click the pad for Cross: that is for a DualSense. The other one has none, so the port leaves it the usual buttons, and the page has to say the same.
        var file = Own("[controller]\ncross = touchpad\n[controller xbox]\nr1 = r1 r3\n[menu]\nbutton = none\n");
        object Xbox(params string[] buttons) => Pad("xbox:1", "Xbox controller", "xbox", "other", buttons: buttons);
        Report(Xbox());
        InSettings(async hand =>
        {
            await Open(hand, "Controls");
            await Until(() => Binding(hand, "Square").Text == "X");  // it is in the hand
            Assert.AreEqual("Touchpad", Binding(hand, "Cross").Text);
            var before = File.ReadAllText(FilePath);
            hand.Choose("Layout for", "Xbox controller");
            Assert.AreEqual(("A", "RB", "Usual"), (Binding(hand, "Cross").Text, Binding(hand, "R1").Text, hand.Chosen("Button layout")));
            Assert.AreEqual(before, File.ReadAllText(FilePath));
            hand.All<TabControl>().Single().SelectedIndex = 2;
            CollectionAssert.AreEqual(new[] { "Automatic", "Both sticks", "None", "Home", "GL", "GR" }, Offered(hand, "Menu button"), "The game needs A as well.");
            hand.All<TabControl>().Single().SelectedIndex = 0;
            // The first change makes these buttons its own, or the port would go on without the change.
            Press(Binding(hand, "L1"));
            await Arrives(hand, Xbox("l3"));
            await hand.Sees("L1 is Left stick pressed now. L3 is LB now.");
            Assert.AreEqual(("cross", "l3", "l1", null), (file.Get("controller xbox", "cross"), file.Get("controller xbox", "l1"), file.Get("controller xbox", "l3"), file.Get("controller xbox", "r1")));
            Assert.AreEqual(("A", "Left stick pressed", "touchpad"), (Binding(hand, "Cross").Text, Binding(hand, "L1").Text, file.Get("controller", "cross")));
            hand.Press("Use common buttons");
            Assert.AreEqual(("A", "LB"), (Binding(hand, "Cross").Text, Binding(hand, "L1").Text));
            Assert.AreEqual("[controller]\ncross = touchpad\n[controller xbox]\n[menu]\nbutton = none\n", File.ReadAllText(FilePath));
        });
    }

    [TestMethod]
    public void PlayersChooseAmongWhatIsPluggedIn()
    {
        Install();
        var file = Own();
        var copy = Pad("dualsense:Ä1", "Café", connection: "bluetooth", same_as: "dualsense:Ä1");  // by radio as well
        Report(Pad("dualsense:Ä1", "Café\u0007", left: [200, 10], r2: 123), copy);
        InSettings(async hand =>
        {
            await Open(hand, "Controls", "Players and sticks");
            await hand.Sees("Café (USB)", "Move the sticks to try them. Inside the dotted ring the game does nothing.");
            CollectionAssert.AreEqual(new[] { "Automatic", "None", "Café (USB)" }, Offered(hand, "Player 1"), "The same controller is offered only once.");
            await hand.Sees("The keyboard also works for this player.", "Choose a second controller.");
            hand.Choose("Player 1", "None");
            await hand.Sees("Player 1: None now.", "Only the keyboard. The controller goes to Player 2.", "Choose a second controller.");
            hand.Choose("Player 2", "None");
            await hand.Sees("Only the keyboard.", "No second player. Use this if your controller appears twice.");
            hand.Choose("Player 2", "Automatic");
            await hand.Sees("Only the keyboard. The controller goes to Player 2.", "Choose a second controller.");
            hand.Choose("Player 1", "Café (USB)");
            await hand.Sees("Player 1: Café (USB) now.", "Use this controller. If it disconnects, you can use another.");
            hand.Choose("Player 2", "Café (USB)");
            await hand.Sees("The other player has this controller. Choose another one, or change that first.");
            Assert.AreEqual("dualsense:Ä1", file.Get("controllers", "player1"));
            Assert.AreEqual("Automatic", hand.Chosen("Player 2"));
            hand.Choose("Player 2", "None");
            hand.Choose("Stick response", "Direct");
            await hand.Sees("Stick response: Direct now.");
            hand.Slide("Vibration", 0);
            hand.Slide("Trigger point", 49);
            CollectionAssert.AreEqual(new[] { "As usual", "Left stick", "Right stick" }, Offered(hand, "Directional buttons"));
            hand.Choose("Directional buttons", "Right stick");
            foreach (var (key, value) in new[] { ("stick", "direct"), ("trigger", "124"), ("rumble", "0"), ("dpad_stick", "right"), ("player2", "none") })
                Assert.AreEqual(value, file.Get("controllers", key), key);
            var sticks = hand.All<LiveSticks>().Single();
            Assert.AreEqual("Left · L2 0%, at 200, 10. Right · R2 48%, at 128, 128.", sticks.AccessibleDescription);
            hand.Slide("Trigger point", 48);
            await hand.Sees("Trigger point: 48% now.");
            hand.Tick("Swap sticks");
            await hand.Sees("Swap sticks: on now.");
            hand.Tick("Swap sticks");
            await hand.Sees("Swap sticks: off now.");
            Assert.Contains("R2 48%, pressed", sticks.AccessibleDescription!);

            Report();
            await hand.Sees("No controller is connected. It appears here as soon as you plug it in or turn it on.",
                "Controller disconnected. The next one you use takes its place until it reconnects.");
            Assert.IsFalse(sticks.Visible);
            Assert.AreEqual("DualSense (not connected)", hand.Chosen("Player 1"));
            Assert.Contains("Controller disconnected.", Box(hand, "Player 1").AccessibleDescription!);
            Assert.AreEqual("dualsense:Ä1", file.Get("controllers", "player1"), "It counts again when it is back.");
            Report(Pad("dualsense:Ä1", "Café"), copy);
            await Until(() => hand.Chosen("Player 1") == "Café (USB)");
            hand.DoesNotSee("Controller disconnected.");
            hand.Press("Back");
            Assert.HasCount(1, Asked, "The same reader remains on Settings.");
        });
    }

    [TestMethod]
    public void TwoOfAKindAreToldApart()
    {
        Install();
        Report(Pad("dualsense:1"), Pad("dualsense:2"), Pad("dualsense:3", connection: "bluetooth"), Pad("other:4", "", "other", "other"));
        InSettings(async hand =>
        {
            await Open(hand, "Controls", "Players and sticks");
            await hand.Sees("DualSense 1 (USB)");
            CollectionAssert.AreEqual(new[] { "Automatic", "None", "DualSense 1 (USB)", "DualSense 2 (USB)", "DualSense 3 (Bluetooth)", "Controller" }, Offered(hand, "Player 1"));
            // The one in the hand is shown, and stays there when it lies down.
            Report(Pad("dualsense:1"), Pad("dualsense:2", buttons: ["square"]));
            await hand.Sees("DualSense 2 (USB)");
            await Arrives(hand, Pad("dualsense:1"), Pad("dualsense:2"));
            await hand.Sees("DualSense 2 (USB)");
            Report(Pad("dualsense:1", right: [128, 255]), Pad("dualsense:2"));
            await hand.Sees("DualSense 1 (USB)");
            // Also one that lies on its stick makes room for a press.
            Report(Pad("dualsense:1", right: [128, 255]), Pad("dualsense:2", buttons: ["square"]));
            await hand.Sees("DualSense 2 (USB)");
            Report(Pad("dualsense:2"));
            await hand.Sees("DualSense (USB)");
        });
    }

    [TestMethod]
    public void AnEarlySteamReportCannotDiscardTheChoiceBeingConfirmed()
    {
        Install();
        object[] Both(string[] pro, string[] copy) =>
            [Pad("xbox:1", "Xbox controller", "xbox", "other", buttons: copy), Pad("switch2:1", "Pro", "switch2", buttons: pro)];
        Report(Both([], []));
        InSettings(async hand =>
        {
            await Open(hand, "Controls");
            await Until(() => Box(hand, "Layout for").Items.Count == 3);
            var layout = Box(hand, "Button layout");
            layout.Focus();
            await Reports(hand, Both(["cross"], ["circle"]), Both([], []));
            Assert.IsTrue(layout.DroppedDown);
            await Reports(hand, Both(["down"], ["down"]), Both([], []));
            Assert.AreEqual("Like modern games", layout.Text);
            await Reports(hand, Both([], ["circle"]), Both(["cross"], ["circle"]), Both([], []));
            Assert.IsFalse(layout.DroppedDown);
            Assert.AreEqual("Like modern games", layout.Text);
            // A separate Xbox can go back even if no report follows its press.
            await Arrives(hand, Both([], ["circle"]));
            await hand.Sees("Controls…");
        });
    }

    [TestMethod]
    public void CopyOfAControllerDoesNotPressASecondTime()
    {
        Install();
        // Steam and others show a controller once more as one for the Xbox, and that one is a little late.
        object[] Both(string[] real, string[] copy) => [Pad("dualsense:1", buttons: real), Pad("xbox:1", "Xbox controller", "xbox", "other", buttons: copy)];
        Report(Both([], []));
        InSettings(async hand =>
        {
            await Open(hand, "Controls");
            await Until(() => Box(hand, "Layout for").Items.Count == 3);
            Task Presses(string button) => Reports(hand,
                Both([button], []), Both([button], [button]), Both([], [button]), Both([], []));
            var triangle = Binding(hand, "Triangle");
            Press(triangle);
            await Presses("circle");
            Assert.AreEqual("circle", Own().Get("controller", "triangle"));
            Assert.AreEqual("Circle", triangle.Text, "It waits again, or has the names of the other one.");
            Assert.IsTrue(hand.All<TabControl>().Any(), "The same press has left the page.");
            triangle.Focus();
            await Presses("up");
            Assert.AreEqual(Binding(hand, "Square"), hand.Focused, "It moves up one row.");
            // A press of its own counts.
            await Reports(hand, Both([], ["up"]), Both([], []));
            Assert.AreEqual(Binding(hand, "Circle"), hand.Focused);
        });
    }

    [TestMethod]
    public void ButtonsHaveTheNamesOfTheControllerInHand()
    {
        Install();
        var file = Own("[controller switch2]\nl2 = l2 gl\n");
        Report(Pad("xbox:1", "Xbox controller", "xbox", "other"));
        InSettings(async hand =>
        {
            await Open(hand, "Controls");
            await Until(() => Binding(hand, "Cross").Text == "A");
            Assert.AreEqual(("Cross, controller: A", "LT", "Up"), (Binding(hand, "Cross").AccessibleName, Binding(hand, "L2").Text, Binding(hand, "Up").Text));
            hand.Choose("Button layout", "Like modern games");
            await hand.Sees("The lower button jumps, and so does RB. RT uses the gadget of the lower button. In the original game's menus, the right button says yes. "
                + "The game's hints still show the original buttons.");
            hand.Choose("Button layout", "Usual");
            hand.Choose("Layout for", "Switch 2 Pro Controller");
            Assert.AreEqual(("B", "ZL, GL"), (Binding(hand, "Cross").Text, Binding(hand, "L2").Text));
            // A click too many costs nothing.
            hand.Press("Use common buttons");
            Assert.AreEqual(("ZL", "Usual"), (Binding(hand, "L2").Text, hand.Chosen("Button layout")));
            hand.Choose("Button layout", "My own");
            Assert.AreEqual(("ZL, GL", "l2 gl"), (Binding(hand, "L2").Text, file.Get("controller switch2", "l2")));
            // The list has only what is on this model, or the port would go back to the usual buttons.
            async Task<string[]> Listed()
            {
                var button = Binding(hand, "Cross");
                Press(button);
                button.PerformClick();
                var list = button.ContextMenuStrip!;
                await Until(() => list.Visible);
                string[] texts = [.. list.Items.Cast<ToolStripItem>().Skip(16).Select(i => i.Text!)];
                list.Close();
                hand.Type(Keys.Escape);
                return texts;
            }
            CollectionAssert.AreEqual(new[] { "GL", "GR", "Home", "C", "None" }, await Listed());
            hand.Choose("Layout for", "Xbox controller");
            CollectionAssert.AreEqual(new[] { "None" }, await Listed());
            hand.Choose("Layout for", "All controllers");
            // Another one is taken into the hand, first while a button is asked for, then without a question.
            Press(Binding(hand, "Cross"));
            var lies = Pad("xbox:1", "Xbox controller", "xbox", "other");
            Report(lies, Pad("dualsense:1"));
            await Until(() => Offered(hand, "Layout for").Contains("DualSense"));
            Report(lies, Pad("dualsense:1", buttons: ["circle"]));
            await hand.Sees("Cross is Circle now. Circle is Cross now.");
            Assert.AreEqual("Options", Binding(hand, "Start").Text);
            hand.All<TabControl>().Single().SelectedIndex = 2;

            // What the game needs, on any model, cannot open the menu, and what opens the menu is not for the game.
            CollectionAssert.AreEqual(new[] { "Automatic", "Both sticks", "None", "PS", "Touchpad", "GR" }, Offered(hand, "Menu button"));
            hand.All<TabControl>().Single().SelectedIndex = 0;
            async Task Refused(string button, string sentence)
            {
                Press(Binding(hand, "Triangle"));
                await Arrives(hand, Pad("dualsense:1"));
                Report(Pad("dualsense:1", buttons: [button]));
                await hand.Sees(sentence);
                Assert.IsNull(file.Get("controller", "triangle"));
            }
            await Refused("touchpad", "Touchpad opens the port's menu. Choose another one, or change that first.");
            hand.All<TabControl>().Single().SelectedIndex = 2;
            hand.Choose("Menu button", "PS");
            Assert.AreEqual("home", file.Get("menu", "button"));
            hand.All<TabControl>().Single().SelectedIndex = 0;
            await Refused("home", "PS opens the port's menu. Choose another one, or change that first.");
        });
    }
}
