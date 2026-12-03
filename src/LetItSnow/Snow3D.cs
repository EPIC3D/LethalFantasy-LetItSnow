using UnityEngine;
using UnityEngine.Rendering;

namespace LetItSnow
{
    /// <summary>
    /// Real snow thickness: one 256×256 grid mesh over the sky map, lifted on the GPU onto ground and roofs
    /// (SnowLayer shader). The mesh never changes; the map it reads is rebuilt only when needed.
    /// </summary>
    internal class Snow3D : MonoBehaviour
    {
        private const int N = 256;
        private static Mesh mesh;
        private static Material mat;

        private static Material shellMat;
        private static readonly MaterialPropertyBlock liftFull = new MaterialPropertyBlock(), liftHalf = new MaterialPropertyBlock();
        private static readonly System.Collections.Generic.List<(MeshRenderer r, Mesh m)> roofs = new System.Collections.Generic.List<(MeshRenderer, Mesh)>();
        private static float roofsAt = -100;
        private static bool roofsLogged;

        internal static void Setup(Shader shader, Shader shell, Shader heightWrite)
        {
            RoofMap.Setup(heightWrite);
            if (shell != null && shell.isSupported) shellMat = new Material(shell) { hideFlags = HideFlags.HideAndDontSave };
            else Plugin.Log.LogWarning("[Snow3D] SnowShell shader missing");
            if (shader == null || !shader.isSupported) { Plugin.Log.LogWarning("[Snow3D] SnowLayer shader missing"); return; }
            mat = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            var v = new Vector3[N * N];
            var uv = new Vector2[N * N];
            for (int z = 0; z < N; z++)
                for (int x = 0; x < N; x++)
                {
                    // cell centres, matching the map's texels
                    uv[z * N + x] = new Vector2((x + 0.5f) / N, (z + 0.5f) / N);
                }
            var tris = new int[(N - 1) * (N - 1) * 6];
            int t = 0;
            for (int z = 0; z < N - 1; z++)
                for (int x = 0; x < N - 1; x++)
                {
                    int i = z * N + x;
                    tris[t++] = i; tris[t++] = i + N; tris[t++] = i + 1;
                    tris[t++] = i + 1; tris[t++] = i + N; tris[t++] = i + N + 1;
                }
            mesh = new Mesh { indexFormat = IndexFormat.UInt32, hideFlags = HideFlags.HideAndDontSave, name = "LetItSnow_Layer" };
            mesh.vertices = v;
            mesh.uv = uv;
            mesh.triangles = tris;
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 1e6f);   // placed on the GPU: never cull
            Plugin.Log.LogInfo("[Snow3D] layer ready");
        }

        /// <summary>Roof renderers of the buildings ("Roof" in the name, under a DestructibleBuilding).</summary>
        private static void FindRoofs()
        {
            roofsAt = Time.unscaledTime;
            roofs.RemoveAll(x => x.r == null);
            var have = new System.Collections.Generic.HashSet<MeshRenderer>();
            foreach (var x in roofs) have.Add(x.r);
            foreach (var b in Object.FindObjectsOfType<DestructibleBuilding>(true))
                foreach (var r in b.GetComponentsInChildren<MeshRenderer>(true))
                {
                    if (have.Contains(r) || r.name.IndexOf("Roof", System.StringComparison.OrdinalIgnoreCase) < 0) continue;
                    var mf = r.GetComponent<MeshFilter>();
                    if (mf == null || mf.sharedMesh == null) continue;
                    roofs.Add((r, mf.sharedMesh)); have.Add(r);
                }
            // low walls and fences (stone and wood): a little snow on top, like the roofs
            int fences = 0;
            // the whole-scene search only once per level (fences do not come back); later scans only roofs
            int scn = UnityEngine.SceneManagement.SceneManager.GetActiveScene().handle;
            if (fenceScene != scn) { fenceScene = scn; fenceAll = Object.FindObjectsOfType<MeshRenderer>(); }
            else fenceAll = System.Array.Empty<MeshRenderer>();
            foreach (var r in fenceAll)
            {
                if (have.Contains(r) || !r.enabled || !LowFence(r)) continue;
                var mf = r.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null) continue;
                have.Add(r);
                if (Caps.Add(r, mf.sharedMesh) && ++fences <= 6) Plugin.Log.LogInfo($"[Snow3D] fence cap on {r.name} ({r.bounds.size.y:F1} high)");
            }
            if (!roofsLogged && roofs.Count > 0)
            {
                roofsLogged = true;
                Plugin.Log.LogInfo($"[Snow3D] {roofs.Count} roof renderers, e.g. " + string.Join(", ", System.Linq.Enumerable.Take(System.Linq.Enumerable.Distinct(roofs.ConvertAll(x => x.r.name)), 8)));
            }
        }

        private static readonly string[] FenceWords = { "fence", "wall", "railing", "hedge" };
        private static bool LowFence(MeshRenderer r)
        {
            if (r.bounds.size.y < 0.2f) return false;
            // house walls (inside a building) only when low; the town walls, standing on their own, at any height
            if (r.bounds.size.y > 2.5f) return false;   // fences and low walls only (town walls: their battlements spoil a cap)
            string n = r.name.ToLowerInvariant(), pn = r.transform.parent != null ? r.transform.parent.name.ToLowerInvariant() : "";
            foreach (var w in FenceWords) if (n.Contains(w) || pn.Contains(w)) return !n.Contains("lod1") && !n.Contains("lod2") && !n.Contains("shadow");
            return false;
        }

        private static int fenceScene = -1;
        private static MeshRenderer[] fenceAll;

        private static int roofScans;
        internal static bool roofsDirty;

        /// <summary>Roof list: twice while the level loads, then only when a house collapses or comes back.</summary>
        private static bool RoofsDue()
        {
            float since = Time.unscaledTime - roofsAt;
            // later only if a roof object was really destroyed: collapsed and rebuilt roofs are already in the list
            // (found with inactive ones too) and the roof map skips the hidden ones - only the map is redrawn
            if (roofScans < 2 ? since > 5f : roofsDirty && since > 5f && roofs.Exists(x => x.r == null)) { roofScans++; roofsDirty = false; return true; }
            return false;
        }

        internal static void ResetRoofs() { fenceScene = -1; Caps.Reset(); roofScans = 0; roofsDirty = false; roofs.Clear(); roofsAt = -100; RoofMap.Reset(); }

        private void LateUpdate()
        { long __pt = Perf.Now(); try {
            Caps.Tick();
            if (mesh == null || mat == null || !Plugin.Active || !Weather.Has3D || Plugin.Cov * Weather.Left <= 0.001f) return;   // melted or off: no sheet at all
            var cam = Camera.main;
            if (cam == null) return;
            mat.SetFloat("_SnowDepth", Plugin.SnowDepth.Value * Weather.Depth3);   // grows from its thinnest
            mat.SetFloat("_Coverage", Plugin.Cov * Weather.Left * Occlusion.Warmup);
            mat.SetFloat("_SunMelt", Plugin.SunMelt.Value);
            mat.SetFloat("_Snowfall", Weather.RefillPerMin / 60f);
            mat.SetColor("_SnowColor", new Color(0.95f, 0.97f, 1f, 1f));
            float wa = Plugin.WindFrom.Value * Mathf.Deg2Rad;   // wind FROM this compass direction blows the other way
            mat.SetVector("_WindDir", new Vector4(-Mathf.Sin(wa), -Mathf.Cos(wa), 0, 0));
            mat.SetFloat("_DriftAmount", Plugin.Drifts.Value * Mathf.Clamp(0.3f + Weather.Breeze / 5f, 0.3f, 1.5f));   // stronger wind, bigger drifts
            Graphics.DrawMesh(mesh, Matrix4x4.identity, mat, 0, cam, 0, null, ShadowCastingMode.Off, true);
            // roofs: the "mattress" - the same sheet over a fine height map of the roof meshes
            if (Plugin.RoofMattress.Value)
            {
                if (RoofsDue()) FindRoofs();
                RoofMap.Tick(cam.transform.position, roofs, Plugin.RoofLift.Value * Weather.Depth3);
                if (RoofMap.Ready && RoofMap.drawn > 0) Graphics.DrawMesh(mesh, Matrix4x4.identity, mat, 0, cam, 0, RoofMap.Block, ShadowCastingMode.Off, true);
            }
            if (shellMat != null && Plugin.RoofShell.Value && !Plugin.RoofMattress.Value)
            {
                shellMat.CopyPropertiesFromMaterial(mat);
                liftFull.SetFloat("_RoofLift", Plugin.RoofLift.Value);
                liftHalf.SetFloat("_RoofLift", Plugin.RoofLift.Value * 0.5f);
                if (RoofsDue()) FindRoofs();
                float maxD2 = Plugin.MaxDistance.Value * Plugin.MaxDistance.Value;
                Vector3 cp = cam.transform.position;
                foreach (var (r, m) in roofs)
                {
                    if (r == null || !r.enabled || !r.gameObject.activeInHierarchy || !r.isVisible) continue;
                    if ((r.bounds.center - cp).sqrMagnitude > maxD2) continue;
                    var tr = r.transform.localToWorldMatrix;
                    for (int i = 0; i < m.subMeshCount; i++)
                    {
                        // two stacked copies (full and half lift): the gap between the tile and its lifted copy
                        // is filled, so the snow's sides look closed even where the tiles are thin
                        Graphics.DrawMesh(m, tr, shellMat, 0, cam, i, liftFull, ShadowCastingMode.Off, true);
                        Graphics.DrawMesh(m, tr, shellMat, 0, cam, i, liftHalf, ShadowCastingMode.Off, true);
                    }
                }
            }
        } finally { Perf.Add("Snow3D", __pt); } }
    }
}
