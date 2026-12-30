namespace OpenApe;

/// <summary>The game, installer and controller reader share one executable. Never open a new reader during a move.</summary>
sealed class PadStream
{
    readonly Lock gate = new();
    CancellationTokenSource? reading;
    Task finished = Task.CompletedTask;
    int paused;

    public bool Playing { get; private set; }
    internal volatile Func<string, Controller[]> Decode = ControllerReport.Read;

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
                receive(Decode(line), stop);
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
}

/// <summary>Only new presses count. In particular a held button cannot answer a question or carry over from the game.</summary>
sealed class PadButtons
{
    Controller[] previous = [];
    PadPress? repeating;
    Controller? leftSource;
    long leftAt;
    long next;
    // Keep the first observation until its counterpart arrives or its original deadline passes.
    // Waiting permits timer delivery. A model-specific binding accepts only its own raw edge.
    readonly record struct FacePair(PadPress Edge, long At, bool Waiting = false, string? Requested = null);
    // The next tap can begin before the previous tap's copy arrives.
    readonly List<FacePair> pairs = [];
    // A complete Pro tap between reports can only veto one translation. Keep at
    // most the last down of each button, just as the port does.
    readonly List<(Controller Pad, long Down)> missed = [];
    // One report can both settle a previous tap and start a new one. Deliver them in order.
    readonly Queue<PadPress> ready = new();

    public bool Pending => ready.Count != 0 || pairs.Exists(p => p.Waiting);
    public bool WasQueued { get; private set; }
    public Controller? CopiedFrom { get; private set; }
    public void Reset()
    {
        (previous, repeating, CopiedFrom) = ([], null, null);
        leftSource = null;
        WasQueued = false;
        pairs.Clear();
        missed.Clear();
        ready.Clear();
    }
    public void CancelQueued()
    {
        ready.Clear();
        CancelWaiting();
    }

    void CancelWaiting()
    {
        repeating = null;
        for (int i = 0; i < pairs.Count; i++) pairs[i] = new(pairs[i].Edge, pairs[i].At);
    }

    // The port checks for changes every 17 ms. Allow one more poll and Windows timer jitter.
    const int CopyWindow = 50;

    // The report and the Windows timer can arrive in either order at the deadline.
    void Expire(long now)
    {
        while (pairs.Count > 0 && now - pairs[0].At >= CopyWindow)
        {
            if (pairs[0].Waiting) ready.Enqueue(pairs[0].Edge);
            pairs.RemoveAt(0);
        }
    }

    static bool Face(string button) => button is "cross" or "circle";
    static bool XInput(Controller pad) => pad is { Model: "xbox", Connection: "other" };
    // Only a Pro can be translated by letter instead of by position.
    static bool Matches(PadPress native, PadPress xbox) => native.Model == "switch2" || native.Button == xbox.Button;

    static string? Stick(Controller pad)
    {
        int x = pad.Left[0] - 128, y = pad.Left[1] - 128;
        if (Math.Abs(x) >= 64 && Math.Abs(x) > Math.Abs(y)) return x < 0 ? "left" : "right";
        if (Math.Abs(y) >= 64) return y < 0 ? "up" : "down";
        return pad.Right[1] switch { < 65 => "scrollUp", >= 192 => "scrollDown", _ => null };
    }

    public PadPress? Read(Controller[] pads, long now, string? asked = null, bool clearing = false)
    {
        var before = previous;
        previous = pads;
        CopiedFrom = null;
        if (Pending)
        {
            if (asked is not null) CancelQueued();
            else
            {
                // A disconnect drops only that source's commands. Its counterpart can still report a late copy.
                bool Here(PadPress tap) => pads.Any(p => p.Id == tap.Pad.Id);
                for (int i = 0; i < pairs.Count; i++)
                    if (pairs[i].Waiting && !Here(pairs[i].Edge)) pairs[i] = pairs[i] with { Waiting = false };
                for (int i = ready.Count; i > 0; i--)
                {
                    var tap = ready.Dequeue();
                    if (Here(tap)) ready.Enqueue(tap);
                }
            }
        }
        if (repeating is PadPress repeat && !pads.Any(p => p.Id == repeat.Pad.Id &&
            (repeat.Stick ? Stick(p) == repeat.Button : p.Buttons.Contains(repeat.Button)))) repeating = null;

        // Observe both halves before choosing a command. A binding can change the requested model between reports.
        bool mixed = pads.Any(p => p.Model == "switch2") && pads.Any(XInput);
        bool steam = pads.Any(p => XInput(p) && p.Steam);
        bool PossibleCopy(Controller pad) => XInput(pad) && (!steam || pad.Steam);
        if (!clearing || now - leftAt >= CopyWindow) leftSource = null;
        bool CopyOf(long down, PadPress press)
        {
            if (!PossibleCopy(press.Pad)) return false;
            var copy = press.Button == "cross" ? press.Pad.CrossDownMs : press.Pad.CircleDownMs;
            return copy is long time && time >= 0 && Math.Abs(time - down) < CopyWindow;
        }
        missed.RemoveAll(tap => !pads.Any(p => p.Id == tap.Pad.Id &&
            (p.CrossDownMs == tap.Down || p.CircleDownMs == tap.Down)));
        PadPress? native = null, xbox = null, other = null;
        PadPress? heldNative = null, heldXbox = null;
        // Also prefer native directional presses so that a translated direction cannot switch the active layout.
        IEnumerable<Controller> devices = pads.Length < 2 ? pads : pads.OrderBy(XInput);
        foreach (var pad in devices)
        {
            var prior = before.FirstOrDefault(old => old.Id == pad.Id);
            if (pad.Model == "switch2")
            {
                void Missed(string button, long? down, long? old)
                {
                    if (down is not long time || time < 0 || time == old || pad.Buttons.Contains(button)) return;
                    int earlier = pairs.FindIndex(p => CopyOf(time, p.Edge));
                    if (earlier >= 0) pairs.RemoveAt(earlier);
                    else missed.Add((pad, time));
                }
                Missed("cross", pad.CrossDownMs, prior?.CrossDownMs);
                Missed("circle", pad.CircleDownMs, prior?.CircleDownMs);
            }
            // Count rising edges per device. A previous tap's copy may still be down.
            var face = pad.Buttons.FirstOrDefault(b => Face(b) && prior?.Buttons.Contains(b) != true);
            if (face is not null)
            {
                int veto = XInput(pad) ? missed.FindIndex(tap => CopyOf(tap.Down, new(face, pad))) : -1;
                if (veto >= 0)
                {
                    CopiedFrom = missed[veto].Pad;
                    missed.RemoveAt(veto);
                }
                else if (prior is null)
                {
                    if (XInput(pad)) heldXbox = new(face, pad);
                    else heldNative = new(face, pad);
                }
                else if (XInput(pad)) xbox ??= new(face, pad);
                else native ??= new(face, pad);
            }
            // Only the two-press clear prompt needs this. Sticks and binding
            // capture keep their ordinary behavior. Count a copy even if both
            // reports overlap, so it cannot swallow the next genuine tap.
            bool copiedLeft = false;
            if (clearing && pad.Buttons.Contains("left") && prior?.Buttons.Contains("left") != true &&
                (pad.Model is "switch2" or "dualsense" or "dualshock4" || PossibleCopy(pad)))
            {
                if (leftSource is not null && XInput(leftSource) != XInput(pad))
                {
                    copiedLeft = true;
                    CopiedFrom = leftSource;
                    leftSource = null;
                }
                else (leftSource, leftAt) = (pad, now);
            }
            if (prior is null || other is not null || asked is not null && pad.Model != asked) continue;
            bool Counts(Controller old) => asked is null || old.Model == asked;
            var button = pad.Buttons.FirstOrDefault(b => !Face(b) && !(copiedLeft && b == "left") &&
                !before.Any(old => Counts(old) && old.Buttons.Contains(b)));
            if (button is not null) other = new(button, pad);
            else if (Stick(pad) is string direction && !before.Any(old => Counts(old) && Stick(old) == direction))
                other = new(direction, pad, true);
        }

        // A release or unrelated poll cannot consume an expected copy. A new held source suppresses both halves.
        PadPress? matched = null;
        // A late delivery can still describe a timely press. Check the
        // device timestamps before releasing a deferred Xbox command.
        bool Pair(FacePair p)
        {
            bool firstXbox = XInput(p.Edge.Pad);
            var real = firstXbox ? native ?? heldNative : p.Edge;
            var copy = firstXbox ? p.Edge : xbox ?? heldXbox;
            if (real is not PadPress a || copy is not PadPress b || !Matches(a, b)) return false;
            if (now - p.At < CopyWindow) return true;
            var down = a.Button == "cross" ? a.Pad.CrossDownMs : a.Pad.CircleDownMs;
            return a.Model == "switch2" && down is >= 0 && CopyOf(down.Value, b);
        }
        int match = pairs.FindIndex(Pair);
        if (match >= 0)
        {
            var first = pairs[match];
            pairs.RemoveAt(match);
            bool expectNative = XInput(first.Edge.Pad);
            var second = expectNative ? native : xbox;
            if (first.Waiting || first.Requested is not null && first.Requested == asked && second?.Model == asked) matched = second;
            else CopiedFrom = first.Edge.Pad;
            if (expectNative) native = heldNative = null;
            else xbox = heldXbox = null;
        }

        Expire(now);
        WasQueued = ready.Count > 0;

        // A single-source edge may be actionable, already used, or ignored until the requested model reports.
        if ((native ?? heldNative) is PadPress realEdge && (xbox ?? heldXbox) is PadPress xboxEdge && Matches(realEdge, xboxEdge))
        {
            if (heldNative is not null || heldXbox is not null) native = xbox = null;
        }
        else
        {
            if (heldNative is PadPress initial) pairs.Add(new(initial, now));
            if (heldXbox is PadPress initialXbox) pairs.Add(new(initialXbox, now));
            if (native is PadPress edge) pairs.Add(new(edge, now, Requested: asked != edge.Model ? asked : null));
            if (xbox is PadPress raw)
            {
                bool defer = mixed && asked is null;
                pairs.Add(new(raw, now, defer, asked != raw.Model ? asked : null));
                if (defer) { repeating = null; xbox = null; }
            }
        }
        PadPress? action = other;
        if (native is PadPress device && (asked is null || asked == device.Model))
        {
            action = device;
        }
        else if (xbox is PadPress copy && asked is null or "xbox")
        {
            action = copy;
        }
        if ((matched ?? action) is PadPress press)
        {
            if (matched is null) CancelWaiting();
            repeating = press.Button is "up" or "down" or "left" or "right" or "scrollUp" or "scrollDown" ? press : null;
            next = now + 400;
            ready.Enqueue(press);
        }
        return ready.TryDequeue(out var result) ? result : null;
    }

    public PadPress? Repeat(long now)
    {
        Expire(now);
        if (ready.TryDequeue(out var press)) return press;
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
    KeyButton? assigning;
    PadNavigation.Target target;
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
        buttons.CancelQueued();
        navigation.ChangedPage();
        if (window.Current is { ShowsControllers: true } controls)
        {
            if (latest is not null) controls.Report(latest);
            else if (source is not null && program is null) controls.Report(null);
            else failed = false; // opening Controls is also a request to retry a failed feed
        }
    }

    bool CanRead => !window.IsDisposed && InFront() && !cards.Any(c => c.Port.Pads.Playing);

    // A click or keystroke can change the question or its selection while the port is silent.
    void CheckTarget()
    {
        var current = window.ActiveControl is KeyButton { Waiting: true } key ? key : null;
        if (current != assigning || buttons.Pending && target != navigation.CurrentTarget) buttons.CancelQueued();
        assigning = current;
    }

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

    public void Tick() => Tick(Environment.TickCount64);

    internal void Tick(long now)
    {
        if (!CanRead) { Leave(); return; }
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
        if (latest is null) Receive(Local(), false, now);
        CheckTarget();
        bool deferred = buttons.Pending;
        if (buttons.Repeat(now) is PadPress press)
        {
            if (deferred && latest is not null) window.Current?.Report(latest, press.Pad);
            if (!deferred || target == navigation.CurrentTarget) navigation.Press(press);
        }
        navigation.Refresh();
    }

    void FromPort(Controller[] report, CancellationToken stop)
    {
        if (stop.IsCancellationRequested) return;
        // Opening a page on the UI thread can take longer than the interval between the two reports.
        long at = Environment.TickCount64;
        window.BeginInvoke(() =>
        {
            if (!stop.IsCancellationRequested && active && CanRead) Receive(report, true, at);
        });
    }

    void Receive(Controller[] now, bool fromPort, long at)
    {
        if (fromPort)
        {
            if (latest is null) buttons.Reset();
            latest = now;
        }
        CheckTarget();
        bool clearing = window.ActiveControl is KeyButton { CanClear: true, Waiting: false, Keys.Length: > 0 };
        var press = buttons.Read(now, at, window.Current?.AskedModel, clearing);
        if (buttons.Pending) target = navigation.CurrentTarget;
        // On Controls, changing the displayed model reloads the settings and cancels the current edit.
        // Wait for the same decision as navigation before showing the controller in hand.
        if (fromPort && !buttons.Pending) window.Current?.Report(now, press?.Pad ?? buttons.CopiedFrom);
        if (press is PadPress key && (!buttons.WasQueued || target == navigation.CurrentTarget))
        {
            if (window.ActiveControl is KeyButton binding &&
                (binding.Waiting || binding.CanClear && key.Button == "left" && !key.Stick)) buttons.CancelQueued();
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
