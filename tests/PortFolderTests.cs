using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json.Nodes;

namespace OpenApe.Tests;

/// <summary>The list of files of a version, unpacking, and which version is in use.</summary>
[TestClass]
public sealed class PortFolderTests
{
    readonly string root = Directory.CreateTempSubdirectory("open-ape-test-").FullName;

    [TestCleanup]
    public void Clean() => Directory.Delete(root, recursive: true);

    string Folder => Path.Combine(root, "ports", TinyPort.Name);

    // As after a new start of the launcher.
    PortFolder Fresh => new(Folder, TinyPort.Name);

    string Archive(TinyPort port)
    {
        var file = Path.Combine(root, port.ArchiveName);
        File.WriteAllBytes(file, port.Archive);
        return file;
    }

    PortFolder Install(TinyPort port, Manifest? promised = null, bool isTest = false)
    {
        var versions = Fresh;
        using (versions.Lock()) versions.Install(Archive(port), promised, isTest, new(), CancellationToken.None);
        return versions;
    }

    string[] Folders => [.. Directory.GetDirectories(Folder).Select(f => Path.GetFileName(f)!).Order()];

    Trouble Fails(TinyPort port, string what, Manifest? promised = null)
    {
        var before = Fresh.Current?.Version;
        var trouble = Assert.ThrowsExactly<Trouble>(() => Install(port, promised));
        Assert.AreEqual(what, trouble.Message);
        Assert.AreEqual(before, Fresh.Current?.Version, "the version in use");
        return trouble;
    }

    [TestMethod]
    public void VersionsAreInOrder()
    {
        string[] order = ["0.1.0-alpha", "0.1.0-alpha.1", "0.1.0-alpha.beta", "0.1.0-beta", "0.1.0-beta.2", "0.1.0-beta.11", "0.1.0-rc.1", "0.1.0", "0.1.1", "0.2.0", "0.10.0", "1.0.0"];
        for (int i = 0; i < order.Length; i++)
            for (int j = 0; j < order.Length; j++)
                Assert.AreEqual(i.CompareTo(j), Math.Sign(PortVersion.From(order[i])!.CompareTo(PortVersion.From(order[j]))), $"{order[i]} and {order[j]}");
        foreach (var version in order) Assert.AreEqual(version, PortVersion.From(version)!.ToString());
        foreach (var wrong in new[] { "", "1", "1.2", "1.2.3.4", "v1.2.3", "1.2.3-", "1.2.3-a.", "1.2.3/..", "..", "1.2.3 ", "1.2.3\n", "99999999999.1.1", null })
            Assert.IsNull(PortVersion.From(wrong), wrong);
    }

    [TestMethod]
    [DataRow("..\\\\outside.dll")]
    [DataRow("../outside.dll")]
    [DataRow("image/../../outside.dll")]
    [DataRow("/outside.dll")]
    [DataRow("C:/outside.dll")]
    [DataRow("C:outside.dll")]
    [DataRow("a.dll:hidden")]
    [DataRow("a//b.dll")]
    [DataRow("nul")]
    [DataRow("COM1.txt")]
    [DataRow("image/con.elf")]
    [DataRow("a.dll.")]
    [DataRow("a.dll ")]
    [DataRow("manifest.json")]
    [DataRow("example-PORT.exe")]  // the program once more
    [DataRow("")]
    public void NamesThatLeadElsewhereAreRefused(string path)
    {
        var port = new TinyPort("0.1.0", list => list["files"]!.AsArray().Add(new JsonObject { ["path"] = path.Replace("\\\\", "\\"), ["size"] = 1, ["sha256"] = new string('0', 64) }));
        Assert.AreEqual("The list of files of this version is damaged.", Assert.ThrowsExactly<Trouble>(() => Manifest.Read(port.List, TinyPort.Name)).Message);
    }

    [TestMethod]
    [DataRow("name", "\"another-port\"")]
    [DataRow("version", "\"..\"")]
    [DataRow("version", "null")]
    [DataRow("source", "\"file:///C:/Windows/System32/calc.exe\"")]
    [DataRow("source", "\"calc.exe\"")]
    [DataRow("program", "\"cmd.exe\"")]
    [DataRow("program", "\"image/game.elf\"")]
    [DataRow("files", "[]")]
    [DataRow("files", "[null]")]
    [DataRow("files", "[{\"path\":\"example-port.exe\",\"size\":-1,\"sha256\":\"\"}]")]
    [DataRow("files", "{}")]
    [DataRow("discs", "null")]
    [DataRow("archive", "{\"name\":\"../x.zip\",\"size\":1,\"sha256\":\"\"}")]
    [DataRow("format", "\"one\"")]
    public void NonsenseInTheListIsRefused(string name, string value)
    {
        var port = new TinyPort("0.1.0", list => list[name] = JsonNode.Parse(value));
        Assert.AreEqual("The list of files of this version is damaged.", Assert.ThrowsExactly<Trouble>(() => Manifest.Read(port.List, TinyPort.Name)).Message);
    }

    [TestMethod]
    public void ListMayHaveMoreThanThisLauncherKnows()
    {
        byte[] list = [0xEF, 0xBB, 0xBF, .. new TinyPort("0.1.0", list => list["mood"] = "good").List];  // and the mark of an editor
        Assert.AreEqual("0.1.0", Manifest.Read(list, TinyPort.Name).Version);
        foreach (var text in new[] { "", "null", "[]", "5", "{", "{}" })
            Assert.AreEqual("The list of files of this version is damaged.", Assert.ThrowsExactly<Trouble>(() => Manifest.Read(Encoding.UTF8.GetBytes(text), TinyPort.Name)).Message);
    }

    [TestMethod]
    public void VersionIsUnpackedAndInUse()
    {
        Assert.IsNull(Fresh.Current);
        var port = new TinyPort("0.1.0");
        Install(port, Manifest.Read(port.List, TinyPort.Name));
        var versions = Fresh;
        Assert.AreEqual("0.1.0", versions.Current!.Version);
        Assert.IsNull(versions.Before);
        Assert.IsNull(versions.Missing);
        Assert.AreEqual(Path.Combine(Folder, "0.1.0", TinyPort.Program), versions.Program);
        foreach (var (path, content) in port.Files)
            CollectionAssert.AreEqual(content, File.ReadAllBytes(Path.Combine(Folder, "0.1.0", path)), path);
        CollectionAssert.AreEqual(new[] { "0.1.0" }, Folders);
    }

    [TestMethod]
    public void VersionBeforeStaysUntilTheNewOneHasRun()
    {
        Install(new TinyPort("0.1.0"));
        Install(new TinyPort("0.2.0"));
        var versions = Fresh;
        Assert.AreEqual("0.2.0", versions.Current!.Version);
        Assert.AreEqual("0.1.0", versions.Before!.Version);
        versions.HasRun("0.1.0");  // it was still running when the new one came
        Assert.AreEqual("0.1.0", Fresh.Before?.Version);

        // The version between has never run, so the one that has stays.
        versions = Install(new TinyPort("0.3.0"));
        Assert.AreEqual("0.1.0", versions.Before!.Version);
        CollectionAssert.AreEqual(new[] { "0.1.0", "0.3.0" }, Folders);

        versions.HasRun("0.3.0");
        Assert.IsNull(Fresh.Before);
        CollectionAssert.AreEqual(new[] { "0.3.0" }, Folders);
    }

    [TestMethod]
    public void WayBackToTheVersionBefore()
    {
        Install(new TinyPort("0.1.0"));
        Install(new TinyPort("0.2.0"));
        Fresh.GoBack();
        Assert.AreEqual("0.1.0", Fresh.Current!.Version);
        Assert.IsNull(Fresh.Before);
        CollectionAssert.AreEqual(new[] { "0.1.0" }, Folders);
    }

    [TestMethod]
    public void SameVersionAgainRepairsIt()
    {
        Install(new TinyPort("0.1.0"));
        File.Delete(Path.Combine(Folder, "0.1.0", "image", "game.elf"));
        Assert.AreEqual("image/game.elf", Fresh.Missing);
        Install(new TinyPort("0.1.0"));
        Assert.IsNull(Fresh.Missing);
        Assert.IsNull(Fresh.Before);
    }

    [TestMethod]
    public void SavesInTheFolderOfAVersionAreNotDeleted()
    {
        Install(new TinyPort("0.1.0"));
        var save = Path.Combine(Folder, "0.1.0", "cards", "card1", "save");  // somebody has started the program by hand
        Directory.CreateDirectory(Path.GetDirectoryName(save)!);
        File.WriteAllText(save, "hours of work");
        Install(new TinyPort("0.2.0"));
        Fresh.HasRun("0.2.0");
        Assert.IsTrue(File.Exists(save));
        Assert.AreEqual("0.2.0", Fresh.Current!.Version);

        // Also not when the same version comes once more.
        Install(new TinyPort("0.1.0"));
        Assert.AreEqual("hours of work", File.ReadAllText(save));
        Assert.AreEqual("0.1.0", Fresh.Current!.Version);
        CollectionAssert.AreEqual(new[] { "0.1.0", "0.2.0" }, Folders);
    }

    [TestMethod]
    public void WhatAnInterruptedTryHasLeftIsNoTrouble()
    {
        Install(new TinyPort("0.1.0"));
        foreach (var name in new[] { "new", "old" })
        {
            Directory.CreateDirectory(Path.Combine(Folder, name));
            File.Copy(Path.Combine(Folder, "0.1.0", "manifest.json"), Path.Combine(Folder, name, "manifest.json"));
            File.WriteAllText(Path.Combine(Folder, name, TinyPort.Program), "half a file");
        }
        var part = Fresh.FileFor(new PortArchive("x.zip", 5, new string('a', 64)));
        File.WriteAllText(part, "half");
        Fresh.CleanUp();
        CollectionAssert.AreEqual(new[] { "0.1.0", "download" }, Folders);
        Assert.IsTrue(File.Exists(part), "the next try goes on from there");

        File.WriteAllText(Path.Combine(Folder, "in-use.json"), "{ \"version\": ");
        Assert.AreEqual("0.1.0", Fresh.Current!.Version);
        Install(new TinyPort("0.2.0"));
        CollectionAssert.AreEqual(new[] { "0.1.0", "0.2.0" }, Folders);
    }

    [TestMethod]
    public void DamagedFilesAreFound()
    {
        Install(new TinyPort("0.1.0"));
        const string end = " is damaged.";
        Fails(new TinyPort("0.2.0", others: new() { ["image/game.elf"] = [1, 2, 3] }), "image/game.elf" + end);
        Fails(new TinyPort("0.2.0", others: new() { ["image/game.json"] = "[]"u8.ToArray() }), "image/game.json" + end);
        Fails(new TinyPort("0.2.0", others: new() { ["image/game.json"] = "{ }"u8.ToArray() }), "image/game.json" + end);
        Fails(new TinyPort("0.2.0", others: new() { ["image/game.json"] = null }), "The archive" + end);
        Fails(new TinyPort("0.2.0", others: new() { ["surprise.dll"] = [1] }), "The archive" + end);
        Fails(new TinyPort("0.2.0", others: new() { ["image/game.json"] = null, ["../outside.dll"] = [1] }), "image/game.json" + end);
        Assert.IsFalse(File.Exists(Path.Combine(root, "ports", "outside.dll")));
        // Another archive than the one that the release promises.
        Fails(new TinyPort("0.2.0"), "The archive" + end, Manifest.Read(new TinyPort("0.3.0").List, TinyPort.Name));
    }

    [TestMethod]
    public void OtherFilesAreNoPorts()
    {
        foreach (var content in new[] { [], new byte[5000], new TinyPort("0.1.0", others: new() { ["manifest.json"] = null }).Archive })
        {
            var file = Path.Combine(root, "something.zip");
            File.WriteAllBytes(file, content);
            Assert.AreEqual("This file is not an archive of example-port.", Assert.ThrowsExactly<Trouble>(() => PortFolder.ManifestIn(file, TinyPort.Name)).Message);
        }
        Assert.AreEqual("Windows cannot read this file.", Assert.ThrowsExactly<Trouble>(() => PortFolder.ManifestIn(Path.Combine(root, "gone.zip"), TinyPort.Name)).Message);
        Assert.ThrowsExactly<NewerFormat>(() => Install(new TinyPort("0.4.0", list => list["format"] = 2)));
    }

    [TestMethod]
    public void NoSpace()
    {
        // No drive has so much, and nothing is written before that is clear.
        var big = new TinyPort("0.2.0");
        var trouble = Assert.ThrowsExactly<Trouble>(() => Fresh.CheckSpace(1L << 60));
        StringAssert.StartsWith(trouble.Message, "There is not enough space on drive ");
        StringAssert.EndsWith(trouble.Advice, " MB. Make some space, then try again.");
        // The drive can also fill up on the way. Windows then says one of these.
        foreach (int code in new[] { 112, 39 })
            StringAssert.StartsWith(Trouble.WithFiles(new IOException("full", unchecked((int)0x80070000) | code), root).Message, "There is not enough space on drive ");
    }

    [TestMethod]
    public void NoRightToWrite()
    {
        var parent = Directory.CreateDirectory(Path.Combine(root, "ports"));
        var rule = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.CreateDirectories | FileSystemRights.CreateFiles, AccessControlType.Deny);
        var rules = parent.GetAccessControl();
        rules.AddAccessRule(rule);
        parent.SetAccessControl(rules);
        try
        {
            var trouble = Assert.ThrowsExactly<Trouble>(() => Install(new TinyPort("0.1.0")));
            Assert.AreEqual($"Windows does not let the launcher write into {Folder}.", trouble.Message);
        }
        finally
        {
            rules.RemoveAccessRule(rule);
            parent.SetAccessControl(rules);
        }
    }

    [TestMethod]
    public void VirusScannerTakesTheProgramAway()
    {
        // Something that deletes the program as soon as it can, as a scanner does.
        using var stop = new CancellationTokenSource();
        var victim = Path.Combine(Folder, "new", TinyPort.Program);
        var scanner = Task.Run(() =>
        {
            while (!stop.IsCancellationRequested)
                try { if (File.Exists(victim)) { File.Delete(victim); return; } } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        });
        // Large enough that the scanner is done before the files are compared.
        var port = new TinyPort("0.1.0", more: Enumerable.Range(0, 40).ToDictionary(i => $"data/{i}", _ => new byte[200_000]));
        var trouble = Fails(port, "example-port.exe is gone again right after it was put in place.");
        StringAssert.StartsWith(trouble.Advice, "A virus scanner has probably taken it away.");
        stop.Cancel();
        scanner.Wait();
        // Some refuse to open the file instead of deleting it.
        foreach (int code in new[] { 225, 226 })
            StringAssert.StartsWith(Trouble.WithFiles(new IOException("virus", unchecked((int)0x80070000) | code), root).Advice, "A virus scanner");
    }

    [TestMethod]
    public void TheFileForLinuxMayBeGone()
    {
        const string name = TinyPort.Name + "-wine.exe";
        // Taken away while the file after it is unpacked, which is large enough for that.
        using var stop = new CancellationTokenSource();
        var victim = Path.Combine(Folder, "new", name);
        var scanner = Task.Run(() =>
        {
            while (!stop.IsCancellationRequested)
                try { if (File.Exists(victim)) { File.Delete(victim); return true; } } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            return false;
        });
        var versions = Install(new TinyPort("0.1.0", more: new() { [name] = [1, 2, 3], ["data/large"] = new byte[8_000_000] }));
        stop.Cancel();
        Assert.IsTrue(scanner.Result, "the file was there and was taken away");
        Assert.IsFalse(File.Exists(Path.Combine(Folder, "0.1.0", name)));
        Assert.IsNull(versions.Missing);

        // Nobody takes it away: then it is there, and may go later. The other files may not.
        versions = Install(new TinyPort("0.1.1", more: new() { [name] = [1, 2, 3] }));
        File.Delete(Path.Combine(Folder, "0.1.1", name));
        Assert.IsNull(versions.Missing);
        File.Delete(Path.Combine(Folder, "0.1.1", "image", "game.elf"));
        Assert.AreEqual("image/game.elf", versions.Missing);

        // A wrong one is still a damaged archive.
        Fails(new TinyPort("0.2.0", others: new() { [name] = [3, 2, 1] }, more: new() { [name] = [1, 2, 3] }), name + " is damaged.");
    }

    [TestMethod]
    public void OnlyOneLauncherAtATime()
    {
        using var first = Fresh.Lock();
        Assert.AreEqual("Another window of Open-Ape is putting the port in place.", Assert.ThrowsExactly<Trouble>(() => Fresh.Lock()).Message);
        first.Dispose();
        Fresh.Lock().Dispose();
    }

    [TestMethod]
    public void EveryTroubleIsTwoPlainSentences()
    {
        foreach (var e in new Exception[] { new IOException("Something."), new IOException("used", unchecked((int)0x80070020)), new UnauthorizedAccessException(), new DirectoryNotFoundException("Gone") })
        {
            var trouble = Trouble.WithFiles(e, @"C:\Some folder");
            Assert.EndsWith(".", trouble.Message);
            Assert.EndsWith(".", trouble.Advice);
            Assert.DoesNotContain("..", trouble.Message);
        }
    }
}
