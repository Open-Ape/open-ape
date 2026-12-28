namespace OpenApe;

/// <summary>Shared rules for writing settings, versions, mods and saves on Windows.</summary>
static class Files
{
    // The menu of a running game writes what is new into this other file first, and as long as somebody has it open, nobody else can
    // (replace_file in platform/settings.cpp there). So only one of the two changes the settings at a time. A leftover does not matter.
    internal static FileStream TakeTurn(string file, string inUse = "The settings are being saved by another program at the moment.", string advice = "Try again.")
    {
        try { return Patiently(() => new FileStream(file + ".saving", FileMode.OpenOrCreate, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose)); }
        catch (IOException e) when (IsInUse(e)) { throw new Trouble(inUse, advice, e); }
    }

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

    // Windows deletes no read-only file, and git for one makes such files.
    static bool MakeWritable(string folder)
    {
        try
        {
            var here = new DirectoryInfo(folder);
            here.Attributes &= ~FileAttributes.ReadOnly;
            foreach (var entry in here.LinkTarget is null ? here.EnumerateFileSystemInfos() : [])
                if (entry is DirectoryInfo) MakeWritable(entry.FullName);
                else if (entry.Attributes.HasFlag(FileAttributes.ReadOnly)) entry.Attributes &= ~FileAttributes.ReadOnly;
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}
