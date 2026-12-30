using System.Diagnostics;
using System.IO.Compression;
using System.Text;

namespace OpenApe.Tests;

[TestClass]
public sealed class ModFolderTests
{
    readonly string home = Directory.CreateTempSubdirectory("open-ape-mods-").FullName;
    string Mods => Path.Combine(home, "mods");
    string Archive => Path.Combine(home, "given.zip");
    ModFolder Folder => new(Mods, Path.Combine(home, "port", "mods"));
    string New => Path.Combine(Mods, ".new");

    [TestCleanup]
    public void Clean() => Directory.Delete(home, true);

    internal static string Zip(string archive, string version = "1.0.0", string wrapper = "", Action<ZipArchive>? add = null)
    {
        using var file = File.Create(archive);
        using var zip = new ZipArchive(file, ZipArchiveMode.Create);
        if (wrapper != "") zip.CreateEntry(wrapper);
        using (var entry = zip.CreateEntry(wrapper + "mod.json").Open())
            entry.Write(Encoding.UTF8.GetBytes(File.ReadAllText(ModFormatTests.Example("mods/moon-jump/mod.json")).Replace("1.0.0", version)));
        add?.Invoke(zip);
        return archive;
    }

    [TestMethod]
    public void OnlyAWholeModCanReplaceOneAndOlderVersionsAsk()
    {
        Folder.Install(Zip(Archive, "2.0.0", "Jump/"));
        var list = ModList.Change(Mods, l => l.Set("moon-jump", "height", "moon"));
        Assert.IsTrue(list.IsOn("moon-jump"));
        Folder.Install(Archive);
        var question = Assert.Throws<MayReplace>(() => Folder.Install(Zip(Archive)));
        Assert.AreEqual("You have version 2.0.0 of “Moon jump”. Replace it with the older version 1.0.0?", $"{question.Message} {question.Advice}");
        Assert.Throws<MayReplace>(() => Folder.Install(Archive, "1.5.0"));
        string installed = Path.Combine(Mods, "moon-jump");
        Assert.AreEqual("2.0.0", ModInfo.In(installed)!.Version.ToString());
        Folder.Install(Archive, question.Token);
        Assert.AreEqual("1.0.0", ModInfo.In(installed)!.Version.ToString());
        Assert.AreEqual("moon", ModList.Read(Path.Combine(Mods, "list.json")).Value("moon-jump", ModInfo.In(installed)!.Settings[1]));
        // The launcher was closed between the two renames.
        Directory.CreateDirectory(Path.Combine(New, "1", "old"));
        Directory.Move(installed, Path.Combine(New, "1", "old", "moon-jump"));
        Directory.CreateDirectory(Path.Combine(New, "1", "unpacked"));
        File.WriteAllText(Path.Combine(New, "1", "unpacked", "half"), "half a mod");
        Folder.CleanUp();
        Assert.IsFalse(Directory.Exists(New));
        Assert.IsTrue(File.Exists(Path.Combine(installed, "mod.json")));
        Directory.CreateDirectory(Path.Combine(home, "port", "mods", "moon-jump"));
        Assert.Throws<Trouble>(() => Folder.Install(Archive));
    }

    [TestMethod]
    public void BadNamesProgramsAndLinksNeverGetOut()
    {
        foreach (string path in new[] { "../outside", "/root", "C:/drive", @"..\back", "folder//hole", "./dot", "x:y", "tail ", "bad.",
            "aux", "a/NUL.txt", "lpt0", "com¹.exe", "con .txt", "zip.zip", new string('a', 201) }
            .Concat("exe dll com scr msi bat cmd ps1 vbs lnk js hta url".Split().Select(ext => "files/program." + ext.ToUpperInvariant())))
        {
            Zip(Archive, add: zip => zip.CreateEntry(path));
            Assert.Throws<Trouble>(() => Folder.Install(Archive), path);
            Assert.IsFalse(Directory.Exists(New), path);
            Assert.IsFalse(Directory.Exists(Path.Combine(Mods, "moon-jump")));
        }
        foreach (var flags in new[] { unchecked((int)0xA1FF0000), (int)FileAttributes.ReparsePoint })
        {
            Zip(Archive, add: zip => zip.CreateEntry("link").ExternalAttributes = flags);
            Assert.Throws<Trouble>(() => Folder.Install(Archive));
        }
        Assert.IsFalse(File.Exists(Path.Combine(Mods, "outside")));
        Assert.IsFalse(File.Exists(Path.Combine(home, "back")));
    }

    [TestMethod]
    public void HugeCountsDuplicatesNestedZipsAndOtherFiles()
    {
        foreach (Action<ZipArchive> add in new Action<ZipArchive>[]
        {
            zip => { zip.CreateEntry("FILE"); zip.CreateEntry("file"); },
            zip => { zip.CreateEntry("Data/one"); zip.CreateEntry("data/two"); },
            zip => { for (int i = 0; i < 20000; i++) zip.CreateEntry($"files/{i}"); },
            zip => { using var nested = new ZipArchive(zip.CreateEntry("hidden").Open(), ZipArchiveMode.Create); nested.CreateEntry("file"); },
            zip => { using var many = zip.CreateEntry("values.json").Open(); many.Write(new byte[(1 << 20) + 1]); },
        })
        {
            Zip(Archive, add: add);
            Assert.Throws<Trouble>(() => Folder.Install(Archive));
            Assert.IsFalse(Directory.Exists(New));
        }
        File.WriteAllText(Archive, "not a zip");
        Assert.Throws<Trouble>(() => Folder.Install(Archive));
        File.WriteAllBytes(Archive, new TinyPort("0.3.0").Archive);
        StringAssert.Contains(Assert.Throws<Trouble>(() => Folder.Install(Archive)).Message, "port itself");
    }

    [TestMethod]
    public void AFalseSizeOrDamagedFileCannotReplaceTheOriginal()
    {
        Folder.Install(Zip(Archive));
        foreach (bool size in new[] { true, false })
        {
            Zip(Archive, "1.1.0", add: zip =>
            {
                using var stream = zip.CreateEntry("file").Open();
                stream.Write(new byte[2 << 20]);
            });
            var bytes = File.ReadAllBytes(Archive);
            int last = bytes.AsSpan().LastIndexOf("PK\x01\x02"u8);
            BitConverter.GetBytes(1).CopyTo(bytes, last + (size ? 24 : 16));
            File.WriteAllBytes(Archive, bytes);
            Assert.Throws<Trouble>(() => Folder.Install(Archive), size ? "size" : "checksum");
            Assert.AreEqual("1.0.0", ModInfo.In(Path.Combine(Mods, "moon-jump"))!.Version.ToString());
        }
    }

    [TestMethod]
    public void RemoveGoesByFolderAndCannotTouchAParentOrAnotherModWithTheSameId()
    {
        var example = Named("golden-net");
        string other = Path.Combine(Mods, example.Id), wrongName = Path.Combine(Mods, "nets");
        Directory.CreateDirectory(other);
        Directory.CreateDirectory(wrongName);
        File.WriteAllText(Path.Combine(wrongName, "mod.json"), "{}");
        ModList.Change(Mods, list => list.Switch(example.Id, true));
        Assert.Throws<Trouble>(() => Folder.Remove(example with { Folder = home }, true));
        Assert.Throws<Trouble>(() => Folder.Remove(example with { Folder = "" }, true));
        Folder.Remove(example with { Folder = wrongName }, true);
        Assert.IsFalse(Directory.Exists(wrongName));
        Assert.IsTrue(Directory.Exists(other));
        Assert.IsTrue(ModList.Read(Path.Combine(Mods, "list.json")).IsOn(example.Id));
    }

    [TestMethod]
    public void OnlyThePortDecidesWhetherAnUnknownSettingFits()
    {
        const string id = "broken-setting-of-an-unknown-kind";
        using (var zip = ZipFile.Open(Archive, ZipArchiveMode.Create))
            zip.CreateEntryFromFile(ModFormatTests.Example($"mods/{id}/mod.json"), "mod.json");
        Assert.AreEqual(id, Folder.Install(Archive).Info.Id);
        Assert.IsTrue(ModList.Read(Path.Combine(Mods, "list.json")).IsOn(id));
        Assert.IsNull(ModInfo.In(Path.Combine(Mods, id)));
    }

    [TestMethod]
    public void WithoutAListThatCanBeReadNoModComesOrGoes()
    {
        string list = Path.Combine(Mods, "list.json"), installed = Path.Combine(Mods, "moon-jump");
        Directory.CreateDirectory(Mods);
        File.WriteAllText(list, "{");
        Zip(Archive);
        foreach (bool isThere in new[] { false, true })
        {
            if (isThere) ZipFile.ExtractToDirectory(Archive, installed);
            var trouble = Assert.Throws<Trouble>(isThere ? () => Folder.Remove(Named("moon-jump"), false) : () => Folder.Install(Archive));
            Assert.AreEqual("Your list of mods cannot be read.", trouble.Message);
            Assert.AreEqual(isThere, File.Exists(Path.Combine(installed, "mod.json")));
            Assert.IsFalse(Directory.Exists(New));
            Assert.AreEqual("{", File.ReadAllText(list));
        }
        Assert.AreEqual("list.old.json", ModList.PutAside(Mods, ModList.Fingerprint(list)));
        File.WriteAllText(list, "[]");
        Assert.AreEqual("list.old-2.json", ModList.PutAside(Mods, ModList.Fingerprint(list)));
        Assert.AreEqual("{", File.ReadAllText(Path.Combine(Mods, "list.old.json")));
        Folder.Remove(Named("moon-jump"), false);
        Assert.IsFalse(Directory.Exists(installed));
    }

    /// <summary>A link to a folder, as makers of mods have it. It needs no special rights.</summary>
    internal static void Link(string link, string target)
    {
        using var make = Process.Start(new ProcessStartInfo("cmd", ["/c", "mklink", "/J", link, target]) { CreateNoWindow = true, RedirectStandardOutput = true })!;
        make.WaitForExit();
        Assert.AreEqual(0, make.ExitCode);
    }

    [TestMethod]
    public void ANewVersionLeavesWhatThePlayerHasChosen()
    {
        ModList List() => ModList.Read(Path.Combine(Mods, "list.json"));
        ModList.Change(Mods, list => list.Switch("shared-menu", true));
        Assert.IsFalse(Folder.Install(Zip(Archive)).IsUpdate);
        Assert.IsTrue(List().IsOn("moon-jump"));
        Assert.AreEqual("moon-jump, shared-menu", string.Join(", ", List().On), "above the one that it needs");
        ModList.Change(Mods, list => list.Switch("moon-jump", false));
        Assert.IsTrue(Folder.Install(Zip(Archive, "1.1.0")).IsUpdate);
        Assert.IsFalse(List().IsOn("moon-jump"));

        // The port asks by itself if the code is another one.
        ModList.Change(Mods, list => list.Switch("moon-jump", true));
        Assert.IsTrue(Folder.Install(Zip(Archive, "1.2.0", add: zip => zip.CreateEntry("code/jump/a.o"))) is { IsUpdate: true, Code: true });
        Assert.IsTrue(List().IsOn("moon-jump"));
        Assert.IsFalse(File.ReadAllText(Path.Combine(Mods, "list.json")).Contains("code_allowed"));

        Folder.Remove(Named("moon-jump"), false);
        Assert.IsTrue(Folder.Install(Archive) is { IsUpdate: false, Code: true });
        Assert.IsFalse(List().IsOn("moon-jump"));
    }

    [TestMethod]
    public void AReadOnlyFileOrALockedRestIsInNobodysWay()
    {
        string installed = Path.Combine(Mods, "moon-jump"), objects = Path.Combine(installed, ".git", "objects", "12");
        for (int i = 0; i < 2; i++)
        {
            Directory.CreateDirectory(objects);
            File.WriteAllText(Path.Combine(installed, "mod.json"), File.ReadAllText(ModFormatTests.Example("mods/moon-jump/mod.json")));
            File.WriteAllText(Path.Combine(objects, "34"), "");
            File.SetAttributes(Path.Combine(objects, "34"), FileAttributes.ReadOnly);
            if (i == 0) Folder.Install(Zip(Archive, "1.1.0"));
            Folder.Remove(Named("moon-jump"), false);
            Assert.IsFalse(Path.Exists(New));
            Assert.IsFalse(Path.Exists(installed));
        }

        string rest = Path.Combine(New, "before", "removed");
        Directory.CreateDirectory(rest);
        using (File.Create(Path.Combine(rest, "held")))
        {
            var folder = Folder;
            folder.Install(Archive);
            Assert.AreEqual("1.1.0", ModInfo.In(installed)!.Version.ToString());
            Assert.AreEqual(New, folder.Rest);
            CollectionAssert.AreEqual(new[] { Path.Combine(New, "before") }, Directory.GetDirectories(New));
        }
        Folder.CleanUp();
        Assert.IsFalse(Path.Exists(New));
    }

    [TestMethod]
    public void AModWithAnOpenFileStaysAsItIs()
    {
        Folder.Install(Zip(Archive, add: zip => zip.CreateEntry("sign.png")));
        string installed = Path.Combine(Mods, "moon-jump");
        using (File.Open(Path.Combine(installed, "sign.png"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            foreach (Action change in new Action[] { () => Folder.Install(Zip(Archive, "2.0.0")), () => Folder.Remove(Named("moon-jump"), false) })
            {
                var trouble = Assert.Throws<Trouble>(change);
                Assert.AreEqual($"Another program is using a file in {installed}. Close it, then try again.", $"{trouble.Message} {trouble.Advice}");
                Assert.AreEqual("1.0.0", ModInfo.In(installed)!.Version.ToString());
                Assert.IsTrue(ModList.Read(Path.Combine(Mods, "list.json")).IsOn("moon-jump"));
                Assert.IsFalse(Path.Exists(New));
            }
        Folder.Install(Archive);
    }

    [TestMethod]
    public void WhileTheGameRunsNothingThatItUsesIsMoved()
    {
        Zip(Archive);
        var playing = new ModFolder(Mods, Path.Combine(home, "port", "mods"), beforeAChange: () => throw new Trouble("The game is using this mod.", "Close the game, then try again."));
        playing.Install(Archive);
        Assert.AreEqual("The game is using this mod.", Assert.Throws<Trouble>(() => playing.Install(Archive)).Message);
        Assert.AreEqual("The game is using this mod.", Assert.Throws<Trouble>(() => playing.Remove(Named("moon-jump"), false)).Message);
        Assert.IsTrue(ModList.Read(Path.Combine(Mods, "list.json")).IsOn("moon-jump"));
        Assert.IsNotNull(ModInfo.In(Path.Combine(Mods, "moon-jump")));
    }

    [TestMethod]
    public void TheFolderOfAModCanBeALink()
    {
        string work = Path.Combine(home, "my work"), link = Path.Combine(Mods, "moon-jump");
        ZipFile.ExtractToDirectory(Zip(Archive, "3.0.0"), work);
        Directory.CreateDirectory(Mods);
        Link(link, work);
        Assert.AreEqual("Moon jump", ModInfo.In(link)?.Name);
        Assert.IsTrue(Folder.CanOpen(Named("moon-jump")));
        Assert.AreEqual("The folder moon-jump is a link to another place.", Assert.Throws<Trouble>(() => Folder.Install(Archive)).Message);
        Folder.Remove(Named("moon-jump"), false);
        Assert.IsFalse(Path.Exists(link));
        Assert.IsTrue(File.Exists(Path.Combine(work, "mod.json")));
    }

    [TestMethod]
    public void AFolderWithoutAModIsNeitherReplacedNorRemoved()
    {
        var mod = Named("moon-jump");
        Directory.CreateDirectory(mod.Folder);
        string mine = Path.Combine(mod.Folder, "mine.txt");
        File.WriteAllText(mine, "mine");
        var trouble = Assert.Throws<Trouble>(() => Folder.Install(Zip(Archive), "damaged"));
        Assert.IsNotInstanceOfType<MayReplace>(trouble);
        Assert.Throws<Trouble>(() => Folder.Remove(mod, false));
        Assert.AreEqual("mine", File.ReadAllText(mine));
    }

    [TestMethod]
    public void ADamagedModCanBeRepairedByAddingItAgain()
    {
        string installed = Path.Combine(Mods, "moon-jump");
        Zip(Archive);
        foreach (string broken in new[] { "", "{" })
        {
            if (Directory.Exists(installed)) Directory.Delete(installed, true);
            Directory.CreateDirectory(installed);
            File.WriteAllText(Path.Combine(installed, "mod.json"), broken);
            var question = Assert.Throws<MayReplace>(() => Folder.Install(Archive));
            Assert.AreEqual("There is a damaged copy of “Moon jump”. Replace it?", $"{question.Message} {question.Advice}");
            Folder.Install(Archive, question.Token);
            Assert.IsNotNull(ModInfo.In(installed));
        }
        File.WriteAllText(Path.Combine(installed, "mod.json"), File.ReadAllText(ModFormatTests.Example("mods/smallest/mod.json")));
        Assert.AreEqual("The folder moon-jump belongs to another mod.", Assert.Throws<Trouble>(() => Folder.Install(Archive)).Message);
    }

    [TestMethod]
    public void AnotherWindowIsCalledWhatItIs()
    {
        Zip(Archive);
        Directory.CreateDirectory(Mods);
        foreach (string file in new[] { ".install", "list.json" })
            using (Files.TakeTurn(Path.Combine(Mods, file)))
                Assert.AreEqual("Another window of Open-Ape is changing your mods.", Assert.Throws<Trouble>(() => Folder.Install(Archive)).Message);
        Folder.Install(Archive);
    }

    [TestMethod]
    public void OnlyTheListOfThePortSaysWhatIsPartOfIt()
    {
        var release = Manifest.Read(new TinyPort("0.3.0", more: new() { ["mods/shipped/mod.json"] = "{}"u8.ToArray() }).List, TinyPort.Name);
        string included = Path.Combine(home, "port", "mods");
        Directory.CreateDirectory(Path.Combine(included, "moon-jump"));
        var folder = new ModFolder(Mods, included, release);
        folder.Install(Zip(Archive));
        Assert.IsTrue(folder.CanOpen(Named("moon-jump", Path.Combine(included, "moon-jump"))));
        File.WriteAllText(Archive, "");
        using (var zip = new ZipArchive(File.Create(Archive), ZipArchiveMode.Create))
        using (var entry = zip.CreateEntry("mod.json").Open())
            entry.Write(Encoding.UTF8.GetBytes(File.ReadAllText(ModFormatTests.Example("mods/moon-jump/mod.json")).Replace("\"moon-jump\"", "\"shipped\"")));
        Assert.AreEqual("This one is part of the port already.", Assert.Throws<Trouble>(() => folder.Install(Archive)).Message);
    }

    [TestMethod]
    public async Task AReaderOfTheListNeverSeesHalfOfIt()
    {
        ModList.Change(Mods, list => list.Switch("moon-jump", true));
        string file = Path.Combine(Mods, "list.json"), before = File.ReadAllText(file);
        // As the port opens it. The change waits until it is done.
        Task<ModList> change;
        using (var reader = new StreamReader(File.Open(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)))
        {
            change = Task.Run(() => ModList.Change(Mods, list => list.Switch("moon-jump", false)));
            await Task.Delay(100);
            Assert.AreEqual(before, reader.ReadToEnd());
        }
        await change;
        Assert.IsFalse(ModList.Read(file).IsOn("moon-jump"));
        Assert.HasCount(1, Directory.GetFiles(Mods));
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void ALinkedParentCannotTurnCardsIntoARemovableMod(bool linkedMods)
    {
        string real = Directory.CreateDirectory(Path.Combine(home, "player")).FullName;
        string link = Path.Combine(home, "alias");
        Link(link, real);
        string cards = Path.Combine(linkedMods ? real : link, "cards");
        string mods = linkedMods ? link : real;
        string saved = Path.Combine(Directory.CreateDirectory(cards).FullName, "save");
        File.WriteAllText(saved, "mine");
        var folder = new ModFolder(mods, Path.Combine(home, "included"), saves: new ModSaves(cards));
        var mod = Named("cards", Path.Combine(mods, "cards"));
        Assert.Throws<Trouble>(() => folder.Remove(mod, false));
        Assert.AreEqual("mine", File.ReadAllText(saved));

        // Removing a final link removes just that link, even if it points at the saves.
        var shortcut = Named("shortcut", Path.Combine(mods, "shortcut"));
        Link(shortcut.Folder, cards);
        folder.Remove(shortcut, false);
        Assert.IsFalse(Directory.Exists(shortcut.Folder));
        Assert.AreEqual("mine", File.ReadAllText(saved));
        Directory.Delete(link);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void InstallingAModProtectsCardsInEitherWorkFolder(bool besidePort)
    {
        string included = Path.Combine(home, "port", "mods");
        string cards = Path.Combine(besidePort ? included : Mods, ".new", "cards");
        string note = Path.Combine(Directory.CreateDirectory(Path.Combine(cards, "card1")).FullName, "note");
        File.WriteAllText(note, "keep");
        var folder = new ModFolder(Mods, included, saves: new ModSaves(cards));
        try { Assert.Throws<Trouble>(() => folder.Install(Zip(Archive))); }
        finally { Assert.AreEqual("keep", File.ReadAllText(note)); }
        Assert.IsFalse(Directory.Exists(Path.Combine(Mods, "moon-jump")));
    }

    [TestMethod]
    [DataRow("cards/card1", "remove")]
    [DataRow("cards with mods/card2", "update")]
    [DataRow("cards/card1/only", "remove")]
    [DataRow("cards/card2", "cleanup")]
    [DataRow("cards before mods/2026-12-01 12-00-00/card2", "cleanup")]
    [DataRow("cards before mods/2026-12-01 12-00-00 put back/card1", "remove")]
    [DataRow("cards before mods/whole/card1/only", "update")]
    public void AModChangeCannotDeleteALinkedSave(string entry, string operation)
    {
        Folder.Install(Zip(Archive));
        var mod = Named("moon-jump");
        var folder = new ModFolder(Mods, Path.Combine(home, "port", "mods"), saves: new ModSaves(Path.Combine(home, "cards")));
        string link = Path.GetFullPath(Path.Combine(home, entry));
        Directory.CreateDirectory(Path.GetDirectoryName(link)!);
        string target = Directory.CreateDirectory(Path.Combine(operation == "cleanup" ? New : mod.Folder, "slot")).FullName;
        File.WriteAllText(Path.Combine(target, "note"), "keep");
        Link(link, target);
        Action change = operation switch
        {
            "cleanup" => folder.CleanUp,
            "update" => () => folder.Install(Zip(Archive, "2.0.0")),
            _ => () => folder.Remove(mod, false),
        };
        try { StringAssert.Contains(Assert.Throws<Trouble>(change).Advice, "saves"); }
        finally
        {
            bool kept = File.Exists(Path.Combine(link, "note")) && File.ReadAllText(Path.Combine(link, "note")) == "keep";
            Directory.Delete(link);
            Assert.IsTrue(kept, "The linked save must remain readable.");
        }
        Assert.AreEqual("1.0.0", ModInfo.In(mod.Folder)!.Version.ToString());
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void ALinkInsideAModMattersOnlyWhenASaveNeedsIt(bool throughMod)
    {
        Folder.Install(Zip(Archive));
        var mod = Named("moon-jump");
        string cards = Path.Combine(home, "cards"), slot = Directory.CreateDirectory(Path.Combine(cards, "card1")).FullName;
        string elsewhere = Path.Combine(home, "elsewhere"), via = Path.Combine(mod.Folder, "via");
        Directory.CreateDirectory(Path.Combine(elsewhere, "data"));
        Link(via, elsewhere);
        Link(Path.Combine(slot, "save"), Path.Combine(throughMod ? via : elsewhere, "data"));
        string note = Path.Combine(slot, "save", "note");
        File.WriteAllText(note, "keep");
        var folder = new ModFolder(Mods, Path.Combine(home, "port", "mods"), saves: new ModSaves(cards));
        try
        {
            if (throughMod) Assert.Throws<Trouble>(() => folder.Remove(mod, false));
            else folder.Remove(mod, false);
            Assert.AreEqual("keep", File.ReadAllText(note));
            Assert.AreEqual(throughMod, Directory.Exists(mod.Folder));
        }
        finally
        {
            Directory.Delete(Path.Combine(slot, "save"));
            if (Files.IsLink(via)) Directory.Delete(via);
        }
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void RestoreReconnectsTheSlotBeforeCheckingWhatCanGo(bool dependsOnRest)
    {
        Folder.Install(Zip(Archive));
        string mod = Named("moon-jump").Folder, cards = Directory.CreateDirectory(Path.Combine(home, "cards")).FullName;
        string data = Path.Combine(mod, "data"), slot = Path.Combine(cards, "card1");
        if (dependsOnRest) Link(data, Directory.CreateDirectory(Path.Combine(New, "other", "target")).FullName);
        else Directory.CreateDirectory(data);
        Link(slot, data);
        string note = Path.Combine(slot, "note");
        File.WriteAllText(note, "keep");
        string old = Directory.CreateDirectory(Path.Combine(New, "prior", "old")).FullName;
        Directory.Move(mod, Path.Combine(old, "moon-jump"));
        Assert.IsFalse(File.Exists(note));
        var folder = new ModFolder(Mods, Path.Combine(home, "port", "mods"), saves: new ModSaves(cards));
        try
        {
            if (dependsOnRest) Assert.Throws<Trouble>(folder.CleanUp);
            else folder.CleanUp();
            Assert.AreEqual("keep", File.ReadAllText(note));
            Assert.AreEqual("1.0.0", ModInfo.In(mod)!.Version.ToString());
            Assert.AreEqual(dependsOnRest, Directory.Exists(New));
        }
        finally
        {
            Directory.Delete(slot);
            if (Files.IsLink(data)) Directory.Delete(data);
        }
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void RecoveryLeavesAnOldModWhereItIsIfNeededOrInDoubt(bool slotUsesOld)
    {
        Folder.Install(Zip(Archive));
        string mod = Named("moon-jump").Folder, cards = Directory.CreateDirectory(Path.Combine(home, "cards")).FullName;
        string old = Directory.CreateDirectory(Path.Combine(New, "prior", "old")).FullName;
        string previous = Path.Combine(old, "moon-jump"), slot = Path.Combine(cards, "card2");
        Directory.Move(mod, previous);
        if (slotUsesOld) Link(slot, previous);
        else Directory.CreateDirectory(mod);  // neither an absent destination nor a completed replacement
        var folder = new ModFolder(Mods, Path.Combine(home, "port", "mods"), saves: new ModSaves(cards));
        try
        {
            if (slotUsesOld) Assert.Throws<Trouble>(folder.CleanUp);
            else folder.CleanUp();
            Assert.AreEqual("1.0.0", ModInfo.In(slotUsesOld ? slot : previous)!.Version.ToString());
            Assert.IsNull(ModInfo.In(mod));
        }
        finally { if (slotUsesOld) Directory.Delete(slot); }
    }

    [TestMethod]
    public void OnlyPlayerWorkCanPutAModBackInThePlayerFolder()
    {
        string port = Path.Combine(home, "port", "mods", ".new");
        string prior = Directory.CreateDirectory(Path.Combine(port, "a1b2c3d4", "old", "smallest")).FullName;
        File.Copy(ModFormatTests.Example("mods/smallest/mod.json"), Path.Combine(prior, "mod.json"));
        File.WriteAllText(Path.Combine(port, "keep.txt"), "mine");
        Folder.Install(Zip(Archive));
        Assert.IsFalse(Directory.Exists(Path.Combine(Mods, "smallest")));
        Assert.IsTrue(File.Exists(Path.Combine(prior, "mod.json")));
        Assert.AreEqual("mine", File.ReadAllText(Path.Combine(port, "keep.txt")));
    }

    [TestMethod]
    public void AWholeReplacementStillCountsWhenTheOldVersionIsBusy()
    {
        Folder.Install(Zip(Archive));
        string place = Path.Combine(Mods, "moon-jump");
        string old = Directory.CreateDirectory(Path.Combine(New, "a1b2c3d4", "old")).FullName;
        string held = Path.Combine(old, "moon-jump");
        Directory.Move(place, held);
        Directory.CreateDirectory(place);
        string manifest = Path.Combine(held, "mod.json");
        File.Copy(manifest, Path.Combine(place, "mod.json"));
        using (File.OpenRead(manifest))
        {
            Folder.CleanUp();
            Assert.IsTrue(File.Exists(Path.Combine(New, "a1b2c3d4", "done")));
            Folder.Remove(Named("moon-jump"), false);
        }
        Folder.CleanUp();
        Assert.IsFalse(Directory.Exists(place));
        Assert.IsFalse(Directory.Exists(New));
        Assert.IsFalse(ModList.Read(Path.Combine(Mods, ModList.FileName)).IsOn("moon-jump"));
    }

    [TestMethod]
    [DataRow(".install")]
    [DataRow("list.json")]
    public void AModLockMustNeverFollowALink(string name)
    {
        string target = Directory.CreateDirectory(Path.Combine(home, "other")).FullName;
        Directory.CreateDirectory(Mods);
        string link = Path.Combine(Mods, name + ".saving");
        Link(link, target);
        try
        {
            Assert.Throws<Trouble>(() => Folder.Install(Zip(Archive)));
            Assert.IsTrue(Files.IsLink(link));
            Assert.IsTrue(Directory.Exists(target));
        }
        finally { Directory.Delete(link); }
    }

    // As the port reports it.
    Mod Named(string id, string? folder = null) =>
        ModCheck.Read(File.ReadLines(ModFormatTests.Example("check/good-every-state.txt"))).Mods[6] with { Id = id, Folder = folder ?? Path.Combine(Mods, id) };
}
