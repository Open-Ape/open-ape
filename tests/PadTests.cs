using System.Text;
using System.Text.Json;

namespace OpenApe.Tests;

public sealed partial class ModPageTests
{
    const string Pictures = "OPEN_APE_PAD_PICTURES";
    const string Ready = "Ready to play. While you play, F1 opens the menu.";

    TinyPort WithMenu() => new("0.3.0", allDiscs: true, more: new()
    {
        [TinyPort.SettingsName] = Encoding.UTF8.GetBytes(TinyPort.UsualSettings + TinyPort.MoreSettings + "\n[menu]\nkey = F1\n[mods]\non = yes\n"),
        ["settings.json"] = Environment.GetEnvironmentVariable("OPEN_APE_SETTINGS_LIST") is string file
            ? File.ReadAllBytes(file) : Encoding.UTF8.GetBytes(ComfortTests.List()),
        ["check.txt"] = Encoding.UTF8.GetBytes(Empty),
    });

    static Controller Xbox(ushort buttons = 0) => PadDevices.XboxPad(0, new PadDevices.State { Buttons = buttons });

    sealed class PlayerPad(MainWindow window, Action<string> send)
    {
        readonly Hand hand = new(window);
        public string Model = "xbox";
        int sample;

        public Task Report(params string[] buttons) => Send(Xbox() with { Buttons = buttons, Model = Model });

        public async Task Send(Controller pad, bool tap = false)
        {
            var before = window.Pads.Last;
            string lines = JsonSerializer.Serialize(new ControllerReport([pad]), PortAnswers.Json);
            if (tap)
            {
                // Send both edges together so a busy machine cannot turn a tap into a 400 ms hold.
                // The test port forwards changed files only. Number releases so two identical taps are distinct.
                pad = pad with { Buttons = [] };
                lines += "\n" + JsonSerializer.Serialize(new { controllers = new[] { pad }, sample = ++sample }, PortAnswers.Json);
            }
            send(lines);
            await Until(() => window.Pads.Last is [var now] && window.Pads.Last != before &&
                pad.Buttons.SequenceEqual(now.Buttons) && pad.Right.SequenceEqual(now.Right));
        }

        public async Task Press(params string[] buttons)
        {
            foreach (string name in buttons)
                await Send(Xbox() with { Buttons = [name], Model = Model }, tap: true);
        }

        public async Task Go(Control stop)
        {
            foreach (string action in Paths().GetValueOrDefault(stop) ?? throw new AssertFailedException($"No path to {stop}"))
                await Press(action);
            Assert.AreEqual(stop, window.ActiveControl);
        }

        // A breadth-first walk of the same arrows used on the live page. The expected set comes independently from the controls.
        public Dictionary<Control, string[]> Paths()
        {
            var first = window.ActiveControl!;
            var paths = new Dictionary<Control, string[]> { [first] = [] };
            var queue = new Queue<Control>();
            queue.Enqueue(first);
            while (queue.TryDequeue(out var from))
                foreach (string action in new[] { "up", "down", "left", "right" })
                {
                    if (action is "left" or "right" && (from is NumericUpDown or TabControl || from is TrackBar && window.Current is not ControlsPage)) continue;
                    var next = PadLayout.Next((Control?)window.Current ?? window, from, action);
                    if (next is not null && paths.TryAdd(next, [.. paths[from], action])) queue.Enqueue(next);
                }
            foreach (var c in hand.All<Control>().Where(c => c.Enabled && c is ButtonBase or ListControl or TextLink or TabControl or NumericUpDown or TrackBar or TextBox { Multiline: true }))
                Assert.IsTrue(paths.ContainsKey(c), $"{window.Current?.AccessibleName ?? "Home"}: missed {c} ({c.AccessibleName}) from {first}. " +
                    string.Join(" | ", paths.Keys.Select(k => $"{k.Text}:{PadLayout.Face(k)}")));
            return paths;
        }
    }

    [TestMethod]
    public void OnlyManualBrowsingCanOpenALinkOrNetworkLocation()
    {
        var search = new FileSearch([TinyDisc.Game]);
        string root = Directory.CreateDirectory(Path.Combine(home, "local")).FullName;
        string target = Directory.CreateDirectory(Path.Combine(home, "elsewhere")).FullName;
        string link = Path.Combine(root, "games");
        File.WriteAllBytes(Path.Combine(target, "game.iso"), TinyDisc.American);
        ModFolderTests.Link(link, target);
        try
        {
            const string share = @"\\example.invalid\games\";
            search.Places = () => [root, link, share];
            Assert.IsTrue(search.Roots(null, manual: true).Any(f => f.Path == share));
            Assert.IsFalse(search.Roots(null).Any(f => f.Path == share));
            var files = search.Inside(root, FileKind.Disc, default);
            Assert.IsTrue(files.Any(f => f.Enter && f.Path == link));
            Assert.AreEqual("game.iso", search.Inside(link, FileKind.Disc, default).Single().Name);
            Assert.IsEmpty(search.Find(FileKind.Disc, search.Roots(null), default));
            using var stop = new CancellationTokenSource();
            stop.Cancel();
            Assert.ThrowsExactly<OperationCanceledException>(() => search.Inside(link, FileKind.Disc, stop.Token));
        }
        finally { Directory.Delete(link); }
    }

    [TestMethod]
    public void HeldDirectionsRepeatButActionsAndReactivationNeverDo()
    {
        var input = new PadButtons();
        Assert.IsNull(input.Read([Xbox(4096)], 0));
        Assert.IsNull(input.Read([Xbox()], 10));
        Assert.AreEqual("down", input.Read([Xbox(2)], 20)?.Action);
        Assert.IsNull(input.Repeat(419));
        Assert.AreEqual("down", input.Repeat(420)?.Action);
        Assert.IsNull(input.Repeat(519));
        Assert.AreEqual("down", input.Repeat(520)?.Action);
        Assert.AreEqual("cross", input.Read([Xbox(4096)], 530)?.Action);
        Assert.IsNull(input.Repeat(1530));
        input.Reset();
        Assert.IsNull(input.Read([Xbox(4096)], 2000));
        Assert.IsNull(input.Read([Xbox()], 2100));
        var left = PadDevices.XboxPad(0, new PadDevices.State { X = short.MinValue });
        Assert.AreEqual("left", input.Read([left], 2200)?.Action);
        var right = PadDevices.XboxPad(0, new PadDevices.State { RY = short.MinValue });
        Assert.AreEqual("scrollDown", input.Read([right], 2300)?.Action);
        var nintendo = Xbox() with { Model = "switch2" };
        Assert.AreEqual("circle", new PadPress("cross", nintendo).Action);
        Assert.AreEqual("cross", new PadPress("circle", nintendo).Action);
        Assert.AreEqual("A", PadPress.Printed("cross", nintendo.Model));
        Assert.AreEqual("B", PadPress.Printed("circle", nintendo.Model));
    }

    [TestMethod]
    [DataRow(SystemColorMode.Dark)]
    [DataRow(SystemColorMode.Classic)]
    public void PadFromDiscAndArchiveToPlay(SystemColorMode mode)
    {
        var release = WithMenu();
        File.WriteAllBytes(Path.Combine(home, release.ArchiveName), release.Archive);
        string roms = Directory.CreateDirectory(Path.Combine(home, "Emulation", "roms", "ps2")).FullName;
        File.WriteAllBytes(Path.Combine(roms, "Second disc.iso"), TinyDisc.Japanese);
        HiddenDesktop.Run(() => new MainWindow([TinyDisc.Game], Places, Github, null, new Rectangle(0, 0, 1280, 800)), async form =>
        {
            var window = (MainWindow)form;
            var hand = new Hand(window);
            window.Search.Places = () => [home];
            var pad = new PlayerPad(window, text => PortSays(text, "controllers.json"));
            var local = Xbox();
            bool front = true;
            window.Pads.Local = () => [local];
            window.Pads.InFront = () => front;
            void Input(ushort buttons)
            {
                local = Xbox(buttons);
                window.Pads.Tick();
            }
            void Tap(ushort buttons) { Input(buttons); Input(0); }
            void Go(Control stop)
            {
                foreach (string action in pad.Paths()[stop])
                    Tap(action switch { "up" => 1, "down" => 2, "left" => 4, _ => 8 });
                Assert.AreEqual(stop, window.ActiveControl);
            }
            const ushort yes = 4096, back = 8192;
            Input(0);
            front = false;
            Input(yes);
            front = true;
            Input(yes);
            Assert.IsNull(window.Current);
            Input(0);
            Go(hand.Button("Choose disc image…"));
            Tap(yes);
            var files = hand.All<ListBox>().Single();
            await Until(() => files.Items.Count == 3);
            window.Pads.Tick();
            Assert.AreEqual("My disc.iso", ((FileEntry)files.SelectedItem!).Name);
            Assert.Contains("Japanese version", ((FileEntry)files.Items[1]).Detail);
            Capture(window, $"{mode}-800-found");
            Tap(2); Tap(2); Tap(yes);
            await Until(() => files.Items.Count == 1);
            Tap(yes);
            await Until(() => files.Items.Count > 1);
            window.Pads.Tick();
            Capture(window, $"{mode}-800-folder");
            Tap(back);
            await Until(() => files.Items.Count == 1);
            Tap(back);
            await Until(() => files.SelectedIndex == 2);
            Tap(1); Tap(1); Tap(yes);
            await hand.Sees("This is the American version, and the copy is complete.");
            Go(hand.All<TextLink>().Single(l => l.Text.Contains("Install")));
            Tap(yes);
            await Until(() => files.Items.Count == 2);
            Tap(yes);
            await hand.Sees("Ready to play. Press both sticks for one second for the in-game menu.", "Mods");
            PortSays(Three());
            hand.Card.Mods.RefreshAnswer();
            await hand.Card.Mods.Pending;
            await Until(() => window.Pads.Last is not null);
            await pad.Report();
            await pad.Go(hand.All<TextLink>().Single(l => l.Text == "&Mods"));
            await pad.Press("cross", "cross");
            await hand.Card.Mods.Pending;
            Assert.IsTrue(ModList.Read(ListFile).IsOn("new-game-plus"));
            string mod = Moon();
            await pad.Go(hand.Button("Add a mod…"));
            await pad.Press("cross");
            await Until(() => files.Items.Cast<FileEntry>().Any(i => i.Path == mod));
            int index = files.Items.Cast<FileEntry>().ToList().FindIndex(i => i.Path == mod);
            for (int i = 0; i < index; i++) await pad.Press("down");
            Assert.AreEqual(mod, ((FileEntry)files.SelectedItem!).Path);
            await pad.Press("cross");
            await hand.Sees("“Moon jump” was added.");
            await pad.Press("circle");
            PortSays(JsonSerializer.Serialize(new ControllerReport([Xbox(16)]), PortAnswers.Json), "controllers.json");
            var command = await Started();
            Assert.Contains(Disc, command);
            Assert.IsTrue(File.Exists(Path.Combine(Installed, "closed")), "The controller reader did not close before the game started.");
            window.Pads.Tick();
            Assert.IsNull(window.Pads.Last);
            Assert.IsTrue(hand.Card.Port.Pads.Playing);
            Tap(yes);
            Assert.IsNull(window.Current);
            End(0);
            await hand.Sees("Play");
        }, mode, dpi96: true);
    }

    [TestMethod]
    public void PadReturningToTheWindowWaitsForARelease()
    {
        Install(WithMenu());
        PortSays(Three());
        InWindow(async hand =>
        {
            var window = (MainWindow)hand.Window;
            var pad = new PlayerPad(window, text => PortSays(text, "controllers.json")) { Model = "dualsense" };
            await hand.Sees(Ready, "Mods");
            await Until(() => window.Pads.Last is not null);
            await pad.Report();
            var mods = hand.All<TextLink>().Single(l => l.Text == "&Mods");
            await pad.Go(mods);
            Assert.IsTrue(pad.Paths().ContainsKey(hand.Button("Exit")));
            await hand.Sees("Ready to play. Click the touchpad for the in-game menu.");
            Assert.IsTrue(window.ClientRectangle.Contains(window.Frame.Bounds));
            hand.Card.Port.PlayerSettings.Set("controller", "cross", "touchpad");
            hand.Card.LookForGame();
            await hand.Sees("Ready to play. Press both sticks for one second for the in-game menu.");
            hand.Card.Port.PlayerSettings.Set("controller dualsense", "cross", "cross");
            hand.Card.LookForGame();
            Assert.IsTrue(hand.All<Label>().Any(l => l.Text.Contains("Click the touchpad")), "The model override frees the touchpad.");
            window.Pads.InFront = () => false;
            window.Pads.Tick();
            await Until(() => File.Exists(Path.Combine(Installed, "closed")));
            Assert.IsFalse(window.Frame.Visible);
            var held = Xbox(4096) with { Model = pad.Model };
            PortSays(JsonSerializer.Serialize(new ControllerReport([held]), PortAnswers.Json), "controllers.json");
            window.Pads.InFront = () => true;
            await Until(() => window.Pads.Last is [var now] && now.Buttons.Contains("cross"));
            Assert.IsNull(window.Current);
            Assert.AreEqual(mods, window.ActiveControl);
            await pad.Report();
            await pad.Press("cross");
            Assert.AreEqual(hand.Card.ModsPage, window.Current);
            await pad.Press("circle");
            Assert.AreEqual(mods, window.ActiveControl);
            var mouse = Message.Create(window.Handle, 0x201, 0, 0);
            Application.FilterMessage(ref mouse); // exercise this window's filter without sending anything to Windows
            Assert.IsFalse(window.Legend.Visible || window.Frame.Visible);
            hand.DoesNotSee("Exit");
            await hand.Sees(Ready);
        });
    }

    [TestMethod]
    [DataRow(SystemColorMode.Dark)]
    [DataRow(SystemColorMode.Classic)]
    public void PadQuestionStartsAtCancel(SystemColorMode mode)
    {
        Install(WithMenu());
        PortSays(Answer(state: "asks"));
        HiddenDesktop.Run(() => new MainWindow([TinyDisc.Game], Places, Github, Disc, new Rectangle(0, 0, 1280, 800)), async form =>
        {
            var window = (MainWindow)form;
            var hand = new Hand(window);
            var pad = new PlayerPad(window, text => PortSays(text, "controllers.json")) { Model = "dualsense" };
            await hand.Sees(Ready);
            await hand.Card.Mods.Pending;
            await Until(() => window.Pads.Last is not null);
            await pad.Report();
            await pad.Press("circle"); // let the controller hints appear before measuring positions
            await pad.Go(hand.All<TextLink>().Single(l => l.Text == "&Mods"));
            await pad.Press("cross");
            await hand.Card.Mods.Pending;
            await pad.Report("cross");
            await hand.Sees("Switch it on");
            Assert.AreEqual(hand.Button("Cancel"), window.ActiveControl);
            pad.Paths();
            Capture(window, $"{mode}-800-question");
            await pad.Report("cross", "right");
            Assert.AreEqual(hand.Button("Switch it on"), window.ActiveControl);
            await pad.Report("cross");
            Assert.AreEqual(hand.Card.ModsPage.Question, window.Current);
            await pad.Report();
            await pad.Press("circle");
            Assert.IsFalse(hand.All<CheckBox>().First().Checked);
            Assert.IsFalse(File.Exists(ListFile));
            var before = hand.Card.Mods.Saving;
            await pad.Press("cross", "right", "cross");
            // Closing the question queues the answer. The previous check can still be the last one here.
            await Until(() => hand.Card.Mods.Saving != before);
            await hand.Card.Mods.Pending;
            Assert.AreEqual(new string('f', 64), hand.Card.Port.PlayerSettings.Get("allowed code", "moon-jump"));
            Assert.IsTrue(ModList.Read(ListFile).IsOn("moon-jump"));
        }, mode, dpi96: true);
    }

    // DrawToBitmap paints siblings in reverse order and covers the frame. PrintWindow captures their on-screen order.
    static void Capture(MainWindow window, string name)
    {
        if (Environment.GetEnvironmentVariable(Pictures) is not string folder) return;
        Directory.CreateDirectory(folder);
        using var capture = new Bitmap(window.Width, window.Height);
        using var graphics = Graphics.FromImage(capture);
        var dc = graphics.GetHdc();
        try { Assert.IsTrue(PrintWindow(window.Handle, dc, 2)); }
        finally { graphics.ReleaseHdc(dc); }
        capture.Save(Path.Combine(folder, $"live-{name}.png"), System.Drawing.Imaging.ImageFormat.Png);
    }

    [System.Runtime.InteropServices.DllImport("user32")]
    static extern uint GetDpiForWindow(nint window);

    [System.Runtime.InteropServices.DllImport("user32")]
    static extern bool PrintWindow(nint handle, nint dc, int flags);

    [TestMethod]
    [DataRow(800)]
    [DataRow(720)]
    public void PadArrowsReachEveryPage(int height)
    {
        Install(WithMenu());
        PortSays(Three() + Answer(4).Split("\r\n", 2)[1]);
        Directory.CreateDirectory(Path.Combine(Player, "cards"));
        Directory.CreateDirectory(Path.Combine(Player, "cards before mods", "2026-12-26 12-00-01"));
        File.WriteAllBytes(Path.Combine(home, "Japan.iso"), TinyDisc.Japanese);
        HiddenDesktop.Run(() => new MainWindow([TinyDisc.Game], Places, Github, Disc, new Rectangle(0, 0, 1280, height)), async form =>
        {
            var window = (MainWindow)form;
            window.Search.Places = () => [home];
            var hand = new Hand(window);
            var pad = new PlayerPad(window, text => PortSays(text, "controllers.json"));
            await hand.Sees(Ready, "Mods");
            await hand.Card.Mods.Pending;
            await Until(() => window.Pads.Last is not null);
            await pad.Report();

            async Task Open(Control target)
            {
                await pad.Go(target);
                await pad.Press("cross");
                pad.Paths();
                Assert.IsFalse(hand.All<Panel>().Any(c => c.HorizontalScroll.Visible), $"Horizontal scrolling in {window.Current}");
            }

            async Task Back(Page? expected)
            {
                await pad.Press("circle");
                Assert.AreEqual(expected, window.Current);
            }

            var settings = hand.Card.SettingsPage;
            var mods = hand.Card.ModsPage;
            await Open(hand.All<TextLink>().Single(l => l.Text.Contains("tested")));
            await Back(null);
            await Open(hand.All<TextLink>().Single(l => l.Text == "&Settings"));
            foreach (string name in new[] { "Picture…", "Controls…" })
            {
                await Open(hand.Button(name));
                await Until(() => window.Current is OptionsPage);
                var tabs = hand.All<TabControl>().Single();
                for (int index = 0; index < tabs.TabCount; index++)
                {
                    Assert.AreEqual(index, tabs.SelectedIndex);
                    pad.Paths();
                    await pad.Press("r1");
                }
                await Back(settings);
            }
            await Open(hand.Button("Regional content…"));
            await Open(hand.Button("Choose Japanese…"));
            Assert.IsInstanceOfType<FilePage>(window.Current);
            await Back(settings.Regional);
            await Back(settings);
            await Open(hand.Button("Use another folder…"));
            var folders = hand.All<ListBox>().Single();
            await Until(() => folders.SelectedItem is FileEntry entry && entry.Path == Player);
            await pad.Press("cross");
            await Until(() => folders.SelectedItem is FileEntry { Name: "Use this folder" });
            await pad.Press("cross");
            await hand.Sees("The settings, saves and logs in this folder are used from now on.");
            Assert.AreEqual(settings, window.Current);
            await Back(null);
            await Open(hand.All<TextLink>().Single(l => l.Text == "&Mods"));
            await mods.Model.Pending;
            await Open(hand.Button("Saves…"));
            await Open(hand.Button("Put back"));
            Assert.AreEqual(hand.Button("Cancel"), window.ActiveControl);
            await Back(mods.Copies);
            await Back(mods);
            await Open(hand.Button("Add a mod…"));
            Assert.IsInstanceOfType<FilePage>(window.Current);
            await Back(mods);
            await Open(hand.Button("Choose the disc…"));
            Assert.IsInstanceOfType<FilePage>(window.Current);
            await Back(mods);
            await Open(hand.All<Button>().First(b => b.AccessibleName == "Settings of New Game Plus"));
            var view = PadLayout.View(mods.Options)!;
            await pad.Send(PadDevices.XboxPad(0, new PadDevices.State { RY = short.MinValue }));
            await pad.Report();
            int scrolled = -view.AutoScrollPosition.Y;
            Assert.IsGreaterThan(0, scrolled);
            await pad.Press("r1");
            Assert.IsGreaterThan(scrolled, -view.AutoScrollPosition.Y);
            Assert.IsTrue(view.RectangleToScreen(view.ClientRectangle).Contains(PadLayout.Face(window.ActiveControl!)));
            await pad.Press("l1");
            await Open(hand.Button("Choose the disc…"));
            var list = hand.All<ListBox>().Single();
            await Until(() => list.Items.Count > 1);
            if (((FileEntry)list.SelectedItem!).Name != "Japan.iso") await pad.Press("down");
            await pad.Press("cross");
            await Until(() => hand.Card.Port.PlayerSettings.Get("game", "jp_disc")?.EndsWith("Japan.iso") == true);
            await mods.Model.Pending;
            await Back(mods);
            await Open(hand.All<Button>().First(b => b.AccessibleName == "Settings of Moon jump"));
            var number = hand.All<NumericUpDown>().First();
            await pad.Go(number);
            decimal was = number.Value;
            await pad.Press(number.Maximum == was ? "left" : "right");
            Assert.AreNotEqual(was, number.Value);
            await Back(mods);
            await Back(null);
        }, dpi96: true);
    }

    [TestMethod]
    public void PadOnOlderPortCanLeaveKeyAssignment()
    {
        Install(support: false);
        HiddenDesktop.Run(() => new MainWindow([TinyDisc.Game], Places, Github, Disc, new Rectangle(0, 0, 1280, 720)), async form =>
        {
            var window = (MainWindow)form;
            var hand = new Hand(window);
            var pad = new PlayerPad(window, _ => Assert.Fail("Old port asked for controllers"));
            var local = Xbox();
            window.Pads.Local = () => [local];
            void Tap(ushort buttons)
            {
                local = Xbox(buttons);
                window.Pads.Tick();
                local = Xbox();
                window.Pads.Tick();
            }
            void Open(Control target)
            {
                foreach (string action in pad.Paths()[target])
                    Tap(action switch { "up" => 1, "down" => 2, "left" => 4, _ => 8 });
                Assert.AreEqual(target, window.ActiveControl);
                Tap(4096);
            }
            await hand.Sees("Ready to play.", "Settings");
            window.Pads.Tick();
            Open(hand.All<TextLink>().Single(l => l.Text == "&Settings"));
            Open(hand.Button("Change the keys…"));
            pad.Paths();
            Tap(4096);
            var key = (KeyButton)window.ActiveControl!;
            Assert.IsTrue(key.Waiting);
            Tap(2);
            Assert.AreEqual(key, window.ActiveControl);
            Tap(8192);
            Assert.IsFalse(key.Waiting);
            Tap(8192);
            Assert.AreEqual(hand.Card.SettingsPage, window.Current);
            Tap(8192);
            Assert.IsNull(window.Current);
        }, dpi96: true);
    }

    [TestMethod]
    [DataRow(800, SystemColorMode.Dark)]
    [DataRow(800, SystemColorMode.Classic)]
    [DataRow(720, SystemColorMode.Dark)]
    public void PadToModsAndBack(int height, SystemColorMode mode)
    {
        Install(WithMenu());
        PortSays(Three());
        var game = TinyDisc.Game with { Name = "Ape Escape 3" };
        new Settings(Places.Settings).SetFolder(game, Player);
        HiddenDesktop.Run(() => new MainWindow([game], Places, Github, Disc, new Rectangle(0, 0, 1280, height)), async form =>
        {
            var window = (MainWindow)form;
            var hand = new Hand(window);
            var pad = new PlayerPad(window, text => PortSays(text, "controllers.json"));
            async Task Picture(string name)
            {
                await Task.Yield();
                Assert.AreEqual(96u, GetDpiForWindow(window.Handle));
                foreach (var font in hand.All<Control>().Select(c => c.Font).Distinct())
                {
                    using var path = new System.Drawing.Drawing2D.GraphicsPath();
                    path.AddString("H", font.FontFamily, (int)font.Style, font.SizeInPoints * 96 / 72, Point.Empty, StringFormat.GenericTypographic);
                    Assert.IsGreaterThanOrEqualTo(9f, path.GetBounds().Height, font.ToString());
                }
                Assert.AreEqual(new Size(1280, height), window.Size);
                Assert.IsTrue(window.Frame.Visible && window.Legend.Visible);
                Assert.IsTrue(window.Frame.Bounds.Contains(window.RectangleToClient(PadLayout.Face(window.ActiveControl!))));
                Assert.IsFalse(window.HorizontalScroll.Visible);
                Assert.IsTrue(window.ClientRectangle.Contains(window.Legend.Bounds), window.Legend.Bounds.ToString());
                Capture(window, $"{mode}-{height}-{name}");
            }

            await hand.Sees(Ready, "Mods");
            await hand.Card.Mods.Pending;
            await Until(() => window.Pads.Last is not null);
            await pad.Report();
            await pad.Press("circle");
            Assert.IsNull(window.Current);
            var mods = hand.All<TextLink>().Single(c => c.Text == "&Mods");
            await pad.Go(mods);
            Assert.DoesNotContain("Back", window.Legend.AccessibleName!);
            await hand.Sees("Ready to play. Press both sticks for one second for the in-game menu.");
            await Picture("home");
            await pad.Press("cross");
            await hand.Card.Mods.Pending;
            var tick = hand.All<CheckBox>().First();
            Assert.AreEqual(tick, window.ActiveControl);
            Assert.AreEqual("New Game Plus", tick.Text);
            await pad.Press("cross");
            await hand.Card.Mods.Pending;
            Assert.IsTrue(tick.Checked);
            await Picture("mods");
            pad.Paths();
            await pad.Press("right");
            var settings = window.ActiveControl!;
            Assert.AreEqual("Settings of New Game Plus", settings.AccessibleName);
            await pad.Press("cross");
            Assert.AreEqual(hand.Card.ModsPage.Options, window.Current);
            await Picture("story");
            var choice = hand.All<ComboBox>().Single();
            await pad.Go(choice);
            await pad.Press("cross", "down", "circle");
            Assert.AreEqual("Nothing", choice.Text);
            await pad.Press("cross", "down");
            string preview = choice.Text;
            Assert.AreNotEqual("Nothing", preview);
            hand.Card.Mods.RefreshAnswer();
            await hand.Card.Mods.Pending;
            Assert.AreEqual(preview, choice.Text);
            await pad.Press("cross");
            Assert.AreNotEqual("Nothing", choice.Text);
            await pad.Press("circle");
            Assert.AreEqual(settings, window.ActiveControl);
            await pad.Press("circle");
            Assert.AreEqual(mods, window.ActiveControl);
        }, mode, dpi96: true);
    }
}
