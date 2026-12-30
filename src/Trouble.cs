namespace OpenApe;

/// <summary>Something that went wrong, in one sentence for the player, and one that says what to do about it.</summary>
class Trouble(string what, string advice, Exception? cause = null) : Exception(what, cause)
{
    public string Advice { get; } = advice;

    /// <summary>A web page that helps, or nothing.</summary>
    public string? Page { get; init; }

    /// <summary>What Windows says about files and folders, in plain words.</summary>
    public static Trouble WithFiles(Exception e, string folder) => e switch
    {
        Trouble trouble => trouble,
        // The numbers are those of Windows: disk full, two kinds; blocked or removed because of a virus; in use, two kinds, and access
        // denied, which is what it says if somebody has a file open in a folder that shall move.
        IOException when Code(e) is 112 or 39 => NoSpace(folder, null),
        IOException when Code(e) is 225 or 226 => TakenAway("A file", e),
        IOException when Code(e) is 32 or 33 or 5 => new($"Another program is using a file in {folder}.", "Close it, then try again.", e),
        UnauthorizedAccessException => new($"Windows does not let the launcher write into {folder}.",
            "Check that you have permission to save here and that the file is not read-only. If a virus scanner protects this folder, allow Open-Ape there.", e),
        _ => new($"Windows cannot write into {folder}: {e.Message.TrimEnd('.', ' ')}.", "Check the drive, then try again.", e),
    };

    public static Trouble NoSpace(string folder, long? needed) => new($"There is not enough space on drive {Path.GetPathRoot(Path.GetFullPath(folder))?.TrimEnd('\\')}.",
        needed is long bytes ? $"This needs {Size(bytes)}. Make some space, then try again." : "Make some space, then try again.");

    public static Trouble TakenAway(string file, Exception? cause = null) => new($"{file} is gone again right after it was put in place.",
        "A virus scanner has probably taken it away. Its list says why, and there you can allow the file.", cause);

    /// <summary>As Windows shows it: 12 MB.</summary>
    public static string Size(long bytes) => $"{Math.Max(1, (long)Math.Round(bytes / 1048576.0))} MB";

    public static int Code(Exception e) => e.HResult & 0xFFFF;
}

/// <summary>A release says about itself that it has a form that this launcher does not know yet.</summary>
sealed class NewerFormat() : Trouble("This version of the port needs a newer launcher.", "Get the newest launcher, then try again.")
{
    public const string Launcher = "https://github.com/Open-Ape/open-ape/releases";
}
