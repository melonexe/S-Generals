# Progress and handover

Where the project stands, for whoever takes over. The rules are in [CLAUDE.md](CLAUDE.md). What works for a player, and how it was checked, is in the [README](README.md#what-works). Update this file with every piece of work.

Last updated: 31 December 2026.

## In short

China against one computer opponent, also China, on Alpine Assault: bases, economy, power, training, upgrades, base defences, bunkers, mines, radar, sounds, the original's command bar, and winning and losing. The computer opponent works, but makes up its own plans. It is being replaced by the original's.

## In progress: the original's computer opponent

EA's code for it has been read, and steps 1 to 3 below are done. **Nothing plays by them yet**: `Code/Logic/Opponent.cs` is still the old, partly invented one.

How the original does it: `Data/Scripts/SkirmishScripts.scb`, a loose file in the install rather than one in an archive, holds scripts and attack teams for each side. China has 316 scripts and 116 teams. The script engine runs them, they mark buildings and teams to be made, and the AI player makes them.

Steps:

1. Done: the script file is read by `Code/Data/ScriptFile.cs`.
2. Done: areas and paths are read by `Code/Data/MapFile.cs`.
3. Done: the rest of `aidata.ini` is read by `Code/Data/AiRules.cs`.
4. Port the script engine, teams and the AI player into `Code/Logic`, with orders to hunt, guard an area, attack an area and follow a path, and attack priorities. China uses 25 kinds of condition and 44 kinds of action.
5. Expose the script file in the mount, which so far only offers what's in the archives, and load it in `Code/Game/GameFiles.cs`.
6. Replace `Opponent.cs` and its use in `Code/Game/BattleGame.cs`, and update `Tools/Checks/OpponentTests.cs`.

Easy to miss in the source:

- `Battle.Trained` has to pass the factory, and `Battle.Attacked` the attacker. The free truck that comes with a supply centre counts as produced too.
- `SET_TIMER` counts frames, `SET_MILLISECOND_TIMER` takes seconds.
- `PLAYER_HAS_CREDITS` compares the amount with the money, in that order.
- A script that names a team with several instances runs once for each of them.
- Base plans are turned by 3π/4 around the command centre, but the buildings' own angles aren't.
- `PolygonTrigger::updateBounds` adds where it should subtract, so areas have a larger radius than they look.
- Actions that need something we don't have yet (special powers, aircraft, capturing, hackers, Overlord and Helix add-ons, Speaker Towers) have to do nothing, and be listed in the README.

## Next, in order

1. The computer opponent, as above
2. Finding a way, from `AIPathfind.cpp`
3. Driving with wheels and treads, from `Locomotor.cpp`
4. The rest of the README's [guesses and approximations](README.md#guesses-and-approximations)
5. The Overlord's add-ons, capturing buildings and unmanned vehicles, and Speaker Towers
6. Experience, generals' points and special powers
7. A choice of side, map and difficulty, then America's and the GLA's economies
8. Music, looping sounds, speech, particle effects, water, bridges and roads, aircraft, fog of war
9. Menus and mouse pointers, missions, multiplayer
10. Asked for by the owner, for later: cut voice lines as a setting, off by default. It adds lines that the game has but never plays to the matching unit's normal responses. They come only from the player's own install, through the mount: no audio from YouTube or anywhere else, and none in the repo. When a line's unit or action isn't clear, ask instead of guessing. It goes in the README's intentional differences. A first look found 88 voice events in `voice.ini` that no other data file names, many with recordings of their own, and 559 sound files that no event uses, not all of them voices

## Different on purpose

See the README's [intentional differences](README.md#intentional-differences). Don't port the original's behaviour back over those.

## Known bugs and doubts

- Some cliffs look stretched.
- From furthest out, a turned view in a corner of the map can show a sliver of nothing past the ground's edge.
- Units can push each other around in crowds, and wide ones can squeeze through gaps, because finding a way ignores their width.
- Never checked: the README's install steps from start to finish, an account that doesn't own the game, maps other than Alpine Assault in s&box, sounds by ear, and the interface next to the running original.
- Written since the last look in s&box, so only tested outside it: choosing targets, moving in groups, leaving a garrison and what idle dozers do.

## Systems

**Ported** follows the source, apart from the limits in the README and the `shortcut:` comments. **Approximated** means that the README's list of guesses says how it differs. Paths are under `GeneralsMD/Code` in EA's release; every ported file names its sources at the top.

| System | Here | EA's source | State |
|---|---|---|---|
| Archives | `Mount/Code/BigArchives.cs` | `Win32BIGFileSystem.cpp`, `ArchiveFileSystem.cpp` | Ported |
| Models and animations | `Mount/Code/W3d*.cs` | `w3d_file.h`, `meshmdlio.cpp`, `htree.cpp`, `hlod.cpp`, `motchan.cpp`, `hrawanim.cpp` | Ported |
| INI files and object data | `Code/Data/IniFile.cs`, `ObjectTemplate.cs`, `Templates.cs` | `INI.cpp`, `ThingTemplate.cpp`, `ThingFactory.cpp`, `Weapon.cpp`, `Armor.cpp`, `Locomotor.cpp` | Ported, only the fields in use |
| Maps and terrain | `Code/Data/ChunkReader.cs`, `MapFile.cs`, `Code/Game/TerrainMesh.cs` | `DataChunk.cpp`, `WorldHeightMap.cpp`, `PolygonTrigger.cpp`, `TerrainLogic.cpp` | Ported; cliffs approximated |
| How units look and animate | `Code/Data/ModelState.cs`, `Code/Game/UnitModel.cs` | `W3DModelDraw.cpp`, `Drawable.cpp` | Ported; no in-between animations |
| Weapons, armour and damage | `Code/Logic/Battle.cs` | `Weapon.cpp`, `WeaponSet.cpp`, `Armor.cpp` | Ported |
| Choosing targets | `Code/Logic/Battle.cs` | `AIUpdate.cpp`, `AI.cpp`, `PartitionManager.cpp` | Ported; no line of sight or hitting back at far attackers |
| Movement | `Code/Logic/Battle.cs` | `Locomotor.cpp` | Approximated: legs only |
| Finding a way | `Code/Logic/PathFinder.cs` | `AIPathfind.cpp` | Approximated |
| Moving in groups | `Code/Logic/Battle.cs` | `AIGroup.cpp` | Approximated |
| Building, power, training, selling | `Code/Logic/Bases.cs` | `BuildAssistant.cpp`, `Energy.cpp`, `ProductionUpdate.cpp`, `DozerAIUpdate.cpp` | Ported |
| Supply trucks | `Code/Logic/Bases.cs` | `SupplyTruckAIUpdate.cpp`, `SupplyWarehouseDockUpdate.cpp` | Ported; loading place approximated |
| Upgrades, hordes, guns that speed up | `Code/Logic/Upgrades.cs` | `Upgrade.cpp`, `UpgradeModule.cpp`, `HordeUpdate.cpp`, `FiringTracker.cpp` | Ported for China, apart from add-ons |
| Bunkers and houses | `Code/Logic/Garrison.cs` | `GarrisonContain.cpp`, `OpenContain.cpp` | Ported; firing points approximated |
| Mines | `Code/Logic/Mines.cs` | `MinefieldBehavior.cpp`, `GenerateMinefieldBehavior.cpp`, `NeutonBlastBehavior.cpp` | Ported |
| Computer opponent | `Code/Logic/Opponent.cs` | `AIPlayer.cpp`, `AISkirmishPlayer.cpp`, `AIStates.cpp`, `AIGuard.cpp` | Approximated, being replaced |
| Scripts and teams | `Code/Data/ScriptFile.cs`, reading only | `ScriptEngine.cpp`, `ScriptConditions.cpp`, `ScriptActions.cpp`, `Scripts.cpp`, `Team.cpp`, `SidesList.cpp` | Missing, next |
| Command bar | `Code/Data/Windows.cs`, `Interface.cs`, `Code/Game/CommandBar.cs` | `ControlBar*.cpp`, `GameWindowManagerScript.cpp`, `Image.cpp`, `GameText.cpp` | Ported for China; lettering uses Windows' fonts |
| Radar and warnings | `Code/Game/Radar.cs` | `Radar.cpp`, `W3DRadar.cpp`, `Eva.cpp` | Ported; no fog or water |
| Camera | `Code/Game/BattleCamera.cs` | `W3DView.cpp`, `LookAtXlat.cpp` | Ported, with intentional differences; no scrolling with the screen's edge or the right button |
| Sounds | `Code/Data/AudioEvent.cs`, `Code/Game/BattleSounds.cs` | `GameAudio.cpp`, `GameSounds.cpp`, `MilesAudioManager.cpp` | Ported; no loops, music or attack and decay |
| Dying | `Code/Data/Death.cs` | `SlowDeathBehavior.cpp`, `InstantDeathBehavior.cpp` | Approximated |
| Winning and losing | `Code/Logic/Battle.cs` | `VictoryConditions.cpp` | Ported for skirmishes |
| Experience, generals' points, special powers | none | `ExperienceTracker.cpp`, `Science.cpp`, `SpecialPower.cpp` | Missing |
| Capturing | none | `SpecialAbilityUpdate.cpp` | Missing |
| Aircraft | none | `JetAIUpdate.cpp`, `ChinookAIUpdate.cpp` | Missing |
| Stealth and fog of war | none | `StealthUpdate.cpp`, `PartitionManager.cpp` | Missing |
| Particles, water, bridges, roads | mine lights only | `ParticleSys.cpp`, `W3DWater.cpp`, `W3DBridgeBuffer.cpp`, `W3DRoadBuffer.cpp` | Missing |
| Music and speech | a few lines | `MilesAudioManager.cpp`, `Eva.cpp` | Mostly missing |
| Menus, missions, multiplayer | none | `GameClient/GUI`, `ScriptEngine.cpp`, `GameNetwork` | Missing |
