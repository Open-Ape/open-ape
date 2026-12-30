using System.Text;

namespace OpenApe.Tests;

/// <summary>A mod that takes something from the player's own Japanese disc.</summary>
public sealed partial class ModPageTests
{
    const string Places8 = "Eight more places", AsTheImageIs = "as the image is",
        ListSign = "Not included without the Japanese disc: Eight more places. Everything else works with the disc you have.",
        ListHere = "With your Japanese disc: Eight more places.",
        SaysNone = "From the Japanese disc: Eight more places. The mod also runs without that disc. If you own the disc, choose your image of it.",
        SaysHere = "From your Japanese disc: Eight more places.", Moved = " It was moved or renamed, or its drive is not connected. The mod also runs without that disc.",
        SaysGone = "From your Japanese disc: Eight more places. Its image cannot be found." + Moved,
        SaysWrong = "From the Japanese disc: Eight more places. The chosen image cannot be used. The mod also runs without that disc.",
        UsesIt = "“Moon jump” uses your Japanese disc.";

    string Japan => Path.Combine(home, "Japan #1.iso");

    string AnswerWithDisc(string state = AsTheImageIs, bool needed = false, object? more = null)
    {
        string answer = With(Answer(), 1, new { from_disc = new { disc = "jp", what = Places8, needed, state } });
        return more is null ? answer : With(answer, 1, more);
    }

    string? ChosenImage => new PortSettings(Ini, null).Get("game", "jp_disc");

    void Choose(string path)
    {
        Directory.CreateDirectory(Player);
        Files.Patiently(() => File.WriteAllText(Ini, $"[game]\njp_disc = {path}\n"));  // the port may be reading it
    }

    // The launcher has played this image before, and then went back to the American one.
    void PlayedBefore(string path)
    {
        File.WriteAllBytes(path, TinyDisc.Japanese);
        var settings = new Settings(Places.Settings);
        settings.Remember(TinyDisc.Game, DiscImage.Read(path, [TinyDisc.Game]).Judge(TinyDisc.Game.Discs[2].Md5));
        settings.Remember(TinyDisc.Game, DiscImage.Read(Disc, [TinyDisc.Game]).Judge(TinyDisc.Game.Discs[0].Md5));
    }

    [TestMethod]
    public void ForgetMustRemoveTheHistoryBeforeClearingTheChosenImage()
    {
        PlayedBefore(Japan);
        Choose(Japan);
        var port = new Port(TinyDisc.Game, Github, Places, new(Places.Settings));
        var second = RegionalContent.Japanese;
        Assert.AreEqual(Japan, port.KnownImageOf(second));
        using (File.Open(Places.Settings, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.Throws<Trouble>(() => port.ForgetImage(second));
        Assert.AreEqual(Japan, ChosenImage);
        Assert.AreEqual(Japan, port.KnownImageOf(second));
        Assert.AreEqual(Japan, new Settings(Places.Settings).PathOf(TinyDisc.Game, TinyDisc.Game.Discs[2]));

        using (File.Open(Ini, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var error = Assert.Throws<Trouble>(() => port.ForgetImage(second));
            StringAssert.Contains(error.Message, "still in the game settings");
        }
        Assert.AreEqual(Japan, ChosenImage);
        Assert.IsNull(port.KnownImageOf(second));
        var again = new Settings(Places.Settings);
        Assert.IsNull(again.PathOf(TinyDisc.Game, TinyDisc.Game.Discs[2]));
        Assert.AreEqual(Disc, again.PathFor(TinyDisc.Game));

        // The retry only needs to clear the game setting. There is no history left to rewrite.
        using (File.Open(Places.Settings, FileMode.Open, FileAccess.Read, FileShare.Read))
            port.ForgetImage(second);
        Assert.AreEqual("", ChosenImage);
        Assert.IsTrue(File.Exists(Japan));
    }

    [TestMethod]
    public void ForgetCannotClearTheDiscAnotherWindowNowUsesForPlay()
    {
        PlayedBefore(Japan);
        Choose(Japan);
        var port = new Port(TinyDisc.Game, Github, Places, new(Places.Settings));
        var image = DiscImage.Read(Japan, [TinyDisc.Game]).Judge(TinyDisc.Game.Discs[2].Md5);
        new Settings(Places.Settings).Remember(TinyDisc.Game, image);
        Assert.Throws<Trouble>(() => port.ForgetImage(RegionalContent.Japanese));
        Assert.AreEqual(Japan, ChosenImage);
        Assert.AreEqual(Japan, new Settings(Places.Settings).PathFor(TinyDisc.Game));
    }

    static ModRow Row(Hand hand) => hand.Card.Mods.Data!.Rows[0];

    [TestMethod]
    public void ModButtonsUseTheWindowDpi()
    {
        Install(Answer());
        InWindow(async hand =>
        {
            await OpenMods(hand);
            var back = hand.Button("Back");
            Assert.AreEqual(back.LogicalToDeviceUnits(8), back.Padding.Left);
            var row = hand.Button("Settings…");
            Assert.AreEqual(row.LogicalToDeviceUnits(8), row.Margin.Left);
        });
    }

    [TestMethod]
    [DataRow(100)]
    [DataRow(200)]
    [DataRow(300)]
    public void DiscPathAndButtonStayReadable(int percent)
    {
        Install(AnswerWithDisc());
        File.WriteAllBytes(Japan, TinyDisc.Japanese);
        Choose(Japan);
        InWindow(async hand =>
        {
            hand.Window.AutoSize = false;
            hand.Window.MinimumSize = Size.Empty;
            hand.Window.ClientSize = new Size(800, 560);
            hand.Window.Font = new Font("Segoe UI", percent / 10f);
            await OpenMods(hand);
            OpenSettings(hand, 0);
            await hand.Sees(SaysHere, Japan);
            var button = hand.Button("Choose another image…");
            var label = hand.All<PathLabel>().Single();
            Assert.IsTrue(label.Width >= TextRenderer.MeasureText("Not chosen", label.Font).Width, $"{label.Bounds} beside {button.Bounds}");
            Assert.IsFalse(label.Bounds.IntersectsWith(button.Bounds));
            Assert.IsTrue(button.CanSelect);
        });
    }

    [TestMethod]
    public void TheImageIsChosenOnThePageOfTheMod()
    {
        Install(AnswerWithDisc());
        Enable();
        InWindow(async hand =>
        {
            await hand.Sees("Ready to play, with 1 mod.");  // the card does not ask for anything
            await OpenMods(hand);
            Assert.AreEqual(ListSign, Row(hand).Invitation);
            hand.Press("Settings…");
            await hand.Sees(SaysNone, "Not chosen", "Choose the image…");
            hand.Drop(Disc);  // while this page is open a disc belongs to it, and this is the American one
            const string wanted = " Choose a complete image of the Japanese version. Nothing was changed.";
            await hand.Sees("This is the American version." + wanted, SaysNone);
            // What a file is instead helps the player more than that it is the wrong one.
            string zip = Path.Combine(home, "Japan.zip"), half = Path.Combine(home, "half.iso");
            File.WriteAllBytes(zip, TinyDisc.Japanese);
            File.WriteAllBytes(half, TinyDisc.Japanese[..^1]);
            foreach (var (path, sentence) in new[]
            {
                (zip, "This is a .zip file, but a plain .iso file is needed."), (Path.Combine(home, "none.iso"), "This file cannot be found."),
                (half, "This image of the Japanese version is not complete: 0 of 0 MB are there."),
            })
            {
                await hand.Card.ModsPage.Options.TakeDiscAsync(path);
                await hand.Sees(sentence + wanted, SaysNone);
            }
            Assert.IsNull(ChosenImage);
            File.WriteAllBytes(Japan, TinyDisc.Japanese);
            hand.Button("Choose the image…").Focus();
            hand.Drop(Japan);
            await hand.Sees(SaysHere, Japan, "Choose another image…", "Saved.");
            Assert.AreEqual(Japan, ChosenImage);
            await hand.Card.Mods.Pending;
            Assert.AreEqual("here", Row(hand).Mod.FromDisc!.State, "the port has been asked again");
            Assert.AreEqual("Choose another &image…", hand.Focused?.Text);
            hand.Press("Back");
            Assert.AreEqual("", Row(hand).Below);
            hand.Press("Back");
            await hand.Sees("This is the American version, and the copy is complete.", "Ready to play, with 1 mod.");
        });
    }

    [TestMethod]
    [DataRow("none", SaysNone, true)]
    [DataRow("gone", SaysGone, true)]
    [DataRow("wrong", SaysWrong, true)]
    [DataRow("here", SaysHere, false)]
    [DataRow("sleeps", "From the Japanese disc: Eight more places.", false, DisplayName = "a word of a later version")]
    public void AnOptionalDiscIsExplainedEvenWhenTheModIsOff(string state, string sentence, bool isMissing)
    {
        Install(AnswerWithDisc(state));
        InWindow(async hand =>
        {
            var list = await OpenMods(hand);
            string sign = isMissing ? ListSign : state == "here" ? ListHere : "";
            Assert.AreEqual(sign, Row(hand).Invitation, "it is off");
            list.Controls.OfType<CheckBox>().First().Focus();
            hand.Type(Keys.Space);
            await hand.Card.Mods.Pending;
            Assert.IsTrue(Row(hand).On);
            Assert.AreEqual(sign, Row(hand).Invitation);
            StringAssert.EndsWith(list.Controls.OfType<CheckBox>().First().AccessibleDescription!, sign, "for screen readers");
            hand.Press("Settings…");
            await hand.Sees(sentence);
        });
    }

    [TestMethod]
    [DataRow("none", "No image of the Japanese disc is chosen, so this is missing: Eight more places.", SaysNone)]
    [DataRow("wrong", "The chosen image of the Japanese disc cannot be used, so this is missing: Eight more places. This is the American version.",
        "The chosen image of the Japanese disc cannot be used, so this is missing: Eight more places. This is the American version. The mod also runs without that disc.")]
    [DataRow("gone", "The image of the Japanese disc cannot be found, so this is missing: Eight more places.",
        "The image of the Japanese disc cannot be found, so this is missing: Eight more places." + Moved)]
    [DataRow("gone", "The image of the Japanese disc cannot be read, because its drive does not answer, so this is missing: Eight more places.",
        "The image of the Japanese disc cannot be read, because its drive does not answer, so this is missing: Eight more places. The mod also runs without that disc.")]
    public void WhatThePortSaysAboutTheImageStandsOnlyOnThePage(string state, string sentence, string onThePage)
    {
        const string other = "Its files make Eight more places larger than the game expects.";
        Install(AnswerWithDisc(state, more: new { says = new[] { other, sentence } }));
        InWindow(async hand =>
        {
            await OpenMods(hand);
            Assert.AreEqual(other, Row(hand).Below, "only the short explanation is on the list");
            Assert.AreEqual(ListSign, Row(hand).Invitation);
            hand.Press("Settings…");
            await hand.Sees(other, onThePage);
        });
    }

    [TestMethod]
    public void ADamagedImageIsNoticedAlthoughItIsThere()
    {
        const string says = "A part of the image of the Japanese disc is damaged, so a part of this is missing: Eight more places. Make the image again from your disc.";
        Install(AnswerWithDisc("here", more: new { says = new[] { says } }));
        Enable();
        InWindow(async hand =>
        {
            await OpenMods(hand);
            Assert.AreEqual(ListSign, Row(hand).Invitation);
            hand.Press("Settings…");
            await hand.Sees(says + " The mod also runs without that disc.", "Choose another image…");
        });
    }

    [TestMethod]
    public void ADriveThatDoesNotAnswerIsNamedWhileThePortWaitsForIt()
    {
        const string waits = "Waiting for the drive with the image of your other disc.";
        Choose(Japan);
        Install(AnswerWithDisc("gone"));
        Enable();
        File.WriteAllText(Path.Combine(Installed, "slow"), "6000");
        using var isBack = new ManualResetEventSlim();
        InWindow(async hand =>
        {
            hand.Card.Mods.IsThere = path => { Assert.AreEqual(Japan, path); isBack.Wait(); return false; };
            await hand.Sees(waits);
            hand.Follow("Mods");
            await hand.Sees(waits);
            Assert.IsNull(hand.Card.Mods.Data);
            isBack.Set();
            await hand.Card.Mods.Pending;
            hand.DoesNotSee(waits);
            // Many large mods can take as long, and then the drive is not to blame.
            hand.Card.Mods.IsThere = _ => true;
            hand.Card.Mods.StartOver();
            await Task.Delay(3000);
            Assert.IsFalse(hand.Card.Mods.WaitsForDrive);
            hand.DoesNotSee(waits);
        });
    }

    [TestMethod]
    public void WhoPlaysTheJapaneseDiscReadsNothing()
    {
        PlayedBefore(Japan);
        File.Copy(Japan, Disc, true);
        InstallWithRegionalContent(With(AnswerWithDisc("own"), 0, new { disc = "jp" }));
        Enable();
        InWindow(async hand =>
        {
            await OpenMods(hand);
            Assert.AreEqual(ListHere, Row(hand).Invitation);
            hand.Press("Settings…");
            await hand.Sees("Keep saves apart");
            foreach (string text in new[] { "disc", "image" }) hand.DoesNotSee(text);
        });
        Assert.IsNull(ChosenImage);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void AnImageThatTheLauncherKnowsIsTakenWithoutAQuestion(bool isOn)
    {
        PlayedBefore(Japan);
        Install(AnswerWithDisc());
        if (isOn) Enable();
        InWindow(async hand =>
        {
            await OpenMods(hand);
            Assert.AreEqual(Japan, ChosenImage, "a known disc is recognized before choosing the mod");
            Assert.AreEqual(ListHere, Row(hand).Invitation);
            if (isOn) await hand.Sees(UsesIt);
            Assert.AreEqual("", Row(hand).Below);
            hand.Press("Settings…");
            await hand.Sees(SaysHere, Japan);
            Assert.AreEqual(Japan, ChosenImage);
        });
    }

    [TestMethod]
    public void ThatAnImageWasTakenIsSaidWhenThePageIsOpened()
    {
        PlayedBefore(Japan);
        Install(AnswerWithDisc());
        Enable();
        InWindow(async hand =>
        {
            await hand.Sees("Ready to play, with 1 mod.");
            await hand.Card.Mods.Pending;
            Assert.AreEqual(Japan, ChosenImage);
            await OpenMods(hand);
            await hand.Sees(UsesIt);
            hand.Press("Back");
            await OpenMods(hand);
            hand.DoesNotSee(UsesIt);
        });
    }

    [TestMethod]
    public async Task ANewCheckDuringASecondDiscReadKeepsTheExplanation()
    {
        PlayedBefore(Japan);
        Choose("old name.iso");
        Install(AnswerWithDisc());
        Enable();
        var model = new Port(TinyDisc.Game, Github, Places, new(Places.Settings)).ModState;
        using var wake = new ManualResetEventSlim();
        var reading = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        model.ReadKnownImage = path =>
        {
            reading.TrySetResult();
            wake.Wait(TimeSpan.FromSeconds(5));
            return DiscImage.Read(path, [TinyDisc.Game]);
        };
        var said = new List<string>();
        model.Changed += words => { if (words != "") said.Add(words); };
        model.RefreshAnswer();
        await reading.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var first = model.Pending;
        model.RefreshAnswer();
        wake.Set();
        await Task.WhenAll(first, model.Pending);
        Assert.AreEqual(Japan, ChosenImage);
        Assert.AreEqual(ListHere, model.Data!.Rows.Single().Invitation);
        CollectionAssert.Contains(said, $"{UsesIt} The chosen image cannot be found, so it is “Japan #1.iso” now.");
    }

    [TestMethod]
    public void AnImageThatWasRenamedIsFoundAgain()
    {
        PlayedBefore(Japan);  // under its new name
        Choose("old name.iso");
        Install(AnswerWithDisc());
        Enable();
        InWindow(async hand =>
        {
            await OpenMods(hand);
            await hand.Sees($"{UsesIt} The chosen image cannot be found, so it is “Japan #1.iso” now.");
            Assert.AreEqual(Japan, ChosenImage);
            Assert.AreEqual("", Row(hand).Below);
        });
    }

    [TestMethod]
    public void AKnownImageDoesNotTakeThePlaceOfAChosenOneAndHasToBeRight()
    {
        PlayedBefore(Japan);
        string chosen = Path.Combine(home, "chosen.iso");
        File.WriteAllText(chosen, "It is there, and it is no disc.");
        Choose(chosen);
        Install(AnswerWithDisc());
        Enable();
        InWindow(async hand =>
        {
            await OpenMods(hand);
            Assert.AreEqual(chosen, ChosenImage);
            hand.Press("Settings…");
            await hand.Sees(SaysWrong, chosen);
            hand.Press("Back");
            hand.Press("Back");
            foreach (var other in new[] { TinyDisc.American, TinyDisc.Japanese[..^1], null })
            {
                if (other is null) File.Delete(Japan);
                else File.WriteAllBytes(Japan, other);
                Choose("");
                hand.Card.Mods.RefreshAnswer();
                await OpenMods(hand);
                Assert.AreEqual("", ChosenImage);
                Assert.AreEqual(ListSign, Row(hand).Invitation);
                hand.Press("Back");
            }
        });
    }

    [TestMethod]
    public void AKnownImageOnADriveThatDoesNotAnswerHoldsNobodyUp()
    {
        PlayedBefore(Japan);
        Install(AnswerWithDisc());
        Enable();
        using var wake = new ManualResetEventSlim();
        InWindow(async hand =>
        {
            hand.Card.Mods.ReadKnownImage = path =>
            {
                wake.Wait(TimeSpan.FromSeconds(10));
                return DiscImage.Read(path, [TinyDisc.Game]);
            };
            await hand.Sees("Mods: Moon jump");
            var time = System.Diagnostics.Stopwatch.StartNew();
            await OpenMods(hand);
            Assert.AreEqual(ListSign, Row(hand).Invitation);
            hand.Press("Settings…");
            await hand.Sees(SaysNone, "Not chosen");
            Assert.IsLessThan(5, time.Elapsed.TotalSeconds);
            wake.Set();
            File.WriteAllBytes(Japan, TinyDisc.Japanese);
            await hand.Card.ModsPage.Options.TakeDiscAsync(Japan);
            Assert.AreEqual(Japan, ChosenImage);
        });
    }

    [TestMethod]
    public void AnImageThatComesAndGoesIsNoticedOnThePage()
    {
        File.WriteAllBytes(Japan, TinyDisc.Japanese);
        Choose("..\\" + Path.GetFileName(Japan));
        Install(AnswerWithDisc());
        Enable();
        InWindow(async hand =>
        {
            await OpenMods(hand);
            hand.Press("Settings…");
            await hand.Sees(SaysHere);
            async Task ComesBackToTheWindow(string sentence)
            {
                hand.Card.ModsPage.Options.LookAgain();
                await hand.Sees(sentence);
                Assert.AreEqual(1, hand.All<Button>().Count(b => b.Text.Contains("&image")));
            }
            File.Move(Japan, Japan + ".away");
            await ComesBackToTheWindow(SaysGone);
            File.WriteAllText(Japan, "half of it");
            await ComesBackToTheWindow(SaysWrong);
            File.Move(Japan + ".away", Japan, true);
            hand.Tick("Keep saves apart");
            await ComesBackToTheWindow(SaysHere);
            Assert.IsTrue(hand.All<CheckBox>().Single(b => b.Text == "Keep saves apart").Checked);

            // Without the image the game starts all the same, and nobody asks anything.
            File.Delete(Japan);
            hand.Press("Back");
            hand.Press("Back");
            await hand.Card.Mods.Pending;
            await hand.Sees("Ready to play, with 1 mod.");
            hand.Press("Play");
            CollectionAssert.DoesNotContain(await Started(), "--mods");
            End(0);
        });
    }

    [TestMethod]
    public void AModThatNeedsTheDiscSaysWhyItIsLeftOut()
    {
        const string why = "It needs the Japanese disc, and no image of it is chosen.";
        Install(AnswerWithDisc("none", needed: true, more: new { state = "left out", why = "other_disc", says = new[] { why } }));
        Enable();
        File.WriteAllBytes(Japan, TinyDisc.Japanese);
        InWindow(async hand =>
        {
            await hand.Sees($"Ready to play. “Moon jump” is left out. {why}");
            await OpenMods(hand);
            Assert.AreEqual($"Left out. {why}", Row(hand).Below, "said once");
            hand.Press("Settings…");
            await hand.Sees($"Left out. {why}", "From the Japanese disc: Eight more places. If you own the disc, choose your image of it.");
            hand.Button("Choose the image…").Focus();
            PortSays(AnswerWithDisc(needed: true));
            hand.Drop(Japan);
            await hand.Sees(SaysHere, "Saved.");
            await hand.Card.Mods.Pending;
            hand.DoesNotSee("Left out");
            Assert.AreEqual("Choose another &image…", hand.Focused?.Text);
        });
    }

    [TestMethod]
    [DataRow("us", true)]
    [DataRow("jp", false)]
    public void AnOlderPortCannotUseTheImage(string disc, bool says)
    {
        PlayedBefore(Japan);
        Install(With(Answer(), 0, new { disc }));
        Enable();
        Describe("moon-jump", "\"format\":", "\"from_disc\":{\"disc\":\"jp\",\"files\":[\"stage/a\"],\"what\":\"Eight more places\"},\"format\":");
        InWindow(async hand =>
        {
            await OpenMods(hand);
            Assert.AreEqual("", Row(hand).Invitation);
            hand.Press("Settings…");
            await hand.Sees("Keep saves apart");
            if (says) await hand.Sees("From the Japanese disc: Eight more places. That needs a newer version of the port.");
            else hand.DoesNotSee("Japanese disc");
            hand.DoesNotSee("Choose");
            Assert.IsFalse(hand.Card.ModsPage.Options.TakesDiscs);
        });
        Assert.IsNull(ChosenImage);
    }

    [TestMethod]
    public void RegionalContentSaysWhichModUsesTheImage()
    {
        File.WriteAllBytes(Japan, TinyDisc.Japanese);
        Choose(Japan);
        InstallWithRegionalContent(AnswerWithDisc());
        Enable();
        InWindow(async hand =>
        {
            await hand.Sees("Ready to play, with 1 mod.");
            async Task Open()
            {
                await hand.Card.Mods.Pending;
                hand.Follow("Settings");
                hand.Press("Regional content…");
            }
            await Open();
            await hand.Sees(Japan, "Changes apply the next time you play. “Moon jump” uses your Japanese disc.");
            hand.Press("Use only the American disc");
            await hand.Sees("Voices, texts and all other choices here come from the American disc again. Your other images stay in the list. “Moon jump” uses your Japanese disc. You switch mods off under Mods.");
            Assert.AreEqual(Japan, ChosenImage);
            File.Move(Japan, Japan + ".away");
            hand.Press("Back");
            await hand.Card.Mods.Pending;
            hand.Press("Regional content…");
            await hand.Sees("Changes apply the next time you play. “Moon jump” uses your Japanese disc. Its image cannot be found.");
            // Chosen here, it counts for the mod as well.
            await hand.Card.SettingsPage.Regional.TakeDiscAsync(RegionalContent.Japanese, Japan + ".away");
            await hand.Sees("The Japanese disc can be used now. Choose below what the game takes from it.");
            hand.Press("Back");
            hand.Press("Back");
            await hand.Card.Mods.Pending;
            await hand.Sees("Ready to play, with 1 mod.");
            Assert.AreEqual("here", Row(hand).Mod.FromDisc!.State);
        });
    }

    [TestMethod]
    public void TheEuropeanVersionSaysWhereTheImageIsChosen()
    {
        const string own = "The European version has its own languages and content, so nothing has to be set here. You choose the language in the game's own menu.";
        File.WriteAllBytes(Disc, TinyDisc.European);
        File.WriteAllBytes(Japan, TinyDisc.Japanese);
        Choose(Japan);
        InstallWithRegionalContent(With(AnswerWithDisc(), 0, new { disc = "eu" }));
        Enable();
        InWindow(async hand =>
        {
            await hand.Sees("Ready to play, with 1 mod.");
            foreach (string more in new[] { " “Moon jump” uses your Japanese disc. You choose its image in the settings of the mod.", "" })
            {
                await hand.Card.Mods.Pending;
                hand.Follow("Settings");
                hand.Press("Regional content…");
                await hand.Sees(own + more);
                hand.Press("Back");
                hand.Press("Back");
                if (more == "") return;
                await OpenMods(hand);
                SwitchOff(hand);
                hand.Press("Back");
            }
        });
    }

    // The discs are the real ones and all else is that of the example.
    static readonly Game RealDiscs = TinyDisc.Game with { Discs = Game.All[0].Discs };

    // Two mods that take something from the Japanese disc, and the second one needs it. The real program answers for them.
    void InstallTheRealPort()
    {
        string program = ModFormatTests.FromThePort("OPEN_APE_MOD_PORT", "the built program of the port");
        foreach (var (id, needed) in new[] { ("more-places", "false"), ("only-places", "true") })
            File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(Mods, id)).FullName, "mod.json"),
                $$$"""{"format":1,"id":"{{{id}}}","name":"{{{id}}}","version":"1.0.0","game":"ape-escape-3","from_disc":{"disc":"jp","files":["stage/made_up"],"what":"{{{Places8}}}","needed":{{{needed}}}}}""");
        ModList.Change(Mods, list => { list.Switch("more-places", true); list.Switch("only-places", true); });
        Install(new TinyPort("0.3.0", more: new() { [TinyPort.Program] = File.ReadAllBytes(program), [TinyPort.SettingsName] = "[mods]\non = yes\nfolder = mods\n"u8.ToArray() }));
    }

    void WithTheRealDiscs(Func<Hand, ModRows, Task> script) => HiddenDesktop.Run(() => new MainWindow([RealDiscs], Places, Github, null), async window =>
    {
        var hand = new Hand(window);
        await Until(() => hand.All<TextLink>().Any(l => l.Text.StartsWith("&Mods")));
        await hand.Card.Mods.Pending;
        hand.Follow(hand.All<TextLink>().Single(l => l.Text.StartsWith("&Mods")).Text.Replace("&", ""));
        await hand.Card.Mods.Pending;
        await script(hand, hand.All<ModRows>().Single());
    });

    [TestMethod]
    public void TheRealPortSaysHowItStandsWithTheImage()
    {
        InstallTheRealPort();
        string image = Path.Combine(home, "Japan.iso");
        const string gone = "It needs the Japanese disc as well, and ";
        WithTheRealDiscs(async (hand, list) =>
        {
            foreach (var (state, sentence, why) in new[]
            {
                ("none", SaysNone, gone + "no image of it is chosen."),
                ("gone", "The image of the Japanese disc cannot be found, so this is missing: Eight more places." + Moved, gone + "its image cannot be found."),
                ("wrong", "The chosen image of the Japanese disc cannot be used, so this is missing: Eight more places. ", gone + "the chosen image cannot be used. "),
            })
            {
                if (state != "none") hand.Card.Port.PlayerSettings.Set("game", "jp_disc", image);
                if (state == "wrong") File.WriteAllBytes(image, TinyDisc.Japanese);  // not one that the real port knows
                hand.Card.Mods.RefreshAnswer();
                await hand.Card.Mods.Pending;
                var rows = hand.Card.Mods.Data!.Rows;
                Assert.AreEqual((state, state), (rows[0].Mod.FromDisc!.State, rows[1].Mod.FromDisc!.State));
                Assert.AreEqual((true, ListSign), (rows[0].Mod.Fits, rows[0].Invitation));
                Assert.AreEqual("other_disc", rows[1].Mod.Why);
                StringAssert.StartsWith(rows[1].Below, $"Left out. {why}");
                OpenSettings(hand, 0);
                Assert.IsTrue(hand.All<Label>().Any(l => l.Text.StartsWith(sentence)), string.Join(" | ", hand.All<Label>().Select(l => l.Text)));
                Assert.AreEqual(1, hand.All<Label>().Count(l => l.Text.Contains(Places8)), "said once");
                hand.Press("Back");
            }
        });
    }

    [TestMethod]
    public void TheRealPortTakesTheRealDisc()
    {
        InstallTheRealPort();
        string image = ModFormatTests.FromThePort("OPEN_APE_JAPANESE_DISC", "an image of the Japanese disc");
        WithTheRealDiscs(async (hand, _) =>
        {
            OpenSettings(hand, 0);
            await hand.Sees(SaysNone);
            hand.Drop(image);
            await hand.Sees(SaysHere, Path.GetFullPath(image), "Saved.");
            await hand.Card.Mods.Pending;
            foreach (var row in hand.Card.Mods.Data!.Rows)
                Assert.AreEqual(("here", true, ""), (row.Mod.FromDisc!.State, row.Mod.Fits, row.Below), row.Mod.Id);
            var own = await hand.Card.Port.CheckModsAsync(new DiscImage(image, DiscState.Complete), CancellationToken.None);
            Assert.AreEqual("jp", own!.Disc);
            foreach (var mod in own.Mods) Assert.AreEqual(("own", true, 0), (mod.FromDisc!.State, mod.Fits, mod.Says.Length), mod.Id);
        });
    }

    void InstallWithRegionalContent(string answer)
    {
        var port = new TinyPort("0.3.0", allDiscs: true, more: new()
        {
            [TinyPort.SettingsName] = Encoding.UTF8.GetBytes(TinyPort.UsualSettings + TinyPort.MoreSettings + "\n[mods]\non = yes\nfolder = mods\n"),
            ["check.txt"] = Encoding.UTF8.GetBytes(answer),
        });
        Install(port);
    }
}
