namespace OpenApe.Tests;

[TestClass]
public sealed class SaveFolderTests
{
    readonly string home = Directory.CreateTempSubdirectory("open-ape-folder-").FullName;
    Places Places => new(home, home);
    Port Player() => new(TinyDisc.Game, new GitHub(new Uri("http://127.0.0.1/")), Places, new(Places.Settings));

    [TestCleanup]
    public void Clean() => Directory.Delete(home, recursive: true);

    static string Save(string root, string text = "mine")
    {
        string file = Path.Combine(Directory.CreateDirectory(Path.Combine(root, "card1")).FullName, "save");
        File.WriteAllText(file, text);
        return file;
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task AProfileCannotImportMixedSavesThatADirectPickRefuses(bool interrupted)
    {
        var port = Player();
        string original = port.PlayerFolder;
        string profile = Path.Combine(home, "profile"), cards = Path.Combine(profile, "progress");
        string saved = Save(cards);
        File.WriteAllBytes(Path.Combine(cards, "other.bin"), new byte[(1 << 20) + 1]);
        string from = interrupted ? Directory.CreateDirectory(Path.Combine(profile, ".open-ape-new")).FullName : profile;
        string ini = Path.Combine(from, port.SettingsName);
        File.WriteAllText(ini, "[game]\ncards = progress\n");
        if (interrupted) File.WriteAllLines(Path.Combine(from, "ready"), [original, Guid.NewGuid().ToString("N"), port.SettingsName]);

        var direct = await Assert.ThrowsAsync<Trouble>(() => port.TakeFolderAsync(cards));
        using var read = File.OpenRead(ini);  // a rename would fail with a different message
        var throughProfile = await Assert.ThrowsAsync<Trouble>(() => port.TakeFolderAsync(profile));
        Assert.AreEqual(direct.Message, throughProfile.Message);
        Assert.AreEqual(original, port.PlayerFolder);
        Assert.AreEqual("mine", File.ReadAllText(saved));
        Assert.IsTrue(File.Exists(ini));
        if (interrupted) Assert.IsTrue(File.Exists(Path.Combine(from, "ready")));
    }

    [TestMethod]
    [DataRow("normal")]
    [DataRow("separate")]
    [DataRow("backup")]
    public async Task ASecondCopyOrMoveCannotSweepUpAnotherDirectory(string mixed)
    {
        var port = Player();
        var saves = new ModSaves(port.PlayerSettings.Cards);
        string backup = Path.Combine(saves.Before, "2026-12-27 10-30-00");
        string saved = Save(saves.Normal), copy = Save(backup, "older");
        string root = mixed switch { "normal" => saves.Normal, "separate" => saves.Apart, _ => backup };
        string keep = Save(Path.Combine(root, "other files"), "keep");
        if (mixed == "normal")
        {
            Assert.Throws<Trouble>(() => saves.Begin(true));
            Assert.IsFalse(Path.Exists(saves.Apart));
        }
        Assert.Throws<Trouble>(() => saves.PutBack(backup));
        string next = Path.Combine(home, "moved");
        await Assert.ThrowsAsync<Trouble>(() => port.TakeFolderAsync(next));
        Assert.IsFalse(Path.Exists(next));
        Assert.AreEqual("keep", File.ReadAllText(keep));
        Assert.AreEqual("mine", File.ReadAllText(saved));
        Assert.AreEqual("older", File.ReadAllText(copy));
        Assert.HasCount(1, saves.Copies());
    }

    [TestMethod]
    public async Task MetadataAndOrdinaryHistoryTravelTogether()
    {
        var port = Player();
        var saves = new ModSaves(port.PlayerSettings.Cards);
        Save(saves.Normal);
        File.WriteAllBytes(Path.Combine(saves.Normal, "index"), new byte[1 << 20]);
        File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(saves.Normal, "mods")).FullName, "note"), "keep");
        Save(Path.Combine(saves.Before, "2026-12-27 10-30-00"), "earlier");
        await port.TakeFolderAsync(Path.Combine(home, "moved"));
        var next = new ModSaves(port.PlayerSettings.Cards);
        Assert.AreEqual(1L << 20, new FileInfo(Path.Combine(next.Normal, "index")).Length);
        Assert.AreEqual("keep", File.ReadAllText(Path.Combine(next.Normal, "mods", "note")));
        Assert.AreEqual("earlier", File.ReadAllText(Path.Combine(next.Copies().Single().Folder, "card1", "save")));
    }

    [TestMethod]
    [DataRow("new")]
    [DataRow("download")]
    [DataRow("gone-0123456789abcdef0123456789abcdef")]
    public async Task InstallerWorkCannotBecomeLiveCards(string transient)
    {
        var port = Player();
        string cards = Path.Combine(port.Versions.Folder, transient, "progress");
        string saved = Save(cards);
        await Assert.ThrowsAsync<Trouble>(() => port.TakeFolderAsync(cards));
        Assert.AreEqual("mine", File.ReadAllText(saved));

        // An earlier launcher accepted this folder. Check startup, a download and a local install independently.
        port.PlayerSettings.Set("game", "cards", cards);
        port = Player();
        StringAssert.Contains(Assert.Throws<Trouble>(port.CleanUp).Advice, "Copy");
        Assert.AreEqual("mine", File.ReadAllText(saved));
        var release = new TinyPort("0.1.4");
        string archive = Path.Combine(home, release.ArchiveName);
        File.WriteAllBytes(archive, release.Archive);
        using (port.Versions.Lock())
        {
            Assert.Throws<Trouble>(() => port.Versions.FileFor(new(release.ArchiveName, release.Archive.Length, TinyPort.Sum(release.Archive))));
            Assert.Throws<Trouble>(() => port.Versions.Install(archive, null, false, new(), CancellationToken.None));
            Assert.Throws<Trouble>(port.Versions.CleanUp);
        }
        Assert.IsNull(port.Versions.Current);
        Assert.AreEqual("mine", File.ReadAllText(saved));
    }

    [TestMethod]
    public async Task AnOldProfileInsideWorkIsKeptEvenWithExternalCards()
    {
        var port = Player();
        string profile = Directory.CreateDirectory(Path.Combine(port.Versions.Folder, "new", "profile")).FullName;
        string ini = Path.Combine(profile, port.SettingsName);
        File.WriteAllText(ini, "[game]\ncards = ..\\..\\..\\outside\n");
        await Assert.ThrowsAsync<Trouble>(() => port.TakeFolderAsync(profile));
        new Settings(Places.Settings).SetFolder(TinyDisc.Game, profile);
        Assert.Throws<Trouble>(Player().CleanUp);
        Assert.IsTrue(File.Exists(ini));
    }

    [TestMethod]
    [DataRow("new saves")]
    [DataRow("downloaded")]
    [DataRow("gone-0123456789abcdef0123456789abcdef-mine")]
    public async Task InstallerFolderNamesHaveBoundaries(string sibling)
    {
        var port = Player();
        string cards = Path.Combine(port.Versions.Folder, sibling, "progress");
        string saved = Save(cards);
        await port.TakeFolderAsync(cards);
        port.CleanUp();
        Assert.AreEqual(cards, port.PlayerSettings.Cards);
        Assert.AreEqual("mine", File.ReadAllText(saved));
    }

    [TestMethod]
    [DataRow("normal")]
    [DataRow("separate")]
    [DataRow("backup")]
    public async Task SlotsAreProtectedThroughAParentLink(string which)
    {
        var port = Player();
        string work = Path.Combine(port.Versions.Folder, "new");
        string saved = Save(Path.Combine(work, "progress"));
        var saves = new ModSaves(Path.Combine(home, "cards"));
        Save(saves.Normal, "normal");
        string alias = Path.Combine(home, "alias");
        string snapshot = Path.Combine(saves.Before, "2026-12-27 10-30-00");
        string root = which switch { "normal" => saves.Normal, "separate" => saves.Apart, _ => snapshot };
        string slot = Path.Combine(Directory.CreateDirectory(root).FullName, "card2");
        ModFolderTests.Link(alias, work);
        try
        {
            ModFolderTests.Link(slot, Path.Combine(alias, "progress", "card1"));
            try
            {
                await Assert.ThrowsAsync<Trouble>(() => port.TakeFolderAsync(saves.Normal));
                port.PlayerSettings.Set("game", "cards", saves.Normal);
                Assert.Throws<Trouble>(port.CleanUp);
                Assert.AreEqual("mine", File.ReadAllText(saved));
                Assert.AreEqual("mine", File.ReadAllText(Path.Combine(slot, "save")));
            }
            finally { Directory.Delete(slot); }
        }
        finally { Directory.Delete(alias); }
    }

    [TestMethod]
    public void AChangeToTheProfileDuringUnpackingStopsReplacement()
    {
        var port = Player();
        string cards = Path.Combine(port.Versions.Folder, "download", "progress");
        string saved = Save(cards);
        var release = new TinyPort("0.1.4");
        string archive = Path.Combine(home, release.ArchiveName);
        File.WriteAllBytes(archive, release.Archive);
        using (port.Versions.Lock())
            Assert.Throws<Trouble>(() => port.Versions.Install(archive, null, false, new(), CancellationToken.None,
                _ => port.PlayerSettings.Set("game", "cards", cards)));
        Assert.AreEqual(cards, port.PlayerSettings.Cards);
        Assert.IsNull(port.Versions.Current);
        Assert.AreEqual("mine", File.ReadAllText(saved));
    }

    [TestMethod]
    public void AProfileThatCannotBeReadIsNotPermissionToCleanUp()
    {
        var port = Player();
        string cards = Path.Combine(port.Versions.Folder, "new", "progress");
        string saved = Save(cards);
        port.PlayerSettings.Set("game", "cards", cards);
        using (File.Open(port.PlayerSettings.FilePath, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.Throws<Trouble>(port.CleanUp);
        Assert.AreEqual("mine", File.ReadAllText(saved));
    }

    [TestMethod]
    public async Task CleanupCannotBreakALinkThatPassesThroughWork()
    {
        var port = Player();
        string target = Path.Combine(home, "real");
        string saved = Save(target);
        string middle = Path.Combine(Directory.CreateDirectory(Path.Combine(port.Versions.Folder, "new")).FullName, "middle");
        string cards = Path.Combine(home, "linked");
        ModFolderTests.Link(middle, target);
        try
        {
            ModFolderTests.Link(cards, middle);
            try
            {
                await Assert.ThrowsAsync<Trouble>(() => port.TakeFolderAsync(cards));
                port.PlayerSettings.Set("game", "cards", cards);
                Assert.Throws<Trouble>(port.CleanUp);
                Assert.IsTrue(Files.IsLink(middle));
                Assert.AreEqual("mine", File.ReadAllText(saved));
            }
            finally { Directory.Delete(cards); }
        }
        finally { Directory.Delete(middle); }
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task SeparateSavesCannotShareARootOrASlot(bool slot)
    {
        var port = Player();
        var saves = new ModSaves(Path.Combine(home, "progress"));
        string saved = Save(saves.Normal);
        string link = slot ? Path.Combine(Directory.CreateDirectory(saves.Apart).FullName, "card2") : saves.Apart;
        ModFolderTests.Link(link, slot ? Path.Combine(saves.Normal, "card1") : saves.Normal);
        try
        {
            await Assert.ThrowsAsync<Trouble>(() => port.TakeFolderAsync(saves.Normal));
            Assert.Throws<Trouble>(() => saves.NeedsChoice(Path.GetFileName(saves.Apart)));
            Assert.Throws<Trouble>(() => saves.Begin(false));
            Assert.IsFalse(saves.NeedsChoice(Path.GetFileName(saves.Normal)));
            Assert.IsTrue(Files.IsLink(link));
            Assert.AreEqual("mine", File.ReadAllText(saved));
        }
        finally { Directory.Delete(link); }
    }

    [TestMethod]
    public async Task IndependentSyncLinksStayUsable()
    {
        var port = Player();
        var saves = new ModSaves(Path.Combine(home, "progress"));
        string normal = Path.Combine(home, "one"), separate = Path.Combine(home, "two");
        string saved = Save(normal), other = Save(separate, "apart");
        ModFolderTests.Link(saves.Normal, normal);
        try
        {
            ModFolderTests.Link(saves.Apart, separate);
            try
            {
                await port.TakeFolderAsync(saves.Normal);
                Assert.IsFalse(saves.NeedsChoice(Path.GetFileName(saves.Apart)));
                saves.Begin(true);
                Assert.AreEqual("mine", File.ReadAllText(saved));
                Assert.AreEqual("apart", File.ReadAllText(other));
            }
            finally { Directory.Delete(saves.Apart); }
        }
        finally { Directory.Delete(saves.Normal); }
    }
}
