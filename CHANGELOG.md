# Changelog

## 0.3.1 – Fixes, new settings file

Tested against LethalFantasy beta 1.0.3. Works on its own; RealityCheck 0.7.1 recommended.

**Settings file:** now `BepInEx\config\letitsnow.cfg`. The old `com.epicopy.letitsnow.cfg`
is renamed at the first start, with your settings.

**With RealityCheck 0.7.1** the cold is only a readout by default. For frost, shivering and
frostbite switch on `ColdEffects`, `FrostScreen` and `ColdShiver` in its `[Survival]` settings.

**Fixes**

- After a snowy mission the trees could stand still, without wind, in later missions without snow.
- The snow caps on fences go away when you choose another environment.
- On the sled, or walking on top of the snow, she still leaves her marks in the snow far from
  where you got on.
- Lamps light the snow from the start of a level, not up to 20 s later.
- F9 no longer writes a debug report (with a short hitch): it is the line-up key of
  RealityCheck. The report has a new setting, `[Debug] ReportKey`, off by default.
- Without RealityCheck snow depth and water use the true scale of the world, as with it; deep
  snow builds up faster.
- A RealityCheck older than 0.4.0 no longer stops the weather: the simple one is used.
- The search for the wind sounds stops after a few tries, and open water costs less per frame.
- Removed two settings that did nothing: `[Snow] Snowfall` and `[Weather] Mode`.

The package now has a `game-versions.txt` with the game versions it was tested with.

## 0.3.0 – Winter wind

Tested against LethalFantasy beta 1.0.3.

**Winter wind**

- In the Let It Snow environment a steady winter wind blows (the game's own dust devil ambience),
  quiet on Simple, louder on Normal and Hard.
- Now and then a strong gust swells up and dies away (more often in a harsh winter).
- Under a roof the wind is muffled and quieter; silent in the lobby and in the shrink house.
- Seamless: two layers crossfade, so the clip's loop point is never heard.
- New settings (Weather): WindSound on/off, WindVolume.

**Fixes**

- When the Let It Snow environment is not chosen the mod now rests completely (no per-frame
  weather work or ambient light writes): no more lobby micro-stutter.

## 0.2.0 – Smoother snow, sled bottle, snowfall

Tested against LethalFantasy beta 1.0.3. Works on its own; RealityCheck 0.4.0+ recommended.

**Smoother snow**

- No more hard snow edges: the cover thins out softly towards bare ground, roofs and walls.
- Snow that comes or goes (collapsed houses, explosions, melting) fades over a few seconds
  instead of popping; no more blinking blocks or slivers on steep walls.
- Footprints get soft rims and press in gently; little puffs when snow is pressed.
- Your own small footprints in the 2D cover, 50% bigger; a deeper path in 3D snow.
- Roof snow blends between detail levels; no pop-in at the level start.

**Warm places**

- No snow over leylines, on forges, the anvil and the cauldron (roofs above keep theirs).
- Hot footprints near you always melt their snow (the nearest heat spots win).

**Winter**

- You get the raft bottle at the start of a snowy mission (as on the stomach level):
  call the sled up and put it away again.
- Falling snowflakes when the winter has its own snowfall (Normal and Hard).
- Trails and melted patches fill in much more slowly (about half an hour at 1 mm/h).

**Performance**

- A collapsed house only rebuilds the snow map around it; the snow cover is faded on a
  small half-float texture; less work per frame overall.
- Inside the shrink house all snow work pauses.

## 0.1.1 – First release

Tested against LethalFantasy beta 1.0.3. Works on its own; RealityCheck 0.4.0+ recommended.

**Environment**

- "Let It Snow" in the level select's Environment tab: Simple (snow cover, 30 °C colder),
  Normal (deep winter: deep 3D snow, steady snowfall, a sled, 40 °C colder) and Hard
  (three times the snowfall, 50 °C colder). Without it the game is untouched.

**Snow**

- A snow cover on the ground, roofs, trees and objects; it builds up and thaws at real
  rates on the game clock (snowfall, temperature, sun).
- Deep 3D snow (from real snowfall): you wade through it, your trail fills in again,
  her body pushes it clear; crunchy footsteps with the game's own sound; a white veil
  when your eyes are under the surface.
- Snow on roofs and snow caps on fences and low walls.
- Trees drop their leaves and stand still in winter; grass is hidden.
- Glitter in sun, moonlight and lamp light; lamps light the snow, and the snow throws
  light back onto walls.
- Fireballs and trap explosions melt craters; snow melts off the red and blue crystals.

**Water and ice**

- Meltwater (and her sweat, with RealityCheck) collects in the low places; no snow under
  open water.
- Below 0 °C it freezes into walkable ice (real lake-ice rates) that snow can lie on; if
  you end up under it you can swim up and break through.

**Sled**

- The raft becomes a sled: it glides on snow, still moves on bare ground, bounces off
  walls, stops when nobody rides it and floats on the water.

**With RealityCheck**

- Its temperature model sets the air; her heat melts the snow around her and her prints;
  her sweat falls as snow and feeds the flood; the cold survival effects (frost,
  frostbite) apply.
