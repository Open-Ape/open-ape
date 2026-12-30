namespace OpenApe.Tests;

[TestClass]
public sealed class InstallerSafetyTests
{
    readonly string home = Directory.CreateTempSubdirectory("open-ape-installer-").FullName;
    Places Places => new(home, home);
    Port Player(Settings? settings = null) => new(TinyDisc.Game, new GitHub(new Uri("http://127.0.0.1/")), Places, settings ?? new Settings(Places.Settings));

    [TestCleanup]
    public void Clean() => Directory.Delete(home, recursive: true);

    static string Save(string root, string text = "mine")
    {
        string file = Path.Combine(Directory.CreateDirectory(Path.Combine(root, "card1")).FullName, "save");
        File.WriteAllText(file, text);
        return file;
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void AnotherWindowCannotExposeEitherPlayerToCleanup(bool firstInWork)
    {
        var first = new Settings(Places.Settings);
        string risk = Path.Combine(Places.PortOf(TinyDisc.Game), "new", "profile");
        string other = Path.Combine(home, "elsewhere");
        string local = firstInWork ? risk : other, latest = firstInWork ? other : risk;
        string saved = Save(Path.Combine(risk, "cards"));
        first.SetFolder(TinyDisc.Game, local);
        var port = Player(first);
        Assert.AreEqual(local, port.PlayerFolder);
        new Settings(Places.Settings).SetFolder(TinyDisc.Game, latest);
        Assert.Throws<Trouble>(port.CleanUp);
        using (port.Versions.Lock()) Assert.Throws<Trouble>(port.Versions.CleanUp);
        Assert.AreEqual(local, port.PlayerFolder);
        Assert.AreEqual(latest, new Settings(Places.Settings).FolderFor(TinyDisc.Game));
        Assert.AreEqual("mine", File.ReadAllText(saved));
    }

    [TestMethod]
    public void AStaleWindowDefersCleanupOfItsOwnSaveWork()
    {
        var port = Player();
        var saves = new ModSaves(port.PlayerSettings.Cards);
        string current = Save(saves.Normal, "current");
        string work = Path.Combine(saves.Before, "whole");
        string saved = Save(work);
        string other = Directory.CreateDirectory(Path.Combine(home, "other window")).FullName;
        File.WriteAllText(Path.Combine(other, port.SettingsName), $"[game]\ncards = {Path.GetRelativePath(other, work)}\n");
        new Settings(Places.Settings).SetFolder(TinyDisc.Game, other);
        port.CleanUp();
        Assert.AreEqual("current", File.ReadAllText(current));
        Assert.AreEqual("mine", File.ReadAllText(saved));
        Assert.AreEqual(other, new Settings(Places.Settings).FolderFor(TinyDisc.Game));
    }

    [TestMethod]
    public void SavingAnUpdateChoiceAfterRecoveryStillProtectsThePersistedIni()
    {
        File.WriteAllText(Places.Settings, "{");
        var first = new Settings(Places.Settings);
        Assert.IsNotNull(first.ReadProblem);
        var port = Player(first);
        string profile = Directory.CreateDirectory(Path.Combine(home, "recovered")).FullName;
        string cards = Path.Combine(port.Versions.Folder, "new", "progress");
        string saved = Save(cards);
        File.WriteAllText(Path.Combine(profile, port.SettingsName), $"[game]\ncards = {Path.GetRelativePath(profile, cards)}\n");
        File.WriteAllText(Places.Settings, "{}");
        new Settings(Places.Settings).SetFolder(TinyDisc.Game, profile);
        first.SetAsks(TinyDisc.Game, false);
        Assert.IsNull(first.ReadProblem);
        Assert.AreEqual(profile, new Settings(Places.Settings).FolderFor(TinyDisc.Game));
        Assert.Throws<Trouble>(port.CleanUp);
        Assert.AreEqual("mine", File.ReadAllText(saved));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void DamagedChoicesPreventInstallationEvenAfterStartup(bool damagedLater)
    {
        if (!damagedLater) File.WriteAllText(Places.Settings, "{");
        var port = Player();
        string saved = Save(Path.Combine(port.Versions.Folder, "new", "only copy"));
        if (damagedLater)
        {
            File.WriteAllText(Places.Settings, "{");
            Assert.Throws<Trouble>(port.CleanUp);
        }
        else port.CleanUp();  // Settings already carries the warning at startup.
        var release = new TinyPort("0.1.4");
        string archive = Path.Combine(home, release.ArchiveName);
        File.WriteAllBytes(archive, release.Archive);
        using (port.Versions.Lock())
        {
            StringAssert.Contains(Assert.Throws<Trouble>(port.Versions.CleanUp).Message, Places.Settings);
            Assert.Throws<Trouble>(() => port.Versions.FileFor(new(release.ArchiveName, release.Archive.Length, TinyPort.Sum(release.Archive))));
            Assert.Throws<Trouble>(() => port.Versions.Install(archive, null, false, new(), CancellationToken.None));
        }
        Assert.IsNull(port.Versions.Current);
        Assert.AreEqual("{", File.ReadAllText(Places.Settings));
        Assert.AreEqual("mine", File.ReadAllText(saved));
    }

    [TestMethod]
    public void OnlyTheLockWeCreatedIsRemoved()
    {
        var versions = Player().Versions;
        string path = Path.Combine(versions.Folder, "lock");
        using (versions.Lock()) Assert.Throws<Trouble>(() => versions.Lock());
        Assert.IsFalse(File.Exists(path));
        File.WriteAllText(path, "unrelated");
        using (versions.Lock())
            StringAssert.Contains(Assert.Throws<Trouble>(() => versions.Lock()).Message, "Another window");
        Assert.AreEqual("unrelated", File.ReadAllText(path));
        File.Delete(path);
        string outside = Path.Combine(home, "outside");
        string saved = Save(outside);
        ModFolderTests.Link(path, outside);
        try
        {
            StringAssert.Contains(Assert.Throws<Trouble>(() => versions.Lock()).Message, "link");
            Assert.IsTrue(Files.IsLink(path));
            Assert.AreEqual("mine", File.ReadAllText(saved));
        }
        finally { Directory.Delete(path); }
    }

    [TestMethod]
    [DataRow("normal")]
    [DataRow("apart")]
    [DataRow("history")]
    [DataRow("independent")]
    public void TheInstallerChecksLinksInsideSlotsBeforeRemovingAnything(string which)
    {
        var port = Player();
        var saves = new ModSaves(port.PlayerSettings.Cards);
        string work = Path.Combine(port.Versions.Folder, "new");
        string target = Path.Combine(which == "independent" ? home : work, "data");
        string saved = Save(target);
        string root = which switch
        {
            "apart" => saves.Apart,
            "history" => Path.Combine(saves.Before, "2026-12-26 12-00-01 put back"),
            _ => saves.Normal,
        };
        Directory.CreateDirectory(work);
        string link = Path.Combine(Directory.CreateDirectory(Path.Combine(root, "card1")).FullName, "SAVE");
        ModFolderTests.Link(link, target);
        try
        {
            if (which == "independent")
            {
                using (port.Versions.Lock()) port.Versions.CleanUp();
                Assert.IsFalse(Directory.Exists(work));
            }
            else
            {
                Assert.Throws<Trouble>(port.CleanUp);
                using (port.Versions.Lock()) Assert.Throws<Trouble>(port.Versions.CleanUp);
            }
            Assert.AreEqual("mine", File.ReadAllText(saved));
            Assert.IsTrue(Files.IsLink(link));
        }
        finally { Directory.Delete(link); }
    }

    [TestMethod]
    [DataRow("whole", "")]
    [DataRow("whole", "card1")]
    [DataRow("unfinished", "card1")]
    [DataRow("apart", "card1")]
    [DataRow("apart", @"card1\SAVE")]
    public void CleanupCannotDiscardTheOnlyDataOfADatedCopy(string work, string part)
    {
        var saves = new ModSaves(Path.Combine(home, "cards"));
        string current = Save(saves.Normal, "current");
        string stage = work == "apart" ? saves.Apart + ".unfinished" : Path.Combine(saves.Before, work);
        string saved = Save(stage, "only copy");
        string copy = Path.Combine(saves.Before, "2026-12-26 12-00-01");
        string link = Path.Combine(copy, part);
        Directory.CreateDirectory(Path.GetDirectoryName(link)!);
        ModFolderTests.Link(link, part == "" ? stage : Path.Combine(stage, "card1"));
        try
        {
            StringAssert.Contains(Assert.Throws<Trouble>(saves.CleanUp).Message, "temporary save folder");
            Assert.Throws<Trouble>(() => saves.Begin(true));
            Assert.Throws<Trouble>(() => saves.PutBack(copy));
            Assert.AreEqual("current", File.ReadAllText(current));
            Assert.AreEqual("only copy", File.ReadAllText(saved));
            Assert.IsTrue(Files.IsLink(link));
        }
        finally { Directory.Delete(link); }
    }

    [TestMethod]
    public void AnIndependentLinkedBackupCanStillBeRestored()
    {
        var saves = new ModSaves(Path.Combine(home, "cards"));
        string current = Save(saves.Normal, "current");
        string outside = Path.Combine(home, "archive");
        string saved = Save(outside, "earlier");
        string copy = Directory.CreateDirectory(Path.Combine(saves.Before, "2026-12-26 12-00-01")).FullName;
        string link = Path.Combine(copy, "card1");
        ModFolderTests.Link(link, Path.Combine(outside, "card1"));
        try
        {
            Assert.IsTrue(saves.PutBack(copy));
            Assert.AreEqual("earlier", File.ReadAllText(current));
            Assert.AreEqual("earlier", File.ReadAllText(saved));
            var kept = saves.Copies().Single(snapshot => snapshot.FromPutBack);
            Assert.AreEqual("current", File.ReadAllText(Path.Combine(kept.Folder, "card1", "save")));
        }
        finally { Directory.Delete(link); }
    }
}
