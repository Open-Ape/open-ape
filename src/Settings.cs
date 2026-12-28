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
        try
        {
            choices = JsonSerializer.Deserialize<Dictionary<string, Choice?>>(File.ReadAllText(file), Json) ?? [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            choices = [];
        }
    }

    public string? PathFor(Game game) => Of(game).Path;

    /// <summary>The sum of an earlier full check, if the copy was complete and the file has not changed since.</summary>
    public string? Md5Of(DiscImage image) =>
        choices.Values.OfType<Choice>().SelectMany(c => (c.Earlier ?? []).OfType<Checked>().Prepend(Of(c)))
            .FirstOrDefault(c => (c.Path, c.Size, c.Changed) == (image.FilePath, image.Size, image.Changed))?.Md5;

    static Checked Of(Choice c) => new(c.Path, c.Size, c.Changed, c.Md5);

    // A bad copy is checked again next time: a better one put in its place has the same size and often the same time stamp.
    public void Remember(Game game, DiscImage image) => Change(game, Of(game) with
    {
        Path = image.FilePath, Size = image.Size, Changed = image.Changed, Md5 = image.State == DiscState.Complete ? image.Md5 : null,
        Earlier = [.. (Of(game).Earlier ?? []).OfType<Checked>().Prepend(Of(Of(game))).Where(c => c.Md5 is not null && c.Path != image.FilePath).DistinctBy(c => c.Path).Take(KeptSums)],
    });

    /// <summary>The folder with the player's settings, saves and logs, if it is not the usual one.</summary>
    public string? FolderFor(Game game) => Of(game).Folder;

    public void SetFolder(Game game, string? folder) => Change(game, Of(game) with { Folder = folder });

    /// <summary>Whether to ask GitHub for a newer version at every start.</summary>
    public bool AsksFor(Game game) => Of(game).Ask;

    public void SetAsks(Game game, bool ask) => Change(game, Of(game) with { Ask = ask });

    Choice Of(Game game) => choices.GetValueOrDefault(game.Name) ?? new();

    void Change(Game game, Choice choice)
    {
        choices[game.Name] = choice;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, JsonSerializer.Serialize(choices, Json));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // It has to be chosen again next time. That is no reason to disturb anyone now.
        }
    }
}
