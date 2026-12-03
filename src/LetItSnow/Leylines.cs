using UnityEngine;

namespace LetItSnow
{
    /// <summary>The leylines (the glowing rings she stomps), the anvil forge and the cauldron stay clear of snow:
    /// a bare circle with a soft rim.</summary>
    internal static class Leylines
    {
        private const int Max = 32;
        private static readonly Vector4[] spots = new Vector4[Max];   // xyz centre, w radius (units)
        private static int count, scans, scene = -1;
        private static float scanAt = -100, pickAt = -100;
        private static Vector3 pickedFrom;
        // every snow-free spot of the level; the shader gets the 16 nearest to you (several forges on a map)
        private static readonly System.Collections.Generic.List<Vector4> all = new System.Collections.Generic.List<Vector4>();
        private static readonly int SpotsId = Shader.PropertyToID("_SnowClear"), CountId = Shader.PropertyToID("_SnowClearCount");

        private static void Add(Bounds b)
        {
            float rad = Mathf.Clamp(Mathf.Max(b.extents.x, b.extents.z) + 0.3f, 0.5f, 30f);
            // the same part twice (copies in one place): keep one, the bigger
            for (int i = 0; i < all.Count; i++)
            {
                var o = all[i];
                if (new Vector2(o.x - b.center.x, o.z - b.center.z).sqrMagnitude < 0.25f && Mathf.Abs(o.y - b.max.y) < 0.5f)
                { if (rad > o.w) all[i] = new Vector4(o.x, Mathf.Max(o.y, b.max.y), o.z, rad); return; }
            }
            all.Add(new Vector4(b.center.x, b.max.y, b.center.z, rad));   // y: its top
        }

        internal static void Reset() { scene = -1; }   // a new level (the active scene may stay the same)

        internal static void Upload()
        {
            int scn = UnityEngine.SceneManagement.SceneManager.GetActiveScene().handle;
            // fixed for the whole level: looked for (inactive ones too) as it starts, once more at 5 s and 15 s
            // while it finishes loading, then never again
            if (scn != scene) { scene = scn; scans = 0; scanAt = Time.unscaledTime; }
            float since = Time.unscaledTime - scanAt;
            if (scans == 0 || (scans == 1 && since > 5f) || (scans == 2 && since > 15f))
            {
                scans++; all.Clear();
                foreach (var l in Object.FindObjectsOfType<Layline>(true))
                {
                    var b = new Bounds(l.transform.position, Vector3.zero); bool any = false;
                    foreach (var r in l.GetComponentsInChildren<Renderer>(true))
                    {
                        if (r is ParticleSystemRenderer) continue;
                        if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
                    }
                    float rad = any ? Mathf.Clamp(Mathf.Max(b.extents.x, b.extents.z), 1f, 30f) : 3f;
                    all.Add(new Vector4(b.center.x, b.max.y, b.center.z, rad));   // y: its top
                }
                // the anvil forge (anvil, coal pit, furnace: its Blacksmith_0x parts) and the cauldron: gameplay
                // objects, kept clear - each part on its own, only up to its top (a roof above keeps its snow)
                var crafters = Object.FindObjectsOfType<ArtifactCrafter>(true);
                if (crafters.Length > 0)
                    foreach (var r in Object.FindObjectsOfType<MeshRenderer>(true))
                    {
                        string n = r.name;
                        if (!n.StartsWith("Blacksmith_", System.StringComparison.OrdinalIgnoreCase) || !n.EndsWith("LOD0", System.StringComparison.OrdinalIgnoreCase)) continue;
                        foreach (var a in crafters)
                            if (a != null && Vector3.Distance(r.transform.position, a.transform.position) < 12f) { Add(r.bounds); break; }
                    }
                foreach (var c in Object.FindObjectsOfType<CauldronCrafter>(true))
                {
                    bool any = false; var cb = new Bounds(c.transform.position, Vector3.one);
                    foreach (var r in c.GetComponentsInChildren<MeshRenderer>(true)) { if (!any) { cb = r.bounds; any = true; } else cb.Encapsulate(r.bounds); }
                    Add(cb);
                }
                pickAt = -100;   // choose the nearest ones now
                if (scans == 3 || all.Count > 0) Plugin.Log.LogInfo($"[Clear] {all.Count} snow-free spots (leylines, forge, cauldron), scan {scans}");
            }
            var cam = Camera.main;
            Vector3 cp = cam != null ? cam.transform.position : Vector3.zero;
            if (Time.unscaledTime - pickAt > 1f && (pickAt < 0 || (cp - pickedFrom).sqrMagnitude > 25f))
            {
                pickAt = Time.unscaledTime; pickedFrom = cp;
                all.Sort((a, b) => ((Vector2)(new Vector2(a.x - pickedFrom.x, a.z - pickedFrom.z))).sqrMagnitude.CompareTo(new Vector2(b.x - pickedFrom.x, b.z - pickedFrom.z).sqrMagnitude));
                count = Mathf.Min(Max, all.Count);
                for (int i = 0; i < Max; i++) spots[i] = i < count ? all[i] : new Vector4(0, -1e6f, 0, 1);
            }
            Shader.SetGlobalVectorArray(SpotsId, spots);
            Shader.SetGlobalFloat(CountId, count);
        }
    }
}
