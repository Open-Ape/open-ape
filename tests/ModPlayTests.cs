namespace OpenApe.Tests;

// What happens between Play and the end of the game.
public sealed partial class ModPageTests
{
    [TestMethod]
    public void LargeModsMayTakeLongerThanAnyOtherQuestion()
    {
        Install(Answer(apart: true));
        Enable();
        File.WriteAllText(Path.Combine(Installed, "slow"), "1500");
        Directory.CreateDirectory(Path.Combine(Player, "cards"));
        File.WriteAllText(Path.Combine(Player, "cards", "save"), "mine");
        var before = PortAnswers.Longest;
        PortAnswers.Longest = TimeSpan.FromMilliseconds(500);
        try
        {
            InWindow(async hand =>
            {
                await Until(() => hand.All<Button>().Any(b => b.Text == "&Play" && b.Enabled));
                hand.Press("Play");
                await hand.Sees("Looking at your mods…", "Play without mods");
                // Coming back to the window again and again does not make it begin anew.
                bool Waits() => hand.All<Button>().Any(b => b.Text == "Play witho&ut mods");
                for (int i = 0; i < 40 && Waits(); i++)
                {
                    hand.Card.ModsPage.LookAgain();
                    await Task.Delay(150);
                }
                Assert.IsFalse(Waits());
                await hand.Sees("Yes, copy them");
                hand.Press("Cancel");
                await hand.Sees("Ready to play, with 1 mod.");
                Assert.IsFalse(Path.Exists(Path.Combine(Player, "started.txt")));
                var list = await OpenMods(hand);
                Assert.HasCount(1, list.Controls.OfType<CheckBox>().ToArray());
            });
        }
        finally { PortAnswers.Longest = before; }
    }

    [TestMethod]
    public void WhoDoesNotWantToWaitForTheModsPlaysWithoutThem()
    {
        Install(Answer());
        Enable();
        File.WriteAllText(Path.Combine(Installed, "stubborn"), "");
        InWindow(async hand =>
        {
            await Until(() => hand.All<Button>().Any(b => b.Text == "&Play" && b.Enabled));
            hand.Press("Play");
            await hand.Sees("Looking at your mods…");
            hand.Press("Play without mods");
            CollectionAssert.AreEqual(new[] { "--mods", "off" }, (await Started())[^2..]);
            End(0);
            await hand.Sees("Play");
            hand.Follow("Mods");
            await hand.Sees("Looking at your mods… Large ones take a while the first time.");
            SwitchOff(hand);
            Assert.AreEqual("no", new PortSettings(Ini, null).Get("mods", "on"));
            hand.Press("Back");
            await hand.Sees("Ready to play.");
            hand.Press("Play");
            Assert.HasCount(5, await Started());
            End(0);
        });
    }

    [TestMethod]
    public void WithoutAnAnswerNothingStartsWithModsSilently()
    {
        Install(Answer());
        Enable();
        string fails = Path.Combine(Installed, "fails");
        File.WriteAllText(fails, "");
        InWindow(async hand =>
        {
            await hand.Sees("Open-Ape could not look at your mods.");
            await OpenMods(hand);
            await hand.Sees("Open-Ape couldn’t check your mods. Reopen this page to try again.");
            hand.Press("Back");
            hand.Press("Play");
            await hand.Sees("Open-Ape could not look at your mods. You can play without them this time. Your list stays as it is.", "Play without mods");
            hand.Press("Cancel");
            await Until(() => hand.Button("Play").Enabled);
            hand.Press("Play");
            await hand.Sees("Try again");
            File.Delete(fails);
            hand.Press("Try again");
            Assert.HasCount(5, await Started());
            End(0);
        });
    }

    [TestMethod]
    public void RecoveryCountsOnceAndSwitchOffIsASeparateChoice()
    {
        Install(Answer());
        Enable();
        File.Copy(ModFormatTests.Example("start/stopped-in-a-mod.txt"), Path.Combine(Installed, "start.txt"));
        InWindow(async hand =>
        {
            await hand.Sees("Ready to play, with 1 mod.");
            hand.Press("Play");
            await Started();
            End(3);
            await hand.Sees("Open the log");
            hand.Press("Play");
            await hand.Sees("Play without it", "Play without mods", "Try again", "Open the log");
            Assert.AreEqual("Play without &it", hand.Focused?.Text);
            File.Copy(ModFormatTests.Example("start/ended.txt"), Path.Combine(Installed, "start.txt"), true);
            hand.Type(Keys.Enter);
            var start = await Started();
            CollectionAssert.AreEqual(new[] { "--without", "moon-jump" }, start[^2..]);
            Assert.IsTrue(ModList.Read(ListFile).IsOn("moon-jump"));
            End(0);
            await hand.Sees("It went well without “Moon jump”. Switch it off?");
            hand.Press("Switch it off");
            await hand.Card.Mods.Saving;
            Assert.IsFalse(ModList.Read(ListFile).IsOn("moon-jump"));
            Assert.AreEqual("&Play", hand.Focused?.Text);
            hand.Press("Play");
            Assert.HasCount(5, await Started());
            End(0);
        });
    }

    [TestMethod]
    [DataRow("loads", "Try again", "--without", "-")]
    [DataRow("loaded", "Play without mods", "--mods", "off")]
    [DataRow("loads-for-the-second-time", "", "--mods", "off")]
    public void BadStartsSurviveClosingTheLauncher(string scenario, string option, string key, string value)
    {
        Install(Answer(apart: true));
        Enable();
        File.Copy(ModFormatTests.Example("start/" + scenario + ".txt"), Path.Combine(Mods, "start.txt"));
        InWindow(async hand =>
        {
            await hand.Sees("Mods: Moon jump");
            hand.Press("Play");
            if (option != "") { await hand.Sees(option); hand.Press(option); }
            CollectionAssert.AreEqual(new[] { key, value }, (await Started())[^2..]);
            Assert.IsTrue(ModList.Read(ListFile).IsOn("moon-jump"));
            if (option == "") await hand.Sees("The last starts with mods did not get going, so this one goes without them. The game then has your normal saves, and those with mods stay as they are.");
            End(0);
        });
    }

    [TestMethod]
    public void FirstStartWithSeparateSavesAndChangesWhilePlaying()
    {
        Install(Answer(apart: true));
        Enable();
        string cards = Path.Combine(Player, "cards");
        Directory.CreateDirectory(cards);
        File.WriteAllText(Path.Combine(cards, "test"), "my saves");
        InWindow(async hand =>
        {
            await hand.Sees("Mods: Moon jump");
            hand.Press("Play");
            await hand.Sees("Yes, copy them", "Begin empty");
            hand.Press("Yes, copy them");
            await Started();
            Assert.AreEqual("my saves", File.ReadAllText(Path.Combine(cards + " with mods", "test")));
            await hand.Sees("Is running");
            string before = Directory.CreateDirectory(Path.Combine(cards + " before mods", "2026-12-26 12-00-01")).FullName;
            var trouble = await Assert.ThrowsAsync<Trouble>(() => hand.Card.Port.WithSavesAsync("Close the game first.", saves => saves.PutBack(before)));
            Assert.AreEqual("Close the game first.", trouble.Message);
            Assert.AreEqual("my saves", File.ReadAllText(Path.Combine(cards, "test")));
            hand.Follow("Mods: Moon jump");
            await hand.Sees("Changes apply the next time you play.");
            hand.Press("Saves…");
            await hand.Sees("Close the game before putting saves back.");
            End(0);
            hand.Press("Back");
            hand.Press("Back");
            await hand.Sees("Ready to play, with 1 mod.");
            hand.Press("Play");
            await Started();
            End(0);
        });
    }

    [TestMethod]
    public void SwitchingOffTheLastModEndsTheQuestionAboutAnUnnamedBadStart()
    {
        Install(Answer());
        File.Copy(ModFormatTests.Example("start/loaded.txt"), Path.Combine(Mods, "start.txt"));
        InWindow(async hand =>
        {
            await hand.Sees("Mods", "Ready to play.");
            await hand.Card.Mods.Pending;
            hand.Press("Play");
            await Until(() => File.Exists(Path.Combine(Player, "started.txt")) || hand.All<Button>().Any(b => b.Text == "&Try again"));
            hand.DoesNotSee("Try again");
            Assert.HasCount(5, await Started());
            End(0);
        });
    }

    [TestMethod]
    public void AModThatIsLeftOutNowNeedsNoQuestionAboutItsLastStart()
    {
        Install(Answer(state: "left out"));
        Enable();
        File.Copy(ModFormatTests.Example("start/stopped-in-a-mod.txt"), Path.Combine(Mods, "start.txt"));
        InWindow(async hand =>
        {
            await OpenMods(hand);
            hand.Press("Back");
            hand.Press("Play");
            await Until(() => File.Exists(Path.Combine(Player, "started.txt")) || hand.All<Button>().Any(b => b.Text == "&Try again"));
            hand.DoesNotSee("Try again");
            Assert.HasCount(5, await Started());
            End(0);
        });
    }

    [TestMethod]
    [DataRow("cards", "The game then has your normal saves, and those with mods stay as they are.")]
    [DataRow("cards with mods", "Without mods the game has your normal saves, and those with mods stay as they are.")]
    public void LeavingOutAModSaysWhichSavesTheGameHasThen(string cards, string sentence)
    {
        // The second mod keeps its saves apart, and only the port knows whether it runs without the first one.
        string apart = With(With(Answer(2), 0, new { cards = "cards with mods" }), 2, new { changes = "progress" });
        Install(apart);
        PortSays(With(apart, 0, new { cards }), "check-without.txt");
        ModList.Change(Mods, list => { list.Switch("moon-jump", true); list.Switch("signs-1", true); });
        File.Copy(ModFormatTests.Example("start/stopped-in-a-mod.txt"), Path.Combine(Mods, "start.txt"));
        File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(Player, "cards")).FullName, "save"), "mine");
        InWindow(async hand =>
        {
            await hand.Sees("Ready to play, with 2 mods.");
            hand.Press("Play");
            await hand.Sees("The last start", "The game stopped in the mod “Moon jump”. Start without it this time? " + sentence);
            CollectionAssert.AreEqual(new[] { "--without", "moon-jump", "--check-mods", "json" }, File.ReadAllLines(Path.Combine(Installed, "asked-mods"))[^4..]);
            hand.Press("Play without it");
            if (cards != "cards")
            {
                await hand.Sees("“New signs 1” keeps its saves apart from your normal ones. Begin with a copy of your normal saves?");
                hand.Press("Begin empty");
            }
            CollectionAssert.AreEqual(new[] { "--without", "moon-jump" }, (await Started())[^2..]);
            Assert.AreEqual(cards != "cards", Directory.Exists(Path.Combine(Player, "cards with mods")));
            End(0);
        });
    }

    [TestMethod]
    public void NoGameStartsWhileSavesAreBeingCopied()
    {
        Install(Answer());
        InWindow(async hand =>
        {
            await hand.Sees("Ready to play.", "Mods");
            await hand.Card.Mods.Pending;
            using (new ModSaves(Path.Combine(Player, "cards")).TakeTurn())
            {
                hand.Press("Play");
                await hand.Sees("Your saves are being copied at the moment. Try again when that is done.");
            }
            await Until(() => hand.Button("Play").Enabled);
            hand.Press("Play");
            await Started();

            // And nobody takes the folder away from a running one.
            var trouble = await Assert.ThrowsAsync<Trouble>(() => hand.Card.Port.TakeFolderAsync(Path.Combine(home, "elsewhere")));
            Assert.AreEqual("Close the game before choosing another folder. Try again once it has closed.", $"{trouble.Message} {trouble.Advice}");
            Assert.AreEqual(Player, hand.Card.Port.PlayerFolder);
            Assert.IsFalse(Path.Exists(Path.Combine(home, "elsewhere")));
            End(0);
        });
    }
}
