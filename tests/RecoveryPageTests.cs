using System.Security.AccessControl;
using System.Security.Principal;

namespace OpenApe.Tests;

public sealed partial class ModPageTests
{

    [TestMethod]
    public void AListThatWasBusyForAMomentIsNoReasonToStartWithoutTheQuestion()
    {
        Install(Answer(apart: true));                              // a mod that keeps its saves apart is on
        Enable();
        Directory.CreateDirectory(Path.Combine(Player, "cards"));
        File.WriteAllText(Path.Combine(Player, "cards", "save"), "mine");
        using var busy = File.Open(ListFile, FileMode.Open, FileAccess.Read, FileShare.None);   // for three seconds: a sync or a scan program at the start of the PC
        InWindow(async hand =>
        {
            await Until(() => hand.All<Button>().Any(b => b.Text == "&Play" && b.Enabled));
            await hand.Card.Mods.Pending;
            await Task.Delay(1500);
            await hand.Card.Mods.Pending;
            busy.Dispose();
            hand.Press("Play");
            await Until(() => File.Exists(Path.Combine(Player, "started.txt")) || hand.All<Button>().Any(b => b.Text.Contains("copy them") || b.Text == "&Try again"));
            if (hand.All<Button>().Any(b => b.Text == "&Try again"))
            {
                hand.Press("Try again");
                await Until(() => File.Exists(Path.Combine(Player, "started.txt")) || hand.All<Button>().Any(b => b.Text.Contains("copy them")));
            }
            bool started = File.Exists(Path.Combine(Player, "started.txt"));
            if (started) End(0);
            Assert.IsFalse(started);
        });
    }

    // Two windows of one player: he looks for another place for his saves in one of them, and the other one was open already.
    [TestMethod]
    public void TheChosenFolderStaysChosenWhenAnotherWindowWasOpen()
    {
        Install();
        Directory.CreateDirectory(Path.Combine(Player, "cards", "card1"));
        File.WriteAllText(Path.Combine(Player, "cards", "card1", "save"), "hours of work");
        string next = Path.Combine(home, "On another drive");
        InWindow(async hand =>
        {
            await Until(() => hand.All<Button>().Any(b => b.Text == "&Play" && b.Enabled));
            var other = new Settings(Places.Settings);             // the first window has read the file at its start
            var port = new Port(TinyDisc.Game, Github, Places, other);
            await port.TakeFolderAsync(next);
            hand.Drop(Disc);                                         // in the window that was open: the same disc once more
            await Task.Delay(800);
            await Until(() => hand.All<Button>().Any(b => b.Text == "&Play" && b.Enabled));
            string? now = new Settings(Places.Settings).FolderFor(TinyDisc.Game);
            Assert.AreEqual(next, now);
        });
    }

    [TestMethod]
    public void AnUpdateDuringTheFirstGameWithAVersionLeavesThatGameItsFiles()
    {
        Install(version: "0.3.0", support: false);                 // as 0.1.2 and 0.1.3 are: without mods
        Install(version: "0.4.0", support: false);                 // the one before is still kept: this one has not run yet
        server.Publish(Release("0.5.0", Empty));
        string running = Path.Combine(Places.PortOf(TinyDisc.Game), "0.4.0");
        InWindow(async hand =>
        {
            await Until(() => hand.All<Button>().Any(b => b.Text == "&Play" && b.Enabled));
            hand.Press("Play");
            await Started();
            await hand.Sees("The game is running. It goes on when you close this window.", "Get it (1 MB)");
            int before = Directory.GetFiles(running, "*", SearchOption.AllDirectories).Length;
            hand.Press("Get it (1 MB)");
            await Until(() => Directory.Exists(Path.Combine(Places.PortOf(TinyDisc.Game), "0.5.0")));
            await hand.Card.Working;
            var left = Directory.GetFiles(running, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(running, f)).ToArray();
            End(0);
            await hand.Sees("Ready to play.");
            Assert.HasCount(before, left);
        });
    }

    [TestMethod]
    public void AProblemWhileTidyingUpAfterAnUpdateDoesNotStopTheCard()
    {
        Install(version: "0.3.0");
        server.Publish(Release("0.5.0", Empty));
        var closed = Directory.CreateDirectory(Path.Combine(Places.PortOf(TinyDisc.Game), "0.2.0", "closed"));
        var rule = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.ListDirectory, AccessControlType.Deny);
        var rules = closed.GetAccessControl();
        rules.AddAccessRule(rule);
        closed.SetAccessControl(rules);
        var thrown = new List<Exception>();
        ThreadExceptionEventHandler note = (_, e) => thrown.Add(e.Exception);
        try
        {
            InWindow(async hand =>
            {
                Application.ThreadException += note;
                await hand.Sees("Get it (1 MB)");
                hand.Press("Get it (1 MB)");
                await Until(() => thrown.Count > 0 || hand.All<Button>().Any(b => b.Text == "&Play" && b.Enabled) && Directory.Exists(Path.Combine(Places.PortOf(TinyDisc.Game), "0.5.0")));
                await Task.Delay(1000);
                Assert.IsEmpty(thrown);
            });
        }
        finally
        {
            Application.ThreadException -= note;
            rules.RemoveAccessRule(rule);
            closed.SetAccessControl(rules);
        }
    }
}
