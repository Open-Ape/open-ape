namespace OpenApe;

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        Application.SetColorMode(SystemColorMode.System);
        var places = Places.OfThisUser();
        using var link = WindowLink.Listen(places.Home);
        string? file = args.FirstOrDefault() is { Length: > 0 } path ? Path.GetFullPath(path) : null;
        if (link is null && WindowLink.SendAsync(places.Home, file).GetAwaiter().GetResult()) return;
        using var window = new MainWindow(Game.All, places, GitHub.OfThisUser(), file, PadLayout.SmallScreen());
        using var stop = new CancellationTokenSource();
        if (link is not null)
        {
            window.Shown += (_, _) => _ = WindowLink.ReceiveAsync(link, window.AnotherStart, stop.Token);
            window.FormClosed += (_, _) => stop.Cancel();
        }
        Application.Run(window);
        PortAnswers.WaitForEnd();
    }
}
