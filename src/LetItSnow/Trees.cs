using System.Collections.Generic;
using UnityEngine;

namespace LetItSnow
{
    /// <summary>
    /// Winter trees: once, at the level start, the trees drop their leaves (the "Leaves" renderers are switched
    /// off, bushes of the same foliage too) and the trees get no snow cover. Nothing else, no colour change,
    /// nothing afterwards. Switched back when the snow or the option is turned off.
    /// </summary>
    internal class Trees : MonoBehaviour
    {
        private readonly List<Renderer> hidden = new List<Renderer>();
        private int scene = -1;
        private float sceneAt;
        private bool done, applied;

        private bool Want => Plugin.Cov > 0 && Plugin.BareTrees.Value;

        private void Update()
        { long __pt = Perf.Now(); try {
            int sc = UnityEngine.SceneManagement.SceneManager.GetActiveScene().handle;
            if (sc != scene) { scene = sc; hidden.Clear(); Sway(); done = false; applied = false; sceneAt = Time.unscaledTime; }
            if (applied && !Want) { Restore(); return; }
            if (!Want || (done && applied) || Time.unscaledTime - sceneAt < 5f) return;
            done = applied = true;
            Drop();
        } finally { Perf.Add("Trees", __pt); } }

        private static readonly System.Collections.Generic.List<(Material m, string n, Vector4 v)> calmed = new System.Collections.Generic.List<(Material, string, Vector4)>();
        private static readonly System.Collections.Generic.HashSet<Material> calmSeen = new System.Collections.Generic.HashSet<Material>();

        /// <summary>The snow mask cannot follow the wind sway of the vertex shader, so in winter the trees stand
        /// still (every wind/sway float of their materials set to 0, restored when the snow goes).</summary>
        private static void Still(Renderer r)
        {
            foreach (var m in r.sharedMaterials)
            {
                if (m == null || !calmSeen.Add(m)) continue;
                var sh = m.shader;
                for (int i = 0; i < sh.GetPropertyCount(); i++)
                {
                    string n = sh.GetPropertyName(i);
                    var t = sh.GetPropertyType(i);
                    if (!n.StartsWith("_KR_Wind")) continue;   // KiriToon: _KR_WindAnimation, _KR_WindPower
                    Vector4 old = t == UnityEngine.Rendering.ShaderPropertyType.Vector || t == UnityEngine.Rendering.ShaderPropertyType.Color ? m.GetVector(n) : new Vector4(m.GetFloat(n), float.NaN, 0, 0);
                    calmed.Add((m, n, old));
                    if (float.IsNaN(old.y)) m.SetFloat(n, 0f); else m.SetVector(n, Vector4.zero);
                    Plugin.Log.LogInfo($"[Trees] calm {m.name}.{n} ({t}, was {old})");
                }
            }
        }

        private void Drop()
        {
            foreach (var r in FindObjectsOfType<Renderer>())
            {
                if (!r.enabled) continue;
                bool leaves = r.name.IndexOf("Leaves", System.StringComparison.OrdinalIgnoreCase) >= 0 && ScreenSnow.IsTree(r.transform);
                if (!leaves && !IsBush(r)) { if (ScreenSnow.IsTree(r.transform) || (r.transform.parent != null && r.transform.parent.name.StartsWith("Plant_"))) Still(r); continue; }   // trees and bushes stand still: the snow on them stays put   // bare trunks: no snow either
                if (leaves) Still(r);   // standing still, so the cover can lie on it
                r.enabled = false;
                hidden.Add(r);
            }
        }

        /// <summary>The leaf material outside a tree: a bush made of the same foliage.</summary>
        private static bool IsBush(Renderer r)
        {
            var m = r.sharedMaterial;
            return m != null && m.name.StartsWith("MedievalTown_Tree") && !m.name.EndsWith("_OOB")
                && !ScreenSnow.IsTree(r.transform) && r.GetComponentInParent<DestructibleBuilding>() == null;
        }

        private void Restore()
        {
            foreach (var r in hidden) if (r != null) r.enabled = true;
            Sway();
            hidden.Clear();
            applied = false;
        }

        /// <summary>The wind back into the tree materials. They are shared by all levels, so also on a level change:
        /// otherwise the trees would stand still in the next mission without snow.</summary>
        private static void Sway()
        {
            foreach (var (m, n, v) in calmed) if (m != null) { if (float.IsNaN(v.y)) m.SetFloat(n, v.x); else m.SetVector(n, v); }
            calmed.Clear(); calmSeen.Clear();
        }

        private void OnDestroy() => Restore();
    }
}
