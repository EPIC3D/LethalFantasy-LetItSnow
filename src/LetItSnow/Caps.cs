using System.Collections.Generic;
using UnityEngine;

namespace LetItSnow
{
    /// <summary>Snow caps on fences and low stone walls: too narrow for the snow sheet's grid, so each piece gets
    /// its own rounded white strip along its top, growing and thawing with the 3D snow.</summary>
    internal static class Caps
    {
        private static readonly Dictionary<int, (Transform cap, Transform host, float width)> caps = new Dictionary<int, (Transform, Transform, float)>();
        private static Mesh strip;
        private static Material mat;
        private static float shownH = -1;
        private static readonly List<int> deadBuf = new List<int>();

        internal static bool Add(MeshRenderer r, Mesh m)
        {
            int id = r.GetInstanceID();
            if (caps.ContainsKey(id)) return false;
            var b = m.bounds;
            bool alongX = b.size.x >= b.size.z;
            float len = alongX ? b.size.x : b.size.z, wid = alongX ? b.size.z : b.size.x;
            if (len < wid * 1.5f) { caps[id] = (null, null, 0); return false; }   // posts and blocks: no strip
            var go = new GameObject("LetItSnow_Cap");
            go.transform.SetParent(r.transform, false);
            go.transform.localPosition = new Vector3(b.center.x, b.max.y, b.center.z);
            go.transform.localRotation = alongX ? Quaternion.identity : Quaternion.Euler(0, 90, 0);
            go.transform.localScale = new Vector3(len * 0.98f, 0.001f, wid * 1.08f);
            go.AddComponent<MeshFilter>().sharedMesh = Strip();
            var cr = go.AddComponent<MeshRenderer>();
            cr.sharedMaterial = Mat(r.sharedMaterial);
            cr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            caps[id] = (go.transform, r.transform, wid);
            shownH = -1;
            return true;
        }

        /// <summary>Height follows the 3D snow (a third of the depth, at most as high as the top is wide).</summary>
        internal static void Tick()
        { long __pt = Perf.Now(); try {
            float h = Plugin.Cov > 0 && Weather.Has3D ? Plugin.SnowDepth.Value * Weather.Depth3 * 0.35f : 0f;
            if (Mathf.Abs(h - shownH) < 0.005f) return;
            shownH = h;
            var dead = deadBuf; dead.Clear();
            foreach (var kv in caps)
            {
                var (cap, host, wid) = kv.Value;
                if (host == null) { if (cap != null || wid > 0) dead.Add(kv.Key); continue; }
                if (cap == null) continue;
                bool on = h > 0.01f;
                if (cap.gameObject.activeSelf != on) cap.gameObject.SetActive(on);
                if (!on) continue;
                float sy = Mathf.Abs(host.lossyScale.y) > 1e-4f ? Mathf.Abs(host.lossyScale.y) : 1f;
                float sw = Mathf.Abs(host.lossyScale.x) > 1e-4f ? Mathf.Abs(host.lossyScale.x) : 1f;
                var s = cap.localScale;
                cap.localScale = new Vector3(s.x, Mathf.Min(h, wid * sw * 0.8f) / sy, s.z);
            }
            foreach (var k in dead) caps.Remove(k);
        } finally { Perf.Add("Caps", __pt); } }

        internal static void Reset()
        {
            foreach (var kv in caps) if (kv.Value.cap != null) Object.Destroy(kv.Value.cap.gameObject);
            caps.Clear(); shownH = -1;
        }

        private static Material Mat(Material from)
        {
            if (mat != null) return mat;
            mat = from != null ? new Material(from) : new Material(Shader.Find("Universal Render Pipeline/Lit"));
            mat.name = "LetItSnow_Cap";
            mat.hideFlags = HideFlags.HideAndDontSave;
            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", null);
            if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", null);
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", new Color(0.93f, 0.95f, 1f));
            if (mat.HasProperty("_Cull")) mat.SetFloat("_Cull", 0f);   // both sides: no worry about the winding
            if (mat.HasProperty("_KR_WindPower")) mat.SetFloat("_KR_WindPower", 0f);
            return mat;
        }

        /// <summary>A unit strip along x (-0.5..0.5), a rounded drift profile across z (-0.5..0.5), 0..1 high,
        /// with sloped ends.</summary>
        private static Mesh Strip()
        {
            if (strip != null) return strip;
            const int P = 9;   // profile points
            var v = new List<Vector3>(); var t = new List<int>();
            for (int e = 0; e < 2; e++)
            {
                float x = e == 0 ? -0.5f : 0.5f;
                for (int i = 0; i < P; i++)
                {
                    float a = Mathf.PI * i / (P - 1);
                    float z = -0.5f * Mathf.Cos(a), y = Mathf.Pow(Mathf.Sin(a), 0.7f);
                    v.Add(new Vector3(x, y, z));
                }
            }
            for (int i = 0; i < P - 1; i++) { int a = i, b = i + 1, c = P + i, d = P + i + 1; t.AddRange(new[] { a, c, b, b, c, d }); }
            // ends: fans to a point on the bottom, pulled in a little so they slope
            int l = v.Count; v.Add(new Vector3(-0.5f, 0, 0)); int rr = v.Count; v.Add(new Vector3(0.5f, 0, 0));
            for (int i = 0; i < P - 1; i++) { t.AddRange(new[] { l, i, i + 1 }); t.AddRange(new[] { rr, P + i + 1, P + i }); }
            strip = new Mesh { name = "LetItSnow_CapStrip", hideFlags = HideFlags.HideAndDontSave };
            strip.SetVertices(v); strip.SetTriangles(t, 0);
            strip.RecalculateNormals(); strip.RecalculateBounds();
            return strip;
        }
    }
}
