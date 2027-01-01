# Silksong Godhome

**Version 2.1.6** · Windows PC · BepInEx 5 (Mono, x64) · **[Nexus Mods](https://www.nexusmods.com/hollowknightsilksong/mods/1631)**

Practice a single boss, take on six Pantheons, or build your own wave battles in *Hollow Knight: Silksong*. Start a dedicated **GODHOME** save to jump straight into combat with Hornet's abilities, Crests, and tools unlocked.

> **Spoiler warning** — The Hall of Gods and the challenge editor reveal enemies and bosses from later in the game.

![Silksong main menu with the golden Godhome background](docs/screenshots/main-menu.webp)

## Packages

Choose one ZIP for version 2.1.6. Both include the mod, six example challenges, the source archive and license notices.

| Download | When to choose it |
| --- | --- |
| **[Full — Main download](https://github.com/dewily54/Silksong-GodHomeDLC/releases/download/v2.1.6/SilkSongGodHome-2.1.6-Full.zip)** | Recommended for most players. Includes UnitySceneRepacker 0.3.0 for the optional Hollow Knight rooms. |
| [Core](https://github.com/dewily54/Silksong-GodHomeDLC/releases/download/v2.1.6/SilkSongGodHome-2.1.6-Core.zip) | Choose this if you already have UnitySceneRepacker or only use the Silksong sanctuary. |

[Installation instructions](#installation-from-a-release-zip) · [All files on Nexus Mods](https://www.nexusmods.com/hollowknightsilksong/mods/1631?tab=files)

## Building 2.1.6 from source

Install the .NET 8 SDK and a compatible Windows copy of Silksong. The build reads the Unity and game assemblies from your installation. NuGet restores the BepInEx packages using `NuGet.Config`.

From the repository root in PowerShell, set the path to the directory containing the game executable and run the build.

```powershell
$game = 'C:\XboxGames\Hollow Knight- Silksong\Content'
dotnet build .\SilkSongGodHome.csproj -c Release "-p:SilksongDir=$game"
```

Copy `bin/Release/netstandard2.1/SilkSongGodHome.dll` to `BepInEx/plugins/SilkSongGodHome/`. Both the music and the compressed transition bundle in `Assets/` are required build inputs. The six rooms in `Challenges/Hard/` can be imported in Challenge Forge. The JSON files under `Tests/Fixtures/` are regression cases, including legacy rooms.

Run the offline checks with PowerShell 7 after building.

```powershell
./Tests/ChallengeProjection.ps1
./Tests/ChallengeHistory.ps1 -SourceIndex ./Tests/Fixtures/verified-sources.csv
./Tests/ChallengeSpawnEdit.ps1
./Tests/ChallengeRoomSettings.ps1
./Tests/ChallengeEncounters.ps1
./Tests/ChallengeHardPack.ps1
```

For optional scene checks, pass `-BundlesRoot` and `-AssetsDll` to `ChallengeEncounters.ps1` with the path to your local scene bundles and AssetsTools.NET 3.0.6.

## Installation from a release ZIP

1. Install **BepInEx 5 for Silksong** (Windows x64, Mono, 5.4.23.4 or newer in the 5.x series). Launch the game once and close it.
2. Extract the archive beside the Silksong executable. Merge the included `BepInEx` folder with the one in your game directory.
3. Keep one copy of each plugin. The full package includes UnitySceneRepacker 0.3.0. If a mod manager already provides it, use the Core package or skip the bundled Repacker folder.
4. Launch Silksong, choose an empty save slot and select **GODHOME**. Press **F6** to open the menu.

**Updating?** Close the game first. Replace `BepInEx/plugins/SilkSongGodHome/SilkSongGodHome.dll`. When merging `BepInEx/config/SilkSongGodHome/Challenges/`, skip existing JSON files to preserve your edits. If your previous DLL was in a different folder, move it outside `BepInEx/plugins` before installing. Keep your progress and custom rooms in `BepInEx/config`.

```text
BepInEx/
├── config/SilkSongGodHome/Challenges/      6 example rooms
└── plugins/
    ├── SilkSongGodHome/SilkSongGodHome.dll
    └── jakobhellermann-UnitySceneRepacker/  full package only
```

### Optional Hollow Knight integration

If you have a compatible Unity 6 installation of the original *Hollow Knight* and **UnitySceneRepacker**, the mod can load the original Godhome rooms from your local installation. Otherwise, you can play from the Silksong sanctuary. Set `Hk1GameDir` in the configuration file if automatic detection misses your installation.

![Hornet standing between boss statues beneath the Challenge prompt in Godhome](docs/screenshots/godhome-statues.webp)

## Choose a fight

### Hall of Gods

Select a boss to practice, then choose a difficulty. The mod tracks your best times and hitless clears.

| Difficulty | Default boss health | Damage taken |
| --- | ---: | --- |
| Attuned | 1× | Normal |
| Ascended | 1.45× | Double |
| Radiant | 1.6× | One hit ends the attempt |

![Hall of Gods boss roster with completion badges beside defeated bosses](docs/screenshots/hall-of-gods.webp)

### Pantheons

Fight consecutive bosses and use rest stops to prepare for the next stretch. The six Pantheons are **Needle**, **Performer**, **Singer**, **Watcher**, **Sea**, and **Pharloom**.

Add Bindings to restrict your Needle, Masks, Silk, or Tools. With the default settings, completing 8, 12, or 16 Bindings unlocks 3, 4, or 5 Lifeblood Masks at rest stops, respectively.

![Hornet resting on a bench between Pantheon fights](docs/screenshots/pantheon-bench.webp)

## Challenge Forge

Open **F6 → Challenge Forge** to create a room or import a shared JSON file. The editor uses the game's own wave encounters in six arenas.

- High Halls Forum
- Hunter's March Gauntlet
- Craw Court
- The Slab Gauntlet
- Sinner's Road Kitchen
- Pharloom Bay Fort

![Challenge Forge showing wave controls, enemy placement and the Journal panel](docs/screenshots/challenge-forge.webp)

### Example challenges

Challenge Forge reads the six bundled `example_*.json` rooms directly from `BepInEx/config/SilkSongGodHome/Challenges/`. These use separate IDs from the older `hard_*.json` rooms. To restore a deleted example, extract its JSON from the archive again.

### Build your first room

1. Choose an arena and name your room. Press **Enter** or click outside the text field to resume keyboard shortcuts.
2. On **Wave 1**, drag Hornet to set her starting position. Open her settings to choose a direction or restore the arena entrance.
3. Drag enemies from **All Journal** into the arena. Set their facing, health, entrance style, and delay.
4. Give each wave an opening group. Mark extra enemies as **Reserve** to send them in once at least half of the opening group has fallen.
5. Choose **Test Play** to try the room. Right-click it to start from the selected wave. Hornet reacts to hits during testing without losing health.
6. Choose **Save JSON**. Share the saved file with another player, who can import it from Challenge Rooms.

For a first encounter, try four opening enemies and two reserves. The reserves arrive after the second defeat, keeping pressure on the player without spawning all six enemies at once.

**Recommended levels** let you suggest Needle, tool damage, and tool capacity upgrades. Players keep their equipped tools, Crest, and Masks.

Some enemies rely on walls, water, or a fixed patrol route. Check the editor warnings before placing them. Enemies detect Hornet on entry and retain their normal attack ranges. Challenge Forge marks bosses in yellow. Replace them in older rooms before playing.

### Controls

| Input | Action |
| --- | --- |
| F6 | Toggle the Godhome menu |
| F7 | Abort a fight and return to the hub |
| Left-drag | Place or move an enemy |
| Right-drag | Pan the editor camera |
| Ctrl + mouse wheel | Zoom in or out |
| Right-click an enemy | Open its actions, including Delete |
| Drag a wave | Change the wave order |
| + Wave / − Wave | Insert after the selected wave or remove it |
| Ctrl + Z / Ctrl + Y | Undo or redo an edit |

## Settings and saves

All paths below are relative to the Silksong installation folder.

| File or folder | Contents |
| --- | --- |
| `BepInEx/config/com.silksong.godhome.cfg` | Key bindings, difficulty multipliers, music, language, and hub settings |
| `BepInEx/config/SilkSongGodHome/godhome_slot_X.json` | Godhome progress for save slot X |
| `BepInEx/config/SilkSongGodHome/Challenges/` | Example rooms and custom challenge JSON files |
| `BepInEx/LogOutput.log` | BepInEx log for troubleshooting |

The interface supports English (`en`), Turkish (`tr`), and Simplified Chinese (`zh`). By default, Godhome is enabled only on dedicated GODHOME saves.

### Music and transitions

Both packages include the Godhome battle theme, transition effects, and bell sounds inside `SilkSongGodHome.dll`. The mod automatically caches the music for playback. No separate music or transition files are needed.

**Godhome** plays the included battle theme. **AllNonUnique** uses it for bosses without a dedicated theme. **Original** keeps the game's music.

The embedded transition bundle supports Windows Direct3D 11 and 12. If unavailable, the mod uses local Hollow Knight effects where possible, or a white flash and bell sound.

## License and source code

Copyright © 2026 dewily54. The original mod code and challenge definitions are available under the [Mozilla Public License 2.0](LICENSE). See [NOTICE.md](NOTICE.md) for the scope, asset exclusions and source distribution details.

For packaged builds, the matching `SilkSongGodHome-<version>-Source.zip` contains the source code without the separately licensed media. Keep the [third-party notices](THIRD-PARTY-NOTICES.txt) with redistributed copies.

## Credits and third-party licenses

Thanks to **passionsugar**, creator of [The Loom of Recollection](https://www.nexusmods.com/hollowknightsilksong/mods/1458), **TwilightLZH**, and the other contributors. GodHome DLC uses the boss entrance data and Pantheon I–IV lineups from [their v0.25.1 project](https://github.com/passionsugar/silksong-godhome/tree/v0.25.1) and adapts parts of its boss logic, hot springs, roof mechanisms, and statue camera.

- The battle track `godhome.mp3` and transition bundle came from The Loom of Recollection. The original project credits Suno for music generation. The transition effects and sounds come from Team Cherry’s *Hollow Knight*.
- Original software from The Loom of Recollection © 2026 passionsugar, [MIT](https://github.com/passionsugar/silksong-godhome/blob/v0.25.1/LICENSE). See [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt) for the full notice.
- [UnitySceneRepacker for Silksong](https://github.com/jakobhellermann/silksongmod-UnitySceneRepacker) and [unity-scene-repacker](https://github.com/jakobhellermann/unity-scene-repacker) by Jakob Hellermann. The core library's MIT notice is in [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).
- Thanks to [BepInEx](https://github.com/BepInEx/BepInEx), [Harmony](https://github.com/pardeike/Harmony), and the Hollow Knight modding community.
- Hollow Knight, Silksong and their game assets belong to Team Cherry.

## Troubleshooting

- **GODHOME is missing.** Select an empty save slot. Check that BepInEx created its log and that the log lists Silksong Godhome 2.1.6.
- **An older room will not load.** Check the supported arena list above. Rooms made for retired arenas need to be rebuilt in a supported arena.
- **A wave will not start.** Check that the wave has an opening group and that all enemies are available. Right-click **Test Play** to isolate that wave.

When reporting a problem, include your game and mod versions, the arena or boss name, and the steps that led to the issue. For a custom room, include the wave number and the room JSON.
