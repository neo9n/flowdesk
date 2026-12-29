# FlowDesk

A Windows focus timer where every minute is a pearl. Pearls wait in the top globe (time left) and drop into the bottom one as minutes pass (time spent). Built with C#, .NET 8 and Avalonia.

## Install

Paste this into PowerShell on Windows 10 or 11 (64-bit):

```powershell
irm https://raw.githubusercontent.com/neo9n/flowdesk/main/install.ps1 | iex
```

Or download `FlowDeskApp-win-Setup.exe` from the [latest release](https://github.com/neo9n/flowdesk/releases/latest). No admin rights needed. FlowDesk isn't signed with a paid certificate, so Windows may show a warning the first time.

**Updates:** FlowDesk looks for a new version when it opens and offers it on the main screen. You can also check from Settings.

**Uninstall:** Windows Settings, Apps, FlowDesk. Your sessions stay in `%LOCALAPPDATA%\FlowDesk`; delete that folder too if you want them gone.

## Using it

- **Start, pause, resume:** the main button, or Space.
- **Length:** click the big time. Presets or any length, up to 180 min focus and 60 min break.
- **End session:** ends early and keeps the minutes you did (from one minute up).
- **History:** five weeks as a calendar of pearls. Click a session name to rename it. Deleting can be undone for six seconds.
- **Full screen:** the corner icon or F11. While you focus, the icons and pointer fade after three seconds. Esc leaves.
- **Mini timer:** a small always-on-top window. Drag it anywhere, double-click it to go back.
- **Settings:** daily goal, sounds (a focus session is silent by default, with sound only at the start and end), volume, always on top, reduce motion, CSV export.
- Esc closes whatever is open.

## Your data

Everything stays in `%LOCALAPPDATA%\FlowDesk`:

- `sessions.json`: every session. `sessions.json.bak` is the previous save, used if the main file is ever damaged.
- `settings.json`: your settings.
- `unfinished.json`: the session in progress, so closing the app or a crash doesn't lose it.

## Options

- `--updates PLACE`: look for updates in another GitHub repository or a local folder (for testing).
- `--data DIR`: use another data folder.
- `--selftest`, `--verify`: run the checks without a window.
- `--soundtest`: play every sound.
- `--autostart N`: run an N-second demo session in a temporary data folder and write `demo-state.txt` next to the exe.

## Development

Needs the .NET 8 SDK or later. `dotnet run` starts it.

To release a new version:

1. Run `.\release.ps1 1.0.1` with the new version number. It builds, runs the checks and makes the installer. Keep the `Releases` folder: the next version uses it to make a small update instead of a full download.
2. Commit and push the code.
3. Create a GitHub release tagged `v1.0.1` and attach every file from `Releases\upload-1.0.1`.

People who have FlowDesk installed are offered the update the next time they open it.

## Credits

Manrope typeface, SIL Open Font License (`Assets/Fonts/LICENSE.txt`).
