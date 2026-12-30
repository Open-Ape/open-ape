using System.IO.Compression;
using System.Text;

namespace OpenApe.Tests;

/// <summary>What people really give to the window: zips of many programs, things that are no mod, and files that want to do harm.</summary>
[TestClass]
public sealed class ModArchiveTests
{
    readonly string home = Directory.CreateTempSubdirectory("open-ape-zips-").FullName;
    string Mods => Path.Combine(home, "mods");
    string Archive => Path.Combine(home, "given.zip");
    string Installed => Path.Combine(Mods, "moon-jump");

    [TestCleanup]
    public void Clean() => Directory.Delete(home, true);

    static readonly byte[] Description = File.ReadAllBytes(ModFormatTests.Example("mods/moon-jump/mod.json"));
    static readonly byte[] Small = "not much"u8.ToArray();

    byte[] Zip(params (string Name, byte[] Content)[] files) => Zip(null, files);

    byte[] Zip(Encoding? names, params (string Name, byte[] Content)[] files)
    {
        using var bytes = new MemoryStream();
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Create, true, names))
            foreach (var (name, content) in files)
                using (var entry = zip.CreateEntry(name).Open()) entry.Write(content);
        File.WriteAllBytes(Archive, bytes.ToArray());
        return bytes.ToArray();
    }

    // What the player reads, or nothing if the mod is in its place now.
    string Added(string? file = null)
    {
        try { new ModFolder(Mods, Path.Combine(home, "none")).Install(file ?? Archive); }
        catch (Trouble e)
        {
            Assert.EndsWith(".", e.Message);
            Assert.EndsWith(".", e.Advice);
            Assert.IsFalse(Path.Exists(Path.Combine(Mods, ".new")), e.Message);
            return $"{e.Message} {e.Advice}";
        }
        return "";
    }

    [TestMethod]
    public void ModsPackedByEveryProgramAreTaken()
    {
        var dos = CodePagesEncodingProvider.Instance.GetEncoding(437);
        foreach (var (what, names, files) in new (string, Encoding?, (string, byte[])[])[]
        {
            ("Finder", null, [("Moon Jump/", []), ("Moon Jump/mod.json", Description), ("Moon Jump/.DS_Store", Small), ("__MACOSX/Moon Jump/._mod.json", Small), ("Moon Jump/ä.txt", Small)]),
            ("Finder, without a folder around it", null, [("mod.json", Description), (".DS_Store", Small), ("__MACOSX/", []), ("__MACOSX/._mod.json", Small), ("ä.txt", Small)]),
            ("Explorer", dos, [("Moon Jump/mod.json", Description), ("Moon Jump/Thumbs.db", Small), ("Moon Jump/desktop.ini", Small), ("Moon Jump/ä.txt", Small)]),
            ("PowerShell 5.1", null, [(@"Moon Jump\mod.json", Description), (@"Moon Jump\ä.txt", Small)]),
            ("things beside the folder", null, [("README.txt", Small), ("Thumbs.db", Small), ("desktop.ini", Small), ("Moon Jump/mod.json", Description), ("Moon Jump/ä.txt", Small)]),
            ("three folders around it", null, [("a/b/c/mod.json", Description), ("a/b/c/ä.txt", Small)]),
            ("capitals", null, [("MOD.JSON", Description), ("ä.txt", Small)]),
            ("the list of another mod manager", null, [("mod.json", Description), ("manifest.json", "{\"program\":\"a.exe\"}"u8.ToArray()), ("ä.txt", Small)]),
            ("a mod.json further down", null, [("Moon Jump/mod.json", Description), ("Moon Jump/source/old/mod.json", Small), ("Moon Jump/ä.txt", Small)]),
        })
        {
            Zip(names, files);
            Assert.AreEqual(Given.Mod, ModArchive.Look(Archive), what);
            Assert.AreEqual("", Added(), what);
            CollectionAssert.Contains(Directory.GetFiles(Installed), Path.Combine(Installed, "mod.json"), what);
            Assert.AreEqual("not much", File.ReadAllText(Path.Combine(Installed, "ä.txt")), what);
            foreach (string name in new[] { "README.txt", "Thumbs.db", "desktop.ini", ".DS_Store", "__MACOSX", "Moon Jump" })
                Assert.IsFalse(Path.Exists(Path.Combine(Installed, name)), $"{what}: {name}");
        }
    }

    // Changes the same field in front of the file and in the directory.
    static byte[] With(byte[] zip, int field, ushort value)
    {
        var bytes = (byte[])zip.Clone();
        BitConverter.TryWriteBytes(bytes.AsSpan(field), value);
        BitConverter.TryWriteBytes(bytes.AsSpan(bytes.AsSpan().IndexOf("PK\x01\x02"u8) + field + 2), value);
        return bytes;
    }

    [TestMethod]
    public void EveryReasonHasAnAnswerOfItsOwn()
    {
        const string noMod = "There is no mod for this game in this file. Mods for emulators and for other ports do not work here.";
        const string damaged = "This zip is damaged. Download it again.", unknown = "Open-Ape cannot open this kind of zip. Unpack it and make a new zip of its folder.";
        const string onlyZip = "Open-Ape can only open .zip files. Unpack this one, make a zip of its folder, and add that.";
        var good = Zip(("mod.json", Description), ("pictures/sign.png", Convert.FromBase64String(string.Concat(Enumerable.Range(0, 300).Select(i => TinyPort.Sum([(byte)i, (byte)(i >> 8)]))))));
        var wrong = (byte[])good.Clone();
        wrong[^2000] ^= 4;
        byte[] Text(string text) => Encoding.UTF8.GetBytes(text);
        byte[] Changed(string from, string to) => Text(Encoding.UTF8.GetString(Description).Replace(from, to));

        foreach (var (bytes, answer) in new (byte[], string)[]
        {
            ([], noMod), (Text("something else"), noMod), (Zip(("notes.txt", Small)), noMod), (Zip(("mod.json", "{\"name\":\"Another program\"}"u8.ToArray())), noMod),
            (good[..^900], damaged), (good[..3000], damaged), (wrong, damaged), ([.. good, .. Small], damaged),
            (With(good, 6, 1), "This zip has a password. Ask its author for one without."), (With(good, 8, 14), unknown), ([.. good, .. good], unknown),
            ([0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C, 0, 4], onlyZip), (Text("Rar!\x1A\a"), onlyZip),
            (Zip(("mod.json", Changed(",", ""))), "The file mod.json of this mod has a mistake. Tell its author."),
            (Zip(("mod.json", Changed("\"moon-jump\"", "\"Moon-Jump\""))), "The file mod.json of this mod has a mistake. Tell its author."),
            (Zip(("mod.json", Changed("ape-escape-3", "ape-escape-2"))), "This mod is for another game. Choose one that was made for this port."),
            (Zip(("a/mod.json", Description), ("b/mod.json", Description)), "There is more than one mod in this zip. Unpack it and add each mod on its own."),
            (Zip(("mod.json", Description), ("moon.zip", Small)), "There is another zip inside (moon.zip). Unpack this one, then add the zip inside."),
            (Zip(("mod.json", Description), ("sign.png", good)), "There is another zip inside (sign.png). Unpack this one, then add the zip inside."),
            (Zip(("mod.json", Description), ("source/run.exe", Small)), "This mod contains a program (run.exe). Mods for this port never need one."),
            (Zip(("Moon Jump/mod.json", Description), ("setup.bat", Small)), "This mod contains a program (setup.bat). Mods for this port never need one."),
            (Zip(("mod.json", Description), ("a/aux.png", Small)), "This zip has a file name that Windows does not allow (a/aux.png). Tell its author."),
            (Zip(("mod.json", Description), (new string('a', 201), Small)), "This mod has a path with more than 200 characters. Tell its author."),
            (Zip(("mod.json", Description), ("Sign.png", Small), ("sign.png", Small)), "This zip has two files with the same name for Windows (sign.png). Tell its author."),
            (Zip(("mod.json", Description), ("values.json", new byte[(1 << 20) + 1])), "The file values.json is too large. It can have up to 1 MB. Tell its author."),
            (Zip(("Example (USA).iso", Small)), "This zip has a disc image in it, not a mod. Unpack it, then choose the .iso file on the first page."),
            (new TinyPort("0.3.0").Archive, "This is the port itself, not a mod. Use “Install from a file” on the first page for it."),
        })
        {
            File.WriteAllBytes(Archive, bytes);
            Assert.AreEqual(answer, Added());
        }
        Assert.AreEqual("This is a folder. Add the zip as you downloaded it.", Added(Directory.CreateDirectory(Path.Combine(home, "folder.zip")).FullName));
        Assert.AreEqual("Windows cannot read this file. Check the drive it is on, or choose another file.", Added(Path.Combine(home, "gone.zip")));
        File.WriteAllBytes(Archive, good);
        using (File.Open(Archive, FileMode.Open, FileAccess.Write, FileShare.None))
            Assert.AreEqual("This file is still in use. Wait until it is complete, then try again.", Added());
        Assert.IsFalse(Path.Exists(Installed));
        Assert.AreEqual("", Added());
    }

    [TestMethod]
    public void APortWithSeveralBundledModsIsNotUnpackedAsMods()
    {
        File.WriteAllBytes(Archive, new TinyPort("0.1.4", more: new()
        {
            ["mods/one/mod.json"] = Description,
            ["mods/two/mod.json"] = Description,
            ["docs/manifest.json"] = Small,  // listed before the port's own manifest
        }).Archive);
        Assert.AreEqual(Given.Zip, ModArchive.Look(Archive));
        var error = Assert.Throws<Trouble>(() => ModArchive.Unpack(Archive, Installed, CancellationToken.None));
        StringAssert.Contains(error.Advice, "Install from a file");
        Assert.IsFalse(Path.Exists(Installed));
    }

    [TestMethod]
    [DataRow("one/manifest.json")]
    [DataRow("one/source/manifest.json")]
    public void AManifestBesideOrBelowAModDoesNotMakeAPort(string name)
    {
        Zip(("one/mod.json", Description), ("two/mod.json", Description), (name, new TinyPort("0.1.4").List));
        Assert.AreEqual(Given.Zip, ModArchive.Look(Archive));
        var error = Assert.Throws<Trouble>(() => ModArchive.Unpack(Archive, Installed, CancellationToken.None));
        Assert.AreEqual("Unpack it and add each mod on its own.", error.Advice);
        Assert.IsFalse(Path.Exists(Installed));
    }

    [TestMethod]
    public void AFileThatOpensButCannotBeReadHasAnAnswerToo()
    {
        // Another program is still writing it, or it lies on the internet and only seems to be here.
        var noise = new byte[100_000];
        new Random(1).NextBytes(noise);
        var zip = Zip(("mod.json", Description), ("sign.png", noise));
        using var other = File.OpenRead(Archive);
        foreach (var (place, given) in new[] { (0, Given.Zip), (20_000, Given.Mod), (zip.Length - 10, Given.Zip) })
        {
            other.Lock(place, 1);
            Assert.AreEqual(given, ModArchive.Look(Archive));
            Assert.AreEqual("This file is still in use. Wait until it is complete, then try again.", Added());
            other.Unlock(place, 1);
        }
        Assert.AreEqual("", Added());
    }

    [TestMethod]
    public void OnlyWhatIsTooLargeIsCalledSo()
    {
        const string tooLarge = "This mod is too large. A mod can have up to 20,000 files and take up to 4 GB.";
        var good = Zip(("mod.json", Description));
        int end = good.AsSpan().LastIndexOf("PK\x05\x06"u8);
        byte[] End(int field, uint value, int size)
        {
            var bytes = (byte[])good.Clone();
            BitConverter.GetBytes(value).AsSpan(0, size).CopyTo(bytes.AsSpan(end + field));
            File.WriteAllBytes(Archive, bytes);
            return bytes;
        }
        End(10, 40001, 2);
        Assert.AreEqual(tooLarge, Added());
        End(12, 33 << 20, 4);
        Assert.AreEqual(tooLarge, Added());
        // With this sign ZipArchive would go by a second directory of any size, which nobody has looked at.
        End(4, uint.MaxValue, 4);
        Assert.AreEqual("Open-Ape cannot open this kind of zip. Unpack it and make a new zip of its folder.", Added());

        (string, byte[])[] Many(int count) => [("mod.json", Description), .. Enumerable.Range(0, count).Select(i => ($"files/{i % 100}/{i}", Array.Empty<byte>()))];
        Zip(Many(20000));
        Assert.AreEqual(tooLarge, Added());
    }

    [TestMethod]
    public void ProgramsAreThoseOfTheContract()
    {
        string[] Endings(string where) => [.. File.ReadLines(ModFormatTests.Example("README.md")).Select(line => line.Split('|'))
            .Single(cells => cells.Length == 4 && cells[2].Trim() == where)[1].Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(ending => ending.Trim('`')).Order()];
        CollectionAssert.AreEqual(Endings("nowhere"), ModArchive.Programs.Order().ToArray());
        CollectionAssert.AreEqual(Endings(@"only in `source\`"), ModArchive.Scripts.Order().ToArray());

        // What a maker has beside his pictures. Some of it is a zip with another name.
        var document = Zip(("word/document.xml", Small));
        Zip([("mod.json", Description), ("source/drawing.kra", document), ("source/older.zip", document), .. ModArchive.Scripts.Select(ending => ("source/file" + ending, Small))]);
        Assert.AreEqual("", Added());
        foreach (string name in ModArchive.Programs.Select(ending => "source/file" + ending.ToUpperInvariant()).Concat(ModArchive.Scripts.Select(ending => "file" + ending)))
        {
            Zip(("mod.json", Description), (name, Small));
            StringAssert.StartsWith(Added(), "This mod contains a program (", name);
        }
    }

    [TestMethod]
    public void ALookAtTheNamesTellsModsFromDiscs()
    {
        string Named(string name, byte[] content)
        {
            string file = Path.Combine(home, name);
            File.WriteAllBytes(file, content);
            return file;
        }
        Assert.AreEqual(Given.Mod, ModArchive.Look(Named("renamed.data", Zip(("mod.json", Small)))));
        Assert.AreEqual(Given.ZipWithDisc, ModArchive.Look(Named("Example (USA).zip", Zip(("Example (USA).ISO", Small)))));
        Assert.AreEqual(Given.Mod, ModArchive.Look(Named("both.zip", Zip(("mod.json", Description), ("source/test.bin", Small)))));
        Assert.AreEqual(Given.Zip, ModArchive.Look(Named("pictures.zip", Zip(("sign.png", Small)))));
        Assert.AreEqual(Given.Zip, ModArchive.Look(Named("half.zip", "PK\x03\x04"u8.ToArray())));
        Assert.AreEqual(Given.Zip, ModArchive.Look(Named("page.zip", "<html>"u8.ToArray())));
        Assert.AreEqual(Given.Zip, ModArchive.Look(Named("port.zip", new TinyPort("0.3.0", more: new() { ["mods/moon-jump/mod.json"] = Description }).Archive)));
        foreach (string file in new[] { Named("moon.7z", [0x37, 0x7A, 0xBC, 0xAF]), Named("mod.json", Description), Named("My disc.iso", TinyDisc.American), home, Path.Combine(home, "gone.iso"), "" })
            Assert.AreEqual(Given.Other, ModArchive.Look(file), file);
    }
}
