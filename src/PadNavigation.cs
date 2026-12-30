namespace OpenApe;

/// <summary>Previewing an item must not invoke the page's SelectedIndexChanged handler, which saves immediately.</summary>
sealed class PadChoice : ComboBox
{
    protected override void OnSelectedIndexChanged(EventArgs e)
    {
        if (!PadInput.Previewing(this)) base.OnSelectedIndexChanged(e);
    }
}

/// <summary>Commands are sent only to this window's controls. No emulated keyboard or mouse events.</summary>
sealed class PadNavigation : IMessageFilter, IDisposable
{
    readonly MainWindow window;
    readonly GameCard[] cards;
    string model = "";
    public Control? Opened { get; private set; }
    int original;
    Point mouse;
    Control? last;
    bool waiting, canPlay;

    public PadNavigation(MainWindow window, GameCard[] cards)
    {
        (this.window, this.cards) = (window, cards);
        Application.AddMessageFilter(this);
    }

    public bool InUse => model.Length > 0;
    GameCard Game => cards.FirstOrDefault(c => c.ContainsFocus) ?? cards[0];
    Control Root => (Control?)window.Current ?? window;
    Control? Focus => window.ActiveControl is Control c && c.CanSelect ? c : null;

    // A list can change its selection (or replace the items at the same index) without losing focus.
    public readonly record struct Target(Control Page, Control? Control, Control? Editor, object? Selection);
    public Target CurrentTarget => new(Root, Focus, Opened, Focus switch
    {
        ListBox list => (list.SelectedIndex, list.SelectedItem),
        ComboBox box => (box.SelectedIndex, box.SelectedItem, box.DroppedDown),
        TabControl tabs => tabs.SelectedTab,
        TrackBar slider => slider.Value,
        _ => null,
    });

    public void Pause()
    {
        Finish();
        if (!window.IsDisposed) window.Frame.Visible = false;
    }

    public void ChangedPage()
    {
        Finish();
        last = null;
        if (InUse) Refresh();
    }

    public bool PreFilterMessage(ref Message m)
    {
        // WM_MOUSEMOVE can arrive on its own when a new page comes under a stationary pointer.
        if (InUse && !window.IsDisposed && (m.Msg is 0x201 or 0x204 or 0x207 or 0x20A || m.Msg == 0x200 && Cursor.Position != mouse))
        {
            model = "";
            foreach (var card in cards) card.MenuHintFor(model);
            Pause();
            window.Hints(false);
        }
        return false;
    }

    public void Dispose() => Application.RemoveMessageFilter(this);

    public void Refresh()
    {
        if (!InUse || window.IsDisposed) return;
        if (Opened is not null && (Opened != Focus || Opened is ComboBox { DroppedDown: false })) Finish();
        var focus = Focus;
        if (focus is null)
        {
            focus = PadLayout.Targets(Root).FirstOrDefault();
            focus?.Focus();
        }
        if (focus is null) { window.Frame.Visible = false; return; }
        bool assigning = focus is KeyButton { Waiting: true };
        bool ready = window.Current is null && Game.CanPlay;
        if (last != focus || waiting != assigning || canPlay != ready)
        {
            (last, waiting, canPlay) = (focus, assigning, ready);
            var view = PadLayout.View(Root);
            if (view is not null && view.Contains(focus)) view.ScrollControlIntoView(focus);
            window.Legend.Say(model, Hint(focus, view is not null), window.Current is not null, assigning);
        }
        window.Frame.Mark(focus);
    }

    string Hint(Control focus, bool scrolls)
    {
        string On(string name) => KeyNames.OfButtons(name, model);
        if (window.Current is null) return canPlay ? $"{On("start")}  Play" : "";
        if (focus is KeyButton { Waiting: true } key)
            return key.IsForController ? "Press the button to assign" : $"Press a key or {On("circle")} to cancel";
        if (focus is KeyButton { CanClear: true, Keys.Length: > 0 }) return "Left twice  Clear";
        if (PadLayout.Below(Root).OfType<TabControl>().Any()) return $"{On("l1")} / {On("r1")}  Tabs";
        if (scrolls || focus is TextBox { Multiline: true } or ListBox) return $"{On("l1")} / {On("r1")}  Page";
        return "";
    }

    public void Press(PadPress press)
    {
        if (model != press.Model)
        {
            model = press.Model;
            last = null;
            mouse = Cursor.Position;
            window.Hints(true);
            foreach (var card in cards) card.MenuHintFor(model);
        }
        Refresh();
        if (Focus is not Control focus) return;
        string action = press.Button;
        int step = action is "up" or "left" or "scrollUp" or "l1" ? -1 : 1;
        if (window.Current?.Captures(press) == true)
        {
            Refresh();
            return;
        }
        if (focus is KeyButton { Waiting: true } key)
        {
            if (action == "circle") key.Stop();
            return;
        }
        if (Opened is Control edit)
        {
            if (action is "cross" or "circle") { Finish(action == "cross"); return; }
            if (action is "up" or "down" or "right" or "left")
            {
                if (edit is ComboBox list && list.Items.Count > 0)
                    list.SelectedIndex = Math.Clamp(list.SelectedIndex + step, 0, list.Items.Count - 1);
                if (edit is TrackBar bar)
                    bar.Value = Math.Clamp(bar.Value + (action is "up" or "right" ? 1 : -1) * Math.Max(1, (bar.Maximum - bar.Minimum) / 20), bar.Minimum, bar.Maximum);
                return;
            }
            if (action is not ("l1" or "r1")) return;
            Finish();
        }
        switch (action)
        {
            case "circle":
                if (window.Current is not null) window.Back();
                break;
            case "start" when window.Current is null:
                Game.PlayFromPad();
                break;
            case "cross":
                Select(focus);
                break;
            case "l1" or "r1" when PadLayout.Below(Root).OfType<TabControl>().FirstOrDefault() is TabControl tabs:
                Tab(tabs, step);
                break;
            case "up" or "down" or "scrollUp" or "scrollDown" or "l1" or "r1" when focus is ListBox { Items.Count: > 0 } choices:
                int count = action is "l1" or "r1" ? Math.Max(1, choices.Height / choices.ItemHeight - 1) : 1;
                int index = Math.Clamp(choices.SelectedIndex + count * step, 0, choices.Items.Count - 1);
                if (index == choices.SelectedIndex && action == "down") PadLayout.Next(Root, focus, "down")?.Focus();
                else choices.SelectedIndex = index;
                break;
            case "scrollUp" or "scrollDown" or "l1" or "r1":
                PadLayout.Scroll(Root, step, action is "l1" or "r1");
                break;
            case "left" or "right" when focus is TabControl tabs:
                Tab(tabs, step);
                break;
            case "left" or "right" when focus is NumericUpDown number:
                if (step < 0) number.DownButton(); else number.UpButton();
                break;
            case "left" or "right" when focus is TrackBar bar && window.Current?.ConfirmsSliders != true:
                bar.Value = Math.Clamp(bar.Value + step * bar.SmallChange, bar.Minimum, bar.Maximum);
                break;
            case "left" or "right" or "up" or "down":
                PadLayout.Next(Root, focus, action)?.Focus();
                break;
        }
        Refresh();
    }

    void Select(Control focus)
    {
        switch (focus)
        {
            case IButtonControl button: button.PerformClick(); break;
            case CheckBox tick: tick.AccessibilityObject.DoDefaultAction(); break;
            case PadChoice { Items.Count: > 0 }:
            case TrackBar when window.Current?.ConfirmsSliders == true:
                Opened = focus;
                original = Value(focus);
                focus.Leave += Left;
                if (focus is ComboBox list) list.DroppedDown = true;
                window.Current?.EditHint(model);
                break;
            case TabControl tabs:
                PadLayout.Targets(tabs).FirstOrDefault()?.Focus();
                break;
        }
    }

    static void Tab(TabControl tabs, int step)
    {
        tabs.Focus();
        tabs.SelectedIndex = (tabs.SelectedIndex + step + tabs.TabCount) % tabs.TabCount;
    }

    static int Value(Control control) => control is ComboBox list ? list.SelectedIndex : ((TrackBar)control).Value;

    void Left(object? sender, EventArgs e) => Finish();

    public void Finish(bool take = false)
    {
        if (Opened is not Control edit) return;
        edit.Leave -= Left;
        int chosen = Value(edit);
        if (!edit.IsDisposed)
        {
            if (edit is ComboBox list) list.DroppedDown = false;
            Put(original);
        }
        Opened = null;
        window.Current?.EditHint(null);
        if (!take || chosen == original || edit.IsDisposed) return;
        Put(chosen); // only this change is saved
        window.Current?.AcceptEdit();

        void Put(int value)
        {
            if (edit is ComboBox box) { if (value < box.Items.Count) box.SelectedIndex = value; }
            else ((TrackBar)edit).Value = value;
        }
    }
}
