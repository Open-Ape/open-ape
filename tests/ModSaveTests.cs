namespace OpenApe.Tests;

[TestClass]
public sealed class ModSaveTests
{
    readonly string home = Directory.CreateTempSubdirectory("open-ape-saves-").FullName;
    string Cards => Path.Combine(home, "my cards");

    [TestCleanup]
    public void Clean()
    {
        server.Dispose();
        Directory.Delete(home, true);
    }

    static void Save(string folder, string text)
    {
        Directory.CreateDirectory(Path.Combine(folder, "card1"));
        File.WriteAllText(Path.Combine(folder, "card1", "save"), text);
    }

    [TestMethod]
    public void AnExplicitlyEmptyCardSettingLeavesSavesAlone()
    {
        var port = NewPort();
        string usual = Path.Combine(port.PlayerFolder, "cards");
        Assert.AreEqual(usual, port.PlayerSettings.Cards);
        Save(usual, "mine");
        string waiting = Path.Combine(usual + " before mods", "whole");
        Save(waiting, "unfinished");
        port.PlayerSettings.Set("game", "cards", "");
        port.CleanUp();
        Assert.AreEqual("unfinished", Saved(waiting));
        Assert.AreEqual("", port.PlayerSettings.Cards);
    }

    static string Saved(string folder) => File.ReadAllText(Path.Combine(folder, "card1", "save"));

    readonly FalseGitHub server = new();
    Places Places => new(home, home);
    Port NewPort() => new(TinyDisc.Game, new GitHub(server.Address, TimeSpan.FromSeconds(1), _ => TimeSpan.Zero), Places, new(Places.Settings));

    [TestMethod]
    public void FirstCopyThenPutBackAndBackAgain()
    {
        var saves = new ModSaves(Cards);
        Save(Cards, "a");
        Save(Path.Combine(saves.Before, "2026-12-26 12-00-01"), "before");
        saves.Begin(true);
        Save(saves.Apart, "with mods");
        saves.Begin(false);
        Assert.AreEqual("a", Saved(Cards));
        Assert.IsTrue(saves.PutBack(saves.Copies().Single().Folder));
        Assert.AreEqual("before", Saved(Cards));
        Assert.HasCount(2, saves.Copies());
        Assert.IsTrue(saves.PutBack(saves.Copies().First().Folder));
        Assert.AreEqual("a", Saved(Cards));
        Assert.AreEqual("with mods", Saved(saves.Apart));
        Assert.HasCount(3, saves.Copies());
        Assert.Throws<Trouble>(() => saves.PutBack(home));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void AnUnfinishedCopyMustBeEmptyBeforeRetry(bool restoring)
    {
        var saves = new ModSaves(Cards);
        string before = Path.Combine(saves.Before, "2026-12-26 12-00-01");
        Save(Cards, "now");
        Save(before, "earlier");
        string stage = restoring ? Path.Combine(saves.Before, "unfinished") : saves.Apart + ".unfinished";
        Directory.CreateDirectory(stage);
        void Copy()
        {
            if (restoring) saves.PutBack(before);
            else saves.Begin(true);
        }
        using (File.Create(Path.Combine(stage, "old-slot")))
            StringAssert.StartsWith(Assert.Throws<Trouble>(Copy).Message, "An unfinished copy");
        Assert.AreEqual("now", Saved(Cards));
        Assert.IsFalse(Directory.Exists(saves.Apart));
        Assert.AreEqual("earlier", Saved(before));
        Copy();
        string destination = restoring ? Cards : saves.Apart;
        Assert.AreEqual(restoring ? "earlier" : "now", Saved(destination));
        Assert.IsFalse(File.Exists(Path.Combine(destination, "old-slot")));
    }

    [TestMethod]
    public void ACopyThatCannotFinishLeavesEverythingAlone()
    {
        var saves = new ModSaves(Cards);
        Save(Cards, "now");
        string before = Path.Combine(saves.Before, "2026-12-26 12-00-01");
        Save(before, "earlier");
        using (File.Open(Path.Combine(before, "card1", "save"), FileMode.Open, FileAccess.Read, FileShare.None))
            StringAssert.StartsWith(Assert.Throws<Trouble>(() => saves.PutBack(before)).Message, "Another program is using a file in ");
        Assert.AreEqual("now", Saved(Cards));
        Assert.AreEqual("earlier", Saved(before));
        Assert.HasCount(1, saves.Copies());
    }

    [TestMethod]
    public void StartupDoesNotCleanThroughALinkToAnotherFolder()
    {
        var saves = new ModSaves(Cards);
        Save(Cards, "normal");
        string outside = Directory.CreateDirectory(Path.Combine(home, "elsewhere")).FullName;
        string file = Path.Combine(Directory.CreateDirectory(Path.Combine(outside, "whole")).FullName, "mine.txt");
        File.WriteAllText(file, "unrelated");
        ModFolderTests.Link(saves.Before, outside);
        try
        {
            saves.CleanUp();
            Assert.AreEqual("unrelated", File.ReadAllText(file));
            Assert.AreEqual("normal", Saved(Cards));
        }
        finally { Directory.Delete(saves.Before); }
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("card1")]
    [DataRow("card2")]
    [DataRow(@"card1\SAVE")]
    [DataRow(@"card2\SAVE")]
    public async Task ALinkedReplacementCannotBecomeTheNormalSaves(string slot)
    {
        var port = NewPort();
        string original = port.PlayerFolder, next = Directory.CreateDirectory(Path.Combine(home, "next")).FullName;
        var saves = new ModSaves(Path.Combine(next, "progress"));
        File.WriteAllText(Path.Combine(next, port.SettingsName), "[game]\ncards = progress\n");
        string whole = Path.Combine(saves.Before, "whole"), temporary = saves.Apart + ".unfinished";
        string link = slot == "" ? whole : Path.Combine(whole, slot);
        Directory.CreateDirectory(Path.GetDirectoryName(link)!);
        Save(temporary, "only copy");
        ModFolderTests.Link(link, slot == "" ? temporary : Path.Combine(temporary, "card1"));
        try
        {
            await Assert.ThrowsAsync<Trouble>(() => port.TakeFolderAsync(next));
            Assert.AreEqual(original, port.PlayerFolder);
            Assert.Throws<Trouble>(saves.CleanUp);
            Assert.Throws<Trouble>(() => saves.Begin(true));
            Assert.IsFalse(Path.Exists(saves.Normal));
            Assert.IsTrue(Files.IsLink(link));
            Assert.AreEqual("only copy", Saved(temporary));
        }
        finally { Directory.Delete(link); }
    }

    [TestMethod]
    public void AnExchangeThatWasInterruptedIsFinishedOrUndone()
    {
        var saves = new ModSaves(Cards);
        string before = Path.Combine(saves.Before, "2026-12-26 12-00-01"), whole = Path.Combine(saves.Before, "whole");
        Save(before, "earlier");
        // Closed when the saves of then were away already. The complete copy takes their place.
        Save(whole, "earlier");
        Save(Path.Combine(saves.Before, "unfinished"), "half");
        Save(saves.Apart + ".unfinished", "half");
        saves.CleanUp();
        Assert.AreEqual("earlier", Saved(Cards));
        Assert.IsFalse(Path.Exists(saves.Apart + ".unfinished"));
        CollectionAssert.AreEqual(new[] { before }, Directory.GetDirectories(saves.Before));

        // Closed before that. The normal saves are still there and count.
        Save(Cards, "now");
        Save(whole, "earlier");
        saves.CleanUp();
        Assert.AreEqual("now", Saved(Cards));
        CollectionAssert.AreEqual(new[] { before }, Directory.GetDirectories(saves.Before));
    }

    [TestMethod]
    public async Task IfTheSecondHalfOfTheExchangeFailsTheFirstIsUndone()
    {
        var saves = new ModSaves(Cards);
        Save(Cards, "now");
        string before = Path.Combine(saves.Before, "2026-12-26 12-00-01"), whole = Path.Combine(saves.Before, "whole", "card1", "save");
        Save(before, "earlier");
        Task exchange;
        FileStream scanner;
        using (File.OpenRead(Path.Combine(Cards, "card1", "save")))  // so that there is time for the other one
        {
            exchange = Task.Run(() => saves.PutBack(before));
            while (!File.Exists(whole)) await Task.Delay(5);
            scanner = File.OpenRead(whole);
        }
        using (scanner) await Assert.ThrowsAsync<Exception>(() => exchange);
        Assert.AreEqual("now", Saved(Cards));
        Assert.HasCount(1, saves.Copies());
        saves.CleanUp();
        CollectionAssert.AreEqual(new[] { before }, Directory.GetDirectories(saves.Before));
    }

    [TestMethod]
    public void AFirstCopyIsWholeOrNotThere()
    {
        var saves = new ModSaves(Cards);
        Save(Cards, "now");
        Assert.IsTrue(saves.NeedsChoice("my cards with mods"));
        Assert.IsFalse(saves.NeedsChoice("my cards"));
        using (File.Open(Path.Combine(Cards, "card1", "save"), FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.Throws<Trouble>(() => saves.Begin(true));
        CollectionAssert.AreEqual(new[] { Cards }, Directory.GetDirectories(home));
        Assert.IsTrue(saves.NeedsChoice("my cards with mods"));
        File.Delete(Path.Combine(Cards, "card1", "save"));
        Assert.IsFalse(saves.NeedsChoice("my cards with mods"), "there is nothing to copy");
    }

    [TestMethod]
    public void SavesThatWerePutAwayAreTheNewestAndTheirNameIsNoDate()
    {
        var saves = new ModSaves(Cards);
        Save(Cards, "now");
        // The clock of the PC was wrong when the port made this copy.
        Save(Path.Combine(saves.Before, "2039-06-01 12-00-00"), "earlier");
        saves.PutBack(saves.Copies().Single().Folder);
        Assert.AreEqual("2039-06-01 12-00-01 put back", Path.GetFileName(saves.Copies()[0].Folder));
        Assert.IsTrue(saves.Copies()[0].FromPutBack);
        Assert.IsFalse(ModSaves.SubjectToCleanup(saves.Copies()[0].Folder));
        Assert.AreEqual("now", Saved(saves.Copies()[0].Folder));
        Directory.Delete(Cards, true);
        Assert.IsFalse(saves.PutBack(saves.Copies()[0].Folder), "there were no saves to put away");
        Assert.HasCount(2, saves.Copies());
    }

    [TestMethod]
    public void LinksAndReadOnlyFilesAreCopiedAsTheGameSeesThem()
    {
        string real = Path.Combine(home, "synchronized");
        Save(real, "from the other PC");
        File.SetAttributes(Path.Combine(real, "card1", "save"), FileAttributes.ReadOnly);
        ModFolderTests.Link(Cards, real);
        ModFolderTests.Link(Path.Combine(real, "card2"), Path.Combine(real, "card1"));
        var saves = new ModSaves(Cards);
        saves.Begin(true);
        Save(saves.Apart, "I can write here");
        Assert.AreEqual("from the other PC", File.ReadAllText(Path.Combine(saves.Apart, "card2", "save")));
        Assert.AreEqual("from the other PC", Saved(real));

        Save(Path.Combine(saves.Before, "2026-12-26 12-00-01"), "earlier");
        Assert.AreEqual("Your saves folder is a link to another place.", Assert.Throws<Trouble>(() => saves.PutBack(saves.Copies()[0].Folder)).Message);
        Assert.AreEqual("from the other PC", Saved(Cards));

        // One that leads back to itself would never end.
        string circle = Path.Combine(home, "circle");
        Save(circle, "x");
        ModFolderTests.Link(Path.Combine(circle, "again"), circle);
        StringAssert.EndsWith(Assert.Throws<Trouble>(() => new FolderCopy().AddSaves(circle, Path.Combine(home, "copy"))).Message, "do not come to an end.");
        File.SetAttributes(Path.Combine(real, "card1", "save"), FileAttributes.Normal);
        foreach (string link in new[] { Cards, Path.Combine(real, "card2"), Path.Combine(circle, "again") }) Directory.Delete(link);
    }

    [TestMethod]
    public async Task OnlyOneAtATimeChangesTheSaves()
    {
        var port = NewPort();
        var saves = new ModSaves(port.PlayerSettings.Cards);
        Save(saves.Normal, "now");
        using (saves.TakeTurn())
        {
            var trouble = await Assert.ThrowsAsync<Trouble>(() => port.WithSavesAsync("", _ => Assert.Fail("not now")));
            Assert.AreEqual("Your saves are being copied at the moment. Try again when that is done.", $"{trouble.Message} {trouble.Advice}");
            await Assert.ThrowsAsync<Trouble>(() => port.TakeFolderAsync(Path.Combine(home, "elsewhere")));
            Assert.IsFalse(Path.Exists(Path.Combine(home, "elsewhere")));
        }
        await port.WithSavesAsync("", now => now.Begin(true));
        Assert.AreEqual("now", Saved(saves.Apart));
    }

    [TestMethod]
    public async Task AFolderWithSavesDoesNotHideWhereTheOthersAre()
    {
        var port = NewPort();
        string cards = port.PlayerSettings.Cards, other = Path.Combine(home, "other PC");
        Save(other, "other");
        Save(cards, "normal");
        Assert.AreEqual("The saves in this folder are used from now on.", await port.TakeFolderAsync(other));
        Assert.AreEqual(other, port.PlayerSettings.Cards);
        await port.TakeFolderAsync(cards);
        Save(cards + " with mods", "apart");
        Assert.AreEqual($"The saves in this folder are used from now on. Your saves with mods and the copies stay where they were, in {Path.GetDirectoryName(cards)}.",
            await port.TakeFolderAsync(other));

        // Only the saves with mods are there now, and they come along as well.
        port.PlayerSettings.Set("game", "cards", cards);
        Directory.Delete(cards, true);
        string next = Path.Combine(home, "next");
        Assert.AreEqual("Your saves were copied here. The old ones stay where they were.", await port.TakeFolderAsync(next));
        Assert.AreEqual("apart", Saved(Path.Combine(next, "cards with mods")));
    }

    [TestMethod]
    public async Task ALinkInsideAModIsLeftOutAndNamed()
    {
        var port = NewPort();
        string mods = Path.Combine(port.PlayerFolder, "mods"), work = Path.Combine(home, "my work"), next = Path.Combine(home, "next");
        Save(work, "in my work");
        Save(Path.Combine(mods, "sharp-signs"), "sign");
        ModFolderTests.Link(Path.Combine(mods, "moon-jump"), work);
        ModFolderTests.Link(Path.Combine(mods, "sharp-signs", "more"), home);
        Assert.AreEqual("Your mods were copied here, and new saves come into this folder. A link inside a mod was left out.", await port.TakeFolderAsync(next));
        Assert.AreEqual("in my work", Saved(Path.Combine(next, "mods", "moon-jump")));
        Assert.AreEqual("sign", Saved(Path.Combine(next, "mods", "sharp-signs")));
        Assert.IsFalse(Path.Exists(Path.Combine(next, "mods", "sharp-signs", "more")));
        Directory.Delete(Path.Combine(mods, "sharp-signs", "more"));
        Directory.Delete(Path.Combine(mods, "moon-jump"));
    }

    [TestMethod]
    public async Task TakeEverythingAlongFromAbsolutePathsExceptWorkInProgress()
    {
        var port = NewPort();
        string mods = Path.Combine(home, "mods #1; today");
        port.PlayerSettings.SetAll([("game", "cards", Cards), ("mods", "folder", mods)]);
        Directory.CreateDirectory(Path.Combine(mods, ".new"));
        Directory.CreateDirectory(Path.Combine(mods, "moon-jump"));
        File.WriteAllText(Path.Combine(mods, ".new", "partial"), "half");
        File.WriteAllText(Path.Combine(mods, "moon-jump", "mod.json"), "whole");
        File.WriteAllText(Path.Combine(mods, "list.json"), "choices");
        Save(Cards, "normal");
        Save(Cards + " with mods", "apart");
        Save(Path.Combine(Cards + " before mods", "2026-12-26 12-00-01"), "before");
        string into = Path.Combine(home, "new home");
        Assert.AreEqual("Your saves and mods were copied here. The old ones stay where they were.", await port.TakeFolderAsync(into));
        Assert.AreEqual(Path.Combine(into, "mods"), port.PlayerSettings.Mods);
        Assert.AreEqual("whole", File.ReadAllText(Path.Combine(into, "mods", "moon-jump", "mod.json")));
        Assert.AreEqual("choices", File.ReadAllText(Path.Combine(into, "mods", "list.json")));
        Assert.IsFalse(Directory.Exists(Path.Combine(into, "mods", ".new")));
        Assert.AreEqual("normal", Saved(port.PlayerSettings.Cards));
        Assert.AreEqual("apart", Saved(Path.Combine(into, "cards with mods")));
        Assert.AreEqual("before", Saved(Path.Combine(into, "cards before mods", "2026-12-26 12-00-01")));
        Assert.AreEqual("normal", Saved(Cards));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task ChoosingAParentNeverClearsTheCardsInUse(bool throughLink)
    {
        var port = NewPort();
        string next = Path.Combine(home, "next"), cards = Path.Combine(next, ".open-ape-new", "cards");
        Save(cards, "recovered");
        await port.TakeFolderAsync(cards);
        Assert.AreEqual(cards, port.PlayerSettings.Cards);
        Save(cards, "new progress");
        string target = throughLink ? Path.Combine(home, "same place") : next;
        if (throughLink) ModFolderTests.Link(target, next);
        try { await Assert.ThrowsAsync<Trouble>(() => port.TakeFolderAsync(target)); }
        finally { if (throughLink) Directory.Delete(target); }
        Assert.AreEqual("new progress", Saved(cards));
        Assert.AreEqual(cards, port.PlayerSettings.Cards);
    }

    [TestMethod]
    [DataRow(" with mods.unfinished", false)]
    [DataRow(@" before mods\unfinished", false)]
    [DataRow(@" before mods\whole", false)]
    [DataRow(@" before mods\whole", true)]
    [DataRow(@" before mods\2026-12-28 12-34-56", false)]
    public async Task CopiesSubjectToCleanupCannotBecomeThePlayersCards(string suffix, bool throughLink)
    {
        var port = NewPort();
        string original = port.PlayerSettings.Cards, temporary = Cards + suffix;
        Save(Cards, "normal");
        Save(temporary, "unfinished");
        string alias = Path.Combine(home, "backup");
        string target = throughLink ? Path.Combine(alias, "whole", "card1") : temporary;
        if (throughLink) ModFolderTests.Link(alias, Path.GetDirectoryName(temporary)!);
        try
        {
            var trouble = await Assert.ThrowsAsync<Trouble>(() => port.TakeFolderAsync(target));
            StringAssert.Contains(trouble.Advice, "Copy");
        }
        finally { if (throughLink) Directory.Delete(alias); }
        Assert.AreEqual(original, port.PlayerSettings.Cards);
        Assert.AreEqual("unfinished", Saved(temporary));
        Assert.AreEqual("normal", Saved(Cards));
    }

    [TestMethod]
    [DataRow("cards", false)]
    [DataRow("card1", false)]
    [DataRow("cards", true)]
    [DataRow("cards/card1", true)]
    [DataRow("cards/card2", true)]
    [DataRow("cards with mods/card1", true)]
    public async Task AFolderCannotAdoptALinkIntoATemporaryCopy(string child, bool profile)
    {
        var port = NewPort();
        string original = port.PlayerSettings.Cards, temporary = Cards + " with mods.unfinished";
        string folder = Directory.CreateDirectory(Path.Combine(home, "another place")).FullName;
        if (profile) File.WriteAllText(Path.Combine(folder, port.SettingsName), "[game]\n");
        string link = Path.GetFullPath(Path.Combine(folder, child));
        Directory.CreateDirectory(Path.GetDirectoryName(link)!);
        Save(temporary, "unfinished");
        ModFolderTests.Link(link, child == "cards" ? temporary : Path.Combine(temporary, "card1"));
        try { await Assert.ThrowsAsync<Trouble>(() => port.TakeFolderAsync(folder)); }
        finally { Directory.Delete(link); }
        Assert.AreEqual(original, port.PlayerSettings.Cards);
        Assert.AreEqual("unfinished", Saved(temporary));
    }

    [TestMethod]
    public void ALogAtTheVolumeRootCannotMarkTheWholeDriveAsASession()
    {
        // Use a name relative to the root so only a probe there can find it, without writing to the root.
        string log = Path.Combine(home, "loose.log");
        File.WriteAllText(log, "started");
        Assert.IsFalse(ModSaves.SubjectToCleanup(Cards, Path.GetRelativePath(Path.GetPathRoot(home)!, log)));
        // A session right below a log folder still counts, even without a date in its name.
        Assert.IsTrue(ModSaves.SubjectToCleanup(Cards, "loose.log"));
    }

    [TestMethod]
    [DataRow("cards")]
    [DataRow("slot")]
    [DataRow("link")]
    [DataRow("profile")]
    public async Task ALogCopyCannotBecomeTheLiveSaves(string choice)
    {
        var port = NewPort();
        string original = port.PlayerFolder;
        string session = Path.Combine(home, "my logs", "2026-12-28 12-34-56");
        string copy = Path.Combine(session, "cards");
        Save(copy, "recovered");
        File.WriteAllText(Path.Combine(session, choice == "link" ? "ae3-port.log" : TinyPort.Name + ".log"), "started");
        string alias = Path.Combine(home, "linked cards");
        string profile = Directory.CreateDirectory(Path.Combine(home, "profile")).FullName;
        File.WriteAllText(Path.Combine(profile, port.SettingsName), $"[game]\ncards = {copy}\n");
        if (choice == "link") ModFolderTests.Link(alias, copy);
        string target = choice switch
        {
            "slot" => Path.Combine(copy, "card1"), "link" => alias, "profile" => profile, _ => copy,
        };
        try { await Assert.ThrowsAsync<Trouble>(() => port.TakeFolderAsync(target)); }
        finally { if (choice == "link") Directory.Delete(alias); }
        Assert.AreEqual(original, port.PlayerFolder);
        Assert.IsFalse(File.Exists(port.PlayerSettings.FilePath));
        Assert.AreEqual("recovered", Saved(copy));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task AProfileCannotPointBackIntoAnAutomaticBackup(bool interrupted)
    {
        var port = NewPort();
        string original = port.PlayerFolder, next = Path.Combine(home, "next");
        string copy = Path.Combine(port.PlayerSettings.Cards + " before mods", "2026-12-28 12-34-56");
        Save(copy, "older");
        Save(Path.Combine(Path.GetDirectoryName(copy)!, "2026-12-29 12-34-56"), "newer");
        string place = interrupted ? ReadyTransfer(port, next).Stage : Directory.CreateDirectory(next).FullName;
        new PortSettings(Path.Combine(place, port.SettingsName), null).Set("game", "cards", Path.GetRelativePath(next, copy));
        await Assert.ThrowsAsync<Trouble>(() => port.TakeFolderAsync(next));
        Assert.AreEqual(original, port.PlayerFolder);
        Assert.AreEqual("older", Saved(copy));
        if (interrupted)
        {
            Assert.IsTrue(File.Exists(Path.Combine(place, "ready")));
            Assert.AreEqual("cards", Saved(Path.Combine(place, "cards")));
            Assert.IsFalse(File.Exists(Path.Combine(next, port.SettingsName)));
        }
    }

    [TestMethod]
    public async Task DisabledCardsStayOffWhenChoosingAndMovingAProfile()
    {
        var port = NewPort();
        string profile = Directory.CreateDirectory(Path.Combine(home, "profile")).FullName;
        File.WriteAllText(Path.Combine(profile, port.SettingsName), "[game]\ncards =\n");
        await port.TakeFolderAsync(profile);
        Assert.AreEqual("", port.PlayerSettings.Cards);
        await port.TakeFolderAsync(Path.Combine(home, "moved"));
        Assert.AreEqual("", port.PlayerSettings.Cards);
    }

    [TestMethod]
    public async Task ARecoveredCardKeepsItsProgressAfterSwitchingAway()
    {
        var port = NewPort();
        string next = Path.Combine(home, "next"), cards = Path.Combine(next, ".open-ape-new", "cards");
        Save(cards, "recovered");
        await port.TakeFolderAsync(cards);
        Save(cards, "new progress");
        Save(Cards, "other");
        await port.TakeFolderAsync(Cards);
        string said = await port.TakeFolderAsync(next);
        Assert.AreEqual("other", Saved(port.PlayerSettings.Cards));
        string kept = Directory.GetDirectories(next, ".open-ape-new-*").Single();
        Assert.AreEqual("new progress", Saved(Path.Combine(kept, "cards")));
        StringAssert.Contains(said, Path.GetFileName(kept));
    }

    [TestMethod]
    public async Task AnUnknownFolderIsNotAnInterruptedCopy()
    {
        var port = NewPort();
        string next = Path.Combine(home, "next"), other = Path.Combine(next, ".open-ape-new", "my backup");
        Save(other, "mine");
        await Assert.ThrowsAsync<Trouble>(() => port.TakeFolderAsync(next));
        Assert.AreEqual("mine", Saved(other));
    }

    [TestMethod]
    public async Task AFailedMoveLeavesNothingThatTheNextOneTakesForSaves()
    {
        var port = NewPort();
        string original = port.PlayerFolder, next = Path.Combine(home, "new folder");
        port.PlayerSettings.Set("game", "cards", Cards);
        foreach (string folder in new[] { Cards, Cards + " with mods", Path.Combine(Cards + " before mods", "2026-12-26 12-00-01"), Path.Combine(original, "mods", "moon-jump") })
            Save(folder, folder);
        string busy = Path.Combine(original, "mods", "moon-jump", "card1", "save");
        using (File.Open(busy, FileMode.Open, FileAccess.Read, FileShare.None))
            await Assert.ThrowsAsync<Trouble>(() => port.TakeFolderAsync(next));
        Assert.AreEqual(original, port.PlayerFolder);
        Assert.IsFalse(Directory.Exists(next) && Directory.EnumerateFileSystemEntries(next).Any());

        // The launcher was closed in the middle of the next try.
        Save(Path.Combine(next, ".open-ape-new", "cards"), "half");
        await port.TakeFolderAsync(next);
        Assert.AreEqual(next, port.PlayerFolder);
        Assert.AreEqual(Cards, Saved(Path.Combine(next, "cards")));
        Assert.AreEqual(Cards + " with mods", Saved(Path.Combine(next, "cards with mods")));
        Assert.HasCount(1, new ModSaves(port.PlayerSettings.Cards).Copies());
        Assert.IsTrue(File.Exists(Path.Combine(next, "mods", "moon-jump", "card1", "save")));
        Assert.IsFalse(Path.Exists(Path.Combine(next, ".open-ape-new")));
        Assert.AreEqual(Cards, Saved(Cards));
    }

    // A completed copy, just before the first rename. Each part still has its transfer marker.
    static (string Stage, string Stamp, string[] Parts) ReadyTransfer(Port port, string next)
    {
        string stage = Path.Combine(next, ".open-ape-new");
        string[] parts = ["mods", "cards with mods", "cards before mods", "cards", port.SettingsName];
        string stamp = Guid.NewGuid().ToString("N");
        foreach (string part in parts[..^1])
        {
            string from = Path.Combine(port.PlayerFolder, part);
            Save(from, part);
            Save(Path.Combine(stage, part), part);
            File.WriteAllText(Path.Combine(stage, part, ".open-ape-" + stamp), "");
        }
        port.PlayerSettings.Set("sound", "volume", "44");
        File.Copy(port.PlayerSettings.FilePath, Path.Combine(stage, port.SettingsName));
        File.WriteAllLines(Path.Combine(stage, "ready"), [port.PlayerFolder, stamp, .. parts]);
        return (stage, stamp, parts);
    }

    [TestMethod]
    [DataRow(1)]
    [DataRow(2)]
    [DataRow(3)]
    [DataRow(4)]
    [DataRow(5)]
    public async Task InterruptedTransferFinishesAfterEachRename(int moved)
    {
        var port = NewPort();
        string next = Path.Combine(home, "next");
        var (stage, stamp, parts) = ReadyTransfer(port, next);
        foreach (string part in parts.Take(moved)) Directory.Move(Path.Combine(stage, part), Path.Combine(next, part));
        await port.TakeFolderAsync(next);
        Assert.AreEqual(next, port.PlayerFolder);
        Assert.AreEqual("44", port.PlayerSettings.Get("sound", "volume"));
        foreach (string part in parts[..^1])
        {
            Assert.AreEqual(part, Saved(Path.Combine(next, part)));
            Assert.IsFalse(File.Exists(Path.Combine(next, part, ".open-ape-" + stamp)));
        }
        Assert.IsFalse(Path.Exists(stage));
    }

    [TestMethod]
    [DataRow(1)]
    [DataRow(3)]
    public async Task ATransferStopsBeforeRestoringALinkToAnUnfinishedCopy(int moved)
    {
        var port = NewPort();
        string original = port.PlayerFolder, next = Path.Combine(home, "next");
        var (stage, stamp, parts) = ReadyTransfer(port, next);
        // The normal cards were already put away when this profile was copied.
        Directory.Delete(Path.Combine(stage, "cards"), true);
        string ready = Path.Combine(stage, "ready");
        string[] record = [original, stamp, .. parts.Where(part => part != "cards")];
        File.WriteAllLines(ready, record);
        foreach (string part in parts.Take(moved)) Directory.Move(Path.Combine(stage, part), Path.Combine(next, part));
        string before = Path.Combine(moved == 3 ? next : stage, "cards before mods");
        string link = Path.Combine(Directory.CreateDirectory(Path.Combine(before, "whole")).FullName, "card1");
        string temporary = Path.Combine(next, "cards with mods.unfinished");
        Save(temporary, "only copy");
        ModFolderTests.Link(link, Path.Combine(temporary, "card1"));
        try
        {
            await Assert.ThrowsAsync<Trouble>(() => port.TakeFolderAsync(next));
            Assert.AreEqual(original, port.PlayerFolder);
            Assert.AreEqual("cards", Saved(port.PlayerSettings.Cards));
            Assert.AreEqual("only copy", Saved(temporary));
            Assert.IsTrue(Files.IsLink(link));
            Assert.IsTrue(File.Exists(Path.Combine(before, ".open-ape-" + stamp)));
            Assert.IsTrue(File.Exists(Path.Combine(stage, port.SettingsName)));
            Assert.IsFalse(Path.Exists(Path.Combine(next, "cards")));
            CollectionAssert.AreEqual(record, File.ReadAllLines(ready));
        }
        finally { Directory.Delete(link); }
    }

    [TestMethod]
    public async Task ARecoveredProfileChecksCustomCardsBeforeRenamingTheSettings()
    {
        var port = NewPort();
        string original = port.PlayerFolder, next = Path.Combine(home, "next");
        var (stage, _, parts) = ReadyTransfer(port, next);
        foreach (string part in parts[..^1]) Directory.Move(Path.Combine(stage, part), Path.Combine(next, part));
        string settings = Path.Combine(stage, port.SettingsName);
        new PortSettings(settings, null).Set("game", "cards", "progress");
        string before = Directory.CreateDirectory(Path.Combine(next, "progress before mods")).FullName;
        string link = Path.Combine(before, "whole"), temporary = Path.Combine(next, "progress with mods.unfinished");
        Save(temporary, "only copy");
        ModFolderTests.Link(link, temporary);
        try
        {
            // An attempted rename would hit a sharing violation before the conflict could be reported.
            using var reader = File.OpenRead(settings);
            var trouble = await Assert.ThrowsAsync<Trouble>(() => port.TakeFolderAsync(next));
            StringAssert.Contains(trouble.Message, "link");
            Assert.AreEqual(original, port.PlayerFolder);
            Assert.AreEqual("only copy", Saved(temporary));
            Assert.IsTrue(File.Exists(Path.Combine(stage, "ready")));
        }
        finally { Directory.Delete(link); }
    }

    [TestMethod]
    public async Task AnInterruptedTransferCannotBringInNewCodePermissions()
    {
        var port = NewPort();
        string original = port.PlayerFolder, next = Path.Combine(home, "next");
        var (stage, _, _) = ReadyTransfer(port, next);
        var staged = new PortSettings(Path.Combine(stage, port.SettingsName), null);
        string sum = new('b', 64);
        staged.Set("allowed code", "moon-jump", sum);
        await Assert.ThrowsAsync<Trouble>(() => port.TakeFolderAsync(next));
        Assert.AreEqual(original, port.PlayerFolder);
        Assert.IsNull(port.PlayerSettings.Get("allowed code", "moon-jump"));
        Assert.IsTrue(File.Exists(Path.Combine(stage, "ready")));
        Assert.AreEqual(sum, staged.Get("allowed code", "moon-jump"));

        // A retry of a move with the player's own permission can still finish.
        port.PlayerSettings.Set("allowed code", "moon-jump", sum);
        await port.TakeFolderAsync(next);
        Assert.AreEqual(next, port.PlayerFolder);
        Assert.AreEqual(sum, port.PlayerSettings.Get("allowed code", "moon-jump"));
    }

    [TestMethod]
    public async Task RetryNeverReplacesUnrelatedFiles()
    {
        var port = NewPort();
        string next = Path.Combine(home, "next"), stage = Path.Combine(next, ".open-ape-new");
        Save(Path.Combine(port.PlayerFolder, "mods"), "mine");
        Save(Path.Combine(next, "mods"), "somebody else");
        Save(Path.Combine(stage, "cards"), "copy");
        File.WriteAllLines(Path.Combine(stage, "ready"), [port.PlayerFolder, Guid.NewGuid().ToString("N"), "mods", "cards"]);
        await Assert.ThrowsAsync<Trouble>(() => port.TakeFolderAsync(next));
        Assert.AreEqual("somebody else", Saved(Path.Combine(next, "mods")));
        Assert.AreEqual("copy", Saved(Path.Combine(stage, "cards")));
    }

    [TestMethod]
    public async Task IfOnePartCannotFollowTheOthersGoBack()
    {
        var port = NewPort();
        string original = port.PlayerFolder, next = Path.Combine(home, "next");
        var (stage, _, parts) = ReadyTransfer(port, next);
        // Prevent the second rename only. The first part has to go back so a retry can finish.
        using (File.OpenRead(Path.Combine(stage, "cards with mods", "card1", "save")))
            await Assert.ThrowsAsync<Trouble>(() => port.TakeFolderAsync(next));
        Assert.AreEqual(original, port.PlayerFolder);
        Assert.IsFalse(Path.Exists(Path.Combine(next, "mods")));
        Assert.AreEqual("mods", Saved(Path.Combine(stage, "mods")));
        Assert.IsTrue(File.Exists(Path.Combine(stage, "ready")));
        await port.TakeFolderAsync(next);
        Assert.AreEqual(next, port.PlayerFolder);
        foreach (string part in parts[..^1]) Assert.AreEqual(part, Saved(Path.Combine(next, part)));
        Assert.IsFalse(Path.Exists(stage));
    }
}
