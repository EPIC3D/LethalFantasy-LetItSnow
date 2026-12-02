# Handoff – LetItSnow (snow cover)

For: the first Claude session in this folder. Status: **design agreed, nothing implemented** (2026-12-02).
Folder is empty apart from docs (no csproj, no git yet). Origin of the design:
`D:\dev\LethalFantasy-Comparator\docs\HANDOFF_SNOW_COVER.md` (same content, written from RealityCheck's side).

## Vision (user, 2026-12-02)

A **Christmas-mood** mod: snow cover, autumn/winter trees, cold light. Combined with RealityCheck's
temperature it becomes a **survival mode**: you must protect yourself from the cold (later, gameplay –
toggleable). **The survival mode lives in RealityCheck**, not here (user, 2026-12-02); LetItSnow only
supplies the cold (offset, snow, wind-chill inputs) and the visuals. Already in RealityCheck and tested:
shivering / cooling down (`Shiver.cs`), heat sources (`Hearth.cs`), wind strength (`Wind.cs`), fainting
from heat. Missing: **fainting from cold**. When snow is on, LetItSnow applies a **default temperature offset** (cold) to
RealityCheck's air temperature → the RealityCheck API must also accept an external offset
(e.g. `Api.SetExternalOffsetC(source, value)`), not just expose readings. Two-way link.

## What the user wants

1. **Where:** ground and houses (roofs). Anything covered from above gets no snow, but the edge is soft,
   as if blown in under open places.
2. **Step 1:** white projection. **Step 2:** real 3D thickness (same mod).
3. **Melting:** footprints, her heat (and objects) melt/press it away; fresh snowfall regenerates it
   when conditions allow.
4. **Visual only:** feet/objects visually sink; no colliders, no slowdown, gameplay unchanged.
   Slowdown in deep snow = maybe later, optional, off by default.

## Autumn foliage (user, 2026-12-02)

LetItSnow will also turn tree leaves yellow/brown (seasonal tint, e.g. by temperature). The game already
has leaf fall and bare trees. Code search found little: trees are `KiriHLODDestructibleTree` (~line 5920),
a `LeavesDestruction = 320` enum entry (~88080, likely a sound/effect on tree destruction), terrain
`drawTreesAndFoliage = false` (trees are separate objects). To probe at runtime: tree prefabs, leaf
materials (tint via `MaterialPropertyBlock` / color property), where bare-tree variants and the leaf-fall
effect come from.

### Shockwave → leaves drop instead of toppling (user, 2026-12-02)

A tree hit by a step **shockwave** (far range) should not fall over but shed its leaves (→ bare tree).
Direct hits (close range / crushed) stay as in the game. Found so far:
- Step force: `PlayFootstepImpactSound` (~line 39193) → `footType.ApplyStepForceToObjects(capsuleProperties)`
  with `closeScale/closeForce` vs `farScale/farForce` (`footStats.Shockwave_Object_Radius/Launch`,
  `Giantess.FOOTSTEP_SHOCKWAVE_NERF`).
- Objects are built from components: `DestructibleForce<T>` subclasses (~2916–3060):
  `DestructibleParticleSystem` (probably the leaf fall), `DestructibleShakeObject`,
  `DestructibleApplyForce`, cache/restore classes.
- To do: read `ApplyStepForceToObjects` and a tree prefab's component list at runtime; patch so that in
  the far band trees get shake + leaf particles + bare variant, but no topple force. This is a small
  gameplay-visible change – make it a config toggle.

## Cold light filter (user, 2026-12-02)

Wintry mood: a cold colour grade, strength following temperature / snow cover. Cheapest: own global
URP `Volume` (high priority, runtime-created `VolumeProfile`) with `WhiteBalance` (temperature < 0),
slight `ColorAdjustments` desaturation, maybe a soft `Bloom` on snow. No bundle needed. Probe: does the
game's camera have post-processing enabled, and which Volume overrides the game already uses (blend, don't fight).

## Link to RealityCheck (required; passive without it)

RealityCheck (`D:\dev\LethalFantasy-Comparator\src\RealityCheck`, GUID `com.epicopy.realitycheck`)
owns the temperature model. Everything there is `internal` today, so it needs a small **public API**
(planned for RealityCheck 0.4.0, name e.g. `RealityCheck.Api` / public `Climate`):
- air temperature: `Climate.Current()` → (tempC, humidity, where), `Climate.TempAt(height)`
- snowfall: `Precip.Snow` (bool) and its rate (mm/h)
- her heat near a point (Steam/Glow/Hearth data), step events (`StepHook`, `JumpWatch`) with
  contact areas (`Footwear`)
LetItSnow: `[BepInDependency("com.epicopy.realitycheck", SoftDependency)]`; if RealityCheck is absent →
log once and stay passive. Reference the RealityCheck dll at compile time (Private=false) or use reflection.

## Technique (best practice, agreed)

- **Snow-depth map** (R float RenderTexture) around the player, scrolling with them; size/resolution
  tuned to the player's scale, not hers (she goes up to 23 040 m).
- **Occlusion:** orthographic top-down depth-only camera → "top surface" height; snow only where the
  surface is the top; blur the mask a few metres for soft edges.
- **Stamps** (GPU blit): footprints/objects subtract depth, heat melts, snowfall adds.
- **Step 1:** shader blends white on up-facing surfaces by depth × mask.
- **Step 2:** a dense grid mesh draped on the top-surface height, displaced by depth (no tessellation,
  no change to the game's own shaders). LOD by distance.

## Tooling

- Unity Editor **2022.3.62f1** (installed by user) – bundles must match the game's 2022.3.62 + its URP
  version (read the version from the game's `Unity.RenderPipelines.Universal.Runtime.dll`).
- Claude writes the shader(s) + an editor script with a "Build bundle" menu item; user builds the bundle.
- Copy the csproj/GamePath.props pattern from RealityCheck.

## Probe results (2026-12-02)

- **Ground = Unity `Terrain`, built at runtime** from tiles: decompiled ~line 8087 creates
  `"TERRAIN " + tile.name` with `TerrainTile`, `Terrain`, `TerrainCollider`; `TerrainData` size
  `bounds.size.x × 128 × bounds.size.z`, layers from `TerrainPainter.Instance.terrainLayers`.
  → heights readable on CPU via `terrain.SampleHeight` (good for the draped mesh).
- **Terrain shader = MicroSplat** (`MicroSplatDecalReceiver` added per tile ~line 8121, `MicroSplatDecal`
  ~7281). MicroSplat's own snow module is **not** in the build (no `_Snow*` properties found).
- **URP has `DecalRendererFeature`** (string in `globalgamemanagers.assets`) – a bundle-free white
  projection via `DecalProjector` may work; confirm at runtime that the feature is active and a decal
  shader/material exists (the built-in "Shader Graphs/Decal" may be stripped → then bundle).
- URP version: Unity 2022.3 ships URP 14.0.x; a fresh 2022.3.62f1 project picks the matching one.
- Houses/trees: ordinary meshes (layers still to check at runtime – log layer names under the camera).

## Runtime probe results (F9, Meadow V3, 2026-12-02)

Probe works (F9 → log; ~1 s hitch from FindObjectsOfType over ~27k renderers – debug only).
- Terrain: 12 tiles 60×60×128 m, layer **Ground**, shader **MicroSplat Kiri**, heightRes 257. Some hills
  are meshes with `NewToon/ToonTerrain Simple`.
- Almost everything else: **`KiriToon/Diffuse Uber`** (custom toon). Layers: trees on **Default**,
  houses on **Walls / Prop / HouseFloor / Surface**, items **Item**, player **Player**, her **Giantess**.
- Trees: `Tree_09(Clone)` (KiriHLODGroup) → child **`Leaves`** (DestructibleCreateCacheItem) with
  `Tree_LOD0/1/2.Leaves` renderers (material `MedievalTown_Tree`; LOD2 uses atlas `MedievalTown_MAIN`),
  child `Tree` (trunk mesh + collider), `Trunk`. Distant trees = `Tree Bundle(Clone)` HLOD meshes
  (`MedievalTown_Tree_OOB`). Leaves are a **separate destructible part** → bare tree = leaves removed.
  Colour props: `_BaseColor`, `_LightingTop/Mid/BotColor` … → autumn tint via MaterialPropertyBlock on
  leaf renderers (HLOD bundles need the same, or swap material copy).
- URP: `URP-HighFidelity`, features: EndlessGround, Altos (sky), GrabScreen, RenderObjects, WetScreen,
  VolumetricFog. **No Decal feature, `Shader Graphs/Decal` missing** → DecalProjector route is out.
  URP Lit/Unlit/Particles-Unlit shaders exist.
- Post: camera post-processing on; one global Volume `PostProcessing` prio 0 with Bloom,
  ColorAdjustments, Vignette, Tonemapping, **WhiteBalance**, ShadowsMidtonesHighlights → cold filter =
  own global Volume prio > 0, blended by weight.
- Destructibles: DestructibleParticleSystem 402, ShakeObject 358, CreateCacheItem 1537 (leaves/trees).

**Snow rendering decision proposal:** screen-space snow as an own **ScriptableRendererFeature** (bundle
shader): reconstruct world position + normal from the depth texture, whiten up-facing pixels by the
snow-depth/occlusion map → works on terrain, houses, everything, without touching game materials.
Step 2 (thickness) = draped mesh as planned.

## Next step (old)

Runtime probe in a tiny plugin: list Terrains, renderer layers, URP renderer features, whether a decal
shader is findable (`Shader.Find`). Then decide: DecalProjector (step 1, no bundle) vs. bundle shader.

## Frost mode as a level environment (user, 2026-12-02)

Once the snow works: offer **"Frost"** in the level-select **Environment** tab, next to the game's own
environments (Sock, Rain, Stomach …). Selecting it turns on LetItSnow (snow, cold offset, cold light,
winter trees). RealityCheck reads the environment via `SceneLoader.InstanceData.GetChosenEnvironmentString`
– find how environments are listed/registered in the decompiled source before adding one.

## Bundle build lessons (2026-12-02, cost a lot of rounds – read!)

- Build with Unity **2022.3.62f1** (exact game version). f3 bundles are rejected.
- `unity/Packages/manifest.json` must include **`com.unity.modules.assetbundle`** – without it the bundle has
  no AssetBundle object and the game says "not compatible with this newer version of the Unity runtime"
  (misleading). Check build.log for "module AssetBundle is disabled".
- An active **URP asset** must be set before building (BuildBundles.cs does it), otherwise URP's scriptable
  stripping removes every shader variant → `shader.isSupported == false`. Check build.log:
  "After scriptable stripping: 1" and "d3d11 (total internal programs: N>0)". Game runs D3D11.
- Never patch bundle headers by hand; the header was never the problem.

## Status 2026-12-02 (screen-space snow works, tested in game)
- `ScreenSnow.shader` (full-screen pass at AfterRenderingTransparents): world pos + normal from depth,
  depth-edge rejection (uneven jumps only), 1 px and 3 px normals (both must face up: kills depth-noise stripes).
- Mask RT: characters (SkinnedMeshRenderers), rubble (`CacheRendererParent.Setup` hook), every Rigidbody object
  except trees ("Tree" in a parent name or a `Leaves` child; trees sway, keep snow) – only `isVisible` renderers
  are drawn (drawing all of them cost ~70 FPS). Walls layer = 0.5 (no roof blanket), Item layer = 1.
- Occlusion map (`Occlusion.cs`): 256² cells, 0.5 u; RGBA = top height, interior, roof, rebuilt-time.
  Second map RG = ground height (lowest visible hit) + precomputed blow-in openness. Built only on level load,
  recentre (32 u) or building collapse/restore (Harmony hooks, 0.5 s debounce); raycasts and openness rows
  run under a 1.5 ms/frame budget, both maps swapped in together. Physics objects never block the sky.
- Roof blanket: roof flag + within tile layer (−0.6/+1.2 of top); upright faces only if they face down-slope
  and a slope-aligned tread lies within 0.4 u below on screen (fixed dormer/round-window arcs).
- Rebuilt and collapsed buildings: footprint (xz bounds +0.6) bare until `Snow/Snowfall` (cover per minute, default 0).
- Her footprints (`Prints.cs`, game footstep event): 32 ovals from foot/toe bones, bare until Snowfall fills them.
- FPS: ~100–120 standing, ~80 while she walks; no more 10–20 drops.
- Next: RealityCheck API (temperature/snowfall drive Coverage, Snowfall, melt; −25 °C offset), heat melt around her,
  cold light filter, autumn leaves + shockwave leaf drop, Frost environment, half-res pass if FPS needed, 3D thickness.

## Status 2026-12-02 evening: 3D snow layer works (user: "nagyon jó")
- `SnowLayer.shader` + `Snow3D.cs`: 256² grid over the sky map, lifted on the GPU. Ground only (roofs keep the
  screen-space blanket; `RoofShell` test option = roof meshes redrawn, open sides, off). Closure rules: narrow
  peaks pulled down (drift against posts), top AND foot of every drop > 0.45 tapered to the surface (incl.
  diagonal neighbours), triangles spanning a drop dropped via interpolated height variance (h, h²).
  DepthOnly + DepthNormals passes are required (else buried things shine through the overlay).
- Under eaves/trees (not interior): layer runs on the surface right under the cover (highest hit ≥1 below top),
  depth = raw open-sky share (ground map .b); min 3 cm so it looks like snow, not tinted ground.
- Uneven surface (two noise octaves) + wind drifts (`WindFrom`, `Drifts`): pile-up on the windward side of
  walls, less in the lee.
- Prints: 0–31 her steps, 64–95 live body contacts (sitting twins, standing soles), your trail in a 512² world
  map (0.25 u, `_SnowTrail`, time trodden; 20 % stays; Snowfall refills). Small player (≤ `WalkOnTopBelowScale`)
  walks on top (moving BoxCollider floor), normal size treads a path; deep untrodden snow slows you
  (`DeepSnowSlowdown`, multiplicative modifier on `controller.m_SpeedMultiplier`).
- Default `Snow3D/Depth` 0.5 (user: higher lets you see under it when crouching).
- Ideas next: snow normal from its own surface (drifts shading), RealityCheck wind/temperature/snowfall link.

## Planned: real snowfall (user, 2026-12-02)
- Replace RealityCheck's converted rain particles (Precip: rain system recoloured as snow) with proper flakes
  built in the Unity Editor (bundle): flake sprites/meshes, soft-particle shader, GPU particles around the camera.
- Flakes follow the wind: lateral drift from the breeze and her gust/draw wind (RealityCheck Api: BreezeMps,
  plus her motion wind), with a per-flake wobble (sideways sway, slow tumble). Rate from Precip.MmPerHour.
- When LetItSnow is active, RealityCheck should not draw its own snow (an API flag, e.g. Api.ExternalSnowfall = true).

### Planned: crunchy snow footsteps for the player (user, 2026-12-02)
On snow (Occlusion.SnowAt depth > 0.02, not on the sled) the player's own footsteps should crunch.
Own recorded/synthesised clips only (no ripped assets); hook the player's footstep event, pitch/volume by
depth and by your size; softer on your trodden path, none on top when shrunk (SnowWalk.OnTop).

### Planned: "Let It Snow" as an entry in the game's Environment tab (user, 2026-12-02)
Level select → ENVIRON. lists LevelEnvironment components (children of WetScreenController.Instance,
collected by SetupManager.GetLevelEnvironments; each has environmentName, description, sprite,
level1/level2Description, ApplyEffect(level)/RemoveEffect(level); base SaveItem with challengeId → unlock/save).
Idea: add our own `LevelEnvironmentWinter : LevelEnvironment` child before SetupManager collects them.
Levels: Simple = Cover (thin cover), Normal = DeepWinter, Hard = DeepWinter + colder + blizzard.
Risks to check first: SaveItem/ChallengeId unlock state (must count as owned, not break saves), how the
selection is saved and synced in multiplayer (clients without the mod), only one environment active at a time.
Until then the mode is the config `Weather/Mode`.
