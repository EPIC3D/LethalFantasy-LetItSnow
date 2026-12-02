# LetItSnow – a winter for LethalFantasy

A BepInEx 5 mod for LethalFantasy (tested on beta 1.0.3). It adds **Let It Snow** to the level
select's **Environment** tab. Only when you choose it does winter come to the village:

| Rank | Winter | Air |
| --- | --- | --- |
| Simple | a white snow cover | 30 °C colder |
| Normal | deep winter: deep 3D snow, steady snowfall, a sled | 40 °C colder |
| Hard | harsh winter: three times the snowfall | 50 °C colder |

Without the environment the game is untouched.

## What it does

- Snow cover on the ground, roofs, fences and trees; deep 3D snow that you wade through,
  with trails that fill in again, her footprints pushed clear, crunchy footsteps.
- Snow builds up and thaws at real rates on the game clock (snowfall, temperature, sun).
- Trees drop their leaves and stand still; grass is hidden; lamps and the snow's own
  bounce light; glitter in sun, moon and lamp light.
- Fireballs and trap explosions melt craters.
- A sled (the raft) that glides on snow and floats on water.
- Meltwater (and her sweat, with RealityCheck) floods the low places; it freezes to walkable
  ice below 0 °C – break through and you can swim up and climb out.

## With RealityCheck

[RealityCheck](https://github.com/EPIC3D/LethalFantasy-RealityCheck) 0.4.0+ is optional but
recommended: its temperature model, her heat (melting around her), her sweat (snowfall and
flood) and the cold survival effects (frost, frostbite) drive the winter. Without it LetItSnow
uses a simple weather of its own.

## Install

Unzip into the game folder (BepInEx 5 required). The files go to
`BepInEx/plugins/LetItSnow/` (`letitsnow.dll` and `letitsnow.bundle`).

## Building

`dotnet build src/LetItSnow/LetItSnow.csproj -c Release` (copy `GamePath.props.example` to
`GamePath.props` and set your game path). The shader bundle is built with Unity 2022.3.62f1:
`Unity -batchmode -quit -projectPath unity -executeMethod BuildBundles.Build`.

## License

MIT
