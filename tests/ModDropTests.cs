using System.IO.Compression;
using System.Text;

namespace OpenApe.Tests;

// Files that somebody drops on the window, opens with the launcher or chooses on the card.
public sealed partial class ModPageTests
{
    string Given(string name, byte[] content)
    {
        string file = Path.Combine(Directory.CreateDirectory(Path.Combine(home, "downloads")).FullName, name);
        File.WriteAllBytes(file, content);
        return file;
    }

    string Moon(string version = "1.0.0", Action<ZipArchive>? add = null) => ModFolderTests.Zip(Given($"moon-{version}.zip", []), version, add: add);

    string Packed(string zip, string name)
    {
        string file = Given(zip, []);
        using var archive = new ZipArchive(File.Create(file), ZipArchiveMode.Create);
        archive.CreateEntry(name);
        return file;
    }

    const string NeedsAnIso = "This is a .zip file, but a plain .iso file is needed.";

    [TestMethod]
    public void OnTheModsPageNoFileTakesThePlaceOfTheDisc()
    {
        Install();
        string folder = Directory.CreateDirectory(Path.Combine(home, "downloads", "Moon jump")).FullName;
        const string onlyZip = "Open-Ape can only open .zip files. Unpack this one, make a zip of its folder, and add that.";
        const string noMod = "There is no mod for this game in this file. Mods for emulators and for other ports do not work here.";
        var files = new (string File, string Answer)[]
        {
            // Two in a row never have the same answer, so nobody takes the one before for it.
            (Given("Moon jump.7z", [0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C]), onlyZip),
            (folder, "This is a folder. Add the zip as you downloaded it."),
            (Given("Moon jump.rar", "Rar!\x1A\a"u8.ToArray()), onlyZip),
            (Given("mod.json", "{}"u8.ToArray()), noMod),
            (Packed("Example (USA).zip", "Example (USA).iso"), "This zip has a disc image in it, not a mod. Unpack it, then choose the .iso file on the first page."),
            (Given("picture.png", [1, 2, 3, 4, 5]), noMod),
        };
        InWindow(async hand =>
        {
            await OpenMods(hand);
            foreach (var (file, answer) in files)
            {
                hand.Drop(file);
                await hand.Sees("Add a mod…", answer);
            }
            // Also from a page behind it.
            hand.Press("Saves…");
            hand.Drop(files[0].File);
            await hand.Sees("Add a mod…", onlyZip);
            hand.Press("Back");
            await hand.Sees("Ready to play.", "My disc.iso");
            await OpenMods(hand);
            hand.Drop(Disc);
            await hand.Sees("This is the American version, and the copy is complete.");
        });
    }

    [TestMethod]
    [DataRow("0.3.0")]
    [DataRow("0.2.0")]
    [DataRow("")]
    public void OnTheCardADiscInAZipGetsItsOldAnswerAndAModNeverReplacesTheDisc(string version)
    {
        if (version != "") Install(version: version, support: version == "0.3.0");
        string zip = Moon(), disc = Packed("Example (USA).zip", "Example (USA).iso"), pictures = Packed("pictures.zip", "sign.png");
        InWindow(async hand =>
        {
            await hand.Sees("This is the American version, and the copy is complete.");
            if (version != "0.3.0")
            {
                hand.Drop(zip);
                await hand.Sees("Mods need version 0.1.4 of the port or a newer one. " + (version == "" ? "Get the port first, then drop the mod again." : "Get the newest version, then drop the mod again."),
                    "This is the American version, and the copy is complete.", "My disc.iso");
                hand.Drop(pictures);
                await hand.Sees(NeedsAnIso);
            }
            hand.Drop(disc);
            await hand.Sees(NeedsAnIso, "Example (USA).zip");
        });
    }

    [TestMethod]
    public void DroppingAPortWithTwoBundledModsExplainsHowToInstallIt()
    {
        Install();
        string file = Given("port.zip", new TinyPort("0.4.0", more: new()
        {
            ["mods/one/mod.json"] = "{}"u8.ToArray(),
            ["mods/two/mod.json"] = "{}"u8.ToArray(),
        }).Archive);
        InWindow(async hand =>
        {
            await hand.Sees("Ready to play.");
            hand.Drop(file);
            await hand.Sees("This is the port itself, not a mod. Use “Install from a file” on the first page for it.");
            Assert.AreEqual("0.3.0", hand.Card.Port.Versions.Current?.Version);
            Assert.IsFalse(File.Exists(ListFile));
        });
    }

    [TestMethod]
    public void AModThatComesBeforeThePortWaitsForIt()
    {
        var port = Release("0.3.0", Empty);
        server.Publish(port);
        using var go = new ManualResetEventSlim();
        server.Files[FalseGitHub.StorageOf(port)] = question => { go.Wait(); return OpenApe.Tests.Answer.File(port.Archive, question); };
        InWindow(async hand =>
        {
            await hand.Sees("Get Example (1 MB)");
            hand.Press("Get Example (1 MB)");
            await hand.Sees("Downloading the port.");
            hand.Drop(Moon());
            go.Set();
            await hand.Sees("Add a mod…", "“Moon jump” was added.");
            Assert.IsTrue(ModList.Read(ListFile).IsOn("moon-jump"));
        });
    }

    [TestMethod]
    public void AModCanBeOpenedWithTheLauncherOrChosenInPlaceOfAPort()
    {
        Install(Answer());
        Directory.Delete(Path.Combine(Mods, "moon-jump"), true);
        InWindow(async hand => await Until(() => hand.Button("Play").Enabled));  // it remembers the disc
        string first = Moon(), next = Moon("1.1.0");
        HiddenDesktop.Run(() => new MainWindow([TinyDisc.Game], Places, Github, first), async window =>
        {
            var hand = new Hand(window);
            await hand.Sees("“Moon jump” was added. It is on from the next start.");
            hand.Press("Back");
            await hand.Sees("Ready to play, with 1 mod.", "My disc.iso");
            hand.Card.Install(next);
            await hand.Sees("“Moon jump” is now version 1.1.0. It is on from the next start.");
        });
    }

    [TestMethod]
    public void EveryDroppedFileIsAnsweredFor()
    {
        Install(Answer());
        Directory.Delete(Path.Combine(Mods, "moon-jump"), true);
        string moon = Moon(), next = Moon("1.1.0"), last = Moon("1.2.0"), broken = Given("broken.zip", [.. "PK\x03\x04"u8, 0, 0]);
        string stubborn = Path.Combine(Installed, "stubborn"), asked = Path.Combine(Installed, "asked-mods");
        InWindow(async hand =>
        {
            var list = await OpenMods(hand);
            var page = hand.Card.ModsPage;
            hand.Drop(broken, moon, Moon("9.0.0", zip => zip.CreateEntry("run.exe")));
            await hand.Sees("1 of 3 mods was added. broken.zip: This zip is damaged. Download it again. moon-9.0.0.zip: This mod contains a program (run.exe). Mods for this port never need one.");

            // The port does not end at once when nobody needs its answer any more, so there is time for more.
            async Task Busy()
            {
                await page.Model.Pending;
                File.WriteAllText(stubborn, "");
                File.Delete(asked);
                page.Model.RefreshAnswer();
                await Until(() => File.Exists(asked));
                await Task.Delay(100);
                File.Delete(stubborn);
            }
            await Busy();
            hand.Drop(next);
            await hand.Sees("Adding the mod…", "Cancel");
            OpenSettings(hand, 0);
            await hand.Sees("One moment: the last change is still going on.");
            list.Controls.OfType<CheckBox>().First().Focus();
            hand.Type(Keys.Space);
            hand.Drop(last);
            await hand.Sees("2 mods were added.", "Add a mod…");
            Assert.AreEqual("1.2.0", ModInfo.In(Path.Combine(Mods, "moon-jump"))!.Version.ToString());
            Assert.IsTrue(ModList.Read(ListFile).IsOn("moon-jump"));

            await Busy();
            hand.Drop(next);
            await hand.Sees("Adding the mod…");
            hand.Press("Cancel");
            await hand.Sees("Stopped.", "Add a mod…");
            Assert.AreEqual("1.2.0", ModInfo.In(Path.Combine(Mods, "moon-jump"))!.Version.ToString());

            // Whoever has left the page meanwhile reads it when he comes back.
            await Busy();
            hand.Drop(Moon("1.3.0"));
            await hand.Sees("Adding the mod…");
            hand.Press("Back");
            await page.Model.Pending;
            hand.Follow("Mods: Moon jump");
            await hand.Sees("“Moon jump” is now version 1.3.0. It is on from the next start.");
        });
    }

    [TestMethod]
    public void AfterAddingThePageSaysHowItStands()
    {
        Install();
        InWindow(async hand =>
        {
            await OpenMods(hand);
            async Task Adds(string answer, string file, string says)
            {
                PortSays(answer);
                Directory.Delete(Path.Combine(Mods, "moon-jump"), true);
                hand.Drop(file);
                await hand.Sees(says);
            }
            await Adds(Answer(state: "left out"), Moon(), "“Moon jump” was added. It is left out. It was made for an older version of the port and has to be built again.");
            hand.Type(Keys.Space);
            await hand.Card.Mods.Saving;
            Assert.IsFalse(ModList.Read(ListFile).IsOn("moon-jump"));
            PortSays(Answer());
            hand.Drop(Moon("1.1.0"));
            await hand.Sees("“Moon jump” is now version 1.1.0. It is still off.");
            SwitchOff(hand);
            await Adds(Answer(), Moon("1.2.0"), "“Moon jump” was added. Mods are switched off for now.");
            hand.DoesNotSee("It is still off");

            // An older one, and a damaged one.
            hand.Drop(Moon("1.1.0"));
            await hand.Sees("You have version 1.2.0 of “Moon jump”. Replace it with the older version 1.1.0?");
            // Whoever has a question before him answers that first.
            hand.Drop(Moon("3.0.0"));
            await hand.Sees("Answer the question first, then drop the file again.");
            hand.Press("Cancel");
            await hand.Sees("Your mod stays as it was.");
            Assert.AreEqual("1.2.0", ModInfo.In(Path.Combine(Mods, "moon-jump"))!.Version.ToString());
            File.WriteAllText(Path.Combine(Mods, "moon-jump", "mod.json"), "{");
            hand.Drop(Moon("1.1.0"));
            await hand.Sees("There is a damaged copy of “Moon jump”. Replace it?");
            hand.Press("Replace");
            await hand.Sees("“Moon jump” is now version 1.1.0. Mods are switched off for now.");
        });
    }

    [TestMethod]
    public void WhileTheGameRunsOnlyNewModsComeIn()
    {
        Install(Answer());
        Enable();
        string signs = Path.Combine(home, "signs.zip");
        InWindow(async hand =>
        {
            await hand.Sees("Ready to play, with 1 mod.");
            hand.Press("Play");
            await Started();
            await hand.Sees("Is running");
            hand.Follow("Mods: Moon jump");
            await hand.Card.Mods.Pending;
            hand.Drop(Moon("1.1.0"));
            await hand.Sees("The game is using this mod. Close the game, then try again.");
            OpenSettings(hand, 0);
            hand.Press("Remove");
            await hand.Sees("“Moon jump” will be deleted from this PC. Your saves stay.");
            hand.Press("Remove");
            await hand.Sees("Add a mod…", "The game is using this mod. Close the game, then try again.");
            Assert.AreEqual("1.0.0", ModInfo.In(Path.Combine(Mods, "moon-jump"))!.Version.ToString());
            Assert.IsTrue(ModList.Read(ListFile).IsOn("moon-jump"));

            string answer = Answer(2);
            using (var zip = ZipFile.Open(signs, ZipArchiveMode.Create)) zip.CreateEntryFromFile(Path.Combine(Mods, "signs-1", "mod.json"), "mod.json");
            Directory.Delete(Path.Combine(Mods, "signs-1"), true);
            PortSays(answer);
            hand.Drop(signs);
            await hand.Sees("“New signs 1” was added. It is on from the next start.");
            End(0);
        });
    }
}
