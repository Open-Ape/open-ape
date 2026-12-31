using System.Text;

namespace OpenApe.Tests;

/// <summary>Changes in the settings file of the player: one line, and nothing else.</summary>
[TestClass]
public sealed class PortSettingsTests
{
    readonly string folder = Directory.CreateTempSubdirectory("open-ape-test-").FullName;

    [TestCleanup]
    public void Clean() => Directory.Delete(folder, recursive: true);

    string FilePath => Path.Combine(folder, "player", TinyPort.SettingsName);
    string Template => Path.Combine(folder, "usual.ini");

    PortSettings Of(string? text, Encoding? encoding = null)
    {
        File.WriteAllText(Template, TinyPort.UsualSettings.ReplaceLineEndings("\n"));
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        if (text is null) File.Delete(FilePath);
        else File.WriteAllText(FilePath, text, encoding ?? new UTF8Encoding(false));
        return new(FilePath, Template);
    }

    void Becomes(string before, string section, string name, string value, string after)
    {
        var settings = Of(before);
        settings.Set(section, name, value);
        Assert.AreEqual(after, File.ReadAllText(FilePath));
        Assert.AreEqual(value, settings.Get(section, name));
    }

    [TestMethod]
    [DataRow("yes", "yes")]
    [DataRow("On", "yes")]
    [DataRow("TRUE", "yes")]
    [DataRow("1", "yes")]
    [DataRow("no", "no")]
    [DataRow("OFF", "no")]
    [DataRow("False", "no")]
    [DataRow("0", "no")]
    public void SeeFartherReadsTheLastValidFlag(string written, string expected)
    {
        var row = new Setting("picture", "see_farther", "See farther", "", "choice", "no",
            Choices: ["no", "yes"], ChoiceLabels: ["Original (PS2)", "Full detail"]);
        var list = new SettingList([], [], [row]);
        string previous = expected == "yes" ? "no" : "yes";
        string text = $"[Picture]\nsee_farther = {previous}\nSEE_FARTHER = {written} ; mine\nsee_farther = 01 # invalid\n";
        var file = Of(text);
        Assert.AreEqual(expected, list.Value(file.ReadValues(), row));
        Assert.AreEqual(text, File.ReadAllText(FilePath));
    }

    [TestMethod]
    public void SeeFartherLeavesOtherChoicesAlone()
    {
        var row = new Setting("picture", "see_farther", "See farther", "", "choice", "no", Choices: ["no", "yes"]);
        var list = new SettingList([], [], [row]);
        Assert.IsNull(row.Read("full detail", list));
        Assert.IsNull(row.Read("01", list));
        Assert.IsNull((row with { Section = "game" }).Read("on", list));
        Assert.IsNull((row with { Name = "another" }).Read("1", list));
        Assert.AreEqual("1", (row with { Name = "scale", Choices = ["1", "2"] }).Read("001", list));
        Assert.AreEqual("no", list.Value(Of("[picture]\nsee_farther = wrong\n").ReadValues(), row));
    }

    [TestMethod]
    public void OnlyTheValueOfOneLineChanges()
    {
        Becomes("; mine\r\n[sound]\r\nvolume = 80 ; 0 to 100\r\nbass = 3\r\n\r\n[video]\r\nhello\r\n", "sound", "volume", "35",
            "; mine\r\n[sound]\r\nvolume = 35 ; 0 to 100\r\nbass = 3\r\n\r\n[video]\r\nhello\r\n");
        Becomes("[Sound]\n  VOLUME=7;quiet\n", "sound", "volume", "8", "[Sound]\n  VOLUME=8;quiet\n");
        Becomes("[picture]\nscale=\n", "picture", "scale", "4", "[picture]\nscale= 4\n");
        Becomes("[picture]\nscale = 2", "picture", "scale", "auto", "[picture]\nscale = auto");
        Becomes("[keys]\nr1 = E Space\nl1 =   # none\n", "keys", "l1", "Q", "[keys]\nr1 = E Space\nl1 = Q   # none\n");
        Becomes("[keys]\ncross = K\n", "keys", "cross", "", "[keys]\ncross = \n");
    }

    [TestMethod]
    public void LineThatIsMissingComesIntoItsPart()
    {
        Becomes("[sound]\nmute = no\n\n[picture]\nwidth = 5\n", "sound", "volume", "5", "[sound]\nmute = no\nvolume = 5\n\n[picture]\nwidth = 5\n");
        Becomes("[sound]\r\nmute = no", "sound", "volume", "5", "[sound]\r\nmute = no\r\nvolume = 5");
        Becomes("[sound]\r\n", "sound", "volume", "5", "[sound]\r\nvolume = 5\r\n");
        Becomes("; nothing\n", "sound", "volume", "5", "; nothing\n\n[sound]\nvolume = 5\n");
        Becomes("; nothing", "sound", "volume", "5", "; nothing\r\n\r\n[sound]\r\nvolume = 5\r\n");
        Becomes("", "sound", "volume", "5", "[sound]\r\nvolume = 5\r\n");
        Becomes("volume = 9\n[sound\nvolume = 8\n", "sound", "volume", "5", "volume = 9\n[sound\nvolume = 8\n\n[sound]\nvolume = 5\n");
    }

    [TestMethod]
    public void WithoutAFileTheUsualOneIsTheBeginning()
    {
        var settings = Of(null);
        Assert.AreEqual("80", settings.Get("sound", "volume"));
        Assert.IsFalse(File.Exists(FilePath), "reading makes no file");
        settings.Set("sound", "volume", "20");
        Assert.AreEqual(TinyPort.UsualSettings.ReplaceLineEndings("\n").Replace("volume = 80", "volume = 20"), File.ReadAllText(FilePath));
    }

    [TestMethod]
    public void TheLastLineThatMakesSenseCounts()
    {
        var settings = Of("[sound]\nvolume = 10\nvolume = 20\n[sound]\nvolume = loud\n");
        bool IsNumber(string value) => int.TryParse(value, out _);
        Assert.AreEqual("20", settings.Get("sound", "volume", IsNumber));
        settings.Set("sound", "volume", "30");
        Assert.AreEqual("30", settings.Get("sound", "volume", IsNumber));
        Assert.AreEqual("80", Of("[sound]\nvolume = loud\n").Get("sound", "volume", IsNumber), "the usual value");
    }

    [TestMethod]
    public void FoldersAreReadAsThePortReadsThem()
    {
        var player = Path.GetDirectoryName(FilePath)!;
        Assert.AreEqual(Path.Combine(player, "cards"), Of("[game]\n").Cards);
        Assert.AreEqual(@"D:\My games; old #1\cards", Of("[game]\ncards = D:\\My games; old #1\\cards\n").Cards);
        Assert.AreEqual(@"D:\a b", Of("[game] ; mine\ncards = \"D:\\a b\" ; the good ones\n").Cards);
        Assert.AreEqual(Path.Combine(folder, "all logs"), Of("[log]\nfolder = ../all logs\n").Logs);

        Becomes("[game]\ncards = cards\n", "game", "cards", @"D:\Übung; #1\サル", "[game]\ncards = D:\\Übung; #1\\サル\n");
        // A note behind a text is only one if the text is in quotes.
        Becomes("[game]\ncards = \"C:\\a b\" ; the good ones\n", "game", "cards", @"D:\c", "[game]\ncards = \"D:\\c\" ; the good ones\n");
    }

    [TestMethod]
    public void DamagedFolderNamesReportTheSettingAndLeaveTheFileAlone()
    {
        const string text = "[game]\ncards = a\0b\n[log]\nfolder = c\0d\n[mods]\nfolder = e\0f\n";
        var settings = Of(text);
        StringAssert.Contains(Assert.ThrowsExactly<Trouble>(() => _ = settings.Cards).Message, "[game] cards");
        StringAssert.Contains(Assert.ThrowsExactly<Trouble>(() => _ = settings.Logs).Message, "[log] folder");
        StringAssert.Contains(Assert.ThrowsExactly<Trouble>(() => _ = settings.Mods).Message, "[mods] folder");
        Assert.AreEqual(text, File.ReadAllText(FilePath));
    }

    [TestMethod]
    public void EveryByteThatIsNotUnderstoodStays()
    {
        byte[] before = [0xEF, 0xBB, 0xBF, .. "[sound]\nvolume = 1\n; caf"u8, 0xE9, 0xFF, 0x00, (byte)'\n', .. "[?"u8, 0x81, .. "]\n"u8];
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllBytes(FilePath, before);
        new PortSettings(FilePath, null).Set("sound", "volume", "2");
        byte[] after = [.. before];
        after[Array.IndexOf(before, (byte)'1')] = (byte)'2';
        CollectionAssert.AreEqual(after, File.ReadAllBytes(FilePath));
    }

    [TestMethod]
    public void FileThatThePortCannotReadIsLeftAlone()
    {
        var settings = Of("[sound]\nvolume = 1\n", Encoding.Unicode);
        var before = File.ReadAllBytes(FilePath);
        Assert.AreEqual("The settings file is stored as UTF-16, and the port cannot read that.", Assert.ThrowsExactly<Trouble>(() => settings.Set("sound", "volume", "2")).Message);
        CollectionAssert.AreEqual(before, File.ReadAllBytes(FilePath));
    }

    [TestMethod]
    public void AnythingAtAllIsReadWithoutACrash()
    {
        var dice = new Random(1);
        const string letters = "[]=;#\"\n\r sound volume keys cross game cards 0123";
        for (int i = 0; i < 300; i++)
        {
            var text = new string([.. Enumerable.Range(0, dice.Next(200)).Select(_ => letters[dice.Next(letters.Length)])]);
            var settings = Of(text);
            settings.Set("sound", "volume", "42");
            settings.Set("game", "cards", "D:\\x");
            Assert.AreEqual("42", settings.Get("sound", "volume"), text);
            Assert.AreEqual("D:\\x", settings.Get("game", "cards"), text);
        }
    }

    [TestMethod]
    public void KeysAreCalledAsInThePort()
    {
        foreach (var (key, name) in new[] { (Keys.A, "A"), (Keys.D7, "7"), (Keys.NumPad3, "Num3"), (Keys.F12, "F12"), (Keys.Oem102, "Angle"), (Keys.LShiftKey, "LeftShift"), (Keys.Enter, "Enter") })
            Assert.AreEqual(name, KeyNames.Of(key));
        foreach (var key in new[] { Keys.LWin, Keys.F13, Keys.VolumeUp, Keys.PrintScreen, Keys.None }) Assert.IsNull(KeyNames.Of(key), $"{key}");
        Assert.AreEqual("E, Space, Left Shift, Page Up, F1, Num 3, 7", KeyNames.ForPeople("E Space,LeftShift PageUp F1 Num3 7").Replace("Num3", "Num 3"));
        // Where the keys lie: both Shift keys, and the right Ctrl key with its extra mark.
        Assert.AreEqual(Keys.LShiftKey, KeyNames.Side(Keys.ShiftKey, 0x2A));
        Assert.AreEqual(Keys.RShiftKey, KeyNames.Side(Keys.ShiftKey, 0x36));
        Assert.AreEqual(Keys.LControlKey, KeyNames.Side(Keys.ControlKey, 0x1D));
        Assert.AreEqual(Keys.RControlKey, KeyNames.Side(Keys.ControlKey, 0x11D));
        Assert.AreEqual(Keys.Q, KeyNames.Side(Keys.Q, 0x10));
    }

    // Without a value the line goes, so that the usual one counts again.
    void Without(string before, string after)
    {
        Of(before).SetAll([("controller xbox", "cross", null)]);
        Assert.AreEqual(after, File.ReadAllText(FilePath));
    }

    [TestMethod]
    public void LineWithoutAValueGoesAndItsNoteStays()
    {
        Without("[controller xbox]\r\ncross = r2\r\nr2 = cross\r\n", "[controller xbox]\r\nr2 = cross\r\n");
        Without("[controller]\ncross = r2\n[Controller   XBOX]\n Cross=r2\ncross = l1\n", "[controller]\ncross = r2\n[Controller   XBOX]\n");
        Without("[controller xbox]\r\ncross = r2 ; as on the other one\r\n", "[controller xbox]\r\n; as on the other one\r\n");
        Without("[controller xbox]\r\nr2 = cross\r\ncross = r2", "[controller xbox]\r\nr2 = cross\r\n");
        Without("[controller xbox]\nr2 = cross\n", "[controller xbox]\nr2 = cross\n");
    }

    [TestMethod]
    public void SeveralValuesAreOneChange()
    {
        var settings = Of("[sound]\nvolume = 1\n");
        settings.SetAll([("sound", "volume", "2"), ("sound", "mute", "yes"), ("speed", "fast", "4"), ("sound", "bass", null)]);
        Assert.AreEqual("[sound]\nvolume = 2\nmute = yes\n\n[speed]\nfast = 4\n", File.ReadAllText(FilePath));
        // Nothing is written if nothing changes: neither the file nor its date.
        File.SetLastWriteTimeUtc(FilePath, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        settings.SetAll([("sound", "volume", "2"), ("sound", "bass", null)]);
        Assert.AreEqual(2020, File.GetLastWriteTimeUtc(FilePath).Year);
    }

    // As the menu of a running game saves (platform/settings.cpp there): into a new file that nobody else can open meanwhile, and that one takes the place
    // of the old one if nobody has changed it since it was read.
    void TheGameSaves(string from, string to)
    {
        for (int tries = 0; tries < 1000; tries++, Thread.Sleep(1))
            try
            {
                var before = File.ReadAllBytes(FilePath);
                using (var fresh = new FileStream(FilePath + ".saving", FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    fresh.Write(Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(before).Replace(from, to)));
                    Thread.Sleep(5);
                }
                if (!before.SequenceEqual(File.ReadAllBytes(FilePath))) continue;
                File.Move(FilePath + ".saving", FilePath, overwrite: true);
                return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        Assert.Fail("The game never gets its turn.");
    }

    [TestMethod]
    public void NothingIsLostWhenTheGameSavesAtTheSameTime()
    {
        var settings = Of("[sound]\nvolume = 0\n[speed]\nfast = 0\n");
        var game = Task.Run(() => { for (int i = 0; i < 40; i++) TheGameSaves($"fast = {i}\n", $"fast = {i + 1}\n"); });
        for (int i = 1; !game.IsCompleted; i++)
        {
            settings.Set("sound", "volume", $"{i}");
            Assert.AreEqual($"{i}", settings.Get("sound", "volume"));
        }
        game.GetAwaiter().GetResult();
        Assert.AreEqual("40", settings.Get("speed", "fast"));
        Assert.HasCount(1, Directory.GetFiles(Path.GetDirectoryName(FilePath)!), "Something is left beside the file.");
    }

    // The game closes its finished file first and then gives it the name of the settings. If the launcher deletes the finished file by its name just then,
    // the deletion follows the file, and the settings are gone.
    [TestMethod]
    public void TheFileStaysWhenBothWantItsTurn()
    {
        Of("[sound]\nvolume = 1\n");
        using var enough = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        int turns = 0, saved = 0;
        var launcher = Task.Run(() =>
        {
            while (!enough.IsCancellationRequested)
                try { Files.TakeTurn(FilePath).Dispose(); turns++; }
                catch (Trouble) { }  // a slow PC may not get a turn in time
        });
        while (!launcher.IsCompleted)
        {
            Assert.IsTrue(File.Exists(FilePath), $"The settings are gone after the game has saved {saved} times.");
            try
            {
                File.WriteAllText(FilePath + ".saving", "[sound]\nvolume = 2\n");
                File.Move(FilePath + ".saving", FilePath, overwrite: true);
                saved++;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }  // the launcher has its turn
        }
        launcher.GetAwaiter().GetResult();
        Assert.IsTrue(File.Exists(FilePath));
        Assert.IsTrue(turns > 0 && saved > 0, $"{turns} turns and {saved} times saved");
    }

    [TestMethod]
    public void OnlyOneHasTheTurnInAFolderWithALongNameToo()
    {
        string folder = Path.Combine(Path.GetDirectoryName(FilePath)!, new string('a', 140), new string('b', 140));
        string file = Path.Combine(Directory.CreateDirectory(folder).FullName, "settings.ini");
        File.WriteAllText(file + ".saving", "half a fi");
        using (Files.TakeTurn(file))
        {
            Assert.ThrowsExactly<Trouble>(() => Files.TakeTurn(file));
            Assert.Throws<IOException>(() => File.Move(file + ".saving", file));
        }
        Assert.IsEmpty(Directory.GetFiles(folder));
        Assert.Throws<DirectoryNotFoundException>(() => Files.TakeTurn(Path.Combine(folder, "none", "settings.ini")));
    }

    [TestMethod]
    public void SomebodyWhoHasTheFileForAMomentIsNoTrouble()
    {
        var settings = Of("[sound]\nvolume = 1\n");
        foreach (var share in new[] { FileShare.ReadWrite | FileShare.Delete, FileShare.None })
        {
            var reader = new FileStream(FilePath, FileMode.Open, FileAccess.Read, share);
            // The reader must close even if the worker pool is busy while the writer retries.
            var closer = new Thread(() => { Thread.Sleep(150); reader.Dispose(); });
            closer.Start();
            try { settings.Set("sound", "volume", $"{(int)share + 10}"); }
            finally { closer.Join(); }
            Assert.AreEqual($"{(int)share + 10}", settings.Get("sound", "volume"));
        }
    }

    [TestMethod]
    public void SaveOfTheGameIsWaitedForButNotForEver()
    {
        var settings = Of("[sound]\nvolume = 1\n");
        // What a program that has ended in the middle of it has left behind is not in the way.
        foreach (var left in new[] { ".saving", ".new" }) File.WriteAllText(FilePath + left, "half a fi");
        settings.Set("sound", "volume", "2");
        Assert.HasCount(1, Directory.GetFiles(Path.GetDirectoryName(FilePath)!));
        using (new FileStream(FilePath + ".saving", FileMode.Create, FileAccess.Write, FileShare.None))
        {
            var trouble = Assert.ThrowsExactly<Trouble>(() => settings.Set("sound", "volume", "3"));
            Assert.AreEqual("The settings are being saved by another program at the moment. Try again.", $"{trouble.Message} {trouble.Advice}");
        }
        Assert.AreEqual("[sound]\nvolume = 2\n", File.ReadAllText(FilePath));
    }

    [TestMethod]
    public void FailedSaveLeavesNothingBehind()
    {
        var settings = Of("[sound]\nvolume = 1\n");
        using (new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.ThrowsExactly<Trouble>(() => settings.Set("sound", "volume", "2"));
        Assert.AreEqual("[sound]\nvolume = 1\n", File.ReadAllText(FilePath));
        Assert.HasCount(1, Directory.GetFiles(Path.GetDirectoryName(FilePath)!));
    }
}
