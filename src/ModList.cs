using System.Text.Json;

namespace OpenApe;

/// <summary>A snapshot of list.json. Edits always start with a fresh one under the same lock as the settings file.</summary>
sealed class ModList
{
    public const string FileName = "list.json";

    readonly JsonElement root;
    readonly List<JsonElement> entries;
    readonly byte[] original;
    readonly Dictionary<string, int> position = [];

    public static ModList Empty => new("""{"format":1,"mods":[]}"""u8.ToArray());

    ModList(byte[] bytes)
    {
        original = bytes;
        root = ModJson.Read(bytes);
        if (root.Field("format") is not { ValueKind: JsonValueKind.Number } format || format.GetDouble() != 1
            || root.Field("mods") is not { ValueKind: JsonValueKind.Array } mods) throw new InvalidDataException();
        entries = [.. mods.EnumerateArray()];
        if (!entries.TrueForAll(IsSound)) throw new InvalidDataException();
        Index();
    }

    // The port runs no mod if one entry is not as it should be. Ticks from such a list would show what is not so.
    static bool IsSound(JsonElement entry) => entry.ValueKind == JsonValueKind.Object
        && entry.Field("id").ValueKind is JsonValueKind.Undefined or JsonValueKind.String
        && entry.Field("on").ValueKind is JsonValueKind.Undefined or JsonValueKind.True or JsonValueKind.False
        && entry.Field("saves_apart").ValueKind is JsonValueKind.Undefined or JsonValueKind.True or JsonValueKind.False
        && entry.Field("settings").ValueKind is JsonValueKind.Undefined or JsonValueKind.Null or JsonValueKind.Object;

    void Index()
    {
        position.Clear();
        for (int i = 0; i < entries.Count; i++)
            if (entries[i].Text("id", "") is var id && Manifest.IsModId(id)) position.TryAdd(id, i);
    }

    /// <exception cref="InvalidDataException">The port cannot use this list either, and says why.</exception>
    public static ModList Read(string file) => Read(file, out _);

    public static ModList Read(string file, out string? broken)
    {
        broken = null;
        byte[]? bytes = null;
        try
        {
            bytes = Files.Patiently(() => ModJson.Bytes(file));
            return new(bytes);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return Empty; }
        catch (InvalidDataException)
        {
            // Identify the exact bytes that failed, even if another window replaces the file before Reset.
            broken = bytes is null ? Fingerprint(file) : Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
            throw;
        }
    }

    public string[] On => [.. entries.Select(entry => entry.Text("id", "")).Distinct().Where(IsOn)];
    JsonElement Entry(string id) => position.TryGetValue(id, out int at) ? entries[at] : default;
    public int Order(string id) => position.GetValueOrDefault(id, int.MaxValue);
    public bool Has(string id) => position.ContainsKey(id);
    public bool IsOn(string id) => Entry(id).Field("on").ValueKind == JsonValueKind.True;
    public bool Wants(Mod mod, string? allowed) => IsOn(mod.Id) && (!mod.Asks || allowed == mod.CodeSum);
    public bool Apart(string id) => Entry(id).Field("saves_apart").ValueKind == JsonValueKind.True;
    public object Value(string id, ModSetting setting) => setting.Value(Entry(id).Field("settings").Field(setting.Key));

    // A JSON object may repeat a name. Keep even the earlier occurrences, changing only the last one.
    static void Replace(Utf8JsonWriter writer, JsonElement item, string name, Action write)
    {
        writer.WriteStartObject();
        int left = item.ValueKind == JsonValueKind.Object ? item.EnumerateObject().Count(p => p.NameEquals(name)) : 0;
        if (item.ValueKind == JsonValueKind.Object)
            foreach (var pair in item.EnumerateObject())
                if (!pair.NameEquals(name) || --left > 0) pair.WriteTo(writer);
        writer.WritePropertyName(name);
        write();
        writer.WriteEndObject();
    }

    static JsonElement With(JsonElement item, string name, object value)
    {
        using var output = new MemoryStream();
        using (var writer = new Utf8JsonWriter(output)) Replace(writer, item, name, () => JsonSerializer.Serialize(writer, value));
        return ModJson.Read(output.ToArray());
    }

    int Include(string id)
    {
        if (!Manifest.IsModId(id)) throw new InvalidDataException();
        if (position.TryGetValue(id, out int at)) return at;
        position[id] = entries.Count;
        entries.Add(With(default, "id", id));
        return entries.Count - 1;
    }

    public void Switch(string id, bool on)
    {
        int at = Include(id);
        entries[at] = With(entries[at], "on", on);
    }

    public void Set(string id, string key, object value)
    {
        int at = Include(id);
        entries[at] = With(entries[at], "settings", With(entries[at].Field("settings"), key, value));
    }

    public void KeepApart(string id, bool apart)
    {
        int at = Include(id);
        entries[at] = With(entries[at], "saves_apart", apart);
    }

    // Include the unticked folders as well. Moving only the first occurrence of a repeated id could give its other entry priority.
    public void Move(IEnumerable<string> shown, string id, string beside, bool above)
    {
        foreach (var name in shown.Where(Manifest.IsModId)) Include(name);
        var group = entries.Where(entry => entry.Text("id", "") == id).ToArray();
        entries.RemoveAll(entry => entry.Text("id", "") == id);
        Index();
        if (!position.TryGetValue(beside, out int at)) throw new InvalidDataException();
        entries.InsertRange(above ? at : at + 1, group);
        Index();
    }

    /// <summary>A mod builds on those that it needs, so its changes have to count over theirs.</summary>
    public void PutAbove(string id, string[] needs)
    {
        if (On.TakeWhile(other => other != id).FirstOrDefault(needs.Contains) is string highest) Move([], id, highest, above: true);
    }

    static IDisposable TakeTurn(string folder)
    {
        Directory.CreateDirectory(folder);
        return Files.TakeTurn(Path.Combine(folder, FileName), "Another window of Open-Ape is changing your mods.", "Try again in a moment.");
    }

    public static ModList Change(string folder, Action<ModList> edit, (PortSettings Settings, Mod Mod)? consent = null)
    {
        string file = Path.Combine(folder, FileName);
        try
        {
            using var turn = TakeTurn(folder);
            var list = Read(file);
            edit(list);
            var bytes = list.Written(true);
            if (bytes.Length > Manifest.Limit) bytes = list.Written(false);
            if (bytes.Length > Manifest.Limit) throw new Trouble("The list of mods is too long.", "Your old list is still there.");
            void Save() => Files.Replace(file, bytes);
            if (consent is { } yes) yes.Settings.AllowCode(yes.Mod, Save);
            else Save();
            return list;
        }
        catch (InvalidDataException e) { throw new Trouble("Your list of mods cannot be read.", "Start a new one on the page Mods first.", e); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw Trouble.WithFiles(e, folder); }
    }

    internal static string Fingerprint(string file)
    {
        using var stream = File.OpenRead(file);
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream));
    }

    /// <summary>Puts a list aside that nobody can read, so that the player can begin with a new one.</summary>
    /// <returns>The name that it has now.</returns>
    public static string? PutAside(string folder, string? broken)
    {
        try
        {
            using var turn = TakeTurn(folder);
            string file = Path.Combine(folder, FileName);
            string? now = null;
            try { Read(file, out now); return null; }  // another window repaired it
            catch (InvalidDataException) { if (broken is null || broken != now) return null; }
            string name = "list.old.json";
            for (int i = 2; Path.Exists(Path.Combine(folder, name)); i++) name = $"list.old-{i}.json";
            Files.Patiently(() => { File.Move(Path.Combine(folder, FileName), Path.Combine(folder, name)); return true; });
            return name;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw Trouble.WithFiles(e, folder); }
    }

    byte[] Written(bool indent)
    {
        using var output = new MemoryStream();
        // Notes stay together at the top even when their entries move.
        ReadOnlySpan<byte> bytes = original;
        if (bytes.StartsWith("\uFEFF"u8)) bytes = bytes[3..];
        var reader = new Utf8JsonReader(bytes, new JsonReaderOptions { CommentHandling = JsonCommentHandling.Allow, AllowTrailingCommas = true });
        while (reader.Read())
            if (reader.TokenType == JsonTokenType.Comment)
            {
                output.Write(bytes[(int)reader.TokenStartIndex..(int)reader.BytesConsumed]);
                if (bytes[(int)reader.BytesConsumed - 1] != '\n') output.WriteByte((byte)'\n');
            }
        using (var writer = new Utf8JsonWriter(output, new JsonWriterOptions { Indented = indent }))
            Replace(writer, root, "mods", () => JsonSerializer.Serialize(writer, entries));
        return output.ToArray();
    }
}
