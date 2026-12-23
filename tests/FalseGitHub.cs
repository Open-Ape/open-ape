using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace OpenApe.Tests;

/// <summary>What was asked: the path with everything behind it, and the lines of the head.</summary>
sealed record Question(string Path, Dictionary<string, string> Head)
{
    /// <summary>Where the wanted part begins, or 0 for everything.</summary>
    public int From => Head.TryGetValue("Range", out var range) ? int.Parse(range.Replace("bytes=", "").TrimEnd('-')) : 0;
}

/// <summary>What is answered, and what goes wrong with it.</summary>
sealed record Answer(int Status, byte[] Body)
{
    public Dictionary<string, string> Head { get; init; } = [];

    /// <summary>The connection ends after so many bytes of the body.</summary>
    public int? BreaksAfter { get; init; }

    /// <summary>Nothing more comes after so many bytes, and the connection stays open.</summary>
    public int? StandsStillAfter { get; init; }

    public static Answer Text(string text, int status = 200) => new(status, Encoding.UTF8.GetBytes(text));

    /// <summary>A file as the servers behind GitHub give it: all of it, or the end of it if somebody asks for that.</summary>
    public static Answer File(byte[] content, Question question)
    {
        int from = question.From;
        if (from == 0) return new(200, content);
        if (from >= content.Length) return new(416, []) { Head = { ["Content-Range"] = $"bytes */{content.Length}" } };
        return new(206, content[from..]) { Head = { ["Content-Range"] = $"bytes {from}-{content.Length - 1}/{content.Length}" } };
    }
}

/// <summary>Plays GitHub on this PC: the public list of releases and the files, with every fault that a test wants.</summary>
sealed class FalseGitHub : IDisposable
{
    readonly TcpListener listener = new(IPAddress.Loopback, 0);
    readonly List<object> releases = [];

    public FalseGitHub()
    {
        listener.Start();
        Address = new Uri($"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/");
        _ = Listen();
    }

    public Uri Address { get; }

    /// <summary>Everything that was asked, in order.</summary>
    public List<Question> Questions { get; } = [];

    public List<string> Paths { get { lock (Questions) return [.. Questions.Select(q => q.Path)]; } }

    /// <summary>The files that can be loaded, by their path. A test can put a fault in the place of one.</summary>
    public Dictionary<string, Func<Question, Answer>> Files { get; } = [];

    public string Repository { get; init; } = TinyDisc.Game.Repository;

    /// <summary>The newest version of the launcher itself, or nothing.</summary>
    public string? Launcher { get; set; }

    /// <summary>In place of the list of releases.</summary>
    public Func<Question, Answer>? List { get; set; }

    /// <summary>Puts a version there, as its makers would.</summary>
    public void Publish(TinyPort port, bool isDraft = false, bool isPrerelease = false, bool withList = true, string? tag = null)
    {
        var files = new Dictionary<string, byte[]> { ["notes.txt"] = [1, 2, 3], [port.ArchiveName] = port.Archive };
        if (withList) files[port.ListName] = port.List;
        Publish(tag ?? "v" + port.Version, files, isDraft, isPrerelease);
    }

    public void Publish(string tag, Dictionary<string, byte[]> files, bool isDraft, bool isPrerelease)
    {
        var assets = files.Select(file =>
        {
            // As on GitHub, the address leads to another one, and that one has the file.
            string path = $"/download/{tag}/{file.Key}";
            Files.TryAdd(path, _ => new(302, []) { Head = { ["Location"] = "/storage" + path } });
            Files.TryAdd("/storage" + path, question => Answer.File(file.Value, question));
            return new { name = file.Key, size = file.Value.Length, state = "uploaded", browser_download_url = new Uri(Address, path), digest = "sha256:0" };
        }).ToArray();
        releases.Add(new { tag_name = tag, draft = isDraft, prerelease = isPrerelease, name = "A release", body = (string?)null, assets, html_url = Address });
    }

    public static string StorageOf(TinyPort port) => $"/storage/download/v{port.Version}/{port.ArchiveName}";

    public void Dispose() => listener.Dispose();

    async Task Listen()
    {
        try
        {
            while (true) _ = Serve(await listener.AcceptTcpClientAsync());
        }
        catch (Exception e) when (e is SocketException or ObjectDisposedException) { }
    }

    async Task Serve(TcpClient client)
    {
        using var _ = client;
        try
        {
            var stream = client.GetStream();
            using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
            if (await reader.ReadLineAsync() is not string first) return;
            var head = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            while (await reader.ReadLineAsync() is { Length: > 0 } line)
                if (line.Split(':', 2) is [var name, var value]) head[name] = value.Trim();
            var question = new Question(first.Split(' ')[1], head);
            lock (Questions) Questions.Add(question);

            var answer = AnswerTo(question);
            var text = new StringBuilder($"HTTP/1.1 {answer.Status} Something\r\nConnection: close\r\n");
            foreach (var (name, value) in answer.Head) text.Append($"{name}: {value}\r\n");
            if (!answer.Head.ContainsKey("Content-Length")) text.Append($"Content-Length: {answer.Body.Length}\r\n");
            await stream.WriteAsync(Encoding.ASCII.GetBytes(text + "\r\n"));
            int count = Math.Min(answer.Body.Length, answer.BreaksAfter ?? answer.StandsStillAfter ?? int.MaxValue);
            await stream.WriteAsync(answer.Body.AsMemory(0, count));
            if (answer.StandsStillAfter is not null) await Task.Delay(TimeSpan.FromSeconds(20));
        }
        catch (IOException) { }  // the other side did not want the rest
    }

    Answer AnswerTo(Question question)
    {
        if (question.Path.StartsWith("/repos/"))
        {
            // GitHub turns away whoever does not say what it is.
            if (!question.Head.ContainsKey("User-Agent")) return Answer.Text("Request forbidden", 403);
            if (Launcher is not null && question.Path == "/repos/Open-Ape/open-ape/releases?per_page=50")
                return Answer.Text($$"""[{"tag_name":"v{{Launcher}}","draft":false,"prerelease":true,"assets":[{"name":"open-ape-{{Launcher}}-windows-x64.zip","size":1,"state":"uploaded","browser_download_url":"{{Address}}"}]}]""");
            return List?.Invoke(question) ?? (question.Path == $"/repos/{Repository}/releases?per_page=50" ? Answer.Text(JsonSerializer.Serialize(releases)) : Answer.Text("{\"message\":\"Not Found\"}", 404));
        }
        return Files.TryGetValue(question.Path, out var file) ? file(question) : Answer.Text("Not Found", 404);
    }
}
