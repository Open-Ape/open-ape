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

    [TestMethod]
    public void EveryEntryOfTheGameListIsComplete()
    {
        Assert.IsNotEmpty(Game.All);
        foreach (var game in Game.All)
        {
            Assert.StartsWith("https://", game.Page);
            Assert.EndsWith(".exe", game.Program);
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
        foreach (var game in Game.All)
            foreach (var disc in game.Discs)
                foreach (var state in Enum.GetValues<DiscState>())
                {
                    var (answer, advice) = GameCard.Describe(game, Image(state, disc));
                    foreach (var text in new[] { answer, advice })
                    {
                        Assert.EndsWith(".", text);
                        Assert.DoesNotContain("!", text);
                    }
                }
    }

    [TestMethod]
    public void AnswersNameTheVersion()
    {
        var discs = TinyDisc.Game.Discs;
        Assert.AreEqual(("This is the American version, and the copy is complete.", "The port is made for this version first."),
            GameCard.Describe(TinyDisc.Game, Image(DiscState.Complete, discs[0])));
        Assert.AreEqual(("This is the European version, and the copy is complete.", "The port is made for the American version first. This one comes later."),
            GameCard.Describe(TinyDisc.Game, Image(DiscState.Complete, discs[1])));
        Assert.AreEqual("This is the American version, but it is damaged or changed.",
            GameCard.Describe(TinyDisc.Game, Image(DiscState.Damaged, discs[0])).Answer);
        Assert.AreEqual("It is not certain yet which version this is.",
            GameCard.Describe(TinyDisc.Game, Image(DiscState.Recognised, discs[2])).Answer);
    }

    [TestMethod]
    [DataRow("SCKA-20062", "This is another game or an unknown version (SCKA-20062).")]
    [DataRow(null, "This is another game or an unknown version.")]
    public void UnknownVersionIsNotCalledAnotherGame(string? serial, string expected) =>
        Assert.AreEqual(expected, GameCard.Describe(TinyDisc.Game, Image(DiscState.OtherGame) with { Serial = serial }).Answer);

    [TestMethod]
    public void PlayPassesTheDiscToTheProgramNextToTheLauncher()
    {
        var start = GameCard.StartOf(TinyDisc.Game, Image(DiscState.Complete));
        Assert.AreEqual(Path.Combine(AppContext.BaseDirectory, "example", "example.exe"), start.FileName);
        CollectionAssert.AreEqual(new[] { "--disc", @"C:\Games\My disc.iso" }, start.ArgumentList);
    }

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
    [DataRow("")]
    [DataRow("{ \"Example\": ")]
    [DataRow("null")]
    [DataRow("[]")]
    [DataRow("{ \"Example\": null }")]
    [DataRow("{ \"Example\": { \"Path\": null, \"Size\": 1, \"Changed\": \"2026-01-01\" } }")]
    [DataRow("{ \"Example\": { \"Path\": 5 } }")]
    public void DamagedSettingsAreNoError(string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsFile)!);
        File.WriteAllText(SettingsFile, content);
        var settings = new Settings(SettingsFile);
        Assert.IsNull(settings.PathFor(TinyDisc.Game));

        settings.Remember(TinyDisc.Game, Image(DiscState.Complete));
        Assert.IsNotNull(new Settings(SettingsFile).PathFor(TinyDisc.Game));
    }

    [TestMethod]
    public void SettingsThatCannotBeWrittenAreNoError()
    {
        Directory.CreateDirectory(SettingsFile);  // a folder is in the way
        new Settings(SettingsFile).Remember(TinyDisc.Game, Image(DiscState.Complete));
    }
}
