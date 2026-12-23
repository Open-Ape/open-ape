using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;

namespace OpenApe.Tests;

/// <summary>Asks a false GitHub for versions and loads them, with everything that can go wrong on the way.</summary>
[TestClass]
public sealed class GitHubTests
{
    const string Repository = "Example/example-port";
    readonly string folder = Directory.CreateTempSubdirectory("open-ape-test-").FullName;
    readonly FalseGitHub server = new();

    // As the real one, but it does not wait.
    GitHub Client => new(server.Address, TimeSpan.FromSeconds(1), _ => TimeSpan.Zero);

    string Target => Path.Combine(folder, "archive.part");

    [TestCleanup]
    public void Clean()
    {
        server.Dispose();
        Directory.Delete(folder, recursive: true);
    }

    static async Task<Trouble> Fails(Func<Task> action, string what, string advice)
    {
        var trouble = await Assert.ThrowsAsync<Trouble>(action);
        Assert.AreEqual(what, trouble.Message);
        Assert.AreEqual(advice, trouble.Advice);
        return trouble;
    }

    Task<Offer> Newest() => Client.NewestAsync(Repository, CancellationToken.None);

    async Task Load(TinyPort port, Progress? progress = null, GitHub? client = null)
    {
        server.Publish(port);
        await (client ?? Client).LoadAsync(await Newest(), Target, progress ?? new(), CancellationToken.None);
        CollectionAssert.AreEqual(port.Archive, File.ReadAllBytes(Target));
    }

    [TestMethod]
    public async Task NewestVersionIsTheHighestNumberAndNotTheLastOne()
    {
        server.Publish(new TinyPort("0.9.0"));
        server.Publish(new TinyPort("0.10.0"), isPrerelease: true);
        server.Publish(new TinyPort("0.10.0-beta.2"));
        server.Publish(new TinyPort("0.2.0"));
        server.Publish(new TinyPort("0.11.0"), isDraft: true);         // nobody but its makers can see it
        server.Publish(new TinyPort("0.12.0"), withList: false);       // not for Windows
        server.Publish(new TinyPort("0.13.0"), tag: "nightly");        // not a version
        var offer = await Newest();
        Assert.AreEqual("0.10.0", offer.Manifest.Version);
        Assert.IsTrue(offer.IsTest);
        Assert.IsNull(offer.TooNew);
        Assert.AreEqual("23 December 2026", offer.Manifest.Day);
    }

    [TestMethod]
    [DataRow("1.0.0", false, false)]
    [DataRow("1.0.0", true, true)]
    [DataRow("0.3.0", false, true)]
    [DataRow("1.0.0-rc.1", false, true)]
    public async Task TestVersionsAreCalledSo(string version, bool isPrerelease, bool expected)
    {
        server.Publish(new TinyPort(version), isPrerelease: isPrerelease);
        Assert.AreEqual(expected, (await Newest()).IsTest);
    }

    [TestMethod]
    public async Task NothingButTheQuestionIsSent()
    {
        await Load(new TinyPort("0.1.0"));
        foreach (var question in server.Questions)
            Assert.IsEmpty(question.Head.Keys.Except(["Host", "User-Agent", "Accept", "X-GitHub-Api-Version", "Range"], StringComparer.OrdinalIgnoreCase));
        Assert.IsTrue(server.Questions.All(q => q.Head["User-Agent"] == "Open-Ape-launcher"));
    }

    [TestMethod]
    public async Task VersionOfANewerFormIsLeftOutAndNamed()
    {
        server.Publish(new TinyPort("0.3.0", list => { list["format"] = 2; list["files"] = "elsewhere"; }));
        server.Publish(new TinyPort("0.2.0"));
        var offer = await Newest();
        Assert.AreEqual("0.2.0", offer.Manifest.Version);
        Assert.AreEqual("0.3.0", offer.TooNew?.ToString());
    }

    [TestMethod]
    public async Task OnlyVersionsOfANewerForm()
    {
        server.Publish(new TinyPort("0.3.0", list => list["format"] = 2));
        var trouble = await Fails(Newest, "Version 0.3.0 of the port needs a newer launcher.", "Get the newest launcher, then try again.");
        Assert.AreEqual(NewerFormat.Launcher, trouble.Page);
    }

    [TestMethod]
    public async Task NoVersionYet()
    {
        await Fails(Newest, "There is nothing to download yet.", "The page of the port says how far it is.");
        server.List = _ => Answer.Text("{\"message\":\"Not Found\"}", 404);
        await Fails(Newest, "This version of the port is not on GitHub.", "The page of the port says how far it is.");
    }

    [TestMethod]
    public async Task VersionThatIsJustBeingPutThere()
    {
        server.Publish(new TinyPort("0.2.0", list => { if (list["archive"] is JsonObject archive) archive["size"] = 5; }));
        await Fails(Newest, "Version 0.2.0 is not complete on GitHub.", "Try again in a few minutes. Perhaps it is just being put there.");
        server.Publish(new TinyPort("0.1.0"));
        Assert.AreEqual("0.1.0", (await Newest()).Manifest.Version);
    }

    [TestMethod]
    public async Task NoNetwork()
    {
        const string what = "There is no connection to GitHub.", advice = "Check your network, then try again. You can also install from a file.";
        server.Dispose();
        await Fails(Newest, what, advice);
        await Fails(() => new GitHub(new Uri("http://no-such-computer.invalid/"), TimeSpan.FromSeconds(2)).NewestAsync(Repository, CancellationToken.None), what, advice);
    }

    [TestMethod]
    public async Task ServerThatSaysNothing()
    {
        server.List = _ => new(200, new byte[100]) { StandsStillAfter = 10 };
        var time = Stopwatch.StartNew();
        await Fails(Newest, "There is no connection to GitHub.", "Check your network, then try again. You can also install from a file.");
        Assert.IsLessThan(10, time.Elapsed.TotalSeconds);
    }

    [TestMethod]
    [DataRow(403)]
    [DataRow(429)]
    public async Task TooManyQuestions(int status)
    {
        var again = DateTimeOffset.Now.AddMinutes(25);
        server.List = _ => Answer.Text("{\"message\":\"API rate limit exceeded\"}", status) with
        {
            Head = new() { ["X-RateLimit-Limit"] = "60", ["X-RateLimit-Remaining"] = "0", ["X-RateLimit-Reset"] = $"{again.ToUnixTimeSeconds()}" },
        };
        await Fails(Newest, "GitHub has had too many questions from your network and gives no answer for now.", $"Try again after {again.AddMinutes(1):HH:mm}.");
        server.List = _ => Answer.Text("", status) with { Head = new() { ["Retry-After"] = "60" } };
        StringAssert.StartsWith((await Assert.ThrowsAsync<Trouble>(Newest)).Advice, "Try again after ");
    }

    [TestMethod]
    public async Task PageOfAHotelInPlaceOfAnAnswer()
    {
        server.List = _ => Answer.Text("<html>Please sign in</html>");
        await Fails(Newest, "This answer did not come from GitHub.", "Does this network want you to sign in first? Open any page in the browser, then try again.");
    }

    [TestMethod]
    [DataRow(500)]
    [DataRow(403)]
    public async Task GitHubHasATroubleOfItsOwn(int status)
    {
        server.List = _ => Answer.Text("Unicorn", status);
        await Fails(Newest, $"GitHub cannot answer at the moment (error {status}).", "Try again later.");
    }

    [TestMethod]
    public async Task ArchiveIsLoadedAndCompared()
    {
        var progress = new Progress();
        var port = new TinyPort("0.1.0");
        await Load(port, progress);
        Assert.AreEqual(port.Archive.Length, progress.All);
        Assert.AreEqual(port.Archive.Length, progress.Done);
    }

    [TestMethod]
    public async Task BrokenConnectionGoesOnWhereItWas()
    {
        var port = new TinyPort("0.1.0");
        var from = new List<int>();
        server.Files[FalseGitHub.StorageOf(port)] = question =>
        {
            from.Add(question.From);
            return Answer.File(port.Archive, question) with { BreaksAfter = from.Count < 8 ? 40_000 : null };
        };
        await Load(port);
        CollectionAssert.AreEqual(Enumerable.Range(0, 8).Select(i => i * 40_000).ToArray(), from);
    }

    [TestMethod]
    public async Task ConnectionThatStandsStillIsTriedAgain()
    {
        var port = new TinyPort("0.1.0");
        int asked = 0;
        server.Files[FalseGitHub.StorageOf(port)] = question => Answer.File(port.Archive, question) with { StandsStillAfter = asked++ == 0 ? 1000 : null };
        await Load(port);
        Assert.AreEqual(2, asked);
    }

    [TestMethod]
    public async Task ServerThatKnowsNoPartsBeginsAgain()
    {
        var port = new TinyPort("0.1.0");
        int asked = 0;
        server.Files[FalseGitHub.StorageOf(port)] = _ => new(200, port.Archive) { BreaksAfter = asked++ == 0 ? 50_000 : null };
        await Load(port);
        Assert.AreEqual(2, asked);
    }

    [TestMethod]
    public async Task ErrorsOnTheWayAreTriedAgain()
    {
        var port = new TinyPort("0.1.0");
        int asked = 0;
        server.Files[FalseGitHub.StorageOf(port)] = question => asked++ is 0 or 2 ? Answer.Text("", 502) : Answer.File(port.Archive, question) with { BreaksAfter = asked < 3 ? 1000 : null };
        await Load(port);
        Assert.AreEqual(4, asked);
    }

    [TestMethod]
    public async Task ConnectionIsGoneForGood()
    {
        var port = new TinyPort("0.1.0");
        server.Publish(port);
        int asked = 0;
        server.Files[FalseGitHub.StorageOf(port)] = question => Answer.File(port.Archive, question) with { BreaksAfter = asked++ == 0 ? 70_000 : 0 };
        var offer = await Newest();
        await Fails(() => Client.LoadAsync(offer, Target, new(), CancellationToken.None),
            "The connection to GitHub was lost.", "What has arrived is kept. The next try goes on from there.");
        Assert.AreEqual(70_000, new FileInfo(Target).Length);

        // The next try, perhaps on another day.
        server.Files[FalseGitHub.StorageOf(port)] = question => question.From == 70_000 ? Answer.File(port.Archive, question) : Answer.Text("", 400);
        await Client.LoadAsync(offer, Target, new(), CancellationToken.None);
        CollectionAssert.AreEqual(port.Archive, File.ReadAllBytes(Target));
    }

    [TestMethod]
    public async Task PlayerCancelsAndWhatIsThereIsKept()
    {
        var port = new TinyPort("0.1.0");
        server.Publish(port);
        server.Files[FalseGitHub.StorageOf(port)] = question => Answer.File(port.Archive, question) with { StandsStillAfter = 60_000 };
        var offer = await Newest();
        var progress = new Progress();
        using var stop = new CancellationTokenSource();
        var loading = new GitHub(server.Address).LoadAsync(offer, Target, progress, stop.Token);
        while (progress.Done < 60_000) await Task.Delay(10);
        stop.Cancel();
        await Assert.ThrowsAsync<OperationCanceledException>(() => loading);
        Assert.AreEqual(60_000, new FileInfo(Target).Length);
    }

    [TestMethod]
    public async Task WrongFileIsDeleted()
    {
        const string what = "What has arrived is not the file that was published.", advice = "It has been deleted. Try again later.";
        const string other = "This answer did not come from GitHub.", otherAdvice = "Does this network want you to sign in first? Open any page in the browser, then try again.";
        var port = new TinyPort("0.1.0");
        server.Publish(port);
        var offer = await Newest();
        byte[] changed = [.. port.Archive[..^1], (byte)(port.Archive[^1] + 1)];
        server.Files[FalseGitHub.StorageOf(port)] = question => Answer.File(changed, question);
        await Fails(() => Client.LoadAsync(offer, Target, new(), CancellationToken.None), what, advice);
        Assert.IsFalse(File.Exists(Target));

        // What is there already stays when a hotel answers with a page of its own.
        File.WriteAllBytes(Target, port.Archive[..5000]);
        foreach (var content in new[] { port.Archive[..^1], [.. port.Archive, 0], Encoding.ASCII.GetBytes("<html>Please sign in</html>") })
        {
            server.Files[FalseGitHub.StorageOf(port)] = _ => new(200, content);
            await Fails(() => Client.LoadAsync(offer, Target, new(), CancellationToken.None), other, otherAdvice);
            Assert.AreEqual(5000, new FileInfo(Target).Length);
        }
    }

    [TestMethod]
    public async Task RestOfAnotherFileCostsOnlyASecondTry()
    {
        var port = new TinyPort("0.1.0");
        File.WriteAllBytes(Target, new byte[1000]);
        await Load(port);
        CollectionAssert.AreEqual(new[] { 1000, 0 }, server.Questions.Where(q => q.Path.StartsWith("/storage") && q.Path.EndsWith(".zip")).Select(q => q.From).ToArray());

        File.WriteAllBytes(Target, new byte[port.Archive.Length + 5]);
        await Client.LoadAsync(await Newest(), Target, new(), CancellationToken.None);
        CollectionAssert.AreEqual(port.Archive, File.ReadAllBytes(Target));
    }
}
