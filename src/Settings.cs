using System.Text;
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

    static readonly UTF8Encoding Utf8 = new(false, true);
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    readonly string file;
    readonly Dictionary<string, Choice?> choices;
    public Trouble? ReadProblem { get; private set; }

    public Settings(string file)
    {
        this.file = file;
        try { choices = Read(); }
        catch (Trouble e) { choices = []; ReadProblem = e; }
    }

    Dictionary<string, Choice?> Read()
    {
        try
        {
            string text = Files.Patiently(() => File.ReadAllText(file, Utf8));
            var saved = JsonSerializer.Deserialize<Dictionary<string, Choice?>>(text, Json);
            if (saved is null || saved.ContainsValue(null)) throw new JsonException();
            return saved;
        }
        // Only a missing file means a fresh start. A failed read must also stop a later write under the lock.
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return []; }
        catch (Exception e) when (e is JsonException or DecoderFallbackException)
        {
            throw new Trouble($"The launcher settings in {file} are damaged.", "Keep a copy and restore the file from a backup, then reopen Open-Ape.", e);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new Trouble($"Open-Ape could not read {file}.", "Check access to the file, then reopen Open-Ape.", e);
        }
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
        Change(game, Forget, required: true);

        Choice Forget(Choice choice)
        {
            if (choice.Md5 == disc.Md5 && choice.Path is { Length: > 0 })
                throw new Trouble("This disc is selected for play.", "Choose another disc on the first page, then try again.");
            if (choice.Earlier is not { } earlier || !earlier.Any(c => c?.Md5 == disc.Md5)) return choice;
            return choice with { Earlier = [.. earlier.OfType<Checked>().Where(c => c.Md5 != disc.Md5)] };
        }
    }

    // A bad copy is checked again next time: a better one put in its place has the same size and often the same time stamp.
    public void Remember(Game game, DiscImage image) => Change(game, choice => choice with
    {
        Path = image.FilePath, Size = image.Size, Changed = image.Changed, Md5 = image.State == DiscState.Complete ? image.Md5 : null,
        Earlier = [.. (choice.Earlier ?? []).OfType<Checked>().Prepend(Of(choice)).Where(c => c.Md5 is not null && c.Path != image.FilePath).DistinctBy(c => c.Path).Take(KeptSums)],
    }, required: false);

    /// <summary>The folder with the player's settings, saves and logs, if it is not the usual one.</summary>
    public string? FolderFor(Game game) => Of(game).Folder;

    public void SetFolder(Game game, string? folder) => Change(game, choice => choice with { Folder = folder }, required: true);

    /// <summary>Whether to ask GitHub for a newer version at every start.</summary>
    public bool AsksFor(Game game) => Of(game).Ask;

    public void SetAsks(Game game, bool ask)
    {
        Change(game, choice => choice with { Ask = ask }, required: true);
        ReadProblem = null;
    }

    Choice Of(Game game) => choices.GetValueOrDefault(game.Name) ?? new(Ask: ReadProblem is null);

    void Change(Game game, Func<Choice, Choice> edit, bool required)
    {
        var here = edit(Of(game));
        string folder = Path.GetDirectoryName(file)!;
        try
        {
            Directory.CreateDirectory(folder);
            using var turn = Files.TakeTurn(file);
            var latest = Read();
            var before = latest.GetValueOrDefault(game.Name) ?? new Choice(Ask: ReadProblem is null);
            var after = edit(before);
            if (!ReferenceEquals(before, after))  // no history to remove for a manually chosen second disc
            {
                latest[game.Name] = after;
                Files.Replace(file, JsonSerializer.SerializeToUtf8Bytes(latest, Json));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or Trouble)
        {
            // Only the automatic disc cache can continue in memory alone.
            if (required) throw Trouble.WithFiles(e, folder);
        }
        choices[game.Name] = here;
    }
}
