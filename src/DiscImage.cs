using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace OpenApe;

/// <summary>Whether a port runs a disc: now, after the first version, or not at all (demos, test versions).</summary>
enum Runs { Now, Later, Never }

/// <summary>A known disc. Without the sum of its boot program only the full check can recognise it for sure.</summary>
sealed record Disc(string Name, Runs Runs, string Boot, long Size, string Md5, string? ProgramSha1 = null);

/// <summary>An entry of games.json, the only place that knows about a particular game.</summary>
sealed record Game(string Name, string Page, string Program, Disc[] Discs)
{
    public static Game[] All { get; } = Load();

    /// <summary>The version that the port is made for before all others.</summary>
    public Disc First => Discs.First(d => d.Runs == Runs.Now);

    static Game[] Load()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Strict)
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
        };
        using var json = typeof(Game).Assembly.GetManifestResourceStream("games.json")!;
        return JsonSerializer.Deserialize<Game[]>(json, options)!;
    }
}

enum DiscState
{
    Reading,                     // the quick check is not done yet
    Missing, InUse, Unreadable,  // Windows does not let us read the file
    OtherFormat, NotADisc,       // not a plain disc image
    NoGame, OtherGame,           // a disc image, but of nothing we know
    NotForPlay,                  // a demo or a test version of a known game
    Damaged,                     // a known disc, but not every byte is as it should be
    Recognised,                  // a known disc, as far as the quick check can tell
    Complete,                    // a known disc, and the full check found nothing wrong
}

/// <summary>A file the player has chosen, and what is known about it. Nothing in the file is trusted.</summary>
sealed record DiscImage(string FilePath, DiscState State)
{
    const int Sector = 2048;
    const int DirectoryLimit = 1 << 20, ConfigurationLimit = 1 << 14, ProgramLimit = 16 << 20;

    static readonly string[] OtherFormats =
        [".chd", ".cso", ".zso", ".gz", ".7z", ".zip", ".rar", ".bin", ".cue", ".nrg", ".mdf"];

    public long Size { get; init; }
    public DateTime Changed { get; init; }
    public Game? Game { get; init; }
    public Disc? Disc { get; init; }
    public string? Serial { get; init; }
    public string? Md5 { get; init; }

    /// <summary>The quick check: reads the directory and the boot program, a few megabytes in all.</summary>
    public static DiscImage Read(string path, Game[] games)
    {
        var image = new DiscImage(path, DiscState.NotADisc);
        try
        {
            image = image with { FilePath = path = Path.GetFullPath(path) };  // the command line may name it relative to a folder
            if (Directory.Exists(path)) return image;
            using var file = Open(path);
            image = image with { Size = file.Length, Changed = File.GetLastWriteTimeUtc(file.SafeFileHandle) };
            if (OtherFormats.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
                return image with { State = DiscState.OtherFormat };

            var volume = Load(file, (16, Sector), Sector);
            if (volume is null || !volume.AsSpan().StartsWith("\u0001CD001"u8)) return image;
            var root = Load(file, Place(volume.AsSpan(156)), DirectoryLimit);
            if (BootName(Load(file, Find(root, "SYSTEM.CNF"), ConfigurationLimit)) is not { Length: > 0 } boot)
                return image with { State = DiscState.NoGame };
            var game = games.FirstOrDefault(g => g.Discs.Any(d => d.Boot == boot));
            if (game is null) return image with { State = DiscState.OtherGame, Serial = SerialOf(boot) };

            // A test version can have the name and size of the version in the shops, which games.json lists first.
            var sameName = game.Discs.Where(d => d.Boot == boot).ToArray();
            image = image with { Game = game, Disc = sameName[0], State = DiscState.Damaged };
            if (sameName.All(d => d.Runs == Runs.Never)) return image with { State = DiscState.NotForPlay };
            if (Load(file, Find(root, boot), ProgramLimit) is not byte[] program) return image;
            var sum = Convert.ToHexStringLower(SHA1.HashData(program));
            var disc = sameName.FirstOrDefault(d => d.ProgramSha1 == sum) ?? sameName.FirstOrDefault(d => d.ProgramSha1 is null);
            return disc?.Size == image.Size ? image with { Disc = disc, State = DiscState.Recognised } : image;
        }
        catch (Exception e) when (StateFor(e) is DiscState state)
        {
            return image with { State = state };
        }
    }

    /// <summary>The full check: reads every byte, which takes from a few seconds to minutes. Returns unchanged if interrupted.</summary>
    public DiscImage Check(Action<int> percent, CancellationToken cancel)
    {
        try
        {
            using var file = Open(FilePath);
            using var md5 = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
            var buffer = new byte[4 << 20];
            long done = 0;
            for (int read; (read = file.Read(buffer)) > 0;)
            {
                if (cancel.IsCancellationRequested) return this;
                md5.AppendData(buffer, 0, read);
                done += read;
                percent((int)Math.Min(100, done * 100 / Size));
            }
            return Judge(Convert.ToHexStringLower(md5.GetHashAndReset()));
        }
        catch (Exception e) when (StateFor(e) is DiscState state)
        {
            return this with { State = state };
        }
    }

    /// <summary>Decides by the sum of the whole file. MD5, because disc databases list it for every version.</summary>
    public DiscImage Judge(string md5) => Game!.Discs.FirstOrDefault(d => d.Md5 == md5) is Disc disc
        ? this with { Md5 = md5, Disc = disc, State = disc.Runs == Runs.Never ? DiscState.NotForPlay : DiscState.Complete }
        : this with { Md5 = md5, Disc = Game.Discs.First(d => d.Boot == Disc!.Boot), State = DiscState.Damaged };

    // Other programs may go on using the file, or even delete it, while it is being read.
    static FileStream Open(string path) => new(path, FileMode.Open, FileAccess.Read,
        FileShare.ReadWrite | FileShare.Delete, bufferSize: 0, FileOptions.SequentialScan);

    static DiscState? StateFor(Exception e) => e switch
    {
        FileNotFoundException or DirectoryNotFoundException => DiscState.Missing,
        IOException { HResult: unchecked((int)0x80070020) or unchecked((int)0x80070021) } => DiscState.InUse,
        IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException => DiscState.Unreadable,
        _ => null,
    };

    // Where a directory record says that a file begins, and how long it is.
    static (uint Sector, uint Length) Place(ReadOnlySpan<byte> record) =>
        (BinaryPrimitives.ReadUInt32LittleEndian(record[2..]), BinaryPrimitives.ReadUInt32LittleEndian(record[10..]));

    // Reads a file of the disc, or nothing if it is missing, too long or not inside the image.
    static byte[]? Load(FileStream file, (uint Sector, uint Length)? place, int limit)
    {
        if (place is not (uint sector, uint length)) return null;
        long start = (long)sector * Sector;
        if (length > limit || start + length > file.Length) return null;
        var data = new byte[length];
        file.Position = start;
        file.ReadExactly(data);
        return data;
    }

    static (uint Sector, uint Length)? Find(ReadOnlySpan<byte> directory, string name)
    {
        // A record is at least 34 bytes long, so every step goes forward and the loop ends.
        for (int at = 0; at + 34 <= directory.Length;)
        {
            int length = directory[at];
            if (length == 0) { at = (at / Sector + 1) * Sector; continue; }  // the rest of this sector is empty
            if (length < 34 || at + length > directory.Length) return null;
            var record = directory.Slice(at, length);
            bool isFile = (record[25] & 2) == 0;
            if (isFile && 33 + record[32] <= length
                && Encoding.ASCII.GetString(record.Slice(33, record[32])).Split(';')[0].Equals(name, StringComparison.OrdinalIgnoreCase))
                return Place(record);
            at += length;
        }
        return null;
    }

    // "BOOT2 = cdrom0:\SLUS_123.45;1" names the program of a PlayStation 2 disc.
    static string? BootName(byte[]? configuration)
    {
        foreach (var line in Encoding.ASCII.GetString(configuration ?? []).Split('\r', '\n'))
            if (line.Split('=', 2) is [var key, var value] && key.Trim().Equals("BOOT2", StringComparison.OrdinalIgnoreCase))
                return value.Split(';')[0].Split(':', '\\', '/')[^1].Trim().ToUpperInvariant();
        return null;
    }

    static string? SerialOf(string boot) =>
        Regex.IsMatch(boot, @"^[A-Z]{4}_\d{3}\.\d{2}$") ? boot.Replace('_', '-').Replace(".", "") : null;
}
