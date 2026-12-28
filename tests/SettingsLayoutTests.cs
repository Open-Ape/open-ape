using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace OpenApe.Tests;

public sealed partial class ComfortTests
{
    static void Activate(Hand hand) => typeof(Form).GetMethod("OnActivated", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(hand.Window, [EventArgs.Empty]);

    // Whoever just presses Play should have heard of the menu.
    [TestMethod]
    public void CardNamesTheKeyOfTheMenu()
    {
        string disc = Path.Combine(home, "My disc.iso");
        File.WriteAllBytes(disc, TinyDisc.American);
        void InCard(Func<Hand, Task> script) => HiddenDesktop.Run(
            () => new MainWindow([TinyDisc.Game], new Places(home, home), new GitHub(server.Address, TimeSpan.FromSeconds(1), _ => TimeSpan.Zero), disc),
            window => script(new Hand(window)));
        Install(hasMenu: false);
        Own("[menu]\nkey = F2\n");  // from a newer version
        InCard(async hand => await hand.Sees("Ready to play."));
        Install();
        File.Delete(FilePath);
        InCard(async hand =>
        {
            await hand.Sees("Ready to play. While you play, F1 opens the menu.");
            foreach (var (text, sentence) in new[]
            {
                ("[menu]\nkey = leftshift ; mine\n", " While you play, Left Shift opens the menu."), ("[menu]\nkey =\n", ""), ("[menu]\nkey = Nonsense\n", ""),
                ("[sound]\nvolume = 3\n", " While you play, F1 opens the menu."),
                // What the game needs stays with the game, whether the player has chosen it or not.
                ("[keys]\ncross = K, f1\n", ""), ("[menu]\nkey = L\n", ""), ("[menu]\nkey = L\n[keys]\ncircle = M\n", " While you play, L opens the menu."),
            })
            {
                Own(text);
                Activate(hand);
                await hand.Sees("Ready to play." + sentence);
            }
        });
    }

    [TestMethod]
    public void PageShowsWhatTheGameHasChangedMeanwhile()
    {
        Install();
        InSettings(async hand =>
        {
            Own("[sound]\nvolume = 33\n[picture]\nbrightness = 20\n[controller]\ntriangle = l1\nl1 = triangle\n");
            Activate(hand);
            Assert.AreEqual(33, hand.All<TrackBar>().Single(b => b.AccessibleName == "Volume").Value);
            Assert.IsTrue(hand.Button("Picture…").Visible);
            hand.DoesNotSee("Full screen");
            // What the player has just moved is not lost, although it is not in the file yet.
            hand.Slide("Volume", 34);
            Activate(hand);
            Assert.AreEqual("34", Own().Get("sound", "volume"));
            Assert.AreEqual(34, hand.All<TrackBar>().Single(b => b.AccessibleName == "Volume").Value);
            await Open(hand, "Picture");
            var brightness = hand.All<TrackBar>().Single(b => b.AccessibleName == "Brightness");
            Assert.AreEqual(20, brightness.Value);
            Own("[picture]\nbrightness = 21\n");
            Activate(hand);
            Assert.AreEqual(21, brightness.Value);
            Assert.AreEqual("[picture]\nbrightness = 21\n", File.ReadAllText(FilePath));
            brightness.Value = 22;
            Activate(hand);
            await Until(() => Own().Get("picture", "brightness") == "22" && brightness.Value == 22);
        });
    }

    [TestMethod]
    [DataRow(100)]
    [DataRow(200)]
    [DataRow(300)]
    public void ALongBindingFitsWithLargeText(int percent)
    {
        Install();
        InSettings(async hand =>
        {
            hand.Window.AutoSize = false;
            hand.Window.MinimumSize = Size.Empty;
            hand.Window.ClientSize = hand.Window.LogicalToDeviceUnits(new Size(600, 430));
            hand.Window.Font = new Font("Segoe UI", percent / 10f);
            await Open(hand, "Controls");
            var binding = hand.All<KeyButton>().First(b => b.Text == "Backspace");
            int width = TextRenderer.MeasureText(binding.Text, binding.Font, Size.Empty, TextFormatFlags.NoPadding).Width;
            Assert.IsTrue(binding.Width >= width, $"Backspace needs {width} pixels, got {binding.Width}.");
            Assert.IsTrue(binding.Focus());
            hand.Window.SelectNextControl(binding, true, true, true, false);
            Assert.IsInstanceOfType<KeyButton>(hand.Focused);
        });
    }

    [TestMethod]
    public void PictureUsesTheInstalledWordsAndChangesOnlyItsOwnLines()
    {
        var list = JsonSerializer.Deserialize<SettingList>(List(), PortAnswers.Json)!;
        var later = new Setting("picture", "offset", "Offset", "", "vector", "0 0");
        Install(JsonSerializer.Serialize(list with { Settings = [.. list.Settings, later] }, PortAnswers.Json));
        const string own = "[picture]\noffset = 9 8\nscale = 01\nbrightness = 0 ; dark\nslanted = on\nwidth = 700\ncard = \"Example GPU\"\n[sound]\nvolume = 12\n";
        var file = Own(own);
        InSettings(async hand =>
        {
            await Open(hand, "Picture");
            await hand.Sees("Keep the path in focus.");
            CollectionAssert.AreEqual(new[] { "Auto", "1×", "3×" }, Offered(hand, "Detail level"));
            var slopes = hand.All<CheckBox>().Single(c => c.Text == "Sloping surfaces");
            Assert.AreEqual(("1×", true), (hand.Chosen("Detail level"), slopes.Checked));
            var brightness = hand.All<TrackBar>().Single(c => c.AccessibleName == "Brightness");
            Assert.AreEqual((0, 180, 0), (brightness.Minimum, brightness.Maximum, brightness.Value));
            Assert.AreEqual(own, File.ReadAllText(FilePath));
            // Not every step of a slider is written, but the last one is, whatever comes next.
            for (int i = 1; i < 30; i++) brightness.Value = i;
            Assert.AreEqual(own, File.ReadAllText(FilePath));
            hand.Choose("Detail level", "3×");
            Assert.AreEqual(("29", "3"), (file.Get("picture", "brightness"), file.Get("picture", "scale")));
            await hand.Sees("Detail level: 3× now.");
            hand.Slide("Contrast", 150);
            await Until(() => file.Get("picture", "contrast") == "150");
            hand.Choose("Television", "Curved");
            hand.All<TabControl>().Single().SelectedIndex = 1;
            CollectionAssert.IsSubsetOf(new[] { "Automatic", "Example GPU" }, Offered(hand, "Graphics card"));
            Assert.AreEqual("Example GPU", hand.Chosen("Graphics card"));
            Assert.AreEqual("700 × 720", hand.Chosen("Window size"), "A size of the player's own is one of them.");
            hand.Choose("Window size", "640 × 480");
            await hand.Sees("Window size: 640 × 480 now.");
            Assert.AreEqual(("640", "480"), (file.Get("picture", "width"), file.Get("picture", "height")));
            hand.Choose("Graphics card", "Automatic");
            await hand.Sees("Graphics card: Automatic now.");
            Assert.AreEqual("", file.Get("picture", "card"));
            hand.All<TabControl>().Single().SelectedIndex = 0;
            hand.Press("Back to the usual values");
            await hand.Sees("The picture is as usual again.");
            Assert.AreEqual(("no", false), (file.Get("picture", "slanted"), slopes.Checked));
            Assert.AreEqual(("90", "none"), (file.Get("picture", "brightness"), file.Get("picture", "television")));
            Assert.AreEqual("640", file.Get("picture", "width"), "The window is on another page.");
            Assert.AreEqual("9 8", file.Get("picture", "offset"), "There is no editor for this setting.");
            Assert.AreEqual("auto", file.Get("picture", "scale"));
            hand.Slide("Colour", 7);
            hand.Press("Back");
            Assert.AreEqual("7", file.Get("picture", "colour"));
            Assert.Contains("brightness = 90 ; dark", File.ReadAllText(FilePath));
            Assert.AreEqual("12", file.Get("sound", "volume"));
        });
    }

    [DllImport("user32")]
    static extern nint SendMessageW(nint window, int message, nint w, nint l);

    [TestMethod]
    public void WheelMovesThePageAndNoSetting()
    {
        Install();
        InSettings(async hand =>
        {
            await Open(hand, "Picture");
            hand.Window.AutoSize = false;
            var tab = hand.All<TabPage>().Single();
            hand.All<TabControl>().Single().Dock = DockStyle.None;
            hand.All<TabControl>().Single().Height = 150;
            await Until(() => tab.VerticalScroll.Visible);
            foreach (Control under in new Control[] { Box(hand, "Detail level"), hand.All<TrackBar>().First() })
            {
                tab.AutoScrollPosition = Point.Empty;
                const int wheel = 0x20A, down = -120;
                SendMessageW(under.Handle, wheel, down << 16, 0);
                Assert.AreEqual(-120, tab.AutoScrollPosition.Y, $"{under.AccessibleName}");
            }
            Assert.AreEqual(("Auto", 90), (hand.Chosen("Detail level"), hand.All<TrackBar>().First().Value));
            await Task.Delay(400);
            Assert.IsFalse(File.Exists(FilePath));
        });
    }

    [TestMethod]
    public void ValuesAreReadAsThePortReadsThem()
    {
        var list = JsonSerializer.Deserialize<SettingList>(List(), PortAnswers.Json)!;
        void Is(string? expected, string section, string name, string written) => Assert.AreEqual(expected, list.Find(section, name)!.Read(written, list), $"{name} = {written}");
        Is("3", "picture", "scale", "003");
        Is("auto", "picture", "scale", "AUTO");
        Is(null, "picture", "scale", "0auto");
        Is(null, "picture", "scale", "00");
        Is(null, "speed", "fast", "02");  // this one is a word for the port
        Is("90", "picture", "brightness", "090");
        Is(null, "picture", "brightness", "+90");
        Is(null, "picture", "brightness", "181");
        Is("Example GPU", "picture", "card", "\"Example GPU\" the good one");
        Is("\"half", "picture", "card", "\"half");
        Is("yes", "speed", "sound", "On");
        Is(null, "speed", "sound", "y");
        Is("F1", "menu", "key", "f1");
        Is("", "menu", "key", "");
        Is(null, "menu", "key", "F1 F2");
        Is("E Space", "keys", "r1", "e, space");
        Is(null, "keys", "r1", "E Nonsense");
        Is(null, "controller", "cross", "");
        Is("", "controller", "l2", "");
        Is("", "keys", "cross", "");  // only a button is needed in any case
        Is("yes", "picture", "slanted", "1");
        Is(null, "picture", "slanted", "16");
        Is("none", "controllers", "player1", "NONE");
        Is("dualsense:Ä", "controllers", "player1", "dualsense:Ä");
        Is(null, "controllers", "player1", "");
    }

    [TestMethod]
    [DataRow(100, SystemColorMode.Dark)]
    [DataRow(150, SystemColorMode.Classic)]
    [DataRow(200, SystemColorMode.Dark)]
    public void PagesAreNamedAndReachableAtLargerTextSizes(int percent, SystemColorMode mode)
    {
        string? list = Environment.GetEnvironmentVariable("OPEN_APE_SETTINGS_LIST");
        Install(list is null ? null : File.ReadAllText(list));
        Report(Pad("dualsense:1"));
        InSettings(async hand =>
        {
            await hand.Sees("Controls…", "Picture…");
            if (percent != 100)
            {
                hand.Window.AutoSize = false;
                hand.Window.MinimumSize = Size.Empty;
                hand.Window.ClientSize = hand.Window.LogicalToDeviceUnits(new Size(600, 430));
            }
            hand.Window.Font = new Font("Segoe UI", percent / 10f);  // not made earlier: the scale of the screen counts from the first window on
            var number = hand.All<Label>().Single(l => l.Text == "80%");
            Assert.IsTrue(number.Width >= TextRenderer.MeasureText(number.Text, number.Font, Size.Empty, TextFormatFlags.NoPadding).Width, $"The volume is cut off: {number.Size}");
            foreach (string name in new[] { "Controls", "Picture" })
            {
                await Open(hand, name);
                var tabs = hand.All<TabControl>().Single();
                if (name == "Controls") await Until(() => Offered(hand, "Layout for").Length == 2);
                foreach (TabPage tab in tabs.TabPages)
                {
                    tabs.SelectedTab = tab;
                    await Task.Delay(70);
                    var views = hand.All<Control>().Where(c => c is ButtonBase or ListControl or TrackBar && c.Enabled).ToArray();
                    var reached = new HashSet<Control>();
                    hand.Window.SelectNextControl(null, true, true, true, true);
                    while (hand.Focused is Control now && reached.Add(now)) hand.Window.SelectNextControl(now, true, true, true, true);
                    foreach (var control in views)
                    {
                        Assert.IsFalse(string.IsNullOrWhiteSpace(control.AccessibilityObject.Name), $"{tab.Text} {control} has no name.");
                        Assert.Contains(control, reached, $"{tab.Text} {control} is unreachable.");
                        Assert.IsTrue(control.Width > 16 && control.Height > 10, $"{tab.Text} {control} {control.Size}");
                        if (control is ButtonBase { Text: not "" } text) IsWhole(text, tab);
                        if (control is TrackBar bar) Assert.AreEqual(bar.Parent!.Controls.OfType<Label>().Single().Text, bar.AccessibilityObject.Value, "A screen reader says another number.");
                    }
                    Assert.IsFalse(tab.HorizontalScroll.Visible, $"{tab.Text} is wider than its window.");
                    tab.AutoScrollPosition = Point.Empty;
                    tabs.Focus();
                    await Task.Delay(50);
                    hand.Capture("OPEN_APE_PICTURES", $"{name}-{tab.Text.Replace(' ', '-')}-{percent}");
                    Assert.IsTrue(tab.ClientSize.Height > tab.Font.Height * 2, $"{tab.Text} {tab.ClientSize}");
                    foreach (var table in hand.All<TableLayoutPanel>().Where(tab.Contains))
                    {
                        var cells = table.Controls.Cast<Control>().Where(c => c.Visible).ToArray();
                        foreach (var (i, cell) in cells.Index())
                            foreach (var next in cells.Skip(i + 1))
                                Assert.IsFalse(cell.Bounds.IntersectsWith(next.Bounds), $"{tab.Text}: {cell} {cell.Bounds} overlaps {next} {next.Bounds}");
                        var heights = table.GetRowHeights();
                        foreach (var row in cells.GroupBy(table.GetRow))
                            Assert.IsLessThanOrEqualTo(row.Max(c => c.Height + c.Margin.Vertical) + 2, heights[row.Key], $"{tab.Text}: there is a gap around \"{row.First().Text}\".");
                    }
                    if (tab.Text == "Buttons")
                    {
                        foreach (var box in new[] { Box(hand, "Layout for"), Box(hand, "Button layout") })
                            foreach (var text in Offered(hand, box.AccessibleName!).Take(2))
                                Assert.IsTrue(box.Width >= TextRenderer.MeasureText(text, box.Font, Size.Empty, TextFormatFlags.NoPadding).Width
                                    + SystemInformation.VerticalScrollBarWidth, $"\"{text}\" is cut off in {box.Size}.");
                        Press(Binding(hand, "Cross"));
                        await Task.Delay(50);
                        hand.Capture("OPEN_APE_PICTURES", $"Waiting-{percent}");
                        var focus = (ButtonBase)hand.Focused!;
                        IsWhole(focus, tab);
                        var rect = tab.RectangleToClient(focus.RectangleToScreen(focus.ClientRectangle));
                        Assert.IsTrue(tab.ClientRectangle.Contains(rect), $"{tab.Text} {tab.ClientSize} {rect}");
                        hand.Type(Keys.Escape);
                    }
                    if (tab.Text == "Players and sticks")
                    {
                        var sticks = hand.All<LiveSticks>().Single();
                        Assert.IsTrue(sticks.Height <= tab.ClientSize.Height, $"{sticks.Size} exceeds {tab.ClientSize}");
                    }
                }
                hand.Type(Keys.Escape);
                await hand.Sees("Controls…", "Picture…");
            }
            Assert.IsFalse(File.Exists(FilePath));
        }, mode);
    }

    // Nothing of the text is cut off, also not where it needs a second line.
    static void IsWhole(ButtonBase control, TabPage tab)
    {
        var room = new Size(control is KeyButton ? control.Width - 8 : int.MaxValue, int.MaxValue);
        var text = TextRenderer.MeasureText(control.Text, control.Font, room, TextFormatFlags.WordBreak | TextFormatFlags.NoPadding);
        Assert.IsTrue(control.Height >= text.Height && control.Width >= text.Width, $"{tab.Text}: \"{control.Text}\" needs {text} and has {control.Size}.");
        Assert.IsLessThanOrEqualTo(tab.ClientSize.Width, tab.PointToClient(control.PointToScreen(new Point(control.Width, 0))).X, $"{tab.Text}: \"{control.Text}\" goes beyond the edge.");
    }
}
