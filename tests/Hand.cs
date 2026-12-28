using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;

namespace OpenApe.Tests;

/// <summary>What a player can do with the window, and what there is to see.</summary>
sealed class Hand(Form window)
{
    public Form Window => window;

    public void Capture(string variable, string name)
    {
        if (Environment.GetEnvironmentVariable(variable) is not string folder) return;
        Directory.CreateDirectory(folder);
        using var picture = new Bitmap(window.Width, window.Height);
        window.DrawToBitmap(picture, new Rectangle(Point.Empty, picture.Size));
        picture.Save(Path.Combine(folder, name + ".png"), System.Drawing.Imaging.ImageFormat.Png);
    }

    public GameCard Card => Below(window).OfType<GameCard>().First();

    public Control? Focused { get { Control? now = window; while (now is ContainerControl { ActiveControl: Control inner }) now = inner; return now == window ? null : now; } }

    static IEnumerable<Control> Below(Control control) => control.Controls.Cast<Control>().SelectMany(c => Below(c).Prepend(c));

    public IEnumerable<T> All<T>() where T : Control => Below(window).OfType<T>().Where(c => c.Visible);

    static string Plain(string text) => text.Replace("&", "");

    IEnumerable<string> Texts => All<Control>().Select(c => Plain(c.Text)).Where(t => t != "");

    /// <summary>Waits until all of these texts are there at the same time.</summary>
    public async Task Sees(params string[] texts)
    {
        for (var time = Stopwatch.StartNew(); time.Elapsed < TimeSpan.FromSeconds(20); await Task.Delay(20))
            if (texts.All(Texts.Contains)) return;
        Assert.Fail($"\"{string.Join("\" and \"", texts)}\" does not appear. There is: {string.Join(" | ", Texts)}");
    }

    public void DoesNotSee(string text) => Assert.IsFalse(Texts.Any(t => t.Contains(text)));

    public Button Button(string text) => All<Button>().SingleOrDefault(b => Plain(b.Text) == text) ?? throw new AssertFailedException($"There is no button \"{text}\": {string.Join(" | ", Texts)}");

    public void Press(string text)
    {
        var button = Button(text);
        Assert.IsTrue(button.Enabled, text);
        button.Focus();
        button.PerformClick();
    }

    public void Follow(string text)
    {
        var link = All<TextLink>().Single(l => Plain(l.Text) == text);
        Assert.IsTrue((bool)Call(link, "ProcessMnemonic", link.Text[link.Text.IndexOf('&') + 1])!);  // as Alt with the letter does it
    }

    public void Tick(string text)
    {
        var box = All<CheckBox>().Single(b => Plain(b.Text) == text);
        box.Checked = !box.Checked;
    }

    public void Choose(string name, string text)
    {
        var box = All<ComboBox>().Single(b => b.AccessibleName == name);
        box.SelectedIndex = box.Items.Cast<object>().ToList().FindIndex(i => i.ToString() == text);
    }

    public string? Chosen(string name) => All<ComboBox>().Single(b => b.AccessibleName == name).SelectedItem?.ToString();

    public void Slide(string name, int value) => All<TrackBar>().Single(b => b.AccessibleName == name).Value = value;

    /// <summary>A key goes to the control with the focus, through everything that may want it before.</summary>
    public void Type(Keys key)
    {
        var target = Focused!;
        var message = Message.Create(target.Handle, 0x100, (nint)key, 1);
        if (target.PreProcessMessage(ref message)) return;
        SendMessageW(target.Handle, 0x100, (nint)key, 1);
        SendMessageW(target.Handle, 0x101, (nint)key, unchecked((nint)0xC0000001));
    }

    /// <summary>One notch towards the player, with the pointer over this control.</summary>
    public static void TurnWheel(Control under) => SendMessageW(under.Handle, 0x20A, -120 << 16, 0);

    public static void Click(Control on, int x, int y)
    {
        nint at = (y << 16) | x;
        SendMessageW(on.Handle, 0x201, 1, at);
        SendMessageW(on.Handle, 0x202, 0, at);
    }

    public void Drop(params string[] files) =>
        Call(window, "OnDragDrop", new DragEventArgs(new DataObject(DataFormats.FileDrop, files), 0, 0, 0, DragDropEffects.Copy, DragDropEffects.Copy));

    static object? Call(Control control, string method, object argument) =>
        typeof(Control).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(control, [argument]);

    [DllImport("user32")]
    static extern nint SendMessageW(nint window, int message, nint w, nint l);
}
