namespace OpenApe;

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        Application.SetColorMode(SystemColorMode.System);
        Application.Run(new MainWindow(Game.All, Settings.OfThisUser(), args.FirstOrDefault()));
    }
}
