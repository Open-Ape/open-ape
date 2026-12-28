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
        InUse? use = null;
        try { use = JsonSerializer.Deserialize<InUse>(File.ReadAllBytes(UseFile), Json); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        Current = use is null ? null : ManifestOf(use.Version);
        Before = Current is null || use!.Before == use.Version ? null : ManifestOf(use.Before);
        IsTest = use?.IsTest == true || Current?.IsEarly == true;
        // Without that file: the newest version that is there.
        Current ??= Folders().Select(PortVersion.From).Where(v => v is not null).OrderDescending().Select(v => ManifestOf(v!.ToString())).FirstOrDefault(m => m is not null);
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
            return new FileStream(Path.Combine(Folder, "lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
        }
        catch (IOException e) when ((e.HResult & 0xFFFF) == 32) { throw new Trouble("Another window of Open-Ape is putting the port in place.", "Wait until it is done.", e); }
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
    public void Install(string archive, Manifest? promised, bool isTest, Progress progress, CancellationToken cancel)
    {
        var manifest = ManifestIn(archive, port);
        if (promised is not null && (manifest.Version != promised.Version || manifest.Program != promised.Program || !manifest.Files.SequenceEqual(promised.Files)))
            throw Damaged("The archive");
        try
        {
            progress.Step = Step.Unpacking;
            Directory.CreateDirectory(Folder);
            CheckSpace(manifest.UnpackedSize);
            DeleteFolder(NewFolder);
            using (var zip = ZipFile.OpenRead(archive)) Unpack(zip, manifest, cancel);
            Compare(manifest, cancel);

            string target = FolderOf(manifest), old = OldFolder;
            DeleteOld(old);
            for (int i = 2; Directory.Exists(old); i++) old = $"{OldFolder}-{i}";
            if (Directory.Exists(target)) Patiently(() => Directory.Move(target, old));
            Patiently(() => Directory.Move(NewFolder, target));
            foreach (var file in OthersIn(old))
            {
                var place = Path.Combine(target, Path.GetRelativePath(old, file));
                Directory.CreateDirectory(Path.GetDirectoryName(place)!);
                File.Move(file, place);
            }
            var before = Before ?? Current;
            Use(manifest, before?.Version == manifest.Version ? null : before, isTest || manifest.IsEarly);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw Trouble.WithFiles(e, Folder);
        }
        DeleteFolder(LoadFolder);
        CleanUp();
    }

    public void CheckSpace(long bytes)
    {
        const long reserve = 16 << 20;
        long free;
        try { free = new DriveInfo(Path.GetFullPath(Folder)).AvailableFreeSpace; }
        catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException) { return; }  // a folder in the network says so itself
        if (free < bytes + reserve) throw Trouble.NoSpace(Folder, bytes + reserve);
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
        var file = UseFile + ".new";
        try
        {
            File.WriteAllBytes(file, JsonSerializer.SerializeToUtf8Bytes(new InUse(manifest.Version, before?.Version, isTest), Json));
            File.Move(file, UseFile, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw Trouble.WithFiles(e, Folder); }
        (Current, Before, IsTest) = (manifest, before, isTest);
    }

    /// <summary>Removes what nobody needs any more. What Windows does not let go of stays until the next time.</summary>
    public void CleanUp()
    {
        DeleteFolder(NewFolder);
        foreach (var name in Folders())
            if (name.StartsWith("old") || PortVersion.From(name) is not null && name != Current?.Version && name != Before?.Version) DeleteOld(Path.Combine(Folder, name));
    }

    // Somebody who has started the program by hand has saves in its folder. Such a folder is left alone.
    void DeleteOld(string folder)
    {
        if (OthersIn(folder).Length == 0) DeleteFolder(folder);
    }

    // The files in the folder of a version that did not come with it.
    string[] OthersIn(string folder)
    {
        if (!Directory.Exists(folder)) return [];
        var known = ReadList(folder)?.Files.Select(f => Path.GetFullPath(f.Path, folder)).Append(Path.Combine(folder, Manifest.FileName)).ToHashSet(StringComparer.OrdinalIgnoreCase) ?? [];
        return [.. Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Where(f => !known.Contains(f))];
    }

    static void DeleteFolder(string folder)
    {
        try { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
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
                Patiently(() =>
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

    // Virus scanners and search programs hold new files for a moment.
    static void Patiently(Action action)
    {
        for (int tries = 1; ; tries++)
        {
            try { action(); return; }
            catch (Exception e) when (e is IOException and not (FileNotFoundException or DirectoryNotFoundException) or UnauthorizedAccessException && tries < 15) { }
            Thread.Sleep(200);
        }
    }

    static Trouble Damaged(string what) => new($"{what} is damaged.", "Download it again. If that does not help, tell us about it on Discord.");
}
