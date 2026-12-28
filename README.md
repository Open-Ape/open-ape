<p align="center"><img src="docs/images/open-ape-logo.png" alt="Open-Ape" width="160"></p>

<h1 align="center">Open-Ape</h1>

<p align="center">Play Ape Escape 3 on your PC, from your own disc.</p>

<p align="center">
<a href="https://github.com/Open-Ape/open-ape/releases"><img src="https://img.shields.io/github/v/release/Open-Ape/open-ape?include_prereleases&label=Download&style=for-the-badge&color=2ea043" alt="Download the newest version" height="40"></a>
</p>

<p align="center">
<a href="https://github.com/Open-Ape/open-ape/actions/workflows/build.yml"><img src="https://github.com/Open-Ape/open-ape/actions/workflows/build.yml/badge.svg" alt="Build and test"></a>
<a href="https://discord.gg/NeUzz78wzC"><img src="https://img.shields.io/badge/Discord-join%20us-5865F2?logo=discord&logoColor=white" alt="Discord"></a>
</p>

Ape Escape 3 came out for the PlayStation 2 in 2005. Its *port* is the game's own program, made to run on Windows: no console
and no emulator is needed. Open-Ape is the launcher for it. It looks at the image of your disc, gets the port, keeps it up to
date and starts it.

## Play

1. **[Download](https://github.com/Open-Ape/open-ape/releases)** the file `open-ape-…-windows-x64.zip`, unpack it into any
   folder and start `Open-Ape.exe`.
2. **Choose the image of your disc**, an `.iso` file. It can be the American, the European or the Japanese version. A PC with a DVD
   drive can make one from the disc. Open-Ape also recognises the US undub with Japanese voices
   (2,187,141,120 bytes). It checks the entire image, so other patches or rebuilds may give a different result.
3. Press **Get Ape Escape 3**, and when it is there, **Play**.

<p align="center"><img src="docs/images/launcher.png" alt="The launcher has recognized the American version of Ape Escape 3 and is ready to play" width="722"></p>

From then on it is only *Play*. When there is a newer version of the port, the launcher says so, and you decide.

- **One disc is enough,** and it can be the American, the European or the Japanese one. The launcher says which one it is. Which of
  them can be played is up to the version of the port: 0.1.2 and older ones only run the American disc, and the other two need 0.1.3
  or newer. If the port on your PC is too old for your disc, the launcher says so and offers the newer one.
- **The European version** has English, French, German, Spanish and Italian. You choose the language in the game's own menu. It runs at
  60 pictures a second with port 0.1.4 or newer, and at 50, as on the console, with 0.1.3. **The Japanese version** is all in Japanese. The three versions have separate saves, as on the
  console.
- **With the American disc** the game can take some things from an image of your own European or Japanese disc: voices, the names and
  notes of the monkeys, four costumes, the monkey in the secret room, and one tape of the Home Theater. Nobody needs that to play.
  *Settings*, *Regional content* has the choices, and one button there goes back to the American disc alone. If the other image is
  gone one day, the launcher says so before the start and offers to play without it. (Port 0.1.3 or newer.)
- **Game fixes** in the settings are four switches for things that the original does not do so well. They are off until you want them:
  a steady camera when a stage begins, shorter pauses in the Space Station, shorter waits in the hub and at the seaside, and a jacket
  that stays off Kei's knees. The jacket is only for the American and the European disc, because Kei has another model on the
  Japanese one. (Port 0.1.3 or newer.)
- **You need your own copy of the game.** No game file is part of this project, and none may be added to it.
- **The PC** needs Windows 11, or Windows 10 from version 1909 on (64 bit), and a graphics card with Direct3D 11. Nothing has to be
  installed.
- **Windows may say that it does not know this program,** because it is not signed: *More info*, then *Run anyway*. Where
  *Smart App Control* of Windows 11 is on, programs without a signature do not run at all.

## Mods

With port 0.1.4 or newer, choose **Mods** beside **Settings**. All three mods start off. Click a name or press
**Space** on its box to switch it on or off. **Settings…** beside the name lets you change that mod. The game’s
card shows which mods are on. Changes apply the next time you play.

- **New Game Plus** adds a story to the main menu. Choose **New Game** for the original story or **New Game Plus**
  for the restored places, fights and more. Both stories use your normal save slots. The game copies your saves once
  before you first play with this mod. Best times work as usual. You can also choose **Survival** from the start.
- **Modern camera** lets you look around with the right stick. R1 jumps, R2 uses your gadget.
- **Cheats** offers no damage, endless lives, all gadgets and more. It has its own saves, even with New Game Plus on.

**Four cut rooms need the Japanese disc.** Without it, New Game Plus leaves out the pirate harbor, fishing
village, vent tunnel and twins’ room. Everything else works with the disc you have. If you play the Japanese
version, you already have the rooms. For the American and European versions, Open-Ape uses a Japanese disc image
it knows from an earlier game or from **Regional content**. You can also use **Choose the disc…** beside
New Game Plus. Check **Lost places** in its settings to see which image it uses or to forget it.

### Mods you add

Choose **Add a mod…** or drop one or more mod zips on the window. You can also put an unpacked mod in the **mods**
folder. Look under **Added by you**. Open **Settings…** beside its name to see the folder or remove the mod.
**Remove** asks first and keeps your saves. If two of your mods change the same thing, the higher one counts.
Move them with **Up** and **Down** in their settings or **Alt+↑** and **Alt+↓** on the list.

- **A newer version of a mod** takes the place of the old one when you add it, and your choices stay as they are.
- **A mod you add that contains program code** stays off until you allow it. It can read and change your files and use the internet.
  Only switch it on if you trust the person you got it from. Enter cancels the question. If the code changes,
  you decide again.
- If a start goes wrong, the launcher can offer to leave out one mod or all mods for one start. After two failed
  starts in a row it leaves them all out once. The list stays as you set it.
- **Saves…** shows your normal saves, the ones kept apart and dated copies. Some mods always keep their saves apart.
  You can begin with a copy of your normal saves or start empty. Without such a mod the game uses your normal saves
  again, and the others wait for you. **Put back** restores a dated copy and keeps the saves it replaces, so you can undo it.
  Those lie in `cards before mods`, with `put back` behind the date, and nobody but you ever deletes them.

## Controls and picture

In **Settings**, choose **Controls…** or **Picture…**. Both need port 0.1.4 or newer. Older versions offer
**Change the keys…** and the main picture settings. Changes apply the next time you play.
With port 0.1.4 or newer, **F1** opens the menu while you play. You can change the menu key in **Controls…**.

- **Buttons:** choose a line and press the key for it, or the button of your controller. If that already did something else, the
  two change places, and the launcher says so. *Delete* takes a key or button away where the game's menus can do without, and *Esc*
  leaves everything as it is. *Add instead of replacing* gives a line a second one. Another click, or the down arrow, shows a list of all
  buttons of a controller, if you have none at hand. The hints in the game still show the original buttons.
- **Like modern games** makes the lower button jump. R1 still jumps as well, for when your right thumb swings a gadget, and R2
  uses the gadget of the lower button. *Usual* brings the original buttons back. A layout that you had made yourself stays there as
  *My own* until you close the launcher. If you have controllers of several kinds, each kind can have buttons of its own: choose it
  under *Layout for*.
- **Players and sticks** shows what a controller does while you move it, so you can try the sticks and see which of two is which.
  Each player can have a controller of their own. How strongly it shakes, how far you have to pull a trigger and how directly the
  sticks answer are here, too.
- **Menu and speed** has the key and the button for the menu in the game, and the speed for fast forward: while you hold *Tab*,
  the game runs twice as fast, or faster if you like.
- **Picture** has detail, brightness, contrast and color, the look of an old television, and the size of the window.

Use the directional buttons or left stick from the first page through **Mods**, questions and the file picker.
**A** selects and **B** goes back, including on Nintendo controllers. On PlayStation controllers use **Cross** and **Circle**.
The guide at the bottom follows your controller. With a controller on a small screen, Open-Ape fills the screen.
When you choose a file, Open-Ape lists nearby matches first. Select **Look through the folders** to browse a memory card or drive.

On **Controls…**, select a setting to change it. If Open-Ape asks for a button, wait ten seconds to keep the old one.
To clear an optional binding, highlight it and press **Left** twice on the directional pad.
In the game, press both sticks for one second to open the menu. On a PlayStation controller with a free touchpad, click it instead.
With a keyboard, *Tab* moves to the next setting, *Ctrl+Tab* changes tabs and *Esc* goes back.

We tested these paths with a simulated controller on Windows. We haven’t tested a physical controller or a Steam Deck.

## This is a test version

A player has finished the American version with it: as Yumi, from a new game through both ends, with every monkey of the stages, in
a good six hours. Another one has finished the story as Kei, in a good four hours. The game never stopped for either of them.

Both have a PC with a fast graphics card. Two more tried version 0.1.1 without one: on the graphics of a Core i5 of the 10th
generation sound and picture stuttered in cutscenes and menus, and on Intel HD Graphics 620 it was far too slow. Version
0.1.2 was made for PCs like these. Most of the mini games were only run by a script.

The European and the Japanese version have been played by a person for half an hour in all, not from a new game yet. A script
has played each of them three times from a new game to both ends, as Yumi and as Kei, and nothing stopped.

[The whole list](https://github.com/Open-Ape/ae3-port#state) says what was tried and what was not. The launcher shows the list
that came with your version under *What has been tested*; the one on the page can be newer.

If something goes wrong, tell us on [Discord](https://discord.gg/NeUzz78wzC) or in the
[issues of the port](https://github.com/Open-Ape/ae3-port/issues). A button in the settings opens the folder with the logs.

The launcher itself works on two PCs with Windows 11: it got the port, started it and brought it from 0.1.0 to 0.1.1. Not tried
yet: Windows 10, and Windows on a processor from ARM.

## Games

| Game | Port | State |
|---|---|---|
| Ape Escape 3 (PlayStation 2) | [ae3-port](https://github.com/Open-Ape/ae3-port) | Test version. Runs with the American, the European or the Japanese disc (0.1.2 and older: only the American one) |

Ports of other Ape Escape games may follow. Nothing has been started for them.

## What it does on your PC

- **Your disc image** stays where it is, and nothing in it is changed. The launcher first reads the list of files and the game's
  program in it; that takes less than a second and tells which game and version it is. Then it reads the whole file to find out
  whether the copy is complete, once for each image. It needs a plain `.iso` file; compressed or split ones (`.chd`, `.cso`, `.zip`,
  `.bin`/`.cue` and so on) have to be unpacked or converted first.
- **The port** comes from its [releases](https://github.com/Open-Ape/ae3-port/releases). Every file is compared with its check
  sum before it is used, and the version before stays until the new one has run once. Without a network, *Install from a file…*
  takes the same archive from a disk. Only take one that comes from that page: the launcher sees whether it is complete, not who has
  made it.
- **Nothing is sent anywhere,** and nobody counts anything. At its start the launcher asks GitHub for the newest version of the
  port and of itself. You can switch that off in the settings.
- **Your saves, mods, settings and logs** are in `Documents\Open-Ape\Ape Escape 3`, and no new version touches them. In the settings
  you can choose another folder, also one with saves that you already have.
  To back up your progress and choices, keep every folder whose name starts with `cards`, the mods you added,
  `mods\list.json` and `ae3-port.ini`. The settings file also holds the permissions you gave to mod code.
  If you reset the file, Open-Ape asks again before that code can run.
- **To remove everything,** delete `Open-Ape.exe` and the folder `%LOCALAPPDATA%\Open-Ape`, and your saves if you do not want
  them any more.

## Build and test

You need Windows and the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```powershell
git clone https://github.com/Open-Ape/open-ape.git
cd open-ape
dotnet build src
dotnet test tests
```

`dotnet run --project src` starts the launcher. The tests make their own tiny disc images and a tiny port, and they play GitHub
themselves, so they need no game and no network. Their windows are on a desktop that no screen shows.

The tests of the pages *Controls* and *Picture* use a made-up controller. If `OPEN_APE_PICTURES` names a folder, they put pictures
of the pages there. `OPEN_APE_SETTINGS_LIST` can name a file with the answer of a real port to `--settings-list json`, to see its
words in every size.

`OPEN_APE_MOD_PICTURES` names a folder for pictures of the pages about mods. Their tests use the examples in
[`tests/examples`](tests/examples/README.md), which are those of the port. If you have its source, name its folder
`docs/mods/examples` in `OPEN_APE_MOD_EXAMPLES`, and both have to be the same, byte for byte. `OPEN_APE_MOD_PORT` can name an
`ae3-port.exe` with mod support. Then the tests compare its answers as well, without a disc and without starting a game. One more test reads an image of your own
Japanese disc if `OPEN_APE_JAPANESE_DISC` names it.

To try things without touching your own files, name a folder for everything in the environment variable `OPEN_APE_HOME`. With
`OPEN_APE_GITHUB` the launcher asks a server on the same PC in place of GitHub.

`tools/package.ps1` makes the download with its check sums. The same source and the same SDK give the same `Open-Ape.exe`, byte
for byte, so you can compare a release with a build of your own.

## How it finds a port

For authors of a port, an entry in [`src/games.json`](src/games.json) is all it takes: the name of the game, the page and the
GitHub repository of the port, and the known discs with boot name, size and check sums. `runs` says whether the port runs a disc
`now`, `later` or `never` (demos and test versions). That is only a first guess for `now` and `later`: the `discs` in the manifest of
the version on this PC decide, or, if there is none yet, those of the newest version on GitHub.

- **A release** has a tag such as `v0.1.0` and two files: `<port>-0.1.0-windows-x64.zip` and `<port>-0.1.0-windows-x64.json`.
  `<port>` is the name of the repository. The JSON file is the `manifest.json` of the archive and names the archive as well. The
  newest version whose `format` the launcher knows is offered, also if it is marked as a pre-release.

  ```json
  { "format": 1, "name": "ae3-port", "version": "0.1.0", "date": "2026-12-23",
    "source": "https://github.com/Open-Ape/ae3-port/tree/v0.1.0",
    "program": "ae3-port.exe", "discs": ["<SHA-1 of the program on a disc that it runs>", "<the same for the next disc>"],
    "archive": { "name": "ae3-port-0.1.0-windows-x64.zip", "size": 0, "sha256": "" },
    "files": [ { "path": "ae3-port.exe", "size": 0, "sha256": "" } ] }
  ```

  `files` names every file in the archive except `manifest.json`; the launcher does not care how they are arranged. A `TESTED.txt`
  is shown as *What has been tested*, and `<port>.ini` has the usual settings.
- **The start** is `<port>.exe --settings "<folder of the player>\<port>.ini" --disc "<image>"`. The program may put saves and
  logs into the folder of that file. The game goes on when the launcher is closed.
  For a start without the content of a second disc that is gone, the settings are a copy beside it, `<port> (this time).ini`.
- **The pages for controls and picture** are only there if `<port>.ini` has a `key` in its part `[menu]`. Then the program must
  answer two questions without opening a window. `--settings-list json` gives one line with the names of its keys and buttons and
  with every setting: its words, its kind, its limits and its usual value. `--controllers json` gives a line with all controllers
  at the start and at every change, until its input is closed. The words on the pages are those of the port, and what the player
  changes goes into the settings file. If the answer is of no use, the simple settings are there instead.
- **Mods** needs version 0.1.4 or newer with an `on` entry in the `[mods]` part of the supplied settings.
  The launcher adds `--check-mods json` to the start command to read one line for the port and one per mod.
  The port decides which mods fit, and it can take as long as it needs to read large ones. The launcher writes the order, choices
  and ticks in `mods\list.json`. The `[allowed code]` section of the player's settings holds one `<id> = <code_sum>`
  line for each permission. A single start can leave out a mod with `--without <id>` or go without mods with `--mods off`.
  Together with `--check-mods json` they start nothing, and the answer says which saves such a start would use.
  With port 0.1.4 or later, `--regional off` skips the second disc for one start and keeps the player's settings file.
  If a mod takes files from a second disc, its line has a `from_disc` that says what they are and how it stands with the image. The
  image is the `jp_disc` in the part `[game]`.
- **The end:** 0 is a normal one, 1 means that the program could not start and has said why, and everything else is a stop. After
  a stop a button opens the newest folder in `logs`.

## Thanks

Before this was written, we looked at how other launchers of this kind behave. [OpenGOAL's](https://github.com/open-goal/launcher)
gave us two ideas: versions of the port lie side by side with a way back, and the logs are one click away.
[Zelda 64: Recompiled](https://github.com/Zelda64Recomp/Zelda64Recomp) shows how few choices a first page needs, and
[Ship of Harkinian](https://github.com/HarbourMasters/Shipwright) recognizes a copy of the game by its check sum before anything else
happens. No code was taken from them.

## License

GNU General Public License v3.0 ([LICENSE](LICENSE)). Read [LEGAL.md](LEGAL.md) before you send anything.

Open-Ape is an unofficial fan project. It is not affiliated with or endorsed by Sony Interactive Entertainment. Ape Escape
and PlayStation are its trademarks, used here only to identify the games and the console.
