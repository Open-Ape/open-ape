using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace OpenApe;

/// <summary>A version like 0.2.0 or 0.2.0-beta.1, in the order of semver.org. It is also the name of a folder.</summary>
sealed partial record PortVersion(int Major, int Minor, int Patch, string Suffix) : IComparable<PortVersion>
{
    public static PortVersion? From(string? text) => Form().Match(text ?? "") is { Success: true } m
        ? new(int.Parse(m.Groups[1].ValueSpan), int.Parse(m.Groups[2].ValueSpan), int.Parse(m.Groups[3].ValueSpan), m.Groups[4].Value) : null;

    public int CompareTo(PortVersion? other)
    {
        if (other is null) return 1;
        int order = (Major, Minor, Patch).CompareTo((other.Major, other.Minor, other.Patch));
        if (order != 0) return order;
        if (Suffix == "" || other.Suffix == "") return (Suffix == "").CompareTo(other.Suffix == "");  // test versions come before the finished one
        string[] mine = Suffix.Split('.'), its = other.Suffix.Split('.');
        for (int i = 0; i < Math.Min(mine.Length, its.Length); i++)
        {
            string a = mine[i], b = its[i];
            bool number = a.Length > 0 && a.All(char.IsAsciiDigit), otherNumber = b.Length > 0 && b.All(char.IsAsciiDigit);
            if (number != otherNumber) return number ? -1 : 1;
            if (number)
            {
                a = a.TrimStart('0');
                b = b.TrimStart('0');
                if (a.Length != b.Length) return a.Length.CompareTo(b.Length);
            }
            order = string.CompareOrdinal(a, b);
            if (order != 0) return order;
        }
        return mine.Length.CompareTo(its.Length);
    }

    public override string ToString() => $"{Major}.{Minor}.{Patch}{(Suffix == "" ? "" : "-" + Suffix)}";

    [GeneratedRegex(@"^([0-9]{1,6})\.([0-9]{1,6})\.([0-9]{1,6})(?:-([0-9A-Za-z](?:[0-9A-Za-z.-]{0,30}[0-9A-Za-z])?))?\z")]
    private static partial Regex Form();
}

/// <summary>A file of a port. Its path has slashes and begins in the folder of the port.</summary>
sealed record PortFile(string Path, long Size, string Sha256);

/// <summary>The file that a release is loaded as.</summary>
sealed record PortArchive(string Name, long Size, string Sha256);

/// <summary>What a version of a port says about itself, in manifest.json. It comes from outside, so nothing in it is trusted.</summary>
sealed partial record Manifest(string Name, string Version, string Date, string Source, string Program, string[] Discs, PortFile[] Files, PortArchive? Archive = null)
{
    public const string FileName = "manifest.json";
    public const int Limit = 1 << 20;
    const int KnownFormat = 1;
    const long SizeLimit = 4L << 30;

    static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase, RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true,
    };

    public PortVersion Number => PortVersion.From(Version)!;

    /// <summary>Everything before 1.0.0 is a test version, whatever its release says.</summary>
    public bool IsEarly => Number.Major == 0 || Number.Suffix != "";

    /// <summary>23 December 2026. Always in English, like everything here.</summary>
    public string Day => DateOnly.TryParseExact(Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
        ? day.ToString("d MMMM yyyy", CultureInfo.InvariantCulture) : "an unknown date";

    public long UnpackedSize => Files.Sum(f => f.Size);

    /// <summary>Whether a mod with this id comes with the port. One that a player has put into the same folder does not.</summary>
    public bool HasMod(string id) => Files.Any(f => f.Path.StartsWith($"mods/{id}/", StringComparison.OrdinalIgnoreCase));

    /// <summary>The second program file of a port, which only Proton on Linux needs: its name ends with "-wine.exe". Windows never runs it, so the game
    /// can be played without it if a virus scanner takes it away.</summary>
    public bool IsOnlyForLinux(PortFile file) => string.Equals(file.Path, Program[..^".exe".Length] + "-wine.exe", StringComparison.OrdinalIgnoreCase);

    /// <summary>Reads and checks it. <see cref="NewerFormat"/> if this launcher is too old for it.</summary>
    public static Manifest Read(ReadOnlyMemory<byte> json, string port)
    {
        if (json.Span.StartsWith("\uFEFF"u8)) json = json[3..];  // some editors write this mark
        Manifest? manifest;
        try
        {
            using (var document = JsonDocument.Parse(json))
                if (document.RootElement.ValueKind == JsonValueKind.Object && document.RootElement.TryGetProperty("format", out var format)
                    && format.TryGetInt32(out int number) && number > KnownFormat)
                    throw new NewerFormat();
            manifest = JsonSerializer.Deserialize<Manifest>(json.Span, Json);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            throw Damaged(e);
        }
        return manifest is not null && manifest.IsSound(port) ? manifest : throw Damaged(null);
    }

    static Trouble Damaged(Exception? cause) =>
        new("The list of files of this version is damaged.", "Try again later, or tell us about it on Discord.", cause);

    bool IsSound(string port) =>
        Name == port && PortVersion.From(Version) is not null
        && Uri.TryCreate(Source, UriKind.Absolute, out var source) && source.Scheme == Uri.UriSchemeHttps
        && Files.Length is > 0 and < 10000 && Files.All(f => f is not null && IsSafe(f.Path) && f.Size is >= 0 and <= SizeLimit && Sum().IsMatch(f.Sha256))
        && Files.Sum(f => f.Size) <= SizeLimit
        && Files.DistinctBy(f => f.Path, StringComparer.OrdinalIgnoreCase).Count() == Files.Length
        && Files.Any(f => f.Path == Program) && Program.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
        && Discs.All(d => d is not null)
        && (Archive is null || IsSafe(Archive.Name) && Archive.Size is > 0 and <= SizeLimit && Sum().IsMatch(Archive.Sha256));

    public static bool IsModId(string id) => id.Length is >= 2 and <= 40 && char.IsAsciiLetterLower(id[0])
        && id.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '-') && SafePath(id);

    static bool IsSafe(string path) => path != FileName && SafePath(path);

    public static bool SafePath(string path) => path.Length is > 0 and <= 200
        && path.Split('/').All(part => part.Length > 0 && !part.EndsWith('.') && !part.EndsWith(' ') && !Device().IsMatch(part)
            && part.IndexOfAny(Path.GetInvalidFileNameChars()) < 0);

    [GeneratedRegex(@"^(con|prn|aux|nul|conin\$|conout\$|com[0-9¹²³]|lpt[0-9¹²³]) *(\..*)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Device();

    [GeneratedRegex(@"^[0-9A-Fa-f]{64}\z")]
    private static partial Regex Sum();
}
