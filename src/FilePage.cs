namespace OpenApe;

/// <summary>Stays in the launcher, so a controller can choose the very first disc before there is a port.</summary>
sealed class FilePage : Page
{
    readonly ListBox entries = new()
    {
        AccessibleName = "Files and folders", IntegralHeight = false, DrawMode = DrawMode.OwnerDrawFixed,
        BorderStyle = BorderStyle.None, BackColor = SystemColors.Window, ForeColor = SystemColors.WindowText,
    };
    readonly Stack<(string Folder, int Index)> trail = [];
    readonly FileSearch search;
    TaskCompletionSource<string?>? pending;
    CancellationTokenSource? reading;
    FileKind kind;
    string? chosen, initial;
    const string Suggestions = "", Places = "*";

    public FilePage(FileSearch search) : base("Choose a file")
    {
        this.search = search;
        Fill(entries);
        entries.DrawItem += Draw;
        entries.DoubleClick += (_, _) => Choose();
        entries.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter) return;
            e.SuppressKeyPress = true;
            Choose();
        };
        back.Text = "&Back";
    }

    // The same dialog descriptions and existing handlers serve both paths. Windows retains mouse multiselect.
    public static async Task<bool> Open(Control owner, OpenFileDialog dialog, FileKind kind)
    {
        if (owner.FindForm() is not MainWindow { Pads.InUse: true } window) return dialog.ShowDialog(owner) == DialogResult.OK;
        if (await window.Choose(kind, title: dialog.Title) is not string path) return false;
        dialog.FileName = path;
        return true;
    }

    public static async Task<string?> Folder(Control owner, FolderBrowserDialog dialog)
    {
        if (owner.FindForm() is MainWindow { Pads.InUse: true } window) return await window.Choose(FileKind.Folder, dialog.InitialDirectory, dialog.Description);
        return dialog.ShowDialog(owner) == DialogResult.OK ? dialog.SelectedPath : null;
    }

    public Task<string?> Ask(FileKind what, string? start, Action<Page> show, string? title = null)
    {
        if (pending is not null) return Task.FromResult<string?>(null);
        (kind, initial, chosen) = (what, start, null);
        HeadingLabel.Text = AccessibleName = !string.IsNullOrEmpty(title) ? title
            : kind == FileKind.Folder ? "Choose a folder" : "Choose a file";
        var answer = pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        trail.Clear();
        show(this);
        return answer.Task;
    }

    public override void Appear()
    {
        entries.ItemHeight = Font.Height * 2 + LogicalToDeviceUnits(24);
        LoadFolder(kind == FileKind.Folder ? Places : Suggestions);
    }

    public override void Disappear()
    {
        reading?.Cancel();
        pending?.TrySetResult(chosen);
        pending = null;
    }

    public bool Up()
    {
        if (chosen is not null || !trail.TryPop(out var step)) return false;
        LoadFolder(step.Folder, step.Index);
        return true;
    }

    string folder = Suggestions;

    async void LoadFolder(string path, int index = 0)
    {
        reading?.Cancel();
        using var request = reading = new CancellationTokenSource();
        var stop = request.Token;
        folder = path;
        entries.Items.Clear();
        Message.Text = path == Suggestions ? "Looking for files…" : "Opening the folder…";
        try
        {
            var (what, start) = (kind, initial);
            var result = path == Suggestions ? await search.Suggest(what, start, stop)
                : await Task.Run(() => path == Places ? search.Roots(start, manual: true).ToArray() : search.Inside(path, what, stop), stop)
                    .WaitAsync(TimeSpan.FromSeconds(12), stop);
            if (stop.IsCancellationRequested) return;
            entries.BeginUpdate();
            try
            {
                if (kind == FileKind.Folder && path != Places)
                    entries.Items.Add(new FileEntry("Use this folder", path, path));
                entries.Items.AddRange(result);
                if (path == Suggestions) Browse();
                Message.Text = path switch
                {
                    Suggestions when result.Length == 0 => kind == FileKind.Zip ? "No zip files found nearby." : "No disc images found nearby.",
                    Suggestions => kind == FileKind.Zip ? "Zip files found nearby" : "Disc images found nearby",
                    Places => "Choose a drive or folder.",
                    _ => entries.Items.Count == 0 ? "No matching files here. Go back to try another folder." : path,
                };
                if (entries.Items.Count > 0) entries.SelectedIndex = Math.Clamp(index, 0, entries.Items.Count - 1);
            }
            finally { entries.EndUpdate(); }
            entries.Refresh();
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or TimeoutException or ArgumentException)
        {
            if (stop.IsCancellationRequested) return;
            request.Cancel();
            if (path == Suggestions) { Browse(); entries.SelectedIndex = 0; }
            Message.Text = "This location isn't available. Try another folder.";
        }
        finally { if (reading == request) reading = null; }

        void Browse() => entries.Items.Add(new FileEntry("Look through the folders", "Drives, memory cards and other locations", Places, true));
    }

    public override bool Captures(PadPress press)
    {
        if (press.Action != "cross" || !entries.Focused) return false;
        Choose();
        return true;
    }

    void Choose()
    {
        if (entries.SelectedItem is not FileEntry entry || pending is null) return;
        if (entry.Enter)
        {
            trail.Push((folder, entries.SelectedIndex));
            LoadFolder(entry.Path);
            return;
        }
        chosen = entry.Path;
        search.Remember(kind == FileKind.Folder ? chosen : Path.GetDirectoryName(chosen));
        Back();
    }

    void Draw(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= entries.Items.Count) return;
        var item = (FileEntry)entries.Items[e.Index];
        bool selected = e.State.HasFlag(DrawItemState.Selected);
        Color ink = selected ? SystemColors.HighlightText : entries.ForeColor;
        if (selected && !SystemInformation.HighContrast)
        {
            using var fill = new SolidBrush(Application.IsDarkModeEnabled ? Color.FromArgb(36, 65, 88) : Color.FromArgb(219, 236, 255));
            e.Graphics.FillRectangle(fill, e.Bounds);
            ink = entries.ForeColor;
        }
        else e.DrawBackground();
        var line = Rectangle.Inflate(e.Bounds, -LogicalToDeviceUnits(12), -LogicalToDeviceUnits(5));
        line.Height /= 2;
        const TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
        TextRenderer.DrawText(e.Graphics, item.Name, entries.Font, line, ink, flags | TextFormatFlags.EndEllipsis);
        line.Y += line.Height;
        TextRenderer.DrawText(e.Graphics, item.Detail, entries.Font, line, ink, flags | TextFormatFlags.PathEllipsis);
        if (FindForm() is not MainWindow { Pads.InUse: true }) e.DrawFocusRectangle();
    }
}
