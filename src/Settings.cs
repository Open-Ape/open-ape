using System.Text.Json;

namespace OpenApe;

/// <summary>The disc image last chosen for each game, kept between starts.</summary>
sealed class Settings
{
    // Size and time stamp tell whether the sum still belongs to the file.
    sealed record Choice(string Path, long Size, DateTime Changed, string? Md5);

    static readonly JsonSerializerOptions Json = new() { RespectNullableAnnotations = true, WriteIndented = true };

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

    /// <summary>The variable lets tests and trials leave the settings of the player alone.</summary>
    public static Settings OfThisUser() => new(
        Environment.GetEnvironmentVariable("OPEN_APE_SETTINGS") is { Length: > 0 } other
            ? Path.GetFullPath(other)
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Open-Ape", "launcher.json"));

    public string? PathFor(Game game) => choices.GetValueOrDefault(game.Name)?.Path;

    /// <summary>The sum of an earlier full check, if the copy was complete and the file has not changed since.</summary>
    public string? Md5Of(DiscImage image) =>
        choices.Values.FirstOrDefault(c => c is not null
            && (c.Path, c.Size, c.Changed) == (image.FilePath, image.Size, image.Changed))?.Md5;

    public void Remember(Game game, DiscImage image)
    {
        // A bad copy is checked again next time: a better one put in its place has the same size and often the same time stamp.
        choices[game.Name] = new Choice(image.FilePath, image.Size, image.Changed, image.State == DiscState.Complete ? image.Md5 : null);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, JsonSerializer.Serialize(choices, Json));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The image has to be chosen again next time. That is no reason to disturb anyone now.
        }
    }
}
