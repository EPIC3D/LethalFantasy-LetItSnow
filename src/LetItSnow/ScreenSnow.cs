using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace LetItSnow
{
    /// <summary>
    /// Step 1 snow: a full-screen pass after the opaque objects whitens every surface that faces the
    /// sky (shader in letitsnow.bundle). Injected per camera, no change to the game's renderer data.
    /// </summary>
    internal static class ScreenSnow
    {
        private static Material mat, halfMat, maskMat, wallMat;
        private static readonly int SnowHalf = Shader.PropertyToID("_SnowHalf"), SnowHalfSize = Shader.PropertyToID("_SnowHalfSize");
        private static readonly List<Renderer> chars = new List<Renderer>();
        private static float charsAt = -10;
        private static bool charsLogged;
        private static int physLogged = -1;
        private static readonly int CharMask = Shader.PropertyToID("_SnowCharMask");
        private static SnowPass pass;
        private static bool failed;

        private static readonly int Coverage = Shader.PropertyToID("_Coverage"), SnowColor = Shader.PropertyToID("_SnowColor"),
            UpStart = Shader.PropertyToID("_UpStart"), UpEnd = Shader.PropertyToID("_UpEnd"), MaxDist = Shader.PropertyToID("_MaxDistance");

        /// <summary>Hooks the camera; the bundle itself is loaded on the first game frame
        /// (loading it during the BepInEx chainloader is rejected by the runtime).</summary>
        internal static void Init()
        {
            RenderPipelineManager.beginCameraRendering += OnCamera;
            UnityEngine.SceneManagement.SceneManager.activeSceneChanged += (a, b) => SceneChanged();
        }

        private static bool loadTried;

        private static void Load()
        {
            loadTried = true;
            string path = Path.Combine(Path.GetDirectoryName(typeof(Plugin).Assembly.Location), "letitsnow.bundle");
            var bundle = File.Exists(path) ? AssetBundle.LoadFromFile(path) : null;
            var shader = bundle ? bundle.LoadAsset<Shader>("Assets/Shaders/ScreenSnow.shader") : null;
            if (shader == null || !shader.isSupported)
            {
                failed = true;
                Plugin.Log.LogError($"[Snow] shader not loaded from {path} (supported: {shader?.isSupported})");
                return;
            }
            Snow3D.Setup(bundle.LoadAsset<Shader>("Assets/Shaders/SnowLayer.shader"), bundle.LoadAsset<Shader>("Assets/Shaders/SnowShell.shader"), bundle.LoadAsset<Shader>("Assets/Shaders/HeightWrite.shader"));
            var maskShader = bundle.LoadAsset<Shader>("Assets/Shaders/SnowMask.shader");
            if (maskShader != null && maskShader.isSupported)
            {
                maskMat = new Material(maskShader) { hideFlags = HideFlags.HideAndDontSave };
                maskMat.SetFloat("_MaskValue", 1f);
                wallMat = new Material(maskShader) { hideFlags = HideFlags.HideAndDontSave };
                wallMat.SetFloat("_MaskValue", 1f);   // walls: no snow at all (user: it flickered and looked wrong)
            }
            else Plugin.Log.LogWarning("[Snow] mask shader missing – snow will also land on characters");
            mat = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            halfMat = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            halfMat.SetFloat("_SrcB", (float)BlendMode.One);
            halfMat.SetFloat("_DstB", (float)BlendMode.Zero);
            pass = new SnowPass { renderPassEvent = RenderPassEvent.AfterRenderingTransparents };
            Plugin.Log.LogInfo("[Snow] screen snow ready");
        }

        private static bool offTicked;

        private static void OnCamera(ScriptableRenderContext ctx, Camera cam)
        {
            if (!loadTried) Load();
            if (failed || !Plugin.Active || cam.cameraType != CameraType.Game || cam != Camera.main) return;
            // Snow environment not chosen: one last tick clears the cold offset, then the weather rests (no
            // per-frame RealityCheck reads, wind or sun searches while the mod is not in use).
            if (Plugin.Cov <= 0f) { if (offTicked) { if (Wind.Audible) Wind.Tick(); return; } offTicked = true; }   // the wind still fades out
            else offTicked = false;
            Weather.Tick();   // keeps the thaw / snowfall going even while nothing lies (and clears the cold offset when off)
            float cov = Plugin.Cov * Weather.Left;
            if (cov <= 0.001f) return;   // no snow: nothing is computed or drawn
            // inside the shrink house: no snow there - map, prints and the screen pass all rest
            var me = PlayerDriver.LocalPlayer;
            bool shrunk = me != null && me.shrunk;
            if (shrunk) { wasShrunk = true; return; }
            if (wasShrunk) { wasShrunk = false; Occlusion.Resume(); }
            var data = cam.GetUniversalAdditionalCameraData();
            if (data == null || data.scriptableRenderer == null) return;
            mat.SetFloat(Coverage, cov * Occlusion.Warmup);
            mat.SetColor(SnowColor, new Color(0.95f, 0.97f, 1f, 1f));
            mat.SetFloat(UpStart, 0.2f);
            mat.SetFloat(UpEnd, 0.45f);
            mat.SetFloat(MaxDist, Plugin.MaxDistance.Value);
            mat.SetFloat("_BlowIn", Plugin.BlowIn.Value);
            mat.SetFloat("_SunMelt", Plugin.SunMelt.Value);
            mat.SetFloat("_Solid", Weather.Has3D ? 1.6f : 1f);
            mat.SetFloat("_Snowfall", Weather.RefillPerMin / 60f);
            mat.SetFloat("_DebugView", Plugin.DebugView.Value ? 1 : 0);
            halfMat.CopyPropertiesFromMaterial(mat);
            halfMat.SetFloat("_SrcB", (float)BlendMode.One);
            halfMat.SetFloat("_DstB", (float)BlendMode.Zero);
            Occlusion.Tick(cam.transform.position);
            Prints.Upload();
            Leylines.Upload();
            Lamps.Upload(cam.transform.position);
            if (Time.unscaledTime - charsAt > (chars.Count == 0 ? 0.5f : 10f)) RefreshChars();
            if (Time.unscaledTime - physAt > (physScans < 2 ? 8f : 180f)) { physScans++; RefreshPhysics(); }   // twice while loading, then rarely (debris comes by hook)
            data.scriptableRenderer.EnqueuePass(pass);
        }

        private static float physAt = -100;
        private static int physScans;

        /// <summary>
        /// Loose things that can fly about (non-kinematic rigidbodies, not characters or trees): no snow on them.
        /// Kinematic bodies are fixed parts (house pieces): they keep their snow and are not drawn into the mask.
        /// </summary>
        private static void RefreshPhysics()
        {
            physAt = Time.unscaledTime;
            phys.RemoveAll(r => r == null);
            foreach (var rb in Object.FindObjectsOfType<Rigidbody>())
            {
                if (rb.isKinematic || !physSeen.Add(rb.GetInstanceID())) continue;
                if (rb.GetComponentInParent<Giantess>() != null || rb.GetComponentInParent<PlayerDriver>() != null || IsTree(rb.transform)) continue;
                foreach (var r in rb.GetComponentsInChildren<MeshRenderer>(true)) phys.Add(r);
            }
            // traps (the turning statues) and other moving machinery: snow on them looks wrong
            void AddAll(Component c) => Exclude(c);
            foreach (var t in Object.FindObjectsOfType<TrapEnemy>(true)) AddAll(t);
            foreach (var t in Object.FindObjectsOfType<TrapExplosiveEnemy>(true)) AddAll(t);
            foreach (var t in Object.FindObjectsOfType<TurretEnemy>(true)) AddAll(t);   // the turning sentry statues
            foreach (var t in Object.FindObjectsOfType<KinematicRotationPhysicsBody>(true)) AddAll(t);
            foreach (var t in Object.FindObjectsOfType<TerrainVehicleMotor>(true)) AddAll(t);   // rafts and the sled
            // red and blue crystals: the snow melts off and around them so they can be found
            foreach (var t in Object.FindObjectsOfType<CraftingCrystal>()) { AddAll(t); Prints.Stamp(t.transform.position, 0.8f, true); }
            foreach (var t in Object.FindObjectsOfType<DirtCrystal>()) { AddAll(t); Prints.Stamp(t.transform.position, 0.8f, true); }
        }

        /// <summary>No snow on this object (and its children): traps, the sled.</summary>
        internal static void Exclude(Component c)
        {
            if (!physSeen.Add(c.GetInstanceID())) return;
            foreach (var r in c.GetComponentsInChildren<Renderer>(true))
                if (!(r is ParticleSystemRenderer)) phys.Add(r);
        }

        /// <summary>New level: forget the old one's objects.</summary>
        internal static void SceneChanged()
        {
            Weather.Left = 1f; Weather.Depth3 = Weather.StartDepth;
            phys.Clear(); physSeen.Clear(); debris.Clear(); debrisSeen.Clear(); chars.Clear();
            charsAt = physAt = -100; physScans = 0; subCount.Clear(); Hooks.ClearCache(); Puffs.Reset(); Weather.ResetSpots();
            Occlusion.Reset();
            Prints.Reset();
            Leylines.Reset();
            Lamps.Reset();
            Wind.Reset();
            Snow3D.ResetRoofs();
        }

        /// <summary>Giantesses and the player: their renderers go into the mask so no snow lands on them.</summary>
        private static void RefreshChars()
        {
            charsAt = Time.unscaledTime;
            chars.Clear();
            void Add(Component root)
            {
                foreach (var r in root.GetComponentsInChildren<SkinnedMeshRenderer>(true)) chars.Add(r);
            }
            foreach (var g in Object.FindObjectsOfType<Giantess>(true)) Add(g);
            foreach (var p in Object.FindObjectsOfType<PlayerDriver>()) Add(p);
            if (phys.Count != physLogged) { physLogged = phys.Count; Plugin.Log.LogInfo($"[Snow] mask: {chars.Count} character, {debris.Count} rubble, {phys.Count} physics renderers"); }
            if (!charsLogged && chars.Count > 0)
            {
                charsLogged = true;
                Plugin.Log.LogInfo("[Snow] character mask: " + string.Join(", ", chars.ConvertAll(r => r.name + " (" + r.bounds.size.magnitude.ToString("F0") + ")")));
            }
        }

        // rubble of collapsed buildings and trees (pooled pieces, shown by CacheRendererParent.Setup): no snow
        private static readonly HashSet<CacheRendererParent> debrisSeen = new HashSet<CacheRendererParent>();
        private static readonly List<Renderer> debris = new List<Renderer>();
        private static readonly HashSet<int> physSeen = new HashSet<int>();
        private static readonly List<Renderer> phys = new List<Renderer>();
        private static readonly List<(Renderer r, int subs)> near = new List<(Renderer, int)>();
        private static float nearAt = -100f;
        private static bool wasShrunk;
        private static readonly Dictionary<int, int> subCount = new Dictionary<int, int>();

        private static void Near(List<Renderer> list, Vector3 camPos, bool always)
        {
            list.RemoveAll(r => r == null);   // destroyed pieces leave
            for (int i = 0; i < list.Count; i++)
            {
                var r = list[i];
                if (r == null || !r.enabled || (!always && r.bounds.SqrDistance(camPos) >= 150f * 150f)) continue;   // giantesses: at any distance
                int id = r.GetInstanceID();
                if (!subCount.TryGetValue(id, out int subs)) subCount[id] = subs = r.sharedMaterials.Length;   // once per renderer: no array every half second
                near.Add((r, subs));
            }
        }

        /// <summary>Trees have physics too but keep their snow: "Tree" in a parent's name, or a Leaves part.</summary>
        internal static bool IsTree(Transform t)
        {
            for (var p = t; p != null; p = p.parent)
                if (p.name.IndexOf("Tree", System.StringComparison.OrdinalIgnoreCase) >= 0 || p.Find("Leaves") != null) return true;
            return false;
        }

        internal static void AddDebris(CacheRendererParent d)
        {
            if (!debrisSeen.Add(d)) return;   // pooled: the same pieces come back, list them once
            foreach (var r in d.GetComponentsInChildren<Renderer>(true)) debris.Add(r);   // bricks and tiles can be mesh particles
        }

        private class SnowPass : ScriptableRenderPass
        {
            private static readonly System.Collections.Generic.List<ShaderTagId> Tags = new System.Collections.Generic.List<ShaderTagId>
                { new ShaderTagId("UniversalForward"), new ShaderTagId("UniversalForwardOnly"), new ShaderTagId("SRPDefaultUnlit") };
            private static readonly LayerMask ItemMask = LayerMask.GetMask("Item"), WallMask = LayerMask.GetMask("Walls");

            public SnowPass() { ConfigureInput(ScriptableRenderPassInput.Depth); }

            public override void Execute(ScriptableRenderContext context, ref RenderingData renderingData)
            { long __pt = Perf.Now(); try {
                var cmd = CommandBufferPool.Get("LetItSnow");
                var renderer = renderingData.cameraData.renderer;
                var desc = renderingData.cameraData.cameraTargetDescriptor;
                desc.depthBufferBits = 0;
                desc.colorFormat = RenderTextureFormat.R8;
                cmd.GetTemporaryRT(CharMask, desc, FilterMode.Point);
                cmd.SetRenderTarget(new RenderTargetIdentifier(CharMask), renderer.cameraDepthTargetHandle);
                cmd.ClearRenderTarget(false, true, Color.clear);
                if (maskMat != null && Plugin.UseCharMask.Value)
                {
                    // the full lists hold thousands of renderers: twice a second keep only those near the camera
                    // (with their sub-mesh count, so no material array is made per frame)
                    var camPos = renderingData.cameraData.camera.transform.position;
                    if (Time.unscaledTime - nearAt > 0.5f)
                    {
                        nearAt = Time.unscaledTime; near.Clear();
                        Near(chars, camPos, true); Near(debris, camPos, false); Near(phys, camPos, false);
                    }
                    foreach (var (r, subs) in near)
                    {
                        if (r == null || !r.enabled || !r.isVisible) continue;   // isVisible: on screen last frame
                        for (int i = 0; i < subs; i++) cmd.DrawRenderer(r, maskMat, i, 0);
                    }
                }
                // walls (0.5: no roof blanket on them) and dynamic items (1: food, potions …, opaque parts only)
                if (maskMat != null)
                {
                    context.ExecuteCommandBuffer(cmd);
                    cmd.Clear();
                    var draw = CreateDrawingSettings(Tags, ref renderingData, SortingCriteria.CommonOpaque);
                    draw.overrideMaterial = wallMat;
                    var filter = new FilteringSettings(RenderQueueRange.opaque, WallMask);
                    context.DrawRenderers(renderingData.cullResults, ref draw, ref filter);
                    if (Plugin.UseCharMask.Value)
                    {
                        draw.overrideMaterial = maskMat;
                        filter = new FilteringSettings(RenderQueueRange.opaque, ItemMask);
                        context.DrawRenderers(renderingData.cullResults, ref draw, ref filter);
                    }
                }
                cmd.SetRenderTarget(renderer.cameraColorTargetHandle, renderer.cameraDepthTargetHandle);
                if (Plugin.HalfResolution.Value)
                {
                    // snow worked out for every second pixel, then blown up with an edge-aware filter
                    int w = Mathf.Max(1, desc.width / 2), h = Mathf.Max(1, desc.height / 2);
                    cmd.GetTemporaryRT(SnowHalf, w, h, 0, FilterMode.Point, RenderTextureFormat.ARGBHalf);
                    cmd.SetGlobalVector(SnowHalfSize, new Vector4(w, h, 1f / w, 1f / h));
                    cmd.SetRenderTarget(new RenderTargetIdentifier(SnowHalf));
                    cmd.ClearRenderTarget(false, true, Color.clear);
                    cmd.DrawProcedural(Matrix4x4.identity, halfMat, 0, MeshTopology.Triangles, 3);
                    cmd.SetRenderTarget(renderer.cameraColorTargetHandle, renderer.cameraDepthTargetHandle);
                    cmd.DrawProcedural(Matrix4x4.identity, mat, 1, MeshTopology.Triangles, 3);
                    cmd.ReleaseTemporaryRT(SnowHalf);
                }
                else cmd.DrawProcedural(Matrix4x4.identity, mat, 0, MeshTopology.Triangles, 3);
                cmd.ReleaseTemporaryRT(CharMask);
                context.ExecuteCommandBuffer(cmd);
                CommandBufferPool.Release(cmd);
            } finally { Perf.Add("ScreenSnowPass", __pt); } }
        }
    }
}
