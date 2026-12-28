namespace OpenApe;

/// <summary>
/// Copies folders of the player. All of them are looked at before the first byte is written: how much they need, and where their links
/// lead. So a folder can also be copied into one that lies in it.
/// </summary>
sealed class FolderCopy
{
    const int Deepest = 16;  // folders inside one another. The port goes as far with its copies of the saves

    readonly List<string> folders = [];
    readonly List<(string From, string To, bool IsSave)> files = [];
    long size;

    /// <summary>Whether a mod has a link in it. It is not copied: the port does not run such a mod, and the link could lead to a whole drive.</summary>
    public bool LeftOutLinks { get; private set; }

    /// <summary>A link counts as what it leads to, as it does for the game.</summary>
    public void AddSaves(string from, string to) => Add(from, to, isSave: true, depth: 1);

    /// <summary>The folder of a mod can be a link itself.</summary>
    public void AddMod(string from, string to) => Add(from, to, isSave: false, depth: 1);

    /// <summary>The folder with all mods and the player's list, without what a launcher is working on.</summary>
    public void AddMods(string from, string to)
    {
        folders.Add(to);
        foreach (var entry in new DirectoryInfo(from).EnumerateFileSystemInfos())
        {
            string name = entry.Name.ToLowerInvariant(), target = Path.Combine(to, entry.Name);
            if (name is ".new" or "list.json.new" || name.EndsWith(".saving", StringComparison.Ordinal)) continue;
            if (entry is FileInfo file) Add(file, target, isSave: false);
            else AddMod(entry.FullName, target);
        }
    }

    void Add(string from, string to, bool isSave, int depth)
    {
        if (isSave && depth > Deepest) throw new Trouble($"The folders in {from} do not come to an end.", "Look for a link in it that leads back, and remove that.");
        folders.Add(to);
        foreach (var entry in new DirectoryInfo(from).EnumerateFileSystemInfos())
        {
            string target = Path.Combine(to, entry.Name);
            if (!isSave && entry.Attributes.HasFlag(FileAttributes.ReparsePoint)) LeftOutLinks = true;
            else if (entry is FileInfo file) Add(file, target, isSave);
            else Add(entry.FullName, target, isSave, depth + 1);
        }
    }

    void Add(FileInfo file, string to, bool isSave)
    {
        files.Add((file.FullName, to, isSave));
        size += file.Length;
    }

    public void Write()
    {
        if (folders.Count == 0) return;
        Files.CheckSpace(folders[0], size);
        foreach (var folder in folders) Directory.CreateDirectory(folder);
        foreach (var (from, to, isSave) in files)
        {
            try { Files.Patiently(() => { File.Copy(from, to); return true; }); }
            catch (IOException e) when (Files.IsInUse(e)) { throw Trouble.WithFiles(e, Path.GetDirectoryName(from)!); }
            File.SetAttributes(to, FileAttributes.Normal);  // or nobody could replace or delete a copy of a read-only file
            if (!isSave) continue;
            using var written = File.OpenHandle(to, FileMode.Open, FileAccess.ReadWrite);
            RandomAccess.FlushToDisk(written);  // a power cut could leave a whole copy full of zeros otherwise
        }
    }
}
