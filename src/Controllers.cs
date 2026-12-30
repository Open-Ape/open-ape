using System.Drawing.Drawing2D;
using System.Text.Json;

namespace OpenApe;

/// <summary>A controller as the port sees it: what is pressed, and where the sticks and triggers are, before any setting changes that.</summary>
sealed record Controller(string Id, string Name, string Model, string Connection, string SameAs, string[] Buttons, int[] Left, int[] Right, byte L2, byte R2)
{
    // Optional on the live feed. These times share the port's clock, not the launcher's.
    public long? CrossDownMs { get; init; }
    public long? CircleDownMs { get; init; }
    public bool Steam { get; init; }

    // The name comes from the device itself, so it can be anything.
    public string Kind => string.Concat(Name.Where(c => !char.IsControl(c))).Trim() is { Length: > 0 } name ? name : "Controller";

    public string Way => Connection switch { "usb" => " (USB)", "bluetooth" => " (Bluetooth)", _ => "" };

    /// <summary>Whether a button is pressed or a stick is half on its way, which is also when the port gives a controller to a player.</summary>
    public bool IsUsed => Buttons.Length > 0 || Left.Concat(Right).Any(v => Math.Abs(v - 128) >= 64);

    public bool Valid => Setting.IsId(Id) && SettingList.Token(Model) && Name.Length <= 256 && Buttons.Length <= 64 && Buttons.All(SettingList.Token) &&
        Left is [>= 0 and <= 255, >= 0 and <= 255] && Right is [>= 0 and <= 255, >= 0 and <= 255];

    /// <summary>What to call a model. A newer port may know more of them.</summary>
    public static string NameOf(string model) => model switch
    {
        "dualsense" => "DualSense", "dualshock4" => "DualShock 4", "xbox" => "Xbox controller", "switch2" => "Switch 2 Pro Controller",
        "other" => "Other controllers", _ => model,
    };

    /// <summary>What to call a controller that is not here now. Its identifier begins with the model: dualsense:123.</summary>
    public static string NameFrom(string id) => id.Split(':')[0] is "dualsense" or "dualshock4" or "xbox" or "switch2" ? NameOf(id.Split(':')[0]) : "Chosen controller";

    /// <summary>
    /// Whether a model has this button, as far as the port can see it (buttons_of in platform/layout.cpp there). A model that only a newer
    /// port knows may have any.
    /// </summary>
    public static bool Has(string model, string button) => (model, button) switch
    {
        ("dualsense" or "dualshock4" or "switch2", "home") or ("dualsense" or "dualshock4", "touchpad") or ("dualsense", "mute") or ("switch2", "c" or "gl" or "gr") => true,
        ("dualsense" or "dualshock4" or "switch2" or "xbox" or "other", "home" or "touchpad" or "mute" or "c" or "gl" or "gr") => false,
        _ => true,
    };
}

sealed record ControllerReport(Controller[] Controllers)
{
    public static Controller[] Read(string text)
    {
        var report = JsonSerializer.Deserialize<ControllerReport>(text, PortAnswers.Json);
        if (report is null || report.Controllers.Length > 64 || report.Controllers.Any(c => c is null || !c.Valid)) throw new JsonException();
        // With its cable plugged in and by radio as well, a controller is there twice. The port names the one of the two that it does not use.
        return [.. report.Controllers.Where(c => c.SameAs == "").DistinctBy(c => c.Id)];
    }
}

/// <summary>Where the sticks and triggers of a controller are at the moment.</summary>
sealed class LiveSticks : Control
{
    Controller? pad;
    int dead;
    string left = "", right = "";

    public LiveSticks()
    {
        AccessibleName = "Live sticks";
        AccessibleRole = AccessibleRole.Graphic;
        DoubleBuffered = true;
        TabStop = false;
        Anchor = AnchorStyles.Left | AnchorStyles.Right;
    }

    /// <param name="ring">Within this distance from the middle, which is 128 steps from the edge, the game does nothing.</param>
    /// <param name="point">From here on, of 255, a trigger counts as pressed.</param>
    public void Update(Controller? report, int ring, int point)
    {
        (pad, dead) = (report, ring);
        (left, right) = pad is null ? ("", "") : (Words("Left", "l2", pad.L2), Words("Right", "r2", pad.R2));
        AccessibleDescription = pad is null ? "" : $"{left}, at {pad.Left[0]}, {pad.Left[1]}. {right}, at {pad.Right[0]}, {pad.Right[1]}.";
        Invalidate();

        string Words(string side, string name, int pulled) =>
            $"{side} · {KeyNames.OfButtons(name, pad.Model)} {Setting.OfTrigger(pulled)}%{(pulled >= point ? ", pressed" : "")}";
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (pad is null) return;
        var canvas = e.Graphics;
        canvas.SmoothingMode = SmoothingMode.AntiAlias;
        int textHeight = Font.Height + 2;
        float radius = Math.Max(4, Math.Min(Width / 4, (Height - textHeight) / 2) - 5);
        using var edge = new Pen(ForeColor, LogicalToDeviceUnits(1));
        using var dotted = new Pen(ForeColor, LogicalToDeviceUnits(1)) { DashStyle = DashStyle.Dot };
        using var fill = new SolidBrush(SystemColors.Highlight);
        Draw(0, pad.Left, left);
        Draw(Width / 2, pad.Right, right);

        void Draw(int from, int[] stick, string words)
        {
            float x = from + Width / 4f, y = radius + 3;
            Circle(edge, x, y, radius);
            Circle(dotted, x, y, radius * dead / 128);
            float dot = Math.Max(3, radius / 9), a = x + (stick[0] - 128) * radius / 128, b = y + (stick[1] - 128) * radius / 128;
            canvas.FillEllipse(fill, a - dot, b - dot, 2 * dot, 2 * dot);
            Circle(edge, a, b, dot);
            TextRenderer.DrawText(canvas, words, Font, new Rectangle(from, Height - textHeight, Width / 2, textHeight), ForeColor, TextFormatFlags.HorizontalCenter);
        }

        void Circle(Pen pen, float x, float y, float size) => canvas.DrawEllipse(pen, x - size, y - size, 2 * size, 2 * size);
    }
}
