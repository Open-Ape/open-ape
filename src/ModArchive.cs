using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace OpenApe;

/// <summary>What a file seems to be that somebody gives to the window. A zip without a mod can still be meant as one.</summary>
enum Given { Other, Mod, Zip, ZipWithDisc }

/// <summary>A zip supplied by a player. Its names, sizes, contents and even its directory come from outside.</summary>
static class ModArchive
{
    const long Limit = 4L << 30;
    const string ModFile = "mod.json";
    const int MostFiles = 20000, MostEntries = 40000, LongestDirectory = 32 << 20;

    // What Windows starts by a double click. docs/mods/FORMATS.md of the port has the same two lists.
    internal static readonly string[] Programs = [".exe", ".dll", ".com", ".scr", ".sys", ".cpl", ".ocx", ".msi", ".msp", ".msix", ".pif", ".lnk"];
    internal static readonly string[] Scripts = [".bat", ".cmd", ".ps1", ".psm1", ".psd1", ".vbs", ".vbe", ".js", ".jse", ".ws", ".wsf", ".wsh", ".hta", ".sct", ".scf", ".reg", ".url", ".appref-ms"];
    static readonly string[] DiscImages = [".iso", ".bin", ".img", ".cue", ".chd", ".cso", ".nrg", ".mdf"];

    const string TellAuthor = "Tell its author.";
    static Trouble NotMod(Exception? cause = null) => new("There is no mod for this game in this file.", "Mods for emulators and for other ports do not work here.", cause);
    static Trouble TooBig() => new("This mod is too large.", "A mod can have up to 20,000 files and take up to 4 GB.");
    static Trouble Damaged(Exception? cause = null) => new("This zip is damaged.", "Download it again.", cause);
    static Trouble UnknownKind() => new("Open-Ape cannot open this kind of zip.", "Unpack it and make a new zip of its folder.");

    // As far as anybody can see. Only the name of the file could say something else.
    sealed class NoZip(string what, string advice, Exception? cause = null) : Trouble(what, advice, cause);

    // A file in the zip. Some programs write \ into the path.
    sealed record Item(ZipArchiveEntry Entry, string Path, int Method)
    {
        public string Name => Path[(Path.LastIndexOf('/') + 1)..];
        public int Depth => Path.Count(letter => letter == '/');
        public bool Ends(string[] with) => with.Contains(System.IO.Path.GetExtension(Name), StringComparer.OrdinalIgnoreCase);

        // Windows and macOS put these into folders and zips by themselves. In the folder __MACOSX all names begin with these two characters.
        public bool IsOfNobody => Name.StartsWith("._") || Name.ToLowerInvariant() is ".ds_store" or "thumbs.db" or "desktop.ini";
    }

    static bool IsZip(ReadOnlySpan<byte> start) => start is [80, 75, 3, 4, ..] or [80, 75, 5, 6, ..] or [80, 75, 7, 8, ..];

    /// <summary>Goes by the names in it. Whether the mod is a good one shows when it is unpacked.</summary>
    public static Given Look(string path)
    {
        try
        {
            return Read(path, items => TopMods(items) is { } top
                ? top.Count() == 1 && !IsPort(items, top.Key) ? Given.Mod : Given.Zip
                : items.Any(i => i.Ends(DiscImages)) ? Given.ZipWithDisc : Given.Zip);
        }
        catch (NoZip) { return Path.GetExtension(path).Equals(".zip", StringComparison.OrdinalIgnoreCase) && !Directory.Exists(path) ? Given.Zip : Given.Other; }
        // No mod can be larger than this, but the image of a disc is.
        catch (Trouble) { return new FileInfo(path) is { Exists: true, Length: > Limit } ? Given.ZipWithDisc : Given.Zip; }
    }

    static T Read<T>(string path, Func<Item[], T> use)
    {
        if (Directory.Exists(path)) throw new NoZip("This is a folder.", "Add the zip as you downloaded it.");
        using var file = Reading(() => File.Exists(path) ? File.OpenRead(path) : throw new FileNotFoundException());  // also for a name that is none
        try
        {
            var methods = Reading(() => MethodsIn(file));
            using var zip = Reading(() => Open(file));
            if (zip.Entries.Count != methods.Length) throw Damaged();
            return use([.. zip.Entries.Select((entry, i) => new Item(entry, entry.FullName.Replace('\\', '/'), methods[i])).Where(item => !item.IsOfNobody)]);
        }
        catch (Exception e) when (e is InvalidDataException or ArgumentException or NotSupportedException or OverflowException) { throw Damaged(e); }
    }

    // Trouble in here comes from the file of the player and its drive, and not from the folder that is written to.
    static T Reading<T>(Func<T> read)
    {
        try { return read(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw Files.IsInUse(e) ? new NoZip("This file is still in use.", "Wait until it is complete, then try again.", e)
                : new NoZip("Windows cannot read this file.", "Check the drive it is on, or choose another file.", e);
        }
    }

    // ZipArchive reads the whole directory at its first use and believes in it. So its size is looked at first, and how each file is packed:
    // ZipArchive does not tell that, and speaks of damage for a way that it does not know.
    static int[] MethodsIn(FileStream file)
    {
        Span<byte> start = stackalloc byte[4];
        if (file.ReadAtLeast(start, 4, throwOnEndOfStream: false) < 4 || !IsZip(start))
            throw start is [0x37, 0x7A, 0xBC, 0xAF] or [0x52, 0x61, 0x72, 0x21]
                ? new NoZip("Open-Ape can only open .zip files.", "Unpack this one, make a zip of its folder, and add that.") : new NoZip(NotMod().Message, NotMod().Advice);
        if (file.Length > Limit + LongestDirectory) throw TooBig();
        var tail = new byte[Math.Min(file.Length, ushort.MaxValue + 22)];
        file.Position = file.Length - tail.Length;
        file.ReadExactly(tail);
        int at = tail.Length < 22 ? -1 : tail.AsSpan(0, tail.Length - 18).LastIndexOf("PK\x05\x06"u8);
        if (at < 0) throw Damaged();
        var end = tail.AsSpan(at);
        int count = BinaryPrimitives.ReadUInt16LittleEndian(end[10..]);
        uint size = BinaryPrimitives.ReadUInt32LittleEndian(end[12..]), offset = BinaryPrimitives.ReadUInt32LittleEndian(end[16..]);
        long place = file.Length - end.Length;
        if (count > MostEntries || size > LongestDirectory) throw TooBig();
        // With other numbers of disks ZipArchive looks for a second directory, and nobody has looked at the size of that one.
        if (BinaryPrimitives.ReadUInt32LittleEndian(end[4..]) != 0 || offset + (long)size < place) throw UnknownKind();
        if (offset + (long)size > place || BinaryPrimitives.ReadUInt16LittleEndian(end[20..]) != end.Length - 22) throw Damaged();

        var directory = new byte[size];
        file.Position = offset;
        file.ReadExactly(directory);
        var methods = new int[count];
        int from = 0;
        for (int i = 0; i < count; i++)
        {
            var record = directory.AsSpan(Math.Min(from, directory.Length));
            if (record.Length < 46 || !record.StartsWith("PK\x01\x02"u8)) throw Damaged();
            methods[i] = BinaryPrimitives.ReadUInt16LittleEndian(record[10..]);
            from += 46 + BinaryPrimitives.ReadUInt16LittleEndian(record[28..]) + BinaryPrimitives.ReadUInt16LittleEndian(record[30..]) + BinaryPrimitives.ReadUInt16LittleEndian(record[32..]);
        }
        return from == size ? methods : throw Damaged();
    }

    // Older programs, also those of Windows, write names with the letters of DOS and do not say so.
    static ZipArchive Open(FileStream file)
    {
        for (Encoding names = new UTF8Encoding(false, true); ; names = CodePagesEncodingProvider.Instance.GetEncoding(437)!)
        {
            file.Position = 0;
            var zip = new ZipArchive(file, ZipArchiveMode.Read, leaveOpen: true, names);
            try
            {
                _ = zip.Entries;
                return zip;
            }
            catch (DecoderFallbackException) when (names is UTF8Encoding) { zip.Dispose(); }
        }
    }

    // A mod begins where the topmost mod.json lies. People zip a folder with others around it, and with things beside it.
    static IGrouping<int, Item>? TopMods(Item[] items) =>
        items.Where(i => i.Name.Equals(ModFile, StringComparison.OrdinalIgnoreCase)).GroupBy(i => i.Depth).MinBy(g => g.Key);

    // Also the archive of the port has mods in it, but its own list lies above them.
    static bool IsPort(Item[] items, int modDepth)
    {
        if (items.Where(i => i.Name == Manifest.FileName && i.Depth < modDepth).MinBy(i => i.Depth)?.Entry is not ZipArchiveEntry list
            || list.Length > Manifest.Limit) return false;
        var json = Reading(() =>
        {
            using var from = list.Open();
            var bytes = new byte[list.Length];
            if (from.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false) != bytes.Length || from.ReadByte() >= 0) throw Damaged();
            return bytes;
        });
        try { return ModJson.Read(json).Text("program", "").EndsWith(".exe", StringComparison.OrdinalIgnoreCase); }
        catch (InvalidDataException) { return false; }
    }

    public static (ModInfo Info, bool Code) Unpack(string archive, string folder, CancellationToken cancel) => Read(archive, items =>
    {
        var mods = TopMods(items);
        if (IsPort(items, mods?.Key ?? int.MaxValue)) throw new Trouble("This is the port itself, not a mod.", "Use “Install from a file” on the first page for it.");
        if (mods is null)
            throw items.Any(i => i.Ends(DiscImages)) ? new Trouble("This zip has a disc image in it, not a mod.", "Unpack it, then choose the .iso file on the first page.") : NotMod();
        if (mods.Count() > 1) throw new Trouble("There is more than one mod in this zip.", "Unpack it and add each mod on its own.");

        string top = mods.First().Path[..^ModFile.Length];
        var files = FilesIn(items, top, cancel);
        Files.CheckSpace(folder, files.Sum(f => f.Item.Entry.Length));
        Directory.CreateDirectory(folder);
        var buffer = new byte[128 * 1024];
        long left = Limit;
        foreach (var (item, name) in files) left -= Unpack(item, name, Path.Combine(folder, name), left, buffer, cancel);
        // Read back the staged bytes. In particular, a deflater may have stopped at a falsely small declared length.
        foreach (var (item, name) in files)
        {
            using var staged = File.OpenRead(Path.Combine(folder, name));
            if (staged.Length != item.Entry.Length || Checksum(staged, buffer, cancel) != item.Entry.Crc32) throw Damaged();
        }
        return (Identify(folder), files.Any(f => IsCode(f.Name)));
    });

    static bool Is(string name, string folder) => name.StartsWith(folder, StringComparison.OrdinalIgnoreCase);

    static bool IsCode(string name) => Is(name, "code/") || Is(name, "scripts/");

    // What of the zip is unpacked, with its path in the mod. A program is refused wherever it lies.
    static List<(Item Item, string Name)> FilesIn(Item[] items, string top, CancellationToken cancel)
    {
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var files = new List<(Item Item, string Name)>();
        long size = 0;
        foreach (var item in items)
        {
            cancel.ThrowIfCancellationRequested();
            bool isInside = Is(item.Path, top);
            string name = isInside ? item.Path[top.Length..] : item.Path, shown = ModJson.Line(item.Name, 60);
            bool isForPeople = isInside && Is(name, "source/");
            if (item.Ends(Programs) || item.Ends(Scripts) && !isForPeople)
                throw new Trouble($"This mod contains a program ({shown}).", "Mods for this port never need one.");
            if (!isInside || name == "") continue;

            int type = (item.Entry.ExternalAttributes >> 16) & 0xF000;  // on Linux and macOS
            if (type is not (0 or 0x8000 or 0x4000) || (item.Entry.ExternalAttributes & (int)FileAttributes.ReparsePoint) != 0)
                throw new Trouble($"This zip contains a link ({shown}).", "Choose a zip with just the files of the mod.");
            bool isFolder = name.EndsWith('/');
            if (isFolder) name = name[..^1];
            if (isFolder && item.Entry.Length != 0) throw Damaged();
            if (!Manifest.SafePath(name))
                throw new Trouble(name.Length > 200 ? "This mod has a path with more than 200 characters."
                    : $"This zip has a file name that Windows does not allow ({ModJson.Line(name, 60)}).", TellAuthor);
            // Even implied folders have to agree on capitals. A file cannot double as a folder.
            for (int end = 0; ; end++)
            {
                end = name.IndexOf('/', end);
                string part = end < 0 ? name : name[..end];
                string exact = end < 0 && !isFolder ? part : part + "/";
                if (!names.TryAdd(part, exact) && (names[part] != exact || end < 0 && !isFolder))
                    throw new Trouble($"This zip has two files with the same name for Windows ({ModJson.Line(part, 60)}).", TellAuthor);
                if (names.Count > MostEntries) throw TooBig();
                if (end < 0) break;
            }
            if (isFolder) continue;
            if (item.Entry.IsEncrypted) throw new Trouble("This zip has a password.", "Ask its author for one without.");
            if (item.Method is not (0 or 8 or 9)) throw UnknownKind();
            if (!isForPeople && item.Ends([".zip"])) throw ZipInside(shown);
            if (name.Equals("mod.json", StringComparison.OrdinalIgnoreCase)) name = "mod.json";
            if (item.Entry.Length > LimitOf(name) && LimitOf(name) < Limit)
                throw new Trouble($"The file {shown} is too large.", "It can have up to 1 MB. " + TellAuthor);
            if (files.Count >= MostFiles || item.Entry.Length < 0 || item.Entry.Length > Limit - size) throw TooBig();
            size += item.Entry.Length;
            files.Add((item, name));
        }
        return files;
    }

    static long LimitOf(string name) => name.ToLowerInvariant() is "mod.json" or "values.json" || Is(name, "code/") && name.EndsWith("/needs.json", StringComparison.OrdinalIgnoreCase)
        ? Manifest.Limit : Limit;

    static Trouble ZipInside(string name) => new($"There is another zip inside ({name}).", "Unpack this one, then add the zip inside.");

    static long Unpack(Item item, string name, string to, long left, byte[] buffer, CancellationToken cancel)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        using var output = new FileStream(to, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        using var input = Reading(() => item.Entry.Open());
        long written = 0;
        while (true)
        {
            cancel.ThrowIfCancellationRequested();
            int read = Reading(() => input.ReadAtLeast(buffer, 4, throwOnEndOfStream: false));
            if (read == 0) break;
            if (written == 0 && IsZip(buffer.AsSpan(0, read)) && !Is(name, "source/")) throw ZipInside(ModJson.Line(item.Name, 60));
            written += read;
            if (written > item.Entry.Length || written > left) throw Damaged();
            output.Write(buffer, 0, read);
        }
        if (written != item.Entry.Length) throw Damaged();
        // Without these a mod is a riddle or something else than what the player has allowed. The others only look wrong after a power cut.
        if (name == "mod.json" || IsCode(name)) output.Flush(flushToDisk: true);
        return written;
    }

    static ModInfo Identify(string folder)
    {
        if (ModInfo.In(folder, readSettings: false) is ModInfo info) return info;
        string? game = null;
        try { game = ModJson.Read(ModJson.Bytes(Path.Combine(folder, "mod.json"))).Text("game", ""); }
        catch (InvalidDataException) { }
        throw game switch
        {
            "" => NotMod(),  // other programs have a mod.json as well
            null or ModInfo.Game => new Trouble("The file mod.json of this mod has a mistake.", TellAuthor),
            _ => new Trouble("This mod is for another game.", "Choose one that was made for this port."),
        };
    }

    // The CRC-32 stored for each file of a zip.
    static readonly uint[] Crc = Enumerable.Range(0, 256).Select(i =>
    {
        uint value = (uint)i;
        for (int bit = 0; bit < 8; bit++) value = (value >> 1) ^ ((value & 1) == 0 ? 0 : 0xEDB88320u);
        return value;
    }).ToArray();

    static uint Checksum(Stream file, byte[] buffer, CancellationToken cancel)
    {
        uint crc = uint.MaxValue;
        for (int read; (read = file.Read(buffer)) > 0;)
        {
            cancel.ThrowIfCancellationRequested();
            for (int i = 0; i < read; i++) crc = (crc >> 8) ^ Crc[(byte)(crc ^ buffer[i])];
        }
        return ~crc;
    }
}
