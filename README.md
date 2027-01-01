# Luaground

Lets you use Lua mods in People Playground.

The game is moving its mods to Lua, but that part isn't finished yet, and the old C# mods are switched off. This is a loader that works in the meantime. Once the official one is out, this one turns itself off so the two don't fight.

It's not official and has nothing to do with the developers.

Made for People Playground 1.28.81 on Windows.

## Install

1. Close the game.
2. Download `LuagroundInstaller.exe` from [Releases](../../releases) and open it.
3. It finds the game by itself. Press **Install**.

Windows might say "Windows protected your PC" because the installer isn't signed. Click **More info**, then **Run anyway**. If you'd rather not run an exe, get `Luaground.zip` instead, unpack it and double-click `Install.bat`. It does the same thing, and you can open `install.ps1` in Notepad to see how.

If it stops working after a game update, open the installer again and press **Update or repair**. Updates can overwrite the two files it needs.

## Adding mods

1. Put the mod's folder in the `Mods` folder of the game. **Open mods folder** in the installer takes you there. The `mod.json` has to be right inside the mod's folder, not one folder deeper.
2. Start the game and open the Mods menu.
3. Find the mod and press **Enable**.

New mods are always off until you turn them on. If a mod's code changes later, it goes off again and you have to enable it again, so nothing gets swapped out behind your back.

It only runs Lua mods made for this loader. Old C# mods still won't work.

## Is it safe?

Mods only get what the loader gives them: spawning stuff, effects, sounds, keys, menus and so on. They can't open your files, go online or start other programs. If a mod gets stuck in a loop, it gets stopped instead of freezing your game.

No sandbox is perfect though, so still only use mods from people you trust.

## What the installer changes

- Adds `Luaground.dll` to the game's `Managed` folder
- Adds one entry to `ScriptingAssemblies.json` and one to `RuntimeInitializeOnLoads.json`, so the game loads it
- Makes a `Luaground` folder in the game folder for backups of those two files, settings, the log and whatever your mods save

The game's own code isn't touched.

## Uninstall

Close the game, open the installer and press **Uninstall** (or use `Uninstall.bat` from the zip). Your mods stay where they are. You can delete the `Luaground` folder too if you want everything gone.

## Something's broken

Look in `Luaground\log.txt` in the game folder. Mod errors show up there with the file and line. If you open an issue, put the log in it.

## Making your own mod

A mod is a folder with a `mod.json` and a `main.lua`. This one pushes everything away from your mouse when you press J.

`mod.json`:

```json
{
  "Runtime": "luaground",
  "Identifier": "yourname.hello",
  "Name": "Hello",
  "Authors": ["yourname"],
  "Summary": "Press J to push everything away from the mouse.",
  "Version": "1.0.0",
  "GameVersion": "1.28"
}
```

`main.lua`:

```lua
mod.key{
  id = "push", name = "Push away", default = "J",
  press = function()
    local x, y = world.mouse()
    world.blast{ x = x, y = y, radius = 4, force = 12, damage = 0 }
    fx.ring{ x = x, y = y, to = 4, color = "#66ccff" }
  end
}
```

You can also make characters with their own moves and forms, weapons, powers and menus. [API.md](API.md) has every function.

While you're working on a mod, close the game and change `"developer": false` to `true` in `Luaground\settings.json` (the file shows up after the first start). Then the mod stays on when you change its files, and the Mods menu gets a Reload button.

## Building it

You need the .NET SDK, Git Bash and the game. Run `bash build.sh out` for the loader, then `bash installer/build.sh out/Luaground.dll out` for the installer. If your game is somewhere else, change the path at the top of `build.sh`.

## License

MIT
