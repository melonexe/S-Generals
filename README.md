# S& Generals

An unofficial s&box project that reads *Command & Conquer: Generals – Zero Hour* from your own copy of the game, with the aim of making it playable in s&box. The code is ported to C# from the source EA released under the GPL.

**This is an early slice, not the full game.** You play China, starting with a command centre and a dozer: build a base, gather supplies, train units and fight a computer opponent, also China, that builds its own base and attacks. You win when it has no buildings left, and lose when you have none. It has been run in the s&box editor on one of the original's maps, Alpine Assault. The aim is to match the original piece by piece; the lists below say how far that is.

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
| Money, power, build times and what unlocks what | Tested with the original's data outside s&box, and in s&box |
| Building with a dozer, repairing, cancelling and selling | Tested outside s&box; building and selling also in s&box |
| Supply trucks | Tested outside s&box, and seen working in s&box; they load beside a building instead of driving into it, so trips are a little shorter than the original's |
| Training units, the queue and rally points | Tested outside s&box, and in s&box for China's barracks and war factory |
| Command bar, health bars and messages like the original's | China's bar works in s&box, laid out by the original's own window files and drawn with its pictures, text and colours. It was checked against EA's source, not side by side with the running game, and clicked from a script, not yet with a real mouse |
| Base defences | The Gatling Cannon shoots while there's enough power. Without it, defences go dark under a lightning icon, and the officer says so. Soldiers can go into Bunkers and empty houses, shoot from inside and be sent out again. Checked in s&box, apart from houses, which are only tested outside it, and the sounds, which haven't been checked by ear |
| Mines | China's land mines and neutron mines, bought at a building, checked in s&box: they blink, go off under enemies and can be cleared with a dozer. Growing back, draining after the building is gone and what neutron mines do are tested outside it. Their explosions aren't drawn yet, and an empty vehicle can't be taken over |
| Radar | China's, bought at the command centre, works in s&box: the map, units, what the camera sees, looking around by clicking it and the warning when you're attacked. Losing it with its building or without enough power is tested outside s&box. The warning sounds haven't been checked by ear |
| Upgrades | China's Chain Guns, Black Napalm, Uranium Shells, Nuclear Tanks and Nationalism, tested outside s&box with the original's data; Chain Guns also researched in s&box. The opponent buys them when it has money to spare |
| Hordes and Gattling guns that speed up | Tested outside s&box; the marker under units in a horde isn't shown yet |
| Computer opponent | Tested outside s&box, where it beats a player who does nothing in about 4 minutes, and seen attacking in s&box. It uses the original's base plan and build delays, but what it builds next and which units it sends are chosen by this project, because the original's skirmish scripts can't run yet |
| Terrain | Shown in s&box, with one kind of ground fading into the next as the map says; some cliffs look stretched |
| Team colours | Work in s&box, in the original's blue for you and red for the opponent |
| Winning and losing | Works in s&box, by the original's rule for skirmishes |

## What's missing

- A choice of side, map and difficulty, more than one opponent, and the original's skirmish scripts
- America's and the GLA's economies: aircraft, Chinooks, workers, tunnels and the black market
- The other upgrades, such as capturing and the Overlord's add-ons, and those of the other sides
- Experience, generals' points and special powers
- Aircraft, transports, capturing buildings, stealth and crushing
- Fog of war, so the radar shows every enemy, and water and bridges on the radar
- The radar dish on the command centre, and other parts of a building or unit that the original draws as a second model
- Water, bridges, roads, the radiation and fire some weapons leave behind, and particle effects
- In the interface: what the options, chat, beacon and general's buttons open, the original's mouse pointers, and the frames for the other sides. Command buttons for things that aren't made yet are grey and say so
- The original's exact lettering: it uses Windows' Arial and Times New Roman, so the text here relies on those being installed
- Music, looping sounds and most of what the announcer says
- Campaigns, Generals Challenge, saving and multiplayer

## Trying it

Open the project in s&box and press Play. Without Zero Hour on Steam you get a small test field with made-up units, which uses nothing from the original game.

- Left click or drag: select your units, or click a building
- Right click: move, or attack what you clicked
- With a dozer, right click a damaged or unfinished building to work on it
- With a supply truck, right click supplies or a supply centre
- With a building, right click the ground to set where its new units gather
- Command bar: click a button to build or train, and click something in the queue to cancel it
- Attack move: click its button, then the ground
- Soldiers: right click a Bunker or an empty house to go in. Select the building to send them out
- Mines: click the dozer's button for clearing mines, then the ground. Idle dozers also clear enemy mines nearby
- Radar: left click to look there, right click to send the selected units there
- The red button with an arrow lowers the bar, and the crossed tools find a dozer with nothing to do
- Placing a building: click to put it down, drag before letting go to turn it, right click to stop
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