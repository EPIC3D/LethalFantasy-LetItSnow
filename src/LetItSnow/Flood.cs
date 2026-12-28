using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace LetItSnow
{
    /// <summary>
    /// Water that collects inside the walls of the map: melted snow (when the cover thaws, its water runs into
    /// the low places) and her dripping sweat (from RealityCheck). The level rises in game-clock time, fills the
    /// deepest pits first, soaks into the ground up to ~0.3 m and spills over the walls. The surface is a copy
    /// of the stomach level's acid surface (kept from the lobby) recoloured to clear water; under it the game's
    /// underwater look with a clear tint. Wading slows you, deeper water floats you; the sled floats on it as a raft.
    /// (Moved here from RealityCheck's shelved SweatPool.)
    /// </summary>
    internal class Flood : MonoBehaviour
    {
        internal enum Mode { Off, On, Test }

        /// <summary>World height of the water surface, or -1e6 when there is none.</summary>
        internal static float LevelY = -1e6f;
        /// <summary>Metres of water above the lowest ground.</summary>
        internal static double DepthM;
        internal static double Covered;
        /// <summary>0 = open water, 1 = frozen solid (you walk on it, the sled glides on it).</summary>
        internal static float Ice;
        internal static bool Frozen;
        private GameObject iceFloor;
        private bool iceLook, stillPool;
        private float lastIceY = -1e6f;
        private static int iceMask;
        private static int IceMask => iceMask != 0 ? iceMask : (iceMask = ~LayerMask.GetMask("Player", "Giantess", "Item", "Ignore Raycast"));

        private static readonly Color Tint = new Color(0.62f, 0.78f, 0.82f, 1f);
        private GameObject pool;
        private Transform surface;
        private MeshRenderer[] renderers;
        private UnderwaterDistortionRendererFeature feature;
        private int scene = -1;
        private bool failed, under, logged;
        private double depth, soaked, snowWater = -1;
        private float baseY = float.NaN, soleY = float.NaN, lastClock = -1;

        private void Update()
        { long __pt = Perf.Now(); try {
            try { Tick(); }
            catch (Exception e)
            {
                if (!failed) Plugin.Log.LogWarning("[Flood] " + e);
                failed = true;
            }
        } finally { Perf.Add("Flood", __pt); } }

        private Giantess[] gts;
        private readonly List<(Giantess g, double drip, double h, double sole)> gsBuf = new List<(Giantess g, double drip, double h, double sole)>();
        private float gtsAt = -100f;

        private void Tick()
        {
            int sc = UnityEngine.SceneManagement.SceneManager.GetActiveScene().handle;
            if (sc != scene) Reset(sc);
            Stash();
            var mode = Plugin.FloodMode.Value;
            var me = PlayerDriver.LocalPlayer;
            bool lobby = SetupManager.Instance != null && SetupManager.Instance.isLobby;
            List<(Giantess g, double drip, double h, double sole)> gs = null;
            double mpu = 1;   // the world is in real metres
            if (Plugin.HasRc) try { gs = Rc.Sweat(); mpu = Rc.Mpu(); } catch { gs = null; }
            else
            {
                // without RealityCheck: meltwater only (no sweat); the giantesses still mark the floor of the map
                if (Time.unscaledTime - gtsAt > 5f) { gtsAt = Time.unscaledTime; gts = FindObjectsOfType<Giantess>(); }
                gs = gsBuf; gs.Clear();
                if (gts != null) foreach (var g in gts) if (g != null) gs.Add((g, 0, 0, 0));
            }
            if (mode == Mode.Off || !SnowEnvironment.Active || lobby || gs == null || gs.Count == 0 || me == null || failed || mpu <= 0.01) { Hide(); return; }
            if (float.IsNaN(soleY)) soleY = gs.Min(x => x.g.transform.position.y);
            if (float.IsNaN(baseY)) baseY = LowestGround(soleY);

            // game clock: 1.33 game minutes per real second
            float clock = TimeOfDay.Instance != null ? TimeOfDay.Instance.time : Time.time * 1.3333f;
            double gameSeconds = lastClock < 0 ? 0 : Math.Max(0, clock - lastClock) * 60;
            lastClock = clock;
            double mapArea = MapAreaM2(mpu);

            // The snow on the map as water (m over the whole map): the thin cover ~5 mm, the 3D layer at a
            // density of 0.3. What melted since the last frame runs into the low places.
            double nowWater = Plugin.Cov * Weather.Left * (0.005 + Plugin.SnowDepth.Value * Weather.Depth3 * mpu * 0.3);
            // only a real thaw makes water (not her growing - the metres per unit change - or the snow being switched off)
            double melt = snowWater < 0 || Weather.OutdoorC <= 0f || Plugin.Cov <= 0 ? 0 : Math.Max(0, snowWater - nowWater);
            snowWater = nowWater;

            if (mode == Mode.Test) depth = Plugin.FloodTestDepth.Value;
            else
            {
                double volume = melt * mapArea * Plugin.FloodSpeed.Value;
                bool freezing = Weather.OutdoorC < 0f;   // below 0 °C what comes freezes where it lands (snow, ice): the water does not rise
                foreach (var (g, drip, h, _) in gs)
                {
                    if (drip <= 0 || freezing) continue;
                    double dripArea = Math.PI * Math.Pow(0.15 * h, 2);
                    double inside = Math.Min(1, mapArea / Math.Max(1, dripArea));
                    volume += drip / 1000 * inside * gameSeconds * Plugin.FloodSpeed.Value;
                }
                if (volume > 0) depth += volume / FloodedArea(baseY + (float)(depth / mpu), mapArea);
                // the ground soaks up ~0.3 m, the walls hold it until it reaches their top (~15 m above her soles)
                double soak = Math.Min(0.02 * gameSeconds / 3600, Math.Max(0, 0.3 - soaked));
                soaked += soak;
                depth -= Math.Min(depth, soak);
                double over = depth - ((soleY - baseY) * mpu + 15);
                if (over > 0) depth -= over * (1 - Math.Exp(-gameSeconds / 1000));
                depth = Math.Max(0, Math.Min(depth, 40));
            }
            DepthM = depth;
            if (depth < 0.01) { Hide(); return; }
            if (pool == null && !Create()) return;

            // her feet push it up, but never more than the water there is (a foot bigger than the map just
            // stands in it), and never above the walls (it spills over)
            double wall = (soleY - baseY) * mpu + 15;
            double total = Math.Min(wall, depth);
            float y = baseY + (float)(total / mpu);
            LevelY = y;
            Vector3 head = PlayerDriver.GetHeadPosition();
            Vector3 at = new Vector3(Mathf.Round(head.x / 0.2f) * 0.2f, y, Mathf.Round(head.z / 0.2f) * 0.2f);
            if (!pool.activeSelf) pool.SetActive(true);
            surface.position = at;
            if (at != lastAt)   // only when the surface moved (it snaps to 0.2 units)
            {
                lastAt = at;
                foreach (var r in renderers) if (r != null) r.sharedMaterial.SetVector("_BoundaryCenter", new Vector4(at.x, at.z, 0, 0));
            }

            // Below 0 °C it freezes over (in ~10 game minutes at -10 °C), above it thaws again.
            float airC = Weather.OutdoorC;
            // Lake ice (Stefan's rule, ~2.7 cm per sqrt(freezing degree-day)): walkable ~5 cm after ~3.4 degC-days,
            // i.e. about 8 game hours at -10 degC; it thaws at about half that pace above 0 degC.
            Ice = Mathf.Clamp01(Ice + (float)(gameSeconds / 86400.0) * (airC < 0 ? -airC / 3.4f : -airC / 6.8f));
            bool frozen = Ice >= 1f || (iceLook && Ice > 0.2f);
            Frozen = frozen;
            Shader.SetGlobalFloat("_FloodY", y);
            Shader.SetGlobalFloat("_FloodIce", frozen ? 1f : 0f);
            IceLook(frozen);
            if (frozen != stillPool) { stillPool = frozen; foreach (var b in pool.GetComponentsInChildren<Behaviour>(true)) b.enabled = !frozen; }   // ice does not ripple
            IceFloor(frozen, y, me);

            float feet = me.transform.position.y, eye = PlayerDriver.GetCameraPosition().y;
            Covered = frozen ? 0 : Mathf.Clamp01((y - feet) / Math.Max(0.05f, eye - feet));
            if (frozen && eye < y)
            {
                // Under the ice: it is still water - swim up; the thin ice gives way when you reach it
                // (glass-like crack) and you climb out on top, where it holds you again.
                Underwater(true);
                Swim(me, y, eye, mpu);
                if (eye > y - 0.08f)
                {
                    var pos = me.transform.position;
                    me.transform.position = new Vector3(pos.x, y + 0.05f, pos.z);
                    var v = me.controller.m_Velocity; v.y = 0; me.controller.m_Velocity = v;
                    try { me.controller.m_AudioSource.PlayAudioOneshot(SoundType.BuildingGlass, 0.7f, 1.4f); } catch { }
                    lastIceY = y;
                }
            }
            else if (frozen) { Slow(me, false); Underwater(false); }
            else { Swim(me, y, eye, mpu); Underwater(eye < y); }
            foreach (var r in renderers) if (r != null) r.enabled = eye >= y || frozen;   // ice is seen from below too
        }

        // The acid surface only exists in the lobby: a hidden copy is kept from there for every level.
        private static GameObject stash;
        private static int[] surfacePath;

        private static void Stash()
        {
            if (stash != null) return;
            var env = LevelEnvironmentStomach.Instance;
            if (env == null || env.acidParent == null) return;
            bool was = env.acidParent.activeSelf;
            if (was) env.acidParent.SetActive(false);   // copy inactive: the copy's scripts must not wake up yet
            stash = Instantiate(env.acidParent);
            if (was) env.acidParent.SetActive(true);
            stash.name = "LetItSnow_FloodTemplate";
            DontDestroyOnLoad(stash);
            foreach (var t in stash.GetComponentsInChildren<AcidPlayerTrigger>(true)) DestroyImmediate(t);   // no acid damage
            foreach (var p in stash.GetComponentsInChildren<ParticleSystem>(true)) p.gameObject.SetActive(false);   // no acid bubbles
                        var path = new System.Collections.Generic.List<int>();
            for (var t = env.acidTransform; t != null && t != env.acidParent.transform; t = t.parent) path.Insert(0, t.GetSiblingIndex());
            surfacePath = env.acidTransform != null && env.acidTransform.IsChildOf(env.acidParent.transform) ? path.ToArray() : new int[0];
            Plugin.Log.LogInfo("[Flood] template kept from the lobby");
        }

        private Vector3 lastAt = new Vector3(float.NaN, 0, 0);

        private bool Create()
        {
            if (stash == null)
            {
                if (!logged) Plugin.Log.LogInfo("[Flood] no template yet – visit the lobby once");
                logged = true;
                return false;
            }
            pool = Instantiate(stash);
            pool.name = "LetItSnow_Flood";
            surface = pool.transform;
            foreach (int i in surfacePath) surface = surface.GetChild(i);
            renderers = pool.GetComponentsInChildren<MeshRenderer>(true);
            foreach (var r in renderers) Recolour(r);
            // what the copy carries, to see what costs frames (logged once per copy)
            var sb = new System.Text.StringBuilder("[Flood] parts:");
            foreach (var c in pool.GetComponentsInChildren<Component>(true)) if (!(c is Transform)) sb.Append(' ').Append(c.GetType().Name);
            foreach (var mf in pool.GetComponentsInChildren<MeshFilter>(true)) if (mf.sharedMesh != null) sb.Append($" | mesh {mf.sharedMesh.name} {mf.sharedMesh.vertexCount}v");
            Plugin.Log.LogInfo(sb.ToString());
            foreach (var r in renderers) { r.sharedMaterial = r.material; r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; r.receiveShadows = false; }
            feature = Resources.FindObjectsOfTypeAll<UnderwaterDistortionRendererFeature>().FirstOrDefault();
            Plugin.Log.LogInfo($"[Flood] ready: {renderers.Length} surface renderers, surface '{surface.name}', underwater feature {(feature != null ? "found" : "missing")}");
            return true;
        }

        /// <summary>Clear water instead of acid green: every colour property gets the water tint (alpha kept).
        /// All properties are logged once so a texture-based tint can be found too.</summary>
        private static void Recolour(MeshRenderer r)
        {
            foreach (var m in r.materials)
            {
                var sh = m.shader;
                var info = new System.Text.StringBuilder($"[Flood] material '{m.name}' shader '{sh.name}':");
                for (int i = 0; i < sh.GetPropertyCount(); i++)
                {
                    string n = sh.GetPropertyName(i);
                    var type = sh.GetPropertyType(i);
                    info.Append($" {n}({type})");
                    if (type == UnityEngine.Rendering.ShaderPropertyType.Color)
                    {
                        Color c = m.GetColor(n);
                        Color w = n == "_TopColor" ? new Color(0.22f, 0.40f, 0.46f) : n == "_MidColor" ? new Color(0.12f, 0.27f, 0.34f)
                                : n == "_DeepColor" ? new Color(0.05f, 0.12f, 0.18f) : n == "_ContactColor" ? new Color(0.45f, 0.58f, 0.62f) : Tint;
                        w.a = c.a;
                        m.SetColor(n, w);
                    }
                }
                Plugin.Log.LogInfo(info.ToString());
            }
        }

        private static Transform Counterpart(Transform root, Transform target, Transform copy)
        {
            if (target == null) return null;
            var path = new System.Collections.Generic.List<int>();
            for (var t = target; t != root; t = t.parent)
            {
                if (t == null) return null;   // not under the acid parent
                path.Insert(0, t.GetSiblingIndex());
            }
            var c = copy;
            foreach (int i in path) c = c.GetChild(i);
            return c;
        }

        private void Underwater(bool now)
        {
            if (now == under) return;
            under = now;
            var post = PostProcessorGlobal.Instance;
            if (now)
            {
                if (post != null) post.UpdateBaseColorFilter(Tint);
                if (feature != null) feature.SetActive(true);
            }
            else
            {
                if (post != null) post.UpdateTargetColorFilter(Color.white, 0.25f);
                if (feature != null) feature.SetActive(false);
            }
        }

        // --- Swimming: wading slows you, deeper water lifts you until your head is out --------------------
        private sealed class Drag : IStatValueModifyMultiply
        {
            public float value = 0.65f;
            public float GetStatValueMultiply() => value;
        }
        private static readonly Drag drag = new Drag();
        private static PlayerDriver slowed;

        private static void Slow(PlayerDriver me, bool on)
        {
            if (on && slowed == null && me != null) { me.controller.m_SpeedMultiplier.AddMultiplicativeStackingModifier(drag); slowed = me; }
            else if (!on && slowed != null) { try { slowed.controller.m_SpeedMultiplier.RemoveMultiplicativeStackingModifier(drag); } catch { } slowed = null; }
        }

        private static void Swim(PlayerDriver me, float surfaceY, float eye, double mpu)
        {
            Slow(me, Covered > 0.3);
            if (Covered < 0.6 || me.controller == null) return;
            // Float: the body is lifted until the eyes are ~15 cm above the water, gently (no bobbing).
            float target = surfaceY + (float)(0.15 / mpu);
            var v = me.controller.m_Velocity;
            float up = Mathf.Clamp((target - eye) * 3f, -1f, 2.5f);
            if (up > v.y) { v.y = up; me.controller.m_Velocity = v; }
        }

        private static readonly System.Collections.Generic.List<float> ground = new System.Collections.Generic.List<float>();

        /// <summary>Ground under water at this level (m²): share of the sampled points below it, at least 0.5% of the map.</summary>
        private static double FloodedArea(float level, double mapArea)
        {
            if (ground.Count == 0) return mapArea;
            int wet = 0;
            foreach (float h in ground) if (h < level) wet++;
            return mapArea * Math.Max(0.005, (double)wet / ground.Count);
        }

        /// <summary>The lowest ground of the map (pits, digs): a grid of rays down over the terrain.</summary>
        private static float LowestGround(float fallback)
        {
            var t = Terrain.activeTerrain;
            if (t == null || t.terrainData == null) return fallback;
            Vector3 o = t.transform.position, size = t.terrainData.size;
            float low = float.MaxValue;
            ground.Clear();
            const int n = 48;
            for (int i = 1; i < n; i++)
                for (int j = 1; j < n; j++)
                {
                    var from = new Vector3(o.x + size.x * i / n, o.y + size.y + 50, o.z + size.z * j / n);
                    // The lowest hit is the ground itself (under roofs and trees too): houses don't count.
                    float best = float.MaxValue;
                    foreach (var hit in Physics.RaycastAll(from, Vector3.down, size.y + 200, ~0, QueryTriggerInteraction.Ignore))
                        if (hit.collider.GetComponentInParent<Giantess>() == null) best = Math.Min(best, hit.point.y);
                    if (best == float.MaxValue) continue;
                    low = Math.Min(low, best);
                    ground.Add(best);
                }
            return low == float.MaxValue ? fallback : Math.Min(low, fallback);
        }

        /// <summary>Her feet standing in the water push it up (sole area x wet depth, up to her ankles).</summary>
        private static double Displaced(List<(Giantess g, double drip, double h, double sole)> gs, float level, double mpu)
        {
            double volume = 0;
            foreach (var (g, _, h, sole) in gs)
            {
                var ik = g.giantessIK;
                if (ik == null) continue;
                foreach (var foot in new[] { ik.leftFootIK, ik.rightFootIK })
                {
                    if (foot == null || !foot.grounded) continue;
                    double wet = Math.Max(0, Math.Min((level - foot.lastGroundedPosition.y) * mpu, 0.04 * h));
                    volume += sole * wet;
                }
            }
            return volume <= 0 ? 0 : volume / FloodedArea(level, MapAreaM2(mpu));
        }

        private static double MapAreaM2(double mpu)
        {
            var t = Terrain.activeTerrain;
            if (t != null && t.terrainData != null)
                return Math.Max(1e4, t.terrainData.size.x * t.terrainData.size.z * mpu * mpu);
            return 3e5;
        }

        /// <summary>Frozen: the water turns to pale, opaque ice (colours swapped, restored when it thaws).</summary>
        private void IceLook(bool on)
        {
            if (on == iceLook || renderers == null) return;
            iceLook = on;
            foreach (var r in renderers)
                if (r != null) foreach (var m in r.materials)
                    foreach (var n in new[] { "_TopColor", "_MidColor", "_DeepColor", "_ContactColor", "_BaseColor", "_Color" })
                        if (m.HasProperty(n))
                        {
                            Color c = m.GetColor(n);
                            Color w = on ? new Color(0.80f, 0.90f, 0.95f, 1f) : n == "_TopColor" ? new Color(0.22f, 0.40f, 0.46f) : n == "_MidColor" ? new Color(0.12f, 0.27f, 0.34f)
                                    : n == "_DeepColor" ? new Color(0.05f, 0.12f, 0.18f) : n == "_ContactColor" ? new Color(0.45f, 0.58f, 0.62f) : Tint;
                            w.a = c.a;
                            m.SetColor(n, w);
                        }
        }

        /// <summary>Frozen: a solid floor at the ice surface follows you, so you (and the sled) stay on top.</summary>
        private void IceFloor(bool on, float y, PlayerDriver me)
        {
            // only solid under you: your feet at the ice or just above it (never a lid over your head that pushes
            // you down), and only where the ice lies above the ground
            Vector3 p = me.transform.position;
            if (!on) { lastIceY = y; if (iceFloor != null) iceFloor.SetActive(false); return; }   // open water: no rays
            bool ground = false;   // real ground above the ice here (the player's own colliders do not count)
            foreach (var gh in Physics.RaycastAll(new Vector3(p.x, y + 2f, p.z), Vector3.down, 2f, IceMask, QueryTriggerInteraction.Ignore))
                if (gh.collider.gameObject != iceFloor && gh.point.y > y && gh.collider.GetComponentInParent<PlayerDriver>() == null) { ground = true; break; }
            if (p.y < y - 0.15f || ground || Mathf.Abs(y - lastIceY) > 0.5f) { lastIceY = y; if (iceFloor != null) iceFloor.SetActive(false); return; }
            lastIceY = y;
            if (iceFloor == null)
            {
                iceFloor = new GameObject("LetItSnow_Ice") { hideFlags = HideFlags.HideAndDontSave };
                iceFloor.AddComponent<BoxCollider>().size = new Vector3(60f, 0.2f, 60f);
            }
            iceFloor.SetActive(true);
            iceFloor.transform.position = new Vector3(p.x, y - 0.1f, p.z);   // its top face is the ice
        }

        private void Hide()
        {
            if (iceFloor != null) iceFloor.SetActive(false);
            Covered = 0; DepthM = 0; LevelY = -1e6f; Frozen = false;
            Shader.SetGlobalFloat("_FloodY", -1e6f);
            Slow(PlayerDriver.LocalPlayer, false);
            Underwater(false);
            if (pool != null && pool.activeSelf) pool.SetActive(false);
        }

        private void Reset(int sc)
        {
            Hide();
            if (pool != null) Destroy(pool);
            pool = null; surface = null; renderers = null;
            iceLook = false; stillPool = false; Ice = 0; scene = sc; depth = 0; soaked = 0; snowWater = -1; DepthM = 0; baseY = float.NaN; soleY = float.NaN; lastClock = -1; logged = false; failed = false;
        }

        /// <summary>The only place that touches RealityCheck's types.</summary>
        private static class Rc
        {
            private static readonly List<(Giantess g, double drip, double h, double sole)> buf = new List<(Giantess g, double drip, double h, double sole)>();
            internal static List<(Giantess g, double drip, double h, double sole)> Sweat()
            {
                var l = buf; l.Clear();
                foreach (var (g, d, h, s) in RealityCheck.Api.Sweat) l.Add((g, d, h, s));
                return l;
            }

            internal static double Mpu() => RealityCheck.Api.MetresPerUnit;
        }
    }
}
