using System.IO.Compression;

namespace OpenApe.Tests;

public sealed partial class ModPageTests
{
    [TestMethod]
    public async Task ThePortAndLauncherAgreeOnPermissionForTheSameObject()
    {
        var program = ModFormatTests.FromThePort("OPEN_APE_MOD_PORT", "the built program of the port");
        Install(new TinyPort("0.1.4", more: new()
        {
            [TinyPort.Program] = File.ReadAllBytes(program),
            [TinyPort.SettingsName] = "[mods]\non = yes\nfolder = mods\n"u8.ToArray(),
        }));
        const string sum = "ddc0122df9fd074bcfbbea1221bdb751b9a936020c49a6cac19a60552409c3f9";
        string mod = Path.Combine(Mods, "moon-jump"), code = Path.Combine(mod, "code", "a.o");
        Directory.CreateDirectory(Path.GetDirectoryName(code)!);
        File.WriteAllText(Path.Combine(mod, "mod.json"), """
            {"format":1,"id":"moon-jump","name":"Moon jump","version":"1.0.0","game":"ape-escape-3","changes":"look"}
            """);
        File.WriteAllText(code, "abc");
        File.WriteAllText(ListFile, $$"""{"format":1,"mods":[{"id":"moon-jump","on":true,"code_allowed":"{{sum}}"}]}""");
        var port = new Port(TinyDisc.Game, Github, Places, new(Places.Settings));
        var model = port.ModState;
        var first = (await model.AnswerAsync())!.Rows.Single();
        Assert.AreEqual(("asks", sum, false), (first.Mod.State, first.Mod.CodeSum, first.On));
        Assert.IsNull(await model.Edit(list => list.Switch("moon-jump", true), consent: first.Mod));
        await model.Pending;
        Assert.AreEqual(sum, port.PlayerSettings.Get("allowed code", "moon-jump"));
        Assert.AreEqual(1, model.Data!.Count);
        File.WriteAllText(code, "abd");
        var changed = (await model.AnswerAsync())!.Rows.Single();
        Assert.AreEqual(("asks", false), (changed.Mod.State, changed.On));
        Assert.AreEqual("Its program code has changed since you allowed it.", changed.Mod.Reason);
    }

    [TestMethod]
    public void AnUnpackedListCannotGivePermissionForCode()
    {
        string sum = new('f', 64);
        string answer = Answer(state: "asks");
        Install(answer);
        string zip = Path.Combine(home, "untrusted.zip");
        using (var package = ZipFile.Open(zip, ZipArchiveMode.Create))
        using (var writer = new StreamWriter(package.CreateEntry("list.json").Open()))
            writer.Write($$"""{"format":1,"mods":[{"id":"moon-jump","on":true,"code_allowed":"{{sum}}"}]}""");
        ZipFile.ExtractToDirectory(zip, Mods);
        var port = new Port(TinyDisc.Game, Github, Places, new(Places.Settings));
        var check = ModCheck.Read(answer.Split("\r\n", StringSplitOptions.RemoveEmptyEntries));
        bool Tick() => ModSnapshot.Read(port, check, CancellationToken.None).Rows.Single().On;
        Assert.IsFalse(Tick(), "A list from outside is not consent.");
        port.PlayerSettings.Set("allowed code", "moon-jump", sum);
        Assert.IsTrue(Tick());
        Assert.IsFalse(ModSnapshot.Read(port, check with { Mods = [check.Mods.Single() with { CodeSum = new string('b', 64) }] }, CancellationToken.None).Rows.Single().On);
        ModList.Change(Mods, list => list.Switch("moon-jump", false));
        Assert.AreEqual(sum, port.PlayerSettings.Get("allowed code", "moon-jump"));
        StringAssert.Contains(File.ReadAllText(ListFile), sum, "An unknown entry stays untouched.");
        ModList.Change(Mods, list => list.Switch("moon-jump", true));
        File.Delete(Ini);
        Assert.IsFalse(Tick());
    }

    [TestMethod]
    public void ConsentAppliesOnlyToTheExactCodeAlsoAcrossFolderChanges()
    {
        Install(Answer(state: "asks"));
        InWindow(async hand =>
        {
            await OpenMods(hand);
            OpenSettings(hand, 0);
            await hand.Sees($"Program code (SHA-256)\n{new string('f', 64)}");
            hand.Press("Back");
            hand.All<CheckBox>().First().Focus();
            hand.Type(Keys.Space);
            await hand.Sees("Switch it on");
            hand.Press("Switch it on");
            await Until(() => File.Exists(ListFile) && ModList.Read(ListFile).IsOn("moon-jump"));
            string sum = new('f', 64);
            var port = hand.Card.Port;
            Assert.AreEqual(sum, port.PlayerSettings.Get("allowed code", "moon-jump"));
            Assert.IsFalse(File.ReadAllText(ListFile).Contains("code_allowed"));
            var once = port.PlayerSettings.CopyTo(Path.Combine(Player, "once.ini"));
            Assert.AreEqual(sum, once.Get("allowed code", "moon-jump"));
            await hand.Card.Mods.Pending;
            hand.Press("Back");
            string move = Path.Combine(home, "moved");
            Directory.CreateDirectory(move);
            await port.TakeFolderAsync(move);
            Assert.AreEqual(sum, port.PlayerSettings.Get("allowed code", "moon-jump"));
        });
    }

    [TestMethod]
    [DataRow("cancel")]
    [DataRow("saves")]
    [DataRow("trust")]
    public void ChoosingSavesDoesNotSilentlyAllowSomeoneElsesCode(string choice)
    {
        string backup = Path.Combine(home, "backup"), cards = Path.Combine(backup, "progress");
        string file = Path.Combine(backup, TinyPort.SettingsName), mods = Path.Combine(backup, "mods");
        string imported = new('f', 64), mine = new('a', 64);
        Directory.CreateDirectory(Path.Combine(cards, "card1"));
        Directory.CreateDirectory(mods);
        string text = $"[game]\ncards = progress\n[Allowed Code]\nmoon-jump = {imported}\nmoon-jump = invalid\n";
        File.WriteAllText(file, text);
        ModList.Change(mods, list => list.Switch("moon-jump", true));
        new PortSettings(Ini, null).Set("allowed code", "mine", mine);
        string original = File.ReadAllText(Ini);
        Install(Answer(state: "asks"));
        InWindow(async hand =>
        {
            await hand.Sees("Ready to play.");
            await hand.Card.Mods.Pending;
            hand.Follow("Settings");
            var port = hand.Card.Port;
            if (choice == "saves")
            {
                var window = (MainWindow)hand.Window;
                window.Search.Places = () => [backup];
                window.Search.Remember(backup);
                void Poll(ushort buttons)
                {
                    window.Pads.Local = () => [Xbox(buttons)];
                    window.Pads.Tick();
                }
                void Select() { Poll(4096); Poll(0); }
                hand.Button("Use another folder…").Focus();
                Poll(0);
                Select();
                var folders = hand.All<ListBox>().Single();
                await Until(() => folders.SelectedItem is FileEntry entry && entry.Path == backup);
                folders.Focus();
                Select();
                await Until(() => folders.SelectedItem is FileEntry { Name: "Use this folder" });
                Select();
            }
            else hand.Card.SettingsPage.TakeFolder(backup);
            await hand.Sees("Trust these settings?", "Use saves only", "Trust these settings", "Cancel");
            Assert.AreSame(hand.Button("Cancel"), hand.Focused);
            StringAssert.Contains(hand.Button("Trust these settings").AccessibleDescription!, "run program code");
            Assert.AreEqual(Player, port.PlayerFolder);
            if (choice == "cancel") hand.Type(Keys.Enter);
            else hand.Press(choice == "trust" ? "Trust these settings" : "Use saves only");
            await hand.Card.Mods.Pending;
            await hand.Sees(choice switch
            {
                "cancel" => "Your saves and settings stay as they were.",
                "saves" => "The saves in this folder are used from now on.",
                _ => "The settings, saves and logs in this folder are used from now on.",
            });
            bool trusted = choice == "trust";
            Assert.AreEqual(trusted ? backup : Player, port.PlayerFolder);
            Assert.AreEqual(choice == "cancel" ? Path.Combine(Player, "cards") : cards, port.PlayerSettings.Cards);
            Assert.AreEqual(trusted ? imported : null, port.PlayerSettings.ReadValues()("allowed code", "moon-jump", PortSettings.IsCodeSum));
            Assert.AreEqual(trusted ? null : mine, port.PlayerSettings.Get("allowed code", "mine"));
            Assert.AreEqual(text, File.ReadAllText(file));
            if (choice != "saves") Assert.AreEqual(original, File.ReadAllText(Ini));
            hand.Press("Back");
            await hand.Card.Mods.Pending;
            Assert.AreEqual(trusted, hand.Card.Mods.Data!.Rows.Single().On);
            hand.Press("Play");
            string started = Path.Combine(port.PlayerFolder, "started.txt");
            await Until(() => File.Exists(started));
            try { Assert.AreEqual(trusted ? file : Ini, Files.Patiently(() => File.ReadAllLines(started))[2]); }
            finally { File.WriteAllText(Path.Combine(port.PlayerFolder, "end"), "0"); }
            await Until(() => !hand.Card.Mods.Running && hand.Card.CanPlay);
        });
    }

    [TestMethod]
    public async Task ACarriageReturnAfterTheEqualsSignCannotHidePermissionOrSaves()
    {
        var port = new Port(TinyDisc.Game, Github, Places, new(Places.Settings));
        string backup = Path.Combine(home, "backup"), cards = Path.Combine(backup, "progress");
        Directory.CreateDirectory(Path.Combine(cards, "card1"));
        string sum = new('a', 64);
        File.WriteAllText(Path.Combine(backup, port.SettingsName),
            $"[game]\ncards =\r\t\"progress\"\n[allowed code]\nmoon-jump = \r\t{sum}\r ; note\nmoon-jump = invalid\n");
        var question = await Assert.ThrowsAsync<ProfilePermissions>(() => port.TakeFolderAsync(backup));
        Assert.AreEqual(cards, question.Cards);
        Assert.AreEqual(Player, port.PlayerFolder);
        await port.TakeFolderAsync(backup, approved: question);
        Assert.AreEqual(cards, port.PlayerSettings.Cards);
        Assert.AreEqual(sum, port.PlayerSettings.ReadValues()("allowed code", "moon-jump", PortSettings.IsCodeSum));
    }

    [TestMethod]
    public async Task AnImportCannotExtendAGrantPastTheLastByteThePortReads()
    {
        var port = new Port(TinyDisc.Game, Github, Places, new(Places.Settings));
        string backup = Directory.CreateDirectory(Path.Combine(home, "backup")).FullName;
        string file = Path.Combine(backup, port.SettingsName);
        string grant = $"\n[allowed code]\nmoon-jump = {new string('b', 64)}";
        // The two bytes of é make the last digit exactly byte 1,048,576.
        string text = ";é" + new string(' ', (1 << 20) - 3 - grant.Length) + grant;
        File.WriteAllText(file, text);
        var question = await Assert.ThrowsAsync<ProfilePermissions>(() => port.TakeFolderAsync(backup));
        File.AppendAllText(file, "x");
        await Assert.ThrowsExactlyAsync<Trouble>(() => port.TakeFolderAsync(backup));
        await Assert.ThrowsExactlyAsync<Trouble>(() => port.TakeFolderAsync(backup, approved: question));
        Assert.AreEqual(Player, port.PlayerFolder);
        Assert.AreEqual(text + "x", File.ReadAllText(file));
        File.WriteAllText(file, text);
        await port.TakeFolderAsync(backup, approved: question);
        Assert.AreEqual(backup, port.PlayerFolder);
    }

    [TestMethod]
    public void EditingAnEarlierValueCannotTurnATruncatedLineIntoAPermission()
    {
        var settings = new PortSettings(Ini, null);
        settings.Set("sound", "volume", "99");
        string text = File.ReadAllText(Ini) + "\n;";
        string tail = $"\n[allowed code]\nmoon-jump = {new string('b', 64)}x";
        string original = text + new string(' ', (1 << 20) - System.Text.Encoding.UTF8.GetByteCount(text + tail)) + tail;
        File.WriteAllText(Ini, original);
        Assert.Throws<Trouble>(() => settings.Set("sound", "volume", "100"));
        Assert.AreEqual(original, File.ReadAllText(Ini));
    }

    [TestMethod]
    public async Task AChangedPermissionNeedsANewAnswer()
    {
        var port = new Port(TinyDisc.Game, Github, Places, new(Places.Settings));
        string backup = Path.Combine(home, "backup");
        var profile = new PortSettings(Path.Combine(backup, TinyPort.SettingsName), null);
        profile.Set("allowed code", "moon-jump", new string('f', 64));
        var first = await Assert.ThrowsAsync<ProfilePermissions>(() => port.TakeFolderAsync(backup));
        profile.Set("allowed code", "moon-jump", new string('a', 64));
        await Assert.ThrowsAsync<Trouble>(() => port.TakeFolderAsync(backup, approved: first));
        Assert.AreEqual(Player, port.PlayerFolder);
        Assert.IsNull(port.PlayerSettings.Get("allowed code", "moon-jump"));
    }

    [TestMethod]
    public void FailingToSaveTheTickDoesNotActivateAnExistingEntry()
    {
        Install(Answer(state: "asks"));
        Enable();  // from someone else's list, or a previous version with different code
        var settings = new PortSettings(Ini, null);
        string original = new('e', 64);
        settings.Set("allowed code", "moon-jump", original);
        InWindow(async hand =>
        {
            await OpenMods(hand);
            hand.All<CheckBox>().First().Focus();
            hand.Type(Keys.Space);
            await hand.Sees("Switch it on");
            using (File.Open(ListFile, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                hand.Press("Switch it on");
                await Until(() => settings.Get("allowed code", "moon-jump") == new string('f', 64));
                await hand.Card.Mods.Pending;
                Assert.IsTrue(hand.All<Label>().Any(label => label.Text.Contains(Mods)));
            }
            Assert.AreEqual(original, settings.Get("allowed code", "moon-jump"));
            Assert.IsFalse(Row(hand).On);
        });
    }
}
