namespace OpenApe;

/// <summary>A page with more text than may fit between its heading and Back, especially at large text sizes.</summary>
abstract class ScrollingPage : Page
{
    protected readonly Panel view = new() { AutoScroll = true, Margin = Padding.Empty };

    protected ScrollingPage(string title) : base(title)
    {
        HeadingLabel.Anchor = AnchorStyles.Left | AnchorStyles.Right;  // the name of a mod can need two lines
        Fill(view);
    }

    public override void SelectFirst()
    {
        view.AutoScrollPosition = Point.Empty;
        base.SelectFirst();
        if (view.AutoScrollPosition.Y == 0) return;
        // The first available button is below the text. Let the player read it from the top.
        back.Focus();
        view.AutoScrollPosition = Point.Empty;
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData is not (Keys.PageUp or Keys.PageDown) || !view.VerticalScroll.Visible)
            return base.ProcessCmdKey(ref msg, keyData);
        int step = Math.Max(Font.Height, view.ClientSize.Height - Font.Height);
        int y = -view.AutoScrollPosition.Y + (keyData == Keys.PageUp ? -step : step);
        view.AutoScrollPosition = new Point(0, Math.Max(0, y));
        return true;
    }
}
