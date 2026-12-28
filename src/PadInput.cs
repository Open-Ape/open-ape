namespace OpenApe;

/// <summary>The game, installer and controller reader share one executable. Never open a new reader during a move.</summary>
sealed class PadStream
{
    readonly Lock gate = new();
    CancellationTokenSource? reading;
    Task finished = Task.CompletedTask;
    int paused;

    public bool Playing { get; private set; }

    public bool Busy { get { lock (gate) return paused != 0; } }

    // Cleanup can both stop and release the reader between two ticks, with the very same version still installed.
    public bool WasStopped { get { lock (gate) return reading is null; } }

    public Task? Watch(string program, Action<Controller[], CancellationToken> receive)
    {
        lock (gate)
        {
            if (paused != 0 || !finished.IsCompleted) return null;
            var stop = (reading = new()).Token;
            return finished = PortAnswers.ReadAsync(program, PortAnswers.Controllers, line =>
            {
                receive(ControllerReport.Read(line), stop);
                return Task.CompletedTask;
            }, stop);
        }
    }

    public void Stop()
    {
        lock (gate)
        {
            reading?.Cancel();
            reading?.Dispose();
            reading = null;
        }
    }

    public Task Pause(bool playing = false)
    {
        lock (gate)
        {
            paused++;
            if (playing) Playing = true;
            Stop();
            return finished;
        }
    }

    public void Resume(bool played = false)
    {
        lock (gate)
        {
            if (played) Playing = false;
            paused--;
        }
    }
}

readonly record struct PadPress(string Button, Controller Pad, bool Stick = false)
{
    public string Model => Pad.Model;
    public string Action => ForMenu(Button, Model);

    // On Nintendo, A is on the right. The same swap turns a command back into its printed name.
    static string ForMenu(string name, string model) => (name, model) switch
    {
        ("circle", "switch2") => "cross",
        ("cross", "switch2") => "circle",
        _ => name,
    };

    public static string Printed(string action, string model) => KeyNames.OfButtons(ForMenu(action, model), model);
}

/// <summary>Only new presses count. In particular a held button cannot answer a question or carry over from the game.</summary>
sealed class PadButtons
{
    Controller[] previous = [];
    PadPress? repeating;
    long next;
    (PadPress Press, long At)? last;

    public void Reset() => (previous, repeating, last) = ([], null, null);
    public void StopRepeat() => repeating = null;

    static string? Stick(Controller pad)
    {
        int x = pad.Left[0] - 128, y = pad.Left[1] - 128;
        if (Math.Abs(x) >= 64 && Math.Abs(x) > Math.Abs(y)) return x < 0 ? "left" : "right";
        if (Math.Abs(y) >= 64) return y < 0 ? "up" : "down";
        return pad.Right[1] switch { < 65 => "scrollUp", >= 192 => "scrollDown", _ => null };
    }

    public PadPress? Read(Controller[] pads, long now, string? asked = null)
    {
        // While assigning a button to one model, its Steam copy must not get there first.
        if (asked is not null) pads = [.. pads.Where(p => p.Model == asked)];
        var before = previous;
        previous = pads;
        if (repeating is PadPress repeat && !pads.Any(p => p.Id == repeat.Pad.Id &&
            (repeat.Stick ? Stick(p) == repeat.Button : p.Buttons.Contains(repeat.Button)))) repeating = null;
        foreach (var pad in pads)
        {
            // Steam can also show a second copy of the same controller, one report late.
            if (!before.Any(old => old.Id == pad.Id)) continue;
            var button = pad.Buttons.FirstOrDefault(b => !before.Any(old => old.Buttons.Contains(b)));
            if (button is null && Stick(pad) is string direction && !before.Any(old => Stick(old) == direction)) button = direction;
            if (button is null) continue;
            // Steam can give the same Nintendo button a different name.
            var press = new PadPress(button, pad, !pad.Buttons.Contains(button));
            if (asked is null && last is var (other, at) && now - at < 100 && button != other.Button &&
                press.Action == other.Action && (other.Pad.Connection == "other") != (pad.Connection == "other")) continue;
            last = (press, now);
            repeating = button is "up" or "down" or "left" or "right" or "scrollUp" or "scrollDown" ? press : null;
            next = now + 400;
            return press;
        }
        return null;
    }

    public PadPress? Repeat(long now)
    {
        if (repeating is null || now < next) return null;
        next = now + 100;
        return repeating;
    }
}

/// <summary>One stream for the whole window, including the live picture on Controls. Windows supplies input before installation.</summary>
sealed class PadInput : IDisposable
{
    readonly MainWindow window;
    readonly GameCard[] cards;
    readonly System.Windows.Forms.Timer clock = new() { Interval = 16 };
    readonly PadButtons buttons = new();
    readonly PadNavigation navigation;
    Port? source;
    Task? watching;
    Controller[]? latest;
    Manifest? version;
    string? program;
    bool active, failed;
    long begin;

    public Func<Controller[]> Local = PadDevices.Read;
    public Func<bool> InFront;
    public bool InUse => navigation.InUse;
    public static bool Previewing(Control editor) => (editor.FindForm() as MainWindow)?.Pads?.navigation.Opened == editor;
    public void CancelEdit() => navigation.Finish();
    public Controller[]? Last => latest;

    public PadInput(MainWindow window, GameCard[] cards)
    {
        (this.window, this.cards) = (window, cards);
        navigation = new(window, cards);
        InFront = () => GetForegroundWindow() == window.Handle && Form.ActiveForm == window && window.ContainsFocus && window.Enabled && window.WindowState != FormWindowState.Minimized;
        window.Shown += (_, _) => clock.Start();
        window.Deactivate += (_, _) => Leave();
        window.Disposed += (_, _) => Dispose();
        clock.Tick += (_, _) => Tick();
    }

    [System.Runtime.InteropServices.DllImport("user32")]
    static extern nint GetForegroundWindow();

    public void ChangedPage()
    {
        buttons.StopRepeat();
        navigation.ChangedPage();
        if (window.Current is { ShowsControllers: true } controls)
        {
            if (latest is not null) controls.Report(latest);
            else if (source is not null && program is null) controls.Report(null);
            else failed = false; // opening Controls is also a request to retry a failed feed
        }
    }

    bool CanRead => !window.IsDisposed && InFront() && !cards.Any(c => c.Port.Pads.Playing);

    void Leave()
    {
        if (!active) return;
        active = false;
        Disconnect();
        navigation.Pause();
    }

    void Disconnect()
    {
        source?.Pads.Stop();
        (source, watching, latest, version, program, failed) = (null, null, null, null, null, false);
        buttons.Reset();
    }

    public void Tick()
    {
        if (!CanRead) { Leave(); return; }
        long now = Environment.TickCount64;
        if (!active)
        {
            active = true;
            begin = now + 250; // let the window paint and the port finish its startup cleanup
        }
        var port = cards.FirstOrDefault(c => c.Port.Versions.Current is not null && !c.Port.Pads.Busy)?.Port;
        if (source != port || version != port?.Versions.Current)
        {
            Disconnect();
            source = port;
            version = port?.Versions.Current;
            // An older program would open an error window for an unknown switch.
            try { if (port?.PlayerSettings.Usual("menu", "key") is not null) program = port.Versions.Program; }
            catch (Trouble) { }
            if (program is null) window.Current?.Report(null);
        }
        if (watching is null && source is not null && program is not null && !failed && (now >= begin || window.Current?.ShowsControllers == true))
            watching = source.Pads.Watch(program, FromPort);
        if (watching?.IsCompleted == true)
        {
            failed = !source!.Pads.WasStopped;
            source.Pads.Stop();
            watching = null;
            latest = null;
            buttons.Reset();
            if (failed) window.Current?.Report(null);
        }
        if (latest is null) Receive(Local(), false);
        if (buttons.Repeat(now) is PadPress press) navigation.Press(press);
        navigation.Refresh();
    }

    void FromPort(Controller[] report, CancellationToken stop)
    {
        if (stop.IsCancellationRequested) return;
        window.BeginInvoke(() =>
        {
            if (!stop.IsCancellationRequested && active && CanRead) Receive(report, true);
        });
    }

    void Receive(Controller[] now, bool fromPort)
    {
        if (fromPort)
        {
            if (latest is null) buttons.Reset();
            latest = now;
        }
        var press = buttons.Read(now, Environment.TickCount64, window.Current?.AskedModel);
        if (fromPort) window.Current?.Report(now, press?.Pad);
        if (press is PadPress key)
        {
            if (window.ActiveControl is KeyButton binding &&
                (binding.Waiting || binding.CanClear && key.Button == "left" && !key.Stick)) buttons.StopRepeat();
            navigation.Press(key);
        }
    }

    public void Dispose()
    {
        clock.Dispose();
        Leave();
        navigation.Dispose();
    }
}
