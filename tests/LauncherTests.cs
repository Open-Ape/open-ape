namespace OpenApe.Tests;

[TestClass]
public sealed class LauncherTests
{
    readonly string folder = Directory.CreateTempSubdirectory("open-ape-test-").FullName;

    [TestCleanup]
    public void DeleteFolder() => Directory.Delete(folder, recursive: true);

    string SettingsFile => Path.Combine(folder, "new", "launcher.json");

    static DiscImage Image(DiscState state, Disc? disc = null) => new(@"C:\Games\My disc.iso", state)
    {
        Size = 5, Changed = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc).AddTicks(67), Game = TinyDisc.Game, Disc = disc,
    };

    static Manifest Port(string version, bool allDiscs = false) => Manifest.Read(new TinyPort(version, allDiscs: allDiscs).List, TinyPort.Name);

    [TestMethod]
    public void EveryEntryOfTheGameListIsComplete()
    {
        Assert.IsNotEmpty(Game.All);
        foreach (var game in Game.All)
        {
            Assert.StartsWith("https://", game.Page);
            Assert.MatchesRegex("^[A-Za-z0-9-]+/[A-Za-z0-9-]+$", game.Repository);
            Assert.IsLessThan(0, game.Name.IndexOfAny(Path.GetInvalidFileNameChars()), "It is the name of a folder too.");
            Assert.IsTrue(game.Discs.Any(d => d.Runs == Runs.Now), $"{game.Name}: which version does the port run first?");
            foreach (var disc in game.Discs)
            {
                Assert.MatchesRegex("^[A-Z]{4}_[0-9]{3}\\.[0-9]{2}$", disc.Boot);
                Assert.MatchesRegex("^[0-9a-f]{32}$", disc.Md5);
                Assert.MatchesRegex("^[0-9a-f]{40}$", disc.ProgramSha1 ?? new string('0', 40));
                Assert.AreEqual(0, disc.Size % 2048, disc.Name);
                Assert.IsTrue(disc.ProgramSha1 is not null || disc.Runs == Runs.Never, disc.Name);
                var namesake = game.Discs.First(d => d.Boot == disc.Boot);
                Assert.IsTrue(namesake.Runs != Runs.Never || disc.Runs == Runs.Never, $"{disc.Name} has to come before {namesake.Name}");
            }
        }
    }

    [TestMethod]
    public void EveryStateHasAPlainAnswer()
    {
        Manifest? one = Port("0.1.0"), all = Port("0.2.0", allDiscs: true);
        foreach (var game in Game.All)
            foreach (var disc in game.Discs)
                foreach (var state in Enum.GetValues<DiscState>())
                {
                    foreach (var (here, newest) in new[] { (null, null), (null, all), (one, null), (one, all), (one, one), (all, all) })
                    {
                        var (answer, advice) = GameCard.Describe(game, Image(state, disc), here, newest);
                        foreach (var text in new[] { answer, advice })
                        {
                            Assert.EndsWith(".", text);
                            Assert.DoesNotContain("!", text);
                        }
                    }
                }
    }

    [TestMethod]
    public void AnswersNameTheVersion()
    {
        var discs = TinyDisc.Game.Discs;
        Assert.AreEqual(("This is the American version, and the copy is complete.", "The port runs this version."),
            GameCard.Describe(TinyDisc.Game, Image(DiscState.Complete, discs[0]), null));
        Assert.AreEqual("The port runs the American version so far, but not this one.",
            GameCard.Describe(TinyDisc.Game, Image(DiscState.Complete, discs[1] with { Runs = Runs.Later }), Port("0.1.0"), Port("0.1.0")).Advice);
        Assert.AreEqual("This is the American version, but it is damaged or changed.",
            GameCard.Describe(TinyDisc.Game, Image(DiscState.Damaged, discs[0]), null).Answer);
        Assert.AreEqual("It is not certain yet which version this is.",
            GameCard.Describe(TinyDisc.Game, Image(DiscState.Recognised, discs[3]), null).Answer);
    }

    [TestMethod]
    public void VersionOfThePortDecidesWhichDiscRuns()
    {
        Manifest one = Port("0.1.0"), next = Port("0.1.1"), all = Port("0.2.0", allDiscs: true);
        string Advice(int disc, Manifest? here, Manifest? newest) => GameCard.Describe(TinyDisc.Game, Image(DiscState.Complete, TinyDisc.Game.Discs[disc]), here, newest).Advice;
        const string runs = "The port runs this version.", not = "The port runs the American version so far, but not this one.";
        foreach (int other in new[] { 1, 2 })
        {
            Assert.AreEqual(runs, Advice(other, null, null), "nothing is known yet: as the list of games says");
            Assert.AreEqual(runs, Advice(other, null, all));
            Assert.AreEqual(not, Advice(other, null, one));
            Assert.AreEqual(runs, Advice(other, all, null));
            Assert.AreEqual(runs, Advice(other, all, one), "the version here is newer than the one on GitHub");
            Assert.AreEqual("Version 0.1.0 of the port cannot run it yet, but the new version 0.2.0 can.", Advice(other, one, all));
            Assert.AreEqual("Version 0.1.0 of the port cannot run it. Perhaps a newer one can.", Advice(other, one, null));
            Assert.AreEqual(not, Advice(other, one, next));
        }
        foreach (var here in new[] { null, one, all }) Assert.AreEqual(runs, Advice(0, here, all));
        Assert.AreEqual(Runs.Never, TinyDisc.Game.Discs[3].RunsWith(all));
        Assert.AreEqual("American version", TinyDisc.Game.NamesFor(one));
        Assert.AreEqual("American, European or Japanese version", TinyDisc.Game.NamesFor(all));
    }

    [TestMethod]
    public void LauncherKnowsTheThreeVersionsOfApeEscape3()
    {
        var game = Game.All[0];
        var playable = game.Discs.Where(d => d.Runs == Runs.Now);
        CollectionAssert.AreEqual(new[] { "SCUS_975.01", "SCES_536.42", "SCPS_150.96" }, playable.Select(d => d.Boot).Distinct().ToArray());
        var undub = playable.Single(d => d.Name == "American version with Japanese voices");
        Assert.AreEqual((game.First.Boot, game.First.ProgramSha1), (undub.Boot, undub.ProgramSha1));
        Assert.AreEqual("American, European or Japanese version", game.NamesFor(null));
        Assert.AreEqual("European version", RegionalContent.In(game, RegionalContent.European)?.Name);
        Assert.AreEqual("Japanese version", RegionalContent.In(game, RegionalContent.Japanese)?.Name);
    }

    [TestMethod]
    [DataRow("SCKA-20062", "This is another game or an unknown version (SCKA-20062).")]
    [DataRow(null, "This is another game or an unknown version.")]
    public void UnknownVersionIsNotCalledAnotherGame(string? serial, string expected) =>
        Assert.AreEqual(expected, GameCard.Describe(TinyDisc.Game, Image(DiscState.OtherGame) with { Serial = serial }, null).Answer);

    [TestMethod]
    public void ChoiceAndSumAreRemembered()
    {
        var image = Image(DiscState.Complete) with { Md5 = "sum" };
        var settings = new Settings(SettingsFile);
        Assert.IsNull(settings.PathFor(TinyDisc.Game));
        settings.Remember(TinyDisc.Game, image);

        settings = new Settings(SettingsFile);
        Assert.AreEqual(image.FilePath, settings.PathFor(TinyDisc.Game));
        Assert.AreEqual("sum", settings.Md5Of(image));
        Assert.IsNull(settings.Md5Of(image with { Size = 6 }));
        Assert.IsNull(settings.Md5Of(image with { Changed = image.Changed.AddTicks(1) }));
        Assert.IsNull(settings.Md5Of(image with { FilePath = @"C:\Games\Another.iso" }));
    }

    [TestMethod]
    public void ImagesOfSeveralVersionsAreCheckedOnlyOnce()
    {
        var images = Enumerable.Range(1, 8).Select(i => Image(DiscState.Complete) with { FilePath = $@"C:\Games\{i}.iso", Md5 = $"sum {i}" }).ToArray();
        foreach (var image in images[..3]) new Settings(SettingsFile).Remember(TinyDisc.Game, image);
        var settings = new Settings(SettingsFile);
        foreach (var image in images[..3]) Assert.AreEqual(image.Md5, settings.Md5Of(image));
        Assert.IsNull(settings.Md5Of(images[0] with { Changed = images[0].Changed.AddTicks(1) }));

        settings.Remember(TinyDisc.Game, images[0] with { State = DiscState.Damaged });  // now a bad copy lies in its place
        Assert.IsNull(settings.Md5Of(images[0]));
        settings.Remember(TinyDisc.Game, images[1]);
        Assert.IsNull(settings.Md5Of(images[0]));
        Assert.AreEqual("sum 3", settings.Md5Of(images[2]));

        foreach (var image in images[3..]) settings.Remember(TinyDisc.Game, image);
        Assert.AreEqual(images[7].FilePath, settings.PathFor(TinyDisc.Game));
        Assert.AreEqual("sum 2", settings.Md5Of(images[1]));
        Assert.IsNull(settings.Md5Of(images[2]), "the oldest ones go");
    }

    [TestMethod]
    public void BetterCopyInThePlaceOfABadOneIsCheckedAgain()
    {
        var path = Path.Combine(folder, "disc.iso");
        var settings = new Settings(SettingsFile);
        DiscImage Copy(byte[] content)
        {
            File.WriteAllBytes(path, content);
            File.SetLastWriteTimeUtc(path, new DateTime(2026, 1, 2));  // copying keeps the time stamp of the source
            return DiscImage.Read(path, [TinyDisc.Game]);
        }
        DiscState CheckAndRemember(DiscImage image)
        {
            image = image.Check(_ => { }, CancellationToken.None);
            settings.Remember(TinyDisc.Game, image);
            return image.State;
        }

        byte[] damaged = [.. TinyDisc.American[..^1], 0];
        foreach (var (bad, good) in new[] { (damaged, TinyDisc.American), (TinyDisc.Beta, TinyDisc.European) })
        {
            Assert.AreNotEqual(DiscState.Complete, CheckAndRemember(Copy(bad)));
            var image = Copy(good);
            Assert.IsNull(settings.Md5Of(image), "the sum of the bad copy");
            Assert.AreEqual(DiscState.Complete, CheckAndRemember(image));
            Assert.IsNotNull(settings.Md5Of(image));
        }
    }

    [TestMethod]
    [DataRow("", true)]
    [DataRow("{ \"Example\": ", true)]
    [DataRow("null", true)]
    [DataRow("[]", true)]
    [DataRow("{ \"Example\": null }", true)]
    [DataRow("{ \"Example\": { \"Path\": null, \"Size\": 1, \"Changed\": \"2026-01-01\" } }", false)]
    [DataRow("{ \"Example\": { \"Path\": 5 } }", true)]
    [DataRow("{ \"Example\": { \"Path\": \"a\", \"Earlier\": [null, { }] } }", false)]
    public void DamagedSettingsAreNoError(string content, bool needsRepair)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsFile)!);
        File.WriteAllText(SettingsFile, content);
        var settings = new Settings(SettingsFile);
        if (!content.Contains("Earlier")) Assert.IsNull(settings.PathFor(TinyDisc.Game));
        Assert.IsNull(settings.Md5Of(Image(DiscState.Complete)));

        if (needsRepair)
        {
            // A cache update must not replace preferences that the launcher could not read.
            Assert.IsFalse(settings.AsksFor(TinyDisc.Game));
            Assert.Throws<Trouble>(() => settings.SetAsks(TinyDisc.Game, true));
            settings.Remember(TinyDisc.Game, Image(DiscState.Complete));
            Assert.AreEqual(Image(DiscState.Complete).FilePath, settings.PathFor(TinyDisc.Game));
            Assert.AreEqual(content, File.ReadAllText(SettingsFile));
            Assert.IsNull(new Settings(SettingsFile).PathFor(TinyDisc.Game));
            File.WriteAllText(SettingsFile, """{"Example":{"Ask":false}}""");  // the player restores a good copy
        }
        settings.Remember(TinyDisc.Game, Image(DiscState.Complete));
        Assert.IsNotNull(new Settings(SettingsFile).PathFor(TinyDisc.Game));
        Assert.AreEqual(!needsRepair, new Settings(SettingsFile).AsksFor(TinyDisc.Game));
    }

    [TestMethod]
    public void SettingsThatCannotBeWrittenAreNoError()
    {
        Directory.CreateDirectory(SettingsFile);  // a folder is in the way
        new Settings(SettingsFile).Remember(TinyDisc.Game, Image(DiscState.Complete));
    }
}
