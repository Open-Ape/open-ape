namespace OpenApe;

enum ModUse { Normal, Off, Retry, Omit }

/// <summary>A decision for just one start. Only the command line needs to know how the port spells each choice.</summary>
sealed record ModLaunch(ModUse Use = ModUse.Normal, string? Notice = null, string? OmittedId = null, string? OmittedName = null)
{
    static string Label(ModUse choice) => choice switch
    {
        ModUse.Off => "Play without &mods",
        ModUse.Omit => "Play without &it",
        ModUse.Retry => "&Try again",
        _ => throw new ArgumentOutOfRangeException(nameof(choice)),
    };

    /// <param name="skip">Ends when the player does not want to wait for the port any more.</param>
    /// <returns>Nothing if the player does not want to play now.</returns>
    public static async Task<ModLaunch?> Choose(Port port, ModQuestion question, Task skip, Action<Page> show, Action openLog)
    {
        if (!port.SupportsMods || !port.PlayerSettings.ModsOn) return new();
        var mods = port.ModState;
        ModSnapshot? data;
        while (true)
        {
            var look = mods.AnswerAsync();
            if (await Task.WhenAny(look, skip) == skip) return new(ModUse.Off);
            data = await look;
            if (data is not null || !mods.HasFailed) break;
            // Nobody knows which saves this start would use, so it does not begin with mods without a word.
            int? choice = await question.Ask(show, "Your mods", $"{Mods.Failure} You can play without them this time. Your list stays as it is.", [Label(ModUse.Off), Label(ModUse.Retry)]);
            if (choice != 1) return choice is null ? null : new(ModUse.Off);
        }
        if (data is null || !mods.EnabledForPlay) return new();

        var settings = port.PlayerSettings;
        var saves = new ModSaves(settings.Cards);
        string normal = Path.GetFileName(saves.Normal), next = data.Check.Cards;
        var last = ModStart.Read(Path.Combine(settings.Mods, "start.txt"));
        var running = data.Active.ToArray();
        var named = running.FirstOrDefault(row => row.Mod.Id == last.Id);
        var launch = new ModLaunch();
        // Whoever has switched off the mod in question needs no question.
        if ((last.Forced || last.Asks) && (last.Id == "" ? running.Length > 0 : named is not null))
        {
            string sentence = last.Sentence(named?.Mod.Quoted ?? "");
            if (last.Forced) return new(ModUse.Off, next == normal ? sentence : sentence + ModSaves.Return);
            string withoutIt = normal;
            if (named is not null && next != normal)
            {
                var look = mods.CheckWithoutAsync(last.Id);
                if (await Task.WhenAny(look, skip) == skip) return new(ModUse.Off);
                withoutIt = (await look)?.Cards ?? next;
            }
            string more = next == normal ? "" : withoutIt == normal ? ModSaves.Return : " Without mods the game has your normal saves, and those with mods stay as they are.";
            ModUse[] options = named is null ? [ModUse.Off, ModUse.Retry]
                : last.Without == "all" ? [ModUse.Off, ModUse.Omit, ModUse.Retry] : [ModUse.Omit, ModUse.Off, ModUse.Retry];
            int? answer = await question.Ask(show, "The last start", sentence + more, [.. options.Select(Label)], log: openLog);
            if (answer is null) return null;
            var use = options[answer.Value];
            if (use == ModUse.Off) return new(use);
            launch = new(use);
            if (use == ModUse.Omit) (launch, next) = (new(use, OmittedId: last.Id, OmittedName: named!.Mod.Quoted), withoutIt);
        }

        if (!saves.NeedsChoice(next)) return launch;
        var apart = running.FirstOrDefault(row => row.Apart && row.Mod.Id != launch.OmittedId);
        int? begin = await question.Ask(show, "Separate saves",
            $"{apart?.Mod.Quoted ?? "One of your mods"} keeps its saves apart from your normal ones. Begin with a copy of your normal saves?", ["&Yes, copy them", "&Begin empty"]);
        if (begin is null) return null;
        await port.WithSavesAsync("The game is running already.", now => now.Begin(withCopy: begin == 0));
        return launch;
    }
}
