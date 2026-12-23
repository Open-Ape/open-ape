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
            await hand.Sees("The game reads this when it starts.");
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
            await hand.Sees("The game reads this when it starts.");
            hand.Type(Keys.Escape);
            await hand.Sees("Ready to play.");
        }, DiscPath);
        Assert.AreEqual(Changed(("volume = 80", "volume = 30"), ("mute = no", "mute = yes"), ("width = 960", "width = 640"), ("height = 720", "height = 480"), ("scale = auto", "scale = 2"),
            ("in_background = no", "in_background = yes"), ("cross = K", "cross = L"), ("circle = L", "circle = "), ("l3 = C", "l3 = ")), File.ReadAllText(file));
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
        server.Publish(new TinyPort("0.1.0"));
        InWindow(async hand =>
        {
            await hand.Sees("Version 0.1.0 of 23 December 2026, a test version.");
            hand.Press("Get Example (1 MB)");
            await hand.Sees("Ready to play.");
            Check(hand);
            hand.Follow("Settings");
            Check(hand);
            hand.Press("Change the keys…");
            Check(hand);
            hand.Type(Keys.Escape);
            hand.Type(Keys.Escape);
            hand.Follow("What has been tested");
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
            var keys = hand.All<Control>().Where(c => c is ButtonBase and not KeyButton or Label { UseMnemonic: true }).Select(c => c.Text)
                .Where(t => t.Contains('&')).Select(t => char.ToLowerInvariant(t[t.IndexOf('&') + 1])).ToList();
            CollectionAssert.AllItemsAreUnique(keys);
        }
    }
}
