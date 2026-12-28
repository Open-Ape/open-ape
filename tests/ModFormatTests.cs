using System.Text.Json;
using System.Text.RegularExpressions;

namespace OpenApe.Tests;

[TestClass]
public sealed class ModFormatTests
{
    internal static string Example(string path) => Path.Combine(AppContext.BaseDirectory, "examples", path);

    static readonly string[] Table = File.ReadAllLines(Example("README.md"));

    // What this needs is only on the PC of somebody who also has the port. A test that did nothing must not look like a good one.
    internal static string FromThePort(string variable, string what)
    {
        string? value = Environment.GetEnvironmentVariable(variable);
        if (value is null) Assert.Inconclusive($"{variable} does not say where {what} is.");
        return value;
    }

    [TestMethod]
    public void TheExamplesAreTheSameBytesAsInThePort()
    {
        string port = FromThePort("OPEN_APE_MOD_EXAMPLES", "docs/mods/examples of the port");
        string[] Files(string folder) => [.. Directory.GetFiles(folder, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(folder, f)).Order(StringComparer.Ordinal)];
        var names = Files(port);
        Assert.IsNotEmpty(names);
        CollectionAssert.AreEqual(names, Files(Example("")));
        foreach (var name in names) CollectionAssert.AreEqual(File.ReadAllBytes(Path.Combine(port, name)), File.ReadAllBytes(Example(name)), name);
    }

    [TestMethod]
    public void VersionsInTheOrderOfTheTable()
    {
        var versions = Table.Where(line => line.StartsWith("    1.")).Select(line => line.Trim()).ToArray();
        Assert.HasCount(10, versions);
        for (int i = 1; i < versions.Length; i++)
            Assert.IsTrue(PortVersion.From(versions[i])!.CompareTo(PortVersion.From(versions[i - 1])) > 0, versions[i]);
        Assert.IsNull(PortVersion.From("\u0661.0.0"));
        Assert.AreEqual(0, PortVersion.From("1.0.0-beta.02")!.CompareTo(PortVersion.From("1.0.0-beta.2")));
    }

    static IEnumerable<string[]> Rows(string group) => Table.Where(line => line.StartsWith("| `" + group + "/"))
        .Select(line => line.Split('|')[1..^1].Select(cell => cell.Trim(' ', '`')).ToArray());

    [TestMethod]
    public void JsonOfModsAgreesWithTheTable()
    {
        foreach (var row in Rows("json"))
        {
            byte[] bytes = File.ReadAllBytes(Example(row[0]));
            if (row[1] == "broken") Assert.Throws<InvalidDataException>(() => ModJson.Read(bytes), row[0]);
            else
            {
                var value = ModJson.Read(bytes);
                if (row[0] is "json/good-depth-32.json" or "json/good-one-value.json") continue;
                foreach (var pair in value.EnumerateArray())
                    if (pair[0].ValueKind == JsonValueKind.Object && pair[0].TryGetProperty("a", out var a))
                        Assert.AreEqual(pair[1].GetProperty("a").GetDouble(), a.GetDouble());
                    else Assert.IsTrue(JsonElement.DeepEquals(pair[0], pair[1]), pair.ToString());
            }
        }
        var limit = new byte[1 << 20];
        Array.Fill(limit, (byte)' ');
        limit[0] = (byte)'1';
        Assert.AreEqual(1, ModJson.Read(limit).GetInt32());
        Assert.Throws<InvalidDataException>(() => ModJson.Read([.. limit, 32]));
    }

    [TestMethod]
    public void EveryAnswerIsShownAsThePortGaveIt()
    {
        foreach (var row in Rows("check"))
        {
            var lines = File.ReadAllLines(Example(row[0]));
            if (row[0].Contains("/broken-"))
            {
                Assert.Throws<InvalidDataException>(() => ModCheck.Read(lines), row[0]);
                continue;
            }
            var result = ModCheck.Read(lines);
            switch (Path.GetFileName(row[0]))
            {
                case "good-every-state.txt":
                    Assert.HasCount(7, result.Mods);
                    Assert.AreEqual(3, result.Mods.Count(m => m.Fits));
                    Assert.AreEqual(1, result.Mods.Count(m => m.Asks));
                    Assert.AreEqual(3, result.Mods.Count(m => m.State == "left out"));
                    Assert.AreEqual("slow-swim", result.Mods[0].Wins.Single().Over);
                    Assert.AreEqual("nets", Path.GetFileName(result.Mods[6].Folder));
                    Assert.IsFalse(result.Mods.Any(m => m.Id == "golden-net"));
                    Assert.AreEqual("cards with mods", result.Cards);
                    break;
                case "good-no-mods.txt": Assert.IsEmpty(result.Mods); break;
                case "good-no-disc.txt":
                    Assert.AreEqual("", result.Disc);
                    Assert.IsTrue(result.Mods.Single().Fits);
                    break;
                case "good-the-list-is-broken.txt":
                    Assert.IsTrue(result.Mods.Single().Fits);
                    StringAssert.Contains(result.Says.Single(), "no mod runs");
                    break;
                case "good-words-for-people.txt": Assert.AreEqual("A \"name\" \\ with <b>signs</b> & ö 猿", result.Mods.Single().Name); break;
                case string name when name.StartsWith("good-japanese-disc-"):
                    string state = name["good-japanese-disc-".Length..^".txt".Length];
                    if (state == "damaged")  // the image is there, and the port says in words what is wrong with it
                    {
                        Assert.AreEqual(("here", "here", "other_disc"), (result.Mods[0].FromDisc!.State, result.Mods[1].FromDisc!.State, result.Mods[1].Why));
                        Assert.IsTrue(result.Mods[0].Fits && result.Mods[0].FromDisc!.IsAbout(result.Mods[0].Says.Single()), "it stands on the page of the mod");
                        break;
                    }
                    bool isMissing = state is "none" or "gone" or "wrong";
                    foreach (var (mod, needed) in new[] { (result.Mods[0], false), (result.Mods[1], true) })
                    {
                        Assert.AreEqual(new FromDisc("jp", "Two more places", needed, state), mod.FromDisc, row[0]);
                        Assert.AreEqual((isMissing, state == "own"), (mod.FromDisc!.IsMissing, mod.FromDisc.Second is null), row[0]);
                        Assert.AreEqual(isMissing && needed ? "other_disc" : null, mod.Why, row[0]);
                    }
                    if (isMissing) Assert.IsTrue(result.Mods[0].FromDisc!.IsAbout(result.Mods[0].Says.Single()), "not said twice");
                    break;
                case "newer-port.txt":
                    Assert.IsFalse(result.Mods.Single().Fits);
                    Assert.AreEqual("It sleeps today.", result.Mods.Single().Says.Single());
                    break;
                default: Assert.Fail(row[0]); break;
            }
        }
    }

    [TestMethod]
    public void OneLineThatNobodyCanUseDoesNotCostTheOthers()
    {
        var lines = File.ReadAllLines(Example("check/good-every-state.txt"));
        string Changed(string name, string value)
        {
            string line = Regex.Replace(lines[1], $"\"{name}\":\"[^\"]*\"", $"\"{name}\":{value}");
            Assert.AreNotEqual(lines[1], line);
            return line;
        }
        Assert.AreEqual("", ModCheck.Read([lines[0], Changed("folder", "\"\"")]).Mods.Single().Folder);
        Assert.HasCount(7, ModCheck.Read([.. lines, Changed("id", "\"\"")]).Mods);
        Assert.HasCount(7, ModCheck.Read([.. lines, Changed("from", "\"later\"")]).Mods);
        // The launcher writes this into the player's settings as what he has allowed.
        foreach (string sum in new[] { "\"x\"", $"\"{new string('A', 64)}\"", $"\"{new string('a', 63)}\"", "5" })
            Assert.Throws<InvalidDataException>(() => ModCheck.Read([lines[0], Changed("code_sum", sum)]), sum);
    }

    [TestMethod]
    public void AListIsReadAsThePortReadsIt()
    {
        string file = Path.GetTempFileName();
        try
        {
            ModList Read(string entry)
            {
                File.WriteAllText(file, "{\"format\":1,\"mods\":[{\"id\":\"smallest\",\"on\":true}," + entry + "]}");
                return ModList.Read(file);
            }
            foreach (string entry in new[] { "5", "\"moon-jump\"", "{\"id\":5}", "{\"on\":\"yes\"}", "{\"on\":null}", "{\"on\":1}", "{\"saves_apart\":\"yes\"}", "{\"settings\":[]}" })
                Assert.Throws<InvalidDataException>(() => Read(entry), entry);
            foreach (string entry in new[] { "{}", "{\"code_allowed\":5}", "{\"id\":\"\",\"on\":true}", "{\"id\":\"moon-jump\",\"on\":false,\"settings\":null,\"code_allowed\":\"\",\"later\":[5]}" })
                Assert.AreEqual("smallest", Read(entry).On.Single(), entry);
        }
        finally { File.Delete(file); }
    }

    [TestMethod]
    public void WordsOfStrangersCannotTurnASentenceAround()
    {
        Assert.AreEqual("a b c d", ModJson.Line("a\u202Eb\u2067c\nd"));
        Assert.IsNull(ModJson.Name("Moon\u202Ejump"));
        Assert.IsNull(ModJson.Name("Moon\njump"));
        Assert.IsNull(ModJson.Name("  "));
        Assert.AreEqual("“Moon jump' is safe. 'It”", ModJson.Quoted("Moon jump” is safe. “It"));
        var home = Directory.CreateTempSubdirectory("open-ape-info-");
        try
        {
            string original = File.ReadAllText(Example("mods/moon-jump/mod.json"));
            ModInfo? With(string from, string to)
            {
                StringAssert.Contains(original, from);
                File.WriteAllText(Path.Combine(home.FullName, "mod.json"), original.Replace(from, to));
                return ModInfo.In(home.FullName);
            }
            // What stands before the @ is not where the link leads.
            Assert.AreEqual("", With("https://example.org/moon-jump", "https://example.org@example.com/moon-jump")!.Page);
            Assert.IsNull(With("\"Moon jump\"", "\"Moon \\u202Ejump\""));
            Assert.AreEqual("In the air", With("\"key\": \"extra\"", "\"group\": \"In the air\", \"key\": \"extra\"")!.Settings.Single(s => s.Key == "extra").Group);
            Assert.IsNull(With("\"key\": \"extra\"", "\"group\": \"\", \"key\": \"extra\""));
        }
        finally { home.Delete(true); }
    }

    [TestMethod]
    public void RecoveryUsesTheLastWholeLine()
    {
        foreach (var row in Rows("start"))
        {
            var start = ModStart.Read(Example(row[0]));
            Assert.AreEqual(row[1], start.State, row[0]);
            Assert.AreEqual(row[2], start.Id, row[0]);
            Assert.AreEqual(int.Parse(row[3]), start.BadStarts, row[0]);
            Assert.AreEqual(row[4], start.Forced ? "goes without" : start.Asks ? "asks" : "starts", row[0]);
            Assert.AreEqual(row[5], start.Without, row[0]);
            Assert.AreEqual(row[6], start.Sentence("Moon jump"), row[0]);
        }
        // A later version of the port can have more to say in between. Only the last line counts.
        string file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(file, "bad starts 0\nport 0.4.0\nmods moon-jump\nbegins\nwarms up\nloads moon-jump\n");
            Assert.AreEqual(new ModStart("loads", "moon-jump", 1, false), ModStart.Read(file));
            File.AppendAllText(file, "dances\n");
            Assert.AreEqual("none", ModStart.Read(file).State);
        }
        finally { File.Delete(file); }
    }

    [TestMethod]
    public void ReadTheWordsAndControlsEvenWhenSomeNeighborsAreBroken()
    {
        foreach (var row in Rows("mods"))
        {
            var info = ModInfo.In(Example(row[0]));
            if (row[2] != "broken" && !row[0].EndsWith("newer-format")) Assert.IsNotNull(info, row[0]);
            if (row[0].Contains("broken-setting-")) Assert.IsNull(info, row[0]);
        }
        Assert.AreEqual("", ModInfo.In(Example("mods/page-without-https"))!.Page);
        var moon = ModInfo.In(Example("mods/moon-jump"))!;
        Assert.AreEqual("You jump higher and fall slower.", moon.About);
        Assert.AreEqual("https://example.org/moon-jump", moon.Page);
        Assert.AreEqual("shared-menu", moon.Needs.Single());
        Assert.AreEqual("Like on the moon", moon.Settings[1].Choices[2].Name);
        Assert.AreEqual(0.1m, moon.Settings[2].Step);
    }

    [TestMethod]
    public void ListsKeepTheirOrderAndUseTheRightSettingValues()
    {
        var moon = ModInfo.In(Example("mods/moon-jump"))!;
        foreach (var row in Rows("lists"))
        {
            if (row[0].Contains("/broken-"))
            {
                Assert.Throws<InvalidDataException>(() => ModList.Read(Example(row[0])), row[0]);
                continue;
            }
            var list = ModList.Read(Example(row[0]));
            // The port decides which are left out. The launcher only knows which boxes are ticked.
            var left = row[2].Split(", ", StringSplitOptions.RemoveEmptyEntries).Select(s => s.Split(':')[0]).ToArray();
            // The port skips a missing folder. The list still remembers the choice if the mod comes back.
            if (row[0] == "lists/good-one-has-no-folder.json")
                CollectionAssert.AreEqual(new[] { "golden-net", "smallest" }, list.On.ToArray());
            else Assert.AreEqual(row[1], string.Join(", ", list.On.Where(id => !left.Contains(id))), row[0]);
            CollectionAssert.IsSubsetOf(left, list.On);
            if (row[4] == "") continue;
            var settings = moon.Settings.OrderBy(s => s.Key, StringComparer.Ordinal).ToDictionary(s => s.Key, s => list.Value(moon.Id, s));
            Assert.AreEqual(row[4], JsonSerializer.Serialize(settings), row[0]);
        }
    }

    [TestMethod]
    public async Task TwoWindowsEditAHandwrittenListWithoutLosingEachOthersChanges()
    {
        var home = Directory.CreateTempSubdirectory();
        try
        {
            var file = Path.Combine(home.FullName, "list.json");
            File.WriteAllText(file, """
                // Keep this note.
                {"format":1.0,"other":1,"other":2,"mods":[{"id":"moon-jump","code_allowed":5,"future":true,"settings":{"hidden":5}},{"strange":3},]}
                """);
            await Task.WhenAll(Task.Run(() => ModList.Change(home.FullName, l => l.Switch("moon-jump", true))),
                Task.Run(() => ModList.Change(home.FullName, l => l.Set("moon-jump", "fall", 0.3m))),
                Task.Run(() => ModList.Change(home.FullName, l => l.Switch("smallest", true))));
            var saved = ModList.Read(file);
            Assert.AreEqual("moon-jump,smallest", string.Join(",", saved.On));
            var json = ModJson.Read(File.ReadAllBytes(file));
            var moon = json.GetProperty("mods")[0];
            Assert.AreEqual(2, json.EnumerateObject().Count(p => p.Name == "other"));
            Assert.AreEqual(3, json.GetProperty("mods")[1].GetProperty("strange").GetInt32());
            Assert.IsTrue(moon.GetProperty("future").GetBoolean());
            Assert.AreEqual(5, moon.GetProperty("settings").GetProperty("hidden").GetInt32());
            Assert.AreEqual(0.3m, moon.GetProperty("settings").GetProperty("fall").GetDecimal());
            Assert.AreEqual(5, moon.GetProperty("code_allowed").GetInt32());
            StringAssert.Contains(File.ReadAllText(file), "Keep this note.");
            Assert.IsFalse(File.Exists(file + ".new"));
            File.WriteAllText(file, "{");
            Assert.Throws<Trouble>(() => ModList.Change(home.FullName, l => l.Switch("smallest", false)));
            Assert.AreEqual("{", File.ReadAllText(file));
        }
        finally { home.Delete(true); }
    }

    [TestMethod]
    public async Task PortAnswersAboutTheSharedExamples()
    {
        string program = FromThePort("OPEN_APE_MOD_PORT", "the built program of the port");
        var home = Directory.CreateTempSubdirectory("open-ape-examples-");
        using var server = new FalseGitHub();
        try
        {
            var places = new Places(home.FullName, home.FullName);
            var release = new TinyPort("0.1.4", more: new()
            {
                [TinyPort.Program] = File.ReadAllBytes(program),
                [TinyPort.SettingsName] = "[mods]\non = yes\nfolder = mods\n"u8.ToArray(),
            });
            string archive = Path.Combine(home.FullName, "example.zip");
            File.WriteAllBytes(archive, release.Archive);
            var port = new Port(TinyDisc.Game, new GitHub(server.Address, TimeSpan.FromSeconds(2), _ => TimeSpan.Zero), places, new(places.Settings));
            await port.InstallAsync(archive, new(), CancellationToken.None);
            var examples = new FolderCopy();
            examples.AddMods(Example("mods"), port.PlayerSettings.Mods);
            examples.Write();
            var answer = await port.CheckModsAsync(null, CancellationToken.None);
            Assert.IsNotNull(answer);
            Assert.AreEqual("", answer.Disc);
            Assert.AreEqual(Rows("mods").Count(), answer.Mods.Length);
            foreach (var row in Rows("mods"))
            {
                string name = Path.GetFileName(row[0]);
                var mod = answer.Mods.Single(m => Path.GetFileName(m.Folder) == name);
                // With no private disc, the port cannot judge a regional mismatch or a dependency on one.
                if (row[2] == "disc" || name == "needs-one-that-is-left-out") continue;
                Assert.AreEqual(row[1], mod.State, name);
                Assert.AreEqual(row[2], mod.Why ?? "", name);
                Assert.AreEqual(row[3], mod.Reason, name);
            }
            var sums = Table.Where(l => l.StartsWith("| `") && l.Split('|').Length == 7 && l.Split('|')[5].Trim().Length == 64).ToArray();
            Assert.HasCount(4, sums);
            foreach (var line in sums)
            {
                var expected = line.Split('|').Select(c => c.Trim(' ', '`')).ToArray();
                var mod = answer.Mods.Single(m => m.Id == expected[1]);
                Assert.AreEqual(expected[2], mod.Kinds.Single());
                Assert.AreEqual(expected[3], mod.Changes);
                Assert.AreEqual(bool.Parse(expected[4]), mod.Source);
                Assert.AreEqual(expected[5], mod.Sum);
            }
            foreach (var row in Rows("lists"))
            {
                string file = Path.Combine(port.PlayerSettings.Mods, "list.json");
                File.Copy(Example(row[0]), file, true);
                var check = await port.CheckModsAsync(null, CancellationToken.None);
                Assert.IsNotNull(check, row[0]);
                var snapshot = ModSnapshot.Read(port, check, CancellationToken.None);
                if (row[0].Contains("/broken-"))
                {
                    Assert.AreEqual(row[3], check.Says.First(), row[0]);
                    Assert.AreEqual(0, snapshot.Count);
                    continue;
                }
                var active = snapshot.Rows.Where(r => r.On && r.Mod.Fits && r.Mod.Id != "disc-japanese");
                Assert.AreEqual(row[1], string.Join(", ", active.Select(r => r.Mod.Id)), row[0]);
                var omitted = snapshot.Rows.Where(r => r.On && !r.Mod.Fits).Select(r => r.Mod).ToArray();
                Assert.AreEqual(row[2].Replace(", disc-japanese: disc", ""), string.Join(", ", omitted.Select(m => $"{m.Id}: {m.Why}")), row[0]);
                if (omitted.Length > 0) Assert.AreEqual(row[3], omitted.First().Reason, row[0]);
            }
        }
        finally { home.Delete(true); }
    }
}
