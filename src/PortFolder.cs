using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace OpenApe;

/// <summary>
/// The versions of a port on this PC, each in a folder with its number, and which of them is in use. Nothing of the player lies
/// in here. A new version is put together beside the others and becomes the one in use when all of it is right; the one
/// before stays until the new one has run once.
/// </summary>
sealed class PortFolder
{
    sealed record InUse(string Version, string? Before = null, bool IsTest = false);

    static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase, RespectNullableAnnotations = true, RespectRequiredConstructorParameters = false, WriteIndented = true,
    };

    readonly string port;

    public PortFolder(string folder, string port)
    {
        this.port = port;
        Folder = folder;
        Look();
    }

    InUse? ReadUse()
    {
        try { return JsonSerializer.Deserialize<InUse>(File.ReadAllBytes(UseFile), Json); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    void Look()
    {
        var use = ReadUse();
        var current = use is null ? null : ManifestOf(use.Version);
        var before = current is null || use!.Before == use.Version ? null : ManifestOf(use.Before);
        // Without that file: the newest version that is there.
        current ??= Folders().Select(PortVersion.From).Where(v => v is not null).OrderDescending().Select(v => ManifestOf(v!.ToString())).FirstOrDefault(m => m is not null);
        (Current, Before, IsTest) = (current, before, use?.IsTest == true || current?.IsEarly == true);
    }

    // The names of all folders in here.
    string[] Folders()
    {
        try { return [.. Directory.GetDirectories(Folder).Select(f => Path.GetFileName(f)!)]; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    public string Folder { get; }

    /// <summary>The version in use, or nothing.</summary>
    public Manifest? Current { get; private set; }

    /// <summary>The version before it, as long as the one in use has not shown that it runs.</summary>
    public Manifest? Before { get; private set; }

    public bool IsTest { get; private set; }

    string UseFile => Path.Combine(Folder, "in-use.json");
    string NewFolder => Path.Combine(Folder, "new");
    string OldFolder => Path.Combine(Folder, "old");
    string LoadFolder => Path.Combine(Folder, "download");

    public string FolderOf(Manifest manifest) => Path.Combine(Folder, manifest.Version);

    public string Program => Path.Combine(FolderOf(Current!), Current!.Program);

    /// <summary>A file of the version in use, or nothing if it is not there.</summary>
    public string? Find(string name) => Current is not null && Path.Combine(FolderOf(Current), name) is var path && File.Exists(path) ? path : null;

    /// <summary>The first file that should be there and is not. Virus scanners take files away, and people do.</summary>
    public string? Missing => Current?.Files.FirstOrDefault(f => !Current.IsOnlyForLinux(f) && !File.Exists(Path.Combine(FolderOf(Current), f.Path)))?.Path;

    /// <summary>Where the archive of a version is loaded to. The rest of a broken try is only used for the same file.</summary>
    public string FileFor(PortArchive archive)
    {
        Directory.CreateDirectory(LoadFolder);
        return Path.Combine(LoadFolder, archive.Sha256[..16].ToLowerInvariant() + ".part");
    }

    /// <summary>Only one launcher at a time may change something here. Whoever calls a method that does has to hold this.</summary>
    public IDisposable Lock()
    {
        try
        {
            Directory.CreateDirectory(Folder);
            var held = new FileStream(Path.Combine(Folder, "lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
            try
            {
                Look();  // another launcher may have installed a version since we opened this window
                return held;
            }
            catch { held.Dispose(); throw; }
        }
        catch (IOException e) when (Files.IsInUse(e)) { throw new Trouble("Another window of Open-Ape is putting the port in place.", "Wait until it is done.", e); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw Trouble.WithFiles(e, Folder); }
    }

    /// <summary>The list of files in an archive that somebody gives us.</summary>
    public static Manifest ManifestIn(string archive, string port)
    {
        try
        {
            using var zip = ZipFile.OpenRead(archive);
            var entry = zip.GetEntry(Manifest.FileName);
            if (entry is null || entry.Length > Manifest.Limit) throw NotAPort(null);
            using var from = entry.Open();
            using var json = new MemoryStream();
            from.CopyTo(json);
            return Manifest.Read(json.ToArray(), port);
        }
        catch (InvalidDataException e) { throw NotAPort(e); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new Trouble("Windows cannot read this file.", "Check the drive it is on, or choose another file.", e);
        }

        Trouble NotAPort(Exception? cause) => new($"This file is not an archive of {port}.", $"Choose the file {port}-…-windows-x64.zip as you downloaded it.", cause);
    }

    /// <summary>Unpacks an archive, compares every file with the list, and only then makes it the version in use.</summary>
    /// <param name="promised">The list from the release, if the archive comes from there. The one in the archive has to be the same.</param>
    /// <param name="unpacked">Called with the staging folder after all writers close and before the files are checked.</param>
    public void Install(string archive, Manifest? promised, bool isTest, Progress progress, CancellationToken cancel, Action<string>? unpacked = null)
    {
        var manifest = ManifestIn(archive, port);
        if (promised is not null && (manifest.Version != promised.Version || manifest.Program != promised.Program || !manifest.Files.SequenceEqual(promised.Files)))
            throw Damaged("The archive");
        try
        {
            progress.Step = Step.Unpacking;
            Directory.CreateDirectory(Folder);
            Files.CheckSpace(Folder, manifest.UnpackedSize);
            if (!Files.Delete(NewFolder))
                throw new Trouble("Windows could not clear an unfinished installation.", $"Close any files open in {NewFolder} and try again.");
            using (var zip = ZipFile.OpenRead(archive)) Unpack(zip, manifest, cancel);
            unpacked?.Invoke(NewFolder);
            Compare(manifest, cancel);
            if (Current is not null && Current.Version != manifest.Version) BringMods(Current, manifest);

            string target = FolderOf(manifest), old = OldFolder;
            DeleteOld(old);
            for (int i = 2; Directory.Exists(old); i++) old = $"{OldFolder}-{i}";
            // Does the version in use go now? The page with the controllers may be asking it, and then Windows would not let go of its folder.
            if (Before is not null || Current?.Version == manifest.Version) PortAnswers.EndAll();
            Files.Exchange(NewFolder, target, old);
            TakeAlong(old, manifest);
            var before = Before ?? Current;
            Use(manifest, before?.Version == manifest.Version ? null : before, isTest || manifest.IsEarly);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw Trouble.WithFiles(e, Folder);
        }
        Files.Delete(LoadFolder);
        try { CleanUp(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }  // already installed, the old files can wait
    }

    // The same version has a new folder. What somebody has put beside the program in the old one goes there, too.
    void TakeAlong(string old, Manifest manifest)
    {
        foreach (var file in OthersIn(old) ?? [])
        {
            string relative = Path.GetRelativePath(old, file);
            // A hand-added object must never inherit the trust of a bundled mod. Keep the whole old folder on a collision.
            if (ModOf(relative) is string id && manifest.HasMod(id)) continue;
            var place = Path.Combine(FolderOf(manifest), relative);
            if (Path.Exists(place)) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(place)!);
            File.Move(file, place);
        }
    }

    // What the player has put beside the program goes along. The version before keeps its own, for the way back.
    void BringMods(Manifest from, Manifest to)
    {
        string mods = Path.Combine(FolderOf(from), "mods");
        if (!Directory.Exists(mods)) return;
        var copy = new FolderCopy();
        foreach (var mod in Directory.GetDirectories(mods))
            if (Path.GetFileName(mod) is var name && !name.StartsWith('.') && !from.HasMod(name) && !to.HasMod(name))
                copy.AddMod(mod, Path.Combine(NewFolder, "mods", name));
        copy.Write();
    }

    /// <summary>A version has come to a normal end. If it is the one in use, the one before is not needed any more.</summary>
    public void HasRun(string version)
    {
        if (Before is null || Current?.Version != version) return;
        Use(Current, null, IsTest);
        CleanUp();
    }

    /// <summary>Makes the version before the one in use again, and lets go of the new one.</summary>
    public void GoBack()
    {
        if (Before is null) return;
        Use(Before, null, Before.IsEarly);
        CleanUp();
    }

    void Use(Manifest manifest, Manifest? before, bool isTest)
    {
        try { Files.Replace(UseFile, JsonSerializer.SerializeToUtf8Bytes(new InUse(manifest.Version, before?.Version, isTest), Json)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw Trouble.WithFiles(e, Folder); }
        (Current, Before, IsTest) = (manifest, before, isTest);
    }

    /// <summary>Removes what nobody needs any more. What Windows does not let go of stays until the next time.</summary>
    public void CleanUp()
    {
        Recover();
        // A locked list or manifest must never cost the player either version.
        var use = ReadUse();
        if (use is null && File.Exists(UseFile)) return;
        Files.Delete(NewFolder);
        foreach (var name in Folders())
            if (name.StartsWith("gone-", StringComparison.Ordinal) && Guid.TryParseExact(name.AsSpan(5), "N", out _))
                Files.Delete(Path.Combine(Folder, name));
            else if (name.StartsWith("old") || PortVersion.From(name) is not null && name != Current?.Version && name != Before?.Version
                && name != use?.Version && name != use?.Before) DeleteOld(Path.Combine(Folder, name));
    }

    // The launcher was closed while a version took the place of the same one. All of that still lies under its other name, or some of
    // what goes along.
    void Recover()
    {
        if (PortVersion.From(ReadUse()?.Version)?.ToString() is not string version) return;
        foreach (var old in Folders().Where(name => name.StartsWith("old")).Select(name => Path.Combine(Folder, name)))
        {
            if (ReadList(old) is not Manifest manifest || manifest.Version != version) continue;
            if (Directory.Exists(FolderOf(manifest)))
            {
                if (ManifestOf(version) is Manifest destination) TakeAlong(old, destination);
                continue;
            }
            Files.Restore(old, FolderOf(manifest));
            Look();
        }
    }

    // Somebody who has started the program by hand has saves in its folder. Such a folder is left alone. A mod in it does not hold it
    // back if the version in use has the same one.
    void DeleteOld(string folder)
    {
        if (Directory.Exists(folder) && OthersIn(folder) is string[] others && Array.TrueForAll(others, f => ModOf(Path.GetRelativePath(folder, f)) is not null) && Array.TrueForAll(others, WentAlong))
        {
            // Windows refuses the rename while a running game has files here. Leave the entire version for next time.
            string gone = Path.Combine(Folder, $"gone-{Guid.NewGuid():N}");
            try { Directory.Move(folder, gone); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return; }
            Files.Delete(gone);
        }

        bool WentAlong(string file) => Current is not null && SumOf(file) is byte[] sum
            && SumOf(Path.Combine(FolderOf(Current), Path.GetRelativePath(folder, file))) is byte[] other && sum.AsSpan().SequenceEqual(other);
    }

    // A player may have linked another folder into mods. Leave that version in place, without following the link.
    string[]? OthersIn(string folder)
    {
        if (!Directory.Exists(folder)) return [];
        if (Files.IsLink(folder)) return null;
        var files = new List<string>();
        var pending = new Stack<string>();
        pending.Push(folder);
        while (pending.TryPop(out string? next))
            foreach (string path in Directory.EnumerateFileSystemEntries(next))
            {
                var attributes = File.GetAttributes(path);
                if ((attributes & FileAttributes.ReparsePoint) != 0) return null;
                if ((attributes & FileAttributes.Directory) != 0) pending.Push(path);
                else files.Add(path);
            }

        var manifest = ReadList(folder);
        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (manifest is not null)
        {
            known.Add(Path.Combine(folder, Manifest.FileName));
            foreach (var file in manifest.Files)
            {
                string path = Path.GetFullPath(file.Path, folder);
                if (ModOf(file.Path) is null || SumOf(path) is byte[] sum && sum.AsSpan().SequenceEqual(Convert.FromHexString(file.Sha256))) known.Add(path);
            }
        }
        return [.. files.Where(f => !known.Contains(f))];
    }

    static string? ModOf(string path) => path.Split('/', '\\') is [var first, var id, _, ..]
        && first.Equals("mods", StringComparison.OrdinalIgnoreCase) ? id : null;

    static byte[]? SumOf(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            return SHA256.HashData(stream);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    Manifest? ManifestOf(string? version) =>
        PortVersion.From(version) is not null && ReadList(Path.Combine(Folder, version!)) is Manifest manifest && manifest.Version == version ? manifest : null;

    Manifest? ReadList(string folder)
    {
        try { return Manifest.Read(File.ReadAllBytes(Path.Combine(folder, Manifest.FileName)), port); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or Trouble) { return null; }
    }

    void Unpack(ZipArchive zip, Manifest manifest, CancellationToken cancel)
    {
        var entries = zip.Entries.Where(e => !e.FullName.EndsWith('/')).ToLookup(e => e.FullName.Replace('\\', '/'));
        if (entries.Any(e => e.Count() > 1) || entries.Count != manifest.Files.Length + 1) throw Damaged("The archive");
        foreach (var file in manifest.Files)
        {
            var entry = entries[file.Path].SingleOrDefault() ?? throw Damaged(file.Path);
            try { Unpack(entry, file.Path, file.Size, cancel); }
            catch (IOException e) when (manifest.IsOnlyForLinux(file) && Trouble.Code(e) is 225 or 226) { }  // a virus scanner does not want it here
        }
        var list = zip.GetEntry(Manifest.FileName)!;
        Unpack(list, Manifest.FileName, list.Length, cancel);
    }

    void Unpack(ZipArchiveEntry entry, string path, long size, CancellationToken cancel)
    {
        var to = Path.GetFullPath(path, NewFolder);
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        using var into = new FileStream(to, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using var from = entry.Open();
            var buffer = new byte[1 << 17];
            for (int read; (read = from.Read(buffer)) > 0; size -= read)
            {
                cancel.ThrowIfCancellationRequested();
                if (read > size) throw Damaged(path);
                into.Write(buffer, 0, read);
            }
        }
        catch (InvalidDataException) { throw Damaged(path); }
        if (size != 0) throw Damaged(path);
        into.Flush(flushToDisk: true);
    }

    // Reads back what is on the disk now. A virus scanner has had its chance by then.
    void Compare(Manifest manifest, CancellationToken cancel)
    {
        foreach (var file in manifest.Files)
        {
            cancel.ThrowIfCancellationRequested();
            byte[] sum = [];
            try
            {
                Files.Patiently(() =>
                {
                    using var from = new FileStream(Path.GetFullPath(file.Path, NewFolder), FileMode.Open, FileAccess.Read, FileShare.Read);
                    sum = SHA256.HashData(from);
                });
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (manifest.IsOnlyForLinux(file)) continue;
                throw Trouble.TakenAway(file.Path, e);
            }
            if (!sum.AsSpan().SequenceEqual(Convert.FromHexString(file.Sha256))) throw Damaged(file.Path);
        }
    }

    static Trouble Damaged(string what) => new($"{what} is damaged.", "Download it again. If that does not help, tell us about it on Discord.");
}
