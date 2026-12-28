using System.ComponentModel;
using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Windows.Forms.Automation;

namespace OpenApe;

/// <summary>Spacing assigned after WinForms has scaled the window.</summary>
static class ControlSpacing
{
    public static Padding Spacing(this Control owner, int left, int top, int right, int bottom) =>
        new(owner.LogicalToDeviceUnits(left), owner.LogicalToDeviceUnits(top), owner.LogicalToDeviceUnits(right), owner.LogicalToDeviceUnits(bottom));
}

/// <summary>A panel with round corners.</summary>
class Card : TableLayoutPanel
{
    public Card()
    {
        BackColor = SystemColors.Window;
        ForeColor = SystemColors.WindowText;
        DoubleBuffered = true;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(15, 16, 20, 16);
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        var edge = new Rectangle(0, 0, Width - 1, Height - 1);
        var corner = LogicalToDeviceUnits(new Size(16, 16));
        using var fill = new SolidBrush(BackColor);
        using var line = new Pen(SystemInformation.HighContrast ? ForeColor : SystemColors.ControlLight);
        e.Graphics.Clear(Parent!.BackColor);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        e.Graphics.FillRoundedRectangle(fill, edge, corner);
        e.Graphics.DrawRoundedRectangle(line, edge, corner);
        e.Graphics.SmoothingMode = SmoothingMode.None;
    }

    public static Button TextButton(string text = "") => new()
    {
        Text = text, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(8, 3, 8, 3), Margin = new Padding(5, 0, 3, 0), Anchor = AnchorStyles.Left,
    };

    // A changed text is read out only if the object for screen readers exists by then, so it is made at once.
    public static Label LiveLabel()
    {
        var label = new Label { AutoSize = true, UseMnemonic = false, LiveSetting = AutomationLiveSetting.Polite };
        _ = label.AccessibilityObject;
        return label;
    }
}

/// <summary>A sentence, and beside it a button for what can be done about it. It keeps its place when there is nothing to say.</summary>
sealed class Line : TableLayoutPanel
{
    readonly Label sentence = Card.LiveLabel();
    readonly Button button = Card.TextButton();
    Action? action;

    public Line(string name)
    {
        AccessibleName = name;  // a panel without one is called after the label before it
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Dock = DockStyle.Fill;
        Margin = Padding.Empty;
        MinimumSize = new Size(0, 40);
        ColumnCount = 2;
        ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        sentence.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        sentence.Margin = new Padding(2, 0, 0, 0);
        button.Anchor = AnchorStyles.Right;
        button.Margin = new Padding(8, 0, 0, 0);
        button.Visible = false;
        button.Click += (_, _) => action?.Invoke();
        Controls.Add(sentence, 0, 0);
        Controls.Add(button, 1, 0);
    }

    public Button Button => button;

    public void Say(string text, string? what = null, Action? then = null)
    {
        action = then;
        if (sentence.Text != text) sentence.Text = text;
        if (what is not null && button.Text != what) button.Text = what;
        button.Visible = what is not null;
    }
}

/// <summary>A link. The framework gives it no access key, and in dark mode a blue that is hard to read.</summary>
sealed class TextLink : LinkLabel
{
    public TextLink(string text, Action go) : this(text, _ => go()) { }

    TextLink(string text, Action<TextLink> go)
    {
        Text = text;
        AutoSize = true;
        Margin = new Padding(0, 0, 14, 0);
        LinkColor = ActiveLinkColor = Application.IsDarkModeEnabled ? Color.LightSkyBlue : SystemColors.HotTrack;
        LinkClicked += (_, _) => go(this);
    }

    public static TextLink ToPage(string text, string page) => new(text, link => Open(link, page));

    public static void Open(Control owner, string what, bool reveal = false)
    {
        if (owner.FindForm() is MainWindow window) window.OpenOutside(what, reveal);
    }

    /// <summary>Opens a web page or a folder with the program that Windows has for it.</summary>
    internal static void Start(string what, bool reveal)
    {
        if (reveal) { Reveal(what); return; }
        try { Process.Start(new ProcessStartInfo(what) { UseShellExecute = true })?.Dispose(); }
        catch (Win32Exception) { }  // no browser: Windows has already said so
    }

    /// <summary>Shows a folder in the one that it lies in.</summary>
    static void Reveal(string folder)
    {
        string explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        try { Process.Start(explorer, $"/select,\"{folder}\"").Dispose(); }
        catch (Win32Exception) { }
    }

    protected override bool ProcessMnemonic(char key)
    {
        if (!UseMnemonic || !CanSelect || !IsMnemonic(key, Text)) return false;
        OnLinkClicked(new LinkLabelLinkClickedEventArgs(Links[0]));
        return true;
    }
}

/// <summary>One line of a path or name, cut off where its place ends. By itself such a label would show a second tool tip.</summary>
sealed class PathLabel : Label
{
    readonly ToolTip whole = new();

    public PathLabel()
    {
        AutoSize = true;
        UseMnemonic = false;
        Anchor = AnchorStyles.Left | AnchorStyles.Right;
    }

    /// <summary>Shows a path in the middle of which something may be left out, or only the name of a file.</summary>
    public void Show(string? path, bool onlyName)
    {
        Text = onlyName ? Path.GetFileName(path) : path;
        AccessibleDescription = path;
        whole.SetToolTip(this, path);
    }

    public override Size GetPreferredSize(Size proposed) => new(0, base.GetPreferredSize(Size.Empty).Height);

    protected override void OnMouseEnter(EventArgs e) { }

    protected override void OnPaint(PaintEventArgs e) => TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, ForeColor,
        TextFormatFlags.PathEllipsis | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter);
}
