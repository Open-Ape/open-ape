// Files beside it say what it does wrong: it takes so many milliseconds for the list, ends with this number, or does not end when it should.
if (args is ["--settings", _, "--disc", _, .. var start, "--check-mods", "json"])
{
    try { File.WriteAllLines("asked-mods", args); }
    catch (IOException) { }  // somebody else is asking at the same moment
    using var answer = new MemoryStream();
    using (var file = File.Open(start.Length > 0 && File.Exists("check-without.txt") ? "check-without.txt" : "check.txt", FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        file.CopyTo(answer);
    if (File.Exists("slow")) Thread.Sleep(int.Parse(File.ReadAllText("slow")));
    if (File.Exists("stubborn")) Thread.Sleep(60000);
    // An answer can leave open how it stands with the image of the Japanese disc. An image is right here if it begins as one.
    var said = System.Text.Encoding.UTF8.GetString(answer.ToArray()).Replace("\"as the image is\"", $"\"{StateOfImage(args[1])}\"");
    Console.OpenStandardOutput().Write(System.Text.Encoding.UTF8.GetBytes(said));
    return File.Exists("fails") ? 1 : 0;
}

static string StateOfImage(string settings)
{
    if (!File.Exists(settings)) return "none";
    using var file = new StreamReader(File.Open(settings, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
    var line = file.ReadToEnd().Split('\n').LastOrDefault(l => l.StartsWith("jp_disc"));
    string path = line is null ? "" : line[(line.IndexOf('=') + 1)..].Trim();
    if (path == "") return "none";
    path = Path.GetFullPath(path, Path.GetDirectoryName(settings)!);
    return !File.Exists(path) ? "gone" : new FileInfo(path).Length > 40000 ? "here" : "wrong";
}

if (args is ["--settings-list", "json"])
{
    File.WriteAllText("asked", "Read the list.");
    if (File.Exists("slow")) Thread.Sleep(int.Parse(File.ReadAllText("slow")));
    Console.OpenStandardOutput().Write(File.ReadAllBytes("settings.json"));
    return File.Exists("fails") ? 1 : 0;
}

if (args is ["--controllers", "json"])
{
    // A test can plug in, move or disconnect a controller by replacing this file.
    var closed = File.Exists("stubborn") ? new TaskCompletionSource().Task : Task.Run(() => { Console.OpenStandardInput().ReadByte(); });
    var output = Console.OpenStandardOutput();
    string? previous = null;
    for (int tries = 0; tries < 3000 && !closed.IsCompleted; tries++)
    {
        string now;
        try { now = File.ReadAllText("controllers.json"); }
        catch (FileNotFoundException) { now = "{\"controllers\":[]}"; }
        catch (IOException) { Thread.Sleep(20); continue; }
        if (previous != now)
        {
            output.Write(System.Text.Encoding.UTF8.GetBytes(now + "\n"));
            output.Flush();
            previous = now;
        }
        Thread.Sleep(20);
    }
    if (closed.IsCompleted) File.WriteAllText("closed", "Input closed.");
    return 0;
}

// Stands in for a port in the tests. Writes its command line into the player's folder, as started.txt, and makes a folder for a log.
// Then it runs until there is a file "end" with the number to end with, or for a minute.
var player = Path.GetDirectoryName(Path.GetFullPath(args[Array.IndexOf(args, "--settings") + 1]))!;
var log = Path.Combine(player, "logs", DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss"));
Directory.CreateDirectory(log);
File.WriteAllText(Path.Combine(log, "example-port.log"), "Started.\n");
File.WriteAllLines(Path.Combine(player, "started.new"), args.Prepend(Environment.ProcessPath!));
File.Move(Path.Combine(player, "started.new"), Path.Combine(player, "started.txt"), overwrite: true);

var end = Path.Combine(player, "end");
for (int i = 0; i < 1200; i++)
{
    if (File.Exists(end) && int.TryParse(File.ReadAllText(end), out int number))
    {
        File.Delete(end);
        if (File.Exists("start.txt"))
        {
            var mods = Path.Combine(player, "mods");
            Directory.CreateDirectory(mods);
            if (args.Contains("--mods")) File.Delete(Path.Combine(mods, "start.txt"));
            else File.Copy("start.txt", Path.Combine(mods, "start.txt"), true);
        }
        return number;
    }
    Thread.Sleep(50);
}
return 9;
