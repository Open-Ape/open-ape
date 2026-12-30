using System.Text.Json;

namespace OpenApe.Tests;

public sealed partial class ModPageTests
{
    [TestMethod]
    public void AnotherWindowCannotForgetThePlayersFolder()
    {
        var one = new Settings(Places.Settings);
        one.SetAsks(TinyDisc.Game, true);
        var two = new Settings(Places.Settings);
        two.SetFolder(TinyDisc.Game, Player);
        one.SetAsks(TinyDisc.Game, false);
        var latest = new Settings(Places.Settings);
        Assert.AreEqual(Player, latest.FolderFor(TinyDisc.Game));
        Assert.IsFalse(latest.AsksFor(TinyDisc.Game));
    }

    [TestMethod]
    public void AFailedFolderChoiceLeavesThePreviousOneIntact()
    {
        var settings = new Settings(Places.Settings);
        settings.SetFolder(TinyDisc.Game, Player);
        using (File.Open(Places.Settings, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.ThrowsExactly<Trouble>(() => settings.SetFolder(TinyDisc.Game, home));
        Assert.AreEqual(Player, settings.FolderFor(TinyDisc.Game));
        Assert.AreEqual(Player, new Settings(Places.Settings).FolderFor(TinyDisc.Game));
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void AFailedUpdateChoiceKeepsThePreviousOne(bool previous)
    {
        var settings = new Settings(Places.Settings);
        settings.SetAsks(TinyDisc.Game, previous);
        using (File.Open(Places.Settings, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.Throws<Trouble>(() => settings.SetAsks(TinyDisc.Game, !previous));
        Assert.AreEqual(previous, settings.AsksFor(TinyDisc.Game));
        Assert.AreEqual(previous, new Settings(Places.Settings).AsksFor(TinyDisc.Game));
    }

    [TestMethod]
    public void TheUpdateCheckboxShowsTheFailureAndAllowsAnotherTry()
    {
        Install();
        InWindow(async hand =>
        {
            await hand.Sees("Ready to play.");
            hand.Follow("Settings");
            const string label = "Ask GitHub at every start";
            await hand.Sees(label);
            var ask = hand.All<CheckBox>().Single(c => c.Text.Replace("&", "") == label);
            Assert.IsTrue(ask.Checked);
            using (File.Open(Places.Settings, FileMode.Open, FileAccess.Read, FileShare.Read))
                hand.Tick(label);
            Assert.IsTrue(ask.Checked);
            Assert.IsTrue(hand.All<Label>().Any(l => l.Text.StartsWith("The update setting was not saved.")));
            hand.Tick(label);
            Assert.IsFalse(ask.Checked);
            Assert.IsFalse(new Settings(Places.Settings).AsksFor(TinyDisc.Game));
        });
    }

    [TestMethod]
    public void AMissingFileAllowsChecksButALockedFileDoesNot()
    {
        var settings = new Settings(Places.Settings);
        Assert.IsTrue(settings.AsksFor(TinyDisc.Game));
        settings.SetAsks(TinyDisc.Game, false);
        Settings next;
        using (File.Open(Places.Settings, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            next = new Settings(Places.Settings);
            Assert.IsFalse(next.AsksFor(TinyDisc.Game));
            Assert.Throws<Trouble>(() => next.SetAsks(TinyDisc.Game, true));
            Assert.IsFalse(next.AsksFor(TinyDisc.Game));
        }
        Assert.IsFalse(new Settings(Places.Settings).AsksFor(TinyDisc.Game));
        next.SetAsks(TinyDisc.Game, true);
        Assert.IsTrue(new Settings(Places.Settings).AsksFor(TinyDisc.Game));
    }

    [TestMethod]
    public void DamageAfterStartupCannotBeReplacedByAnEditOrTheDiscCache()
    {
        var settings = new Settings(Places.Settings);
        settings.SetAsks(TinyDisc.Game, false);
        byte[] good = File.ReadAllBytes(Places.Settings);
        byte[] broken = "{\"Example\":{\"Ask\":false,\"Path\":5}}"u8.ToArray();
        File.WriteAllBytes(Places.Settings, broken);
        Assert.Throws<Trouble>(() => settings.SetAsks(TinyDisc.Game, true));
        var image = DiscImage.Read(Disc, [TinyDisc.Game]).Judge(TinyDisc.Game.First.Md5);
        settings.Remember(TinyDisc.Game, image);
        Assert.IsFalse(settings.AsksFor(TinyDisc.Game));
        Assert.AreEqual(Disc, settings.PathFor(TinyDisc.Game));
        CollectionAssert.AreEqual(broken, File.ReadAllBytes(Places.Settings));

        File.WriteAllBytes(Places.Settings, good);
        settings.Remember(TinyDisc.Game, image);
        var again = new Settings(Places.Settings);
        Assert.AreEqual(Disc, again.PathFor(TinyDisc.Game));
        Assert.IsFalse(again.AsksFor(TinyDisc.Game));
    }

    [TestMethod]
    public void DamagedSettingsStopBothAutomaticRequestsAndSurviveTheDiscCheck()
    {
        Install();
        const string damaged = "{ \"Example\": { \"Ask\": false,";
        File.WriteAllText(Places.Settings, damaged);
        InWindow(async hand =>
        {
            await hand.Sees("Ready to play.");
            await hand.Card.Port.Changing;
            await hand.Card.Mods.Pending;
            hand.Follow("Settings");
            await hand.Sees("Ask GitHub at every start");
            Assert.IsTrue(hand.All<Label>().Any(l => l.Text.StartsWith("Automatic update checks are off for now.")));
            Assert.IsEmpty(server.Paths);
        });
        Assert.AreEqual(damaged, File.ReadAllText(Places.Settings));
    }

    void SaveSomething()
    {
        Directory.CreateDirectory(Path.Combine(Player, "cards"));
        File.WriteAllText(Path.Combine(Player, "cards", "save.bin"), "my save");
    }

    // Mods, Settings of the mod, "Keep saves apart", and back to the card in one of three ways, then Play.
    [TestMethod]
    [DataRow("button")]
    [DataRow("escape")]
    [DataRow("pad")]
    public void EveryWayBackChecksWhichSavesToUse(string way)
    {
        Install(WithMenu());
        PortSays(Answer());
        Enable();
        SaveSomething();
        InWindow(async hand =>
        {
            var window = (MainWindow)hand.Window;
            var pad = new PlayerPad(window, text => PortSays(text, "controllers.json"));
            await OpenMods(hand);
            if (way == "pad")
            {
                await Until(() => window.Pads.Last is not null);
                await pad.Report();
            }
            OpenSettings(hand, 0);
            await hand.Sees("Keep saves apart");
            PortSays(With(Answer(), 0, new { cards = "cards with mods" }));  // what it really would say after this change
            hand.Tick("Keep saves apart");
            await hand.Card.Mods.Saving;
            Assert.IsTrue(ModList.Read(ListFile).Apart("moon-jump"));
            async Task Back()
            {
                if (way == "button") hand.Press("Back");
                else if (way == "escape") hand.Type(Keys.Escape);
                else await pad.Press("circle");
            }
            await Back();
            Assert.AreEqual(hand.Card.ModsPage, window.Current);
            await Back();
            Assert.IsNull(window.Current);
            await hand.Card.Mods.Pending;
            if (way == "pad") PortSays(JsonSerializer.Serialize(new ControllerReport([Xbox(16)]), PortAnswers.Json), "controllers.json");
            else hand.Press("Play");
            string started = Path.Combine(Player, "started.txt");
            await Until(() => File.Exists(started) || hand.All<Button>().Any(b => b.Text == "&Yes, copy them"));
            bool question = hand.All<Button>().Any(b => b.Text == "&Yes, copy them");
            if (File.Exists(started)) End(0);
            Assert.IsTrue(question, "The game starts with empty saves and nobody was asked.");
        });
    }


    // Another folder with other mods, and back with Escape.
    [TestMethod]
    [DataRow("button")]
    [DataRow("escape")]
    public void EveryWayBackShowsTheNewFolder(string way)
    {
        Install();
        PortSays(Answer());
        Enable();
        string other = Directory.CreateDirectory(Path.Combine(home, "Other")).FullName;
        File.WriteAllText(Path.Combine(other, TinyPort.SettingsName), "[game]\n");
        InWindow(async hand =>
        {
            await hand.Sees("Mods: Moon jump");
            hand.Follow("Settings");
            PortSays(Empty);  // no mods in there
            hand.Card.SettingsPage.TakeFolder(other);
            await hand.Sees("The settings, saves and logs in this folder are used from now on.");
            if (way == "button") hand.Press("Back"); else hand.Type(Keys.Escape);
            await hand.Card.Mods.Pending;
            string link = hand.All<TextLink>().Single(l => l.Text.StartsWith("&Mods")).Text;
            Assert.AreEqual("&Mods", link);
        });
    }

    // Changes a setting of a mod, goes back and opens the same page again.
    [TestMethod]
    [DataRow("escape", 0)]
    [DataRow("button", 1500)]
    [DataRow("button", 0)]
    public void ReopeningSettingsShowsTheLastEdit(string way, int slow)
    {
        Install();
        PortSays(Answer());
        Enable();
        InWindow(async hand =>
        {
            await OpenMods(hand);
            if (slow != 0) File.WriteAllText(Path.Combine(Installed, "slow"), slow.ToString());
            OpenSettings(hand, 0);
            await hand.Sees("A second jump in the air");
            hand.Tick("A second jump in the air");
            hand.Choose("How high", "Like on the moon");
            if (way == "button") hand.Press("Back"); else hand.Type(Keys.Escape);
            if (slow == 0) { await hand.Card.Mods.Pending; await Task.Delay(200); }
            OpenSettings(hand, 0);
            await hand.Sees("A second jump in the air");
            await hand.Card.Mods.Pending;
            await Task.Delay(300);
            bool shown = hand.All<CheckBox>().Single(b => b.Text == "A second jump in the air").Checked;
            Assert.IsTrue(shown, "The page shows the old value, the file has the new one.");
        });
    }

    // The menu of the game changes a setting of the mod while its page is open in the launcher.
    [TestMethod]
    public void TheGameMenuCanChangeAnOpenSetting()
    {
        Install();
        PortSays(Answer());
        Enable();
        InWindow(async hand =>
        {
            await hand.Sees("Mods: Moon jump");
            await hand.Card.Mods.Pending;
            hand.Press("Play");
            await Started();
            hand.Follow("Mods: Moon jump");
            await hand.Card.Mods.Pending;
            OpenSettings(hand, 0);
            await hand.Sees("A second jump in the air");
            ModList.Change(Mods, list => list.Set("moon-jump", "extra", true));  // F1, Mods in the game
            End(0);
            await Until(() => hand.All<Label>().All(l => !l.Text.StartsWith("Changes apply the next time")));
            await hand.Card.Mods.Pending;
            hand.Card.ModsPage.Options.LookAgain();
            await hand.Card.Mods.Pending;
            await Task.Delay(300);
            bool shown = hand.All<CheckBox>().Single(b => b.Text == "A second jump in the air").Checked;
            Assert.IsTrue(shown);
        });
    }

    // Program code is allowed, and the port takes its time for the next answer.
    [TestMethod]
    public void ASecondPressAfterConsentSwitchesTheModOff()
    {
        Install(Answer(state: "asks"));
        InWindow(async hand =>
        {
            await OpenMods(hand);
            File.WriteAllText(Path.Combine(Installed, "slow"), "3000");
            var box = hand.All<CheckBox>().First();
            box.Focus();
            hand.Type(Keys.Space);
            await hand.Sees("Switch it on");
            hand.Press("Switch it on");
            await Until(() => File.Exists(ListFile) && ModList.Read(ListFile).IsOn("moon-jump"));
            await Task.Delay(300);
            bool shown = box.Checked;
            box.Focus();
            hand.Type(Keys.Space);
            await Task.Delay(200);
            bool again = hand.All<Button>().Any(b => b.Text == "&Switch it on");
            Assert.IsTrue(shown);
            Assert.IsFalse(again);
        });
    }

    [TestMethod]
    public void BrowsingSettingsDoesNotRestartASlowCheck()
    {
        Install(Answer());
        InWindow(async hand =>
        {
            await OpenMods(hand);
            File.WriteAllText(Path.Combine(Installed, "slow"), "1200");
            var page = hand.Card.ModsPage;
            page.Model.RefreshAnswer();
            Task check = page.Model.Pending;
            OpenSettings(hand, 0);
            hand.Press("Back");
            Assert.AreSame(check, page.Model.Pending);
            await check;
            Assert.IsNotNull(page.Model.Data);
        });
    }

    // The player asks to copy everything, then goes to Mods and switches one off before the copy can finish.
    [TestMethod]
    public void AnEditDuringTransferMatchesTheChosenFolder()
    {
        Install();
        PortSays(Answer());
        Enable();
        SaveSomething();
        string other = Path.Combine(home, "New place");
        InWindow(async hand =>
        {
            await hand.Sees("Mods: Moon jump");
            hand.Follow("Settings");
            // Keep the real folder choice queued while editing. An exclusive file lock can time out before the window gets its turn.
            var release = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var previous = hand.Card.Mods.ChangeFolderAsync(() => release.Task);
            try
            {
                hand.Card.SettingsPage.TakeFolder(other);
                Assert.IsTrue(hand.Card.Mods.Busy);
                hand.Press("Back");
                hand.Follow("Mods: Moon jump");
                hand.All<CheckBox>().First().Focus();
                hand.Type(Keys.Space);
                Assert.AreNotEqual(other, hand.Card.Port.PlayerFolder);
            }
            finally
            {
                release.SetResult("");
                await previous;
                await hand.Card.Mods.Pending;
            }
            bool shown = hand.All<CheckBox>().First().Checked;
            bool on = ModList.Read(Path.Combine(other, "mods", "list.json")).IsOn("moon-jump");
            Assert.AreEqual(other, hand.Card.Port.PlayerFolder);
            Assert.AreEqual("my save", File.ReadAllText(Path.Combine(other, "cards", "save.bin")));
            Assert.IsTrue(on);
            Assert.AreEqual(shown, on, "The change of the player is lost.");
        });
    }

    // Play waits for the port. Meanwhile the player begins to remove a mod.
    [TestMethod]
    public void PlayWaitsForAnOpenQuestion()
    {
        Install();
        PortSays(With(Answer(), 0, new { cards = "cards with mods" }));
        Enable();
        SaveSomething();
        InWindow(async hand =>
        {
            await hand.Sees("Mods: Moon jump");
            await hand.Card.Mods.Pending;
            File.WriteAllText(Path.Combine(Installed, "slow"), "2500");
            hand.Card.Mods.RefreshAnswer();
            hand.Press("Play");
            await hand.Sees("Looking at your mods…");
            hand.Follow("Mods: Moon jump");
            OpenSettings(hand, 0);
            hand.Press("Remove");
            await hand.Sees("Remove this mod?");
            await hand.Card.Mods.Pending;
            await Task.Delay(500);
            hand.Press("Cancel");
            await Task.Delay(500);
            bool started = File.Exists(Path.Combine(Player, "started.txt")), asked = hand.All<Button>().Any(b => b.Text == "&Yes, copy them");
            if (started) End(0);
            Assert.IsTrue(asked);
        });
    }

    // "Play without it", and then the start cannot happen.
    [TestMethod]
    public void AFailedStartNeverOffersToSwitchOffAMod()
    {
        Install();
        PortSays(Answer());
        Enable();
        SaveSomething();
        File.Copy(ModFormatTests.Example("start/stopped-in-a-mod.txt"), Path.Combine(Mods, "start.txt"));
        InWindow(async hand =>
        {
            await hand.Sees("Mods: Moon jump");
            await hand.Card.Mods.Pending;
            hand.Press("Play");
            await Until(() => hand.All<Button>().Any(b => b.Text.Replace("&", "") is "Play without it" or "Try again"));
            using (new ModSaves(Path.Combine(Player, "cards")).TakeTurn())
            {
                hand.Press("Play without it");
                await hand.Sees("Your saves are being copied at the moment. Try again when that is done.");
            }
            hand.Card.Take(DiscImage.Read(Disc, [TinyDisc.Game]));
            await Until(() => hand.All<Button>().Any(b => b.Text == "&Play" && b.Enabled));
            await hand.Card.Mods.Pending;
            await Task.Delay(300);
            string words = string.Join(" | ", hand.All<Label>().Select(l => l.Text).Where(t => t != ""));
            Assert.IsFalse(words.Contains("It went well"));
        });
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void PlayChecksAgainEvenAfterReady(bool locked)
    {
        Install(Answer());
        Enable();
        SaveSomething();
        InWindow(async hand =>
        {
            await hand.Sees("Mods: Moon jump");
            await hand.Card.Mods.Pending;
            ModList.Change(Mods, list => list.KeepApart("moon-jump", true));
            PortSays(With(Answer(), 0, new { cards = "cards with mods" }));
            using var hold = locked ? File.Open(ListFile, FileMode.Open, FileAccess.Read, FileShare.None) : null;
            hand.Press("Play");
            string wanted = locked ? "&Try again" : "&Yes, copy them";
            bool Asked() => hand.All<Button>().Any(b => b.Text == wanted);
            await Until(() => Asked() || File.Exists(Path.Combine(Player, "started.txt")));
            Assert.IsTrue(Asked());
        });
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void ResetLeavesAChangedListAlone(bool repaired)
    {
        Install(Answer());
        File.WriteAllText(ListFile, "{");
        InWindow(async hand =>
        {
            await OpenMods(hand);
            await hand.Sees("Start a new list");
            string changed = repaired ? """{"format":1,"mods":[{"id":"moon-jump","on":true}]}""" : "[";
            File.WriteAllText(ListFile, changed);
            hand.Press("Start a new list");
            await hand.Card.Mods.Pending;
            Assert.AreEqual(changed, File.ReadAllText(ListFile));
            Assert.IsFalse(File.Exists(Path.Combine(Mods, "list.old.json")));
        });
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void ADiscReadCannotReplaceANewerChoice(bool back)
    {
        Install(AnswerWithDisc());
        File.WriteAllBytes(Japan, TinyDisc.Japanese);
        InWindow(async hand =>
        {
            await OpenMods(hand);
            OpenSettings(hand, 0);
            var reading = hand.Card.ModsPage.Options.TakeDiscAsync(Japan);
            if (back) hand.Press("Back");
            Choose("chosen.iso");
            await reading;
            Assert.AreEqual("chosen.iso", ChosenImage);
        });
    }

    [TestMethod]
    public void WaitingForTheListDoesNotBlockInputOrReorderEdits()
    {
        Install(Answer());
        Enable();
        InWindow(async hand =>
        {
            await OpenMods(hand);
            OpenSettings(hand, 0);
            using (Files.TakeTurn(ListFile))
            {
                var time = System.Diagnostics.Stopwatch.StartNew();
                hand.Tick("A second jump in the air");
                hand.Choose("How high", "Like on the moon");
                Assert.IsLessThan(500L, time.ElapsedMilliseconds);
            }
            await hand.Card.Mods.Pending;
            var row = Row(hand);
            Assert.IsTrue((bool)ModList.Read(ListFile).Value(row.Mod.Id, row.Info!.Settings.First(s => s.Key == "extra")));
            Assert.AreEqual("Like on the moon", hand.Chosen("How high"));
        });
    }
}
