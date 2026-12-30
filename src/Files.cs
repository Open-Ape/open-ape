namespace OpenApe;

/// <summary>Shared rules for writing settings, versions, mods and saves on Windows.</summary>
static class Files
{
    // The menu of a running game writes what is new into this other file first, and as long as somebody has it open, nobody else can
    // (replace_file in platform/settings.cpp there). So only one of the two changes the settings at a time. A leftover does not matter.
    internal static FileStream TakeTurn(string file, string inUse = "The settings are being saved by another program at the moment.", string advice = "Try again.")
    {
        string path = file + ".saving";
        // A competing creator can win between the attribute check and CreateNew.
        // Treat that short race like sharing a lock that is already held.
        try { return Patiently(Acquire, creatingLock: true); }
        catch (IOException e) when (IsInUse(e) || Trouble.Code(e) is 80 or 183) { throw new Trouble(inUse, advice, e); }

        FileStream Acquire()
        {
            if (IsLink(path)) throw new Trouble($"The temporary file {path} is a link.",
                "Move the link out of the folder and try again. Leave the file it points to in place.");
            // A stale regular file can be left by an interrupted save. Require exclusive access
            // to its contents and unlink the name itself. Only our newly created file may get
            // DeleteOnClose, which otherwise follows a file link and deletes its target.
            if (File.Exists(path))
                try
                {
                    using var stale = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.Delete);
                    File.Delete(path);
                }
                catch (FileNotFoundException) { }
            return new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
        }
    }

    internal static bool IsInUse(Exception e) => (e.HResult & 0xFFFF) is 32 or 33;

    // Short waits for the game's settings writer. Renaming whole folders and checking new programs can take a scanner longer.
    internal static T Patiently<T>(Func<T> action, bool installing = false, bool creatingLock = false)
    {
        for (int tries = 1; ; tries++)
            try { return action(); }
            catch (Exception e) when (tries < (installing ? 15 : 25) && (e is UnauthorizedAccessException ||
                (installing ? e is IOException and not (FileNotFoundException or DirectoryNotFoundException) : IsInUse(e)) ||
                (creatingLock && e is IOException && Trouble.Code(e) is 2 or 80 or 183)))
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

    public static bool IsLink(string path) => Path.Exists(path) && File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint);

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
