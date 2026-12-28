using System.Text.Json;

namespace OpenApe;

/// <summary>Where things are kept: what can be loaded again, and what belongs to the player.</summary>
sealed record Places(string Home, string Documents)
{
    /// <summary>The variable lets tests and trials leave the things of the player alone. Then all of it is in that folder.</summary>
    public static Places OfThisUser()
    {
        if (Environment.GetEnvironmentVariable("OPEN_APE_HOME") is { Length: > 0 } other) return new(Path.GetFullPath(other), Path.GetFullPath(other));
        return new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Open-Ape"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Open-Ape"));
    }

    public string Settings => Path.Combine(Home, "launcher.json");
    public string PortOf(Game game) => Path.Combine(Home, "ports", game.Port);
    public string PlayerOf(Game game) => Path.Combine(Documents, game.Name);
}

/// <summary>What the launcher remembers for each game between starts.</summary>
sealed class Settings
{
    // Size and time stamp of the disc image tell whether the sum still belongs to the file.
    sealed record Choice(string? Path = null, long Size = 0, DateTime Changed = default, string? Md5 = null, string? Folder = null, bool Ask = true, Checked[]? Earlier = null);

    // An image that was chosen before and was complete. Whoever changes between versions of a game does not wait for the full check each time.
    sealed record Checked(string? Path, long Size, DateTime Changed, string? Md5);
    const int KeptSums = 5;

    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    readonly string file;
    readonly Dictionary<string, Choice?> choices;

    public Settings(string file)
    {
        this.file = file;
        try { choices = Read(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { choices = []; }
    }

    Dictionary<string, Choice?> Read()
    {
        try { return JsonSerializer.Deserialize<Dictionary<string, Choice?>>(Files.Patiently(() => File.ReadAllText(file)), Json) ?? []; }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException or JsonException) { return []; }
    }

    public string? PathFor(Game game) => Of(game).Path;

    /// <summary>The sum of an earlier full check, if the copy was complete and the file has not changed since.</summary>
    public string? Md5Of(DiscImage image) =>
        choices.Values.OfType<Choice>().SelectMany(c => (c.Earlier ?? []).OfType<Checked>().Prepend(Of(c)))
            .FirstOrDefault(c => (c.Path, c.Size, c.Changed) == (image.FilePath, image.Size, image.Changed))?.Md5;

    /// <summary>The image of this disc that was complete when it was last played or checked. It may be gone by now.</summary>
    public string? PathOf(Game game, Disc disc) =>
        (Of(game).Earlier ?? []).OfType<Checked>().Prepend(Of(Of(game))).FirstOrDefault(c => c.Md5 == disc.Md5)?.Path;

    static Checked Of(Choice c) => new(c.Path, c.Size, c.Changed, c.Md5);

    // Forget the earlier image too, so the next check does not immediately choose it again.
    public void ForgetEarlier(Game game, Disc disc)
    {
        Change(game, choice => choice with { Earlier = [.. (choice.Earlier ?? []).OfType<Checked>().Where(c => c.Md5 != disc.Md5)] });
    }

    // A bad copy is checked again next time: a better one put in its place has the same size and often the same time stamp.
    public void Remember(Game game, DiscImage image) => Change(game, choice => choice with
    {
        Path = image.FilePath, Size = image.Size, Changed = image.Changed, Md5 = image.State == DiscState.Complete ? image.Md5 : null,
        Earlier = [.. (choice.Earlier ?? []).OfType<Checked>().Prepend(Of(choice)).Where(c => c.Md5 is not null && c.Path != image.FilePath).DistinctBy(c => c.Path).Take(KeptSums)],
    });

    /// <summary>The folder with the player's settings, saves and logs, if it is not the usual one.</summary>
    public string? FolderFor(Game game) => Of(game).Folder;

    public void SetFolder(Game game, string? folder) => Change(game, choice => choice with { Folder = folder }, required: true);

    /// <summary>Whether to ask GitHub for a newer version at every start.</summary>
    public bool AsksFor(Game game) => Of(game).Ask;

    public void SetAsks(Game game, bool ask) => Change(game, choice => choice with { Ask = ask });

    Choice Of(Game game) => choices.GetValueOrDefault(game.Name) ?? new();

    void Change(Game game, Func<Choice, Choice> edit, bool required = false)
    {
        string folder = Path.GetDirectoryName(file)!;
        try
        {
            Directory.CreateDirectory(folder);
            using var turn = Files.TakeTurn(file);
            var latest = Read();
            latest[game.Name] = edit(latest.GetValueOrDefault(game.Name) ?? new());
            Files.Replace(file, JsonSerializer.SerializeToUtf8Bytes(latest, Json));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or Trouble)
        {
            // A disc can be chosen again. A folder must be saved before it can become the active one.
            if (required) throw Trouble.WithFiles(e, folder);
        }
        choices[game.Name] = edit(Of(game));
    }
}
