using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace OpenApe;

/// <summary>Shared rules for writing settings, versions, mods and saves on Windows.</summary>
static class Files
{
    // The menu of a running game writes what is new into this other file first, and as long as somebody has it open, nobody else can
    // (replace_file in platform/settings.cpp there). So only one of the two changes the settings at a time. A leftover does not matter.
    internal static FileStream TakeTurn(string file, string inUse = "The settings are being saved by another program at the moment.", string advice = "Try again.")
    {
        string path = file + ".saving";
        try { return Patiently(Acquire); }
        catch (IOException e) when (IsInUse(e)) { throw new Trouble(inUse, advice, e); }

        FileStream Acquire()
        {
            if (IsLink(path)) throw new Trouble($"The temporary file {path} is a link.",
                "Move the link out of the folder and try again. Leave the file it points to in place.");
            return OpenAlone(path);
        }
    }

    // One handle makes the file or opens what an interrupted save has left, keeps everybody else out, and removes the file when it closes.
    // Never delete it by its name: the game closes its finished file and then gives it the name of the settings. A deletion that falls
    // between the two follows the file, and the settings are gone. If a link has just taken the name, the link itself is opened, not its target.
    static FileStream OpenAlone(string path)
    {
        const uint write = 0x40000000, delete = 0x10000, openAlways = 4, linkItself = 0x200000, deleteOnClose = 0x4000000;
        string full = Path.GetFullPath(path);
        // Without this mark Windows takes no name of 260 letters or more.
        if (full.Length >= 260 && !full.StartsWith(@"\\?\")) full = full.StartsWith(@"\\") ? @"\\?\UNC" + full[1..] : @"\\?\" + full;
        var handle = CreateFileW(full, write | delete, 0, 0, openAlways, linkItself | deleteOnClose, 0);
        int code = Marshal.GetLastPInvokeError();
        if (!handle.IsInvalid) return new(handle, FileAccess.Write, 1);
        string text = $"{Marshal.GetPInvokeErrorMessage(code)} ({path})";
        throw code switch
        {
            3 => new DirectoryNotFoundException(text),
            5 => new UnauthorizedAccessException(text),
            _ => new IOException(text, unchecked((int)0x80070000) | code),
        };
    }

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true, CharSet = CharSet.Unicode)]
    static extern SafeFileHandle CreateFileW(string name, uint access, uint share, nint security, uint creation, uint flags, nint template);

    internal static bool IsInUse(Exception e) => (e.HResult & 0xFFFF) is 32 or 33;

    // Short waits for the game's settings writer. Renaming whole folders and checking new programs can take a scanner longer.
    internal static T Patiently<T>(Func<T> action, bool installing = false)
    {
        for (int tries = 1; ; tries++)
            try { return action(); }
            catch (Exception e) when (tries < (installing ? 15 : 25) && (e is UnauthorizedAccessException ||
                (installing ? e is IOException and not (FileNotFoundException or DirectoryNotFoundException) : IsInUse(e))))
            {
                Thread.Sleep(installing ? 200 : 20);
            }
    }

    internal static void Patiently(Action action) => Patiently(() => { action(); return true; }, installing: true);

    // Write under the caller's lock. Flush the new file before replacing the old one, and never write through a link.
    public static void Replace(string file, byte[] bytes)
    {
        string fresh = file + ".new";
        File.Delete(fresh);
        try
        {
            using (var output = new FileStream(fresh, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                output.Write(bytes);
                output.Flush(flushToDisk: true);
            }
            Patiently(() => { File.Move(fresh, file, overwrite: true); return true; });
        }
        finally { File.Delete(fresh); }
    }

    public static void Move(string from, string to)
    {
        try { Patiently(() => Directory.Move(from, to)); }
        catch (IOException e) when (IsInUse(e) || Trouble.Code(e) == 5) { throw Trouble.WithFiles(e, from); }
    }

    // If Windows refuses the second rename, put the first folder back. The same step works after an interrupted update.
    public static void Exchange(string fresh, string place, string kept)
    {
        bool replacing = Directory.Exists(place);
        if (replacing) Move(place, kept);
        try { Move(fresh, place); }
        catch
        {
            if (replacing) Restore(kept, place);
            throw;
        }
    }

    public static void Restore(string kept, string place)
    {
        if (Directory.Exists(kept) && !Path.Exists(place)) Move(kept, place);
    }

    public static bool IsLink(string path)
    {
        try { return Path.Exists(path) && File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint); }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return false; }  // it has gone between the two questions
    }

    /// <summary>Whether so much fits on the drive of this folder.</summary>
    public static void CheckSpace(string folder, long bytes)
    {
        const long reserve = 16 << 20;
        long free;
        try { free = new DriveInfo(Path.GetFullPath(folder)).AvailableFreeSpace; }
        catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException) { return; }  // a folder in the network says so itself
        if (free < bytes + reserve) throw Trouble.NoSpace(folder, bytes + reserve);
    }

    /// <summary>Deletes a folder with everything in it, but never what a link in it leads to.</summary>
    /// <returns>Whether it is gone.</returns>
    internal static bool Delete(string folder)
    {
        for (bool isSecond = false; ; isSecond = true)
            try
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
                return true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (isSecond || !MakeWritable(folder)) return false;
            }
    }

    // Windows attributes belong to the file, including every other hard link.
    // FILE_STANDARD_INFO has two LARGE_INTEGER sizes and then the count of names.
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Explicit, Size = 24)]
    struct StandardInfo
    {
        [System.Runtime.InteropServices.FieldOffset(16)] public uint Names;
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", ExactSpelling = true)]
    static extern bool GetFileInformationByHandleEx(Microsoft.Win32.SafeHandles.SafeFileHandle file, int infoClass,
        out StandardInfo info, uint size);

    // Windows deletes no read-only file, and git for one makes such files.
    static bool MakeWritable(string folder)
    {
        try
        {
            var here = new DirectoryInfo(folder);
            if (here.Attributes.HasFlag(FileAttributes.ReparsePoint)) return false;
            here.Attributes &= ~FileAttributes.ReadOnly;
            foreach (var entry in here.EnumerateFileSystemInfos())
            {
                if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
                if (entry is DirectoryInfo) MakeWritable(entry.FullName);
                else if (entry.Attributes.HasFlag(FileAttributes.ReadOnly))
                {
                    using var file = File.OpenHandle(entry.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    if (GetFileInformationByHandleEx(file, 1, out var info, 24) && info.Names == 1)
                        entry.Attributes &= ~FileAttributes.ReadOnly;
                }
            }
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}
