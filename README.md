# Spire VR Diorama

An unofficial VR mod for **Slay the Spire 2** on Windows PC VR (Meta Quest via Quest Link or Air
Link, or any OpenXR headset). Every screen becomes a layered diorama around you:

- **Far:** the room's painting, shown at its real size and fading into a colour-matched haze that
  wraps all the way around you. Nothing is stretched or tiled.
- **Middle:** the room's own background layers (vines, fog, clouds) at different depths.
- **Stage:** your character, the enemies, the merchant and the ancients, a couple of metres away.
- **In your hand:** during fights your cards are held above your left controller; point at them
  with the right one to play them.
- **Above your view:** HP, gold, potions and relics on a bar that turns with you.
- **Near:** everything else (buttons, rewards, menus, the map) on a curved panel within reach.

Moving your head gives real parallax between the layers. The desktop window still shows the
normal game.

Covered screens: main menu, map, fights, elites and bosses in every act, shops, rest sites,
treasure rooms, all ancients and all events.

> Not affiliated with or endorsed by Mega Crit. You need your own copy of Slay the Spire 2.
> This repository contains only the mod's own code, no game files.

## Install

Download `SpireVRDiorama-<version>.zip` from the [Releases](../../releases) page and unzip it
anywhere. Then install it by hand (option A) or with the script (option B).

### Option A: by hand (no PowerShell)

1. Close the game.
2. Open the game folder: in your Steam **Library**, right-click **Slay the Spire 2** →
   **Manage** → **Browse local files**. This is the folder that contains `SlayTheSpire2.exe`.
3. In the game folder, open the `mods` folder. If there isn't one, create a new folder named
   `mods`.
4. Inside `mods`, create a new folder named `StsVr`.
5. From the unzipped download, copy **`StsVr.dll`** and **`StsVr.json`** into that `StsVr`
   folder. You should end up with:
   ```
   Slay the Spire 2\mods\StsVr\StsVr.dll
   Slay the Spire 2\mods\StsVr\StsVr.json
   ```
6. Copy **`override.cfg`** into the game folder itself, next to `SlayTheSpire2.exe`:
   ```
   Slay the Spire 2\override.cfg
   ```
   This file turns on the engine's VR support and its Vulkan renderer (the default DirectX 12
   renderer crashes in VR on some graphics cards). If Windows asks, choose **Replace**.
7. Carry on from step 3 of option B below (start Quest Link and launch the game).

The other files in the download (`.ps1` scripts, README, LICENSE) are only for option B and
don't need to be copied.

### Option B: with the install script

1. Close the game.
2. Right-click `install.ps1` → **Run with PowerShell**, or in PowerShell from the unzipped
   folder:
   ```powershell
   powershell -ExecutionPolicy Bypass -File .\install.ps1
   ```
   It finds the game in your Steam libraries (pass `-GameDir "<game folder>"` if it can't).
   It copies the mod to `<game>\mods\StsVr` and puts `override.cfg` in the game folder, which
   turns on the engine's VR support and its Vulkan renderer (the default DirectX 12 renderer
   crashes in VR on some graphics cards).
3. Start Quest Link or Air Link (SteamVR is not needed), then launch the game from Steam.
4. The first time, the game asks to enable mods; accept, and it restarts.
   Modded saves are kept separate from normal saves.

Without a headset connected the game starts normally on the desktop.

## Controls

| Input | Action |
|---|---|
| Point a controller | Laser pointer onto the cards, the top bar or the main panel |
| Trigger | Click (the other hand's trigger switches hands) |
| Grip | Right click |
| B / Y | Back / cancel |
| Hold A / X | End turn |
| Thumbstick up/down | Scroll |
| Hold thumbstick click, or the left menu button | Recenter the view |

**In fights** the hand holding the cards (left by default) shows them in a fan above the
controller, and the other hand always points. Pull the pointing hand's trigger on a card to pick
it up, then aim at an enemy and pull again. While you aim, the card and its arrow appear in the
scene. The trigger on the hand holding the cards cancels.

Screen shake becomes controller rumble instead.

**Streaming to friends:** while you play in VR, the game's desktop window shows the VR scene from
a steady camera that follows your head without tilting. Share the **Slay the Spire 2** window in
Discord (Share Your Screen → Applications), OBS or similar. Press **F7** on the keyboard to switch
the window between this spectator view and the normal flat game.

## Settings

`<game>\mods\StsVr\StsVr.config.json` is created on first launch. Edit it with the game closed.
The main settings:

| Setting | Default | What it does |
|---|---|---|
| `cards_hand` | `"left"` | Hand that holds the cards in fights (`"left"` or `"right"`) |
| `cards_in_hand` | true | `false` keeps the cards on the main panel instead |
| `hand_panel_width` | 0.75 | Width of the held cards (m) |
| `card_spread` | 1.25 | How far apart the cards are spread (1 = the game's normal spacing) |
| `hud_follow` | `"smooth"` | Top bar: `"smooth"` turns with you, `"locked"` follows every head motion, `"off"` leaves it on the main panel |
| `hud_elevation_deg`, `hud_distance`, `hud_width` | 14, 1.15, 1.25 | Height above the horizon (degrees), distance and width (m) of the top bar |
| `hud_deadzone_deg` | 15 | How far you can look away before the top bar turns to follow |
| `view_angle_deg` | 115 | How wide the scene wraps around you |
| `stage_distance` | 2.6 | Distance of the characters (m) |
| `far_layer_distance`, `near_layer_distance` | 30, 7 | Depth of the farthest and nearest background layers (m) |
| `background_scale` | 1.15 | How much larger the background is than the stage (1 = same size) |
| `ui_distance` / `menu_distance` | 1.6 / 2.6 | Distance of the main panel in fights / elsewhere (m) |
| `ui_render_scale`, `hand_render_scale` | 1.5, 2 | Sharpness of the panels and the held cards (higher = sharper, slower) |
| `ambient_particles`, `ambient_particle_count` | true, 350 | The floating motes |
| `allow_screen_shake` | false | Keep the game's camera shake (not recommended in VR) |
| `haptics` | true | Controller rumble |
| `spectator_view` | true | Show the VR scene in the desktop window while in VR (F7 toggles) |
| `spectator_fov`, `spectator_smoothing` | 80, 4 | Spectator camera field of view (degrees) and how quickly it follows your head |

## Uninstall

**By hand:** close the game, then in the game folder delete the `mods\StsVr` folder and the
`override.cfg` file next to `SlayTheSpire2.exe`.

**With the script:**

```powershell
powershell -ExecutionPolicy Bypass -File .\uninstall.ps1
```

This removes the mod and the `override.cfg` it added.

Either way your saves are not touched.

## Building from source

Needs the .NET 9 SDK and the game installed.

```powershell
powershell -ExecutionPolicy Bypass -File .\install.ps1 -Build
```

or `dotnet build -c Release -p:GameDir="<game folder>"`. The game's own DLLs are referenced
from the game folder and are never copied into the build.

Developer tools in the desktop preview (no headset):

- F9 saves renders of the diorama from several angles to `mods\StsVr\preview`, F8 dumps the scene
  tree, F10 recenters.
- Automatic tour: create an empty `mods\StsVr\tour.flag` file, then launch the game. It continues
  the current modded run, uses the developer console to visit every act's rooms, every ancient
  and every event, saves previews and layouts to `mods\StsVr\tour`, and quits.
  **The tour changes the modded run, so back up the save folder first**
  (`%APPDATA%\SlayTheSpire2\steam`).

## License

MIT, see [LICENSE](LICENSE). This covers only the mod's code; Slay the Spire 2 and its assets
belong to Mega Crit.
