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
| Camera | The original's slope, starting height, angle of view and scrolling speed, with its values read from the installed game, and the changes listed under intentional differences. Checked in s&box from a script, not yet with a real mouse |
| Unit animation and turning turrets | Works in s&box for the Crusader, Battlemaster, Ranger and Red Guard; other units not tried there |
| Driving | Legs, wheels and treads by the original's rules: trucks swing wide and can back up, treads slow down to turn, and badly hurt units slow down. Tested outside s&box, where every type of Chinese vehicle tried gets to its exact spot at the speed in your install's data, and four of them in s&box |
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
| Upgrades | China's Chain Guns, Black Napalm, Uranium Shells, Nuclear Tanks and Nationalism, tested outside s&box with the original's data; Chain Guns also researched in s&box. |
| Hordes and Gattling guns that speed up | Tested outside s&box; the marker under units in a horde isn't shown yet |
| Computer opponent | Runs the original's own skirmish scripts from your install: they decide what it builds, which teams it trains, when it attacks and what it guards. Tested outside s&box, where it beats a player who does nothing in about 5 minutes on normal, 9 on easy and 6 to 7 on hard, where it builds defences first, and one just like it in about 16. In s&box it was seen building its base, gathering supplies and training its first teams |
| Terrain | Shown in s&box, with one kind of ground fading into the next as the map says; some cliffs look stretched |
| Team colours | Work in s&box, in the original's blue for you and red for the opponent |
| Winning and losing | Works in s&box, by the original's rule for skirmishes |

## Guesses and approximations

The rule for this project is to port behaviour from EA's source and read values from your installed copy. These parts don't do that yet. Each stays here until it's replaced.

**Invented here, although the original has its own answer**

- Finding a way: a plain search over map cells that ignores how wide a unit is. Units that overlap push each other apart, and those standing still make way for those on the move. The original's `AIPathfind.cpp` reserves cells for each unit instead
- When a building goes up in front of a moving unit, it finds a new way at once. How the original does that comes with `AIPathfind.cpp`
- The look of tracers, rally lines and the selection box, and a limit of one mine message every 10 seconds

**Simplified from the source**

- Three or more units of a kind move in columns in the original; here they keep their places around the nearest one
- The computer opponent skips what its scripts ask of things that aren't made yet: special powers, aircraft, capturing, hacking, and what goes on Overlords and Helixes. It never repairs bridges, and doesn't split up several opponents over several enemies. Units that guard look around their area all the time instead of only when something has just gone in or out
- Hovercraft and climbers would move by the rules for legs, and nobody wanders from side to side. No unit you can make yet needs either. Vehicles don't lean or bounce as they drive
- Supply trucks load beside a building instead of driving to the points inside its model
- Soldiers in a building shoot from its edge instead of from the points in its model
- Units don't hit back at an attacker out of their own reach, and don't check whether something blocks their view
- Nothing flattens the ground under a building or keeps factory exits clear
- Mines ignore water, and idle dozers look for them twice a second
- Bodies vanish after 5 seconds instead of sinking into the ground
- Animations change at once, without the original's in-between ones, and ones that should play forwards and back start over instead
- Buildings without power are drawn at half brightness; the original subtracts a fixed amount
- Some cliffs are stretched, and sounds have no attack or decay
- The 3D view fills the whole screen behind the command bar; the original fits it into the top 80%. The view can't be scrolled with the screen's edge or by dragging the right button

**Not in EA's source release**

- The lettering, which the original takes from Windows

## Intentional differences

The rules of the game follow the original. These changes were asked for, to make it nicer to play.

- The camera glides when it moves, turns and zooms, the same at any frame rate. The original changes its speed at once, and its height in 30 steps a second and only after it stops scrolling
- Holding the middle mouse button pulls the ground along with the mouse. The original turns the view with that button, which is now Alt and the middle button. A quick middle click still puts the view back
- The view goes out to twice the original's furthest height, set by `FurthestZoom` on the `Battle` object in the scene. A battle still starts at the original's height

## What's missing

- A menu for choosing a side, a map and a difficulty, and more than one opponent. Until then, the difficulty is set by `Difficulty` on the `Battle` object in the scene
- America's and the GLA's economies: aircraft, Chinooks, workers, tunnels and the black market
- The other upgrades, such as capturing and the Overlord's add-ons, and those of the other sides
- Experience, generals' points and special powers
- Aircraft, transports, capturing buildings, stealth and crushing
- Fog of war, so the radar shows every enemy, and water and bridges on the radar
- The radar dish on the command centre, and other parts of a building or unit that the original draws as a second model
- Water, bridges, roads, the radiation and fire some weapons leave behind, and particle effects
- In the interface: what the options, chat, beacon and general's buttons open, the original's mouse pointers, and the frames for the other sides. Command buttons for things that aren't made yet are grey and say so
- The original's exact lettering, if Windows' Arial and Times New Roman aren't installed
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
- W, A, S, D, or hold the middle mouse button and drag: move the camera
- Alt and drag with the middle mouse button: turn the camera. A quick middle click puts it back
- Mouse wheel: zoom

## You need your own copy

No game files are included here, and none will be added. The mount loads them only when Steam says that you own Zero Hour (app 2732960) and it is installed. Copies from the EA app or a disc are not recognised.

## Playing with the original's units and maps

These steps come from reading the engine's source and have not been tried from start to finish.

1. Install Zero Hour through Steam.
2. Copy the `Mount` folder into the `mounts` folder of your s&box install. Do this again after an update that changes it; the last one was on 31 December 2026, for the computer opponent's scripts.
3. Restart s&box, open this project and press Play. The map is set by `MapName` on the `Battle` object in the scene.

## Layout

- `Mount/`: the s&box mount project
- `Code/Data/`: readers for the original's data files
- `Code/Logic/`: the rules of a battle, which don't depend on s&box
- `Code/Game/`: what you see and control in s&box, and the test field
- `Tools/`: checks that run outside s&box, and helpers for development

To work on the project, start with [CLAUDE.md](CLAUDE.md) for the rules and [PROGRESS.md](PROGRESS.md) for where it stands.

## Licence

GPL v3, see [LICENSE](LICENSE). Parts are ported from [EA's source release](https://github.com/electronicarts/CnC_Generals_Zero_Hour), copyright 2025 Electronic Arts Inc. Ported files say so at the top. EA's additional terms are in [NOTICE.md](NOTICE.md). The licence covers the code only, not the game's art, sound, maps or names.

This is a modified version and not the original program. It is not affiliated with or endorsed by Electronic Arts. Command & Conquer is a trademark of Electronic Arts Inc.