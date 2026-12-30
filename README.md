<p align="center">
  <img src="assets/letitsnow_banner.svg" alt="LethalFantasy Let It Snow" width="600">
</p>

<p align="center">
  <img src="https://img.shields.io/badge/dynamic/json?url=https%3A%2F%2Fraw.githubusercontent.com%2FEPIC3D%2FLethal-Fantasy-Projects%2Fmain%2Fdownloads.json&query=%24.repos.LetItSnow.total&color=green&label=Total%20Downloads" alt="Total Downloads">
  <img src="https://img.shields.io/badge/dynamic/json?url=https%3A%2F%2Fraw.githubusercontent.com%2FEPIC3D%2FLethal-Fantasy-Projects%2Fmain%2Fdownloads.json&query=%24.repos.LetItSnow.latest&color=blue&label=Latest%20Release" alt="Latest Release Downloads">
</p>

<br>

# LetItSnow – a winter for LethalFantasy

A BepInEx 5 mod for LethalFantasy (tested on beta 1.0.3). It adds **Let It Snow** to the level
select's **Environment** tab. Only when you choose it does winter come to the village:

| Rank | Winter | Air |
| --- | --- | --- |
| Simple | a white snow cover | 30 °C colder |
| Normal | deep winter: deep 3D snow, steady snowfall, a sled | 40 °C colder |
| Hard | harsh winter: three times the snowfall | 50 °C colder |

Without the environment the game is untouched.

Supports **LethalFantasy beta 1.0.3**.

**LethalFantasy** is made by **LadyAlice** – support the original game on
[Patreon](https://www.patreon.com/cw/LadyAliceR18). This is an unofficial
fan-made mod and is not affiliated with or endorsed by the game's creator.

> **Performance warning:** the winter is heavy on the GPU – expect a noticeably lower
> frame rate than in the normal game (in testing roughly 60–120 FPS instead of 120+,
> dipping lower with deep snow, a flood and many footprints). If it runs too slow, turn
> off `Snow3D/Enabled` (the deep 3D snow, the biggest cost) and `Flood/Mode`, or lower
> `Snow/MaxDistance` – in the settings (see [Settings](#settings)).

> **Disclaimer:** This software is provided "as is", without warranty of any
> kind. Use it at your own risk. The author accepts no responsibility for any
> damage, data loss or game issues resulting from its use. See
> [LICENSE](LICENSE) for details.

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
flood) drive the winter, and its optional cold effects (frost, frostbite) make it dangerous. Without it LetItSnow
uses a simple weather of its own.

Since RealityCheck 0.7.1 the cold is only a readout by default: switch on `ColdEffects`,
`FrostScreen` and `ColdShiver` in its `[Survival]` settings if you want to feel this winter.

## Install

**With the [LethalFantasy Mod Manager](https://github.com/EPIC3D/LethalFantasy-ModManager)**
(Windows): choose Let It Snow in the list. It can install version 0.3.1 and newer.

**By hand:** install [BepInEx 5](https://github.com/BepInEx/BepInEx/releases) (x64, 5.4.x), then
unzip the release into the game folder, next to `LethalFantasy.exe`. The files go to
`BepInEx/plugins/LetItSnow/`; `letitsnow.dll` and `letitsnow.bundle` are both needed. To update,
close the game and overwrite them.

**To remove it,** delete the folder `BepInEx/plugins/LetItSnow`.

## Settings

In `BepInEx/config/letitsnow.cfg` (it appears after the first start; the older
`com.epicopy.letitsnow.cfg` is renamed, with your settings), or in the game under
*Settings → MODS* with the Mod Menu, which comes with the Mod Manager.

## Building

`dotnet build src/LetItSnow/LetItSnow.csproj -c Release` (copy `GamePath.props.example` to
`GamePath.props` and set your game path). The shader bundle is built with Unity 2022.3.62f1:
`Unity -batchmode -quit -projectPath unity -executeMethod BuildBundles.Build`.
`python tools/pack.py` builds the mod and makes the release zip.

## Notes

- This is an unofficial fan mod and is not affiliated with the LethalFantasy developers.
- No game content is included or redistributed: no game, Unity, BepInEx or
  Harmony binaries, no game art, audio or text. The game's own sounds and
  models are used in place, at runtime.

## License

[MIT](LICENSE)

## Support

If you enjoy the game, please support its author, LadyAlice, first:
<https://www.patreon.com/cw/LadyAliceR18>.

If you'd also like to support this mod:

[![ko-fi](https://ko-fi.com/img/githubbutton_sm.svg)](https://ko-fi.com/E6Z42AUOBQ)
