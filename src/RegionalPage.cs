namespace OpenApe;

/// <summary>Content from a second disc for the American game. The other two versions have all of their own, and then there is only a sentence.</summary>
sealed class RegionalPage : Page
{
    sealed record Item(string Code, string Text)
    {
        public override string ToString() => Text;
    }

    readonly Game game;
    readonly Port port;
    readonly TableLayoutPanel rows = Table(3);
    readonly Label about = LiveLabel(), own = LiveLabel();
    readonly Panel view = new() { AutoScroll = true, Margin = Padding.Empty };
    readonly List<Action> showAll = [];
    bool isShowing;  // what stands in the file: nobody has changed anything
    int looks;

    public RegionalPage(Game game, Port port) : base("Regional content")
    {
        (this.game, this.port) = (game, port);
        rows.Dock = DockStyle.Top;
        rows.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        rows.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        rows.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        about.Text = "The American version is complete by itself. If you also have an image of your own European or Japanese disc, the game can take "
            + "voices, texts and a few other things from it. Menus, subtitles and the films of the story stay American.";
        about.Margin = new Padding(0, 0, 0, 3);
        Whole(about);
        DiscRow(RegionalContent.European, "Choose &European…");
        DiscRow(RegionalContent.Japanese, "Choose &Japanese…");
        foreach (var what in RegionalContent.Choices) Choice(what);

        var costumes = new CheckBox { Text = "Japanese &costumes for four monkeys: numbers 16, 37, 43 and 307 (Japanese disc)", AutoSize = true, Margin = new Padding(3, 2, 0, 2) };
        costumes.CheckedChanged += (_, _) => Save(RegionalContent.Costumes, costumes.Checked ? "yes" : "no");
        showAll.Add(() => costumes.Visible = port.PlayerSettings.Usual("game", RegionalContent.Costumes.Key) is not null);
        showAll.Add(() => costumes.Checked = RegionalContent.Now(port.PlayerSettings, RegionalContent.Costumes) == "yes");
        Whole(costumes);

        var american = TextButton("&Use only the American disc");
        american.Margin = new Padding(3, 3, 0, 0);
        american.Click += (_, _) => Try(() =>
        {
            RegionalContent.UseAmerican(port.PlayerSettings);
            Appear();
            Say("Everything comes from the American disc again. Your other images stay in the list.");
        });
        Whole(american);

        own.Dock = DockStyle.Top;
        view.Controls.Add(rows);
        view.Controls.Add(own);
        view.SizeChanged += (_, _) => FitTexts();
        Fill(view);
    }

    /// <summary>The disc on the card.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Disc? PrimaryDisc { get; set; }

    public override void Appear()
    {
        base.Appear();
        var sentence = OwnContentOf(PrimaryDisc);
        own.Text = sentence ?? "";
        (own.Visible, rows.Visible) = (sentence is not null, sentence is null);
        FitTexts();
        if (sentence is not null) return;
        isShowing = true;
        try { Try(() => { foreach (var show in showAll) show(); }); }
        finally { isShowing = false; }
        if (Message.Text == "") Say("The game reads this when it starts.");
    }

    public override void Disappear() => looks++;

    /// <summary>What there is to say about a disc for which nothing can be chosen here.</summary>
    string? OwnContentOf(Disc? disc)
    {
        if (disc is null || disc.Runs == Runs.Never || disc.Boot == game.First.Boot) return null;
        return disc == RegionalContent.In(game, RegionalContent.European)
            ? $"The {disc.Name} has its own languages and content, so nothing has to be set here. You choose the language in the game's own menu."
            : $"The {disc.Name} has its own content, all of it in Japanese, so nothing has to be set here.";
    }

    // A label breaks its lines only at a width that somebody gives it.
    void FitTexts() => about.MaximumSize = own.MaximumSize = new Size(Math.Max(1, view.ClientSize.Width - LogicalToDeviceUnits(4)), 0);

    // What there is to say, until it turns out that the choices need an image that cannot be used.
    async void Say(string sentence)
    {
        int turn = ++looks;
        Message.Text = sentence;
        LostDisc? lost = null;
        try { lost = await RegionalContent.LostAsync(game, port.PlayerSettings); }
        catch (Trouble e) { sentence = $"{e.Message} {e.Advice}"; }
        if (turn == looks) Message.Text = lost is null ? sentence : Sentence(lost);
    }

    /// <summary>Why a second image cannot be used.</summary>
    public static string Sentence(LostDisc lost) => lost.Path == "" ? $"Some of your choices need the {lost.Disc.Name} disc, but no image of it is chosen."
        : lost.IsThere ? $"The image of your {lost.Disc.Name} disc is not complete any more."
        : $"The image of your {lost.Disc.Name} disc cannot be found.";

    void Whole(Control control)
    {
        rows.Controls.Add(control, 0, rows.RowCount++);
        rows.SetColumnSpan(control, 3);
    }

    static Label Caption(string text) => new() { Text = text, UseMnemonic = false, Anchor = AnchorStyles.Left, AutoSize = true, Margin = new Padding(0, 0, 12, 0) };

    void DiscRow(SecondDisc second, string choose)
    {
        string name = $"Image of the {second.Name} disc";
        var path = new PathLabel { AccessibleName = name };
        var button = TextButton(choose);
        button.AccessibleName = $"Choose the image of the {second.Name} disc";
        button.Margin = new Padding(5, 0, 3, 1);
        button.Click += (_, _) =>
        {
            using var dialog = new OpenFileDialog { Title = $"Choose the image of your {second.Name} disc of {game.Name}", Filter = "Disc images (*.iso)|*.iso|All files (*.*)|*.*" };
            if (dialog.ShowDialog(this) == DialogResult.OK) TakeDisc(second, dialog.FileName);
        };
        showAll.Add(() => path.Show(port.PlayerSettings.Get("game", second.Key) is { Length: > 0 } chosen ? chosen : "Not chosen", onlyName: false));
        rows.Controls.Add(Caption(name), 0, rows.RowCount);
        rows.Controls.Add(path, 1, rows.RowCount);
        rows.Controls.Add(button, 2, rows.RowCount++);
    }

    /// <summary>Whether a file that is dropped on the window belongs to this page.</summary>
    public bool TakesDiscs => Visible && rows.Visible;

    /// <summary>Takes an image for the content. It gets the same quick look as the one on the card; the port looks again at each start.</summary>
    /// <param name="wanted">Which disc it should be. Nothing: either of the two.</param>
    public void TakeDisc(SecondDisc? wanted, string path) => Try(() =>
    {
        looks++;  // what an earlier look finds is not said any more
        var image = DiscImage.Read(path, [game]);
        SecondDisc[] fitting = wanted is null ? [RegionalContent.European, RegionalContent.Japanese] : [wanted];
        var second = fitting.FirstOrDefault(s => image.State == DiscState.Recognised && image.Disc == RegionalContent.In(game, s));
        if (second is null)
            throw new Trouble($"This is not a complete image of the {wanted?.Name ?? "European or the Japanese"} version of {game.Name}.", "Nothing was changed.");
        port.PlayerSettings.Set("game", second.Key, image.FilePath);
        Appear();
        Say($"The {second.Name} disc can be used now. Choose below what the game takes from it.");
    });

    void Choice(Replacement what)
    {
        var label = Caption(what.Name);
        var box = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList, Anchor = AnchorStyles.Left | AnchorStyles.Right, Margin = new Padding(3, 2, 3, 2), AccessibleName = what.Name,
        };
        box.Items.AddRange([.. what.Values.Select(v => new Item(v.Code, v.Text))]);
        box.SelectedIndexChanged += (_, _) => { if (box.SelectedItem is Item item) Save(what, item.Code); };
        showAll.Add(() =>
        {
            string now = RegionalContent.Now(port.PlayerSettings, what);
            box.SelectedIndex = Array.FindIndex(what.Values, v => v.Code == now);
            label.Visible = box.Visible = port.PlayerSettings.Usual("game", what.Key) is not null;  // a version of the port can have fewer
        });
        rows.Controls.Add(label, 0, rows.RowCount);
        rows.Controls.Add(box, 1, rows.RowCount++);
        rows.SetColumnSpan(box, 2);
    }

    void Save(Replacement what, string code)
    {
        if (isShowing) return;
        Try(() =>
        {
            var settings = port.PlayerSettings;
            if (RegionalContent.From(code) is SecondDisc second && string.IsNullOrEmpty(settings.Get("game", second.Key)))
            {
                Appear();  // as it was
                looks++;
                Message.Text = $"This comes from the {second.Name} disc. Choose your image of it first.";
                return;
            }
            settings.Set("game", what.Key, code);
            Say("Saved. The game reads this when it starts.");
        });
    }
}
