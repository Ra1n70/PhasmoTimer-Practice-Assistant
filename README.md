# PhasmoTimer Practice Assistant

English · [简体中文](README.zh-CN.md) · [Download the latest release](https://github.com/Ra1n70/PhasmoTimer-Practice-Assistant/releases/latest)

A compact, transparent Windows overlay for Phasmophobia timers and practice. It runs as a separate executable and reads supported game builds locally. No files need to be placed in the game folder.

## Respect other players

**Do not use this mod in multiplayer lobbies with strangers. Do not affect other players' gameplay experience.** Use it for solo practice, or in a private lobby with friends who have agreed to its use. Do not reveal the ghost type to others without their consent.

This is an unofficial tool, not affiliated with Kinetic Games. Reading game memory and displaying hidden information does not guarantee protection from enforcement or bans. Use it at your own risk.

## Features

- **Incense:** record ignition timestamps and elapsed time; cancel an incorrect ignition. Entries leave the visible list after 180 seconds, but the latest uncancelled ignition remains available for the next hunt interval. This does not detect whether incense affected the ghost.
- **Hunts:** automatically start and stop duration measurement. The final duration freezes at hunt end. Attaching during an existing hunt measures from attachment only.
- **Crucifix:** record each detected use, with optional 20s and 25s cooldown sounds. These are reference reminders, not a prediction of the next hunt.
- **Hunt history:** keep the last five starts, with previous hunt end → next hunt start and latest uncancelled ignition → next hunt start. Values freeze at hunt start. Unknown intervals show `—`.
- **Ghost speed:** estimate movement over about one second automatically, or tap F10 along with audible footsteps. Manual measurement needs at least six reasonably even taps.
- **Speed reference:** choose the actual difficulty multiplier manually (50%, 75%, 100%, 125%, 150%). The reference is normalized to **100%**: blue below 1.6 m/s, green 1.6–1.8 m/s, yellow above 1.8 m/s. Line-of-sight acceleration can also appear fast. Speed alone cannot identify a ghost; stops, turns and network updates affect readings.
- **Practice ghost display:** optional, off by default in release packages. Solo/host mode reads the original type. **Guest mode is a reference to the synchronized behavior type; a Mimic may show its imitated type.** Switching off immediately hides it and stops identity reads.
- **Overlay:** 270px width, topmost, adjustable background opacity, expandable controls and hotkey help inside the window.
- **Languages:** expand the panel and choose **Language → English / 简体中文**. The change is immediate, preserves timers/history and is remembered on exit.

## Run

1. Extract `PhasmoTimer.zip` into a writable folder, such as your Desktop. Keep all extracted files together; the EXE alone is not sufficient.
2. Run `PhasmoTimer.exe`, then start Phasmophobia (or use **Launch game**). A borderless/windowed game mode is recommended if exclusive fullscreen hides the overlay.
3. Expand with **Shift+F10**. Set the ghost speed multiplier to match your difficulty. Enable practice display only when appropriate.

**No SDK is needed to run the helper.** Try launching it first. Only if Windows reports a missing .NET runtime, install the **Windows x64 .NET 6 Desktop Runtime** from [Microsoft](https://dotnet.microsoft.com/en-us/download/dotnet/6.0). The SDK mentioned below is only for developers building from source.

One download contains both languages. It starts in Simplified Chinese; choose English / 简体中文 in the expanded panel to switch languages. No Steam installation path edits or teammate installation are required. The helper follows the local game process: when the game exits it resets/hides, and when the game restarts it reappears. It must remain running for this behavior. Running the EXE again brings the existing window back.

## Default hotkeys

Hotkeys are registered only while the game or helper is in the foreground. If a key is already occupied, the overlay reports the conflict; close the conflicting program or customize `Hotkeys` in `settings.json` while the helper is closed.

- **F6:** record incense ignition.
- **F7:** start/end hunt.
- **F8:** start/reset crucifix timer.
- **F9:** cancel the latest ignition, including one removed from the visible list.
- **F10:** tap with footsteps for manual speed measurement.
- **Shift+F6:** show/hide the window.
- **Shift+F7:** cancel hunt.
- **Shift+F8:** cancel crucifix timer.
- **Shift+F9:** reset all timers and records.
- **Shift+F10:** expand/collapse controls.
- **Shift+F11:** clear footstep taps.

## Compatibility and limitations

Host and guest state can differ. Network delays, missed transitions, attaching late and version changes can affect observations. Automated checks and UI tests do not replace live in-game verification. Correct an incorrect timer manually. No original game binaries, extracted metadata or loader are included in this project or its release packages.

## Settings and diagnostics

Settings are stored beside the EXE in `settings.json`; examples are in `settings.example.json`. `Language` accepts `en` or `zh-CN`. Logs and `sync-status.json` are local diagnostics. Do not upload personal settings, logs or memory probe output to a public repository without checking them.

## Build from source

On Windows x64, install the .NET 6 SDK, then run:

```powershell
.\build.ps1
.\package.ps1
```

Close the helper before building. `build.ps1` builds the desktop app, runs the Core checks and copies the five runtime files to the project root. It uses `tools/sdk/dotnet.exe` if locally available, otherwise `dotnet` from PATH. `package.ps1` creates one bilingual runtime ZIP (`PhasmoTimer.zip`) and a clean source ZIP in `dist/` using explicit file allowlists.

The public source consists of `src/Core` (timers, read-only memory and language resources), `src/Desktop` (overlay and automatic reader), and `src/Tests` (checks and optional live diagnostic probes). `tools/`, `analysis/`, personal diagnostics and build caches are excluded. Put source files in the GitHub repository; attach the runtime ZIP to a GitHub Release.
