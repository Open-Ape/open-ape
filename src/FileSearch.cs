using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace OpenApe;

enum FileKind { Disc, Zip, Folder }

sealed record FileEntry(string Name, string Detail, string Path, bool Enter = false)
{
    public override string ToString() => $"{Name}   {Detail}";
}

/// <summary>All drive, directory and file access runs off the UI thread. A suggestion is never a full disc check.</summary>
sealed class FileSearch(Game[] games)
{
    const int MostFiles = 50;
    // Wine presents mounted SD cards below these two directories as folder links.
    internal string MediaRoot { get; init; } = @"Z:\run\media";
    readonly EnumerationOptions media = new() { AttributesToSkip = FileAttributes.System | FileAttributes.Offline };
    readonly EnumerationOptions nearby = new() { AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System | FileAttributes.Offline };
    string? last;

    // Tests provide their own local roots.
    internal Func<IEnumerable<string>> Places = LocalPlaces;

    [DllImport("shell32")]
    static extern int SHGetKnownFolderPath(in Guid id, uint flags, nint token, out nint path);

    static string Downloads()
    {
        Guid id = new("374DE290-123F-4565-9164-39C4925E467B");
        if (SHGetKnownFolderPath(id, 0x4000, 0, out var path) < 0)
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        try { return Marshal.PtrToStringUni(path)!; }
        finally { Marshal.FreeCoTaskMem(path); }
    }

    static IEnumerable<string> LocalPlaces()
    {
        yield return Downloads();
        yield return @"Z:\home\deck";
        if (Environment.GetEnvironmentVariable("WINEHOMEDIR") is string wine && wine.StartsWith(@"\??\Z:\", StringComparison.OrdinalIgnoreCase))
            yield return wine[4..];
        if (Environment.GetEnvironmentVariable("HOME") is string home && home.StartsWith('/'))
            yield return @"Z:" + home.Replace('/', '\\');
        yield return @"Z:\run\media\deck";
        yield return @"Z:\run\media";
        yield return @"Z:\home";
        yield return Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolderOption.DoNotVerify);
        yield return Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments, Environment.SpecialFolderOption.DoNotVerify);
        foreach (var drive in DriveInfo.GetDrives()) yield return drive.Name;
    }

    static bool Local(string path) => Path.IsPathFullyQualified(path) && Path.GetPathRoot(path) is [_, ':', _] &&
        new DriveInfo(path[..3]).DriveType is DriveType.Fixed or DriveType.Removable or DriveType.Ram;

    public void Remember(string? directory) => last = directory;

    public IEnumerable<FileEntry> Roots(string? initial, bool manual = false)
    {
        foreach (string? path in Places().Prepend(initial).Prepend(last).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path)) continue;
            bool local = Local(path);
            if (!local && !manual) continue;
            bool drive = Path.GetPathRoot(path) == path;
            if (local && !drive && !Directory.Exists(path)) continue;
            string name = drive ? path : Path.GetFileName(path);
            yield return new FileEntry(name, drive ? "Drive" : path, path, true);
        }
    }

    static bool Wanted(string file, FileKind kind) => kind != FileKind.Folder &&
        Path.GetExtension(file).Equals(kind == FileKind.Disc ? ".iso" : ".zip", StringComparison.OrdinalIgnoreCase);

    static bool Likely(string path)
    {
        string folder = Path.GetFileName(path).ToLowerInvariant().Replace(" ", "");
        return folder is "roms" or "ps2" or "playstation2" or "iso" or "isos" or "games" or "emulation" or "downloads" or "mods";
    }

    public async Task<FileEntry[]> Suggest(FileKind kind, string? initial, CancellationToken stop)
    {
        // A sleeping drive can outlast the search. Keep the files found before it.
        var found = new ConcurrentQueue<FileEntry>();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        var token = limit.Token;
        try
        {
            return await Task.Run(() => Find(kind, Roots(initial), token, found), token).WaitAsync(TimeSpan.FromSeconds(3), stop);
        }
        catch (TimeoutException) { limit.Cancel(); return found.ToArray(); }
    }

    public FileEntry[] Find(FileKind kind, IEnumerable<FileEntry> roots, CancellationToken stop, ConcurrentQueue<FileEntry>? files = null)
    {
        files ??= new();
        var time = Stopwatch.StartNew();
        using var places = roots.GetEnumerator();
        var pending = new Queue<(string Path, int Depth)>();
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool Done() => stop.IsCancellationRequested || time.ElapsedMilliseconds > 1600 || files.Count >= MostFiles;
        while (visited.Count < 80 && !Done())
        {
            if (!pending.TryDequeue(out var folder))
            {
                if (!places.MoveNext() || Done()) break;
                folder = (places.Current.Path, 0);
            }
            if (!visited.Add(folder.Path) || !Local(folder.Path)) continue;
            try
            {
                // Even a remembered place can be inside a shortcut chosen by hand.
                bool mounts = folder.Path.Equals(MediaRoot, StringComparison.OrdinalIgnoreCase)
                    || folder.Path.Equals(Path.Combine(MediaRoot, "deck"), StringComparison.OrdinalIgnoreCase);
                if (folder.Depth == 0 && !mounts && Linked(folder.Path)) continue;
                foreach (var file in new DirectoryInfo(folder.Path).EnumerateFileSystemInfos("*", mounts ? media : nearby).Take(1000))
                {
                    if (Done()) break;
                    if (file is DirectoryInfo)
                    {
                        if (folder.Depth < 4 && (mounts || Likely(file.Name)))
                            pending.Enqueue((file.FullName, folder.Depth + 1));
                    }
                    else if (!file.Attributes.HasFlag(FileAttributes.ReparsePoint) && Wanted(file.Name, kind))
                    {
                        var image = kind == FileKind.Disc ? DiscImage.Read(file.FullName, games) : null;
                        string detail = image is { State: DiscState.Recognised } ? $"{image.Disc!.Name}    ·    " : "";
                        files.Enqueue(new FileEntry(file.Name, detail + folder.Path, file.FullName));
                    }
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // an empty card reader, protected folder, etc.
        }
        return [.. files];
    }

    static bool Linked(string path)
    {
        for (var here = new DirectoryInfo(path); here is not null; here = here.Parent)
            if (here.Attributes.HasFlag(FileAttributes.ReparsePoint)) return true;
        return false;
    }

    public FileEntry[] Inside(string folder, FileKind kind, CancellationToken stop)
    {
        var entries = new List<FileEntry>();
        stop.ThrowIfCancellationRequested();
        var manual = new EnumerationOptions { AttributesToSkip = FileAttributes.System };
        foreach (var file in new DirectoryInfo(folder).EnumerateFileSystemInfos("*", manual))
        {
            stop.ThrowIfCancellationRequested();
            if (file is DirectoryInfo) entries.Add(new FileEntry(file.Name, "Folder", file.FullName, true));
            else if (Wanted(file.Name, kind)) entries.Add(new FileEntry(file.Name, kind == FileKind.Disc ? "Disc image" : "Zip file", file.FullName));
        }
        return [.. entries.OrderBy(e => !e.Enter).ThenBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase)];
    }
}
