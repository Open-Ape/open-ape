namespace OpenApe;

/// <summary>The answer, plus what the player ticked and the words needed to draw the rows. Read together off the window thread.</summary>
/// <param name="CanEdit">Not if nobody can read the player's list. Then no mod runs, and there are no ticks that could say otherwise.</param>
sealed record ModSnapshot(ModCheck Check, ModList List, bool CanEdit, ModRow[] Rows, string? Broken = null)
{
    public static ModSnapshot Read(Port port, ModCheck check, CancellationToken stop)
    {
        var folder = port.Mods;
        var setting = port.PlayerSettings.ReadValues();
        ModList list;
        string path = Path.Combine(port.PlayerSettings.Mods, ModList.FileName);
        string? broken = null;
        try { list = ModList.Read(path, out broken); }
        catch (InvalidDataException) { list = ModList.Empty; }
        bool canEdit = broken is null;
        var names = check.Mods.DistinctBy(m => m.Id).ToDictionary(m => m.Id, m => m.Quoted);
        var rows = new List<ModRow>();
        var seen = new HashSet<string>();
        foreach (var answer in check.Mods)
        {
            stop.ThrowIfCancellationRequested();
            ModInfo? info = folder.CanOpen(answer) ? ModInfo.In(answer.Folder) : null;
            var mod = answer.FromDisc is null && !answer.IsLeftOut && info?.FromDisc is FromDisc from && from.Disc != check.Disc ? answer with { FromDisc = from } : answer;
            if (!mod.IsLeftOut && mod.FromDisc is FromDisc disc && mod.Says.FirstOrDefault(disc.IsAbout) is string about)
                mod = mod with { FromDisc = disc with { Says = ModJson.Line(about, 400) }, Says = [.. mod.Says.Where(says => says != about)] };
            // The port names no more than three things for each lower mod, and the last of them can stand for thousands.
            var wins = mod.Wins.GroupBy(win => win.Over).Select(over =>
                $"Wins over {names.GetValueOrDefault(over.Key) ?? ModJson.Quoted(ModJson.Line(over.Key))} in: {Joined([.. over.Select(win => ModJson.Line(win.In))])}.");
            string notice = ModJson.Line(string.Join(" ", mod.Says.Select(says => ModJson.Line(says, 400)).Concat(wins)), 500);
            if (mod.IsLeftOut) notice = "Left out. " + notice;
            // The port puts the folder that owns the list entry first. Another copy only has a notice and a folder.
            bool ownsEntry = seen.Add(mod.Id);
            string? allowed = mod.Asks ? setting("allowed code", mod.Id, PortSettings.IsCodeSum) : null;
            rows.Add(new(mod, info, ownsEntry && list.Wants(mod, allowed), mod.Changes == "progress" || ownsEntry && list.Apart(mod.Id),
                notice, canEdit && ownsEntry && Manifest.IsModId(mod.Id), allowed));
        }
        // Use the package's order for its own mods. Without the list keep the order of the port's answer.
        ModList? bundled = null;
        if (port.Versions.Find(Path.Combine("mods", ModList.FileName)) is string file)
            try { bundled = ModList.Read(file); }
            catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException) { }
        return new(check, list, canEdit, [.. rows.OrderBy(r => !r.Mod.ComesWithPort)
            .ThenBy(r => r.Mod.ComesWithPort ? bundled?.Order(r.Mod.Id) : null)], broken);
    }

    // Show a committed edit while the port is still working out what can run.
    public ModSnapshot WithList(ModList list, ModRow[]? order, Mod? consent) => this with
    {
        List = list,
        Rows = [.. (order ?? Rows).Select(r =>
        {
            string? allowed = r.Mod.Id == consent?.Id ? consent.CodeSum : r.Allowed;
            return r with
            {
                Allowed = allowed,
                On = r.CanChoose && list.Wants(r.Mod, allowed),
                Apart = r.Mod.Changes == "progress" || r.CanChoose && list.Apart(r.Mod.Id)
            };
        })]
    };

    public IEnumerable<ModRow> Active => Rows.Where(row => row.On && row.Mod.Fits);

    // Only the player's own entries can trade places. A second copy shares the first one's entry.
    public int Beside(ModRow row, int step)
    {
        if (!row.CanChoose || row.Mod.ComesWithPort) return -1;
        int at = Array.IndexOf(Rows, row);
        if (at < 0) return -1;
        for (at += step; at >= 0 && at < Rows.Length; at += step)
            if (!Rows[at].Mod.ComesWithPort && Rows[at].CanChoose) return at;
        return -1;
    }

    public static string Joined(string[] names) => names.Length < 2 ? string.Concat(names) : $"{string.Join(", ", names[..^1])} and {names[^1]}";

    public int Count => Active.Count();

    public string Names
    {
        get
        {
            var names = Active.Select(row => row.Mod.Title).ToArray();
            return names.Length > 3 ? $"{names[0]} and {names.Length - 1} more" : string.Join(", ", names);
        }
    }

    /// <summary>What the player has to know about the whole list, or nothing.</summary>
    public string? Note => Check.Says.FirstOrDefault() is string says ? ModJson.Line(says, 240) : CanEdit ? null : "The list of mods cannot be read, so no mod runs.";

    public string Ready => Note ?? $"Ready to play{(Count == 0 ? "" : $", with {Count} {(Count == 1 ? "mod" : "mods")}")}.{Missing}";

    /// <summary>Which mods of the next start use an image of a second disc. It begins with a blank, or is empty.</summary>
    public string DiscUse
    {
        get
        {
            var users = Rows.Where(row => row.On && (row.Mod.Fits || row.Mod.Why == "other_disc")
                && row.Mod.FromDisc is { Second: not null, State: "here" or "gone" or "wrong" }).Select(row => row.Mod).ToArray();
            return users.Length == 0 ? "" : $" {Joined([.. users.Select(mod => mod.Quoted)])} {(users.Length == 1 ? "uses" : "use")} your {users[0].FromDisc!.Second!.Name} disc.{users[0].FromDisc!.Trouble}";
        }
    }

    ModRow[] Chosen => [.. Rows.Where(row => row.CanChoose && List.IsOn(row.Mod.Id))];

    // A single one with its reason. For more there is no room on the card.
    string Missing => Chosen.Where(row => !row.Mod.Fits).ToArray() switch
    {
        [] => "",
        [var one] => $" {one.Mod.Quoted} is left out. {one.Mod.Reason}",
        [var first, .. var others] => $" {first.Mod.Quoted} and {others.Length} more are left out. See Mods.",
    };

    public string AfterUpdate(string version)
    {
        int chosen = Chosen.Length;
        string summary = chosen != 1 ? $"{Count} of your {chosen} mods fit." : Count == 1 ? "Your mod fits." : "Your mod no longer fits.";
        return $"Version {version} is here. {summary}{Missing}";
    }
}
