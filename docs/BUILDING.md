# Building OpenPlane

Back to the [front page](../README.md).

## Repository layout

| Path | What |
|---|---|
| `src/OpenPlane.Core` | Shared library (.NET Standard 2.1) |
| `src/OpenPlane.App` | The desktop app |
| `src/OpenPlane.Cli` | Command-line tool: `openplane convert <Flyout craft folder> -o plane.oplane`, `openplane inspect plane.oplane` |
| `src/OpenPlane.Mod` | The Nuclear Option mod (BepInEx 5 plugin, Blueprinter add-on) |
| `tests/` | Tests |
| `docs/FIRST-PLANE.md` | For players: the guide "Your first plane" |
| `docs/FORMAT.md` | The `.oplane` file format |
| `licenses/` | Licence texts the release ships (the rest are copied from the packages by `tools/package.ps1`) |
| `tools/package.ps1` | Builds the release zips |

## Building

You need the .NET 10 SDK. Building the mod also needs references from your own copy of Nuclear Option:
copy `Assembly-CSharp.dll`, `Mirage.dll`, `UniTask.dll`, `Newtonsoft.Json.dll`, `Unity.TextMeshPro.dll` and `UnityEngine.UI.dll` from
`<game>\NuclearOption_Data\Managed` into `lib/game`, and the Blueprinter DLL into `lib/blueprinter`.
These files belong to their owners and are never committed.

```
dotnet build OpenPlane.sln -c Release
dotnet test
```

The version is set once, in `Directory.Build.props`. `tools/package.ps1` builds the release zips into `out/release`; it
refuses to make them if a shipped file would contain debug symbols or a path from your computer, or if a licence text
is missing.

Run the app from the build output: `src/OpenPlane.App/bin/Release/net10.0/OpenPlane.exe` opens the window.
`OpenPlane.exe --serve --port 5173` serves the same page to your browser instead (handy for development).
Other options (they override Settings for that session only): `--game-dir`, `--planes-dir`, `--flyout-dir` (repeat for
more than one), `--data-dir` (settings, drafts, deleted planes), `--downloads-dir`, `--mod-dir` (the folder with the
mod files to install; default: `mod` next to the app), and `--no-external` (don't start Steam or open folders; log
those actions instead). `--help` lists them. Without the game's DLLs in `lib/game` the app still builds, but it has no
mod files to install and Settings says so.

Options in `BepInEx/config/com.meta.openplane.cfg`: `[Multiplayer]` `AllowOpenPlanePlanes`,
`AiFliesOpenPlanePlanes`, `MaxThrustToWeight` and `MaxHardpoints` (host settings, 0 = no limit; the app's Settings
screen sets them), `[Paths]` `ExtraAircraftFolder` (a
second planes folder; the app sets it), and for developers `SelfTest` (spawns every OpenPlane plane in a running
single-player mission and logs how it flies) and `DumpPrefabs` (writes a stock plane's structure to a text file).

Files can be passed on the command line to import them: `OpenPlane.exe "Kite.oplane" "Host planes.zip"`. When an
OpenPlane window is already open, a second start hands the files to it.
