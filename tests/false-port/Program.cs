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
        return number;
    }
    Thread.Sleep(50);
}
return 9;
