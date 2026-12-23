<p align="center"><img src="docs/images/open-ape-logo.png" alt="Open-Ape" width="160"></p>

<h1 align="center">Open-Ape</h1>

<p align="center">
<a href="https://github.com/Open-Ape/open-ape/actions/workflows/build.yml"><img src="https://github.com/Open-Ape/open-ape/actions/workflows/build.yml/badge.svg" alt="Build and test"></a>
<a href="https://discord.gg/NeUzz78wzC"><img src="https://img.shields.io/badge/Discord-join%20us-5865F2?logo=discord&logoColor=white" alt="Discord"></a>
</p>

The launcher for the PC ports of Ape Escape games: choose the image of your own disc, see whether it can be used, and play.

> **There is nothing to play yet, and no download.** The launcher can already check your disc image, but the first port is
> still in early development. You will need your own copy of the game; no game file is part of this repository, and none may
> be added.

<p align="center"><img src="docs/images/launcher.png" alt="The launcher has recognised the American version of Ape Escape 3" width="724"></p>

## Games

| Game | Port | State |
|---|---|---|
| Ape Escape 3 (PlayStation 2) | [ae3-port](https://github.com/Open-Ape/ae3-port) | In early development. The American version comes first, the European and the Japanese one later |

Ports of other Ape Escape games may follow. Nothing has been started for them.

## What it does with your disc image

Choose the `.iso` file made from your disc, or drop it on the window. The launcher first reads the list of files and the
game's program in the image; that takes less than a second and tells which game and version it is. Then it reads the whole
file to find out whether the copy is complete. A good copy needs that only once.

It needs a plain `.iso` file. Compressed or split ones (`.chd`, `.cso`, `.zip`, `.bin`/`.cue` and so on) have to be unpacked
or converted first. The file stays where it is, nothing in it is changed and nothing is sent anywhere. The launcher remembers
its place, and whether the copy was complete, in `%LOCALAPPDATA%\Open-Ape\launcher.json`.

## Build and test

You need Windows and the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```powershell
git clone https://github.com/Open-Ape/open-ape.git
cd open-ape
dotnet build src
dotnet test tests
```

`dotnet run --project src` starts the launcher. The tests make their own tiny disc images, so they need no game. To try
things without touching your own settings, name another file for them in the environment variable `OPEN_APE_SETTINGS`.

## How it finds a port

For authors of a port, an entry in [`src/games.json`](src/games.json) is all it takes: the name of the game, the page of the
port, its program relative to the launcher, and the known discs with boot name, size and check sums. `runs` says whether the
port runs a disc `now`, `later` or `never` (demos and test versions). Play can be pressed when the program is there and the
chosen disc is complete and marked `now`. It starts the program with one argument, the disc image, and the game goes on when
the launcher is closed: `ae3-port\ae3-port.exe --disc <image>`. The image is not looked at again at that moment, so the port
has to say so itself if the file is gone.

## License

GNU General Public License v3.0 ([LICENSE](LICENSE)). Read [LEGAL.md](LEGAL.md) before you send anything.

Open-Ape is an unofficial fan project. It is not affiliated with or endorsed by Sony Interactive Entertainment. Ape Escape
and PlayStation are its trademarks, used here only to identify the games and the console.
