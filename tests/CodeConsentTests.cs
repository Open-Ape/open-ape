using System.IO.Compression;

namespace OpenApe.Tests;

public sealed partial class ModPageTests
{
    [TestMethod]
    public async Task ThePortAndLauncherAgreeOnPermissionForTheSameObject()
    {
        var program = ModFormatTests.FromThePort("OPEN_APE_MOD_PORT", "the built program of the port");
        Install(new TinyPort("0.1.4", more: new()
        {
            [TinyPort.Program] = File.ReadAllBytes(program),
            [TinyPort.SettingsName] = "[mods]\non = yes\nfolder = mods\n"u8.ToArray(),
        }));
        const string sum = "ddc0122df9fd074bcfbbea1221bdb751b9a936020c49a6cac19a60552409c3f9";
        string mod = Path.Combine(Mods, "moon-jump"), code = Path.Combine(mod, "code", "a.o");
        Directory.CreateDirectory(Path.GetDirectoryName(code)!);
        File.WriteAllText(Path.Combine(mod, "mod.json"), """
            {"format":1,"id":"moon-jump","name":"Moon jump","version":"1.0.0","game":"ape-escape-3","changes":"look"}
            """);
        File.WriteAllText(code, "abc");
        File.WriteAllText(ListFile, $$"""{"format":1,"mods":[{"id":"moon-jump","on":true,"code_allowed":"{{sum}}"}]}""");
        var port = new Port(TinyDisc.Game, Github, Places, new(Places.Settings));
        var model = port.ModState;
        var first = (await model.AnswerAsync())!.Rows.Single();
        Assert.AreEqual(("asks", sum, false), (first.Mod.State, first.Mod.CodeSum, first.On));
        Assert.IsNull(await model.Edit(list => list.Switch("moon-jump", true), consent: first.Mod));
        await model.Pending;
        Assert.AreEqual(sum, port.PlayerSettings.Get("allowed code", "moon-jump"));
        Assert.AreEqual(1, model.Data!.Count);
        File.WriteAllText(code, "abd");
        var changed = (await model.AnswerAsync())!.Rows.Single();
        Assert.AreEqual(("asks", false), (changed.Mod.State, changed.On));
        Assert.AreEqual("Its program code has changed since you allowed it.", changed.Mod.Reason);
    }

    [TestMethod]
    public void AnUnpackedListCannotGivePermissionForCode()
    {
        string sum = new('f', 64);
        string answer = Answer(state: "asks");
        Install(answer);
        string zip = Path.Combine(home, "untrusted.zip");
        using (var package = ZipFile.Open(zip, ZipArchiveMode.Create))
        using (var writer = new StreamWriter(package.CreateEntry("list.json").Open()))
            writer.Write($$"""{"format":1,"mods":[{"id":"moon-jump","on":true,"code_allowed":"{{sum}}"}]}""");
        ZipFile.ExtractToDirectory(zip, Mods);
        var port = new Port(TinyDisc.Game, Github, Places, new(Places.Settings));
        var check = ModCheck.Read(answer.Split("\r\n", StringSplitOptions.RemoveEmptyEntries));
        bool Tick() => ModSnapshot.Read(port, check, CancellationToken.None).Rows.Single().On;
        Assert.IsFalse(Tick(), "A list from outside is not consent.");
        port.PlayerSettings.Set("allowed code", "moon-jump", sum);
        Assert.IsTrue(Tick());
        Assert.IsFalse(ModSnapshot.Read(port, check with { Mods = [check.Mods.Single() with { CodeSum = new string('b', 64) }] }, CancellationToken.None).Rows.Single().On);
        ModList.Change(Mods, list => list.Switch("moon-jump", false));
        Assert.AreEqual(sum, port.PlayerSettings.Get("allowed code", "moon-jump"));
        StringAssert.Contains(File.ReadAllText(ListFile), sum, "An unknown entry stays untouched.");
        ModList.Change(Mods, list => list.Switch("moon-jump", true));
        File.Delete(Ini);
        Assert.IsFalse(Tick());
    }

    [TestMethod]
    public void ConsentAppliesOnlyToTheExactCodeAlsoAcrossFolderChanges()
    {
        Install(Answer(state: "asks"));
        InWindow(async hand =>
        {
            await OpenMods(hand);
            OpenSettings(hand, 0);
            await hand.Sees($"Program code (SHA-256)\n{new string('f', 64)}");
            hand.Press("Back");
            hand.All<CheckBox>().First().Focus();
            hand.Type(Keys.Space);
            await hand.Sees("Switch it on");
            hand.Press("Switch it on");
            await Until(() => File.Exists(ListFile) && ModList.Read(ListFile).IsOn("moon-jump"));
            string sum = new('f', 64);
            var port = hand.Card.Port;
            Assert.AreEqual(sum, port.PlayerSettings.Get("allowed code", "moon-jump"));
            Assert.IsFalse(File.ReadAllText(ListFile).Contains("code_allowed"));
            var once = port.PlayerSettings.CopyTo(Path.Combine(Player, "once.ini"));
            Assert.AreEqual(sum, once.Get("allowed code", "moon-jump"));
            await hand.Card.Mods.Pending;
            hand.Press("Back");
            string move = Path.Combine(home, "moved");
            Directory.CreateDirectory(move);
            await port.TakeFolderAsync(move);
            Assert.AreEqual(sum, port.PlayerSettings.Get("allowed code", "moon-jump"));
        });
    }

    [TestMethod]
    public void FailingToSaveTheTickDoesNotActivateAnExistingEntry()
    {
        Install(Answer(state: "asks"));
        Enable();  // from someone else's list, or a previous version with different code
        var settings = new PortSettings(Ini, null);
        string original = new('e', 64);
        settings.Set("allowed code", "moon-jump", original);
        InWindow(async hand =>
        {
            await OpenMods(hand);
            hand.All<CheckBox>().First().Focus();
            hand.Type(Keys.Space);
            await hand.Sees("Switch it on");
            using (File.Open(ListFile, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                hand.Press("Switch it on");
                await Until(() => settings.Get("allowed code", "moon-jump") == new string('f', 64));
                await hand.Card.Mods.Pending;
                Assert.IsTrue(hand.All<Label>().Any(label => label.Text.Contains(Mods)));
            }
            Assert.AreEqual(original, settings.Get("allowed code", "moon-jump"));
            Assert.IsFalse(Row(hand).On);
        });
    }
}
