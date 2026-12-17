# Native Map Travel

Fast-travel directly from the in-game world map in *Hollow Knight: Silksong* (base game and *Sea of Sorrow*).

Hover over any discovered bench pin—or optionally an unlocked Bellway station or Ventrica stop—on the zoomed map and hold the warp button briefly to travel there with a standard fade and bench respawn transition.

## Features

- **Native map integration** — Works directly on the zoomed world map with no separate warp menu or toggle mode.
- **Controller-first navigation** — Subtle magnetic pin snapping when panning near eligible pins, paired with a tooltip showing destination name, area, device-matched button prompt (Xbox / PlayStation / Switch / Keyboard), and hold progress.
- **Hold-to-warp** — Brief hold (`0.4s` default) avoids accidental triggers and preserves normal map marker placement on empty map space.
- **Dynamic pin discovery** — Reads pins, scene respawn metadata, and unlock flags directly from the game, backed by an override table for edge cases and multi-bench rooms. Does not alter vanilla save files.
- **Soft-lock protection** — Blocks warping during boss encounters, locked combat arenas, capture sequences, memory/cutscene states, and active transitions.
- **Live configuration** — Configurable in-game via [BepInEx Configuration Manager](https://github.com/BepInEx/BepInEx.ConfigurationManager) (`F1`).

## Configuration

All options live in `BepInEx/config/com.projectbuddle.silksong.nativemaptravel.cfg`:

| Setting | Default | Description |
| --- | --- | --- |
| `RestrictionMode` | `OutsideBossAndScriptedLocks` | `OutsideBossAndScriptedLocks`, `BenchOnly`, or `Unrestricted` |
| `AllowBellways` | `true` | Allow warping from unlocked Bellway station pins |
| `AllowVentrica` | `true` | Allow warping from unlocked Ventrica stop pins |
| `HoldDuration` | `0.4` | Seconds to hold the warp button to confirm travel |
| `SnapRadius` | `1.15` | Magnetic pin snap radius on the zoomed map |
| `ControllerButton` | `Action1` | InControl button used on gamepads (`Action1` = Xbox A / PS Cross / Switch B) |
| `KeyboardKey` | `Return` | Primary keyboard key (also accepts `Space` when set to `Return`) |
| `EnableMouseSupport` | `true` | Allow hovering pins with the mouse cursor and holding left-click |
| `VerboseLogging` | `false` | Extra diagnostic logs in `BepInEx/LogOutput.log` |

## Installation

1. Install **BepInEx 5** for *Hollow Knight: Silksong*.
2. Download the latest release zip from Thunderstore, Nexus Mods, or GitHub Releases.
3. Extract `NativeMapTravel.dll` into `<Silksong>/BepInEx/plugins/NativeMapTravel/`.

## Building from Source

Requires the .NET SDK (`netstandard2.1` target).

```bash
dotnet build -c Release
```

To copy the built DLL and PDB into your local Silksong `BepInEx/plugins/NativeMapTravel/` folder automatically on build, copy `SilksongPath.props.example` to `SilksongPath.props` and set `<SilksongFolder>` to your game directory (`SilksongPath.props` is git-ignored).

To build Thunderstore and Nexus release archives:

```bash
./scripts/package.sh
```

## License

MIT
