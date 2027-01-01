# Luaground: functions for mods

## Basics
- Units: 1 = about half a person (a person is 2 high). Angles are degrees, 0 = right, 90 = up. Colours are "#rrggbb" or "#rrggbbaa".
- Times are seconds of game time, so they stop while the game is paused and stretch in slow motion.
- `{...}` arguments are option tables. Everything in them is optional unless marked *needed*. Unknown names are reported as errors. Numbers outside the sensible range are moved to its nearest end.
- Language: Lua 5.2. No `+=`, `//`, `continue`, no coroutines, no `io`. `require "lib.kit"` loads `lib/kit.lua` from the mod's own folder.
- Functions have a dot, methods a colon: `world.mouse()`, `p:pos()`, `menu:open()`.
- `main.lua` runs once, when the mod is loaded. Nothing of the map exists then; characters, weapons, powers, keys and the menu are described there.
- Pictures are PNG, sounds are WAV. File names may only have letters, digits, spaces and `_ - . /`.
- An error in one function is written to the log and only ends that call. A timer or a `mod.on` function that fails 20 times in a row is not called any more; after 500 errors the whole mod is switched off.
- A mod is also switched off when one call never ends (4 million Lua instructions or 4 seconds), takes more than 400 MB of memory or keeps calling itself, and when calls of a quarter of a second or longer add up to about 20 seconds.
- Small differences to normal Lua: the `table` functions refuse tables with `__len`, `__call` must be a function, `unpack` returns less than 100000 values, and a text searched with a pattern may not be too long (length of the text times length of the pattern up to 100000, ten times that for a plain search).

### Things and `.data`
Persons, limbs, objects, effects and sounds are handles. The same thing always has the same handle, so `a == b` works and it can be the key of a table.
- `.kind`: "person", "limb", "object", "fx" or "sound".
- `.data`: a free table for the mod's own notes about this thing (`p.data.mana = 5`). It is not copied or saved with the thing. Two names mean something to the loader, for characters that fight on their own: `.data.owner = person` and `.data.clone = true` say on whose side somebody is, so that helpers leave their maker and each other alone.

A thing that is gone never causes an error:
- `pos()`, `head()`, `hand()` and `feet()` answer with its last known place.
- `exists()`, `alive()`, `awake()`, `selected()`, `cooldown()`, `teleport()`, `use()`, `toggle()` and `fights()` answer false.
- `health()`, `mass()` and `angle()` are 0, `facing()` and `scale()` are 1, `velocity()` and `size()` are 0, 0, `limbs()` and `toggles()` are empty lists.
- Everything else does nothing and returns nil.

## mod
- `mod.id`, `mod.name`, `mod.version`: texts.
- `mod.log(...)` (same as `print`): writes to the mod's log.
- `mod.after(seconds, fn) -> id`; `mod.every(seconds, fn [, times]) -> id` (fn(n), n counts from 1; returning `false` ends it; times 0 = no end); `mod.cancel(id)`. At most 5000 at once. When the map is cleared all of them are dropped without being called, also those that are started while it is being cleared.
- `mod.on(event, fn)`: `"update"` fn(dt), `"step"` fn(dt) (50 per second), `"map"` fn() (a map was opened or cleared), `"death"` fn(person), `"spawn"` fn(thing, itemName) (from the toolbox, pasted or by a mod; after a character's own spawn function), `"remove"` fn(itemName).
- `mod.category{ name=*needed*, description="", icon="art/x.png" }` (128x128): a page of the toolbox. Items go to the category that was described last before them, and if there is only one, all go there. At most 5.
- `mod.character{...}`, `mod.weapon{...}`, `mod.power{...}`: see the end. `mod.menu{...}`: see its own section.
- `mod.key{ id=*needed*, name=*needed*, default="H", press=*needed* fn() }`: a key the player can change in the Controls menu. `default` is a Unity KeyCode name. It is not heard while the player types or a menu of the game is open.
- `mod.save(name, value)`, `mod.load(name [, default])`: a small storage that is kept between game starts. Texts, numbers, true and false; nil deletes. Names up to 80 letters, at most 200 of them and 32 KB together.
- `mod.tuning{ effects=1, shake=1, damage=1, shouts=true }`: the player's taste, for this mod only. `effects` 0..2 is the amount of particles, `shake` 0..3 the shaking of the screen, `damage` 0..10 a factor for world.blast, world.line, world.lightning and `:damage` (below 1 also for the chances to cut off or destroy), `shouts=false` leaves out fx.shout and `:say`. Each call sets all four: what is left out goes back to its default.

### The player's choice
- `mod.characters() -> list` of all persons made by this mod's characters, newest first. The dead are in it too; ask `:alive()`.
- `mod.active() -> person or nil`: the one the keys act on. That is the character that was selected or used last, even if it is dead by now; if there is none, the newest living one (rather not a clone or one that fights on its own). `mod.active(person) -> bool` makes somebody the active one (false = not a character of this mod); if it is not selected, what was selected before is not any more.
- `mod.selected() -> limb or object or nil, clicked`: what the player has clicked (the one closest to the mouse if several are selected; `clicked` is true), or else what the mouse is on (`clicked` is false).
- `mod.pick(itemName) -> bool`: chooses an item in the toolbox, so that the next press of the spawn key places it.

## mod.menu: a window of the mod's own
```lua
local menu = mod.menu{ title="My Mod", subtitle="Version " .. mod.version, key="P" }
local tab = menu:tab{ name="World" }
local slow = 0.3
tab:header("Time")
tab:row{ { text="Slow motion", press=function() world.slowmo(slow, 5) end }, { text="Go on", press=function() world.slowmo(1) end } }
tab:slider{ text="Speed", min=0.1, max=0.9, step=0.1, format="%.1f x", get=function() return slow end, set=function(v) slow = v end }
```
- `mod.menu{ id="main", title (default: the mod's name), subtitle="", key, color="#8a4dff", color2 (default: lighter), image, width=820, height=560, open, close, start } -> menu`. One per mod. `image` is a banner (720x96). `width` 560..1500, `height` 360..960.
  `key` is a Unity KeyCode name; the player finds it as "Menu" among the mod's keys in the Controls menu. The key, Escape and the X close the window, and so does a new map. Without `key` only `menu:open()` opens it.
  `start=fn() -> tab name or nil` is asked when the key is about to open the window: it says which tab to show, nil = the one that was open last. `open` and `close` are called without values after the window has opened or closed.
- `menu:tab{ name=*needed*, icon } -> tab`: at most 12, icon 48x48, names up to 30 letters.
- `menu:open([tabName])` (an unknown name is an error), `menu:close()`, `menu:toggle()`, `menu:isOpen() -> bool`.
- `menu:toast(text [, color])`: a short message in the style of the window, also while it is closed.

A tab shows its elements from top to bottom in the order they were added, at most 400 (every card and every button of a grid counts). Every one can have `show=fn() -> bool`: it is hidden while the answer is false or nil.
- `tab:header(text)` or `tab:header{ text=*needed*, show }`.
- `tab:text(text)` or `tab:text{ text=*needed*, show }`: grey lines. The text may be a function that returns one.
- `tab:button{ text=*needed*, press=*needed* fn(), description="", icon, color, show }`.
- `tab:row{ { text=*needed*, press=*needed* fn(), color, active }, ..., show }`: 1 to 5 small buttons side by side. `active=fn() -> bool` lights one up. A button with the text "" is an empty place and needs no `press`.
- `tab:grid{ { text=*needed*, press=*needed* fn(), description="", image, color, active, show }, ..., columns=4, show }`: many small buttons in 1 to 8 columns, for long lists. `image` is a small square picture at the left. A button whose own `show` answers false leaves no gap. The description appears at the bottom of the window while the mouse is on the button.
- `tab:cards{ { name=*needed*, press=*needed* fn(), image, description="", badge, active }, ..., show }`: cards with pictures. `badge` is a small text, a number or a function that returns one. The description appears at the bottom of the window while the mouse is on the card.
- `tab:toggle{ text=*needed*, get=*needed* fn() -> bool, set=*needed* fn(on), description="", icon, color, show }`: a switch. After `set` it shows what `get` says, so a refused change jumps back.
- `tab:slider{ text=*needed*, min=*needed*, max=*needed*, get=*needed* fn() -> number, set=*needed* fn(v), step=0, format="%.0f", description="", icon, color, show }`: `step=0` is smooth. `format` has one `%d`, `%f` or `%.2f` and any text around it; `%%` is a percent sign.
- `tab:choice{ text=*needed*, options=*needed* { "a", "b" }, get fn() -> index, set fn(index), description="", icon, color, show }`: arrows to the left and right.
- `tab:search([hint])` or `tab:search{ text, show }`: a field that filters the cards, grids, buttons, switches, sliders and choices below it by their names. Rows and texts below it are hidden meanwhile. One per tab.
- `tab:clear()`: removes everything, to build the tab anew.

`show`, `get`, `active`, `badge` and text functions are asked up to five times per second, only for the tab that is open, and once more right after every click. Keep them small and let them change nothing.

## world
- `world.mouse() -> x, y`; `world.time() -> seconds`; `world.paused() -> bool`; `world.random([a=0, b=1]) -> number` between the two, not a whole one.
- `world.view() -> x, y, width, height`: the part of the map on screen (centre and size).
- `exclude`, here and below, is a handle. A person covers all its limbs (also those cut off) and everything it holds, an object its whole machine, a limb only itself.
- `world.people(x, y, radius [, exclude]) -> list of persons`, nearest first, by the nearest limb. The dead are in it too. A limb or a held thing excludes its person here.
- `world.objects(x, y, radius [, exclude]) -> list of limbs and objects`, nearest first, at most 100.
- `world.at(x, y) -> limb or object or nil`: the thing at a point (0.25 tolerance).
- `world.ray(x1, y1, x2, y2 [, exclude]) -> hit or nil`, hit = `{ x, y, nx, ny, thing (nil = wall or ground), distance }`. A thing that covers the start is a hit at distance 0, a wall there is not.
- `world.ground(x, y) -> y or nil`: height of the first wall or ground below a point, within 100. A point inside the ground is lifted out first.
- `world.blast{ x=*needed*, y=*needed*, radius=3, force=8, damage=20, heat=0, fire=0, shock=0, slice=0, destroy=0, exclude, walls=true }  -> number of things hit`.
  Happens once. It also hits whoever made it, unless you name them in `exclude`. It hits every limb in reach, so a person takes the damage on all limbs that are near. `force` (up to 95) is the speed given at the centre, `damage` 0..1000 the damage at the centre (100 on the head or the body kills an ordinary person); both fall off to 0 at the edge. `heat` in degrees added, `fire`, `slice`, `destroy` are chances 0..1 per limb or object to burn, be cut off, or vanish (armour divides the last two), `shock` is electric charge. `walls=true`: things behind walls are spared. Persons who are guarded are only pushed.
- `world.line{ x1=*needed*, y1=*needed*, x2=*needed*, y2=*needed*, width=0.5, ...same as blast }`: the same along a thick line, without falling off; `force` pushes along the line. With `walls=true` it ends at the first wall. For beams call it every 0.05 s with small values.
- `world.pull{ x=*needed*, y=*needed*, radius=6, force=20, spin=0, hold=false, exclude }`: one step of suction (negative force pushes). Call it from a "step" or every(0.02). `force` is speed gained per second, `spin` is sideways speed gained per second, `hold=true` also slows things so they hang in the air.
- `world.projectile{ x=*needed*, y=*needed*, vx=*needed*, vy=*needed*, radius=0.15, life=4, gravity=0, pierce=0, home, turn=180, exclude, hit, step, done } -> projectile (an fx handle)`.
  `hit(h)` gets the same table as `world.ray`, also for walls; return `true` to fly on through it. Each person and each object is met only once. `pierce` is how many things it may pass without `hit` saying so. `gravity` is a factor (1 = falls like everything else). `home` is a handle it flies at, turning up to `turn` degrees per second. `step(x, y, angle, dt)` runs every physics step (keep it small), `done(x, y)` runs once at the end, also when the map is cleared. Effects follow it with `follow=projectile`. At most 40 at once; one too many does not fly, its `done` is not called.
- `world.explode(x, y [, size=0.5])`: the game's own explosion, size 0..1 (hurts everyone).
- `world.lightning{ x1=*needed*, y1=*needed*, x2=*needed*, y2=*needed*, color="#aaddff", width=1, damage=0, exclude }`: one bolt; only the thing at its end (within 0.6) is damaged.
- `world.freeze{ seconds=5, x, y, radius (none = everywhere), exclude }`: things hang in the air and then carry on with their old speed. This mod's projectiles stand still too. `world.unfreeze()` ends all.
- `world.slowmo(scale [, seconds=1])`: scale 0.05..1, seconds of real time.
- `world.shake(strength [, x, y])`: 0..5.
- `world.spawn(itemName, x, y [, flipped]) -> person or object or nil`. Any item of the game or of this mod by its visible name. A person's hips are put there: about 1.45 above the ground it stands on it.
- `world.notify(text)`: the game's message in the corner. Use rarely.

## fx (pictures and light; they never touch anything)
Common options: `x`, `y`, `life=1`, `follow` (a person, limb, object, effect or projectile; x and y are then an offset from it, turned with its facing for persons and limbs), `layer="front"` (`"back"` = behind people, `"middle"` = between, `"top"`), `delay=0`.
Every one returns an fx handle, never nil. `life=0` means: stays until `:stop()`, its target is gone or the map is cleared. When the thing it follows disappears, an effect fades out where it was.
- `fx.sprite{ ..., image=*needed*, size=1 (height), to (size at the end), angle=0, spin=0 (degrees per second), color="#ffffff", alpha=1, fade=0.3 (seconds of fading at the end), fadein=0, glow=0 (0 = normal picture, 1..8 = shines), vx=0, vy=0, flip=false, stretch=1 (width factor) }`
- `fx.glow{ ..., size=1, to, color="#88ccff", power=2 (1..8), fade=0.3, fadein=0, light=true, stretch=1, angle=0 }`: a soft shining ball with its own light.
- `fx.ring{ ..., from=0.2, to=3, width=0.15, color="#88ccff", power=2 }`: a shock wave ring. `from` and `to` are radii.
- `fx.slash{ ..., angle=0, size=2, width=0.35, sweep=140, color="#ffffff", power=3, life=0.18, flip=false }`: a crescent cut.
- `fx.beam{ x1=*needed*, y1=*needed*, x2=*needed*, y2=*needed*, width=0.5, color="#66ccff", core="#ffffff", power=3, wobble=0.1, life=0, layer }`, later `beam:set(x1, y1, x2, y2)`.
- `fx.bolt{ x1=*needed*, y1=*needed*, x2=*needed*, y2=*needed*, color="#aaddff", width=0.08, power=4, jag=0.35, branches=2, life=0.15, layer }`: a drawn lightning bolt. `:set` works too.
- `fx.burst{ ..., count=20, color="#ffffff", color2, size=0.12, speed=4, spread=360, angle=90, gravity=0 (1 = falls like everything else), drag=1, life=0.6, glow=2 (0 for smoke), image, spin=0, shape="dot" ("dot","spark","smoke","shard"), inward }`: particles, once. `inward=true` makes them gather towards the centre, without gravity and drag.
- `fx.stream{ same as burst, rate=40 (per second), life=0.6 (of each particle), time=0 (0 = until stop) }`.
- `fx.aura{ target=*needed* (person, limb or object), color="#ffdd55", color2, style="flame" ("flame","glow","spark","smoke"), size=1, rate=30, power=2, light=true }`, until `:stop()`.
- `fx.trail{ follow=*needed*, width=0.2, time=0.3, color="#ffffff", power=2, x=0, y=0, life=0 }`.
- `fx.flash(color [, alpha=0.5, seconds=0.2])`: the whole screen; softened if the player turned fancy effects off. Only the strongest one is shown at a time.
- `fx.shade(color [, alpha=0.6, seconds=0 (0 = until stop), fade=0.4])`: darkens or tints the map behind people and effects (for domains).
- `fx.shout{ text=*needed*, x, y, color="#ffffff", size=0.5, life=1.2, follow, shake=0.03 }`: big comic lettering. With `follow` it stands above the thing, and a new one pushes the last one up.
- Handle methods: `:move(x, y)` (the new offset if it follows something), `:turn(angle)`, `:size(s)`, `:width(w)` (the same), `:color(c)`, `:alpha(a)`, `:stop([fade])`, `:alive() -> bool` (false while it fades out after `:stop`), `:pos() -> x, y`, `:set(x1, y1, x2, y2)` (beams and bolts only).

Very dark colours cannot shine: they are painted normally and bring no light, which is good for black flames.

## sound
- `sound.play(name [, { x, y, follow, volume=1 (0..1), pitch=1 (0.05..3), vary=0.05 }]) -> sound`: `name` is a file in `sounds/` without `.wav`, at most 30 seconds long. Without a place it is heard everywhere.
- `sound.loop(name [, same + fade=0.2, life=0]) -> sound`: until `:stop()`, its target is gone or `life` is over.
- Methods `:stop([fade])`, `:volume(v)`, `:pitch(p)`, `:alive()`.

Both return a sound, never nil; if it was left out it is simply over. Slow motion makes sounds deeper.

## person
Questions: `:exists()`, `:alive()`, `:awake()` (alive and able to move), `:pos() -> x, y` (chest), `:head() -> x, y`, `:hand([n]) -> x, y` (1 = front hand, 2 = back hand), `:feet() -> x, y`, `:facing() -> 1 or -1`, `:velocity() -> x, y`, `:scale() -> number`, `:health() -> 0..1`, `:limbs() -> list`, `:limb(name) -> limb or nil`, `:name() -> itemName`, `:selected() -> bool`.
Limb names: Head, UpperBody, MiddleBody, LowerBody, UpperLegFront, LowerLegFront, FootFront, UpperLeg, LowerLeg, Foot, UpperArmFront, LowerArmFront, UpperArm, LowerArm.
Moving:
- `:face(x)`: turn towards x.
- `:pose(name [, seconds])`: "guard", "aim" (both arms forward), "aimUp", "cast" (front arm forward), "raise" (arms up), "charge" (hands at the hip), "crouch", "fly", "sit", "flat", nil = normal. A pose with seconds lies over one without; after it the other comes back. `:aim(x, y [, seconds])`: points both arms at a place.
- `:push(vx, vy)`: adds speed without knocking the person out. `:velocity(vx, vy)`: sets it. `:teleport(x, y [, keepSpeed=false]) -> bool`: the chest goes there with everything that is held; inside walls it tries places nearby, then refuses (false).
- `:dash(x, y, speed [, { hit=fn(h), done=fn(), ghost=false }])`: flies there in a straight line, speed 1..90. `hit` gets a ray table, once for each person and object it meets; `ghost` passes through things. It stops before walls and keeps its feet off the ground. Nothing can hurt the person on the way and for 0.25 seconds after. `done` runs when it arrives, is stopped or dies. A new dash replaces the old one, whose `done` is then not called.
- `:float([on=true])`: no gravity, stays upright, pose "fly" unless there is another. Ends at death.
- `:stun(seconds)`: knocked out (0 = wake up). `:wake()`.

Health:
- `:damage(amount [, x, y])`: 100 kills an ordinary person. With a place the nearest limb is wounded; what hits an arm or a leg also counts for the body.
- `:heal([amount])`: percent of full health; without an amount everything (wounds, blood, bones, and it wakes the dead while head and body hang together). `:kill()`. `:remove()`: what it holds falls down.
- `:guard(seconds)`: cannot be hurt (0 = end, -1 = until ended). Each call replaces the last one.
- `:stats{ health=1, strength=1, regen=1, speed=1, armor=1 }`: factors of an ordinary body; what is left out is 1. Strength up to 10, speed 0.1..5. `armor` divides damage. `regen` above 1 also heals that many percent of full health per second, less one. `:stats()` goes back to those of the character or its form.

Looks:
- `:skin(image [, scale=4])`: body picture; nil = back to the character's own.
- `:overlay(slot, {image=*needed*, limb="Head", x=0, y=0 (units from the limb's centre, for a person facing right), size=*needed* (height in units), behind=false, glow=0, color="#ffffff", sway=0 (0..3)})`, `:overlay(slot, nil)` removes it: hair, masks, capes. At most 24 per person.
- `:tint(color)`, `:glow(color [, power=2])` (0 = off); nil as colour ends them. `:hide([on=true])`.
- `:say(text [, color="#ffffff"])`: short for fx.shout above the head; returns the effect, or nil if the player switched shouts off.

Things:
- `:give(itemName [, hand=1 [, together=false]]) -> object or nil`: nil if there is no such item or the hand is gone. With `together` Ctrl+Z takes the thing and the person away in one go. `:held([hand]) -> object or nil`. `:drop()`.
- `:ignore(thing [, on=true])`: no collisions between the two.

For this mod's characters (for others they answer nil or false):
- `:technique() -> id`, `:technique(id) -> bool`: the chosen one. `:use(id, x, y) -> bool`: false if it is down, cooling down or not allowed.
- `:form() -> id or nil`, `:form(id) -> bool` (nil or "" = normal): false from inside `enter` and `leave`, and while dead, except for going back to normal.
- `:toggle(id) -> bool`, `:toggle(id, on) -> bool`, `:toggles() -> list of ids that are on`. Switching on is refused (false) while dead, and inside the `on` and `off` of another one.
- `:fights() -> bool`, `:fights(on)`: whether it fights on its own.
- `:cooldown(name, seconds) -> bool` (for everybody): true if it was ready (and starts it).

## limb and object
Both: `:exists()`, `:pos() -> x, y`, `:angle()`, `:angle(a)`, `:velocity()`, `:velocity(vx, vy)`, `:push(vx, vy)` (a limb takes the rest of the body along), `:spin(degreesPerSecond)`, `:mass()`, `:name()`, `:person() -> person or nil` (owner or holder; a limb that was cut off still has its owner), `:damage(amount [, x, y])`, `:burn([seconds=3])` (0 = put out), `:heat(degrees)`, `:shock(amount)`, `:freeze([seconds=5])` (0 = end), `:vanish()` (disintegrates), `:break_()`, `:teleport(x, y)`, `:remove()` (an object with its whole machine; a limb vanishes), `:ignore(thing [, on=true])`.
Limb only: `:part() -> limb name`, `:slice()` (cuts it off), `:crush()`, `:breakbone()`, `:heal()`, `:alive()`.
Object only: `:glow(color [, power=2])` (0 = off), `:size() -> width, height`.

## Items
```lua
mod.character{
  id="saiyan", name="Saiyan Warrior", description="...", thumbnail="art/thumb_saiyan.png",   -- 256x256
  skin="art/skin_saiyan.png", scale=4,                      -- 18*scale x 79*scale pixels
  overlays={ hair={ image="art/hair_saiyan.png", limb="Head", x=0, y=0.1, size=0.6 } },
  stats={ health=3, strength=2, regen=3, armor=2 },
  techniques={ { id="wave", name="Kamehameha", description="...", cooldown=3, use=function(p, x, y) end,
                 listed=true, extra=false, allowed=function(p) return true end }, ... },
  forms={ { id="super", name="Super Saiyan", description="...", enter=function(p) end, leave=function(p) end, update=function(p, dt) end,
            skin="...", scale=4, overlays={ hair={...} }, stats={...} }, ... },
  toggles={ { id="aura", name="Aura", description="...", group="Looks", start=false, on=function(p) end, off=function(p) end, update=function(p, dt) end }, ... },
  actions={ { id="menu", name="Open the menu", description="...", press=function(p) end }, ... },
  spawn=function(p) end, update=function(p, dt) end, death=function(p) end, hurt=function(p, limb, amount) end,
  ai=true,                                                  -- adds "Fight on its own" to the right-click menu
}
```
**How it plays.** Click the character, point at the target and press B to use the chosen technique towards the mouse. N takes the next technique, U the next form, H uses the weapon in the hand; all four can be changed in the Controls menu. F does what it always does in the game: on a hand it picks up what is near or drops what is held. Right-click lists the actions, techniques and forms. All characters are equally tall.

**Techniques**, up to 60. `cooldown` is handled by the loader; `use` is not called while dead, knocked out or cooling down. `allowed`: while it answers false, the technique is passed over by the next-technique key and by fighting alone, and `use` is refused. `listed=false`: not in the right-click menu. `extra=true`: not there, not reached with the next-technique key and not used when fighting alone; only `p:technique(id)` and `p:use(id, x, y)` reach it, for example from a menu.

**Forms**, up to 20, one at a time. Entering applies skin, overlays (added to the character's own, the same slot replaces) and stats, then calls `enter`. Going back to normal restores the character's own and then calls `leave`. From one form to another `leave` of the old one comes first. What a form leaves out stays as the character's. `listed=false`: not in the right-click menu, for characters with many forms. Dying does not leave a form: `update` rests until the character is revived, `leave` is not called.

**Toggles**, up to 60, any number at once. `start=true`: on from the beginning. `update` runs every frame while on and alive. All are switched off, the last one first, when the character dies, and come back after `:heal()` revives it. `group` is only a note for the mod itself.

**Actions**, up to 20: own entries at the top of the right-click menu.

**Functions of the character.** `spawn` runs one frame after it appears, also for copies, pasted contraptions and `world.spawn`; form, technique and toggles of a copy are restored after it. `update` runs every frame while alive. `hurt` runs at most once per frame with the limb that was hit hardest; `amount` is percent of its health. `death` runs once per death, before the toggles are switched off. If the character is removed, nothing is called: effects that follow it end by themselves, and timers should ask `p:exists()`.

**On its own** it looks for a living enemy within 14, walks closer, uses a random technique every few seconds and may change its form below half health. It takes `x, y` from the enemy, not from the mouse.
```lua
mod.weapon{
  id="cleaver", name="Soul Cleaver", description="...", thumbnail="art/thumb_cleaver.png",
  image="art/cleaver.png", length=2.2,                      -- picture shows the weapon standing up, tip at the top; length in units
  grip=0.12, guard=0.25,                                    -- heights in the picture, 0 = bottom, 1 = tip
  sharp=1, mass=1, cut=0.5,                                 -- mass = factor of the game's sword; cut = chance to cut a limb off on a fast hit
  glow="#000000", power=0,                                  -- picture shines if power > 0
  trail="#ffffff",                                          -- colour of the swing trail, leave out for none
  use=function(w, p, x, y) end, cooldown=1,                 -- key H, towards the mouse; p is the holder or nil
  hit=function(w, thing, x, y, speed) end, update=function(w, p, dt) end,
}
mod.power{
  id="bomb", name="Spirit Bomb", description="...", icon="art/power_bomb.png",                -- 154x154
  start=function(x, y) end, hold=function(x, y, dt, startX, startY) end, stop=function(x, y, startX, startY) end,
}
```
**Weapons**: `sharp=0` is a blunt one. `mass` 1 already weighs more than an arm, so stay near it. H uses it, and so does a signal through a wire. F on the weapon or the hand drops it, "Drop it" in the right-click menu too. H goes to the selected people, or to the active character like the technique key; if none of them holds a weapon, to a selected one that lies around, or to the one that an ordinary person picked up last. `use` is not called while its holder is knocked out. `hit` runs from speed 3 on, at most every 0.25 seconds for the same thing.

**Powers** are in the toolbar's power tab; two or more powers of a mod share one fold-out. `start` or `hold` is needed. `hold` rests while the game is paused. `stop` always runs once after `start`, also when a menu opens, another tool is chosen or the map is cleared.

Names of items must be unique, up to 40 letters, without `< > / \`. An `id` has letters, digits and `. _ -`.

## Limits
Nothing breaks when a limit is reached; what is too much is left out, and its handle is one that is already over.

| per mod | at once |
|---|---|
| effects | 400 (`fx.burst` only up to 300) |
| lights that effects throw on their surroundings | 60, bursts and small glows only up to 40 (the effect itself still shows) |
| particles | 3000, fewer at a low frame rate |
| projectiles | 40 |
| sounds | 26 short ones and 20 loops; the same short sound at most 3 times within 0.04 seconds |
| timers | 5000 (an error) |

All mods together can have 32 powers, and at most 8 mods can have any (more is an error).
