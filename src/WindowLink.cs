using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace OpenApe;

/// <summary>Pass a second start (including a dropped file) to the existing window for this home and Windows session.</summary>
static class WindowLink
{
    const int Timeout = 3000;
    const PipeOptions Options = PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly;

    static string Name(string home)
    {
        string path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(home)).ToUpperInvariant();
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        return $"Open-Ape-{process.SessionId}-{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path)))}";
    }

    public static NamedPipeServerStream? Listen(string home)
    {
        try { return new(Name(home), PipeDirection.InOut, 1, PipeTransmissionMode.Byte, Options | PipeOptions.FirstPipeInstance); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    [DllImport("kernel32")]
    static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out int process);
    [DllImport("kernel32")]
    static extern bool DisconnectNamedPipe(SafePipeHandle pipe);
    [DllImport("user32")]
    static extern bool AllowSetForegroundWindow(int process);

    public static async Task<bool> SendAsync(string home, string? file, int timeout = Timeout)
    {
        using var wait = new CancellationTokenSource(timeout);
        try
        {
            using var client = new NamedPipeClientStream(".", Name(home), PipeDirection.InOut, Options);
            await client.ConnectAsync(wait.Token).ConfigureAwait(false);
            if (GetNamedPipeServerProcessId(client.SafePipeHandle, out int process) && process != Environment.ProcessId)
                AllowSetForegroundWindow(process);
            await client.WriteAsync(Encoding.UTF8.GetBytes(file + "\n"), wait.Token).ConfigureAwait(false);
            return await client.ReadAsync(new byte[1], wait.Token).ConfigureAwait(false) == 1;
        }
        catch (Exception e) when (e is OperationCanceledException or IOException or UnauthorizedAccessException or EntryPointNotFoundException) { return false; }
    }

    // Await on the window thread. Only a responsive window can acknowledge the request.
    public static async Task ReceiveAsync(NamedPipeServerStream server, Action<string?> show, CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await server.WaitForConnectionAsync(stop);
                try
                {
                    using var wait = CancellationTokenSource.CreateLinkedTokenSource(stop);
                    wait.CancelAfter(Timeout);
                    using var reader = new StreamReader(server, leaveOpen: true);
                    if (await reader.ReadLineAsync(wait.Token) is not string file || stop.IsCancellationRequested) continue;
                    server.WriteByte(1);
                    show(file == "" ? null : file);
                }
                finally { server.Disconnect(); }
            }
            catch (OperationCanceledException) { }
            catch (IOException)
            {
                // Another start has come and gone before this window was there. Windows then refuses every further wait until the pipe is
                // cut off, and NamedPipeServerStream.Disconnect does not do that for a client that it has never seen.
                DisconnectNamedPipe(server.SafePipeHandle);
                await Task.Delay(100);  // whatever else is wrong, the window stays alive
            }
        }
    }
}
