# PTA Optimisation and Fixes Pack

A performance mod for Nuclear Option 0.35, with [SoundLimit](https://github.com/Tomosnuclearbombos/nuclear-option-soundlimit) built in. Press F1 in game to change everything from a menu.

Version 2.5 is written from scratch. Versions up to 2.0.1 were built on Appulcake's NO Optimisation; none of that code is in 2.5. The 0.35 update of Appulcake's mod is kept on its own at [Tomosnuclearbombos/NO_Optimisation](https://github.com/Tomosnuclearbombos/NO_Optimisation).

## What it does in your game
- **In-game settings menu**: press F1 with [BepInEx ConfigurationManager](https://github.com/BepInEx/BepInEx.ConfigurationManager/releases/latest) installed. Settings are in numbered sections with sliders and buttons.
- **Presets**: Looks first, Balanced and Potato. Balanced and Potato also set the game's own shadows and lights, Potato also clouds, grass, trees and smoothing; Looks first puts your graphics back.
- **FPS test**: 60 seconds switching the mod on and off, then both results on screen and in `BepInEx/PTA_Optimisation_fps.txt`. An on-screen FPS readout too.
- **Auto FPS**: set a target and, while frames are below it, distances and effects are pulled in step by step, then let out again.
- **Distant units**: planes, vehicles and ships far away are not drawn (15 km by default, ships 30 km), with more range when you zoom in. Hidden units also stop moving their turrets, animating and making smoke. Your aircraft, the unit you follow and your targets always show.
- **Target camera**: the target screen is redrawn 30 times a second instead of every frame, and sees 40 km instead of 60 (a target further away is still drawn).
- **Effects**: less smoke, dust, mushroom cloud particles and blast and flare light in the distance, and a limit on scorch marks.
- **Wrecks**: old wrecks far from you are not drawn. They stay solid and show again up close.
- **Sound**: 255 sounds at once instead of 64, with distant sounds dropped first. If SoundLimit is installed on its own, the pack leaves the sound limit to it.
- **Chat voice**: chat text to speech says only the player's name, without their rank or player number. Turn it off in the menu to hear them.
- **Map grouping** (off by default): crowded ground and ship icons on the big map become one icon with a count.

## With NO Optimisation installed
The two can be installed together. Both hide distant units, so the pack leaves that job and its settings to NO Optimisation and hides its own distance settings from the F1 menu. On a server it leaves the visual skips to it too.

## On a dedicated server
- Wing vapour, propeller spin, smoke trails, pilot animation and ship wakes are skipped (nobody sees the server's), and the frame target and physics worker threads can be set. With the NukeStats server plugin installed, the pack leaves this to NukeStats.
- This part has only been checked offline, not on a running server.

## Install with NOMM

[NOMM, the Nuclear Option Mod Manager](https://github.com/Combat787/NuclearOptionModManager/releases/latest): search for PTA Optimisation and Fixes Pack and press install. It appears there once NOMM's list has taken it in.

## Install by hand

1. Install [BepInEx 5](https://github.com/BepInEx/BepInEx/releases) (x64, tested with 5.4.23.5) in your Nuclear Option folder and start the game once.
2. Download `PTA_Optimisation.zip` from the [latest release](https://github.com/Tomosnuclearbombos/pta-optimisation-and-fixes-pack/releases/latest) and unzip it into `BepInEx/plugins/`.
3. For the F1 settings menu, also unzip [BepInEx ConfigurationManager](https://github.com/BepInEx/BepInEx.ConfigurationManager/releases/latest) (the BepInEx 5 zip) into the Nuclear Option folder.
4. Remove SoundLimit if you want the built in sound limit, then start the game. `BepInEx/LogOutput.log` shows `7 of 8 parts on, 17 game methods hooked` (8 of 8 with map grouping on, 6 of 8 with NO Optimisation installed).

On Linux with Proton, add `WINEDLLOVERRIDES="winhttp=n,b" %command%` to the game's Steam launch options so BepInEx loads.

Without the F1 menu the settings are in `BepInEx/config/tomo.optimisation.cfg`. Every part can be switched off.

## Build
Put the game's `Managed` DLLs plus `BepInEx.dll` and `0Harmony.dll` into a `libs` folder next to this file, then run `dotnet build NO_OPT/PTA_Optimisation.csproj -c Release`.

## A note on AI
AI was used to write the code and the docs here.
