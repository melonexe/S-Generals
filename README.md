# S& Generals

An unofficial s&box project that reads *Command & Conquer: Generals – Zero Hour* from your own copy of the game, with the aim of making it playable in s&box. The code is ported to C# from the source EA released under the GPL.

**This is an early slice, not the full game.** You can move a few units and fight, with no bases, building or opponent AI. It has been run in the s&box editor with the original's units on one of its maps, Alpine Assault.

## What works

| Part | State |
|---|---|
| Reading archives, models, units, weapons, sounds and maps | Tested outside s&box on a full Zero Hour install; all 150 maps and 8,475 sound files read |
| Moving, finding a path, shooting, damage and armour | Tested with the original's unit data outside s&box, and in s&box on the test field |
| Selecting units and giving orders with the mouse | Written; the mouse buttons themselves are not tested yet |
| Showing the original's textures, models and maps in s&box | Works in the s&box editor on Alpine Assault; other maps not tried there |
| Steam ownership check | Lets an owner in; not tried on an account without the game |
| Unit animation and turning turrets | Works in s&box for the Crusader, Battlemaster, Ranger and Red Guard; other units not tried there |
| Muzzle flashes | Hidden between shots; the moment of the flash has not been looked at on screen yet |
| Weapon, explosion, engine, voice and death sounds | Play in s&box for the same four units; the levels haven't been compared with the original by ear |
| Music, blended terrain, team colours, water, aircraft, bases | Not started |

## Trying it

Open the project in s&box and press Play. Without Zero Hour on Steam you get a small test field with made-up units, which uses nothing from the original game.

- Left click or drag: select your blue units
- Right click: move, or attack what you clicked
- W, A, S, D: move the camera
- Mouse wheel: zoom

## You need your own copy

No game files are included here, and none will be added. The mount loads them only when Steam says that you own Zero Hour (app 2732960) and it is installed. Copies from the EA app or a disc are not recognised.

## Playing with the original's units and maps

These steps come from reading the engine's source and have not been tried from start to finish.

1. Install Zero Hour through Steam.
2. Copy the `Mount` folder into the `mounts` folder of your s&box install.
3. Restart s&box, open this project and press Play. The map is set by `MapName` on the `Battle` object in the scene.

## Layout

- `Mount/`: the s&box mount project
- `Code/Data/`: readers for the original's data files
- `Code/Logic/`: the rules of a battle, which don't depend on s&box
- `Code/Game/`: what you see and control in s&box, and the test field

## Licence

GPL v3, see [LICENSE](LICENSE). Parts are ported from [EA's source release](https://github.com/electronicarts/CnC_Generals_Zero_Hour), copyright 2025 Electronic Arts Inc. Ported files say so at the top. EA's additional terms are in [NOTICE.md](NOTICE.md). The licence covers the code only, not the game's art, sound, maps or names.

This is a modified version and not the original program. It is not affiliated with or endorsed by Electronic Arts. Command & Conquer is a trademark of Electronic Arts Inc.