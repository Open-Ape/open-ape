using System.Runtime.InteropServices;

namespace OpenApe;

/// <summary>Before a port is available. Steam Input presents a Deck as an Xbox controller.</summary>
static class PadDevices
{
    [StructLayout(LayoutKind.Sequential)]
    internal struct State
    {
        public uint Packet;
        public ushort Buttons;
        public byte LeftTrigger, RightTrigger;
        public short X, Y, RX, RY;
    }

    // JOYCAPSW. WinMM writes the complete structure. We only need its manufacturer and product.
    [StructLayout(LayoutKind.Explicit, Size = 728)]
    struct Capabilities
    {
        [FieldOffset(0)] public ushort Vendor;
        [FieldOffset(2)] public ushort Product;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct JoyInfo
    {
        public uint Size, Flags, X, Y, Z, R, U, V, Buttons, ButtonNumber, Pov, Reserved1, Reserved2;
    }

    [DllImport("xinput1_4.dll")]
    static extern uint XInputGetState(uint player, out State state);

    static readonly string[] Xbox =
        ["up", "down", "left", "right", "start", "select", "l3", "r3", "l1", "r1", "", "", "cross", "circle", "square", "triangle"];
    static readonly string[] Sony = ["square", "cross", "circle", "triangle", "l1", "r1", "l2", "r2", "select", "start", "l3", "r3", "home", "touchpad"];
    static readonly string[] Nintendo = ["square", "cross", "circle", "triangle", "l1", "r1", "l2", "r2", "select", "start", "l3", "r3"];

    static readonly string[] SwitchPro = ["cross", "circle", "square", "triangle", .. Nintendo[4..]];

    internal static IEnumerable<string> JoyButtons(ushort vendor, ushort product, uint bits) =>
        Down(bits, (vendor, product) switch { (0x054c, _) => Sony, (0x057e, 0x2009) => SwitchPro, _ => Nintendo });

    static IEnumerable<string> Down(uint bits, string[] names) =>
        names.Where((name, i) => name != "" && (bits & (1u << i)) != 0);

    public static Controller XboxPad(uint i, State state) => new($"xbox:{i}", "Xbox controller", "xbox", "other", "",
        [.. Down(state.Buttons, Xbox)], [(state.X + 32768) >> 8, (32767 - state.Y) >> 8],
        [(state.RX + 32768) >> 8, (32767 - state.RY) >> 8], state.LeftTrigger, state.RightTrigger);

    // Some drivers take several milliseconds for an empty slot. Look for new devices only twice a second.
    static long poll;
    static readonly bool[] present = new bool[4];
    static readonly Dictionary<uint, (ushort Vendor, ushort Product)> others = [];
    static bool xinput = true;

    public static Controller[] Read()
    {
        var pads = new List<Controller>();
        long now = Environment.TickCount64;
        bool discover = now >= poll;
        if (discover) poll = now + 500;
        if (xinput)
            try
            {
                for (uint i = 0; i < present.Length; i++)
                    if (discover || present[i])
                    {
                        present[i] = XInputGetState(i, out var state) == 0;
                        if (present[i]) pads.Add(XboxPad(i, state));
                    }
            }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { xinput = false; }
        bool hasXInput = pads.Count > 0;
        if (discover)
        {
            others.Clear();
            for (uint i = 0; i < Math.Min(16, joyGetNumDevs()); i++)
            {
                if (joyGetDevCapsW(i, out var caps, (uint)Marshal.SizeOf<Capabilities>()) == 0 && caps.Vendor is 0x054c or 0x057e)
                    others.Add(i, (caps.Vendor, caps.Product));
            }
        }
        foreach (var (i, caps) in others)
        {
            // Keep the native Pro report alongside XInput. Only it can distinguish a translation by letter.
            if (hasXInput && caps is not (0x057e, 0x2009 or 0x2069)) continue;
            var joy = new JoyInfo { Size = (uint)Marshal.SizeOf<JoyInfo>(), Flags = 0xff }; // JOY_RETURNALL
            if (joyGetPosEx(i, ref joy) != 0) continue;
            string model = caps.Vendor == 0x054c ? "dualshock4" : "switch2";
            var buttons = JoyButtons(caps.Vendor, caps.Product, joy.Buttons).ToList();
            if (joy.Pov < 36000)
            {
                uint hat = (joy.Pov + 2250) / 4500 % 8;
                if (hat is 7 or 0 or 1) buttons.Add("up");
                if (hat is 1 or 2 or 3) buttons.Add("right");
                if (hat is 3 or 4 or 5) buttons.Add("down");
                if (hat is 5 or 6 or 7) buttons.Add("left");
            }
            static int Axis(uint value) => (int)(value >> 8);
            pads.Add(new Controller($"joy:{i}", Controller.NameOf(model), model, "", "", [.. buttons],
                [Axis(joy.X), Axis(joy.Y)], [Axis(joy.Z), Axis(joy.R)], 0, 0));
        }
        return [.. pads];
    }

    [DllImport("winmm.dll")]
    static extern uint joyGetNumDevs();
    [DllImport("winmm.dll")]
    static extern uint joyGetDevCapsW(nuint device, out Capabilities caps, uint size);
    [DllImport("winmm.dll")]
    static extern uint joyGetPosEx(uint device, ref JoyInfo data);
}
