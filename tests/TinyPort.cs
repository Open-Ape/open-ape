using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace OpenApe.Tests;

/// <summary>Makes a version of a port that is only a few kilobytes large, in the form in which real ones are published.</summary>
sealed class TinyPort
{
    public const string Name = "example-port", Program = Name + ".exe", SettingsName = Name + ".ini";

    // As the real port explains its settings, only shorter.
    public const string UsualSettings = """
        ; Settings of the example. It reads this file when it starts and never changes it.

        [game]
        disc =
        ; Folder with the memory cards.
        cards = cards

        [log]
        folder = logs
        keep = 50

        [sound]
        volume = 80 ; 0 to 100
        mute = no

        [picture]
        width = 960
        height = 720
        full_screen = no
        ; 1 to 8, or auto
        scale = auto
        show_speed = no

        [controllers]
        in_background = no

        [keys]
        cross = K
        circle = L
        r1 = E Space
        l3 = C

        """;

    // What a port adds that runs all three discs.
    public const string MoreSettings = """

        [game]
        pal_disc =
        jp_disc =
        ratchet = us
        jp_costumes = no
        tape30 = us
        monkey_text = us
        dialogue = us
        voices = us
        quick_station = no
        quick_transitions = no
        steady_intro = no

        [picture]
        kei_jacket = no

        """;

    /// <summary>A port that has a game image for each of the three discs, in a folder with the name of the program on that disc.</summary>
    public static TinyPort ForAllDiscs(string version) => new(version, allDiscs: true);

    /// <param name="change">What a test wants to be different in the list of files.</param>
    /// <param name="others">What a test wants to be different in the archive: other contents, or nothing in place of a file.</param>
    public TinyPort(string version, Action<JsonObject>? change = null, Dictionary<string, byte[]?>? others = null, Dictionary<string, byte[]>? more = null, bool allDiscs = false)
    {
        Version = version;
        var discs = TinyDisc.Game.Discs.Where(d => d.Runs == Runs.Now).Take(allDiscs ? 3 : 1).ToArray();
        if (allDiscs)
        {
            foreach (var name in new[] { "game.elf", "game.json" })
            {
                foreach (var disc in discs) Files[$"image/{disc.Boot}/{name}"] = [.. Files[$"image/{name}"].Take(100_000)];
                Files.Remove($"image/{name}");
            }
            Files[SettingsName] = [.. Files[SettingsName], .. Encoding.UTF8.GetBytes(MoreSettings.ReplaceLineEndings("\n"))];
        }
        foreach (var (path, content) in more ?? []) Files[path] = content;
        var list = new JsonObject
        {
            ["format"] = 1, ["name"] = Name, ["version"] = version, ["date"] = "2026-12-23", ["source"] = $"https://example.org/tree/v{version}",
            ["program"] = Program, ["discs"] = new JsonArray([.. discs.Select(d => JsonValue.Create(d.ProgramSha1!))]),
            ["files"] = new JsonArray([.. Files.Select(f => new JsonObject { ["path"] = f.Key, ["size"] = f.Value.Length, ["sha256"] = Sum(f.Value) })]),
        };
        change?.Invoke(list);

        using var archive = new MemoryStream();
        using (var zip = new ZipArchive(archive, ZipArchiveMode.Create, leaveOpen: true))
        {
            var all = new Dictionary<string, byte[]?>(Files.Select(f => KeyValuePair.Create(f.Key, (byte[]?)f.Value))) { ["manifest.json"] = Encoding.UTF8.GetBytes(list.ToJsonString()) };
            foreach (var (path, content) in others ?? []) all[path] = content;
            foreach (var (path, content) in all)
                if (content is not null)
                    using (var stream = zip.CreateEntry(path, CompressionLevel.NoCompression).Open()) stream.Write(content);
        }
        Archive = archive.ToArray();
        list["archive"] = new JsonObject { ["name"] = ArchiveName, ["size"] = Archive.Length, ["sha256"] = Sum(Archive) };
        change?.Invoke(list);
        List = Encoding.UTF8.GetBytes(list.ToJsonString());
    }

    public string Version { get; }
    public byte[] Archive { get; }
    public byte[] List { get; }
    public string ArchiveName => $"{Name}-{Version}-windows-x64.zip";
    public string ListName => $"{Name}-{Version}-windows-x64.json";

    /// <summary>The program is a real one: it writes down how it was started. Tests that do not start it would not notice.</summary>
    public Dictionary<string, byte[]> Files { get; } = new()
    {
        [Program] = Part("false-port.exe"),
        ["false-port.dll"] = Part("false-port.dll"),
        ["false-port.runtimeconfig.json"] = Part("false-port.runtimeconfig.json"),
        ["image/game.elf"] = [.. Enumerable.Range(0, 300_000).Select(i => (byte)(i * i))],
        ["image/game.json"] = "{}"u8.ToArray(),
        [SettingsName] = Encoding.UTF8.GetBytes(UsualSettings.ReplaceLineEndings("\n")),
        ["TESTED.txt"] = Encoding.UTF8.GetBytes("Tried by a person: the first stage.\nNot tried yet: everything else.\n"),
    };

    public static string Sum(byte[] content) => Convert.ToHexStringLower(SHA256.HashData(content));

    static byte[] Part(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, name));
}
