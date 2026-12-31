# Ground rules

For anyone, human or agent, who works on this project. Read [PROGRESS.md](PROGRESS.md) next: it says what is done, what is half done and what comes next. The [README](README.md) is for players, and holds the list of guesses and approximations.

`<game>` is the Steam install of Zero Hour, `<sbox>` is the s&box install and `<ea-source>` is a clone of [EA's source release](https://github.com/electronicarts/CnC_Generals_Zero_Hour), kept **outside** this repo. Where they are on a given PC belongs in that session's own settings or memory, never in this repo.

## The goal

Command & Conquer: Generals – Zero Hour, playable in s&box, behaving the same as the original. Work goes on piece by piece until it does.

## Translate, don't guess

- Before building any system, open the matching files in `<ea-source>` and translate that logic to C#. Zero Hour is in `GeneralsMD/Code/GameEngine/Source` and `Include`; `Generals/` is the older game. Don't write something similar from memory.
- Keep the original's order, rounding, limits and quirks. It runs at 30 steps a second, and so does ours.
- Numbers come from the data files in the player's own install, read at runtime through the mount. Don't type them into the code. Constants that sit in EA's C++ may be copied with the code.
- Game logic follows EA's source. Quality-of-life changes that the owner asks for are allowed on top. They all go in one list, [Intentional differences](README.md#intentional-differences) in the README. Don't port the original's behaviour back over them, and don't add others without being asked.
- Otherwise, depart from the source only where s&box forces it, and write the reason in the README.
- Where the source doesn't have an answer, say so in the README instead of filling the gap quietly.
- A browser version of the game exists. It is a last resort, for watching how something behaves. Take no code or files from it.

## Licence and names

- A file with ported code starts with EA's copyright and GPL notice, plus a line `Modified 2026: ported to C# for s&box from X.cpp and Y.cpp.` that names every source file it draws on. Copy the header from any file in `Code/Logic`, and extend that line when you port more into a file.
- Keep `LICENSE` and `NOTICE.md`, which holds EA's additional terms.
- The project is called "S& Generals". Keep the README's statement that it isn't affiliated with or endorsed by EA. Don't use EA's logos or box art.
- Credit the owner as `melonexe`. Never use their first name, in code, comments, docs, commits, pull requests or replies.
- Keep personal details, PC-specific paths and AI model names out of the repo. The co-author line your tool adds to commits is fine.

## The game's files

- Art, sound, maps, text, scripts and data load only through the mount, from the player's own install. Never commit, download, redraw or recreate them, and don't commit anything dumped from them. Where the mount can't supply something, use a plain stand-in and list it in the README.
- Ownership is checked through Steam only (app 2732960). No EA app, disc or registry fallback, and no way around the check, not even for testing.
- Treat `<game>` as read-only. The mount finds it through Steam, so don't hardcode its path.
- Leave s&box's code restrictions on. Don't add `Whitelist: false`.

## Finishing a piece

1. Run the checks below, and add one for any logic that isn't trivial.
2. Try it in s&box if it shows on screen, but see "Testing in s&box".
3. Update the README (what works, guesses, what's missing) and PROGRESS.md (the table, what's next, bugs) in the same commit.
4. Look through the staged diff for game files, personal details and PC paths.
5. Commit with a plain sentence saying what changed, and push to `main`. Open a pull request only if asked.
6. Say what was tested, how, and what wasn't. "Tested outside s&box" and "seen in s&box" are different claims.

Mark a known limit with a comment: `// shortcut: <the limit>, <when to lift it>`. `grep -rn "shortcut:" Code Mount` lists them all.

## Checks outside s&box

Needs the .NET 10 SDK and an installed game. Takes about half a minute, and changes nothing in the install.

```
dotnet run -c Release --project Tools/Checks -- "<game>"
```

It stops with `failed: <what>` and a non-zero exit code when something is wrong. It compiles `Code/Data`, `Code/Logic` and most of the mount's readers as plain .NET, which is why those two folders must not use any s&box type.

To look things up in the skirmish scripts, with Python 3:

```
python Tools/skirmish_scripts.py "<game>" "<a file outside the repo>.json"
```

## Testing in s&box

**The owner plays in the same editor. Never restart a battle, spawn things or stop play mode in a game somebody is playing.** Run the first command below, look at what it says, and run it again a little later: if units have been given orders, someone is playing. When in doubt, ask, or stay with the checks above. Never close or restart the editor.

Run these from the project folder, because `sbox-cli` picks the project from the current folder:

```
<sbox>/bin/managed/sbox-cli --call run_csharp '{"path":"<full path>/Tools/Editor/battle_status.cs"}'
<sbox>/bin/managed/sbox-cli --call call_tool '{"name":"compile_status"}'
<sbox>/bin/managed/sbox-cli --call call_tool '{"name":"play_start"}'
<sbox>/bin/managed/sbox-cli --call call_tool '{"name":"play_stop"}'
<sbox>/bin/managed/sbox-cli --call read_console
<sbox>/bin/managed/sbox-cli --skill
```

The last one prints the engine's own instructions for agents. `run_csharp` can reach the project's types through reflection only.

## The mount

`Mount/` is an s&box project of its own. Players install it by copying the folder into `<sbox>/mounts` and restarting s&box, so say so in your reply whenever it changes. To try a change without restarting:

1. From `<sbox>`: `bin/managed/ProjectBuild.exe --project "<full path>/Mount/generals_mount.sbproj" --out "<a folder outside the repo>" --runtime-only`
2. Stop play mode, if nobody is playing.
3. Put the built DLL's path into `Tools/Editor/remount.cs` and run it with `run_csharp`. Don't commit the path.
4. Start play mode.

This lasts only until the editor closes.

Mounted files are at `mount://generalszh/<path in the archive, lower case>` plus the extension s&box gives that kind of file. `Code/Game/GameFiles.cs` has examples.

## s&box pitfalls

- s&box has its own `Vector2` and `ParticleEffect`. Files in `Code/Data` and `Code/Logic` put `using System.Numerics;` *after* the `namespace` line, or they get s&box's `Vector2`. In `Code/Game` it is s&box's (`.x`, `.y`), and it converts to and from the other one.
- The code restrictions refuse `MemoryMarshal`, `ZLibStream` and `Object.MemberwiseClone`, among others. Plain .NET accepts them, so passing the checks doesn't prove that s&box will compile it.
- A public property that starts with a value worked out from a primary constructor's parameter doesn't compile in s&box. Use a readonly field.
- To compile without touching a running game, copy `Code`, `ProjectSettings` and the `.sbproj` to a folder outside the repo and run `ProjectBuild.exe` on it, as for the mount above. Do this before every push.
- Saving a file reloads code into the running game. Fields you just added are null or zero in a battle that is already going, which gives errors until the next start. Give new fields a meaning for zero where you can.
- `ProjectSettings/Input.config` isn't read again while the editor is open, so a new action does nothing until then. `Input.Keyboard.Down( "mouse3" )` reads the middle button without one.
- The editor's screenshot tool ignores `Camera.Viewport`.
- s&box is Z up and in inches, and so are the original's coordinates as we use them: one original unit is one s&box unit. A map cell is 10 units.
- The project's files use tabs, CRLF line endings and spaces inside parentheses. See `.editorconfig`.
