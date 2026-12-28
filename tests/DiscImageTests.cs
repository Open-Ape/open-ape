using System.Buffers.Binary;

namespace OpenApe.Tests;

[TestClass]
public sealed class DiscImageTests
{
    readonly string folder = Directory.CreateTempSubdirectory("open-ape-test-").FullName;

    [TestCleanup]
    public void DeleteFolder() => Directory.Delete(folder, recursive: true);

    string Save(byte[] content, string name = "disc.iso")
    {
        var path = Path.Combine(folder, name);
        File.WriteAllBytes(path, content);
        return path;
    }

    static DiscImage Read(string path) => DiscImage.Read(path, [TinyDisc.Game]);

    static DiscImage Check(DiscImage image) => image.Check(_ => { }, CancellationToken.None);

    static byte[] Changed(byte[] image, int at, byte value)
    {
        var copy = (byte[])image.Clone();
        Assert.AreNotEqual(value, copy[at]);
        copy[at] = value;
        return copy;
    }

    static byte[] Changed(byte[] image, int at, uint value)
    {
        var copy = (byte[])image.Clone();
        BinaryPrimitives.WriteUInt32LittleEndian(copy.AsSpan(at), value);
        return copy;
    }

    [TestMethod]
    public void AmericanVersionIsRecognisedAndThenComplete()
    {
        var image = Read(Save(TinyDisc.American));
        Assert.AreEqual((DiscState.Recognised, "American version"), (image.State, image.Disc?.Name));
        Assert.AreSame(TinyDisc.Game, image.Game);

        var result = Check(image);
        Assert.AreEqual((DiscState.Complete, "American version"), (result.State, result.Disc?.Name));
        Assert.AreEqual(TinyDisc.Game.Discs[0].Md5, result.Md5);
    }

    [TestMethod]
    public void TheUndubStillNeedsTheRetailProgramAndItsOwnFullChecksum()
    {
        var image = Read(Save(TinyDisc.Undub));
        Assert.AreEqual(DiscState.Damaged, image.Judge(TinyDisc.Game.First.Md5).State);
        Assert.AreEqual(DiscState.Damaged, Check(Read(Save(Changed(TinyDisc.Undub, TinyDisc.Undub.Length - 1, 1)))).State);
        Assert.AreEqual(DiscState.Damaged, Read(Save(Changed(TinyDisc.Undub, TinyDisc.Program, 1))).State);
        Assert.AreEqual(DiscState.Damaged, Read(Save(TinyDisc.Undub[..^1])).State);
    }

    [TestMethod]
    public void RelativePathsAreMadeComplete()
    {
        var path = Save(TinyDisc.American);
        Assert.AreEqual(Path.GetFullPath(path), Read(Path.GetRelativePath(Environment.CurrentDirectory, path)).FilePath);
    }

    [TestMethod]
    public void EuropeanVersionIsComplete()
    {
        var image = Check(Read(Save(TinyDisc.European)));
        Assert.AreEqual((DiscState.Complete, "European version"), (image.State, image.Disc?.Name));
    }

    [TestMethod]
    public void LowerCaseNamesAreFound()
    {
        var image = Read(Save(TinyDisc.Make("scus_000.01", TinyDisc.ShopProgram, "boot2=CDROM0:\\scus_000.01;1\n", "system.cnf")));
        Assert.AreEqual((DiscState.Recognised, "American version"), (image.State, image.Disc?.Name));
    }

    [TestMethod]
    public void ChangedByteInTheDataIsFoundByTheFullCheck()
    {
        var image = Read(Save(Changed(TinyDisc.American, TinyDisc.American.Length - 1, 1)));
        Assert.AreEqual(DiscState.Recognised, image.State);
        Assert.AreEqual((DiscState.Damaged, "American version"), (Check(image).State, Check(image).Disc?.Name));
    }

    [TestMethod]
    public void ChangedByteInTheProgramIsFoundAtOnce()
    {
        var image = Read(Save(Changed(TinyDisc.American, TinyDisc.Program, 1)));
        Assert.AreEqual((DiscState.Damaged, "American version"), (image.State, image.Disc?.Name));
    }

    [TestMethod]
    public void WrongSizeIsFoundAtOnce()
    {
        Assert.AreEqual(DiscState.Damaged, Read(Save([.. TinyDisc.American, 0])).State);
        Assert.AreEqual(DiscState.Damaged, Read(Save(TinyDisc.American[..^1])).State);
    }

    [TestMethod]
    public void CutShortFilesAreNeverAccepted()
    {
        for (int length = 0; length < TinyDisc.American.Length; length += 512)
        {
            var expected = length < TinyDisc.Volume + TinyDisc.Sector ? DiscState.NotADisc
                : length < TinyDisc.Configuration + 512 ? DiscState.NoGame
                : DiscState.Damaged;
            Assert.AreEqual(expected, Read(Save(TinyDisc.American[..length])).State, $"{length} bytes");
        }
    }

    [TestMethod]
    public void BetaIsToldApartByTheFullCheck()
    {
        var image = Read(Save(TinyDisc.Beta));
        Assert.AreEqual(DiscState.Recognised, image.State);
        Assert.IsNull(image.Disc?.ProgramSha1);
        Assert.AreEqual((DiscState.NotForPlay, "European beta"), (Check(image).State, Check(image).Disc?.Name));
    }

    [TestMethod]
    public void ChangedEuropeanProgramIsNotTakenForTheBeta()
    {
        var image = Check(Read(Save(Changed(TinyDisc.European, TinyDisc.Program, 1))));
        Assert.AreEqual((DiscState.Damaged, "European version"), (image.State, image.Disc?.Name));
    }

    [TestMethod]
    public void DemoNeedsNoFullCheck()
    {
        var image = Read(Save(TinyDisc.Demo));
        Assert.AreEqual((DiscState.NotForPlay, "Japanese demo"), (image.State, image.Disc?.Name));
    }

    [TestMethod]
    [DataRow("SLUS_123.45", "SLUS-12345")]
    [DataRow("MAIN.ELF", null)]
    public void OtherGamesAreNamedByTheirSerial(string boot, string? serial)
    {
        var image = Read(Save(TinyDisc.Make(boot, TinyDisc.ShopProgram)));
        Assert.AreEqual((DiscState.OtherGame, serial), (image.State, image.Serial));
    }

    [TestMethod]
    [DataRow("BOOT = cdrom:\\SCUS_000.01;1\r\n", DisplayName = "first PlayStation")]
    [DataRow("", DisplayName = "empty")]
    [DataRow("BOOT2", DisplayName = "no value")]
    [DataRow("BOOT2 = \r\n", DisplayName = "empty value")]
    public void WithoutBoot2ThereIsNoGame(string configuration) =>
        Assert.AreEqual(DiscState.NoGame, Read(Save(TinyDisc.Make("SCUS_000.01", TinyDisc.ShopProgram, configuration))).State);

    [TestMethod]
    public void WithoutSystemCnfThereIsNoGame() =>
        Assert.AreEqual(DiscState.NoGame, Read(Save(TinyDisc.Make("SCUS_000.01", TinyDisc.ShopProgram, configurationName: "README.TXT"))).State);

    [TestMethod]
    public void DirectoryThatPointsToItselfIsNoFile()
    {
        // SYSTEM.CNF is a directory here, and its content is the root directory again.
        var image = Changed(TinyDisc.American, TinyDisc.ConfigurationRecord + 25, 2);
        image = Changed(image, TinyDisc.ConfigurationRecord + 2, TinyDisc.Root / TinyDisc.Sector);
        Assert.AreEqual(DiscState.NoGame, Read(Save(image)).State);
    }

    [TestMethod]
    [DataRow(TinyDisc.Volume + 156 + 2, DiscState.NoGame, DisplayName = "place of the root directory")]
    [DataRow(TinyDisc.Volume + 156 + 10, DiscState.NoGame, DisplayName = "length of the root directory")]
    [DataRow(TinyDisc.ConfigurationRecord + 2, DiscState.NoGame, DisplayName = "place of SYSTEM.CNF")]
    [DataRow(TinyDisc.ConfigurationRecord + 10, DiscState.NoGame, DisplayName = "length of SYSTEM.CNF")]
    [DataRow(TinyDisc.ProgramRecord + 2, DiscState.Damaged, DisplayName = "place of the program")]
    [DataRow(TinyDisc.ProgramRecord + 10, DiscState.Damaged, DisplayName = "length of the program")]
    public void NonsensePlacesAndLengthsAreRefused(int at, object expected)
    {
        foreach (uint value in new uint[] { 0x001FFFFF, 0x7FFFFFFF, 0x80000000, 0xFFFFFFFF })
            Assert.AreEqual(expected, Read(Save(Changed(TinyDisc.American, at, value))).State, $"{value:X}");
    }

    [TestMethod]
    public void AnyDamageInTheDirectoryEndsInAnAnswer()
    {
        var random = new Random(1);
        for (int round = 0; round < 300; round++)
        {
            var image = (byte[])TinyDisc.American.Clone();
            for (int i = 0; i < 4; i++)
            {
                image[TinyDisc.Volume + 156 + random.Next(34)] = (byte)random.Next(256);
                image[TinyDisc.Root + random.Next(200)] = (byte)random.Next(256);
                image[TinyDisc.Configuration + random.Next(40)] = (byte)random.Next(256);
            }
            Assert.AreNotEqual(DiscState.Complete, Read(Save(image)).State);
        }
    }

    [TestMethod]
    public void OtherFilesAreNoDiscImages()
    {
        Assert.AreEqual(DiscState.NotADisc, Read(Save("Only a text"u8.ToArray())).State);
        Assert.AreEqual(DiscState.NotADisc, Read(Save(new byte[100_000])).State);
        Assert.AreEqual(DiscState.NotADisc, Read(folder).State);
    }

    [TestMethod]
    [DataRow(".chd")]
    [DataRow(".cso")]
    [DataRow(".zso")]
    [DataRow(".gz")]
    [DataRow(".7z")]
    [DataRow(".zip")]
    [DataRow(".rar")]
    [DataRow(".bin")]
    [DataRow(".cue")]
    [DataRow(".nrg")]
    [DataRow(".MDF")]
    public void CompressedAndSplitFormatsAreNamed(string extension) =>
        Assert.AreEqual(DiscState.OtherFormat, Read(Save([1, 2, 3], "disc" + extension)).State);

    [TestMethod]
    public void MissingLockedAndImpossibleFilesAreNoCrash()
    {
        Assert.AreEqual(DiscState.Missing, Read(Path.Combine(folder, "gone.iso")).State);
        Assert.AreEqual(DiscState.Missing, Read(Path.Combine(folder, "gone", "gone.iso")).State);
        Assert.AreEqual(DiscState.Unreadable, Read("").State);
        Assert.AreEqual(DiscState.Unreadable, Read("a\0b.iso").State);

        var path = Save(TinyDisc.American);
        var image = Read(path);
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.AreEqual(DiscState.InUse, Read(path).State);
            Assert.AreEqual(DiscState.InUse, Check(image).State);
        }
        File.Delete(path);
        Assert.AreEqual(DiscState.Missing, Check(image).State);
    }

    [TestMethod]
    public void FullCheckCanBeInterrupted()
    {
        var image = Read(Save(TinyDisc.American));
        Assert.AreSame(image, image.Check(_ => { }, new CancellationToken(canceled: true)));
    }
}
