using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;

namespace OpenApe;

/// <summary>Short questions for the installed program. It answers in lines of JSON, opens no window and starts no game.</summary>
static class PortAnswers
{
    public const string Settings = "--settings-list", Controllers = "--controllers", Mods = "--check-mods";

    // How many this launcher is asking. They begin and end on other threads than the window's.
    static int asking;
    static CancellationTokenSource forAll = new();

    /// <summary>
    /// Whether this process of the port only answers a question, so that it is no running game. Its command line says so from its
    /// first moment on, and also if another launcher has asked. One that is just ending says nothing any more, and is no game either.
    /// </summary>
    public static bool IsQuestion(Process process)
    {
        var answer = new byte[16 + ushort.MaxValue + 1];  // the length of the text in the first two bytes, and the text behind the first 16
        if (NtQueryInformationProcess(process.SafeHandle, 60, answer, answer.Length, out _) < 0) return true;
        string line = Encoding.Unicode.GetString(answer, 16, BitConverter.ToUInt16(answer));
        return new[] { Settings, Controllers, Mods }.Any(option => line.EndsWith($" {option} json", StringComparison.Ordinal));
    }

    [DllImport("ntdll")]
    static extern int NtQueryInformationProcess(SafeProcessHandle process, int what, byte[] answer, int size, out int needed);

    /// <summary>Waits a moment for the end of all of them, once nobody wants their answers any more. One that hangs would otherwise go on without the launcher.</summary>
    public static void WaitForEnd() => SpinWait.SpinUntil(() => Volatile.Read(ref asking) == 0, TimeSpan.FromSeconds(2));

    /// <summary>Ends all questions, because the program that answers them is about to go. Not for the window's thread.</summary>
    public static void EndAll()
    {
        Interlocked.Exchange(ref forAll, new()).Cancel();
        WaitForEnd();
    }

    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower, RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true,
    };

    /// <summary>A virus scanner can look at a program for seconds before it lets it start for the first time.</summary>
    public static TimeSpan Longest { get; set; } = TimeSpan.FromSeconds(15);

    /// <summary>What an answer about mods can have at most, in characters. A single line can take all of it.</summary>
    public const int MostText = 16 << 20;

    /// <summary>
    /// Gives each line of the answer to <paramref name="receive"/>, on a thread of its own. The answer to --controllers goes on until
    /// <paramref name="stop"/>. The one about mods comes when the port has read all of them, and nobody knows how long that takes.
    /// </summary>
    /// <returns>Whether that was a complete answer. A program that is slow, talks nonsense or is ended by somebody gives none.</returns>
    public static Task<bool> ReadAsync(string program, string option, Func<string, Task> receive, CancellationToken stop) =>
        ReadAsync(new ProcessStartInfo(program) { WorkingDirectory = Path.GetDirectoryName(program) }, option, receive, stop);

    public static Task<bool> ReadAsync(ProcessStartInfo start, string option, Func<string, Task> receive, CancellationToken stop)
    {
        var generation = forAll.Token;
        return Task.Run(() => ReadLines(start, option, receive, stop, generation));
    }

    static async Task<bool> ReadLines(ProcessStartInfo start, string option, Func<string, Task> receive, CancellationToken stop, CancellationToken generation)
    {
        start.ArgumentList.Add(option);
        start.ArgumentList.Add("json");
        start.UseShellExecute = false;
        start.CreateNoWindow = true;
        start.RedirectStandardOutput = start.RedirectStandardInput = true;
        start.StandardOutputEncoding = new UTF8Encoding(false, true);
        using var process = new Process { StartInfo = start };
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop, generation);
        bool mods = option == Mods;
        Interlocked.Increment(ref asking);  // first of all, so that EndAll either is seen here or waits for this one
        try
        {
            if (timeout.IsCancellationRequested || !process.Start()) return false;
            try
            {
                if (!mods) timeout.CancelAfter(Longest);
                var output = process.StandardOutput;
                var buffer = new char[256 * 1024];
                int used = 0, count = 0;
                while (true)
                {
                    if (used == buffer.Length)
                    {
                        if (!mods || used > MostText) return false;
                        Array.Resize(ref buffer, 2 * used);
                    }
                    int read = await output.ReadAsync(buffer, used, buffer.Length - used).WaitAsync(timeout.Token);
                    if (read == 0)
                    {
                        if (used > 0) { await receive(new string(buffer, 0, used)); count++; }
                        await process.WaitForExitAsync(timeout.Token);
                        return (mods ? count > 0 : count == 1) && process.ExitCode == 0;
                    }
                    int from = 0;
                    for (int i = used; i < used + read; i++)
                    {
                        if (buffer[i] != '\n') continue;
                        if (option == Controllers) timeout.CancelAfter(Timeout.Infinite);
                        else if (!mods && count != 0) return false;
                        await receive(new string(buffer, from, i - from));
                        count++;
                        from = i + 1;
                    }
                    used += read - from;
                    if (from > 0) Array.Copy(buffer, from, buffer, 0, used);
                }
            }
            finally { End(process); }
        }
        catch (Exception e) when (e is Win32Exception or IOException or OperationCanceledException or JsonException
            or InvalidOperationException or InvalidDataException or DecoderFallbackException or UnauthorizedAccessException) { return false; }
        finally { Interlocked.Decrement(ref asking); }
    }

    // The end of its input asks the program to end.
    static void End(Process process)
    {
        process.StandardInput.Close();
        if (!process.WaitForExit(750))
            try { process.Kill(); }
            catch (Exception e) when (e is Win32Exception or InvalidOperationException) { }  // it has ended just now
        process.WaitForExit();
        process.StandardOutput.Dispose();  // whoever has read from it has to close it
    }
}
