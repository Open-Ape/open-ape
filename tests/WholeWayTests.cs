namespace OpenApe.Tests;

/// <summary>
/// The whole way as a player goes it, in the real window: choose a disc, get the port from a false GitHub, play, settings, a newer
/// version. The port is a small program that writes down how it was started.
/// </summary>
[TestClass]
public sealed class WholeWayTests
{
    readonly string home = Directory.CreateTempSubdirectory("open-ape-test-").FullName;
    readonly FalseGitHub server = new();

    string Player => Path.Combine(home, TinyDisc.Game.Name);
    string DiscPath => Path.Combine(home, "My disc.iso");

    [TestInitialize]
    public void MakeDisc() => File.WriteAllBytes(DiscPath, TinyDisc.American);

    [TestCleanup]
    public void Clean()
    {
        server.Dispose();
        for (int tries = 0; ; tries++)
            try { Directory.Delete(home, recursive: true); return; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException && tries < 100) { Thread.Sleep(100); }  // the port is just ending
    }

    void InWindow(Func<Hand, Task> script, string? file = null) => HiddenDesktop.Run(
        () => new MainWindow([TinyDisc.Game], new Places(home, home), new GitHub(server.Address, TimeSpan.FromSeconds(1), _ => TimeSpan.FromMilliseconds(50)), file),
        window => script(new Hand(window)));

    // How the port was started. Virus scanners look into a new file for a moment, so this is tried more than once.
    async Task<string[]> Started(string? folder = null)
    {
        var file = Path.Combine(folder ?? Player, "started.txt");
        for (int tries = 0; ; tries++)
        {
            await Task.Delay(25);
            try
            {
                var lines = File.ReadAllLines(file);
                File.Delete(file);
                return lines;
            }
            catch (IOException) when (tries < 400) { }
        }
    }

    void End(int code)
    {
        File.WriteAllText(Path.Combine(Player, "end.new"), $"{code}");
        File.Move(Path.Combine(Player, "end.new"), Path.Combine(Player, "end"));
    }

    [TestMethod]
    public void TheAmericanUndubPlaysWithTheAmericanPort()
    {
        File.WriteAllBytes(DiscPath, TinyDisc.Undub);
        server.Publish(new TinyPort("0.1.0"));
        InWindow(async hand =>
        {
            await hand.Sees("Choose the .iso file made from your own Example disc.");
            hand.Drop(DiscPath);
            await hand.Sees("This is the American version with Japanese voices, and the copy is complete.", "Get Example (1 MB)");
            hand.Press("Get Example (1 MB)");
            await hand.Sees("Ready to play.");
            hand.Press("Play");
            CollectionAssert.AreEqual(new[] { "--disc", DiscPath }, (await Started())[^2..]);
            End(0);
            await hand.Sees("Ready to play.");
        });
    }

    [TestMethod]
    public void FirstTimeAndSecondTime()
    {
        var port = new TinyPort("0.1.0");
        server.Publish(port, isPrerelease: true);
        InWindow(async hand =>
        {
            await hand.Sees("Choose the .iso file made from your own Example disc.");
            await hand.Sees("Version 0.1.0 of 23 December 2026, a test version.");
            Assert.IsTrue(hand.Button("Get Example (1 MB)").Enabled);
            hand.Drop(DiscPath);
            await hand.Sees("This is the American version, and the copy is complete.");
            hand.Press("Get Example (1 MB)");
            await hand.Sees("Ready to play.");
            Assert.AreEqual("Play: Example", hand.Focused?.AccessibleName);

            hand.Press("Play");
            await hand.Sees("The game is running. It goes on when you close this window.");
            Assert.IsFalse(hand.Button("Is running").Enabled);
            CollectionAssert.AreEqual(new[]
            {
                Path.Combine(home, "ports", TinyPort.Name, "0.1.0", TinyPort.Program), "--settings", Path.Combine(Player, TinyPort.SettingsName), "--disc", DiscPath,
            }, await Started());
            End(0);
            await hand.Sees("Ready to play.");
        });

        InWindow(async hand =>
        {
            await hand.Sees("Ready to play.");
            hand.Press("Play");
            await Started();
        });

        // The launcher was closed, and the game goes on. A new launcher finds it.
        InWindow(async hand =>
        {
            await hand.Sees("The game is running. It goes on when you close this window.");
            End(0);
            await hand.Sees("Ready to play.");
        });
    }

    [TestMethod]
    public void NewerVersionAndTheWayBack()
    {
        server.Publish(new TinyPort("0.1.0"));
        InWindow(async hand =>
        {
            await hand.Sees("Version 0.1.0 of 23 December 2026, a test version.");
            hand.Press("Get Example (1 MB)");
            await hand.Sees("Ready to play.");
        }, DiscPath);

        server.Publish(new TinyPort("0.2.0"));
        InWindow(async hand =>
        {
            await hand.Sees("There is a newer version: 0.2.0, a test version.");
            Assert.IsTrue(hand.Button("Play").Enabled);
            hand.Press("Get it (1 MB)");
            await hand.Sees("Ready to play.", "Version 0.2.0 of 23 December 2026, a test version.");
            hand.Press("Play");
            StringAssert.Contains((await Started())[0], @"\0.2.0\");
            End(3);
            await hand.Sees("The game has stopped by itself. Press Play again: it may offer to go on from there.");
            Assert.IsTrue(hand.Button("Open the log").Enabled);
            Assert.IsTrue(hand.Button("Play").Enabled);
            hand.Press("Back to 0.1.0");
            await hand.Sees("There is a newer version: 0.2.0, a test version.");
            hand.Press("Play");
            StringAssert.Contains((await Started())[0], @"\0.1.0\");
            End(1);
            await hand.Sees("The game did not start. Its message said why.");
        });
        Assert.IsFalse(Directory.Exists(Path.Combine(home, "ports", TinyPort.Name, "0.2.0")));
    }

    [TestMethod]
    public void TroubleOnTheWayIsSaidAndTheNextTryGoesOn()
    {
        var port = new TinyPort("0.1.0");
        server.Publish(port);
        int asked = 0;
        server.Files[FalseGitHub.StorageOf(port)] = question => Answer.File(port.Archive, question) with { BreaksAfter = asked++ == 0 ? 50_000 : 0 };
        InWindow(async hand =>
        {
            await hand.Sees("Version 0.1.0 of 23 December 2026, a test version.");
            hand.Press("Get Example (1 MB)");
            await hand.Sees("The connection to GitHub was lost. What has arrived is kept. The next try goes on from there.");
            server.Files[FalseGitHub.StorageOf(port)] = question => question.From == 50_000 ? Answer.File(port.Archive, question) : Answer.Text("", 400);
            hand.Press("Get Example (1 MB)");
            await hand.Sees("To play, choose a complete American version.");
        });
    }

    [TestMethod]
    public void CancelStopsAndNothingIsLost()
    {
        var port = new TinyPort("0.1.0");
        server.Publish(port);
        server.Files[FalseGitHub.StorageOf(port)] = question => Answer.File(port.Archive, question) with { StandsStillAfter = 60_000 };
        InWindow(async hand =>
        {
            await hand.Sees("Version 0.1.0 of 23 December 2026, a test version.");
            hand.Press("Get Example (1 MB)");
            await hand.Sees("Downloading the port.");
            Assert.AreEqual("Cancel", hand.Focused?.Text.Replace("&", ""));
            hand.Press("Cancel");
            await hand.Sees("Stopped. What has arrived is kept for the next try.");
        });
    }

    [TestMethod]
    public void WithoutANetworkAFileWillDo()
    {
        server.Dispose();
        var port = new TinyPort("0.1.0");
        var archive = Path.Combine(home, port.ArchiveName);
        File.WriteAllBytes(archive, port.Archive);
        InWindow(async hand =>
        {
            await hand.Sees("There is no connection to GitHub. Check your network, then try again. You can also install from a file.");
            hand.Card.Install(archive);
            await hand.Sees("Ready to play.");
        }, DiscPath);

        // Whoever has the port is not bothered with that.
        InWindow(async hand =>
        {
            await hand.Sees("Ready to play.");
            await Task.Delay(300);
            hand.DoesNotSee("There is no connection to GitHub.");
            File.Delete(Path.Combine(home, "ports", TinyPort.Name, "0.1.0", TinyPort.Program));
            hand.Card.LookForGame();  // as when the player comes back to the window
            await hand.Sees("example-port.exe is missing. A virus scanner may have taken it away. Get the port again.");
            Assert.IsFalse(hand.Button("Play").Enabled);
            hand.Card.Install(archive);
            await hand.Sees("Ready to play.");
        });
    }

    [TestMethod]
    public void NothingIsAskedIfThePlayerDoesNotWantIt()
    {
        server.Publish(new TinyPort("0.1.0"));
        var settings = new Settings(Path.Combine(home, "launcher.json"));
        settings.SetAsks(TinyDisc.Game, false);
        InWindow(async hand =>
        {
            await Task.Delay(500);
            Assert.IsEmpty(server.Questions);
            hand.Press("Get Example");
            await hand.Sees("To play, choose a complete American version.");
        });
    }

    static byte[] ImageOf(string version) => version switch { "European version" => TinyDisc.European, "Japanese version" => TinyDisc.Japanese, _ => TinyDisc.American };

    [TestMethod]
    [DataRow("American version", "SCUS_000.01")]
    [DataRow("European version", "SCES_000.02")]
    [DataRow("Japanese version", "SCPS_000.04")]
    public void AnyOfTheThreeDiscsIsEnough(string version, string boot)
    {
        File.WriteAllBytes(DiscPath, ImageOf(version));
        server.Publish(TinyPort.ForAllDiscs("0.2.0"));
        InWindow(async hand =>
        {
            await hand.Sees("The American, European or Japanese version will do. You can also drop it on this window.");
            hand.Drop(DiscPath);
            // The version on offer says it, before anything is on this PC.
            await hand.Sees("Version 0.2.0 of 23 December 2026, a test version.", $"This is the {version}, and the copy is complete.", "The port runs this version.");
            hand.Press("Get Example (1 MB)");
            await hand.Sees("Ready to play.", $"This is the {version}, and the copy is complete.");
            Assert.IsTrue(File.Exists(Path.Combine(home, "ports", TinyPort.Name, "0.2.0", "image", boot, "game.elf")));
            hand.Press("Play");
            CollectionAssert.AreEqual(new[]
            {
                Path.Combine(home, "ports", TinyPort.Name, "0.2.0", TinyPort.Program), "--settings", Path.Combine(Player, TinyPort.SettingsName), "--disc", DiscPath,
            }, await Started());
            End(0);
            await hand.Sees("Ready to play.");
            hand.Card.Take(new DiscImage(DiscPath, DiscState.Reading));
            await hand.Sees("The disc image is being read.", "You can play when the check is done.");
            Assert.IsFalse(hand.Button("Play").Enabled);
        });
    }

    [TestMethod]
    [DataRow("European version")]
    [DataRow("Japanese version")]
    public void OldPortForOneDiscIsUpdatedForAnother(string version)
    {
        File.WriteAllBytes(DiscPath, ImageOf(version));
        server.Publish(new TinyPort("0.1.0"));
        InWindow(async hand =>
        {
            await hand.Sees($"This is the {version}, and the copy is complete.", "The port runs the American version so far, but not this one.");
            hand.Press("Get Example (1 MB)");
            await hand.Sees("To play, choose a complete American version.");
            Assert.IsFalse(hand.Button("Play").Enabled);
        }, DiscPath);

        server.Publish(TinyPort.ForAllDiscs("0.2.0"));
        InWindow(async hand =>
        {
            await hand.Sees("Version 0.1.0 of the port cannot run it yet, but the new version 0.2.0 can.", "To play this disc, get the new version.",
                "Version 0.1.0 is on this PC. Your saves and settings stay as they are.");
            hand.Press("Get version 0.2.0 (1 MB)");
            await hand.Sees("Ready to play.", "The port runs this version.");
            hand.Press("Play");
            StringAssert.Contains((await Started())[0], @"\0.2.0\");
            // The way back is only there for a disc that the old port runs.
            End(3);
            await hand.Sees("The game has stopped by itself. Press Play again: it may offer to go on from there.");
            hand.DoesNotSee("Back to 0.1.0");
            string american = Path.Combine(home, "America.iso");
            File.WriteAllBytes(american, TinyDisc.American);
            hand.Drop(american);
            await hand.Sees("This was the first time with version 0.2.0.", "Back to 0.1.0");
            hand.Drop(DiscPath);
            await hand.Sees($"This is the {version}, and the copy is complete.", "Version 0.2.0 of 23 December 2026, a test version.");
            hand.DoesNotSee("Back to 0.1.0");
        });
    }

    [TestMethod]
    public void WhoIsNotAskingCanLookForAPortThatRunsTheDisc()
    {
        server.Publish(new TinyPort("0.1.0"));
        InWindow(async hand =>
        {
            await hand.Sees("Version 0.1.0 of 23 December 2026, a test version.");
            hand.Press("Get Example (1 MB)");
            await hand.Sees("Ready to play.");
        }, DiscPath);
        new Settings(Path.Combine(home, "launcher.json")).SetAsks(TinyDisc.Game, false);
        server.Publish(TinyPort.ForAllDiscs("0.2.0"));
        var other = Path.Combine(home, "Europe.iso");
        File.WriteAllBytes(other, TinyDisc.European);
        InWindow(async hand =>
        {
            await hand.Sees("Version 0.1.0 of the port cannot run it. Perhaps a newer one can.", "To play, choose a complete American version.");
            hand.Press("Look for a newer one");
            await hand.Sees("Version 0.1.0 of the port cannot run it yet, but the new version 0.2.0 can.", "Get version 0.2.0 (1 MB)");
            // With the American disc the old one is good enough, and the new one is only an offer.
            hand.Drop(DiscPath);
            await hand.Sees("Ready to play.", "There is a newer version: 0.2.0, a test version.", "Get it (1 MB)");
            Assert.IsTrue(hand.Button("Play").Enabled);
        }, other);
    }

    [TestMethod]
    public void GameFixesAreThoseOfTheInstalledPort()
    {
        server.Publish(new TinyPort("0.1.0"));
        InWindow(async hand =>
        {
            await hand.Sees("Version 0.1.0 of 23 December 2026, a test version.");
            hand.Press("Get Example (1 MB)");
            await hand.Sees("Ready to play.");
            // As if a newer version had been there before: the port on this PC counts.
            Directory.CreateDirectory(Player);
            File.WriteAllText(Path.Combine(Player, TinyPort.SettingsName), TinyPort.MoreSettings);
            hand.Follow("Settings");
            hand.DoesNotSee("Game fixes");
            hand.DoesNotSee("jacket");
            hand.DoesNotSee("Regional content…");
        }, DiscPath);
    }

    [TestMethod]
    [DataRow("American version")]
    [DataRow("European version")]
    [DataRow("Japanese version")]
    public void GameFixesAreThereWithEveryDisc(string version)
    {
        File.WriteAllBytes(DiscPath, ImageOf(version));
        server.Publish(TinyPort.ForAllDiscs("0.2.0"));
        InWindow(async hand =>
        {
            await hand.Sees("Version 0.2.0 of 23 December 2026, a test version.");
            hand.Press("Get Example (1 MB)");
            await hand.Sees("Ready to play.");
            hand.Follow("Settings");
            await hand.Sees("Game fixes", "Keeps his knees and undershirt from poking through in most poses. No change on the Japanese disc.");
            var jacket = hand.All<CheckBox>().Single(c => c.Text == "Kei’s &jacket fix");
            Assert.IsTrue(jacket.UseMnemonic);
            var note = hand.All<Label>().Single(c => c.Text.StartsWith("Keeps his knees", StringComparison.Ordinal));
            var page = hand.All<ScrollableControl>().First(c => c.AutoScroll && c.Contains(jacket));
            page.ScrollControlIntoView(note);
            Assert.IsFalse(page.HorizontalScroll.Visible);
            hand.Capture("OPEN_APE_PICTURES", $"Jacket-{version}");
            var settings = new PortSettings(Path.Combine(Player, TinyPort.SettingsName), null);
            foreach (var (text, section, name) in new[]
            {
                ("Steady the camera on stage entry", "game", "steady_intro"), ("Shorten pauses in the Space Station", "game", "quick_station"),
                ("Shorten waits in hub and seaside (trial)", "game", "quick_transitions"), ("Kei’s jacket fix", "picture", "kei_jacket"),
            })
            {
                hand.Tick(text);
                Assert.AreEqual("yes", settings.Get(section, name));
            }
            hand.Press("Back");
            hand.Follow("Settings");
            hand.Tick("Kei’s jacket fix");
            Assert.AreEqual("no", settings.Get("picture", "kei_jacket"));
            Assert.AreEqual("yes", settings.Get("game", "steady_intro"));

            // The port takes the value without a note that somebody has written behind it.
            settings.Set("game", "steady_intro", "no ; it was better so");
            settings.Set("game", "quick_station", "on # since yesterday");
            hand.Press("Back");
            hand.Follow("Settings");
            bool IsTicked(string text) => hand.All<CheckBox>().Single(b => b.Text.Replace("&", "") == text).Checked;
            Assert.AreEqual((false, true), (IsTicked("Steady the camera on stage entry"), IsTicked("Shorten pauses in the Space Station")));
        }, DiscPath);
    }

    [TestMethod]
    public void AmericanGameTakesContentFromOtherDiscs()
    {
        server.Publish(TinyPort.ForAllDiscs("0.2.0"));
        InWindow(async hand =>
        {
            await hand.Sees("Version 0.2.0 of 23 December 2026, a test version.");
            hand.Press("Get Example (1 MB)");
            await hand.Sees("Ready to play.");
            hand.Follow("Settings");
            hand.Press("Regional content…");
            await hand.Sees("Changes apply the next time you play.");
            var file = Path.Combine(Player, TinyPort.SettingsName);
            hand.Choose("Monkey in the secret room", "Ape Ratchet (European disc)");
            await hand.Sees("This comes from the European disc. Choose your image of it first.");
            Assert.IsFalse(File.Exists(file));
            Assert.AreEqual("SAL-3000 (American)", hand.Chosen("Monkey in the secret room"));

            string iso = Path.Combine(home, "Europe #1.iso");
            File.WriteAllBytes(iso, TinyDisc.European);
            var page = hand.Card.SettingsPage.Regional;
            var reading = page.TakeDiscAsync(RegionalContent.European, iso);
            Assert.IsFalse(File.Exists(file), "The page must yield to input during the disc read.");
            await reading;
            await hand.Sees(iso, "The European disc can be used now. Choose below what the game takes from it.");
            await page.TakeDiscAsync(RegionalContent.European, DiscPath);
            await hand.Sees(iso, "This is the American version. Choose a complete image of the European version. Nothing was changed.");
            hand.Drop(DiscPath);
            await hand.Sees(iso, "This is the American version. Choose a complete image of the European or the Japanese version. Nothing was changed.");
            var settings = new PortSettings(file, null);
            Assert.AreEqual(iso, settings.Get("game", "pal_disc"));
            hand.Choose("Monkey in the secret room", "Ape Ratchet (European disc)");
            hand.Choose("Phone calls and conversations", "French (European disc)");
            hand.Choose("Voices of the characters", "British English (European disc)");
            hand.Choose("Names and notes of the monkeys", "German (European disc)");
            await hand.Sees("Saved. Changes apply the next time you play.");
            hand.Tick("Japanese costumes for four monkeys: numbers 16, 37, 43 and 307 (Japanese disc)");
            await hand.Sees("This comes from the Japanese disc. Choose your image of it first.");
            string Now(string key) => settings.Get("game", key)!;
            Assert.AreEqual("no uk fr uk de", $"{Now("jp_costumes")} {Now("ratchet")} {Now("dialogue")} {Now("voices")} {Now("monkey_text")}");

            // The European disc has another film in the place of tape 30.
            Assert.IsFalse(hand.All<ComboBox>().Single(b => b.AccessibleName == "Tape 30 in the Home Theater").Items.Cast<object>().Any(i => i.ToString()!.Contains("European")));

            string japan = Path.Combine(home, "Japan.iso");
            File.WriteAllBytes(japan, TinyDisc.Japanese);
            hand.Drop(japan);  // belongs to this page while it is open, and not to the card
            await hand.Sees(iso, japan, "The Japanese disc can be used now. Choose below what the game takes from it.");
            hand.Choose("Tape 30 in the Home Theater", "Ratchet & Clank 4 (Japanese disc)");
            hand.Tick("Japanese costumes for four monkeys: numbers 16, 37, 43 and 307 (Japanese disc)");
            Assert.AreEqual("yes jp", $"{Now("jp_costumes")} {Now("tape30")}");

            hand.Press("Back");
            hand.Press("Regional content…");
            Assert.AreEqual("French (European disc)", hand.Chosen("Phone calls and conversations"));
            hand.Press("Use only the American disc");
            await hand.Sees("Voices, texts and all other choices here come from the American disc again. Your other images stay in the list.");
            Assert.AreEqual("no us us us us us", $"{Now("jp_costumes")} {Now("ratchet")} {Now("dialogue")} {Now("voices")} {Now("monkey_text")} {Now("tape30")}");
            Assert.AreEqual((iso, japan), (Now("pal_disc"), Now("jp_disc")));
            hand.Press("Back");
            hand.Press("Back");
            await hand.Sees("This is the American version, and the copy is complete.", "Ready to play.");
        }, DiscPath);
    }

    [TestMethod]
    [DataRow("European version", "The European version has its own languages and content, so nothing has to be set here. You choose the language in the game's own menu.")]
    [DataRow("Japanese version", "The Japanese version has its own content, all of it in Japanese, so nothing has to be set here.")]
    public void OtherVersionsHaveTheirOwnContent(string version, string sentence)
    {
        File.WriteAllBytes(DiscPath, ImageOf(version));
        server.Publish(TinyPort.ForAllDiscs("0.2.0"));
        Directory.CreateDirectory(Player);
        // Choices for the American disc, whose second image is gone. They do not matter here, and they stay.
        string own = "[game]\npal_disc = X:\\gone.iso\nvoices = fr\n", file = Path.Combine(Player, TinyPort.SettingsName);
        File.WriteAllText(file, own);
        InWindow(async hand =>
        {
            await hand.Sees("Version 0.2.0 of 23 December 2026, a test version.");
            hand.Press("Get Example (1 MB)");
            await hand.Sees("Ready to play.");
            hand.Follow("Settings");
            hand.Press("Regional content…");
            await hand.Sees(sentence);
            Assert.IsEmpty(hand.All<ComboBox>());
            hand.DoesNotSee("Changes apply the next time you play.");
            hand.Press("Back");
            hand.Press("Back");
            await Task.Delay(200);
            hand.Press("Play");
            CollectionAssert.Contains(await Started(), file);
            End(0);
            await hand.Sees("Ready to play.");
        }, DiscPath);
        Assert.AreEqual(own, File.ReadAllText(file));
    }

    [TestMethod]
    [DataRow("0.1.3", false)]
    [DataRow("0.1.4", true)]
    public void SecondDiscThatIsGoneIsNamedBeforeTheStart(string version, bool supportsOverride)
    {
        server.Publish(TinyPort.ForAllDiscs(version));
        string iso = Path.Combine(home, "Europe.iso"), file = Path.Combine(Player, TinyPort.SettingsName), once = Path.Combine(Player, "example-port (this time).ini");
        File.WriteAllBytes(iso, TinyDisc.European);
        Directory.CreateDirectory(Player);
        string own = "; my own\n[game]\npal_disc = ..\\Europe.iso\nvoices = fr\n\n[sound]\nvolume = 11\n";  // from the folder of the settings
        File.WriteAllText(file, own);
        InWindow(async hand =>
        {
            await hand.Sees($"Version {version} of 23 December 2026, a test version.");
            hand.Press("Get Example (1 MB)");
            await hand.Sees("Ready to play.");
            await Task.Delay(200);
            hand.Press("Play");
            CollectionAssert.Contains(await Started(), file);
            End(0);
            await hand.Sees("Ready to play.");

            // It goes while the launcher is open: nothing is started that cannot run.
            File.Move(iso, iso + ".away");
            hand.Press("Play");
            const string gone = "The image of your European disc cannot be found. You can play without it this time, or choose it again.";
            await hand.Sees(gone, "Play with American content");
            Assert.IsFalse(File.Exists(Path.Combine(Player, "started.txt")));

            // The same after a stop: the game cannot go on from there without the image.
            File.Move(iso + ".away", iso);
            hand.Press("Choose again");
            hand.Press("Back");
            await hand.Sees("Ready to play.", "Play");
            hand.Press("Play");
            await Started();
            File.Move(iso, iso + ".away");
            End(3);
            await hand.Sees("The game has stopped by itself. Press Play again: it may offer to go on from there.");
            hand.Card.LookForGame();  // as when the player comes back to the window
            await hand.Sees("The game has stopped by itself. The image of your European disc cannot be found. Choose it again to go on from there, or play without it from your last save.",
                "Play with American content", "Choose again");
            hand.Press("Play with American content");
            var arguments = await Started();
            var used = arguments[Array.IndexOf(arguments, "--settings") + 1];
            new PortSettings(used, null).Set("sound", "volume", "44");
            End(0);
            await hand.Sees(gone, "Play with American content");
            hand.DoesNotSee("Ready to play.");
            hand.Press("Play with American content");
            var again = await Started();
            string? temporary = File.Exists(once) ? File.ReadAllText(once) : null;
            End(0);
            await hand.Sees(gone);
            if (supportsOverride)
            {
                own = own.Replace("volume = 11", "volume = 44");
                Assert.AreEqual(own, File.ReadAllText(file));
                Assert.AreEqual(file, used);
                CollectionAssert.AreEqual(new[] { "--regional", "off" }, again[^2..]);
                Assert.IsNull(temporary);
            }
            else
            {
                CollectionAssert.Contains(again, once);
                Assert.AreEqual(own.Replace("voices = fr", "voices = us"), temporary);
            }
            Assert.AreEqual(own, File.ReadAllText(file));
            for (int tries = 0; File.Exists(once) && tries < 100; tries++) await Task.Delay(20);
            Assert.IsFalse(File.Exists(once));

            // The button beside it leads to the page where it can be chosen again.
            hand.Press("Choose again");
            await hand.Sees("The image of your European disc cannot be found.");
            await hand.Card.SettingsPage.Regional.TakeDiscAsync(RegionalContent.European, iso + ".away");
            hand.Press("Back");
            await hand.Sees("Ready to play.", "Play");
            File.WriteAllBytes(iso + ".away", [1, 2, 3]);
            hand.Card.LookForGame();  // as when the player comes back to the window
            await hand.Sees("The image of your European disc is not complete any more. You can play without it this time, or choose it again.");
        }, DiscPath);
    }

    [TestMethod]
    public void NobodyWaitsForADriveThatDoesNotAnswer()
    {
        server.Publish(TinyPort.ForAllDiscs("0.2.0"));
        Directory.CreateDirectory(Player);
        File.WriteAllText(Path.Combine(Player, TinyPort.SettingsName), "[game]\njp_disc = Japan.iso\nvoices = jp\n");
        var drive = new TaskCompletionSource<LostDisc?>(TaskCreationOptions.RunContinuationsAsynchronously);
        InWindow(async hand =>
        {
            hand.Card.Port.LookForDisc = (_, _) => drive.Task;
            await hand.Sees("Version 0.2.0 of 23 December 2026, a test version.");
            hand.Press("Get Example (1 MB)");
            await hand.Sees("Settings", "What has been tested");  // the port is there
            var time = System.Diagnostics.Stopwatch.StartNew();
            hand.Follow("Settings");
            hand.Press("Regional content…");
            Assert.AreEqual("Japanese (Japanese disc)", hand.Chosen("Voices of the characters"));
            hand.Choose("Voices of the characters", "American English");
            hand.Choose("Voices of the characters", "Japanese (Japanese disc)");
            hand.Press("Back");
            hand.Press("Back");
            Assert.IsTrue(time.Elapsed < TimeSpan.FromSeconds(5), $"{time.Elapsed}");
            drive.SetResult(null);
        }, DiscPath);
    }

    [TestMethod]
    public void SettingsPagesChangeTheFileOfThePlayer()
    {
        server.Publish(new TinyPort("0.1.0"));
        var file = Path.Combine(Player, TinyPort.SettingsName);
        string Changed(params (string From, string To)[] changes) => changes.Aggregate(TinyPort.UsualSettings.ReplaceLineEndings("\n"), (text, c) => text.Replace(c.From, c.To));
        InWindow(async hand =>
        {
            await hand.Sees("Version 0.1.0 of 23 December 2026, a test version.");
            hand.Press("Get Example (1 MB)");
            await hand.Sees("Ready to play.");

            hand.Follow("Settings");
            await hand.Sees("Changes apply the next time you play.");
            Assert.IsFalse(File.Exists(file), "looking changes nothing");
            hand.Tick("Full screen");
            Assert.AreEqual(Changed(("full_screen = no", "full_screen = yes")), File.ReadAllText(file));
            hand.Choose("Window size", "640 × 480");
            hand.Choose("Detail", "2 times as fine");
            hand.Slide("Volume", 30);
            hand.Tick("No sound");
            hand.Tick("Controller also works in the background");
            hand.Tick("Full screen");

            hand.Press("Change the keys…");
            await hand.Sees("Keys");
            hand.Press("K");
            await hand.Sees("Press the key for Cross. Esc leaves it as it is, Delete takes it away.");
            hand.Type(Keys.L);
            await hand.Sees("Cross is L now. Circle has none any more.");
            hand.Press("C");
            hand.Type(Keys.Delete);
            await hand.Sees("L3 has no key now.");
            hand.Press("E, Space");
            hand.Type(Keys.LWin);
            await hand.Sees("The port does not know this key. Press another one, or Esc.");
            hand.Type(Keys.Escape);
            hand.Type(Keys.Escape);
            await hand.Sees("Changes apply the next time you play.");
            hand.Type(Keys.Escape);
            await hand.Sees("Ready to play.");
        }, DiscPath);
        Assert.AreEqual(Changed(("volume = 80", "volume = 30"), ("mute = no", "mute = yes"), ("width = 960", "width = 640"), ("height = 720", "height = 480"), ("scale = auto", "scale = 2"),
            ("in_background = no", "in_background = yes"), ("cross = K", "cross = L"), ("circle = L", "circle = "), ("l3 = C", "l3 = ")), File.ReadAllText(file));
    }

    [TestMethod]
    public void DisabledCardsHaveNoFolderToOpen()
    {
        server.Publish(new TinyPort("0.1.4"));
        InWindow(async hand =>
        {
            ((MainWindow)hand.Window).Launch = (_, _) => Assert.Fail("No folder should open.");
            await hand.Sees("Version 0.1.4 of 23 December 2026, a test version.");
            hand.Press("Get Example (1 MB)");
            await hand.Sees("Ready to play.");
            hand.Follow("Settings");
            var open = hand.All<Button>().Single(b => b.AccessibleName == "Open the folder of the saves");
            Assert.IsTrue(open.Enabled);
            hand.Card.Port.PlayerSettings.Set("game", "cards", "");
            open.PerformClick();  // the setting changed after the page opened
            hand.Card.SettingsPage.LookAgain();
            Assert.IsFalse(open.Enabled);
            Assert.IsTrue(hand.All<Button>().Single(b => b.AccessibleName == "Open the folder of the logs").Enabled);
            Assert.IsFalse(Directory.Exists(Path.Combine(Player, "cards")));
        }, DiscPath);
    }

    [TestMethod]
    public void FoldersThatSomebodyAlreadyHas()
    {
        server.Publish(new TinyPort("0.1.0"));
        string Save(params string[] folder)
        {
            var place = Path.Combine([home, .. folder, "card1", "BASCUS"]);
            Directory.CreateDirectory(place);
            File.WriteAllText(Path.Combine(place, "save"), string.Join(' ', folder));
            return Path.Combine([home, .. folder]);
        }
        string cards = Save("only cards"), whole = Path.GetDirectoryName(Save("whole", "cards"))!, player = Path.GetDirectoryName(Save("player", "cards"))!, empty = Path.Combine(home, "empty");
        File.WriteAllText(Path.Combine(player, TinyPort.SettingsName), "[sound]\nvolume = 11\n");
        Directory.CreateDirectory(empty);
        InWindow(async hand =>
        {
            await hand.Sees("Version 0.1.0 of 23 December 2026, a test version.");
            hand.Press("Get Example (1 MB)");
            await hand.Sees("Ready to play.");
            hand.Follow("Settings");
            await hand.Sees(Path.Combine(Player, "cards"));
            var page = hand.Card.SettingsPage;

            page.TakeFolder(cards);
            await hand.Sees("The saves in this folder are used from now on.", cards);
            page.TakeFolder(Path.Combine(whole, "cards", "card1"));  // one step too far
            await hand.Sees(Path.Combine(whole, "cards"));
            page.TakeFolder(cards);
            await hand.Sees(cards);
            page.TakeFolder(whole);
            await hand.Sees(Path.Combine(whole, "cards"));

            // An empty folder gets copies, and the old saves stay.
            page.TakeFolder(empty);
            await hand.Sees("Your saves were copied here. The old ones stay where they were.");
            await hand.Sees(Path.Combine(empty, "cards"));
            Assert.AreEqual("whole cards", File.ReadAllText(Path.Combine(empty, "cards", "card1", "BASCUS", "save")));
            Assert.IsTrue(File.Exists(Path.Combine(whole, "cards", "card1", "BASCUS", "save")));

            page.TakeFolder(player);
            await hand.Sees("The settings, saves and logs in this folder are used from now on.");
            await hand.Sees(Path.Combine(player, "logs"));
            Assert.AreEqual(11, hand.All<TrackBar>().Single().Value);
            hand.Type(Keys.Escape);
            hand.Press("Play");
            CollectionAssert.Contains(await Started(player), Path.Combine(player, TinyPort.SettingsName));
            File.WriteAllText(Path.Combine(player, "end"), "0");
            await hand.Sees("Ready to play.");
        }, DiscPath);
        Assert.AreEqual("[sound]\nvolume = 11\n", File.ReadAllText(Path.Combine(player, TinyPort.SettingsName)));
    }

    [TestMethod]
    public void NewerLauncherIsNamed()
    {
        var own = PortVersion.From(typeof(MainWindow).Assembly.GetName().Version!.ToString(3))!;
        server.Launcher = $"{own}";
        InWindow(async hand => { await hand.Sees($"Version {own}"); await Task.Delay(500); hand.DoesNotSee(" is out"); });
        server.Launcher = $"{own.Major}.{own.Minor + 1}.0";
        InWindow(async hand => await hand.Sees($"Version {own}", $"Open-Ape {server.Launcher} is out"));
    }

    [TestMethod]
    public void VersionThatRunsIsNotReplaced()
    {
        var port = new TinyPort("0.1.0");
        var archive = Path.Combine(home, port.ArchiveName);
        File.WriteAllBytes(archive, port.Archive);
        InWindow(async hand =>
        {
            hand.Card.Install(archive);
            await hand.Sees("Ready to play.");
            hand.Press("Play");
            await Started();
            hand.Card.Install(archive);
            await hand.Sees("Version 0.1.0 is running. Close the game, then try again.");
            Assert.IsFalse(hand.Button("Is running").Enabled);
            End(0);
            await hand.Sees("Play");
        }, DiscPath);
    }

    [TestMethod]
    public void WhatWasTestedIsShown()
    {
        server.Publish(new TinyPort("0.1.0"));
        InWindow(async hand =>
        {
            await hand.Sees("Version 0.1.0 of 23 December 2026, a test version.");
            hand.Press("Get Example (1 MB)");
            await hand.Sees("To play, choose a complete American version.");
            hand.All<TextLink>().Single(l => l.Text == "&What has been tested").Focus();
            hand.Follow("What has been tested");
            await hand.Sees("Tried by a person: the first stage.\r\nNot tried yet: everything else.\r\n");
            await hand.Sees("The source of this version");
            hand.Press("Back");
            await hand.Sees("To play, choose a complete American version.");
            Assert.AreEqual("&What has been tested", hand.Focused?.Text, "back where the player was");
        });
    }

    [TestMethod]
    public void EverythingHasANameAndCanBeReached()
    {
        File.WriteAllBytes(Path.Combine(home, "Europe.iso"), TinyDisc.European);
        server.Publish(TinyPort.ForAllDiscs("0.2.0"));
        InWindow(async hand =>
        {
            await hand.Sees("Version 0.2.0 of 23 December 2026, a test version.");
            hand.Press("Get Example (1 MB)");
            await hand.Sees("Ready to play.");
            Check(hand);
            hand.Follow("Settings");
            Check(hand);
            hand.Press("Regional content…");
            Check(hand);
            hand.Type(Keys.Escape);
            hand.Press("Change the keys…");
            Check(hand);
            hand.Type(Keys.Escape);
            hand.Type(Keys.Escape);
            hand.Follow("What has been tested");
            Check(hand);
            hand.Type(Keys.Escape);

            // Everything that the card can have at the same time: a second disc that is needed.
            new PortSettings(Path.Combine(Player, TinyPort.SettingsName), null).Set("game", "voices", "jp");
            hand.Card.LookForGame();
            await hand.Sees("Choose again");
            Check(hand);
            hand.Drop(Path.Combine(home, "Europe.iso"));
            await hand.Sees("This is the European version, and the copy is complete.", "Ready to play.");
            hand.Follow("Settings");
            hand.Press("Regional content…");
            Check(hand);
        }, DiscPath);

        static void Check(Hand hand)
        {
            // Everything that the Tab key can reach, once around.
            var reached = new List<Control>();
            while (hand.Focused is Control now && !reached.Contains(now) && reached.Count < 100)
            {
                reached.Add(now);
                hand.Window.SelectNextControl(now, forward: true, tabStopOnly: true, nested: true, wrap: true);
            }
            foreach (var control in hand.All<Control>().Where(c => c is ButtonBase or ListControl or TrackBar or TextBoxBase or LinkLabel && c.Enabled))
            {
                CollectionAssert.Contains(reached, control, $"{control.GetType().Name} {control.Text}");
                Assert.IsFalse(string.IsNullOrWhiteSpace(control.AccessibilityObject.Name), $"{control.GetType().Name} {control.Text} has no name");
            }
            // No access key twice on a page.
            var keys = hand.All<Control>().Where(c => c is ButtonBase and not KeyButton or Label { UseMnemonic: true } or TextLink).Select(c => c.Text)
                .Where(t => t.Contains('&')).Select(t => char.ToLowerInvariant(t[t.IndexOf('&') + 1])).ToList();
            CollectionAssert.AllItemsAreUnique(keys, string.Join(" ", keys));
        }
    }
}
