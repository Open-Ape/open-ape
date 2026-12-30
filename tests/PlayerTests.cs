namespace OpenApe.Tests;

public sealed partial class ModPageTests
{
    [TestMethod]
    public void ADiscOnAMountedMemoryCardIsSuggestedAndCanBeOpened()
    {
        string media = Directory.CreateDirectory(Path.Combine(home, "run", "media")).FullName;
        string card = Path.Combine(home, "mounted"), link = Path.Combine(media, "SD-512");
        string games = Path.Combine("Emulation", "roms", "ps2");
        Directory.CreateDirectory(Path.Combine(card, games));
        File.WriteAllBytes(Path.Combine(card, games, "Game.iso"), TinyDisc.American);
        ModFolderTests.Link(link, card);
        try
        {
            var search = new FileSearch([TinyDisc.Game]) { MediaRoot = media };
            Assert.AreEqual(link, search.Inside(media, FileKind.Disc, default).Single().Path);
            var files = search.Find(FileKind.Disc, [new("media", media, media, true)], default);
            string expected = Path.Combine(link, games, "Game.iso");
            Assert.AreEqual(expected, search.Inside(Path.Combine(link, games), FileKind.Disc, default).Single().Path);
            Assert.AreEqual(expected, files.Single().Path);
        }
        finally { Directory.Delete(link); }
    }

    [TestMethod]
    public void OnlyARealModOffersToRemoveItsFolder()
    {
        Install(Answer());
        File.Delete(Path.Combine(Mods, "moon-jump", "mod.json"));
        InWindow(async hand =>
        {
            await OpenMods(hand);
            OpenSettings(hand, 0);
            await hand.Sees("Show its folder");
            hand.DoesNotSee("Remove");
        });
    }

    // Run the 96 dpi and desktop captures in separate processes. Windows Forms caches its startup DPI.
    [TestMethod]
    public void TheControllerLegendFitsAtDesktopScale() => CheckLegend(dpi96: false, small: false);

    [TestMethod]
    public void TheControllerLegendFitsAt100Percent() => CheckLegend(dpi96: true, small: false);

    [TestMethod]
    public void TheControllerLegendFitsOnASmallScreen() => CheckLegend(dpi96: true, small: true);

    void CheckLegend(bool dpi96, bool small)
    {
        Install(WithMenu());
        PortSays(Three());
        var game = TinyDisc.Game with { Name = "Ape Escape 3" };
        new Settings(Places.Settings).SetFolder(game, Player);
        HiddenDesktop.Run(() => new MainWindow([game], Places, Github, Disc, small ? new Rectangle(0, 0, 1280, 800) : null), async form =>
        {
            var window = (MainWindow)form;
            window.Search.Places = () => [home];
            var hand = new Hand(window);
            var pad = new PlayerPad(window, line => PortSays(line, "controllers.json"));
            await hand.Sees(Ready);
            await Until(() => window.Pads.Last is not null);
            await pad.Report();
            await pad.Press("circle");

            async Task Check(string page)
            {
                await Task.Delay(100);
                var legend = window.Legend;
                Capture(window, $"player-{(small ? "small" : window.DeviceDpi.ToString())}-{page}");
                Assert.IsTrue(window.ClientRectangle.Contains(legend.Bounds), $"{page} {legend.Bounds} outside {window.ClientRectangle}");
                Assert.AreSame(legend, window.GetChildAtPoint(new Point(legend.Left + legend.Width / 2, legend.Top + legend.Height / 2)));
                Assert.IsFalse(window.HorizontalScroll.Visible || window.VerticalScroll.Visible);
            }
            await Check("home");
            await pad.Go(hand.All<TextLink>().Single(l => l.Text == "&Mods"));
            await pad.Press("cross");
            await hand.Card.Mods.Pending;
            await Check("mods");
            await pad.Press("circle");
            await pad.Go(hand.Button("Choose disc image…"));
            await pad.Press("cross");
            await Until(() => hand.All<ListBox>().Single().Items.Count > 0);
            await Check("files");
        }, dpi96: dpi96);
    }

    [TestMethod]
    [DataRow("switch2", "B", "A")]
    [DataRow("xbox", "A", "B")]
    [DataRow("dualsense", "Cross", "Circle")]
    [DataRow("dualshock4", "Cross", "Circle")]
    [DataRow("other", "Bottom face", "Right face")]
    public void BottomSelectsAndRightCancelsOnEveryController(string model, string select, string back)
    {
        Install(WithMenu());
        InWindow(async hand =>
        {
            var window = (MainWindow)hand.Window;
            var pad = new PlayerPad(window, line => PortSays(line, "controllers.json")) { Model = model };
            await hand.Sees(Ready);
            await Until(() => window.Pads.Last is not null);
            await pad.Report();
            hand.Follow("Settings");
            hand.Press("Controls…");
            await Until(() => hand.All<TabControl>().Any());
            var layout = hand.All<ComboBox>().Single(c => c.AccessibleName == "Button layout");
            layout.Focus();
            await pad.Press("cross");
            Assert.IsTrue(layout.DroppedDown);
            StringAssert.StartsWith(window.Legend.AccessibleName!, $"{select} Select, {back} Back");
            await hand.Sees($"Up and Down choose, {select} takes it, {back} leaves it as it was.");
            Capture(window, $"layout-{model}");
            await pad.Press("down", "circle");
            Assert.IsFalse(layout.DroppedDown);
            Assert.AreEqual("Usual", layout.Text);
            await pad.Press("cross", "down", "cross");
            Assert.AreEqual("Like modern games", layout.Text);
            await pad.Press("circle");
            await hand.Sees("Controls…");
        });
    }

    [TestMethod]
    public void UnrecognizedControllersNameTheFourPositionsWithoutConfusingTheDPad()
    {
        Assert.AreEqual("Bottom face, Right face, Left face, Top face, Right, Left",
            KeyNames.OfButtons("cross circle square triangle right left", "future_model"));
        Assert.AreEqual("Cross, Circle, Square, Triangle", KeyNames.OfButtons("cross circle square triangle", ""));
    }

    [TestMethod]
    public void AControllerCanWaitOutABindingThenClearItWithTwoPresses()
    {
        Install(WithMenu());
        InWindow(async hand =>
        {
            var window = (MainWindow)hand.Window;
            var pad = new PlayerPad(window, line => PortSays(line, "controllers.json"));
            await hand.Sees(Ready);
            hand.Follow("Settings");
            hand.Press("Controls…");
            await Until(() => hand.All<TabControl>().Any() && window.Pads.Last is not null);
            await pad.Report();
            var row = hand.All<KeyButton>().Single(b => b.Meaning.StartsWith("Triangle") && b.IsForController);
            row.Focus();
            var before = row.Keys;
            await pad.Press("cross");
            Assert.IsTrue(row.Waiting);
            await Task.Delay(10700);
            Assert.IsFalse(row.Waiting);
            Assert.AreEqual(before, row.Keys);
            await pad.Report("left");
            await Task.Delay(650);
            Assert.AreEqual(before, row.Keys, "holding the button is only one press");
            await pad.Report();
            await pad.Press("left");
            Assert.AreEqual("", row.Keys);
        });
    }

    [TestMethod]
    public void ASlowDriveCannotHideADiscThatWasAlreadyFound()
    {
        InWindow(async hand =>
        {
            var window = (MainWindow)hand.Window;
            IEnumerable<string> Sleepy() { yield return home; Thread.Sleep(3500); }
            window.Search.Places = Sleepy;
            _ = window.Choose(FileKind.Disc);
            var files = hand.All<ListBox>().Single();
            await Until(() => files.Items.Count > 0);
            Assert.IsTrue(files.Items.Cast<FileEntry>().Any(file => file.Path == Disc));
        });
    }

    [TestMethod]
    public void AStickDoesNotMaskADirectionalButtonOrStealItsRepeat()
    {
        var buttons = new PadButtons();
        var real = Xbox() with { Id = "usb", Connection = "usb" };
        var resting = Xbox() with { Left = [128, 255] };
        buttons.Read([real, Xbox()], 0);
        buttons.Read([real, resting], 10);
        Assert.AreEqual("down", buttons.Read([real with { Buttons = ["down"] }, resting], 1020)?.Button);
        buttons.Read([real, resting], 1030);
        Assert.IsNull(buttons.Repeat(1600));
    }

    [TestMethod]
    [DataRow("cross", "circle", -1)]
    [DataRow("cross", "circle", 0)]
    [DataRow("cross", "circle", 1)]
    [DataRow("circle", "cross", -1)]
    [DataRow("circle", "cross", 0)]
    [DataRow("circle", "cross", 1)]
    public void SteamCannotAnswerANewQuestionWithTheSameNintendoPress(string button, string translated, int offset)
    {
        var buttons = new PadButtons();
        var pro = Xbox() with { Id = "pro", Connection = "usb", Model = "switch2" };
        var copy = Xbox() with { Connection = "other" };
        var pressed = pro with { Buttons = [button] };
        var steam = copy with { Buttons = [translated] };
        Assert.IsNull(buttons.Read([copy, pro], 0));
        if (offset < 0) Assert.IsNull(buttons.Read([steam, pro], 17));
        Assert.IsNull(buttons.Repeat(33));
        var action = buttons.Read([offset > 0 ? copy : steam, pressed], 34);
        Assert.AreEqual((pro.Id, button), (action?.Pad.Id, action?.Button));
        Assert.IsNull(buttons.Read([steam, pressed], 51));
        Assert.IsNull(buttons.Read([copy, pro], 68));
        Assert.IsNull(buttons.Repeat(200));
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void AnEchoOfAHeldButtonOnConnectDoesNotNavigate(bool nativeFirst)
    {
        var pro = Xbox() with { Id = "pro", Connection = "usb", Model = "switch2" };
        var held = pro with { Buttons = ["cross"] };
        var buttons = new PadButtons();
        Assert.IsNull(buttons.Read([nativeFirst ? held : pro, nativeFirst ? Xbox() : Xbox(8192)], 0));
        Assert.IsNull(buttons.Read([held, Xbox(8192)], 17));
        Assert.IsNull(buttons.Repeat(200));
        Assert.IsNull(buttons.Read([pro, Xbox()], 217));
        Assert.AreEqual("cross", buttons.Read([held, Xbox(8192)], 234)?.Button);
    }

    [TestMethod]
    public void AnIndependentXboxPressCountsOnceEvenWhenThePortGoesQuiet()
    {
        var buttons = new PadButtons();
        var pro = Xbox() with { Id = "pro", Connection = "usb", Model = "switch2" };
        var copy = Xbox() with { Connection = "other" };
        var xbox = copy with { Id = "xbox:2" };
        var back = xbox with { Buttons = ["circle"] };
        buttons.Read([pro, copy, xbox], 0);
        Assert.AreEqual("cross", buttons.Read([pro with { Buttons = ["cross"] }, copy, xbox], 17)?.Button);
        Assert.IsNull(buttons.Read([pro, copy with { Buttons = ["circle"] }, xbox], 34));
        Assert.IsNull(buttons.Read([pro, copy, back], 51));
        var press = buttons.Repeat(120);
        Assert.AreEqual((xbox.Id, "circle"), (press?.Pad.Id, press?.Button));
        // Keep holding Back on the independent controller while a new Pro press arrives with a late copy.
        var held = pro with { Buttons = ["cross"] };
        Assert.AreEqual(pro.Id, buttons.Read([held, copy, back], 137)?.Pad.Id);
        Assert.IsNull(buttons.Read([held, copy with { Buttons = ["circle"] }, back], 154));
        Assert.IsNull(buttons.Repeat(500));
        buttons.Read([pro, copy, xbox], 510);
        Assert.IsNull(buttons.Read([pro, copy, xbox with { Buttons = ["cross"] }], 527));
        Assert.IsNull(buttons.Read([pro, copy, xbox], 544));
        Assert.AreEqual("cross", buttons.Repeat(600)?.Button, "A short tap counts too.");
        Assert.IsNull(buttons.Repeat(700));
        buttons.Reset();
        buttons.Read([xbox], 800);
        Assert.AreEqual("circle", buttons.Read([back], 817)?.Button, "Xbox alone needs no delay.");
    }

    [TestMethod]
    public void AWaitingXboxPressCannotCarryIntoBindingOrReactivation()
    {
        var pro = Xbox() with { Id = "pro", Connection = "usb", Model = "switch2" };
        var xbox = Xbox() with { Connection = "other" };
        var held = xbox with { Buttons = ["circle"] };
        var buttons = new PadButtons();
        buttons.Read([pro, xbox], 0);
        Assert.IsNull(buttons.Read([pro, held], 17));
        Assert.IsNull(buttons.Read([pro, held], 34, "switch2"));
        Assert.IsNull(buttons.Repeat(120));
        Assert.AreEqual("circle", buttons.Read([pro with { Buttons = ["circle"] }, held], 137, "switch2")?.Button);
        buttons.Read([pro, xbox], 200);
        Assert.IsNull(buttons.Read([pro, held], 217));
        buttons.Reset();
        Assert.IsNull(buttons.Repeat(300));
        Assert.IsNull(buttons.Read([pro, held], 317));
        Assert.IsNull(buttons.Repeat(500));
    }

    [TestMethod]
    public void ALayoutHearsItsControllerWhenSteamsCopyComesFirst()
    {
        Install(WithMenu());
        InWindow(async hand =>
        {
            var window = (MainWindow)hand.Window;
            await hand.Sees(Ready);
            hand.Follow("Settings");
            hand.Press("Controls…");
            await Until(() => hand.All<TabControl>().Any() && window.Pads.Last is not null);
            async Task Send(params string[] buttons)
            {
                var before = window.Pads.Last;
                var copy = Xbox() with { Connection = "other", Buttons = buttons };
                var real = copy with { Id = "dualsense:1", Name = "DualSense", Model = "dualsense", Connection = "usb" };
                PortSays(System.Text.Json.JsonSerializer.Serialize(new ControllerReport([copy, real]), PortAnswers.Json), "controllers.json");
                await Until(() => window.Pads.Last is [_, var pad] && window.Pads.Last != before && buttons.SequenceEqual(pad.Buttons));
            }
            await Send();
            hand.Choose("Layout for", "DualSense");
            var row = hand.All<KeyButton>().Single(b => b.Meaning.StartsWith("Triangle") && b.IsForController);
            row.Focus();
            await Send("cross");
            await Send();
            Assert.IsTrue(row.Waiting);
            await Task.Delay(120);
            await Send("square");
            Assert.IsFalse(row.Waiting);
            Assert.AreEqual("square", row.Keys);
        });
    }

    [TestMethod]
    public void SwitchAndXInputTogetherUsePhysicalButtonsBeforeInstallation()
    {
        InWindow(async hand =>
        {
            var window = (MainWindow)hand.Window;
            window.Search.Places = () => [home];
            await hand.Sees("Choose disc image…");
            hand.Button("Choose disc image…").Focus();
            void Poll(ushort xinput, uint winmm)
            {
                var pro = Xbox() with
                {
                    Id = "joy:0", Model = "switch2", Connection = "",
                    Buttons = [.. PadDevices.JoyButtons(0x057e, 0x2069, winmm)],
                };
                window.Pads.Local = () => [Xbox(xinput), pro];
                window.Pads.Tick();
            }
            Poll(0, 0);
            Poll(8192, 0);
            Assert.IsFalse(window.Pads.InUse);
            Poll(8192, 2);
            Assert.IsInstanceOfType<FilePage>(window.Current);
            StringAssert.StartsWith(window.Legend.AccessibleName!, "B Select, A Back");
            Poll(0, 0);
            Poll(4096, 0);
            Assert.IsInstanceOfType<FilePage>(window.Current);
            Poll(4096, 4);
            Assert.IsNull(window.Current);
            Poll(0, 0);
        });
    }

    [TestMethod]
    public void TheSwitchProControllerSelectsWithBBeforeInstallation()
    {
        var buttons = PadDevices.JoyButtons(0x057e, 0x2009, 15).ToArray();
        CollectionAssert.AreEqual(new[] { "cross", "circle", "square", "triangle" }, buttons);
        Assert.AreEqual("B, A, Y, X", KeyNames.OfButtons(string.Join(" ", buttons), "switch2"));
        Assert.AreEqual("cross", PadDevices.JoyButtons(0x057e, 0x2069, 2).Single());
        Assert.AreEqual("circle", PadDevices.JoyButtons(0x057e, 0x2069, 4).Single());
        Assert.AreEqual("square", PadDevices.JoyButtons(0x054c, 0x2009, 1).Single());
        Assert.AreEqual("square", PadDevices.JoyButtons(0x057e, 0x2006, 1).Single());
    }

    [TestMethod]
    public void AFileQuestionNamesTheDiscItWants()
    {
        InWindow(async hand =>
        {
            var window = (MainWindow)hand.Window;
            window.Search.Places = () => [home];
            var local = Xbox();
            window.Pads.Local = () => [local];
            window.Pads.Tick();
            local = Xbox(1);
            window.Pads.Tick();
            Assert.IsTrue(window.Pads.InUse);
            using var dialog = new OpenFileDialog { Title = "Choose the European disc image" };
            var answer = FilePage.Open(window, dialog, FileKind.Disc);
            Assert.AreEqual(dialog.Title, window.Current?.AccessibleName);
            hand.Press("Back");
            Assert.IsFalse(await answer);
        });
    }

    [TestMethod]
    public void AControllerCanDeclineToLeaveTheLauncher()
    {
        InWindow(async hand =>
        {
            var window = (MainWindow)hand.Window;
            var opened = new List<(string Target, bool Reveal)>();
            window.Launch = (target, reveal) => opened.Add((target, reveal));
            var local = Xbox();
            window.Pads.Local = () => [local];
            window.Pads.Tick();
            void Press(ushort button)
            {
                local = Xbox(button);
                window.Pads.Tick();
                local = Xbox();
                window.Pads.Tick();
            }
            Press(1);
            var discord = hand.All<TextLink>().Single(l => l.Text.Contains("Discord"));
            discord.Focus();
            Press(4096);
            Assert.IsEmpty(opened);
            Assert.AreSame(hand.Button("Cancel"), hand.Focused);
            Press(8192);
            Assert.AreSame(discord, hand.Focused);
            TextLink.Open(window, home, reveal: true);
            Assert.AreSame(hand.Button("Cancel"), hand.Focused);
            Press(8);
            Press(4096);
            await Until(() => opened.Count == 1);
            Assert.AreEqual((home, true), opened.Single());
        });
    }

    [TestMethod]
    public void PlayIsSelectedWhenTheGameEndsWithItsWindowInFront()
    {
        Install(WithMenu());
        PortSays(Three());
        InWindow(async hand =>
        {
            var window = (MainWindow)hand.Window;
            var pad = new PlayerPad(window, line => PortSays(line, "controllers.json"));
            await hand.Sees(Ready);
            await Until(() => window.Pads.Last is not null);
            await pad.Report();
            var play = hand.Button("Play");
            play.Focus();
            await pad.Press("cross");
            await Started();
            using var game = new Form();
            game.Show();
            await Until(() => !window.ContainsFocus);
            End(0);
            await Until(() => !hand.Card.Port.Pads.Playing && play.Enabled);
            Assert.IsFalse(window.ContainsFocus);
            Assert.AreSame(play, window.ActiveControl);
            game.Close();
            // On a private desktop Windows may leave every window inactive. Simulate returning to the launcher.
            window.Activate();
            await Until(() => window.ContainsFocus);
            Assert.AreSame(play, window.ActiveControl);
        });
    }

    [TestMethod]
    public void AWindowWithoutATitleSaysWhyItStaysOpen()
    {
        Install(WithMenu());
        HiddenDesktop.Run(() => new MainWindow([TinyDisc.Game], Places, Github, Disc, new Rectangle(0, 0, 1280, 800)), async form =>
        {
            var hand = new Hand(form);
            await hand.Sees(Ready);
            using var go = new ManualResetEventSlim();
            var saving = hand.Card.Port.WithSavesAsync("", _ => go.Wait(5000));
            try
            {
                hand.Press("Exit");
                Assert.IsTrue(hand.All<Label>().Any(l => l.Text == "Open-Ape closes when your saves are copied."));
            }
            finally { go.Set(); await saving; }
        }, dpi96: true);
    }

    [TestMethod]
    public void ASmallLaptopKeepsItsTitleAndMinimizeButtonWithoutAController()
    {
        var laptop = new Rectangle(0, 0, 1366, 768);
        Assert.IsNull(PadLayout.SmallScreen(laptop, false, false, () => false));
        Assert.IsNull(PadLayout.SmallScreen(laptop, false, true, () => false));
        Assert.AreEqual(laptop, PadLayout.SmallScreen(laptop, false, false, () => true));
        Assert.AreEqual(laptop, PadLayout.SmallScreen(laptop, true, false, () => false));
        var desktop = new Rectangle(0, 0, 1920, 1080);
        Assert.IsNull(PadLayout.SmallScreen(desktop, false, false, () => true));
        Assert.AreEqual(desktop, PadLayout.SmallScreen(desktop, false, true, () => true));
    }

    [TestMethod]
    public void ChangingTheCheckStateThroughAccessibilityAlsoChangesTheList()
    {
        Install(Three());
        InWindow(async hand =>
        {
            await OpenMods(hand);
            var tick = hand.All<CheckBox>().Single(b => b.Text == "New Game Plus");
            tick.Checked = true;  // UI Automation Toggle changes the state directly, without a click.
            await hand.Card.Mods.Pending;
            Assert.IsTrue(ModList.Read(ListFile).IsOn("new-game-plus"));
            Assert.IsTrue(tick.Checked);
            tick.Checked = false;
            await hand.Card.Mods.Pending;
            Assert.IsFalse(ModList.Read(ListFile).IsOn("new-game-plus"));
        });
    }

    [TestMethod]
    public void ControlsAndPictureNameTheMenuShortcutOfTheControllerInHand()
    {
        Install(WithMenu());
        InWindow(async hand =>
        {
            var window = (MainWindow)hand.Window;
            var pad = new PlayerPad(window, line => PortSays(line, "controllers.json"));
            await hand.Sees(Ready);
            await Until(() => window.Pads.Last is not null);
            await pad.Report();
            await pad.Press("circle");
            hand.Follow("Settings");
            foreach (string page in new[] { "Controls…", "Picture…" })
            {
                hand.Press(page);
                await Until(() => window.Current is OptionsPage);
                var words = hand.All<Label>().Single(l => l.Text.StartsWith("Changes apply"));
                Assert.AreEqual("Changes apply the next time you play. Press both sticks for one second for the in-game menu.", words.Text);
                await pad.Press("circle");
            }
        });
    }
}
