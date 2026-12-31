# Progress and handover

Where the project stands, for whoever takes over. The rules are in [CLAUDE.md](CLAUDE.md). What works for a player, and how it was checked, is in the [README](README.md#what-works). Update this file with every piece of work.

Last updated: 31 December 2026.

## In short

China against one computer opponent, also China, on Alpine Assault: bases, economy, power, training, upgrades, base defences, bunkers, mines, radar, sounds, the original's command bar, and winning and losing. The computer opponent runs the original's skirmish scripts.

## The computer opponent

How it works: `Data/Scripts/SkirmishScripts.scb`, a loose file in the install rather than one in an archive, holds scripts and attack teams for each side. China has 316 scripts and 116 teams. The script engine (`Code/Logic/Scripts.cs`) runs them every step, they mark buildings and teams to be made, and the AI player (`Opponent.cs`) makes them. Teams (`Squads.cs`) run scripts of their own, which give their units orders to hunt, guard, attack an area or follow a path (`Orders.cs`).

- `Opponent.Ignored` lists what scripts asked for that isn't in yet. Add each with its feature: special powers, aircraft, capturing, hackers, Overlord and Helix add-ons, Speaker Towers.
- `Opponent.Ran` says which script came true, which is the quickest way to find out why it does something. `Tools/Checks/OpponentTests.cs` prints it.
- Known limits: scripts can't find things that a map gives a name (`NAMED_NOT_DESTROYED` is always false), and a unit's orders end when it goes into a building.

Easy to miss in the source:

- `SET_TIMER` counts frames, `SET_MILLISECOND_TIMER` takes seconds.
- `PLAYER_HAS_CREDITS` compares the amount with the money, in that order.
- A script that names a team with several instances runs once for each of them.
- Base plans are turned by 3π/4 around the command centre, but the buildings' own angles aren't.
- `PolygonTrigger::updateBounds` adds where it should subtract, so areas have a larger radius than they look.
- `processBaseBuilding` checks the building it has picked so far instead of the one it is looking at, so an automatic one is never picked by itself.
- `getForwardSpeed2D` reads low for anyone not going straight along the map's axes, so units are up to 1.4 times faster on a diagonal.
- Nothing stops a ground unit from clipping a building or a cliff. Only its path keeps it off, so don't add a hard stop: vehicles with wheels can't turn without rolling and would be stuck for good.

## Next, in order

1. Finding a way, from `AIPathfind.cpp`, and units blocking each other, from `AIUpdate.cpp` (`blockedBy`, `processCollision`)
2. The rest of the README's [guesses and approximations](README.md#guesses-and-approximations)
3. The Overlord's add-ons, capturing buildings and unmanned vehicles, and Speaker Towers
4. Experience, generals' points and special powers
5. A choice of side, map and difficulty, then America's and the GLA's economies
6. Music, looping sounds, speech, particle effects, water, bridges and roads, aircraft, fog of war
7. Menus and mouse pointers, missions, multiplayer
8. Asked for by the owner, for later: cut voice lines as a setting, off by default. It adds lines that the game has but never plays to the matching unit's normal responses. They come only from the player's own install, through the mount: no audio from YouTube or anywhere else, and none in the repo. When a line's unit or action isn't clear, ask instead of guessing. It goes in the README's intentional differences. A first look found 88 voice events in `voice.ini` that no other data file names, many with recordings of their own, and 559 sound files that no event uses, not all of them voices
9. Asked for by the owner, for later: a compatibility layer for existing mods. It loads mods the player has installed themselves on top of the original's files, in the override order of EA's source. Small mods that only change data come first, once all the sides work, then total conversions near feature parity. Mods that change the game's program need those changes ported one by one. No mod files go in the repo or a published build, and the Steam ownership check still applies. Until then, don't type unit, side or file names into the code where EA's reads them from data, because that would break mods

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
| Driving | `Code/Logic/Driving.cs` | `Locomotor.cpp`, `PhysicsUpdate.cpp`, `AIPathfind.cpp` (`computePointOnPath`) | Ported: legs, wheels and treads |
| Finding a way | `Code/Logic/PathFinder.cs` | `AIPathfind.cpp` | Approximated |
| Moving in groups | `Code/Logic/Battle.cs` | `AIGroup.cpp` | Approximated |
| Building, power, training, selling | `Code/Logic/Bases.cs` | `BuildAssistant.cpp`, `Energy.cpp`, `ProductionUpdate.cpp`, `DozerAIUpdate.cpp` | Ported |
| Supply trucks | `Code/Logic/Bases.cs` | `SupplyTruckAIUpdate.cpp`, `SupplyWarehouseDockUpdate.cpp` | Ported; loading place approximated |
| Upgrades, hordes, guns that speed up | `Code/Logic/Upgrades.cs` | `Upgrade.cpp`, `UpgradeModule.cpp`, `HordeUpdate.cpp`, `FiringTracker.cpp` | Ported for China, apart from add-ons |
| Bunkers and houses | `Code/Logic/Garrison.cs` | `GarrisonContain.cpp`, `OpenContain.cpp` | Ported; firing points approximated |
| Mines | `Code/Logic/Mines.cs` | `MinefieldBehavior.cpp`, `GenerateMinefieldBehavior.cpp`, `NeutonBlastBehavior.cpp` | Ported |
| Computer opponent | `Code/Logic/Opponent.cs`, `Orders.cs` | `AIPlayer.cpp`, `AISkirmishPlayer.cpp`, `AIStates.cpp`, `AIGuard.cpp` | Ported; bridges and several enemies missing |
| Scripts and teams | `Code/Data/ScriptFile.cs`, `Code/Logic/Scripts.cs`, `Squads.cs` | `ScriptEngine.cpp`, `ScriptConditions.cpp`, `ScriptActions.cpp`, `Scripts.cpp`, `Team.cpp`, `SidesList.cpp` | Ported: everything China's scripts use, apart from what `Opponent.Ignored` lists |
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
