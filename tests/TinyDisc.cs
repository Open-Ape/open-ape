using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace OpenApe.Tests;

/// <summary>Makes disc images of a few kilobytes. Nothing in them comes from a real disc.</summary>
static class TinyDisc
{
    public const int Sector = 2048, Volume = 16 * Sector, Root = 18 * Sector, Configuration = 19 * Sector, Program = 20 * Sector;

    // Where the records of the two files begin in the root directory: behind "." and "..", 34 bytes each.
    public const int ConfigurationRecord = Root + 68, ProgramRecord = ConfigurationRecord + 46;

    public static readonly byte[] ShopProgram = Enumerable.Range(0, 3000).Select(i => (byte)(i * 7)).ToArray();
    public static readonly byte[] BetaProgram = Enumerable.Range(0, 3000).Select(i => (byte)(i * 11)).ToArray();

    public static readonly byte[] EuropeanProgram = Enumerable.Range(0, 3000).Select(i => (byte)(i * 13)).ToArray();
    public static readonly byte[] JapaneseProgram = Enumerable.Range(0, 3000).Select(i => (byte)(i * 17)).ToArray();

    public static readonly byte[] American = Make("SCUS_000.01", ShopProgram);
    public static readonly byte[] Undub = [.. American, .. new byte[Sector]];
    public static readonly byte[] European = Make("SCES_000.02", EuropeanProgram);
    public static readonly byte[] Japanese = Make("SCPS_000.04", JapaneseProgram);
    public static readonly byte[] Beta = Make("SCES_000.02", BetaProgram);
    public static readonly byte[] Demo = Make("PCPX_000.03", ShopProgram);

    public static readonly Game Game = new("Example", "https://example.org/", "Example/example-port",
    [
        Entry("American version", Runs.Now, "SCUS_000.01", American, ShopProgram),
        Entry("European version", Runs.Now, "SCES_000.02", European, EuropeanProgram),
        Entry("Japanese version", Runs.Now, "SCPS_000.04", Japanese, JapaneseProgram),
        Entry("European beta", Runs.Never, "SCES_000.02", Beta, null),
        Entry("Japanese demo", Runs.Never, "PCPX_000.03", Demo, null),
        Entry("American version with Japanese voices", Runs.Now, "SCUS_000.01", Undub, ShopProgram),
    ]);

    static Disc Entry(string name, Runs runs, string boot, byte[] image, byte[]? program) => new(name, runs, boot, image.Length,
        Convert.ToHexStringLower(MD5.HashData(image)), program is null ? null : Convert.ToHexStringLower(SHA1.HashData(program)));

    /// <summary>Volume descriptor, root directory, SYSTEM.CNF, boot program, and two sectors of other data.</summary>
    public static byte[] Make(string boot, byte[] program, string? configuration = null, string configurationName = "SYSTEM.CNF;1")
    {
        var image = new byte[Program + 4 * Sector];
        "\u0001CD001\u0001"u8.CopyTo(image.AsSpan(Volume));
        Record(image, Volume + 156, "\0", Root, Sector, isDirectory: true);
        int at = Record(image, Root, "\0", Root, Sector, isDirectory: true);
        at = Record(image, at, "\u0001", Root, Sector, isDirectory: true);
        var text = Encoding.ASCII.GetBytes(configuration ?? $"BOOT2 = cdrom0:\\{boot};1\r\nVER = 1.00\r\nVMODE = NTSC\r\n");
        at = Record(image, at, configurationName, Configuration, text.Length);
        Record(image, at, boot + ";1", Program, program.Length);
        text.CopyTo(image, Configuration);
        program.CopyTo(image, Program);
        Array.Fill(image, (byte)0x5A, Program + 2 * Sector, 2 * Sector);
        return image;
    }

    static int Record(byte[] image, int at, string name, int start, int length, bool isDirectory = false)
    {
        var record = image.AsSpan(at);
        int size = 33 + name.Length + (name.Length + 1) % 2;
        record[0] = (byte)size;
        BinaryPrimitives.WriteInt32LittleEndian(record[2..], start / Sector);
        BinaryPrimitives.WriteInt32LittleEndian(record[10..], length);
        record[25] = (byte)(isDirectory ? 2 : 0);
        record[32] = (byte)name.Length;
        Encoding.ASCII.GetBytes(name, record[33..]);
        return at + size;
    }
}
