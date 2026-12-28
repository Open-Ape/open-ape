using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace OpenApe.Tests;

public sealed partial class ComfortTests
{
    [TestMethod]
    public void OlderVersionIsNotAskedAndKeepsItsPage()
    {
        Install(hasMenu: false);
        InSettings(async hand =>
        {
            await hand.Sees("Change the keys…", "Full screen", "Window size", "Detail", "Controller also works in the background");
            Assert.IsFalse(hand.All<Button>().Any(b => b.Text.Contains("icture…") || b.Text.Contains("ontrols…")));
            hand.Press("Change the keys…");
            await hand.Sees("Keys", "Usual keys");
            hand.Type(Keys.Escape);
            await Task.Delay(300);
            Assert.IsFalse(File.Exists(Path.Combine(Installed, "asked")), "An old version would open a window with an error.");
            Assert.IsFalse(File.Exists(FilePath));
        });
    }

    [TestMethod]
    public void UselessAnswerBringsTheOldPageBack()
    {
        Install("""{"settings":[null],"keys":[],"buttons":[]}""");
        InSettings(async hand =>
        {
            await hand.Sees("The port did not list its settings, so here are only the most important ones.", "Change the keys…", "Full screen", "Window size");
            Assert.IsFalse(hand.All<Button>().Any(b => b.Text.Contains("icture…") || b.Text.Contains("ontrols…")));
            hand.Press("Change the keys…");
            await hand.Sees("Keys");
            Assert.IsFalse(File.Exists(FilePath));
        });
    }

    [TestMethod]
    public void ClickWaitsForASlowAnswer()
    {
        Install();
        Is("slow", "1500");
        InSettings(async hand =>
        {
            await hand.Sees("Picture…", "Controls…");
            Assert.AreEqual("Picture…", hand.Focused!.Text.Replace("&", ""), "The first thing on the page has the focus.");
            hand.DoesNotSee("Full screen");
            hand.Press("Controls…");
            hand.Press("Controls…");
            await hand.Sees("One moment, the port is listing its settings…");
            await hand.Sees("Controls", "Layout for");
            hand.Type(Keys.Escape);
            await hand.Sees("Controls…", "Changes apply the next time you play.");
            // Whoever goes back while the port thinks is not pulled into a page later.
            hand.Type(Keys.Escape);
            await hand.Sees("Settings");
            hand.Follow("Settings");
            hand.Press("Picture…");
            hand.Type(Keys.Escape);
            await Task.Delay(2000);
            await hand.Sees("Settings");
            Assert.IsFalse(hand.All<TabControl>().Any());
        });
    }

    [TestMethod]
    public async Task OnlyACompleteAnswerCounts()
    {
        Install();
        async Task<SettingList?> Ask(string json)
        {
            Is("settings.json", json);
            return await SettingList.AskAsync(Program, CancellationToken.None);
        }
        Assert.IsNotNull(await Ask(List()));
        string WithLabels(string labels) => List(t => t.Replace("\"name\":\"scale\"", $"\"name\":\"scale\",\"choice_labels\":{labels}"));
        var labelled = await Ask(WithLabels("[\"Automatic\",\"Once\",\"Three times\"]"));
        Assert.AreEqual("Three times", labelled?.Find("picture", "scale")?.ChoiceLabels?[2]);
        Assert.IsNull(await Ask(WithLabels("[\"Too short\"]")));
        Assert.IsNull(await Ask(WithLabels("[\"Automatic\",null,\"Three times\"]")));
        Assert.IsNotNull(await Ask(List() + "\r\n"));
        foreach (var wrong in new[]
        {
            "", "Unknown option --settings-list", "[]", "null", "{}", List()[..^2], List() + "\n" + List(), List() + "\nand more",
            List(t => t.Replace("\"Detail level\"", "null")), List(t => t.Replace("Detail level", new string('A', 81))), List(t => t.Replace("Detail level", "Detail\\nlevel")),
            List(t => t.Replace("Draw finer edges.", new string('a', 401))), List(t => t.Replace("\"max\":180", "\"max\":80")),
            List(t => t.Replace("\"default\":\"90\"", "\"default\":\"bright\"")), List(t => t.Replace("\"name\":\"contrast\"", "\"name\":\"brightness\"")),
            List(t => t.Replace("\"name\":\"contrast\"", "\"name\":\"con = trast\"")), List(t => t.Replace("\"soft\"", "\"so;ft\"")),
            List(t => t.Replace("\"gl\"", "\"g l\"")), new string(' ', 300_000) + List(),
            List(t => t.Replace("\"Choose the width.\",\"kind\":\"number\"", "\"Choose the width.\",\"kind\":\"text\"")),
            List(t => t.Replace("\"How far to pull a trigger.\",\"kind\":\"number\"", "\"How far to pull a trigger.\",\"kind\":\"text\"")),
        })
            Assert.IsNull(await Ask(wrong), wrong[..Math.Min(100, wrong.Length)]);
        Is("fails");
        Assert.IsNull(await Ask(List()), "A program that ends with an error has not answered.");
        Assert.IsNull(await SettingList.AskAsync(Path.Combine(Installed, "not there.exe"), CancellationToken.None));
    }

    Process[] Asked => [.. Process.GetProcessesByName(TinyPort.Name).Where(p => { try { return p.MainModule!.FileName == Program; } catch (Exception) { return false; } })];

    [TestMethod]
    public async Task PortThatNeverAnswersOrIsKilledIsNotWaitedFor()
    {
        Install();
        Is("slow", "60000");
        var longest = PortAnswers.Longest;
        try
        {
            PortAnswers.Longest = TimeSpan.FromSeconds(1);
            var time = Stopwatch.StartNew();
            Assert.IsNull(await SettingList.AskAsync(Program, CancellationToken.None));
            Assert.IsLessThan(TimeSpan.FromSeconds(5), time.Elapsed);
            Assert.IsEmpty(Asked, "It still runs.");
        }
        finally { PortAnswers.Longest = longest; }
        var answer = SettingList.AskAsync(Program, CancellationToken.None);
        await Until(() => Asked.Length == 1);
        Asked[0].Kill();
        Assert.IsNull(await answer.WaitAsync(TimeSpan.FromSeconds(5)));
        using var stop = new CancellationTokenSource();
        answer = SettingList.AskAsync(Program, stop.Token);
        await Until(() => Asked.Length == 1);
        stop.Cancel();
        Assert.IsNull(await answer.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.IsEmpty(Asked);
    }

    [TestMethod]
    public void QuestionIsNeverTakenForARunningGame()
    {
        Install();
        var port = new Port(TinyDisc.Game, new GitHub(server.Address), new Places(home, home), new Settings(Path.Combine(home, "launcher.json")));
        var asking = Task.Run(async () => { for (int i = 0; i < 25; i++) Assert.IsNotNull(await SettingList.AskAsync(Program, CancellationToken.None)); });
        while (!asking.IsCompleted) Assert.IsNull(port.FindRunning());
        asking.GetAwaiter().GetResult();
    }

    // Another window of the launcher is a program of its own. What it asks the port must not look like a game here: Play would be off, and with its end
    // the version before would go, although the new one has never run.
    [TestMethod]
    public void QuestionOfAnotherWindowIsNoGame()
    {
        Install(version: "0.2.0");
        Install();
        using var other = Process.Start(new ProcessStartInfo(Program, ["--controllers", "json"])
        {
            WorkingDirectory = Installed, UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true,
        })!;
        InSettings(async hand =>
        {
            await hand.Sees("Controls…");
            hand.Type(Keys.Escape);
            await hand.Sees("Version 0.3.0 of 23 December 2026, a test version.");
            hand.DoesNotSee("running");
            // In the background this launcher must release its own controller reader, leaving the other one alone.
            ((MainWindow)hand.Window).Pads.InFront = () => false;
            await Until(() => Asked is [var only] && only.Id == other.Id);
            other.StandardInput.Close();
            await other.WaitForExitAsync();
            await Task.Delay(200);
        });
        Assert.AreEqual(0, other.ExitCode);
        Assert.IsTrue(Directory.Exists(Path.Combine(home, "ports", TinyPort.Name, "0.2.0")), "The new version has never run.");
    }

    // In its first moments Windows does not know which program a process is. A look at just that moment must not end the launcher.
    [TestMethod]
    public void GameCanBeLookedForWhileItStarts()
    {
        Install();
        var port = new Port(TinyDisc.Game, new GitHub(server.Address), new Places(home, home), new Settings(Path.Combine(home, "launcher.json")));
        bool IsFound()
        {
            using var game = port.FindRunning()?.Process;
            return game is not null;
        }
        void StartAndEnd(Action meanwhile)
        {
            using var game = Process.Start(new ProcessStartInfo(Program, ["--settings", FilePath]) { WorkingDirectory = Installed, CreateNoWindow = true })!;
            try { meanwhile(); }
            finally
            {
                game.Kill();
                game.WaitForExit();
            }
        }
        var starting = Task.Run(() => { for (int i = 0; i < 60; i++) StartAndEnd(() => Thread.Sleep(15)); });
        while (!starting.IsCompleted) IsFound();
        starting.GetAwaiter().GetResult();
        StartAndEnd(() => Assert.IsTrue(SpinWait.SpinUntil(IsFound, TimeSpan.FromSeconds(8)), "One that stays is not found."));
    }

    [TestMethod]
    public void NothingIsLeftOfAPortThatDoesNotEnd()
    {
        Install();
        Is("stubborn");
        Report(Pad("dualsense:1"));
        InSettings(async hand =>
        {
            await Open(hand, "Controls", "Players and sticks");
            await hand.Sees("DualSense (USB)");
            Assert.HasCount(1, Asked);
            var input = ((MainWindow)hand.Window).Pads;
            var time = Stopwatch.StartNew();
            input.InFront = () => false;
            input.Tick();
            Assert.IsLessThan(TimeSpan.FromMilliseconds(600), time.Elapsed, "The window waits for the program.");
            await Until(() => Asked.Length == 0);
            input.InFront = () => true;
            await Until(() => Asked.Length == 1);
        });
        // The window is closed on the open page, and the launcher ends.
        PortAnswers.WaitForEnd();
        Assert.IsEmpty(Asked);
    }

    [TestMethod]
    [DataRow("0.3.0", false, true, DisplayName = "The same one again, because a file is missing")]
    [DataRow("0.4.0", false, false, DisplayName = "A newer one, and the old one stays until that has run")]
    [DataRow("0.4.0", true, true, DisplayName = "A newer one, before the old one has ever run")]
    public void VersionCanGoWhileThePageAsksIt(string next, bool hasOlder, bool goes)
    {
        if (hasOlder) Install(version: "0.2.0");
        Install();
        Report(Pad("dualsense:1"));
        var archive = Path.Combine(home, "next.zip");
        // A replacement may know the controller question too. Only that new program can be used after installation.
        var files = new Dictionary<string, byte[]>();
        if (!goes)
        {
            files[TinyPort.SettingsName] = Encoding.UTF8.GetBytes(TinyPort.UsualSettings + "\n[menu]\nkey = F1\n");
            files["controllers.json"] = JsonSerializer.SerializeToUtf8Bytes(new { controllers = new[] { Pad("dualsense:1", connection: "bluetooth") } });
        }
        File.WriteAllBytes(archive, new TinyPort(next, more: files).Archive);
        InSettings(async hand =>
        {
            await Open(hand, "Controls", "Players and sticks");
            await hand.Sees("DualSense (USB)");
            using var reader = Asked.Single();
            await hand.Card.Port.InstallAsync(archive, new(), CancellationToken.None);
            Assert.IsTrue(reader.HasExited);
            Assert.IsEmpty(Asked);
            await hand.Sees(goes ? "The controllers cannot be shown at the moment. Open this page again to try once more." : "DualSense (Bluetooth)");
        });
    }

    // It would open a window with an error.
    [TestMethod]
    public void OlderVersionThatComesMeanwhileIsNotAsked()
    {
        Install();
        Report(Pad("dualsense:1"));
        var older = Path.Combine(home, "older.zip");
        File.WriteAllBytes(older, new TinyPort("0.2.0").Archive);
        InSettings(async hand =>
        {
            await hand.Sees("Controls…");
            await hand.Card.Port.InstallAsync(older, new(), CancellationToken.None);
            await Open(hand, "Controls", "Players and sticks");
            await hand.Sees("The controllers cannot be shown at the moment. Open this page again to try once more.");
            Assert.IsEmpty(Asked);
            Assert.IsFalse(File.Exists(Path.Combine(Path.GetDirectoryName(hand.Card.Port.Versions.Program)!, "closed")));
        });
    }

    [TestMethod]
    public void MaintenanceReleasesTheReaderAndThenItResumes()
    {
        Install();
        Report(Pad("dualsense:1"));
        InSettings(async hand =>
        {
            await Open(hand, "Controls", "Players and sticks");
            await hand.Sees("DualSense (USB)");
            using var first = Asked.Single();
            hand.Card.Port.CleanUp();
            Assert.IsTrue(first.HasExited);
            Report(Pad("dualsense:1", connection: "bluetooth"));
            await Until(() => hand.All<Label>().Any(label => label.Text == "DualSense (Bluetooth)"));
        });
    }

    [TestMethod]
    public void ReopeningControlsRetriesAfterAnInvalidReply()
    {
        Install();
        Send("bad reply");
        InSettings(async hand =>
        {
            await Open(hand, "Controls", "Players and sticks");
            await hand.Sees("The controllers cannot be shown at the moment. Open this page again to try once more.");
            hand.Press("Back");
            Report(Pad("dualsense:1"));
            await Open(hand, "Controls", "Players and sticks");
            await Until(() => hand.All<Label>().Any(label => label.Text == "DualSense (USB)"));
        });
    }

    [TestMethod]
    public void FailedFeedStillOffersEveryButtonFromTheList()
    {
        Install();
        Own("[controllers]\nplayer1 = dualsense:1\n");
        Send("""{"controllers":[{"id":"broken"}]}""");
        InSettings(async hand =>
        {
            await Open(hand, "Controls", "Players and sticks");
            await hand.Sees("The controllers cannot be shown at the moment. Open this page again to try once more.");
            Assert.AreEqual("DualSense", hand.Chosen("Player 1"), "Nobody knows whether it is there.");
            hand.All<TabControl>().Single().SelectedIndex = 0;
            var file = Own();
            var button = Binding(hand, "Triangle");
            button.Focus();
            hand.Type(Keys.Enter);
            hand.Type(Keys.Down);
            await Until(() => button.ContextMenuStrip!.Visible);
            ToolStripItem Item(string text) => button.ContextMenuStrip!.Items.Cast<ToolStripItem>().Single(i => i.Text == text);
            Item("GR").PerformClick();
            Assert.IsFalse(button.ContextMenuStrip!.Visible);
            Assert.AreEqual("gr", file.Get("controller", "triangle"));
            await hand.Sees("Triangle is GR now.");
            hand.Tick("Add instead of replacing");
            // The mouse gets there too: the first click waits for a button, the second one shows the list.
            Press(button);
            button.PerformClick();
            await Until(() => button.ContextMenuStrip.Visible);
            Item("PS").PerformClick();
            Assert.AreEqual("gr home", file.Get("controller", "triangle"));
            var before = File.ReadAllText(FilePath);
            Directory.CreateDirectory(FilePath + ".new");
            hand.Choose("Button layout", "Like modern games");
            Assert.AreEqual("My own", hand.Chosen("Button layout"));
            Assert.AreEqual(before, File.ReadAllText(FilePath));
        });
    }
}
