using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;

namespace OpenApe;

/// <summary>A version that can be loaded.</summary>
/// <param name="IsTest">Marked as a test version, by its number or by its release.</param>
/// <param name="TooNew">The number of an even newer version that this launcher does not understand, or nothing.</param>
sealed record Offer(Manifest Manifest, Uri Archive, bool IsTest, PortVersion? TooNew);

enum Step { Asking, Loading, Waiting, Unpacking }

/// <summary>How far a job is. The window looks at it from time to time, so no job has to know about a window.</summary>
sealed class Progress
{
    long done, all;

    public volatile Step Step;
    public long Done { get => Volatile.Read(ref done); set => Volatile.Write(ref done, value); }
    public long All { get => Volatile.Read(ref all); set => Volatile.Write(ref all, value); }
}

/// <summary>
/// Asks GitHub for the releases of a port and loads one, without a login, as anybody can do with a browser. Nothing is sent
/// but the question itself.
/// </summary>
sealed class GitHub
{
    readonly HttpClient web;
    readonly Uri questions;
    readonly TimeSpan patience;
    readonly Func<int, TimeSpan> pause;

    /// <param name="questions">Where the public interface of GitHub is.</param>
    /// <param name="patience">So long nothing at all may arrive before a connection counts as broken.</param>
    /// <param name="pause">How long to wait before the first, second, ... new try.</param>
    public GitHub(Uri questions, TimeSpan? patience = null, Func<int, TimeSpan>? pause = null)
    {
        this.questions = questions;
        this.patience = patience ?? TimeSpan.FromSeconds(30);
        this.pause = pause ?? (tries => TimeSpan.FromSeconds(1 << tries - 1));
        web = new HttpClient(new SocketsHttpHandler { ConnectTimeout = this.patience }) { Timeout = Timeout.InfiniteTimeSpan };
        web.DefaultRequestHeaders.UserAgent.ParseAdd("Open-Ape-launcher");  // GitHub gives no answer to a program without a name
    }

    /// <summary>The variable is for tests, so it can only lead to this same PC.</summary>
    public static GitHub OfThisUser() => new(
        Uri.TryCreate(Environment.GetEnvironmentVariable("OPEN_APE_GITHUB"), UriKind.Absolute, out var other) && other.IsLoopback
            ? other : new Uri("https://api.github.com/"));

    // What is needed of GitHub's answer. Its names are written like_this.
    sealed record Release(string TagName, bool Draft, bool Prerelease, Asset[] Assets);
    sealed record Asset(string Name, long Size, string State, Uri BrowserDownloadUrl);

    static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower, RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true };

    // All versions of a project, the highest number first. Releases with other names are none.
    async Task<(Release Release, PortVersion Version)[]> VersionsAsync(string repository, CancellationToken cancel)
    {
        var answer = await ReadAsync(new Uri(questions, $"repos/{repository}/releases?per_page=50"), 16 << 20, cancel);
        try
        {
            return [.. JsonSerializer.Deserialize<Release[]>(answer.Span, Json)!.Where(r => r is { Draft: false })
                .Select(r => (r, PortVersion.From(r.TagName.TrimStart('v'))!)).Where(r => r.Item2 is not null).OrderByDescending(r => r.Item2)];
        }
        catch (JsonException e) { throw NotGitHub(e); }
    }

    /// <summary>The number of the newest version of a program for Windows, or nothing.</summary>
    public async Task<PortVersion?> NewestNumberAsync(string repository, CancellationToken cancel) =>
        (await VersionsAsync(repository, cancel)).FirstOrDefault(r => r.Release.Assets.Any(a => a.Name.EndsWith("-windows-x64.zip"))).Version;

    /// <summary>The newest version of a port whose manifest this launcher understands.</summary>
    public async Task<Offer> NewestAsync(string repository, CancellationToken cancel)
    {
        string port = repository.Split('/')[^1];
        PortVersion? tooNew = null;
        Trouble? damaged = null;
        foreach (var (release, version) in await VersionsAsync(repository, cancel))
        {
            // A version can be there for other systems only.
            if (release.Assets.FirstOrDefault(a => a.Name == $"{port}-{version}-windows-x64.json") is not Asset list) continue;
            var json = await ReadAsync(list.BrowserDownloadUrl, Manifest.Limit, cancel);
            try
            {
                var manifest = Manifest.Read(json, port);
                var archive = release.Assets.FirstOrDefault(a => a.Name == manifest.Archive?.Name && a.Size == manifest.Archive.Size && a.State == "uploaded");
                if (archive is null || manifest.Version != version.ToString())
                    throw new Trouble($"Version {version} is not complete on GitHub.", "Try again in a few minutes. Perhaps it is just being put there.");
                return new Offer(manifest, archive.BrowserDownloadUrl, release.Prerelease || manifest.IsEarly, tooNew);
            }
            catch (NewerFormat) { tooNew ??= version; }
            catch (Trouble e) { damaged ??= e; }
        }
        throw tooNew is not null ? new Trouble($"Version {tooNew} of the port needs a newer launcher.", "Get the newest launcher, then try again.") { Page = NewerFormat.Launcher }
            : damaged ?? new Trouble("There is nothing to download yet.", "The page of the port says how far it is.");
    }

    /// <summary>
    /// Loads the archive into a file. What an earlier try has left there is used, so a broken connection costs nothing. In the
    /// end size and check sum have to be right, or the file is deleted.
    /// </summary>
    public async Task LoadAsync(Offer offer, string file, Progress progress, CancellationToken cancel)
    {
        var archive = offer.Manifest.Archive!;
        progress.All = archive.Size;
        if (Length(file) > archive.Size) File.Delete(file);
        bool isRest = Length(file) > 0;
        while (true)
        {
            await LoadAllAsync(offer.Archive, file, archive.Size, progress, cancel);
            using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
                if ((await SHA256.HashDataAsync(stream, cancel)).AsSpan().SequenceEqual(Convert.FromHexString(archive.Sha256))) return;
            File.Delete(file);
            if (!isRest) throw NotTheFile();
            isRest = false;  // the beginning was perhaps that of another file: once more, from the start
        }
    }

    static Trouble NotTheFile() => new("What has arrived is not the file that was published.", "It has been deleted. Try again later.");

    async Task LoadAllAsync(Uri from, string file, long size, Progress progress, CancellationToken cancel)
    {
        long most = Length(file);
        for (int tries = 0; Length(file) < size;)
        {
            try
            {
                progress.Step = Step.Loading;
                await LoadRestAsync(from, file, size, progress, cancel);
            }
            catch (Broken e)
            {
                // A try that has brought something new counts as the first one.
                long now = Length(file);
                tries = now > most ? 1 : tries + 1;
                most = Math.Max(most, now);
                if (tries == 5) throw e.Told;
                progress.Step = Step.Waiting;
                await Task.Delay(pause(tries), cancel);
            }
        }
    }

    async Task LoadRestAsync(Uri from, string file, long size, Progress progress, CancellationToken cancel)
    {
        long have = Length(file);
        using var request = new HttpRequestMessage(HttpMethod.Get, from);
        if (have > 0) request.Headers.Range = new RangeHeaderValue(have, null);
        using var answer = await SendAsync(request, cancel);
        // The servers behind GitHub do not say whether it is still the same file. Its check sum does, in the end.
        bool goesOn = answer.StatusCode == HttpStatusCode.PartialContent && answer.Content.Headers.ContentRange is { From: long at, Length: long whole } && at == have && whole == size;
        if (have > 0 && !goesOn && answer.StatusCode != HttpStatusCode.OK)
        {
            File.Delete(file);
            throw new Broken(Lost(null));
        }
        if (answer.Content.Headers.ContentLength is long promised && promised != size - (goesOn ? have : 0)) throw NotGitHub(null);

        using var into = new FileStream(file, goesOn ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.Read);
        progress.Done = into.Position;
        using var stream = await answer.Content.ReadAsStreamAsync(cancel);
        var buffer = new byte[1 << 17];
        while (into.Position < size)
        {
            int read;
            using (var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel))
            {
                limit.CancelAfter(patience);
                try { read = await stream.ReadAsync(buffer, limit.Token); }
                catch (Exception e) when (e is IOException or HttpRequestException || e is OperationCanceledException && !cancel.IsCancellationRequested)
                {
                    throw new Broken(Lost(e));
                }
            }
            if (read == 0) throw new Broken(Lost(null));
            into.Write(buffer, 0, (int)Math.Min(read, size - into.Position));
            progress.Done = into.Position;
        }
    }

    // A small answer as a whole.
    async Task<ReadOnlyMemory<byte>> ReadAsync(Uri from, int limit, CancellationToken cancel)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, from);
        if (from.Host == questions.Host)
        {
            request.Headers.Accept.ParseAdd("application/vnd.github+json");
            request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
        }
        using var time = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        time.CancelAfter(patience);
        try
        {
            using var answer = await SendAsync(request, time.Token);
            await answer.Content.LoadIntoBufferAsync(limit, time.Token);
            return await answer.Content.ReadAsByteArrayAsync(time.Token);
        }
        catch (Broken e) { throw e.Told; }
        catch (Exception e) when (e is IOException or HttpRequestException || e is OperationCanceledException && !cancel.IsCancellationRequested)
        {
            throw NoConnection(e);
        }
    }

    // The head of an answer, if it is a good one. Broken: it can be worth another try.
    async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
    {
        HttpResponseMessage answer;
        using (var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel))
        {
            limit.CancelAfter(patience);
            try { answer = await web.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, limit.Token); }
            catch (Exception e) when (e is HttpRequestException or IOException || e is OperationCanceledException && !cancel.IsCancellationRequested)
            {
                throw new Broken(NoConnection(e));
            }
        }
        if (answer.IsSuccessStatusCode || answer.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable) return answer;
        using (answer)
        {
            string? Header(string name) => answer.Headers.TryGetValues(name, out var values) ? values.First() : null;
            if (answer.StatusCode is HttpStatusCode.TooManyRequests || answer.StatusCode is HttpStatusCode.Forbidden && (Header("X-RateLimit-Remaining") == "0" || Header("Retry-After") is not null))
            {
                DateTimeOffset? again = long.TryParse(Header("X-RateLimit-Reset"), out long second) && second is > 0 and < 1L << 36 ? DateTimeOffset.FromUnixTimeSeconds(second)
                    : answer.Headers.RetryAfter?.Delta is TimeSpan wait ? DateTimeOffset.Now + wait : null;
                throw new Trouble("GitHub has had too many questions from your network and gives no answer for now.",
                    again is { } time ? $"Try again after {time.ToLocalTime().AddMinutes(1):HH:mm}." : "Try again in an hour.");
            }
            int code = (int)answer.StatusCode;
            if (code == 404) throw new Trouble("This version of the port is not on GitHub.", "The page of the port says how far it is.");
            var trouble = new Trouble($"GitHub cannot answer at the moment (error {code}).", "Try again later.");
            throw code >= 500 ? new Broken(trouble) : trouble;
        }
    }

    // Hotels and trains answer everything with a page of their own until somebody has signed in.
    static Trouble NotGitHub(Exception? e) => new("This answer did not come from GitHub.",
        "Does this network want you to sign in first? Open any page in the browser, then try again.", e);

    static Trouble NoConnection(Exception e) => (e as HttpRequestException)?.HttpRequestError == HttpRequestError.SecureConnectionError
        ? new("There is no secure connection to GitHub.", "Is the date of this PC right? If so, something in your network gets in between.", e)
        : new("There is no connection to GitHub.", "Check your network, then try again. You can also install from a file.", e);

    static Trouble Lost(Exception? e) => new("The connection to GitHub was lost.", "What has arrived is kept. The next try goes on from there.", e);

    static long Length(string file) => new FileInfo(file) is { Exists: true } info ? info.Length : 0;

    // A connection that could be there again in a moment, and what the player hears if it is not.
    sealed class Broken(Trouble told) : Exception
    {
        public Trouble Told { get; } = told;
    }
}
