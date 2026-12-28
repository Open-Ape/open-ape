namespace OpenApe.Tests;

public sealed partial class ModPageTests
{
    [TestMethod]
    public void AModeSharesNormalSavesUnlessAnotherModRequiresSeparateOnes()
    {
        Install();
        var port = new Port(TinyDisc.Game, Github, Places, new(Places.Settings));
        string answer = Three();
        ModList.Change(Mods, list => list.Switch("new-game-plus", true));
        var data = Read(answer);
        Assert.AreEqual("New Game Plus", data.Names);
        Assert.IsFalse(data.Rows[0].Apart);
        Assert.IsTrue(data.Rows[2].Apart);
        Assert.AreEqual("cards", data.Check.Cards);
        ModList.Change(Mods, list => list.Switch("cheats", true));
        data = Read(With(answer, 0, new { cards = "cards with mods" }));
        Assert.AreEqual("New Game Plus, Cheats", data.Names);
        Assert.AreEqual("cards with mods", data.Check.Cards);
        // A future value cannot take the other choices or an explicit preference for separate saves away.
        ModList.Change(Mods, list => list.KeepApart("new-game-plus", true));
        data = Read(With(answer, 1, new { changes = "future" }));
        Assert.IsTrue(data.Rows[0].Apart);
        Assert.AreEqual("New Game Plus, Cheats", data.Names);

        ModSnapshot Read(string text) => ModSnapshot.Read(port, ModCheck.Read(text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries)), CancellationToken.None);
    }

    [TestMethod]
    public async Task RealPortRecognizesAModeAndChoosesTheSaves()
    {
        var program = ModFormatTests.FromThePort("OPEN_APE_MOD_PORT", "the built program of the port");
        Install(new TinyPort("0.1.4", more: new()
        {
            [TinyPort.Program] = File.ReadAllBytes(program),
            [TinyPort.SettingsName] = "[mods]\non = yes\nfolder = mods\n"u8.ToArray(),
        }));
        foreach (string kind in new[] { "mode", "progress" })
        {
            string folder = Directory.CreateDirectory(Path.Combine(Mods, kind)).FullName;
            File.WriteAllText(Path.Combine(folder, "mod.json"),
                $$"""{"format":1,"game":"ape-escape-3","id":"{{kind}}","name":"Story {{kind}}","version":"1.0.0","changes":"{{kind}}"}""");
        }
        var port = new Port(TinyDisc.Game, Github, Places, new(Places.Settings));
        ModList.Change(Mods, list => list.Switch("mode", true));
        foreach (bool withCheats in new[] { false, true })
        {
            ModList.Change(Mods, list => list.Switch("progress", withCheats));
            var check = await port.CheckModsAsync(null, CancellationToken.None);
            Assert.IsNotNull(check);
            var data = ModSnapshot.Read(port, check, CancellationToken.None);
            var story = data.Rows.Single(r => r.Mod.Id == "mode");
            Assert.AreEqual("mode", story.Mod.Changes);
            Assert.IsTrue(story.Mod.Fits, story.Mod.Reason);
            Assert.IsFalse(story.Apart);
            Assert.AreEqual(withCheats ? "cards with mods" : "cards", check.Cards);
        }
    }

    [TestMethod]
    public void OutsideCodeThatAddsAModeStillNeedsPermission()
    {
        Install(With(Answer(state: "asks"), 1, new { changes = "mode" }));
        InWindow(async hand =>
        {
            await OpenMods(hand);
            var box = hand.All<CheckBox>().Single();
            box.Focus();
            hand.Type(Keys.Space);
            await hand.Sees("“Moon jump” contains program code", "Switch it on", "Cancel");
            Assert.AreSame(hand.Button("Cancel"), hand.Focused);
            hand.Type(Keys.Enter);
            await hand.Sees("“Moon jump” stays off.");
            Assert.IsFalse(box.Checked);
            Assert.IsEmpty(ModList.Read(ListFile).On);
        });
    }

    [TestMethod]
    public void ARememberedImageCanBeForgottenAndChosenAgainWithoutChangingOtherSettings()
    {
        PlayedBefore(Japan);
        Install();
        PortSays(Three());
        InWindow(async hand =>
        {
            var list = await OpenMods(hand);
            var page = hand.Card.ModsPage;
            Assert.IsFalse(list.Controls.OfType<CheckBox>().First().Checked);
            Assert.AreEqual(Japan, ChosenImage);
            OpenSettings(hand, 0);
            await hand.Sees("Japan #1.iso", "Forget", "Lost places");
            CheckLostPlaces(hand, "With your Japanese disc:");
            hand.Press("Forget");
            await page.Model.Pending;
            await hand.Sees("Choose the disc…");
            Assert.AreEqual("", ChosenImage);
            CheckLostPlaces(hand, "Not included without the Japanese disc:");
            Assert.IsNull(new Settings(Places.Settings).PathOf(TinyDisc.Game, TinyDisc.Game.Discs[2]));
            Assert.IsTrue(File.Exists(Japan));
            hand.Press("Back");
            await page.Model.Pending;
            await hand.Sees("Choose the disc…");
            OpenSettings(hand, 0);
            await page.Options.TakeDiscAsync(Japan);
            await page.Model.Pending;
            await hand.Sees("Japan #1.iso", "Forget");
            CheckLostPlaces(hand, "With your Japanese disc:");
            Assert.AreEqual(Japan, ChosenImage);
            Assert.IsFalse(File.Exists(ListFile));
        });
    }

    static void CheckLostPlaces(Hand hand, string expected)
    {
        var note = hand.All<Label>().Single(label => label.Text.Contains("Japanese disc"));
        StringAssert.StartsWith(note.Text, expected);
        Assert.AreEqual(note.Text, hand.All<CheckBox>().Single(t => t.Text == "Lost places").AccessibleDescription);
    }

    [TestMethod]
    public void ForgettingAnImageSkipsEmptyEntriesInTheDiscHistory()
    {
        PlayedBefore(Japan);
        var file = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Places.Settings))!;
        file[TinyDisc.Game.Name]!["Earlier"]!.AsArray().Insert(0, null);
        File.WriteAllText(Places.Settings, file.ToJsonString());
        var remembered = new Settings(Places.Settings);
        remembered.ForgetEarlier(TinyDisc.Game, TinyDisc.Game.Discs[2]);
        var again = new Settings(Places.Settings);
        Assert.IsNull(again.PathOf(TinyDisc.Game, TinyDisc.Game.Discs[2]));
        Assert.AreEqual(Disc, again.PathOf(TinyDisc.Game, TinyDisc.Game.Discs[0]));
    }

    [TestMethod]
    public void ADiscUsedForVoicesIsKeptUntilThatChoiceChanges()
    {
        InstallWithRegionalContent(Empty);
        var port = new Port(TinyDisc.Game, Github, Places, new(Places.Settings));
        Choose(Japan);
        port.PlayerSettings.Set("game", "voices", "jp");
        Assert.Throws<Trouble>(() => port.ForgetImage(RegionalContent.Japanese));
        Assert.AreEqual(Japan, ChosenImage);
        port.PlayerSettings.Set("game", "voices", "us");
        port.ForgetImage(RegionalContent.Japanese);
        Assert.AreEqual("", ChosenImage);
    }

    [TestMethod]
    public void SwitchingModsBackOnRestoresTheTicksAndTheKeyboardPath()
    {
        Install();
        PortSays(Three());
        ModList.Change(Mods, list => list.Switch("camera-stick", true));
        new PortSettings(Ini, null).Set("mods", "on", "no");
        InWindow(async hand =>
        {
            await hand.Sees("Mods", "Ready to play.");
            await OpenMods(hand);
            await hand.Sees("Mods are switched off for now.", "Switch them on");
            hand.DoesNotSee("Tick a mod to play with it.");
            hand.Press("Switch them on");
            await hand.Card.Mods.Pending;
            await hand.Sees("Tick a mod to play with it.");
            hand.DoesNotSee("Switch them on");
            var boxes = hand.All<CheckBox>().ToArray();
            Assert.IsTrue(boxes[1].AccessibilityObject.State.HasFlag(AccessibleStates.Checked));
            boxes[0].Focus();
            foreach (string target in new[] { "Settings of New Game Plus", "Choose the Japanese disc for New Game Plus", "Modern camera",
                "Settings of Modern camera", "Cheats", "Settings of Cheats" })
            {
                hand.Type(Keys.Tab);
                Assert.AreEqual(target, hand.Focused!.AccessibilityObject.Name);
            }
            hand.Type(Keys.Enter);
            await hand.Sees("No damage", "Keep your lives");
            hand.Press("Back");
            hand.Press("Back");
            await hand.Sees("Mods: Modern camera");
        });
    }

    [TestMethod]
    public void ALongModNameDoesNotStretchTheCardOrAddAShortcut()
    {
        string name = "A long name for a mod about stars & moons along the road through town";
        Install(With(Answer(2), 1, new { name }));
        ModList.Change(Mods, list => { list.Switch("moon-jump", true); list.Switch("signs-1", true); });
        InWindow(async hand =>
        {
            await hand.Sees("Ready to play, with 2 mods.");
            var link = hand.All<TextLink>().Single(l => l.Text.StartsWith("&Mods"));
            StringAssert.Contains(link.Text, "stars && moons");
            Assert.IsFalse(hand.Window.HorizontalScroll.Visible);
            Assert.IsTrue(link.Width <= link.Parent!.ClientSize.Width, $"{link.Size} in {link.Parent.ClientSize}");
            await OpenMods(hand);
            Assert.AreEqual(name, hand.All<CheckBox>().First().Text);
        });
    }

    [TestMethod]
    [DataRow("own", false)]
    [DataRow("gone", true)]
    [DataRow("wrong", true)]
    public void LostPlacesOffersAnotherImageOnlyWhenNeeded(string state, bool choose)
    {
        Install();
        string answer = With(Three(), 1, new { from_disc = new { disc = "jp", what = "The harbor", needed = false, state } });
        if (state != "own") Choose(Japan);
        PortSays(answer);
        InWindow(async hand =>
        {
            await OpenMods(hand);
            string description = choose ? "Not included without the Japanese disc: The harbor. Everything else works with the disc you have."
                : "With your Japanese disc: The harbor.";
            await hand.Sees(description);
            OpenSettings(hand, 0);
            await hand.Sees("Lost places", description);
            CheckLostPlaces(hand, description);
            Assert.AreEqual(choose, hand.All<Button>().Any(b => b.Text == "Choose the &disc…"));
            hand.DoesNotSee("Forget");
        });
    }

    [TestMethod]
    public void AnySettingCanUseTheLiveDiscInvitation()
    {
        Install(AnswerWithDisc("here"));
        File.WriteAllText(Path.Combine(Mods, "moon-jump", "mod.json"), """
            {"format":1,"game":"ape-escape-3","id":"moon-jump","name":"Moon jump","version":"1.0.0",
             "settings":[{"key":"rooms","name":"Other rooms","from_disc":true,"kind":"tick","usual":true,"about":"Old wording."}]}
            """);
        InWindow(async hand =>
        {
            await OpenMods(hand);
            OpenSettings(hand, 0);
            await hand.Sees("Other rooms");
            hand.DoesNotSee("Old wording.");
            await hand.Sees(ListHere);
        });
    }

    [TestMethod]
    public void BundledOrderComesFromTheInstalledList()
    {
        Install();
        string answer = Three();
        File.WriteAllText(Path.Combine(Installed, "mods", "list.json"), """{"format":1,"mods":[{"id":"cheats"},{"id":"new-game-plus"}]}""");
        var port = new Port(TinyDisc.Game, Github, Places, new(Places.Settings));
        var check = ModCheck.Read(answer.Split("\r\n", StringSplitOptions.RemoveEmptyEntries));
        var data = ModSnapshot.Read(port, check, CancellationToken.None);
        CollectionAssert.AreEqual(new[] { "cheats", "new-game-plus", "camera-stick" }, data.Rows.Select(row => row.Mod.Id).ToArray());
    }

    [TestMethod]
    public void BundledModsStayFirstAndOnlyOfferSettingsTheyHave()
    {
        Install();
        var lines = Three().Split("\r\n");
        var player = Answer().Split("\r\n")[1];
        File.Delete(Path.Combine(Installed, "mods", "camera-stick", "mod.json"));
        PortSays(string.Join('\n', lines[0], player, lines[2], lines[3], lines[1]));
        InWindow(async hand =>
        {
            await OpenMods(hand);
            string[] names = ["New Game Plus", "Modern camera", "Cheats", "Moon jump"];
            CollectionAssert.AreEqual(names, hand.All<CheckBox>().Select(c => c.Text).ToArray());
            Assert.IsFalse(hand.All<Button>().Any(b => b.AccessibleName == "Settings of Modern camera"));
            Assert.HasCount(3, hand.All<Button>().Where(b => b.Text == "&Settings…").ToArray());
            OpenSettings(hand, 0);
            hand.DoesNotSee("Show its folder");
            hand.DoesNotSee("Remove");
            hand.Press("Back");
            OpenSettings(hand, 2);
            await hand.Sees("Show its folder", "Remove");
            hand.DoesNotSee("Goes first");
        });
    }
}
