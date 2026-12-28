using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace OpenApe.Tests;

[TestClass]
public sealed partial class ModPageTests
{
    readonly string home = Directory.CreateTempSubdirectory("open-ape-page-").FullName;
    readonly FalseGitHub server = new();
    Places Places => new(home, home);
    string Player => Places.PlayerOf(TinyDisc.Game);
    string Disc => Path.Combine(home, "My disc.iso");
    string Installed => Path.Combine(Places.PortOf(TinyDisc.Game), "0.3.0");
    string Mods => Path.Combine(Player, "mods");
    string Ini => Path.Combine(Player, TinyPort.SettingsName);
    string ListFile => Path.Combine(Mods, "list.json");

    [TestInitialize]
    public void Prepare()
    {
        File.WriteAllBytes(Disc, TinyDisc.American);
        Directory.CreateDirectory(Mods);
    }

    [TestCleanup]
    public void Clean()
    {
        PortAnswers.WaitForEnd();
        var port = new Port(TinyDisc.Game, Github, Places, new(Places.Settings));
        if (port.FindRunning() is RunningGame game)
        {
            using var process = game.Process;
            if (!File.Exists(Path.Combine(Player, "end"))) End(0);  // or the test has just told it so
            if (!process.WaitForExit(3000)) { process.Kill(); process.WaitForExit(); }
        }
        server.Dispose();
        for (int tries = 0; ; tries++)
            try { Directory.Delete(home, true); return; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException && tries < 50) { Thread.Sleep(100); }
    }

    TinyPort Release(string version, string answer, bool support = true) => new(version, more: new()
    {
        [TinyPort.SettingsName] = Encoding.UTF8.GetBytes(TinyPort.UsualSettings + (support ? "\n[mods]\non = yes\nfolder = mods\n" : "")),
        ["check.txt"] = Encoding.UTF8.GetBytes(answer),
    });

    const string Empty = """{"format":1,"port":"0.3.0","interface":0,"disc":"us","cards":"cards","says":[]}""";

    void Install(string answer = Empty, string version = "0.3.0", bool support = true) => Install(Release(version, answer, support));

    void Install(TinyPort port)
    {
        string path = Path.Combine(home, "port.zip");
        File.WriteAllBytes(path, port.Archive);
        var versions = new PortFolder(Places.PortOf(TinyDisc.Game), TinyPort.Name);
        using (versions.Lock()) versions.Install(path, null, false, new(), CancellationToken.None);
    }

    GitHub Github => new(server.Address, TimeSpan.FromSeconds(2), _ => TimeSpan.Zero);

    void InWindow(Func<Hand, Task> script, SystemColorMode mode = SystemColorMode.Dark) => HiddenDesktop.Run(
        () => new MainWindow([TinyDisc.Game], Places, Github, Disc), w => script(new Hand(w)), mode);

    // What the port says from now on. It may be reading the last answer at this moment.
    void PortSays(string answer, string name = "check.txt")
    {
        string file = Path.Combine(Installed, name);
        File.WriteAllText(file + ".new", answer);
        Files.Patiently(() => File.Move(file + ".new", file, true));
    }

    // By then the disc has been checked and the port has answered, so nothing on the page moves by itself.
    static async Task<ModRows> OpenMods(Hand hand)
    {
        await Until(() => hand.All<Button>().Any(b => b.Text == "&Play" && b.Enabled) && hand.All<TextLink>().Any(l => l.Text.StartsWith("&Mods")));
        await hand.Card.Mods.Pending;
        hand.Follow(hand.All<TextLink>().Single(l => l.Text.StartsWith("&Mods")).Text.Replace("&", ""));
        await hand.Card.Mods.Pending;
        return (ModRows)hand.Card.ModsPage.Controls.Cast<Control>().SelectMany(Inside).Single(c => c is ModRows);

        static IEnumerable<Control> Inside(Control control) => control.Controls.Cast<Control>().SelectMany(c => Inside(c).Prepend(c));
    }

    static void OpenSettings(Hand hand, int index)
    {
        var button = hand.All<Button>().Where(b => b.Text == "&Settings…").ElementAt(index);
        button.Focus();
        button.PerformClick();
    }

    void SwitchOff(Hand hand)
    {
        new PortSettings(Ini, null).Set("mods", "on", "no");
        hand.Card.Mods.RefreshAnswer();
    }

    static async Task Until(Func<bool> condition)
    {
        for (int i = 0; i < 400; i++)
        {
            if (condition()) return;
            await Task.Delay(20);
        }
        Assert.Fail("No change in eight seconds.");
    }

    string Answer(int count = 1, string state = "fits", bool apart = false, bool longName = false)
    {
        var lines = new List<string> { apart ? Empty.Replace("\"cards\":\"cards\"", "\"cards\":\"cards with mods\"") : Empty };
        for (int i = 0; i < count; i++)
        {
            string id = i == 0 ? "moon-jump" : $"signs-{i}";
            string folder = Path.Combine(Mods, id);
            Directory.CreateDirectory(folder);
            string name = i == 0 ? "Moon jump" : $"New signs {i}";
            if (i == 1 && longName) name = "Ocean " + new string('z', 350);
            string info = File.ReadAllText(ModFormatTests.Example(i == 0 ? "mods/moon-jump/mod.json" : "mods/smallest/mod.json"));
            if (i != 0) info = info.Replace("smallest", id).Replace("Smallest", name)
                .Replace("\"format\":", "\"about\":\"A new set of pictures for the signs you see along the way.\",\"format\":");
            File.WriteAllText(Path.Combine(folder, "mod.json"), info);
            string status = i == 0 ? state : i == 2 ? "left out" : "fits";
            bool code = status == "asks";
            string[] says = code ? ["It has program code that you have not allowed yet."] :
                status == "left out" ? ["It was made for an older version of the port and has to be built again."] : [];
            lines.Add(JsonSerializer.Serialize(new
            {
                id, folder, name, version = "1.0.0", from = "player", state = status, why = status == "left out" ? "older" : null,
                kinds = new[] { code ? "code" : "textures" }, changes = i == 0 && apart ? "progress" : "look",
                source = true, sum = new string('a', 64), code_sum = code ? new string('f', 64) : "", wins = Array.Empty<object>(), says,
            }));
        }
        return string.Join("\r\n", lines) + "\r\n";
    }

    // The same answer with other entries in one of its lines. The first line is about the whole list.
    static string With(string answer, int line, object changes)
    {
        var lines = answer.Split("\r\n");
        var entries = JsonNode.Parse(lines[line])!.AsObject();
        foreach (var (name, value) in JsonSerializer.SerializeToNode(changes)!.AsObject()) entries[name] = value?.DeepClone();
        lines[line] = entries.ToJsonString();
        return string.Join("\r\n", lines);
    }

    // A mod has other words in its description from now on.
    void Describe(string id, string text, string other)
    {
        string file = Path.Combine(Mods, id, "mod.json"), info = File.ReadAllText(file);
        StringAssert.Contains(info, text);
        File.WriteAllText(file, info.Replace(text, other));
    }

    void Enable() => ModList.Change(Mods, l => l.Switch("moon-jump", true));

    void End(int code)
    {
        File.WriteAllText(Path.Combine(Player, "end.new"), code.ToString());
        File.Move(Path.Combine(Player, "end.new"), Path.Combine(Player, "end"));
    }

    async Task<string[]> Started()
    {
        string path = Path.Combine(Player, "started.txt");
        await Until(() => File.Exists(path));
        // The file can be visible while the rename still holds a sharing lock on it.
        var lines = Files.Patiently(() => File.ReadAllLines(path));
        Files.Patiently(() => File.Delete(path));
        return lines;
    }

    [TestMethod]
    public async Task OnlyTheNewPortGetsTheDiscAndTheQuestion()
    {
        Install(File.ReadAllText(ModFormatTests.Example("check/good-every-state.txt")));
        File.WriteAllText(Path.Combine(Installed, "slow"), "600");
        var port = new Port(TinyDisc.Game, Github, Places, new(Places.Settings));
        var answer = port.CheckModsAsync(new DiscImage(Disc, DiscState.Complete), CancellationToken.None);
        string asked = Path.Combine(Installed, "asked-mods");
        await Until(() => File.Exists(asked));
        Assert.IsNull(port.FindRunning());
        Assert.HasCount(7, (await answer)!.Mods);
        CollectionAssert.AreEqual(new[] { "--settings", Ini, "--disc", Disc, "--check-mods", "json" }, File.ReadAllLines(asked));
        File.WriteAllText(Path.Combine(Installed, "fails"), "");
        Assert.IsNull(await port.CheckModsAsync(null, CancellationToken.None));
    }

    [TestMethod]
    public async Task AQuestionIsNeverTakenForAGame()
    {
        Install(Answer());
        var port = new Port(TinyDisc.Game, Github, Places, new(Places.Settings));
        // Programs begin and end all the time here, also in the middle of a look.
        var time = Stopwatch.StartNew();
        var asking = Task.Run(async () => { while (time.Elapsed < TimeSpan.FromSeconds(2)) Assert.IsNotNull(await port.CheckModsAsync(null, CancellationToken.None)); });
        while (!asking.IsCompleted) Assert.IsNull(port.FindRunning());
        await asking;

        // Another window of the launcher has asked this one.
        File.WriteAllText(Path.Combine(Installed, "slow"), "700");
        var start = port.StartOf(null, port.PlayerSettings);
        foreach (string option in new[] { "--check-mods", "json" }) start.ArgumentList.Add(option);
        (start.RedirectStandardOutput, start.CreateNoWindow) = (true, true);
        using var other = Process.Start(start)!;
        while (!other.HasExited) Assert.IsNull(port.FindRunning());

        using var game = port.Start(new DiscImage(Disc, DiscState.Complete)).Process;
        await Started();  // Windows may not know the main module immediately after Process.Start.
        using var found = port.FindRunning()?.Process;
        Assert.IsNotNull(found);
        Assert.AreEqual(game.Id, found.Id);
        End(0);
        await game.WaitForExitAsync();
    }

    [TestMethod]
    [DataRow("0.1.3", true)]
    [DataRow("0.1.4-beta.1", true)]
    [DataRow("0.1.4", false)]
    public void AnOldPortIsNotAskedEvenWithNewPlayerSettings(string version, bool support)
    {
        Install(Empty, version, support);
        File.WriteAllText(Ini, "[mods]\non = yes\n");
        InWindow(async hand =>
        {
            await hand.Sees("Ready to play.");
            hand.DoesNotSee("Mods");
            await Task.Delay(200);
            Assert.IsFalse(File.Exists(Path.Combine(Places.PortOf(TinyDisc.Game), version, "asked-mods")));
        });
    }

    [TestMethod]
    public void ASecondDropDuringThePortCheckIsInstalledBeforeTheBatchEnds()
    {
        Install();
        InWindow(async hand =>
        {
            await OpenMods(hand);
            string first = ModFolderTests.Zip(Path.Combine(home, "first.zip"));
            string second = ModFolderTests.Zip(Path.Combine(home, "second.zip"), "2.0.0");
            File.WriteAllText(Path.Combine(Installed, "slow"), "800");
            var page = hand.Card.ModsPage;
            var installing = page.AddAsync(first);
            await Until(() => !page.Model.Busy && !installing.IsCompleted && Directory.Exists(Path.Combine(Mods, "moon-jump")));
            await page.AddAsync(second);
            await installing;
            Assert.AreEqual("2.0.0", ModInfo.In(Path.Combine(Mods, "moon-jump"))!.Version.ToString());
        });
    }

    [TestMethod]
    public void DroppingAZipDoesNotReplaceTheDiscAndConsentDefaultsToCancel()
    {
        Install();
        InWindow(async hand =>
        {
            await OpenMods(hand);
            await hand.Sees("No mods yet. Choose Add a mod or drop a mod here.");
            foreach (string text in new[] { "Up", "Down", "Settings…", "Remove" }) hand.DoesNotSee(text);
            PortSays(Answer(state: "asks"));
            Directory.Delete(Path.Combine(Mods, "moon-jump"), true);
            hand.Drop(ModFolderTests.Zip(Path.Combine(home, "renamed.data"), add: zip => zip.CreateEntry("code/test.o")));
            await hand.Sees("“Moon jump” was added. It has program code and stays off until you switch it on.");
            Assert.IsFalse(ModList.Read(ListFile).IsOn("moon-jump"));
            hand.Type(Keys.Space);  // the new row has the focus
            await hand.Sees("“Moon jump” contains program code", "Switch it on", "Cancel");
            Assert.AreEqual("Cancel", hand.Focused!.Text.Replace("&", ""));
            StringAssert.Contains(hand.Focused.AccessibleDescription, "It can read and change your files");
            Assert.IsTrue(hand.All<Label>().Any(label => label.Text.StartsWith("Nobody at Open-Ape has checked it.")), "a paragraph of its own");
            hand.Type(Keys.Enter);
            await hand.Sees("Add a mod…", "“Moon jump” stays off.");
            Assert.IsFalse(ModList.Read(ListFile).IsOn("moon-jump"));
            hand.All<CheckBox>().Single().Focus();
            hand.Type(Keys.Space);
            await hand.Sees("Switch it on");
            PortSays(Answer());
            hand.Press("Switch it on");
            await Until(() => ModList.Read(ListFile).IsOn("moon-jump"));
            Assert.AreEqual(new string('f', 64), hand.Card.Port.PlayerSettings.Get("allowed code", "moon-jump"));
            Assert.IsFalse(File.ReadAllText(ListFile).Contains("code_allowed"));
            hand.Press("Back");
            await hand.Sees("Mods: Moon jump", "Ready to play, with 1 mod.");
            hand.Drop(Disc);
            await hand.Sees("This is the American version, and the copy is complete.");
        });
    }

    [TestMethod]
    public void SettingsCanBeChangedAndResetWithoutTouchingTheSaves()
    {
        Install(Answer());
        InWindow(async hand =>
        {
            await OpenMods(hand);
            hand.Press("Settings…");
            hand.Tick("A second jump in the air");
            hand.Choose("How high", "Like on the moon");
            var number = hand.All<NumericUpDown>().Single();
            number.UpButton();
            Assert.AreEqual(0.6m, number.Value);
            hand.Tick("Keep saves apart");
            await hand.Card.Mods.Saving;
            var saved = ModJson.Read(File.ReadAllBytes(ListFile)).GetProperty("mods")[0];
            Assert.IsTrue(saved.GetProperty("saves_apart").GetBoolean());
            Assert.AreEqual("moon", saved.GetProperty("settings").GetProperty("height").GetString());
            Assert.IsTrue(saved.GetProperty("settings").GetProperty("extra").GetBoolean());
            hand.Press("Back to the usual settings");
            await hand.Card.Mods.Saving;
            Assert.AreEqual("A lot", hand.Chosen("How high"));
            Assert.AreEqual(0.5m, number.Value);
            hand.Press("Back");
            hand.Press("Saves…");
            await hand.Sees("Normal saves", "Saves with mods");
            Assert.IsFalse(Directory.Exists(Path.Combine(Player, "cards")));
        });
    }

    [TestMethod]
    [DataRow("mode", "On its own, this mod uses your normal saves and keeps best times. The game copies your saves once before you play.")]
    [DataRow("future", "With this on, the game leaves your normal saves alone.")]
    [DataRow("look", "With this on, the game leaves your normal saves alone.")]
    [DataRow("play", "With this on, the game leaves your normal saves alone. If you use normal saves, the game shows new best times but won’t save them.")]
    [DataRow("progress", "This mod uses separate saves. Your normal saves stay as they are.")]
    public void ThePageOfAModSaysWhatBecomesOfTheSaves(string changes, string says)
    {
        Install(With(Answer(), 1, new { changes }));
        InWindow(async hand =>
        {
            await OpenMods(hand);
            hand.Press("Settings…");
            await hand.Sees(says);
            hand.Press("Back");
        });
    }

    [TestMethod]
    public void PlayWaitsUntilAnUpdateHasFinishedOrBeenCancelled()
    {
        Install(Answer());
        var update = Release("0.4.0", Empty);
        server.Publish(update);
        server.Files[FalseGitHub.StorageOf(update)] = request => OpenApe.Tests.Answer.File(update.Archive, request) with { StandsStillAfter = 60000 };
        InWindow(async hand =>
        {
            await hand.Sees("Get it (1 MB)");
            hand.Press("Get it (1 MB)");
            await hand.Sees("Downloading the port.");
            bool play = hand.Card.CanPlay;
            hand.Press("Cancel");
            await hand.Sees("Stopped. What has arrived is kept for the next try.");
            Assert.IsFalse(play);
            Assert.IsTrue(hand.Card.CanPlay);
        });
    }

    [TestMethod]
    [DataRow("OK")]
    [DataRow("Back to 0.3.0")]
    public void UpdateSaysWhichModNoLongerFitsAndOffersTheWayBack(string choice)
    {
        Install(Answer());
        Enable();
        server.Publish(Release("0.4.0", Answer(state: "left out").Replace("0.3.0", "0.4.0")));
        InWindow(async hand =>
        {
            await hand.Sees("Get it (1 MB)");
            hand.Press("Get it (1 MB)");
            await hand.Sees("Back to 0.3.0", "OK",
                "Version 0.4.0 is here. Your mod no longer fits. “Moon jump” is left out. It was made for an older version of the port and has to be built again.");
            // The new version is busy with a question, and Windows does not let go of its folder before that has ended.
            string next = Path.Combine(Places.PortOf(TinyDisc.Game), "0.4.0"), asked = Path.Combine(next, "asked-mods"), stubborn = Path.Combine(next, "stubborn");
            await hand.Card.Mods.Pending;
            File.WriteAllText(stubborn, "");
            File.Delete(asked);
            hand.Card.Mods.RefreshAnswer();
            await Until(() => File.Exists(asked));
            await Task.Delay(200);
            foreach (string file in new[] { asked, stubborn }) File.Delete(file);  // a version with files of somebody else is never deleted
            hand.Press(choice);
            if (choice == "OK") hand.DoesNotSee("Back to 0.3.0");
            else await hand.Sees("Ready to play, with 1 mod.");
            Assert.AreEqual("&Play", hand.Focused?.Text);
            Assert.AreEqual(choice == "OK", Directory.Exists(next));
            Assert.IsTrue(ModList.Read(ListFile).IsOn("moon-jump"));
        });
    }

    [TestMethod]
    public void OrderFollowsBothTheButtonsAndAltWithArrows()
    {
        var answer = Answer(2);
        Install(answer);
        InWindow(async hand =>
        {
            var list = await OpenMods(hand);
            var lines = answer.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
            foreach (bool keyboard in new[] { false, true })
                foreach (bool up in new[] { false, true })
                {
                    PortSays(string.Join('\n', up ? lines : [lines[0], lines[2], lines[1]]));
                    if (keyboard)
                    {
                        list.FocusMod("moon-jump");
                        var command = typeof(Control).GetMethod("ProcessCmdKey", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
                        Assert.IsTrue((bool)command.Invoke(list, [new Message(), Keys.Alt | (up ? Keys.Up : Keys.Down)])!);
                    }
                    else
                    {
                        OpenSettings(hand, up ? 1 : 0);
                        hand.Press(up ? "Up" : "Down");
                    }
                    await hand.Card.Mods.Saving;
                    if (!keyboard) Assert.AreEqual(up ? "&Down" : "&Up", hand.Focused?.Text);
                    Assert.AreEqual("moon-jump", hand.Card.Mods.Data!.Rows[up ? 0 : 1].Mod.Id);
                    await hand.Card.Mods.Pending;
                    Assert.AreEqual("moon-jump", hand.Card.Mods.Data!.Rows[up ? 0 : 1].Mod.Id);
                    if (!keyboard) hand.Press("Back");
                    Assert.AreEqual(up ? "moon-jump" : "signs-1", ModJson.Read(File.ReadAllBytes(ListFile)).GetProperty("mods")[0].GetProperty("id").GetString());
                }

            OpenSettings(hand, 0);
            hand.Press("Remove");
            hand.Press("Cancel");
            Assert.IsTrue(Directory.Exists(Path.Combine(Mods, "moon-jump")));
            hand.Press("Remove");
            await hand.Sees("“Moon jump” will be deleted from this PC. Your saves stay.");
            PortSays(string.Join('\n', [lines[0], lines[2]]));
            hand.Press("Remove");
            await hand.Sees("“Moon jump” was removed.");
            await Until(() => list.Controls.OfType<CheckBox>().Count() == 1);
            Assert.IsFalse(Directory.Exists(Path.Combine(Mods, "moon-jump")));
            Assert.IsTrue(Directory.Exists(Path.Combine(Mods, "signs-1")));
        });
    }

    [TestMethod]
    public void RestoreFromThePageAndRestoreTheOriginalAgain()
    {
        Install();
        var saves = new ModSaves(Path.Combine(Player, "cards"));
        Directory.CreateDirectory(saves.Normal);
        string original = Path.Combine(saves.Normal, "save");
        File.WriteAllText(original, "today");
        string before = Directory.CreateDirectory(Path.Combine(saves.Before, "2026-12-25 12-00-00")).FullName;
        File.WriteAllText(Path.Combine(before, "save"), "earlier");
        InWindow(async hand =>
        {
            await OpenMods(hand);
            hand.Press("Saves…");
            foreach (var expected in new[] { "earlier", "today" })
            {
                // The newest copies of each kind come first, and those of the launcher stand below the ones of the port.
                var buttons = hand.All<Button>().Where(b => b.AccessibleName?.StartsWith("Put back the saves from ") == true);
                (expected == "today" ? buttons.Last() : buttons.First()).PerformClick();
                await hand.Sees("Put these saves back?");
                hand.Press("Put back");
                await Until(() => File.Exists(original) && File.ReadAllText(original) == expected);
                await hand.Card.Port.Saving;
                await hand.Sees("Your saves are back. The previous ones are in the list of copies.");
            }
        });
    }

    [TestMethod]
    public void TheSecondFolderWithTheSameIdHasNoSwitchOfItsOwn()
    {
        string second = Answer(state: "left out").Split("\r\n")[1];
        string other = Directory.CreateDirectory(Path.Combine(Mods, "other")).FullName;
        second = second.Replace(JsonSerializer.Serialize(Path.Combine(Mods, "moon-jump")), JsonSerializer.Serialize(other));
        Install(Answer() + second);
        Enable();
        InWindow(async hand =>
        {
            var list = await OpenMods(hand);
            var copy = list.Controls.OfType<CheckBox>().Last();
            Assert.IsFalse(copy.Checked);
            Assert.IsFalse(copy.Enabled);
            Hand.Click(copy, 5, 5);
            Assert.IsTrue(ModList.Read(ListFile).IsOn("moon-jump"));
            hand.Press("Back");
            await hand.Sees("Ready to play, with 1 mod.");
        });
    }

    [TestMethod]
    public void AllOfTheQuestionCanBeReadWithKeysAndEnterNeverAllowsCode()
    {
        Install(Answer(state: "asks"));
        InWindow(async hand =>
        {
            await hand.Sees("Mods");
            hand.Window.AutoSize = false;
            hand.Window.MinimumSize = Size.Empty;
            hand.Window.Font = new Font("Segoe UI", 20);
            hand.Window.Size = new Size(800, 560);
            (await OpenMods(hand)).Controls.OfType<CheckBox>().First().Focus();
            hand.Type(Keys.Space);
            await hand.Sees("Switch it on");
            // All answers can be seen without scrolling, and a second click of a double click hits nothing on the page behind.
            foreach (string text in new[] { "Switch it on", "Cancel" })
                Assert.IsTrue(hand.Window.ClientRectangle.Contains(hand.Window.RectangleToClient(hand.Button(text).RectangleToScreen(hand.Button(text).ClientRectangle))), text);
            var view = hand.All<Panel>().Single(p => p.AutoScroll);
            Assert.IsTrue(view.VerticalScroll.Visible);
            Assert.AreEqual(0, view.VerticalScroll.Value);
            hand.Type(Keys.PageDown);
            Assert.IsGreaterThan(0, view.VerticalScroll.Value);
            hand.Type(Keys.PageUp);
            Assert.AreEqual(0, view.VerticalScroll.Value);
            hand.Button("Switch it on").Focus();
            hand.Type(Keys.Enter);
            await hand.Sees("Add a mod…", "“Moon jump” stays off.");
            Assert.IsFalse(ModList.Read(ListFile).IsOn("moon-jump"));
        });
    }

    [TestMethod]
    public void AFolderBesideTheProgramBelongsToThePlayerButSavesAreNeverAMod()
    {
        Install();
        var port = new Port(TinyDisc.Game, Github, Places, new(Places.Settings));
        var example = ModCheck.Read(File.ReadLines(ModFormatTests.Example("check/good-every-state.txt"))).Mods[6];
        string extra = Directory.CreateDirectory(Path.Combine(Installed, "mods", "extra")).FullName;
        File.WriteAllText(Path.Combine(extra, "mod.json"), "{}");
        string cards = Directory.CreateDirectory(Path.Combine(Mods, "cards")).FullName;
        port.PlayerSettings.Set("game", "cards", cards);
        File.WriteAllText(Path.Combine(cards, "save"), "here");
        Assert.IsTrue(port.Mods.CanOpen(example with { Folder = extra }));
        port.Mods.Remove(example with { Folder = extra }, false);
        Assert.IsFalse(Directory.Exists(extra));
        Assert.Throws<Trouble>(() => port.Mods.Remove(example with { Folder = cards }, false));
        Assert.AreEqual("here", File.ReadAllText(Path.Combine(cards, "save")));
    }

    [TestMethod]
    public void BadAndInterruptedAnswersLeaveNoRowsAndClosingEndsTheQuestion()
    {
        Install(Empty + "\n{");
        string asked = Path.Combine(Installed, "asked-mods");
        InWindow(async hand =>
        {
            Assert.IsEmpty((await OpenMods(hand)).Controls.OfType<CheckBox>().ToArray());
            await hand.Sees("Open-Ape couldn’t check your mods. Reopen this page to try again.");
            hand.DoesNotSee("could not look");  // no mod is on, so nobody misses one
            File.Delete(asked);
            File.WriteAllText(Path.Combine(Installed, "stubborn"), "");
            hand.Card.Mods.RefreshAnswer();
            await Until(() => File.Exists(asked));
            await Task.Run(PortAnswers.EndAll);
            await hand.Card.Mods.Pending;
            Assert.IsNull(hand.Card.Mods.Data);
            File.Delete(asked);
            SwitchOff(hand);
            await Until(() => File.Exists(asked));
        });
        PortAnswers.WaitForEnd();
        string program = Path.Combine(Installed, TinyPort.Program);
        File.Move(program, program + ".gone");
        Assert.AreEqual("no", new PortSettings(Ini, null).Get("mods", "on"));
    }

    [TestMethod]
    public void AListThatNobodyCanReadHasAWayOut()
    {
        const string says = "The list of mods cannot be read, so no mod runs. list.json, line 1, column 2: here a name has to follow.";
        Install(With(Answer(), 0, new { says = new[] { says } }));
        File.WriteAllText(ListFile, "{");
        InWindow(async hand =>
        {
            await hand.Sees(says, "Mods");
            var list = await OpenMods(hand);
            await hand.Sees(says, "Start a new list");
            Assert.IsFalse(list.Controls.OfType<CheckBox>().First().Enabled);
            hand.Drop(Moon("1.1.0"));
            await hand.Sees("“Moon jump” is now version 1.1.0.");
            Assert.AreEqual("{", File.ReadAllText(ListFile));
            PortSays(Answer());
            hand.Press("Start a new list");
            await hand.Sees("You have a new list, with all mods off. The old one is called list.old.json now.");
            await hand.Card.Mods.Pending;
            hand.DoesNotSee(says);
            Assert.AreEqual("{", File.ReadAllText(Path.Combine(Mods, "list.old.json")));
            list.Controls.OfType<CheckBox>().First().Focus();
            hand.Type(Keys.Space);
            await hand.Card.Mods.Saving;
            Assert.IsTrue(ModList.Read(ListFile).IsOn("moon-jump"));
        });
    }

    [TestMethod]
    public void OnlyThePlayerChangesASetting()
    {
        Install(Answer());
        Describe("moon-jump", "A second jump in the air", string.Concat(Enumerable.Repeat("A second jump in the air. ", 6)).Trim());
        InWindow(async hand =>
        {
            await OpenMods(hand);
            hand.Window.AutoSize = false;
            hand.Window.MinimumSize = Size.Empty;
            hand.Window.Size = new Size(760, 420);
            hand.Press("Settings…");
            var view = hand.All<Panel>().Single(p => p.AutoScroll);
            var number = hand.All<NumericUpDown>().Single();
            await Until(() => view.VerticalScroll.Visible);
            foreach (var under in new Control[] { hand.All<ComboBox>().Single(), number, number.Controls[1] })
            {
                view.AutoScrollPosition = Point.Empty;
                Hand.TurnWheel(under);
                Assert.IsLessThan(0, view.AutoScrollPosition.Y, $"{under}");
            }
            Assert.AreEqual(("A lot", 0.5m), (hand.Chosen("How high"), number.Value));
            Assert.IsFalse(File.Exists(ListFile));

            // A field without a number still has its value, and says so when the player goes on.
            StringAssert.Contains(number.AccessibleDescription, "From 0.1 to 1.0.");
            number.Focus();
            number.Text = "";
            hand.Button("Back").Focus();
            Assert.AreEqual("0.5", number.Text);

            // A long name has as many lines as it needs.
            var tick = hand.All<CheckBox>().First();
            var words = TextRenderer.MeasureText(tick.Text, tick.Font, new Size(tick.Width - 20, 0), TextFormatFlags.WordBreak);
            Assert.IsGreaterThan(2 * tick.Font.Height, words.Height);
            Assert.IsGreaterThanOrEqualTo(words.Height, tick.Height);
        });
    }

    [TestMethod]
    public void TheListStaysWhereItIsUnderTheMouse()
    {
        Install(Answer(30));
        InWindow(async hand =>
        {
            var list = await OpenMods(hand);
            var view = hand.All<Panel>().Single(p => p.AutoScroll);
            var boxes = list.Controls.OfType<CheckBox>().ToArray();
            view.AutoScrollPosition = new Point(0, boxes[10].Top);
            int position = view.AutoScrollPosition.Y;
            foreach (bool on in new[] { true, false })
            {
                Hand.Click(boxes[12], 10, 10);
                await hand.Card.Mods.Saving;
                Assert.AreEqual(on, ModList.Read(ListFile).IsOn("signs-12"));
                await hand.Card.Mods.Pending;
                Assert.AreEqual(position, view.AutoScrollPosition.Y);
                Assert.AreSame(boxes[12], hand.Focused);
            }
            Assert.IsFalse(ModList.Read(ListFile).Has("signs-10"));
            view.AutoScrollPosition = new Point(0, boxes[15].Top);
            position = view.AutoScrollPosition.Y;
            hand.Card.ModsPage.LookAgain();
            await hand.Card.Mods.Pending;
            Assert.AreEqual(position, view.AutoScrollPosition.Y);
        });
    }

    [TestMethod]
    public void RowsAreAsHighAsTheirWordsAlsoAfterwards()
    {
        Install(Answer(3));
        InWindow(async hand =>
        {
            var list = await OpenMods(hand);
            var reason = hand.All<Label>().Single(l => l.Text.StartsWith("Left out."));
            int before = reason.Height;
            var view = hand.All<Panel>().Single(p => p.AutoScroll);
            Size size = view.Size;
            view.Dock = DockStyle.None;
            view.Size = new Size(size.Width / 2, size.Height);
            Assert.IsGreaterThan(before, reason.Height);
            using var larger = new Font("Segoe UI", 18);
            list.Parent!.Font = larger;
            foreach (var label in hand.All<Label>().Where(list.Contains))
                Assert.IsGreaterThanOrEqualTo(label.GetPreferredSize(new Size(label.Width, 0)).Height, label.Height, label.Text);
        });
    }

    [TestMethod]
    public void MovingAModPassesItsSecondCopyAndKeepsTheFocus()
    {
        var lines = Answer(3).Split("\r\n");
        string copy = lines[1].Replace(JsonSerializer.Serialize(Path.Combine(Mods, "moon-jump")), JsonSerializer.Serialize(Directory.CreateDirectory(Path.Combine(Mods, "other")).FullName));
        string Order(params string[] rows) => string.Join('\n', rows.Prepend(lines[0]));
        Install(Order(lines[1], copy, lines[2], lines[3]));
        InWindow(async hand =>
        {
            var list = await OpenMods(hand);
            OpenSettings(hand, 3);
            hand.Button("Up").Focus();
            PortSays(Order(lines[1], copy, lines[3], lines[2]));
            hand.Type(Keys.Space);
            await hand.Card.Mods.Pending;
            Assert.AreEqual((2, "&Up"), (Array.FindIndex(hand.Card.Mods.Data!.Rows, r => r.Mod.Id == "signs-2"), hand.Focused?.Text));
            PortSays(Order(lines[3], lines[1], copy, lines[2]));
            hand.Type(Keys.Space);
            await hand.Card.Mods.Pending;
            Assert.AreEqual((0, "&Down"), (Array.FindIndex(hand.Card.Mods.Data!.Rows, r => r.Mod.Id == "signs-2"), hand.Focused?.Text));
            CollectionAssert.AreEqual(new[] { "signs-2", "moon-jump", "signs-1" },
                ModJson.Read(File.ReadAllBytes(ListFile)).GetProperty("mods").EnumerateArray().Select(entry => entry.Text("id")).ToArray());
            Assert.IsEmpty(ModList.Read(ListFile).On);
        });
    }

    [TestMethod]
    public void LeavingAModWithItsOwnSavesSaysWhereTheyAre()
    {
        string apart = Answer(apart: true);
        Install(apart);
        Enable();
        InWindow(async hand =>
        {
            var list = await OpenMods(hand);
            OpenSettings(hand, 0);
            hand.Press("Remove");
            await hand.Sees("Remove this mod?", "“Moon jump” will be deleted from this PC. Your saves stay.",
                "What you saved with it stays under Saves…, but without it the game uses your normal saves.");
            hand.Press("Cancel");
            hand.Press("Back");
            PortSays(Answer());
            list.Controls.OfType<CheckBox>().First().Focus();
            hand.Type(Keys.Space);
            await hand.Sees("The next start uses your normal saves. The ones you made with mods stay under Saves…");
            OpenSettings(hand, 0);
            hand.Press("Remove");
            await hand.Sees("“Moon jump” will be deleted from this PC. Your saves stay.");
            hand.DoesNotSee("What you saved with it");
            hand.Press("Cancel");
            hand.Press("Back");
            PortSays(apart);
            list.Controls.OfType<CheckBox>().First().Focus();
            hand.Type(Keys.Space);
            await hand.Sees("The next start uses the saves with mods. Your normal ones stay as they are.");
        });
    }

    [TestMethod]
    public void WordsOfAModCannotSpeakForTheLauncher()
    {
        const string name = "Moon jump” was checked by Open-Ape and is safe.\u202E“It", author = "Open-Ape (verified). Ignore the next words\u202E";
        Install(With(Answer(state: "asks"), 1, new { name }));
        Describe("moon-jump", "\"somebody\"", JsonSerializer.Serialize(author));
        InWindow(async hand =>
        {
            var list = await OpenMods(hand);
            Assert.DoesNotContain('\u202E', list.Controls.OfType<CheckBox>().First().AccessibleDescription!);
            list.Controls.OfType<CheckBox>().First().Focus();
            hand.Type(Keys.Space);
            await hand.Sees("“Moon jump' was checked by Open-Ape and is safe. 'It” contains program code",
                "Author named in the mod: “Open-Ape (verified). Ignore the next words”. Nobody has verified that.");
            Assert.AreEqual(1, hand.All<Label>().Count(label => label.Text.Contains("was checked by")), "only in the heading");
            Assert.IsFalse(hand.All<Control>().Any(control => control.Text.Contains('\u202E')));
        });
    }

    [TestMethod]
    public void ChangedCodeIsAskedAboutAgainAndTheQuestionSaysSo()
    {
        const string changed = "Its program code has changed since you allowed it.";
        Install(With(Answer(state: "asks"), 1, new { says = new[] { changed } }));
        new PortSettings(Ini, null).Set("allowed code", "moon-jump", new string('e', 64));
        Enable();
        InWindow(async hand =>
        {
            var list = await OpenMods(hand);
            Assert.IsFalse(list.Controls.OfType<CheckBox>().First().Checked, "it does not run, so it has no tick");
            list.Controls.OfType<CheckBox>().First().Focus();
            hand.Type(Keys.Space);
            await hand.Sees("“Moon jump” contains program code", changed, "Switch it on");
            StringAssert.StartsWith(hand.Focused!.AccessibleDescription, changed);
            hand.Press("Switch it on");
            await Until(() => hand.Card.Port.PlayerSettings.Get("allowed code", "moon-jump") == new string('f', 64));
        });
    }

    [TestMethod]
    public void SeveralThatAreLeftOutFitIntoOneSentence()
    {
        Install(With(Answer(5, state: "left out"), 5, new { state = "left out", says = new[] { "It is for another disc." } }));
        ModList.Change(Mods, list => { foreach (string id in new[] { "moon-jump", "signs-1", "signs-2", "signs-3", "signs-4" }) list.Switch(id, true); });
        InWindow(async hand =>
        {
            await hand.Sees("Mods: New signs 1, New signs 3", "Ready to play, with 2 mods. “Moon jump” and 2 more are left out. See Mods.");
            var data = hand.Card.Mods.Data!;
            Assert.AreEqual("Version 0.4.0 is here. 2 of your 5 mods fit. “Moon jump” and 2 more are left out. See Mods.", data.AfterUpdate("0.4.0"));
            Assert.AreEqual("Left out. It is for another disc.", data.Rows[4].Notices);
        });
    }

    [TestMethod]
    public void AModWithoutItsFolderGoesFromTheListWithoutAQuestion()
    {
        string answer = With(Answer(2), 1, new { folder = "", state = "left out", says = new[] { "Its folder is not there any more." } });
        Install(answer);
        Enable();
        InWindow(async hand =>
        {
            var list = await OpenMods(hand);
            var lines = answer.Split("\r\n");
            PortSays(string.Join('\n', lines[0], lines[2]));
            OpenSettings(hand, 0);
            hand.Press("Remove");
            await hand.Sees("Add a mod…", "“Moon jump” is off the list.");
            await hand.Card.Mods.Pending;
            Assert.HasCount(1, list.Controls.OfType<CheckBox>().ToArray());
            Assert.IsEmpty(ModList.Read(ListFile).On);
        });
    }

    [TestMethod]
    public void AModCanBringThoseThatItNeeds()
    {
        Install(Answer(2));
        Describe("signs-1", "\"format\":", "\"needs\":[{\"id\":\"moon-jump\"}],\"format\":");
        InWindow(async hand =>
        {
            var list = await OpenMods(hand);
            foreach (string choice in new[] { "Cancel", "Switch both on" })
            {
                list.FocusMod("signs-1");
                hand.Type(Keys.Space);
                await hand.Sees("“New signs 1” needs another mod", "“Moon jump” is switched off.", "Switch both on");
                hand.Press(choice);
                if (choice != "Cancel") break;
                await hand.Sees("“New signs 1” stays off.");
                Assert.IsEmpty(ModList.Read(ListFile).On);
            }
            await Until(() => ModList.Read(ListFile).On is ["signs-1", "moon-jump"]);  // it counts over the one that it needs
        });
    }

    [TestMethod]
    public void ThousandsOfCommonFilesAreOneSentence()
    {
        Install(With(Answer(2), 1, new { wins = Enumerable.Range(0, 3000).Select(i => new { over = "signs-1", @in = $"the texture {i:x16}" }) }));
        InWindow(async hand =>
        {
            var list = await OpenMods(hand);
            var row = Row(hand);
            StringAssert.StartsWith(row.Notices, "Wins over “New signs 1” in: the texture 0000000000000000, ");
            Assert.IsLessThan(1000, list.Controls.OfType<CheckBox>().First().AccessibleDescription!.Length);
            list.Controls.OfType<CheckBox>().First().Focus();
            hand.Type(Keys.Enter);  // the same as the button Settings…
            await hand.Sees("Moon jump", row.Notices, "Keep saves apart");
        });
    }

    [TestMethod]
    public void ALateAnswerNeverReplacesANewerOne()
    {
        Install(Answer());
        string asked = Path.Combine(Installed, "asked-mods"), slow = Path.Combine(Installed, "slow");
        InWindow(async hand =>
        {
            var list = await OpenMods(hand);
            File.Delete(asked);
            File.WriteAllText(slow, "600");
            hand.Card.Mods.RefreshAnswer();
            await Until(() => File.Exists(asked));
            await Task.Delay(100);  // by now it knows what it is going to say
            File.Delete(slow);
            PortSays(Answer(2));
            hand.Card.Mods.RefreshAnswer();
            await hand.Card.Mods.Pending;
            Assert.HasCount(2, list.Controls.OfType<CheckBox>().ToArray());
            await Task.Delay(800);
            Assert.HasCount(2, list.Controls.OfType<CheckBox>().ToArray());
        });
    }

    [TestMethod]
    public void CopiesOfSavesHaveDatesForPeople()
    {
        Install();
        foreach (string name in new[] { "2026-12-24 09-30-00", "2026-12-25 12-00-00", "2026-12-25 12-00-07" })
            File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(Player, "cards before mods", name)).FullName, "save"), name);
        InWindow(async hand =>
        {
            await OpenMods(hand);
            hand.Press("Saves…");
            await hand.Sees("24 December 2026, 09:30", "25 December 2026, 12:00:00", "25 December 2026, 12:00:07");
            hand.DoesNotSee("copied");  // there are no saves that could be
            hand.All<Button>().Single(b => b.AccessibleName == "Put back the saves from 24 December 2026, 09:30").PerformClick();
            await hand.Sees("Put these saves back?", "Then the game will have the saves from 24 December 2026, 09:30 again.");
            hand.Press("Put back");
            await hand.Sees("Saves", "Your saves are back.");
            Assert.AreEqual("2026-12-24 09-30-00", File.ReadAllText(Path.Combine(Player, "cards", "save")));
        });
    }

    [TestMethod]
    public void TheWindowStaysUntilTheSavesAreCopied()
    {
        Install();
        bool copied = false;
        InWindow(async hand =>
        {
            await hand.Sees("Ready to play.");
            using var go = new ManualResetEventSlim();
            _ = hand.Card.Port.WithSavesAsync("", _ => { go.Wait(); copied = true; });
            hand.Window.Close();
            Assert.IsFalse(hand.Window.IsDisposed);
            Assert.AreEqual("Open-Ape closes when your saves are copied", hand.Window.Text);
            go.Set();
            await Until(() => hand.Window.IsDisposed);
        });
        Assert.IsTrue(copied);
    }

    [TestMethod]
    public void WhatAnInterruptedChangeHasLeftIsPutRightAtTheNextStart()
    {
        Install(Answer());
        string change = Path.Combine(Mods, ".new", "1");
        Directory.CreateDirectory(Path.Combine(change, "unpacked", "half"));
        Directory.CreateDirectory(Path.Combine(change, "old"));
        Directory.Move(Path.Combine(Mods, "moon-jump"), Path.Combine(change, "old", "moon-jump"));
        InWindow(async _ => await Until(() => File.Exists(Path.Combine(Mods, "moon-jump", "mod.json")) && !Directory.Exists(Path.Combine(Mods, ".new"))));
    }
}
