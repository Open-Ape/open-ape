namespace OpenApe.Tests;

[TestClass]
public sealed class WindowLinkTests
{
    readonly string home = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());

    [TestMethod]
    public async Task AnotherStartGoesToTheWindowForThisHome()
    {
        using var first = WindowLink.Listen(home);
        using var other = WindowLink.Listen(home + "-other");
        Assert.IsNotNull(first);
        Assert.IsNotNull(other);
        string same = home.ToUpperInvariant() + Path.DirectorySeparatorChar;
        using var duplicate = WindowLink.Listen(same);
        Assert.IsNull(duplicate);
        using var stop = new CancellationTokenSource();
        List<string?> requests = [];
        var listening = WindowLink.ReceiveAsync(first, requests.Add, stop.Token);
        try
        {
            Assert.IsTrue(await WindowLink.SendAsync(same, null));
            Assert.IsTrue(await WindowLink.SendAsync(home, "a mod 日本.zip"));
        }
        finally { stop.Cancel(); await listening; }
        CollectionAssert.AreEqual(new string?[] { null, "a mod 日本.zip" }, requests);
    }

    [TestMethod]
    public async Task AnEarlyTimeoutDoesNotFreezeTheOriginalWindowWhenItOpens()
    {
        using var first = WindowLink.Listen(home);
        Assert.IsNotNull(first);
        Assert.IsFalse(await WindowLink.SendAsync(home, null, 150));
        using var stop = new CancellationTokenSource();
        var received = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        Task? listening = null;
        var shown = Task.Run(() => { listening = WindowLink.ReceiveAsync(first, path => received.TrySetResult(path), stop.Token); });
        try
        {
            await shown.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.IsTrue(await WindowLink.SendAsync(home, "later.zip"));
            Assert.AreEqual("later.zip", await received.Task.WaitAsync(TimeSpan.FromSeconds(2)));
        }
        finally
        {
            stop.Cancel();
            await shown;
            await listening!;
        }
    }

    [TestMethod]
    public async Task AWindowThatDoesNotAnswerCannotBlockAnotherStart()
    {
        using var first = WindowLink.Listen(home);
        Assert.IsNotNull(first);
        Assert.IsFalse(await WindowLink.SendAsync(home, null, 150));
    }
}
