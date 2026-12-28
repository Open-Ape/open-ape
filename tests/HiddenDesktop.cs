using System.ComponentModel;
using System.Runtime.InteropServices;

namespace OpenApe.Tests;

/// <summary>
/// Runs a window on a desktop that no screen shows. Whoever works on this PC sees nothing of it, and it takes no focus and no key
/// away from anybody.
/// </summary>
static class HiddenDesktop
{
    /// <summary>Shows the window, does what the script says on the window's own thread, and closes it.</summary>
    public static void Run(Func<Form> make, Func<Form, Task> script, SystemColorMode colors = SystemColorMode.Dark, bool dpi96 = false)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            const uint everything = 0x10000000;
            nint desktop = CreateDesktopW($"open-ape-test-{Guid.NewGuid():N}", null, 0, 0, everything, 0);
            try
            {
                // Before the first window of this thread, or Windows refuses. A thread for windows has a hidden one from its first
                // moment on, so it becomes one only now.
                if (desktop == 0 || !SetThreadDesktop(desktop)) throw new Win32Exception();
                Thread.CurrentThread.SetApartmentState(ApartmentState.Unknown);
                Thread.CurrentThread.SetApartmentState(ApartmentState.STA);
                Application.SetHighDpiMode(dpi96 ? HighDpiMode.DpiUnaware : HighDpiMode.PerMonitorV2);
                if (dpi96) Assert.AreNotEqual((nint)0, SetThreadDpiAwarenessContext(-1));
                Application.EnableVisualStyles();
                Application.SetColorMode(colors);
                using var window = make();
                if (window is MainWindow launcher)
                {
                    // No real device, even if the owner has one connected on the visible desktop.
                    launcher.Pads.Local = () => [];
                    launcher.Pads.InFront = () => launcher.ContainsFocus && launcher.Enabled;
                }
                window.Shown += async (_, _) =>
                {
                    try { await script(window); }
                    catch (Exception e) { failure = e; }
                    window.Close();
                };
                Application.Run(window);
            }
            catch (Exception e) { failure ??= e; }
            finally { if (desktop != 0) CloseDesktop(desktop); }
        });
        thread.Start();
        thread.Join();
        if (failure is not null) throw new Exception(failure.Message, failure);
    }

    [DllImport("user32", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern nint CreateDesktopW(string name, string? device, nint mode, int flags, uint access, nint attributes);

    [DllImport("user32", SetLastError = true)]
    static extern bool SetThreadDesktop(nint desktop);

    [DllImport("user32")]
    static extern nint SetThreadDpiAwarenessContext(nint context);

    [DllImport("user32")]
    static extern bool CloseDesktop(nint desktop);
}
