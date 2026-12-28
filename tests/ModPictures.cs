using System.Text;
using System.Text.Json;

namespace OpenApe.Tests;

public sealed partial class ModPageTests
{
    static async Task CheckPicture(Hand hand, string title)
    {
        await Task.Delay(40);
        hand.Capture("OPEN_APE_MOD_PICTURES", title);
        foreach (var panel in hand.All<ScrollableControl>().Where(p => p.AutoScroll))
            Assert.IsFalse(panel.HorizontalScroll.Visible, $"{title}: horizontal scrolling in {panel}");
        foreach (var parent in hand.All<TableLayoutPanel>())
        {
            var cells = parent.Controls.Cast<Control>().Where(c => c.Visible).ToArray();
            foreach (var (i, cell) in cells.Index())
                foreach (var next in cells.Skip(i + 1))
                    Assert.IsFalse(cell.Bounds.IntersectsWith(next.Bounds), $"{title}: {cell} {cell.Bounds} overlaps {next} {next.Bounds}");
        }
    }

    // Only descriptions and settings. The answers and the disc in these pictures are made by the tests.
    string Three()
    {
        var lines = new List<string> { Empty };
        string[] bundled = ["new-game-plus", "camera-stick", "cheats"];
        Directory.CreateDirectory(Path.Combine(Installed, "mods"));
        File.WriteAllText(Path.Combine(Installed, "mods", "list.json"), JsonSerializer.Serialize(new { format = 1, mods = bundled.Select(id => new { id }) }));
        foreach (string id in bundled)
        {
            string folder = Directory.CreateDirectory(Path.Combine(Installed, "mods", id)).FullName;
            string file = Path.Combine(folder, "mod.json");
            File.Copy(Path.Combine(AppContext.BaseDirectory, "three", id + ".json"), file, true);
            var info = ModJson.Read(File.ReadAllBytes(file));
            lines.Add(JsonSerializer.Serialize(new
            {
                id, folder, name = info.Text("name"), version = info.Text("version"), from = "port", state = "fits",
                kinds = new[] { "code" }, changes = info.Text("changes"), source = true, sum = "", code_sum = new string('a', 64),
                wins = Array.Empty<object>(), says = Array.Empty<string>(),
                from_disc = id == "new-game-plus" ? new { disc = "jp", what = info.Field("from_disc").Text("what"), needed = false, state = AsTheImageIs } : null,
            }));
        }
        return string.Join("\r\n", lines) + "\r\n";
    }

    [TestMethod]
    [DataRow(100, SystemColorMode.Dark)]
    [DataRow(100, SystemColorMode.Classic)]
    [DataRow(125, SystemColorMode.Dark)]
    [DataRow(150, SystemColorMode.Dark)]
    public void ThreeModsAtAGlance(int percent, SystemColorMode mode)
    {
        Install();
        string answer = Three();
        PortSays(answer);
        var game = TinyDisc.Game with { Name = "Ape Escape 3" };
        new Settings(Places.Settings).SetFolder(game, Player);
        HiddenDesktop.Run(() => new MainWindow([game], Places, Github, Disc), async window =>
        {
            var hand = new Hand(window);
            await hand.Sees("Ready to play.");
            window.AutoSize = false;
            window.MinimumSize = Size.Empty;
            using var font = new Font("Segoe UI", percent / 10f);
            window.Font = font;
            window.Size = new Size(1108, 721);
            await OpenMods(hand);
            string title = $"three-{mode}-{percent}";
            await CheckPicture(hand, title);
            var boxes = hand.All<CheckBox>().ToArray();
            CollectionAssert.AreEqual(new[] { "New Game Plus", "Modern camera", "Cheats" }, boxes.Select(b => b.Text).ToArray());
            var buttons = hand.All<Button>().Where(b => b.Text.Replace("&", "") == "Settings…").ToArray();
            Assert.HasCount(3, buttons);
            foreach (var (i, box) in boxes.Index())
            {
                Assert.IsFalse(box.Checked);
                Assert.AreEqual(box.Text, box.AccessibilityObject.Name);
                Assert.AreEqual($"Settings of {box.Text}", buttons[i].AccessibilityObject.Name);
                Assert.IsTrue(box.Font.Bold && box.Font.Size > font.Size);
                string line = hand.Card.Mods.Data!.Rows[i].Description;
                StringAssert.Contains(box.AccessibleDescription, line);
                var about = hand.All<Label>().Single(l => l.Text == line);
                Assert.IsFalse(about.AutoEllipsis);
                Assert.IsGreaterThanOrEqualTo(about.GetPreferredSize(new Size(about.Width, 0)).Height, about.Height);
            }
            foreach (string text in new[] { "program code", "By Open-Ape", "1.0.0", "Play with mods", "higher one", "Remove" })
                hand.DoesNotSee(text);
            await hand.Sees("Not included without the Japanese disc: Four cut rooms (pirate harbor, fishing village, vent tunnel, twins' room). Everything else works with the disc you have.", "Choose the disc…");
            var discLine = hand.All<Label>().Single(l => l.Text.StartsWith("Not included without"));
            float pixels = discLine.Font.SizeInPoints * discLine.DeviceDpi / 72f;
            Assert.IsTrue(discLine.Font.Equals(font) || Math.Abs(MathF.Round(pixels) - pixels) < .01f);
            Assert.AreEqual(ContentAlignment.TopLeft, discLine.TextAlign);
            Assert.IsFalse(hand.All<Panel>().Any(p => p.VerticalScroll.Visible));
            if (percent != 100) return;

            var page = hand.Card.ModsPage;
            File.WriteAllBytes(Japan, TinyDisc.Japanese);
            Choose(Japan);
            page.Model.RefreshAnswer();
            await page.Model.Pending;
            await hand.Sees("With your Japanese disc: Four cut rooms (pirate harbor, fishing village, vent tunnel, twins' room).");
            hand.DoesNotSee("Choose the disc…");
            await CheckPicture(hand, title + "-japan");
            if (mode != SystemColorMode.Dark) return;
            Choose("");
            page.Model.RefreshAnswer();
            await page.Model.Pending;
            var lineOfStory = hand.All<Label>().Single(l => l.Text.StartsWith("Adds a second story"));
            Hand.Click(lineOfStory, 10, 10);
            await page.Model.Pending;
            Assert.IsTrue(boxes[0].Checked);
            Assert.IsFalse(page.Model.Data!.Rows[0].Apart);
            foreach (var tick in boxes[1..3])
            {
                tick.Focus();
                hand.Type(Keys.Space);
                await page.Model.Pending;
                Assert.IsTrue(tick.Checked);
            }
            hand.DoesNotSee("Changes apply");
            await CheckPicture(hand, "three-on");
            hand.Press("Back");
            await hand.Sees("Mods: New Game Plus, Modern camera, Cheats");
            await CheckPicture(hand, "game-card");
            await OpenMods(hand);
            OpenSettings(hand, 0);
            const string usual = "Back to the usual settings";
            hand.DoesNotSee(usual);
            hand.DoesNotSee("Keep saves apart");
            Assert.HasCount(13, hand.All<CheckBox>().ToArray());
            Assert.HasCount(1, hand.All<ComboBox>().ToArray());
            string[] groups = ["Your new story", "What is in it", "Extras"];
            CollectionAssert.AreEqual(groups, hand.All<Label>().Where(l => groups.Contains(l.Text)).Select(l => l.Text).ToArray());
            await hand.Sees("Not included without the Japanese disc: Four cut rooms (pirate harbor, fishing village, vent tunnel, twins' room). Everything else works with the disc you have.");
            await CheckPicture(hand, "story-top");
            hand.Button("Choose the disc…").Focus();
            await CheckPicture(hand, "story-rooms");
            hand.Choose("What comes along", "Gadgets and morphs");
            await hand.Card.Mods.Saving;
            hand.Button(usual).Focus();
            await CheckPicture(hand, "story-end");
            hand.Press(usual);
            await hand.Card.Mods.Saving;
            Assert.AreEqual("Nothing", hand.Chosen("What comes along"));
            hand.DoesNotSee(usual);
            hand.Press("Back");

            string extra = Answer();
            PortSays(With(answer, 3, new { state = "left out", says = new[] { "This version needs an update. Get the latest version of the game." } })
                + extra.Split("\r\n")[1]);
            page.Model.RefreshAnswer();
            await page.Model.Pending;
            var view = hand.All<Panel>().Single(p => p.AutoScroll);
            view.AutoScrollPosition = new Point(0, view.VerticalScroll.Maximum);
            await hand.Sees("Added by you", "Version 1.0.0, by somebody");
            await CheckPicture(hand, "added-and-left-out");
            OpenSettings(hand, 3);
            await hand.Sees("Show its folder", "Remove");
            hand.DoesNotSee("Up");
            hand.DoesNotSee("Down");
            hand.Press("Back");
            PortSays(answer + extra.Split("\r\n")[1]);
            page.Model.RefreshAnswer();
            await page.Model.Pending;
            Hand.Click(hand.All<CheckBox>().Last(), 35, 10);
            await page.Model.Pending;
            hand.Press("Back");
            await hand.Sees("Mods: New Game Plus and 3 more");
        }, mode);
    }

    // The first release with both pages. Use its actual number so a version check cannot hide Mods from this release.
    [TestMethod]
    [DataRow(100, SystemColorMode.Classic)]
    [DataRow(100, SystemColorMode.Dark)]
    [DataRow(150, SystemColorMode.Classic)]
    [DataRow(150, SystemColorMode.Dark)]
    [DataRow(200, SystemColorMode.Classic)]
    [DataRow(200, SystemColorMode.Dark)]
    public void ModsAndSettingsTogether(int percent, SystemColorMode mode)
    {
        string? list = Environment.GetEnvironmentVariable("OPEN_APE_SETTINGS_LIST");
        const string id = "settings-in-groups";
        string answer = Answer().Replace("0.3.0", "0.1.4").Replace("moon-jump", id).Replace("Moon jump", "Settings in groups");
        Directory.Move(Path.Combine(Mods, "moon-jump"), Path.Combine(Mods, id));
        File.Copy(ModFormatTests.Example($"mods/{id}/mod.json"), Path.Combine(Mods, id, "mod.json"), true);
        ModList.Change(Mods, saved => saved.Switch(id, true));
        Install(new TinyPort("0.1.4", allDiscs: true, more: new()
        {
            [TinyPort.SettingsName] = Encoding.UTF8.GetBytes(TinyPort.UsualSettings + TinyPort.MoreSettings + "\n[menu]\nkey = F1\n[mods]\non = yes\n"),
            ["settings.json"] = Encoding.UTF8.GetBytes(list is null ? ComfortTests.List() : File.ReadAllText(list)),
            ["check.txt"] = Encoding.UTF8.GetBytes(answer),
        }));
        InWindow(async hand =>
        {
            await hand.Sees("Ready to play, with 1 mod. While you play, F1 opens the menu.", "Mods: Settings in groups", "Settings");
            var window = hand.Window;
            window.AutoSize = false;
            window.MinimumSize = Size.Empty;
            using var font = new Font("Segoe UI", percent / 10f);
            window.Font = font;
            foreach (var size in new[] { new Size(800, 560), window.LogicalToDeviceUnits(new Size(1180, 820)) })
            {
                window.Size = size;
                window.AutoScrollPosition = Point.Empty;
                async Task Picture(string name)
                {
                    string title = $"{mode}-{percent}-{window.Width}-{name}";
                    await CheckPicture(hand, title);
                    if (name == "card") Assert.IsFalse(window.HorizontalScroll.Visible, title);
                    if (name is "options" or "regional")
                    {
                        foreach (var cell in hand.All<Control>().Where(c => c is ButtonBase or PathLabel or TrackBar or ComboBox))
                        {
                            Assert.IsGreaterThan(cell.Font.Height, cell.Width, $"{title}: {cell} {cell.Bounds}");
                            if (cell is TrackBar) Assert.IsGreaterThan(2 * cell.Font.Height, cell.Width, title);
                            if (cell is ButtonBase button)
                                Assert.IsTrue(button.Width >= button.PreferredSize.Width || button.Height > 2 * button.Font.Height,
                                    $"{title}: {button.Text} needs {button.PreferredSize} and has {button.Size}");
                        }
                    }
                }

                await Picture("card");
                var mods = hand.All<TextLink>().Single(link => link.Text == "&Mods: Settings in groups");
                window.ScrollControlIntoView(mods);
                await Picture("links");
                Assert.IsTrue(window.ClientRectangle.Contains(window.RectangleToClient(mods.RectangleToScreen(mods.ClientRectangle))));
                hand.Follow("Settings");
                await hand.Sees("Picture…", "Controls…", "Regional content…");
                await Picture("options");
                var volume = hand.All<TrackBar>().Single();
                Hand.TurnWheel(volume);
                Assert.AreEqual(80, volume.Value);
                foreach (string page in new[] { "Picture", "Controls" })
                {
                    hand.Press(page + "…");
                    await Until(() => hand.All<TabControl>().Any());
                    var tabs = hand.All<TabControl>().Single();
                    foreach (TabPage tab in tabs.TabPages)
                    {
                        tabs.SelectedTab = tab;
                        await Picture(tab.Text.Replace(' ', '-'));
                    }
                    hand.Press("Back");
                }
                hand.Press("Regional content…");
                await Picture("regional");
                var voices = hand.All<ComboBox>().First();
                Hand.TurnWheel(voices);
                Assert.AreEqual(0, voices.SelectedIndex);
                hand.DoesNotSee("Choose your image of it first.");
                hand.Button("Use only the American disc").Focus();
                await Picture("regional-choices");
                hand.Press("Back");
                hand.Press("Back");
                await OpenMods(hand);
                hand.Press("Settings…");
                await Picture("groups");
                var headings = hand.All<Label>().Where(l => l.Text is "Moving" or "Looks" or "Saves").Select(l => l.Text).ToArray();
                CollectionAssert.AreEqual(new[] { "Moving", "Looks", "Saves" }, headings);
                hand.All<CheckBox>().Last().Checked = true;
                await hand.Card.Mods.Saving;
                hand.Button("Back to the usual settings").Focus();
                await Picture("group-saves");
                hand.Press("Back");
                hand.Press("Back");
            }
        }, mode);
    }

    [TestMethod]
    [DataRow(100, SystemColorMode.Classic)]
    [DataRow(100, SystemColorMode.Dark)]
    [DataRow(150, SystemColorMode.Classic)]
    [DataRow(150, SystemColorMode.Dark)]
    [DataRow(200, SystemColorMode.Classic)]
    [DataRow(200, SystemColorMode.Dark)]
    public void ModsAtEachTextSize(int percent, SystemColorMode mode)
    {
        Install();
        InWindow(async hand =>
        {
            await hand.Sees("Ready to play.", "Mods");
            var window = hand.Window;
            window.AutoSize = false;
            window.MinimumSize = Size.Empty;
            using var font = new Font("Segoe UI", percent / 10f);
            window.Font = font;
            foreach (var size in new[] { new Size(800, 560), window.LogicalToDeviceUnits(new Size(1180, 820)) })
            {
                window.Size = size;
                string title = $"{mode}-{percent}-{window.Width}";

                async Task Picture(string name)
                {
                    await CheckPicture(hand, $"{title}-{name}");
                    var controls = hand.All<Control>().Where(c => c is ButtonBase or ListControl or NumericUpDown or TextLink && c.Enabled).ToArray();
                    var reached = new HashSet<Control>();
                    window.SelectNextControl(null, true, true, true, true);
                    while (hand.Focused is Control now && reached.Add(now))
                        window.SelectNextControl(now, true, true, true, true);
                    foreach (var control in controls)
                    {
                        Assert.IsFalse(string.IsNullOrWhiteSpace(control.AccessibilityObject.Name), $"{title} {name}: no name for {control}");
                        Assert.IsTrue(reached.Contains(control) || reached.Any(control.Contains), $"{title} {name}: Tab missed {control}");
                        Assert.IsTrue(control.Width > 16 && control.Height > 10, $"{title} {name}: {control} {control.Size}");
                        if (control is Button button)
                        {
                            Size words = TextRenderer.MeasureText(button.Text, button.Font, Size.Empty, TextFormatFlags.NoPadding);
                            Assert.IsTrue(words.Height <= button.Height && words.Width <= button.Width, $"{title} {name}: {button} {button.Size}");
                        }
                    }
                }

                async Task Open(string lines, int count)
                {
                    PortSays(lines);
                    await OpenMods(hand);
                    Assert.AreEqual(count, hand.All<CheckBox>().Count());
                }

                await Open(Empty, 0);
                await hand.Sees("No mods yet. Choose Add a mod or drop a mod here.");
                await Picture("empty");
                hand.Press("Back");
                Enable();
                await Open(Answer(), 1);
                await Picture("one");
                SwitchOff(hand);
                await hand.Card.Mods.Pending;
                await Picture("off");
                hand.Press("Switch them on");
                hand.Press("Settings…");
                await Picture("settings");
                hand.Press("Back");
                Directory.CreateDirectory(Path.Combine(Player, "cards before mods", "2026-12-26 12-00-01"));
                hand.Press("Saves…");
                await Picture("saves");
                hand.Press("Back");
                hand.Press("Back");
                foreach (string state in new[] { "none", "gone", "here" })
                {
                    Choose(state == "none" ? "" : @"D:\Images of my own discs\PlayStation 2\Japan\Ape Escape 3 (Japan), the copy that I made in winter.iso");
                    await Open(AnswerWithDisc(state), 1);
                    if (state == "none") await Picture("disc-missing");
                    hand.Press("Settings…");
                    await Picture($"disc-{state}");
                    hand.Press("Back");
                    hand.Press("Back");
                }
                await Open(Answer(30, longName: true), 30);
                var ticks = hand.All<CheckBox>().ToArray();
                ticks[1].Focus();
                await Picture("thirty");
                Assert.IsFalse(ticks[1].Checked);
                Assert.IsTrue(ticks[1].Enabled);
                Assert.AreEqual(Application.IsDarkModeEnabled, ticks[1].BackColor.GetBrightness() < 0.5f);
                ticks[2].Focus();
                await Picture("broken");
                hand.Press("Back");
                File.Delete(ListFile);
                await Open(Answer(state: "asks"), 1);
                hand.All<CheckBox>().Single().Focus();
                hand.Type(Keys.Space);
                await hand.Sees("Switch it on");
                await Picture("consent");
                hand.Press("Cancel");
                hand.Press("Back");
                Enable();
                await Open(Answer(), 1);
                hand.Press("Back");
                File.Copy(ModFormatTests.Example("start/stopped-in-a-mod.txt"), Path.Combine(Mods, "start.txt"), true);
                hand.Press("Play");
                await hand.Sees("Try again");
                await Picture("recovery");
                hand.Press("Cancel");
                await Until(() => hand.Button("Play").Enabled);
                File.Delete(ListFile);
            }
        }, mode);
    }
}
