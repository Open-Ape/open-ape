using System.Drawing.Drawing2D;

namespace OpenApe;

static class PadLayout
{
    public static Rectangle? SmallScreen()
    {
        var screen = Screen.FromPoint(Cursor.Position).Bounds;
        static bool Enabled(string key) => Environment.GetEnvironmentVariable(key) is string value &&
            (value == "1" || value.Equals("true", StringComparison.OrdinalIgnoreCase));
        return SmallScreen(screen, Environment.GetEnvironmentVariable("SteamDeck") == "1",
            Enabled("SteamTenfoot") || Enabled("SteamGamepadUI"), () => PadDevices.Read().Length != 0);
    }

    internal static Rectangle? SmallScreen(Rectangle screen, bool deck, bool television, Func<bool> connected) =>
        deck || (screen.Height <= 800 || television) && connected() ? screen : null;

    public static IEnumerable<Control> Below(Control control)
    {
        foreach (Control child in control.Controls)
        {
            if (!child.Enabled || !child.Visible) continue;
            yield return child;
            if (child is NumericUpDown) continue;
            foreach (Control inside in Below(child)) yield return inside;
        }
    }

    public static IEnumerable<Control> Targets(Control root) => Below(root).Where(c =>
        c is ButtonBase or TextLink or ComboBox or NumericUpDown or TrackBar or TextBox or TabControl or ListBox && c.CanSelect);

    public static Rectangle Face(Control c) => c is ListBox { SelectedIndex: >= 0 } list
        ? list.RectangleToScreen(Rectangle.Inflate(list.GetItemRectangle(list.SelectedIndex), -list.LogicalToDeviceUnits(9), -list.LogicalToDeviceUnits(9)))
        : c is TabControl { SelectedIndex: >= 0 } tabs
        ? c.RectangleToScreen(tabs.GetTabRect(tabs.SelectedIndex))
        : c.Parent!.RectangleToScreen(c.Bounds);

    // Consider the *entire* page, so its fixed Back button comes after the last row, even when that row is below the fold.
    static Rectangle Position(Control c, ScrollableControl? view)
    {
        var box = Face(c);
        // Down from the tab strip should enter its first row, even when the only input is in the far column.
        if (c is TabControl) box = new Rectangle(c.PointToScreen(Point.Empty).X, box.Y, c.Width, box.Height);
        if (view is null) return box;
        if (view.Contains(c)) box.Offset(0, -view.AutoScrollPosition.Y);
        else if (box.Top >= view.PointToScreen(Point.Empty).Y + view.Height)
            box.Offset(0, view.DisplayRectangle.Height - view.ClientSize.Height);
        return box;
    }

    public static ScrollableControl? View(Control root) =>
        Below(root).OfType<ScrollableControl>().FirstOrDefault(p => p.AutoScroll && p.VerticalScroll.Visible)
        ?? (root is ScrollableControl { AutoScroll: true, VerticalScroll.Visible: true } scroller ? scroller : null);

    public static Control? Next(Control root, Control focus, string direction)
    {
        var view = View(root);
        var here = Position(focus, view);
        bool horizontal = direction is "left" or "right";
        int sign = direction is "left" or "up" ? -1 : 1;
        Control? best = null;
        double score = double.MaxValue;
        foreach (var target in Targets(root))
        {
            if (target == focus) continue;
            var there = Position(target, view);
            int dx = Math.Max(there.Left - here.Right, here.Left - there.Right);
            int dy = Math.Max(there.Top - here.Bottom, here.Top - there.Bottom);
            int forward = horizontal ? dx : dy, across = horizontal ? dy : dx;
            if (forward < 0 || sign * (horizontal ? there.Left - here.Left : there.Top - here.Top) <= 0) continue;
            // Choose the next row in the same column, or the nearest part of an irregular row.
            // The centers only break ties: a wide checkbox can have a compact button beside it.
            double offset = Math.Abs(horizontal ? there.Top + there.Bottom - here.Top - here.Bottom : there.Left + there.Right - here.Left - here.Right);
            double cost = forward + Math.Max(0, across) * 2.5 + offset * 0.025;
            if (cost >= score) continue;
            (best, score) = (target, cost);
        }
        return best;
    }

    public static void Scroll(Control root, int sign, bool page)
    {
        if (Below(root).OfType<TextBox>().FirstOrDefault(t => t.Multiline) is TextBox text)
        {
            int lines = page ? Math.Max(1, text.Height / text.Font.Height - 1) : 2;
            SendMessageW(text.Handle, 0xB6, 0, sign * lines); // EM_LINESCROLL
            return;
        }
        if (View(root) is not ScrollableControl view) return;
        int distance = page ? Math.Max(view.Font.Height, view.ClientSize.Height - view.Font.Height) : view.Font.Height * 2;
        view.AutoScrollPosition = new Point(0, Math.Max(0, -view.AutoScrollPosition.Y + sign * distance));
        var visible = view.RectangleToScreen(view.ClientRectangle);
        var targets = Targets(view).Where(c => visible.Contains(Face(c))).ToArray();
        if (targets.Any(c => c.ContainsFocus)) return;
        var next = targets.MinBy(c => sign > 0 ? Face(c).Top : -Face(c).Bottom);
        // A long paragraph with no buttons: leave the frame on a fixed control.
        next ??= Targets(root).FirstOrDefault(c => !view.Contains(c));
        next?.Focus();
    }

    [System.Runtime.InteropServices.DllImport("user32")]
    static extern nint SendMessageW(nint window, int message, nint w, nint l);
}

/// <summary>A hollow, mouse-transparent border, including around native controls that draw their own contents.</summary>
sealed class PadFrame : Control
{
    public PadFrame()
    {
        Visible = Enabled = TabStop = false;
        AccessibleRole = AccessibleRole.None;
    }

    public void Mark(Control focus)
    {
        var box = Parent!.RectangleToClient(PadLayout.Face(focus));
        int width = Math.Max(3, LogicalToDeviceUnits(3));
        int gap = Math.Clamp(LogicalToDeviceUnits(4), 4, 6);
        // The check itself and text sit inside the control. Count that internal space toward the gap above and below it.
        int inset = focus is CheckBox ? Math.Clamp((box.Height - focus.Font.Height) / 2 + 2, 0, gap) : 0;
        box.Inflate(width + gap, width + gap - inset);
        var color = Application.IsDarkModeEnabled ? Color.FromArgb(89, 217, 255) : Color.FromArgb(0, 85, 180);
        if (SystemInformation.HighContrast)
            color = focus is ListBox { SelectedIndex: >= 0 } ? SystemColors.HighlightText : SystemColors.Highlight;
        if (Visible && Bounds == box && BackColor == color) return;
        BackColor = color;
        Bounds = box;
        var border = new Region(ClientRectangle);
        border.Exclude(Rectangle.Inflate(ClientRectangle, -width, -width));
        Region = border;
        BringToFront();
        Visible = true;
    }
}

/// <summary>The letters and symbols on the last controller, drawn even on systems with no circled-letter font.</summary>
sealed class PadLegend : Control
{
    string model = "", extra = "";
    string selectButton = "", backButton = "";
    bool back, assigning;

    public PadLegend()
    {
        Dock = DockStyle.Bottom;
        Visible = TabStop = false;
        DoubleBuffered = true;
        AccessibleRole = AccessibleRole.StaticText;
    }

    public void Say(string device, string more, bool showBack, bool waiting)
    {
        if (model == device && extra == more && back == showBack && assigning == waiting) return;
        (model, extra, back, assigning) = (device, more, showBack, waiting);
        selectButton = KeyNames.OfButtons("cross", model);
        backButton = KeyNames.OfButtons("circle", model);
        AccessibleName = assigning ? extra : $"{selectButton} Select" + (back ? $", {backButton} Back" : "") + " " + extra;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        const TextFormatFlags centered = TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter;
        if (assigning)
        {
            TextRenderer.DrawText(g, extra, Font, ClientRectangle, ForeColor, centered);
            return;
        }
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int diameter = Font.Height + 4, gap = Font.Height;
        int yes = TextRenderer.MeasureText("Select", Font).Width, no = TextRenderer.MeasureText("Back", Font).Width;
        int basic = diameter + 6 + yes + (back ? diameter + 6 + no + gap : 0);
        int more = extra == "" ? 0 : TextRenderer.MeasureText(extra, Font).Width + gap;
        if (basic + more > Width) more = 0;
        int x = Math.Max(0, (Width - basic - more) / 2);
        using var ink = new SolidBrush(ForeColor);
        using var pen = new Pen(BackColor, 2);
        Button(selectButton, "Select", yes);
        if (back) Button(backButton, "Back", no);
        if (more != 0) TextRenderer.DrawText(g, extra, Font, new Rectangle(x, 0, more - gap, Height), ForeColor, centered);

        void Button(string symbol, string word, int width)
        {
            var box = new Rectangle(x, (Height - diameter) / 2, diameter, diameter);
            if (symbol is "Bottom face" or "Right face")
            {
                // No known lettering. Fill just the button to press in a group of four.
                using var outline = new Pen(ForeColor, Math.Max(1, diameter / 20f));
                float step = diameter / 3f, size = diameter / 4f;
                Dot(0, -1, false);
                Dot(-1, 0, false);
                Dot(0, 1, symbol == "Bottom face");
                Dot(1, 0, symbol == "Right face");
                void Dot(int dx, int dy, bool filled)
                {
                    var dot = new RectangleF(x + (diameter - size) / 2 + dx * step, (Height - size) / 2 + dy * step, size, size);
                    if (filled) g.FillEllipse(ink, dot);
                    g.DrawEllipse(outline, dot);
                }
            }
            else Badge(symbol, box);
            x += diameter + 6;
            TextRenderer.DrawText(g, word, Font, new Rectangle(x, 0, width, Height), ForeColor, centered);
            x += width + gap;
        }

        void Badge(string symbol, Rectangle box)
        {
            g.FillEllipse(ink, box);
            if (symbol is not ("Cross" or "Circle")) TextRenderer.DrawText(g, symbol, Font, box, BackColor, centered);
            else
            {
                box.Inflate(-diameter / 4, -diameter / 4);
                if (symbol == "Circle") g.DrawEllipse(pen, box);
                else
                {
                    g.DrawLine(pen, box.Left, box.Top, box.Right, box.Bottom);
                    g.DrawLine(pen, box.Left, box.Bottom, box.Right, box.Top);
                }
            }
        }
    }
}
