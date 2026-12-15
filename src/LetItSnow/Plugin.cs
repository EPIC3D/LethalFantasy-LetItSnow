using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using UnityEngine;

namespace LetItSnow
{
    /// <summary>The game's player step sounds (values = its SoundType).</summary>
    /// <summary>Cover: a thin white cover only (her own snow is far too little to build more).
    /// DeepWinter: a real winter - it starts deep, a steady light snowfall keeps it topped up.</summary>
    public enum WinterMode { Cover, DeepWinter }

    public enum SnowStepSound { GameDefault = 0, Grass = 1024, Walkway = 1025, Wood = 1026, Mud = 1027 }

    [BepInPlugin(Guid, Name, Version)]
    [BepInDependency("com.epicopy.realitycheck", BepInDependency.DependencyFlags.SoftDependency)]
    public class Plugin : BaseUnityPlugin
    {
        public const string Guid = "com.epicopy.letitsnow";
        public const string Name = "LethalFantasy LetItSnow";
        public const string Version = "0.3.0";

        internal static ManualLogSource Log;
        internal static ConfigEntry<KeyCode> ProbeKey;
        internal static ConfigEntry<float> WindVolume, FloodSpeed, FloodTestDepth, WinterSnowfall, BounceLight, RoadDepth, BlastRadius, RoofLift, ColdOffsetC, WindFrom, Drifts, WalkOnTopScale, DeepSnowSlowdown, SnowDepth, Snowfall, Coverage, MaxDistance, BlowIn, SunMelt;
        internal static ConfigEntry<SnowStepSound> SnowStep;
        internal static ConfigEntry<WinterMode> Mode;

        /// <summary>Snow cover in effect: the setting, but only while "Let It Snow" is chosen as the environment (unless that is switched off).</summary>
        internal static float Cov => SnowEnvironment.Active ? Coverage.Value : 0f;   // only in the "Let It Snow" environment: the player opts in
        internal static WinterMode ModeNow => SnowEnvironment.Active ? (SnowEnvironment.Rank >= 1 ? WinterMode.DeepWinter : WinterMode.Cover) : Mode.Value;
        internal static bool Hard => SnowEnvironment.Active && SnowEnvironment.Rank >= 2;
        internal static float ColdNow => ColdOffsetC.Value - 10f * (SnowEnvironment.Active ? Mathf.Clamp(SnowEnvironment.Rank, 0, 2) : 0);   // Simple -30, Normal -40, Hard -50 °C
        internal static float WinterSnowNow => WinterSnowfall.Value * (Hard ? 3f : 1f);
        internal static ConfigEntry<Flood.Mode> FloodMode;
        internal static ConfigEntry<bool> WindSound, RoofMattress, RoofShell, BareTrees, SledOn, HideGrass, Snow3DOn, HalfResolution, UseOcclusion, UseCharMask, DebugView;

        /// <summary>LetItSnow only works together with RealityCheck (its temperature model); without it, passive.</summary>
        internal static bool Active;
        /// <summary>RealityCheck is installed: its temperature model, her heat and sweat drive the snow.</summary>
        internal static bool HasRc;
        internal static ConfigEntry<bool> Profile;

        private void Awake()
        {
            Log = Logger;
            ProbeKey = Config.Bind("Debug", "ProbeKey", KeyCode.F9, "Writes a scene report (terrain, trees, layers, URP, post-processing) to the BepInEx log.");

            Coverage = Config.Bind("Snow", "Coverage", 0.8f, new ConfigDescription("Test: how much snow covers surfaces facing the sky (0 = none).", new AcceptableValueRange<float>(0f, 1f)));
            MaxDistance = Config.Bind("Snow", "MaxDistance", 400f, new ConfigDescription("Snow fades out beyond this distance from the camera (m).", new AcceptableValueRange<float>(50f, 5000f)));
            UseOcclusion = Config.Bind("Snow", "SkyOcclusion", true, "No snow under roofs, eaves and inside houses (raycast map around you).");
            BlowIn = Config.Bind("Snow", "BlownInDistance", 2f, new ConfigDescription("How far the wind blows snow in under roofs, eaves and trees (units); it thins out gradually.", new AcceptableValueRange<float>(0f, 8f)));
            SunMelt = Config.Bind("Snow", "SunnySideMelt", 0.35f, new ConfigDescription("Less snow on slopes facing the sun (0 = same everywhere, 1 = sunny slopes bare).", new AcceptableValueRange<float>(0f, 1f)));
            Snowfall = Config.Bind("Snow", "Snowfall", 0f, new ConfigDescription("Fresh snowfall: how fast rebuilt houses and trees get covered again (full cover per minute; 0 = they stay bare).", new AcceptableValueRange<float>(0f, 2f)));
            DebugView = Config.Bind("Debug", "SnowDebugView", false, "Colours instead of snow: red = roof blanket, blue = covered from the sky, green = inside a house.");
            Snow3DOn = Config.Bind("Snow3D", "Enabled", true, "Real snow thickness on ground and roofs (a mesh over the sky map, about 64 units around you).");
            ColdOffsetC = Config.Bind("Weather", "ColdOffsetSimple", -30f, new ConfigDescription("How much colder RealityCheck's outdoor air is in Let It Snow, Simple (°C); Normal is 10 °C and Hard 20 °C colder still.", new AcceptableValueRange<float>(-40f, 0f)));
            WindFrom = Config.Bind("Snow3D", "WindFrom", 315f, new ConfigDescription("Compass direction the snow-laden wind came from (degrees, 0 = north / +z). Drifts pile up on that side of walls.", new AcceptableValueRange<float>(0f, 360f)));
            Drifts = Config.Bind("Snow3D", "Drifts", 1f, new ConfigDescription("How strong the snow drifts against walls are (0 = flat snow).", new AcceptableValueRange<float>(0f, 2f)));
            WalkOnTopScale = Config.Bind("Snow3D", "WalkOnTopBelowScale", 0.35f, new ConfigDescription("Shrunk to this size or smaller you are light enough to walk on top of the snow (no trail, no slowdown).", new AcceptableValueRange<float>(0f, 1f)));
            DeepSnowSlowdown = Config.Bind("Snow3D", "DeepSnowSlowdown", 0.5f, new ConfigDescription("How much deep untrodden snow slows you down (0 = not at all; your own trail is never slow).", new AcceptableValueRange<float>(0f, 0.9f)));
            RoofShell = Config.Bind("Snow3D", "RoofShell", true, "Snow on roofs as a copy of the tiles lifted up (like risen dough), closed on every side.");
            BareTrees = Config.Bind("Snow", "BareTrees", true, "While snow is on, trees drop their leaves at the level start and get no snow cover.");
            HideGrass = Config.Bind("Snow", "HideGrass", true, "While snow is on, the grass and small plants are not drawn (they are under the snow).");
            RoadDepth = Config.Bind("Snow3D", "RoadDepth", 0.5f, new ConfigDescription("Snow depth on roads and paths, as a share of the full depth.", new AcceptableValueRange<float>(0f, 1f)));
            BlastRadius = Config.Bind("Snow3D", "BlastRadius", 2.5f, new ConfigDescription("Fireballs and trap explosions melt the snow within this radius (world units, 0 = off).", new AcceptableValueRange<float>(0f, 20f)));
            Profile = Config.Bind("Debug", "Profile", false, "Log every 10 s how many milliseconds per frame each part of the mod takes ([Perf] lines).");
            BounceLight = Config.Bind("Snow", "BounceLight", 0.5f, new ConfigDescription("Light the snow throws back up onto walls and people (0 = none).", new AcceptableValueRange<float>(0f, 1.5f)));
            Mode = Config.Bind("Weather", "Mode", WinterMode.Cover, "Cover = a thin white cover on every map. DeepWinter = a real winter: deep 3D snow from the start, a steady light snowfall tops it up.");
            FloodMode = Config.Bind("Flood", "Mode", Flood.Mode.On, "Water collects in the low places inside the walls: melted snow and her dripping sweat (Test = a fixed depth).");
            FloodSpeed = Config.Bind("Flood", "Speed", 1f, new ConfigDescription("How fast the water rises (1 = realistic).", new AcceptableValueRange<float>(0f, 100f)));
            FloodTestDepth = Config.Bind("Flood", "TestDepth", 1f, new ConfigDescription("Test mode: the water depth (m).", new AcceptableValueRange<float>(0f, 40f)));
            WinterSnowfall = Config.Bind("Weather", "WinterSnowfall", 1f, new ConfigDescription("DeepWinter: the steady snowfall (mm/h water) that refills trails, prints and melted patches.", new AcceptableValueRange<float>(0f, 5f)));
            WindSound = Config.Bind("Weather", "WindSound", true, "Let It Snow (every level, louder from Normal up): a steady winter wind (the game's dust devil ambience) with a strong gust now and then.");
            WindVolume = Config.Bind("Weather", "WindVolume", 1f, new ConfigDescription("Loudness of the winter wind and its gusts.", new AcceptableValueRange<float>(0f, 2f)));
            SnowStep = Config.Bind("Snow3D", "StepSound", SnowStepSound.Grass, "Which of the game's own step sounds your feet make in the snow.");
            SledOn = Config.Bind("Snow3D", "Sled", true, "On snowy missions (not the lobby) you get the raft bottle at the start (as on the stomach level); the raft it calls up is a sled, gliding fast on top of the snow without sinking in or leaving a trail.");
            RoofMattress = Config.Bind("Snow3D", "RoofMattress", true, "Snow on roofs as a soft mattress over the tiles, rounded off and closed at the edges (replaces RoofShell).");
            RoofLift = Config.Bind("Snow3D", "RoofLift", 0.3f, new ConfigDescription("How far the snow copy of the roof tiles is lifted (units).", new AcceptableValueRange<float>(0.02f, 0.6f)));
            SnowDepth = Config.Bind("Snow3D", "Depth", 0.5f, new ConfigDescription("Snow thickness (units).", new AcceptableValueRange<float>(0.01f, 1f)));
            HalfResolution = Config.Bind("Snow", "HalfResolution", false, "Work the snow out at half resolution (much faster; edges are kept sharp by a depth-aware filter).");
            UseCharMask = Config.Bind("Snow", "SkipCharacters", true, "No snow on giantesses and the player.");
            HasRc = BepInEx.Bootstrap.Chainloader.PluginInfos.ContainsKey("com.epicopy.realitycheck");
            Active = true;
            if (!HasRc) Log.LogInfo("RealityCheck not found – LetItSnow runs on its own simple weather (no her heat, sweat or body cold).");
            { ScreenSnow.Init(); new HarmonyLib.Harmony(Guid).PatchAll(typeof(Hooks)); new HarmonyLib.Harmony(Guid + ".env").PatchAll(typeof(SnowEnvironment.Hooks)); new HarmonyLib.Harmony(Guid + ".sled").PatchAll(typeof(Sled)); new HarmonyLib.Harmony(Guid + ".blast").PatchAll(typeof(Blast)); }

            var host = new GameObject("LetItSnow_Host");
            DontDestroyOnLoad(host);
            host.hideFlags = HideFlags.HideAndDontSave;
            host.AddComponent<Probe>();
            host.AddComponent<Snow3D>();
            host.AddComponent<SnowWalk>();
            host.AddComponent<Sled>();
            new GameObject("LetItSnow_Flakes").AddComponent<Flakes>().transform.SetParent(host.transform, false);
            host.AddComponent<Trees>();
            host.AddComponent<Bounce>();
            host.AddComponent<Flood>();
            Log.LogInfo($"{Name} {Version} loaded – press {ProbeKey.Value} in a level for the probe report.");
        }
    }
}
