namespace OpenApe;

/// <summary>The list and the actions available for each mod.</summary>
sealed class ModsPage : ScrollingPage
{
    readonly Game game;
    readonly Port port;
    readonly Line off = new("Mods") { Visible = false };
    readonly Line note = new("Your list of mods") { Visible = false };
    readonly Label hint = new() { AutoSize = true, Text = "Tick a mod to play with it.", Margin = new Padding(2, 0, 0, 0) };
    readonly Label empty = LiveLabel();
    readonly ModRows rows = new();
    readonly Button add = TextButton("&Add a mod…"), saves = TextButton("Sa&ves…");
    readonly Queue<string> files = [];
    Task additions = Task.CompletedTask;
    CancellationTokenSource? adding;
    string? select;
    ModSnapshot? displayed;
    bool wasRunning;
    public Mods Model => port.ModState;
    ModSnapshot? Data => Model.Data;

    public ModQuestion Question { get; } = new();
    public ModSettingsPage Options { get; }
    public ModSavesPage Copies { get; }

    public ModsPage(Game game, Port port) : base($"Mods for {game.Name}")
    {
        (this.game, this.port) = (game, port);
        Options = new(game, port);
        Model.Changed += UpdatePage;
        Copies = new(port, Question);
        var table = Table(1);
        table.Dock = DockStyle.Top;
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        empty.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        table.Controls.AddRange(off, note, hint, rows, empty);
        view.Controls.Add(table);
        HeadingLabel.Margin = Padding.Empty;

        var actions = new FlowLayoutPanel { AutoSize = true, Anchor = AnchorStyles.Right, Margin = Padding.Empty, AccessibleName = "Mod choices", TabIndex = 1 };
        actions.Controls.AddRange(add, saves);
        back.TabIndex = 2;
        Controls.Remove(Message);
        Controls.Add(actions, 1, 2);
        Controls.Add(Message, 0, 3);
        SetColumnSpan(Message, 2);
        Message.Visible = false;
        Message.TextChanged += (_, _) => Message.Visible = Message.Text != "";

        off.Say("Mods are switched off for now.", "Switch them &on", () =>
        {
            Try(() => port.PlayerSettings.Set("mods", "on", "yes"));
            Model.RefreshAnswer();
        });
        rows.Ticked += async row => await Tick(row);
        rows.MoveBy += MoveChoice;
        rows.Opened += ShowSettings;
        rows.ChooseDisc += ChooseDisc;
        Options.MoveBy += MoveChoice;
        Options.Remove += async row => await RemoveChoice(row);
        add.Click += (_, _) => { if (adding is null) Choose(); else StopAdding(); };
        saves.Click += (_, _) => Go(Copies);
    }

    string Hint => Model.Hint;
    bool Narrow => Width < Font.Height * 30;
    int Gap => LogicalToDeviceUnits(Narrow ? 3 : Height < Font.Height * 20 ? 6 : 12);

    void UpdatePage(string news)
    {
        if (IsDisposed) return;
        if (wasRunning != Model.Running)
        {
            wasRunning = Model.Running;
            if (Copies.Visible) Copies.Appear();
            if (Options.Visible) Options.ShowHint();
            if (!Model.Busy) Message.Text = Hint;
        }
        off.Visible = !Model.EnabledForPlay && port.SupportsMods;
        if (displayed != Data || Data is null)
        {
            displayed = Data;
            ShowRows(!port.SupportsMods ? "Get the latest version of the game to use mods."
                : Data is not null ? "No mods yet. Choose Add a mod or drop a mod here."
                : Model.WaitsForDrive ? Mods.DriveIsSilent
                : Model.Checking ? "Looking at your mods… Large ones take a while the first time."
                : "Open-Ape couldn’t check your mods. Reopen this page to try again.");
            if (Data is not null) Options.Refresh(Data);
        }
        if (news != "") SayAtTheEnd(news);
        else if (!Model.Busy && Message.Text == "") Message.Text = Hint;
    }

    public override void Appear()
    {
        bool tight = Height < Font.Height * 20;
        Padding = new Padding(LogicalToDeviceUnits(tight ? 6 : 15));
        foreach (var button in new[] { back, add, saves })
            button.Padding = tight ? Padding.Empty : this.Spacing(8, 3, 8, 3);
        back.Margin = this.Spacing(3, 0, 0, 0);
        Message.Margin = this.Spacing(3, 4, 3, 0);
        Message.MaximumSize = new Size(0, 3 * Font.Height + 4);
        Message.AutoEllipsis = true;
        rows.ShowRows(Data?.Rows ?? [], Gap, Narrow);
        if (Model.Busy) return;
        base.Appear();
        if (Message.Text == "") Message.Text = Hint;
        LookAgain();
    }

    public override void LookAgain() => Model.LookAgain();

    void ShowRows(string whenEmpty)
    {
        var now = Data?.Rows ?? [];
        int position = -view.AutoScrollPosition.Y;
        view.SuspendLayout();
        try
        {
            rows.ShowRows(now, Gap, Narrow);
            rows.Visible = now.Length > 0;
            hint.Visible = Model.EnabledForPlay && now.Any(row => row.CanChoose);
            empty.Visible = now.Length == 0;
            empty.Text = whenEmpty;
            note.Visible = Data?.Note is not null;
            if (Data?.Note is string words) note.Say(words, Data.CanEdit ? null : "Start a &new list", StartNewList);
        }
        finally { view.ResumeLayout(); }
        if (position != -view.AutoScrollPosition.Y) view.AutoScrollPosition = new Point(0, position);
        if (select is not null && Visible && now.Length > 0)
        {
            rows.FocusMod(select);
            select = null;
        }
    }

    async void ChooseDisc(ModRow row)
    {
        if (IsBusy() || row.Mod.FromDisc?.Second is not SecondDisc second) return;
        using var dialog = RegionalPage.ImageDialog(game, second);
        if (!await FilePage.Open(this, dialog, FileKind.Disc)) return;
        if (await ChooseImageAsync(port, second, dialog.FileName) is null) return;
        Message.Text = Hint;
        Model.RefreshAnswer();
    }

    async void ShowSettings(ModRow row)
    {
        if (IsBusy() || Data is null) return;
        Options.Prepare(row, Data);
        Go(Options);
        if (Mods.WantsImage(row) && await Model.TakesKnownImage() is not null) Model.RefreshAnswer();
    }

    bool IsBusy()
    {
        if (Model.Busy) Message.Text = "One moment: the last change is still going on.";
        return Model.Busy;
    }

    async void Edit(Action<ModList> change, ModRow[]? order = null, string? said = null, Mod? consent = null)
    {
        var problem = await Model.Edit(change, order, consent);
        if (!IsDisposed) Message.Text = problem is null ? said ?? Hint : $"{problem.Message} {problem.Advice}";
    }

    async void StartNewList()
    {
        if (IsBusy()) return;
        try
        {
            if (await Model.StartNewList() is string name && !IsDisposed)
                Message.Text = $"You have a new list, with all mods off. The old one is called {name} now.";
        }
        catch (Trouble e) { if (!IsDisposed) Message.Text = $"{e.Message} {e.Advice}"; }
    }

    async Task Tick(ModRow row)
    {
        if (IsBusy() || Data is null) return;
        var mod = row.Mod;
        if (!row.CanChoose) { Message.Text = Data.CanEdit ? mod.Reason : "Start a new list first."; return; }
        if (row.On) { Edit(list => list.Switch(mod.Id, false)); return; }

        if (mod.Asks)
        {
            // What comes from the mod stands in the heading and in the last line, and nowhere between the words of the launcher.
            string changed = row.Allowed is not null ? mod.Reason + "\n" : "";
            string author = row.Info?.Author is { Length: > 0 } by ? $"Author named in the mod: {ModJson.Quoted(by)}. Nobody has verified that." : "No author is named in the mod.";
            // The name stands near the beginning of a paragraph, because at the end of a line Windows breaks it at its hyphen.
            string text = changed + "It can do everything on this PC that you can do. It can read and change your files and use the internet.\n"
                + "Nobody at Open-Ape has checked it. Switch it on only if you trust the person you got it from.\n"
                + $"Its source code is {(mod.Source ? "" : "not ")}included.\n{author}";
            if (await Question.Ask(Go, $"{mod.Quoted} contains program code", text, ["&Switch it on"], code: true) is null)
            {
                Message.Text = $"{mod.Quoted} stays off.";
                return;
            }
        }
        string[] needs = row.Info?.Needs ?? [];
        var others = Data?.Rows.Where(r => needs.Contains(r.Mod.Id) && r.CanChoose && !r.On && !r.Mod.Asks && r.Mod.Folder != "").Select(r => r.Mod).ToArray() ?? [];
        if (others.Length > 0)
        {
            bool one = others.Length == 1;
            string text = $"{ModSnapshot.Joined([.. others.Select(o => o.Quoted)])} {(one ? "is" : "are")} switched off.";
            if (await Question.Ask(Go, $"{mod.Quoted} needs {(one ? "another mod" : "other mods")}", text, [one ? "&Switch both on" : "&Switch all of them on"]) is null)
            {
                Message.Text = $"{mod.Quoted} stays off.";
                return;
            }
        }
        Edit(list =>
        {
            foreach (var other in others) list.Switch(other.Id, true);
            list.Switch(mod.Id, true);
            list.PutAbove(mod.Id, needs);
        }, consent: mod.Asks ? mod : null);
    }

    void MoveChoice(ModRow row, int step)
    {
        if (IsBusy() || Data is null || Data.Beside(row, step) is not (>= 0 and var next)) return;
        bool inList = rows.ContainsFocus;
        var shown = Data.Rows.Select(r => r.Mod.Id).ToArray();
        var order = Data.Rows.ToList();
        order.Remove(row);
        order.Insert(next, row);
        Edit(list => list.Move(shown, row.Mod.Id, shown[next], step < 0), [.. order]);
        if (inList) rows.FocusMod(row.Mod.Id);
    }

    async Task RemoveChoice(ModRow row)
    {
        if (IsBusy() || Data is null || row.Mod.ComesWithPort) return;
        var mod = row.Mod;
        if (mod.Folder == "") { Options.ReturnToMods(); Edit(list => list.Switch(mod.Id, false), said: $"{mod.Quoted} is off the list."); return; }
        bool shared = Data.Rows.Count(r => r.Mod.Id == mod.Id) > 1;
        string which = shared ? $"The copy of {mod.Quoted} in the folder {Path.GetFileName(mod.Folder)}" : mod.Quoted;
        string text = Files.IsLink(mod.Folder) ? $"{which} is a link to another folder. Only the link will be deleted." : $"{which} will be deleted from this PC. Your saves stay.";
        if (Data.Rows.Where(r => r.On && r.Mod.Fits && r.Apart).ToArray() is [var only] && only.Mod.Folder == mod.Folder)
            text += "\nWhat you saved with it stays under Saves…, but without it the game uses your normal saves.";
        if (await Question.Ask(Go, "Remove this mod?", text, ["&Remove"]) is null) return;
        if (IsBusy() || Data?.Rows.Any(r => r.Mod.Folder == mod.Folder && r.Mod.Id == mod.Id) != true) return;
        Options.ReturnToMods();
        await Work("Removing the mod…", async _ =>
        {
            var place = port.Mods;
            await Task.Run(() => place.Remove(mod, shared));
            return ($"{mod.Quoted} was removed.{RestIn(place)}", null);
        });
    }

    static string RestIn(ModFolder place) => place.Rest is string rest ? $" Leave the files in {rest} in place. Close the game and restart Open-Ape. If they remain, back them up before checking which copy of the mod to keep." : "";

    async void Choose()
    {
        using var dialog = new OpenFileDialog { Title = "Add mods", Filter = "Mods (*.zip)|*.zip|All files (*.*)|*.*", Multiselect = true };
        if (await FilePage.Open(this, dialog, FileKind.Zip)) _ = AddAsync(dialog.FileNames);
    }

    void StopAdding()
    {
        files.Clear();
        adding?.Cancel();
    }

    /// <summary>Adds these mods one after the other. More of them can come meanwhile.</summary>
    public Task AddAsync(params string[] paths)
    {
        foreach (var path in paths) files.Enqueue(path);
        if (additions.IsCompleted) additions = InstallQueued();
        return additions;
    }

    async Task InstallQueued()
    {
        // A drop can arrive after AddAll has emptied the queue, while the port checks the new mods.
        while (files.Count != 0 && !Model.Closing.IsCancellationRequested)
            await Work("Adding the mod…", AddAll, canStop: true);
    }

    async Task<(string Said, string? Id)> AddAll(CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        var place = port.Mods;
        var added = new List<AddedMod>();
        var others = new List<(string File, string Said)>();
        int count = 0;
        while (files.TryDequeue(out var path))
        {
            count++;
            if (count + files.Count > 1) Message.Text = $"Adding {count} of {count + files.Count}…";
            string said = "Your mod stays as it was.";
            try
            {
                if (await Add(place, path, cancel) is AddedMod mod) { added.Add(mod); continue; }
            }
            catch (Trouble e) { said = $"{e.Message} {e.Advice}"; }
            catch (OperationCanceledException) { said = "Stopped."; }
            others.Add((Path.GetFileName(path), said));
        }
        select = added.LastOrDefault()?.Info.Id;
        string rest = RestIn(place);
        if (count == 1 && added is [var one])
            return ((one.IsUpdate ? $"{one.Info.Quoted} is now version {one.Info.Version}." : $"{one.Info.Quoted} was added.") + rest, one.Info.Id);
        if (count == 1) return (others[0].Said + rest, null);
        string sum = others.Count == 0 ? $"{count} mods were added." : $"{added.Count} of {count} mods {(added.Count == 1 ? "was" : "were")} added.";
        return (ModJson.Line(string.Join(" ", others.Select(o => $"{o.File}: {o.Said}").Prepend(sum)), 600) + rest, null);
    }

    async Task<AddedMod?> Add(ModFolder place, string path, CancellationToken cancel)
    {
        for (string? answer = null; ;)
            try { return await Task.Run(() => place.Install(path, answer, cancel), cancel); }
            catch (MayReplace question) when (Visible)
            {
                if (await Question.Ask(Go, question.Title, $"{question.Message} {question.Advice}", ["&Replace"]) is null) return null;
                answer = question.Token;
            }
    }

    // How it stands with a mod that has just been added, now that the port has looked at it.
    string StateOf(string id) => Data?.Rows.FirstOrDefault(row => row.CanChoose && row.Mod.Id == id) switch
    {
        null => "",
        _ when !Model.EnabledForPlay => " Mods are switched off for now.",
        { Mod.Asks: true } => " It has program code and stays off until you switch it on.",
        { Mod.IsLeftOut: true } row => $" It is left out. {row.Mod.Reason}",
        { On: true } => " It is on from the next start.",
        _ => " It is still off.",
    };

    // A change of the folder. Nobody asks the port meanwhile, because it has files of the mods open then, and no game starts.
    async Task Work(string doing, Func<CancellationToken, Task<(string Said, string? Id)>> action, bool canStop = false)
    {
        using var source = CancellationTokenSource.CreateLinkedTokenSource(Model.Closing);
        if (canStop) adding = source;
        add.Text = canStop ? "&Cancel" : "&Add a mod…";
        add.Enabled = canStop;
        Message.Text = doing;
        string said;
        string? id = null;
        bool completed = false;
        try
        {
            (said, id) = await Model.ChangeFolderAsync(() => action(source.Token));
            completed = true;
        }
        catch (Trouble e) { said = $"{e.Message} {e.Advice}"; }
        catch (OperationCanceledException) { said = "Stopped."; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { said = $"Windows says: {e.Message}"; }
        finally
        {
            if (canStop)
            {
                adding = null;
                if (!completed) files.Clear();
            }
            if (!IsDisposed) { add.Text = "&Add a mod…"; add.Enabled = true; }
        }
        if (IsDisposed || Model.Closing.IsCancellationRequested) return;
        SayAtTheEnd(said + (id is null ? "" : StateOf(id)));
        if (id is not null && Visible) rows.FocusMod(id);
    }
}
