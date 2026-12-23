using System.Runtime.InteropServices;

namespace OpenApe;

/// <summary>The graphics cards of this PC by their names, as the port sees them too.</summary>
static class GraphicsCard
{
    public static string[] Names()
    {
        var names = new List<string>();
        var device = new Device { Size = Marshal.SizeOf<Device>() };
        for (uint i = 0; EnumDisplayDevicesW(null, i, ref device, 0); i++)
            if (device.Id.StartsWith("PCI\\", StringComparison.OrdinalIgnoreCase)) names.Add(device.Name);  // the others are only programs
        return [.. names.Distinct()];
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct Device
    {
        public int Size;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Output;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Name;
        public int State;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Id;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Key;
    }

    [DllImport("user32", CharSet = CharSet.Unicode)]
    static extern bool EnumDisplayDevicesW(string? device, uint index, ref Device found, uint flags);
}
