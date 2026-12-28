namespace OpenApe;

/// <summary>One owner's checks and edits for a game. Only the last check can publish an answer.
/// Edits go to disk in the order they were made, including when the game holds the list lock.</summary>
sealed class Mods(Game game, Port port)
{
    public const string Failure = "Open-Ape could not look at your mods.", DriveIsSilent = "Waiting for the drive with the image of your other disc.";

    readonly CancellationTokenSource closing = new();
    CancellationTokenSource? asking;
    Task<string?> taking = Task.FromResult<string?>(null);
    string? imageNews;
    Task? silent;
    DiscImage? disc;

    public Func<string, bool> IsThere = File.Exists;
    public Func<string, DiscImage> ReadKnownImage = path => DiscImage.Read(path, [game]);
    public ModSnapshot? Data { get; private set; }
    public bool EnabledForPlay { get; private set; }
    public bool HasFailed { get; private set; }
    public bool Checking => asking is not null;
    public bool WaitsForDrive => silent is not null;
    public bool Running { get; private set; }
    public bool Busy { get; private set; }
    public string Hint => Running ? "Changes apply the next time you play." : "";
    public CancellationToken Closing => closing.Token;
    public Task Saving { get; private set; } = Task.CompletedTask;
    public Task Pending { get; private set; } = Task.CompletedTask;
    public Task Looking { get; private set; } = Task.CompletedTask;

    public event Action<string>? Changed;
    void Publish(string news = "")
    {
        if (!closing.IsCancellationRequested) Changed?.Invoke(news);
    }

    public void SetRunning(bool now)
    {
        Running = now;
        Publish();
    }

    public void LookAgain()
    {
        if (asking is null) RefreshAnswer();
    }

    public void ForDisc(DiscImage? image)
    {
        if (image?.FilePath != disc?.FilePath) Data = null;
        disc = image;
        // While the whole file is read, the drive has enough to do. Nobody can play before that has ended.
        if (image?.State is DiscState.Reading or DiscState.Recognised) asking?.Cancel();
        else RefreshAnswer();
    }

    /// <summary>Another version of the port may see the mods in another way.</summary>
    public void StartOver()
    {
        bool watching = Changed is not null || Checking || Data is not null;
        Data = null;
        if (watching) RefreshAnswer();
    }

    public void ClosePage() => closing.Cancel();

    /// <summary>The answer that counts. If something changes while somebody waits for it, that is the one after the change.</summary>
    public async Task<ModSnapshot?> AnswerAsync()
    {
        RefreshAnswer();  // the game, an editor or a second window may have changed the list since Ready
        while (!Pending.IsCompleted) await Pending;
        return Data;
    }

    /// <summary>What the port says about a start without this mod.</summary>
    public Task<ModCheck?> CheckWithoutAsync(string id) => Check(closing.Token, id);

    Task<ModCheck?> Check(CancellationToken stop, string? without = null)
    {
        var answer = port.CheckModsAsync(disc, stop, without);
        Looking = Task.WhenAll(Looking, answer);
        Publish();  // the card says so while Play waits
        return answer;
    }

    public void RefreshAnswer()
    {
        if (!Busy && !closing.IsCancellationRequested) Pending = RefreshAsync();
    }

    async Task RefreshAsync()
    {
        asking?.Cancel();
        using var source = asking = CancellationTokenSource.CreateLinkedTokenSource(closing.Token);
        ModSnapshot? result = null;
        bool isApart = false, hasFailed = false;
        try
        {
            await Task.WhenAll(port.Changing, Saving);
            source.Token.ThrowIfCancellationRequested();
            EnabledForPlay = port.PlayerSettings.ModsOn;
            if (port.SupportsMods)
            {
                // An earlier check can still be recognizing a disc while this one is reading the old settings.
                string? before = imageNews;
                await Look();
                source.Token.ThrowIfCancellationRequested();
                if (before == imageNews && result?.Rows.Any(row => (row.On || row.Mod.FromDisc?.Needed == false) && WantsImage(row)) == true)
                    await TakesKnownImage();
                if (before != imageNews && !source.IsCancellationRequested) await Look();
            }
        }
        catch (OperationCanceledException) { return; }
        catch (Exception e) when (e is Trouble or IOException or UnauthorizedAccessException or ArgumentException or InvalidDataException)
        {
            hasFailed = true;
        }
        finally { if (asking == source) asking = null; }
        if (source.IsCancellationRequested) return;
        string news = Data is null || result is null || Data.Check.Cards == result.Check.Cards ? ""
            : isApart ? "The next start uses the saves with mods. Your normal ones stay as they are."
            : "The next start uses your normal saves. The ones you made with mods stay under Saves…";
        if (imageNews is not null && result is not null)
        {
            news = $"{news}{result.DiscUse}{imageNews}".Trim();
            imageNews = null;
        }
        (Data, HasFailed) = (result, hasFailed);
        Publish(news);

        async Task Look()
        {
            var question = Check(source.Token);
            WatchDrive(question);
            var answer = await question;
            await Task.Run(() =>
            {
                if (answer is not null) result = ModSnapshot.Read(port, answer, source.Token);
                else hasFailed = ModList.Read(Path.Combine(port.PlayerSettings.Mods, ModList.FileName)).On.Length > 0;
                isApart = answer?.Cards == Path.GetFileName(new ModSaves(port.PlayerSettings.Cards).Apart);
            }, source.Token);
        }
    }

    // The port waits up to ten seconds for a drive that does not answer. If that is why it takes so long, the player reads it.
    async void WatchDrive(Task question)
    {
        if (await Task.WhenAny(question, Task.Delay(1000)) == question || closing.IsCancellationRequested || Data?.Rows.Any(row => row.Mod.FromDisc is not null) == false) return;
        Task drive;
        try
        {
            var settings = port.PlayerSettings;
            if (settings.Get("game", RegionalContent.Japanese.Key) is not { Length: > 0 } path) return;
            drive = Task.Run(() => IsThere(Path.Combine(settings.Folder, path)));
        }
        catch (Trouble) { return; }
        await Task.WhenAny(question, drive, Task.Delay(500));
        if (question.IsCompleted || drive.IsCompleted || closing.IsCancellationRequested) return;
        silent = question;
        Publish();
        await Task.WhenAny(question);
        if (silent != question) return;
        silent = null;
        if (!closing.IsCancellationRequested) Publish();
    }

    // Also if the chosen image cannot be found: it may have been renamed, and then played under its new name.
    public static bool WantsImage(ModRow row) => row.Mod.FromDisc is { State: "none" or "gone", Second: not null };

    // Whoever has played a disc that a mod takes something from does not have to look for its image again. A drive that is asleep holds
    // nobody up: then the answer without the image counts first. Nothing: no image was taken. Otherwise what there is to say about it, which
    // begins with a blank or is empty.
    public async Task<string?> TakesKnownImage()
    {
        if (taking.IsCompleted) taking = TakeKnownImage();
        var now = taking;
        if (await Task.WhenAny(now, Task.Delay(500)) == now) return await now;
        AskAfter(now);
        return null;

        async void AskAfter(Task<string?> late)
        {
            if (await late is not null && !closing.IsCancellationRequested) RefreshAnswer();
        }
    }

    async Task<string?> TakeKnownImage()
    {
        var second = RegionalContent.Japanese;
        try
        {
            if (port.KnownImageOf(second) is not string path) return null;
            var settings = port.PlayerSettings;
            string chosen = settings.Get("game", second.Key) ?? "";
            var (image, isThere) = await Task.Run(() => (ReadKnownImage(path), chosen != "" && File.Exists(Path.Combine(settings.Folder, chosen))));
            // The player may have chosen another one meanwhile.
            if (closing.IsCancellationRequested || settings.Folder != port.PlayerFolder || isThere || !RegionalContent.IsOf(game, second, image) || port.KnownImageOf(second) != path
                || (settings.Get("game", second.Key) ?? "") != chosen) return null;
            settings.Set("game", second.Key, image.FilePath);
            return imageNews = chosen == "" ? "" : $" The chosen image cannot be found, so it is {ModJson.Quoted(ModJson.Line(Path.GetFileName(image.FilePath)))} now.";
        }
        catch (Trouble) { return null; }  // the settings cannot be written now, and the page of the mod still has its button
    }

    public Task<Trouble?> Edit(Action<ModList> edit, ModRow[]? order = null, Mod? consent = null)
    {
        if (Busy) return Task.FromResult<Trouble?>(new Trouble("Your mods are being copied.", "Try again when that is done."));
        var work = SaveAsync(Saving);
        Saving = work;
        RefreshAnswer();
        return work;

        async Task<Trouble?> SaveAsync(Task previous)
        {
            await previous;
            try
            {
                var settings = port.PlayerSettings;
                string folder = settings.Mods;
                var list = await Task.Run(() => ModList.Change(folder, edit, consent is null ? null : (settings, consent)));
                if (Data is not null && folder == port.PlayerSettings.Mods)
                {
                    Data = Data.WithList(list, order, consent);
                    Publish();
                }
                return null;
            }
            catch (Trouble e) { return e; }
        }
    }

    public Task<string?> StartNewList() => ChangeFolderAsync(() =>
    {
        string folder = port.PlayerSettings.Mods;
        string? broken = Data?.Broken;
        return Task.Run(() => ModList.PutAside(folder, broken));
    });

    // Hold off checks, edits and Play while a folder changes. Even a failed change ends with a fresh answer.
    public Task<T> ChangeFolderAsync<T>(Func<Task<T>> action)
    {
        var work = Run(Pending);
        Pending = Task.WhenAny(work);
        return work;

        async Task<T> Run(Task former)
        {
            Busy = true;
            asking?.Cancel();
            try
            {
                await Task.WhenAll(former, port.Changing).WaitAsync(Closing);
                await Task.WhenAny(Looking);
                return await action();
            }
            finally
            {
                Busy = false;
                if (!Closing.IsCancellationRequested) await RefreshAsync();
            }
        }
    }
}
