<p align="center"><img src="docs/images/open-ape-logo.png" alt="Open-Ape" width="160"></p>

<h1 align="center">Open-Ape</h1>

<p align="center">Windows launcher for Ape Escape 3</p>

<p align="center">
<a href="https://github.com/Open-Ape/open-ape/releases"><img src="https://img.shields.io/github/v/release/Open-Ape/open-ape?include_prereleases&label=Download&style=for-the-badge&color=2ea043" alt="Download the newest version" height="40"></a>
</p>

<p align="center">
<a href="https://github.com/Open-Ape/open-ape/actions/workflows/build.yml"><img src="https://github.com/Open-Ape/open-ape/actions/workflows/build.yml/badge.svg" alt="Build and test"></a>
<a href="https://discord.gg/NeUzz78wzC"><img src="https://img.shields.io/badge/Discord-join%20us-5865F2?logo=discord&logoColor=white" alt="Discord"></a>
</p>

Open-Ape checks the ISO of your PlayStation 2 disc, downloads [the PC port of Ape Escape 3](https://github.com/Open-Ape/ae3-port)
and starts the game. You need your own disc image. The game runs directly on Windows without an emulator.

## Play

You'll need 64-bit Windows 10 (version 1909 or newer) or Windows 11 and a graphics card that supports Direct3D 11.

1. [Download the launcher](https://github.com/Open-Ape/open-ape/releases). Unpack `open-ape-…-windows-x64.zip`
   into a folder of your choice and run `Open-Ape.exe`.
2. Click **Choose disc image…** and select your `.iso` file. Open-Ape identifies the disc, then checks the whole
   file before the first launch. Keep the ISO where the game can read it.
3. Click **Get Ape Escape 3** to download the port. Once it's installed, click **Play**.

<p align="center"><img src="docs/images/launcher.png" alt="The launcher has recognised the American version of Ape Escape 3 and is ready to play" width="722"></p>

**Already playing?** To update the launcher, close it and replace `Open-Ape.exe` with the new copy.
The main screen shows the port version. Choose **Get it** when Open-Ape offers an update.
**Mods** needs launcher **0.1.2** and port **0.1.4** or newer.

Windows may warn you about the unsigned launcher. Windows 11's Smart App Control can block it.
If you're installing offline, download the port ZIP from [ae3-port releases](https://github.com/Open-Ape/ae3-port/releases)
on another PC, then use **Install from a file…** in Open-Ape. The launcher checks the files against the checksums
in the archive. Anyone can make an archive with matching checksums, so get it from the project's release page.

## Disc images

A single American, European or Japanese disc is enough. You can make a plain ISO on a PC with a DVD drive.
Unpack or convert compressed and split images such as `.chd`, `.cso`, `.zip` and `.bin`/`.cue` first.
Open-Ape won’t launch demos or beta discs.

| Disc | Supported ports | Languages and timing |
| --- | --- | --- |
| American | All versions | American English. Open-Ape also recognises the [US undub](https://github.com/Open-Ape/open-ape/issues/1) with Japanese voices. |
| European | 0.1.3 or newer | Choose English, French, German, Spanish or Italian in the game. Port 0.1.3 runs at 50 fps. From 0.1.4 the default is 60. To play at 50, select **Picture… → Frames per second → As on the PS2**. |
| Japanese | 0.1.3 or newer | Japanese menus, dialogue and text. |

Each region has its own saves. The recognised undub is the 2,187,141,120-byte image with the checksum in
[the disc list](src/games.json). A different patch or a rebuilt ISO may fail the check even if the file size matches.

### Using a second disc with the American game

With port 0.1.3 or newer, open **Settings → Regional content…**. For example, you can keep the American
menus and subtitles, choose Japanese voices and use the British names and notes for the monkeys.
That combination needs both extra images. You can also change phone calls, four costumes, the monkey in
the secret room and Tape 30 in the Home Theater.

With launcher 0.1.2 and port 0.1.4 or newer, you can also use the Japanese disc for **Films and cutscenes**
and **Title screen logo and song**. Menus and subtitles stay in American English.
[rekkuson](https://github.com/rekkuson) added both choices and expanded the voice and dialogue options.

Choose **Use only the American disc** to reset those choices. If you unplug a drive that holds one of the
extra images, **Play with American content** skips it for one session and keeps your settings.

## Mods

Open **Mods** beside **Settings**. Click a mod's name or press
**Space** on its checkbox. Each mod has a **Settings…** button. The main screen lists the active mods.
Changes take effect the next time you start the game.

The port includes three mods, all off by default.

- **New Game Plus** adds a second story and unlocks **Survival** at the title screen. **New Game** still
  starts the original story. Both stories use the same six save slots, so pick a free slot to keep both.
  The port backs up your normal saves before you first use them with New Game Plus. Best times still count.
- **Modern camera** puts the camera on the right stick. Jump with R1 and use your gadget with R2.
- **Cheats** includes unlimited lives, no damage and all gadgets. It uses separate saves even when
  New Game Plus is on.

### Finding the four cut rooms

The pirate harbour, fishing village, vent tunnel and twins' room use files from the Japanese disc.
The rest of New Game Plus works on all three versions.

If you're playing the American or European version, use **Choose the disc…** beside **New Game Plus**
and select your Japanese ISO. Open-Ape can reuse an image it remembers from an earlier game or from
**Regional content…**. If you're already playing the Japanese version, you have the files.

In the mod's **Settings…**, check **Lost places** and start or load a **New Game Plus** story.
For the twins' room, finish Seaside Resort and stand still in the ring of light at the TV Station.
The [New Game Plus guide](https://github.com/Open-Ape/ae3-port/blob/main/mods/new-game-plus/README.txt)
has directions to the other three rooms. You can also check which ISO the mod uses or forget it under **Lost places**.

### Adding your own mods

Drop one or more mod ZIPs onto the launcher, click **Add a mod…**, or put an unpacked mod in your `mods` folder.
Look for it under **Added by you**. Installing a newer version keeps your choices.

**Only allow code from a source you trust.** A mod that runs code can read or change files on your PC and
use the internet. Open-Ape keeps it off until you approve it. Pressing **Enter** cancels that prompt.
If the code changes, Open-Ape asks again.

If two added mods change the same thing, the higher one takes priority. Use **Alt+↑** and **Alt+↓** on the
list or **Up** and **Down** in the mod's settings. The same page lets you open its folder or **Remove** the
mod. Removal asks for confirmation and keeps your saves.

If the game fails to start, Open-Ape may offer to skip one mod or all mods for that launch. After two
consecutive failed starts it skips all mods once. Your selections stay in place.

### Finding and restoring saves

Close the game and open **Mods → Saves…** to see normal saves, saves with mods and dated backups.
The names below start with `cards` by default. If you picked another name, look for that name instead.
When choosing a whole player folder, review any requests to trust mod code before accepting.

- When a mod first needs separate saves, you can copy your normal saves or start empty. Turn off the
  mods that require separate saves to return to your normal ones. Your modded progress remains in
  `cards with mods`.
- Select **Put back** next to a backup to restore it. Open-Ape saves the current cards first. To undo
  the restore, look under **Copies made before you put others back**. Those copies are in
  `cards before mods` with `put back` after the date. They stay there until you delete them.

## Controls and picture

Open **Settings → Controls…** or **Settings → Picture…** with port 0.1.4 or newer. Older ports have
**Change the keys…** and basic picture settings. Changes in the launcher apply at the next start.

### Navigating with a controller

Use the D-pad or left stick to move. In the launcher, the F1 menu and startup prompts, the **bottom**
face button confirms and the **right** face button goes back or cancels.

| Controller | Confirm (bottom) | Back (right) |
| --- | --- | --- |
| Xbox | **A** | **B** |
| PlayStation | **Cross** | **Circle** |
| Switch 2 Pro Controller | **B** | **A** |

When asked whether to resume, the right button answers **No**. The original game keeps its own controls.
The guide at the bottom of the launcher follows your controller.
The launcher fills small screens when you use a controller. The file picker lists nearby matches first.
Choose **Look through the folders** to browse a memory card or another drive.

In the game, press **F1** to open the menu. With **Automatic**, click the touchpad if it is free.
Otherwise, hold both sticks down for one second. In the launcher, **Tab** moves between
settings, **Ctrl+Tab** changes tabs and **Esc** goes back.

### Changing the controls

- Under **Buttons**, select an action and press the new key or button. A binding can move from another action.
  Check both rows after the change. Check **Add instead of replacing** to keep both bindings.
  Click again or press the down arrow to choose from a list without a controller. The hints in the game
  still show the original buttons.
- To cancel, press **Esc** or wait ten seconds for a controller prompt to expire. To clear an optional
  row, use **Delete** or press **Left** twice on the D-pad.
- **Like modern games** makes the bottom button jump. R1 still jumps while your thumb swings a gadget.
  R2 uses the gadget previously assigned to the bottom button. **Usual** restores the original layout.
  You can switch back to **My own** until you close the launcher. Choose **Layout for** to set up
  different controller models separately.
- **Players and sticks** shows live controller input. Move a stick to identify each pad before assigning
  it to a player. Adjust vibration, trigger thresholds and stick response here.
- **Menu and speed** changes the in-game menu shortcut and fast-forward speed. By default, holding
  **Tab** in the game doubles the speed.

### Picture and game fixes

**Picture…** includes window size, detail, brightness, contrast, colour and an old TV effect.
Under **See farther**, **Original (PS2)** uses the game's usual drawing distance and is the default.
**Full detail** can show monkeys up to twice as far away and keeps some distant scenery in view.
It sharpens some textures and uses extra graphics memory. Some objects still pop in.
Switch under **F1 → Picture** and resume play to compare. Photos can show distant monkeys too.
Chance and sound timing can change slightly.
If the game starts to stutter, try **Detail** on **Auto** or set **See farther** to **Original (PS2)**.

**Settings → Game fixes** has four optional changes from port 0.1.3 onwards. All start off.
You can steady the camera at stage entry and shorten waits in the Space Station,
the TV Station and at the seaside. In port 0.1.4, **Kei’s jacket fix** keeps his knees
and undershirt from poking through in most poses. No change on the Japanese disc.

## Test coverage and bug reports

On the American disc, one player took 6 hours 15 minutes
to reach both endings as Yumi and catch all 449 monkeys across ports 0.1.0 and 0.1.1. Another reached
the first ending as Kei in about 4 hours 15 minutes across 0.1.0–0.1.2. Neither reported a crash.
Both used dedicated graphics cards.

Players reported stuttering in menus and cutscenes with 0.1.1 on a 10th-generation Core i5's integrated
graphics and severe slowdown on Intel HD Graphics 620. Port 0.1.2 targeted those slowdowns. We don't have
a follow-up from those PCs.

On port 0.1.3 a player spent 25 minutes with the European version and 20 with the Japanese version.
Automated runs reached both endings three times per region. We have no full player run for either
region. Most minigame testing was automated.

Two Windows 11 PCs ran the launcher, installed the port and updated it from 0.1.0 to 0.1.1.
We tested launcher navigation with a simulated controller on Windows. A player used the game's menu
with a DualSense connected, but we couldn't confirm which input opened it. We haven't tested the
launcher with a physical controller, on Steam Deck, on Windows 10 or on an ARM-based Windows PC.

For the test record shipped with your port, open **What has been tested**. The [port's test notes](https://github.com/Open-Ape/ae3-port#state)
may include newer results. Ape Escape 3 is the only game the launcher supports.

Report [game issues](https://github.com/Open-Ape/ae3-port/issues) or [launcher issues](https://github.com/Open-Ape/open-ape/issues),
or join [Discord](https://discord.gg/NeUzz78wzC). Include the launcher and port versions, your disc region,
the stage, what you did and the exact error. To find logs, open **Settings → Saves and logs**
and click **Open** next to **Logs**. Share only the relevant lines with personal paths removed. A session
folder can include saves and recorded inputs. Keep it, your ISO and any extracted game files private.

## What it does on your PC

Open-Ape checks GitHub for launcher and port updates when it starts. To disable those requests, uncheck
**Settings → New versions → Ask GitHub at every start**. Open-Ape reads your ISO locally without changing or
uploading it. You decide when to install updates. The previous port stays available until the new one
exits normally.

| Default location | Contents |
| --- | --- |
| `%LOCALAPPDATA%\Open-Ape` | Installed ports and launcher settings |
| `Documents\Open-Ape\Ape Escape 3` | Saves, mods, game settings and logs |

Use **Settings → Saves and logs → Use another folder…** to choose a different player folder, including one
that already contains your saves. To back up your progress, check `cards` under `[game]` in
`ae3-port.ini`. Copy that folder (usually `cards`) and any folders with the same name followed by
` with mods` or ` before mods`. Also copy the mods you added, `mods\list.json` and `ae3-port.ini`.
The INI file records which mod code you've
approved. Reset it and Open-Ape will ask again.

To uninstall, remove `Open-Ape.exe` and `%LOCALAPPDATA%\Open-Ape`. Keep your player folder if you want
to play again later.

## Build and test

For development, use Windows and the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).
To reproduce the 0.1.2 executable, use .NET SDK **11.0.101**, as pinned in the [release workflow](.github/workflows/release.yml).

```powershell
git clone https://github.com/Open-Ape/open-ape.git
cd open-ape
dotnet build src
dotnet test tests
```

Run `dotnet run --project src` to start the launcher. Set `OPEN_APE_HOME` to an empty folder to keep test
settings and saves separate from your own. `OPEN_APE_GITHUB` accepts a local server URL for testing updates.

By default, the tests use synthetic discs, a mock port, a simulated controller and a local server in place of
GitHub. They run on a hidden Windows desktop. After dependency restore, they need no network or game files.

| Optional environment variable | What to supply |
| --- | --- |
| `OPEN_APE_PICTURES` | A folder for screenshots of Controls and Picture |
| `OPEN_APE_SETTINGS_LIST` | A file containing the output of `ae3-port.exe --settings-list json` to check the port's labels at each text size |
| `OPEN_APE_MOD_PICTURES` | A folder for screenshots of the mod pages |
| `OPEN_APE_MOD_EXAMPLES` | The port's `docs/mods/examples` folder to compare byte for byte with [the launcher's test fixtures](tests/examples/README.md) |
| `OPEN_APE_MOD_PORT` | An `ae3-port.exe` with mod support to check its answers without starting the game |
| `OPEN_APE_JAPANESE_DISC` | Your Japanese ISO for an additional disc check |

`tools/package.ps1` builds the downloadable ZIP and writes the SHA-256 checksums. Compare the executable
if you're checking reproducibility. Different versions of PowerShell can produce different ZIPs.

## How it finds a port

Each entry in [`src/games.json`](src/games.json) identifies a game, its project page, the port repository and
the boot name, size and checksums for each known disc. The `runs` field gives initial support as `now`,
`later` or `never`. Demos and test discs use `never`. For other discs the installed port's manifest determines
compatibility. Before installation, Open-Ape checks the latest compatible release manifest.

### Release files

For a tag such as `v0.1.0`, attach `<port>-0.1.0-windows-x64.zip` and `<port>-0.1.0-windows-x64.json`,
where `<port>` is the repository name. The JSON has the contents of the ZIP's `manifest.json` plus
an `archive` entry for the ZIP itself. Open-Ape offers the newest release it understands, including
pre-releases.

This example shows the layout. Replace the placeholder sizes and checksums with the actual values.

```json
  { "format": 1, "name": "ae3-port", "version": "0.1.0", "date": "2026-12-23",
    "source": "https://github.com/Open-Ape/ae3-port/tree/v0.1.0",
    "program": "ae3-port.exe", "discs": ["<SHA-1 of the program on a disc that it runs>", "<the same for the next disc>"],
    "archive": { "name": "ae3-port-0.1.0-windows-x64.zip", "size": 0, "sha256": "" },
    "files": [ { "path": "ae3-port.exe", "size": 0, "sha256": "" } ] }
```

List every file except `manifest.json` in `files`. Open-Ape displays `TESTED.txt` under **What has been tested**
and reads the default settings from `<port>.ini`.

### Starting the game

Open-Ape starts the executable named by `program`. For Ape Escape 3 the command has this form.

```text
ae3-port.exe --settings "<player folder>\ae3-port.ini" --disc "<path to ISO>"
```

The port can store saves and logs relative to the settings file. Closing the launcher leaves the game running.
With port 0.1.4 or newer, `--regional off` skips content from a missing second disc for one session.
Older versions use a temporary `<port> (this time).ini` beside the player settings.

Exit code 0 means a normal exit. Open-Ape treats code 1 during the first minute as a failed start.
For other abnormal exits it offers to open the newest folder in `logs`.

### Settings and mods

Open-Ape looks for `key` under `[menu]` in the supplied INI before showing **Controls…** and **Picture…**.
The port must support two queries without opening a window.

- `--settings-list json` returns one line describing keys, buttons and settings, including their labels,
  types, limits and defaults. If the response is unusable, Open-Ape shows the basic settings.
- `--controllers json` reports connected controllers on the first line, then on each change until input closes.

**Mods** requires port 0.1.4 or newer and an `on` entry under `[mods]`. Open-Ape appends `--check-mods json`
to the launch command to check compatibility without starting a game. The port returns one line for itself
and one per mod. For mods that use a second disc, `from_disc` describes the content and the image status.
The Japanese ISO path goes in `jp_disc` under `[game]`.

The launcher saves the order, enabled mods and choices in `mods\list.json`. Code approvals go in
`[allowed code]` in the player's INI, one `<id> = <code_sum>` per line. `--without <id>` skips one mod
and `--mods off` skips all mods for one launch. Combine either with `--check-mods json` to find out
which saves that launch would use.

## Thanks

[OpenGOAL](https://github.com/open-goal/launcher) inspired the version rollback and quick access to logs.
[Zelda 64: Recompiled](https://github.com/Zelda64Recomp/Zelda64Recomp) influenced the main screen.
[Ship of Harkinian](https://github.com/HarbourMasters/Shipwright) influenced how Open-Ape identifies discs by checksum.
The launcher uses no code from those projects.

We used AI tools to help write documentation and test the launcher.

## License

GNU General Public License v3.0 ([LICENSE](LICENSE)). Read [LEGAL.md](LEGAL.md) before you send anything.

Open-Ape is an unofficial fan project. It is not affiliated with or endorsed by Sony Interactive Entertainment. Ape Escape
and PlayStation are its trademarks, used here only to identify the games and the console.
