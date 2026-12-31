# S& Generals

An unofficial s&box project that reads *Command & Conquer: Generals – Zero Hour* from your own copy of the game, with the aim of making it playable in s&box. The code is ported to C# from the source EA released under the GPL.

**It is not playable yet.** So far there is the mount, which reads the game's files, and the first of the game's data definitions.

## What works

| Part | State |
|---|---|
| Reading the game's `.big` archives | Tested on a full Zero Hour install |
| Reading `.w3d` models | Tested on the same install; every file the mount lists as a model parses |
| Reading weapon, armour and movement data | Tested on the same install, not yet used by any gameplay |
| Showing textures and models in s&box | Written and compiles, not yet run in s&box |
| Steam ownership check | Written and compiles, not yet run in s&box |
| Animation, sound, maps, units, game rules | Not started |

## You need your own copy

No game files are included here, and none will be added. The mount loads them only when Steam says that you own Zero Hour (app 2732960) and it is installed. Copies from the EA app or a disc are not recognised.

## Trying the mount

These steps come from reading the engine's source and have not been tried from start to finish.

1. Install Zero Hour through Steam.
2. Copy the `Mount` folder into the `mounts` folder of your s&box install.
3. Restart s&box and look for "Generals Zero Hour" among the mounts.

## Layout

- `Mount/`: the s&box mount project
- `Code/Data/`: readers for the original's data files
- `Code/`, `Editor/`, `Assets/`: the s&box game project, otherwise still the empty template

## Licence

GPL v3, see [LICENSE](LICENSE). Parts are ported from [EA's source release](https://github.com/electronicarts/CnC_Generals_Zero_Hour), copyright 2025 Electronic Arts Inc. Ported files say so at the top. EA's additional terms are in [NOTICE.md](NOTICE.md). The licence covers the code only, not the game's art, sound, maps or names.

This is a modified version and not the original program. It is not affiliated with or endorsed by Electronic Arts. Command & Conquer is a trademark of Electronic Arts Inc.