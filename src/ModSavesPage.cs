using System.Globalization;

namespace OpenApe;

sealed class ModSavesPage : ScrollingPage
{
    readonly Port port;
    readonly ModQuestion question;
    readonly TableLayoutPanel rows = Table(2);
    bool running => port.ModState.Running;
    bool working;

    public ModSavesPage(Port port, ModQuestion question) : base("Saves")
    {
        (this.port, this.question) = (port, question);
        rows.Dock = DockStyle.Top;
        rows.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        rows.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        view.Controls.Add(rows);
    }

    public override void Appear()
    {
        base.Appear();
        rows.SuspendLayout();
        try
        {
            while (rows.Controls.Count != 0) rows.Controls[0].Dispose();
            rows.RowCount = 0;
            Try(() =>
            {
                var saves = new ModSaves(port.PlayerSettings.Cards);
                if (saves.Normal == "") { Whole("Memory cards are switched off in your settings."); return; }
                Place("Normal saves", saves.Normal);
                Place("Saves with mods", saves.Apart);
                var copies = saves.Copies();
                if (copies.Length == 0)
                {
                    Title("Copies made before you played with mods");
                    Whole("There are none yet.");
                }
                else if (Message.Text == "" && (running || saves.HasNormal))
                    Message.Text = running ? "Close the game before putting saves back." : "Your current saves are copied before anything is put back.";
                foreach (var group in copies.GroupBy(copy => copy.FromPutBack).OrderBy(group => group.Key))
                {
                    Title(group.Key ? "Copies made before you put others back" : "Copies made before you played with mods");
                    foreach (var copy in group) CopyRow(copy, DateOf(copy, copies));
                }
            });
        }
        finally { rows.ResumeLayout(); }
    }

    // Two copies can come from the same minute.
    static string DateOf(SavesCopy copy, SavesCopy[] all)
    {
        const string minute = "d MMMM yyyy, HH:mm";
        string Text(SavesCopy one, string form) => one.Time.ToString(form, CultureInfo.InvariantCulture);
        return Text(copy, all.Count(other => Text(other, minute) == Text(copy, minute)) > 1 ? minute + ":ss" : minute);
    }

    void Whole(string text, bool isTitle = false)
    {
        var label = new Label { Text = text, AutoSize = true, Margin = isTitle ? new Padding(3, 12, 3, 2) : new Padding(3, 4, 3, 4) };
        if (isTitle) label.Font = MainWindow.Heading(Font.SizeInPoints / DefaultFont.SizeInPoints);
        label.Disposed += (_, _) => { if (isTitle) label.Font.Dispose(); };
        rows.Controls.Add(label, 0, rows.RowCount++);
        rows.SetColumnSpan(label, 2);
    }

    void Title(string name) => Whole(name, isTitle: true);

    void Place(string name, string path)
    {
        Title(name);
        if (!Directory.Exists(path)) { Whole("There are none yet."); return; }
        var place = new PathLabel { AccessibleName = name + " folder" };
        place.Show(path, false);
        var open = TextButton("Open");
        open.AccessibleName = $"Open {name.ToLowerInvariant()}";
        open.Click += (_, _) => { if (Directory.Exists(path)) TextLink.Open(this, path); };
        rows.Controls.Add(place, 0, rows.RowCount);
        rows.Controls.Add(open, 1, rows.RowCount++);
    }

    void CopyRow(SavesCopy copy, string date)
    {
        var put = TextButton("Put back");
        put.AccessibleName = $"Put back the saves from {date}";
        put.Margin = new Padding(3, 6, 3, 6);
        put.Enabled = !running && !working;
        put.Click += async (_, _) => await Restore(copy, date);
        // The button stands right behind the date, and not at the other end of a wide window.
        var row = new FlowLayoutPanel { AutoSize = true, Margin = Padding.Empty, AccessibleName = $"Copy from {date}" };
        row.Controls.AddRange(new Label { Text = date, AutoSize = true, Anchor = AnchorStyles.Left }, put);
        rows.Controls.Add(row, 0, rows.RowCount++);
        rows.SetColumnSpan(row, 2);
    }

    async Task Restore(SavesCopy copy, string date)
    {
        if (working || running) return;
        bool hasSaves = false;
        Try(() => hasSaves = new ModSaves(port.PlayerSettings.Cards).HasNormal);
        if (await question.Ask(Go, "Put these saves back?", (hasSaves ? "Your normal saves will be copied first. " : "")
            + $"Then the game will have the saves from {date} again.", ["&Put back"]) is null) return;
        working = true;
        rows.Enabled = false;
        Message.Text = "Putting your saves back…";
        string said = "Your saves are back.";
        try
        {
            await port.WithSavesAsync("Close the game before putting saves back.", saves =>
            {
                if (saves.PutBack(copy.Folder)) said += " The previous ones are in the list of copies.";
            });
        }
        catch (Trouble e) { said = $"{e.Message} {e.Advice}"; }
        working = false;
        if (IsDisposed) return;
        rows.Enabled = true;
        Appear();
        SayAtTheEnd(said);
    }
}
