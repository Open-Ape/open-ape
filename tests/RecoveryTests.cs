using System.Security.AccessControl;
using System.Security.Principal;

namespace OpenApe.Tests;

[TestClass]
public sealed class RecoveryTests
{
    readonly string root = Directory.CreateTempSubdirectory("lh-").FullName;

    [TestCleanup]
    public void Clean()
    {
        for (int tries = 0; ; tries++)
            try { Directory.Delete(root, true); return; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException && tries < 20) { Thread.Sleep(50); }
    }

    // ---- launcher.json
    string SettingsFile => Path.Combine(root, "launcher.json");
    static DiscImage Image(string path, Disc? disc = null) => new(path, DiscState.Complete)
    { Size = 5, Changed = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc), Game = TinyDisc.Game, Disc = disc, Md5 = "sum of " + path };

    [TestMethod]
    public void ASecondWindowDoesNotTakeTheChosenFolderBack()
    {
        var first = new Settings(SettingsFile);
        first.Remember(TinyDisc.Game, Image(@"C:\a.iso"));
        var second = new Settings(SettingsFile);                       // another window, opened before
        first.SetFolder(TinyDisc.Game, @"D:\My saves");                  // "Your saves were copied here."
        second.Remember(TinyDisc.Game, Image(@"C:\a.iso"));             // it checks its disc, or the player ticks something there
        Assert.AreEqual(@"D:\My saves", new Settings(SettingsFile).FolderFor(TinyDisc.Game), "the folder with the saves at the next start");
    }

    [TestMethod]
    public void AFileThatIsBusyForAMomentIsNotForgotten()
    {
        var first = new Settings(SettingsFile);
        first.Remember(TinyDisc.Game, Image(@"C:\a.iso"));
        first.SetFolder(TinyDisc.Game, @"D:\My saves");
        Settings next;
        using (var other = File.Open(SettingsFile, FileMode.Open, FileAccess.ReadWrite, FileShare.Read))   // as a program that writes it back does
        {
            var opening = Task.Run(() => new Settings(SettingsFile));
            Thread.Sleep(100);
            other.Dispose();
            next = opening.Result;
        }
        Assert.AreEqual(@"D:\My saves", next.FolderFor(TinyDisc.Game));
    }

    [TestMethod]
    public void AfterThatNothingIsWrittenOverIt()
    {
        var first = new Settings(SettingsFile);
        first.Remember(TinyDisc.Game, Image(@"C:\a.iso"));
        first.SetFolder(TinyDisc.Game, @"D:\My saves");
        Settings next;
        using (File.Open(SettingsFile, FileMode.Open, FileAccess.ReadWrite, FileShare.Read)) next = new Settings(SettingsFile);
        next.SetAsks(TinyDisc.Game, false);
        Assert.AreEqual(@"D:\My saves", new Settings(SettingsFile).FolderFor(TinyDisc.Game));
    }

    [TestMethod]
    public void AFailedWriteIsSaid()
    {
        var first = new Settings(SettingsFile);
        first.Remember(TinyDisc.Game, Image(@"C:\a.iso"));
        File.SetAttributes(SettingsFile, FileAttributes.ReadOnly);
        try
        {
            try { first.SetFolder(TinyDisc.Game, @"D:\My saves"); }
            catch (Trouble) { Assert.IsNull(first.FolderFor(TinyDisc.Game)); return; }
            Assert.AreEqual(@"D:\My saves", new Settings(SettingsFile).FolderFor(TinyDisc.Game), "nothing was said, and the next start has another folder");
        }
        finally { File.SetAttributes(SettingsFile, FileAttributes.Normal); }
    }

    // ---- the folder with the versions
    string Folder => Path.Combine(root, "ports", TinyPort.Name);
    PortFolder Fresh => new(Folder, TinyPort.Name);
    string[] Folders => [.. Directory.GetDirectories(Folder).Select(f => Path.GetFileName(f)!).Order()];

    string Archive(TinyPort port)
    {
        var file = Path.Combine(root, port.ArchiveName);
        File.WriteAllBytes(file, port.Archive);
        return file;
    }

    void Install(PortFolder versions, TinyPort port)
    {
        using (versions.Lock()) versions.Install(Archive(port), null, false, new(), CancellationToken.None);
    }

    [TestMethod]
    public void GoingBackInASecondWindowLeavesAPort()
    {
        Install(Fresh, new TinyPort("0.1.3"));
        Install(Fresh, new TinyPort("0.1.4"));
        PortFolder first = Fresh, second = Fresh;                      // two windows, both see 0.1.4 with 0.1.3 before it
        using (first.Lock()) first.HasRun("0.1.4");                    // the game has ended well; the other window was refused the lock at that moment
        CollectionAssert.AreEqual(new[] { "0.1.4" }, Folders);
        using (second.Lock()) second.GoBack();                         // later: "This was the first time with version 0.1.4. Back to 0.1.3"
        Assert.IsNotNull(Fresh.Current, "a port is left");
    }

    [TestMethod]
    public void AGameThatEndsInASecondWindowDoesNotRemoveTheNewVersion()
    {
        Install(Fresh, new TinyPort("0.1.2"));
        Install(Fresh, new TinyPort("0.1.3"));
        var second = Fresh;                                             // plays 0.1.3 for the first time
        Install(Fresh, new TinyPort("0.1.4"));                          // meanwhile the first window gets the next one
        using (second.Lock()) second.HasRun("0.1.3");
        Assert.AreEqual("0.1.4", Fresh.Current?.Version);
    }

    [TestMethod]
    public void AListThatIsBusyForAMomentDoesNotCostThePort()
    {
        Install(Fresh, new TinyPort("0.1.3"));
        PortFolder versions;
        using (File.Open(Path.Combine(Folder, "0.1.3", "manifest.json"), FileMode.Open, FileAccess.ReadWrite, FileShare.Read)) versions = Fresh;
        using (versions.Lock()) versions.CleanUp();                    // at every start of the launcher, a moment later
        Assert.IsTrue(Directory.Exists(Path.Combine(Folder, "0.1.3")));
    }

    [TestMethod]
    public void AManifestStillInUseIsNotRemovedWhileItIsLocked()
    {
        Install(Fresh, new TinyPort("0.1.3"));
        Install(Fresh, new TinyPort("0.1.4"));
        var versions = Fresh;
        using (File.Open(Path.Combine(Folder, "0.1.4", "manifest.json"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        using (versions.Lock()) versions.CleanUp();
        Assert.IsTrue(File.Exists(Path.Combine(Folder, "0.1.4", TinyPort.Program)));
        Assert.IsTrue(File.Exists(Path.Combine(Folder, "0.1.3", TinyPort.Program)));
    }

    [TestMethod]
    public void ATemporaryLockOnTheVersionChoiceProtectsBothInstalls()
    {
        Install(Fresh, new TinyPort("0.1.3"));
        Install(Fresh, new TinyPort("0.1.4"));
        var versions = Fresh;
        using (File.Open(Path.Combine(Folder, "in-use.json"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        using (versions.Lock()) versions.CleanUp();
        Assert.IsTrue(File.Exists(Path.Combine(Folder, "0.1.4", TinyPort.Program)));
        Assert.IsTrue(File.Exists(Path.Combine(Folder, "0.1.3", TinyPort.Program)));
    }

    // ---- a folder with the saves and other things in it
    [TestMethod]
    public async Task ADiscImageBesideTheSavesIsNotCopiedWithThem()
    {
        using var server = new FalseGitHub();
        var places = new Places(root, root);
        var port = new Port(TinyDisc.Game, new GitHub(server.Address, TimeSpan.FromSeconds(1), _ => TimeSpan.Zero), places, new(places.Settings));
        string all = Path.Combine(root, "Everything of the game");
        Directory.CreateDirectory(Path.Combine(all, "card1"));
        File.WriteAllText(Path.Combine(all, "card1", "save"), "mine");
        File.WriteAllBytes(Path.Combine(all, "My disc.iso"), new byte[5_000_000]);
        await Assert.ThrowsAsync<Trouble>(() => port.TakeFolderAsync(all));
        Assert.AreEqual("mine", File.ReadAllText(Path.Combine(all, "card1", "save")));
    }

    [TestMethod]
    public void WhatWindowsDidNotLetGoOfGoesTheNextTime()
    {
        Install(Fresh, new TinyPort("0.1.3"));
        Install(Fresh, new TinyPort("0.1.4"));
        var versions = Fresh;
        using (File.Open(Path.Combine(Folder, "0.1.3", "image", "game.elf"), FileMode.Open, FileAccess.Read, FileShare.Read))   // a virus scanner reads it
        using (versions.Lock()) versions.HasRun("0.1.4");
        for (int i = 0; i < 3; i++) { var next = Fresh; using (next.Lock()) next.CleanUp(); }
        Assert.IsFalse(Directory.Exists(Path.Combine(Folder, "0.1.3")), "it stays until the next time, says the comment");
    }

    [TestMethod]
    public void AnUpdateDoesNotTakeTheRunningVersionAway()
    {
        Install(Fresh, new TinyPort("0.1.2"));
        Install(Fresh, new TinyPort("0.1.3"));                          // plays now for the first time
        using (File.Open(Path.Combine(Folder, "0.1.3", TinyPort.Program), FileMode.Open, FileAccess.Read, FileShare.Read))   // a running program is kept like this
            Install(Fresh, new TinyPort("0.1.4"));                       // "Get it" is there while the game runs
        Assert.IsTrue(File.Exists(Path.Combine(Folder, "0.1.3", "image", "game.elf")), "the running game still has its files");
    }

    [TestMethod]
    public void WhenTheNewVersionIsInUseAProblemWithAnOldFolderIsASentence()
    {
        Install(Fresh, new TinyPort("0.1.2"));
        Install(Fresh, new TinyPort("0.1.3"));
        using (var versions = Fresh.Lock()) { }
        var closed = Directory.CreateDirectory(Path.Combine(Folder, "0.1.1", "closed"));
        var rule = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.ListDirectory, AccessControlType.Deny);
        var rules = closed.GetAccessControl();
        rules.AddAccessRule(rule);
        closed.SetAccessControl(rules);
        try
        {
            Install(Fresh, new TinyPort("0.1.4"));
            Assert.AreEqual("0.1.4", Fresh.Current!.Version);
        }
        finally { rules.RemoveAccessRule(rule); closed.SetAccessControl(rules); }
    }

    [TestMethod]
    public void ADeletedModIsNotRestoredFromTheRemainsOfAnUpdate()
    {
        string folder = Path.Combine(root, "mods"), change = Path.Combine(folder, ".new", "left");
        var old = Directory.CreateDirectory(Path.Combine(change, "old", "moon-jump")).FullName;
        File.WriteAllText(Path.Combine(old, "one.png"), "left open");
        File.WriteAllText(Path.Combine(change, "done"), "");
        new ModFolder(folder, Path.Combine(root, "included")).CleanUp();
        Assert.IsFalse(Path.Exists(Path.Combine(folder, "moon-jump")));
    }
}
