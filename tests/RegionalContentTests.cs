namespace OpenApe.Tests;

[TestClass]
public sealed class RegionalContentTests
{
    readonly string folder = Directory.CreateTempSubdirectory("open-ape-test-").FullName;

    [TestCleanup]
    public void DeleteFolder() => Directory.Delete(folder, recursive: true);

    string Template { get { var file = Path.Combine(folder, "usual.ini"); File.WriteAllText(file, TinyPort.UsualSettings + TinyPort.MoreSettings); return file; } }

    PortSettings Settings(string game)
    {
        var file = Path.Combine(folder, "example-port.ini");
        File.WriteAllText(file, "[game]\n" + game);
        return new(file, Template);
    }

    static Replacement What(string key) => RegionalContent.Choices.Append(RegionalContent.Costumes).Single(c => c.Key == key);

    [TestMethod]
    [DataRow("voices", "", "us")]
    [DataRow("voices", "voices = FR", "fr")]
    [DataRow("voices", "voices = de ; as my friend has it", "de")]
    [DataRow("voices", "voices = it\nvoices = klingon", "it", DisplayName = "the last one that is understood")]
    [DataRow("monkey_text", "monkey_text = jp", "us", DisplayName = "there is no such text")]
    [DataRow("tape30", "tape30 = uk", "us", DisplayName = "the European film of tape 30")]
    [DataRow("tape30", "tape30 = jp", "jp")]
    [DataRow("films", "films = uk", "us", DisplayName = "the European films")]
    [DataRow("films", "films = jp", "jp")]
    [DataRow("title", "title = uk", "us", DisplayName = "the European title")]
    [DataRow("title", "title = jp", "jp")]
    [DataRow("jp_costumes", "jp_costumes = on", "yes")]
    [DataRow("jp_costumes", "jp_costumes = 0", "no")]
    [DataRow("jp_costumes", "jp_costumes = perhaps", "no")]
    public void ValuesAreReadAsThePortReadsThem(string key, string line, string expected) =>
        Assert.AreEqual(expected, RegionalContent.Now(Settings(line), What(key)));

    [TestMethod]
    public void OnlyAnImageThatIsNeededCanBeLost()
    {
        string europe = Path.Combine(folder, "Europe.iso"), japan = Path.Combine(folder, "Japan.iso");
        LostDisc? Lost(string game) => RegionalContent.LostAsync(TinyDisc.Game, Settings(game)).Result;
        Assert.IsNull(Lost(""));
        Assert.IsNull(Lost("pal_disc = gone.iso\njp_disc = gone.iso"), "nothing is taken from them");
        Assert.IsNull(Lost("pal_disc = gone.iso\ntape30 = uk"), "the port does not take this one");
        Assert.AreEqual(new(RegionalContent.European, "", false), Lost("voices = fr"));
        Assert.AreEqual(new(RegionalContent.European, europe, false), Lost("pal_disc = Europe.iso\nvoices = fr"));
        Assert.AreEqual(new(RegionalContent.Japanese, japan, false), Lost($"jp_disc = \"{japan}\" ; mine\njp_costumes = yes"));
        Assert.IsFalse(Lost("pal_disc = X:\\con\\<|>\nvoices = fr")!.IsThere);
        File.WriteAllBytes(europe, TinyDisc.European);
        Assert.IsNull(Lost("pal_disc = Europe.iso\nvoices = fr"));
        File.WriteAllBytes(europe, TinyDisc.European[..^1]);
        Assert.AreEqual(new(RegionalContent.European, europe, true), Lost("pal_disc = Europe.iso\nvoices = fr"));
    }

    [TestMethod]
    public void OlderPortNeedsNoSecondDisc()
    {
        var usual = Path.Combine(folder, "old.ini");
        File.WriteAllText(usual, TinyPort.UsualSettings);
        var settings = new PortSettings(Settings("voices = fr").FilePath, usual);
        Assert.IsFalse(RegionalContent.IsIn(settings));
        Assert.IsNull(RegionalContent.LostAsync(TinyDisc.Game, settings).Result);
    }

    [TestMethod]
    public void AmericanAgainKeepsEverythingElse()
    {
        const string own = "; mine\npal_disc = Europe.iso\nvoices = fr ; or de\njp_costumes = yes\ncards = my cards\n";
        var settings = Settings(own);
        var once = settings.CopyTo(Path.Combine(folder, "once.ini"));
        RegionalContent.UseAmerican(once);
        Assert.AreEqual("[game]\n" + own, File.ReadAllText(settings.FilePath));
        foreach (var what in RegionalContent.Choices.Append(RegionalContent.Costumes)) Assert.AreEqual(what.Own, RegionalContent.Now(once, what));
        Assert.AreEqual((settings.Cards, "Europe.iso"), (once.Cards, once.Get("game", "pal_disc")));

        // Somebody who has no settings yet gets the usual ones.
        var fresh = new PortSettings(Path.Combine(folder, "none", "example-port.ini"), Template).CopyTo(Path.Combine(folder, "none", "once.ini"));
        Assert.AreEqual(File.ReadAllText(Template), File.ReadAllText(fresh.FilePath));
    }
}
