using System.Text.Json;
using System.Text.Json.Serialization;

namespace OpenApe;

/// <summary>Whether a port runs a disc: now, after the first version, or not at all (demos, test versions).</summary>
enum Runs { Now, Later, Never }

/// <summary>A known disc. Without the sum of its boot program only the full check can recognise it for sure.</summary>
sealed record Disc(string Name, Runs Runs, string Boot, long Size, string Md5, string? ProgramSha1 = null)
{
    /// <summary>A version of the port that is on this PC knows better than the launcher which discs it runs.</summary>
    public Runs RunsWith(Manifest? port) => Runs == Runs.Never || port is null ? Runs
        : port.Discs.Contains(ProgramSha1, StringComparer.OrdinalIgnoreCase) ? Runs.Now : Runs.Later;
}

/// <summary>An entry of games.json, the only place that knows about a particular game.</summary>
sealed record Game(string Name, string Page, string Repository, Disc[] Discs)
{
    public static Game[] All { get; } = Load();

    /// <summary>The version that the port is made for before all others.</summary>
    public Disc First => Discs.First(d => d.Runs == Runs.Now);

    /// <summary>The name of the port in its releases and folders. The one in Open-Ape/ae3-port is called ae3-port.</summary>
    public string Port => Repository.Split('/')[^1];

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
