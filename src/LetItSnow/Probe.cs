using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace LetItSnow
{
    /// <summary>Debug: one key press writes what the snow needs to know about the current scene.</summary>
    internal class Probe : MonoBehaviour
    {
        private const float Radius = 400f;

        private void Update()
        {
            if (!Input.GetKeyDown(Plugin.ProbeKey.Value)) return;
            var sb = new StringBuilder();
            void Section(string name, Action body)
            {
                sb.AppendLine($"== {name} ==");
                try { body(); } catch (Exception e) { sb.AppendLine("  ERROR " + e.Message); }
            }
            var cam = Camera.main;
            Vector3 p = cam != null ? cam.transform.position : Vector3.zero;
            sb.AppendLine($"[Probe] scene '{SceneManager.GetActiveScene().name}', camera {(cam ? cam.name : "none")} at {p}");
            Section("What you look at (renderers on the view ray, nearest first)", () =>
            {
                if (cam == null) return;
                var ray = new Ray(cam.transform.position, cam.transform.forward);
                var list = new System.Collections.Generic.List<(float d, Renderer r)>();
                foreach (var r in FindObjectsOfType<Renderer>())
                    if (r.enabled && r.bounds.IntersectRay(ray, out float d) && d < 60f) list.Add((d, r));
                list.Sort((a2, b2) => a2.d.CompareTo(b2.d));
                for (int i = 0; i < list.Count && i < 12; i++)
                {
                    var r = list[i].r;
                    string path = r.name;
                    for (var t = r.transform.parent; t != null && path.Length < 160; t = t.parent) path = t.name + "/" + path;
                    string mats = string.Join(",", Array.ConvertAll(r.sharedMaterials, m => m ? m.name + "<" + m.shader.name + ">" : "-"));
                    sb.AppendLine($"  {list[i].d:F1} {r.GetType().Name} {path} layer {LayerMask.LayerToName(r.gameObject.layer)} mats {mats}");
                }
            });

            Section("Near you (renderers within 6 units, any kind)", () =>
            {
                if (cam == null) return;
                var at = cam.transform.position;
                int n = 0;
                foreach (var r in FindObjectsOfType<Renderer>())
                {
                    if (r.bounds.SqrDistance(at) > 36f || n++ > 25) continue;
                    string path = r.name;
                    for (var t = r.transform.parent; t != null && path.Length < 120; t = t.parent) path = t.name + "/" + path;
                    sb.AppendLine($"  {r.GetType().Name} {path} on={r.enabled} mats {string.Join(",", Array.ConvertAll(r.sharedMaterials, m => m ? m.name : "-"))}");
                }
                foreach (var t in Terrain.activeTerrains)
                {
                    var d = t.terrainData; if (d == null) continue;
                    sb.AppendLine($"  terrain {t.name}: trees {d.treeInstanceCount} [{string.Join(",", Array.ConvertAll(d.treePrototypes, q => q.prefab ? q.prefab.name : "-"))}] details [{string.Join(",", Array.ConvertAll(d.detailPrototypes, q => q.prototype ? q.prototype.name : q.prototypeTexture ? q.prototypeTexture.name : "-"))}] drawTrees {t.drawTreesAndFoliage}");
                }
            });

            Section("Terrains", () =>
            {
                foreach (var t in Terrain.activeTerrains)
                {
                    var m = t.materialTemplate;
                    sb.AppendLine($"  {t.name} pos {t.transform.position} size {t.terrainData.size} layer {LayerMask.LayerToName(t.gameObject.layer)} " +
                                  $"shader {(m ? m.shader.name : "-")} heightRes {t.terrainData.heightmapResolution}");
                }
                sb.AppendLine($"  count {Terrain.activeTerrains.Length}");
            });

            var near = FindObjectsOfType<Renderer>().Where(r => r.enabled && r.gameObject.activeInHierarchy &&
                                                             (r.bounds.center - p).sqrMagnitude < Radius * Radius).ToList();
            Section($"Renderers within {Radius} m by layer / shader", () =>
            {
                foreach (var g in near.GroupBy(r => LayerMask.LayerToName(r.gameObject.layer) + " | " +
                                                    (r.sharedMaterial ? r.sharedMaterial.shader.name : "-"))
                                      .OrderByDescending(g => g.Count()).Take(40))
                    sb.AppendLine($"  {g.Count(),5}  {g.Key}  e.g. {g.First().name}");
            });

            Section("Trees (name contains 'tree')", () =>
            {
                var trees = near.Where(r => r.name.IndexOf("tree", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                            (r.transform.parent && r.transform.parent.name.IndexOf("tree", StringComparison.OrdinalIgnoreCase) >= 0))
                                .Select(r => Root(r.transform)).Distinct().ToList();
                sb.AppendLine($"  {trees.Count} tree roots");
                foreach (var root in trees.GroupBy(t => Clean(t.name)).Select(g => g.First()).Take(4))
                {
                    sb.AppendLine($"  -- {root.name} layer {LayerMask.LayerToName(root.gameObject.layer)}");
                    Dump(sb, root, 2, 0);
                }
            });

            Section("URP", () =>
            {
                var asset = GraphicsSettings.currentRenderPipeline;
                sb.AppendLine($"  pipeline asset {(asset ? asset.name + " (" + asset.GetType().Name + ")" : "none")}");
                var list = asset?.GetType().GetField("m_RendererDataList", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(asset) as ScriptableRendererData[];
                if (list != null)
                    foreach (var data in list.Where(d => d))
                    {
                        sb.AppendLine($"  renderer {data.name} ({data.GetType().Name})");
                        foreach (var f in data.rendererFeatures.Where(f => f))
                            sb.AppendLine($"    feature {f.name} ({f.GetType().Name}) active {f.isActive}");
                    }
                foreach (var s in new[] { "Shader Graphs/Decal", "Universal Render Pipeline/Lit", "Universal Render Pipeline/Unlit",
                                          "Universal Render Pipeline/Simple Lit", "Universal Render Pipeline/Particles/Unlit" })
                    sb.AppendLine($"  Shader.Find('{s}') {(Shader.Find(s) ? "found" : "missing")}");
                if (cam)
                {
                    var cd = cam.GetComponent<UniversalAdditionalCameraData>();
                    sb.AppendLine($"  main camera post-processing {(cd ? cd.renderPostProcessing.ToString() : "no URP data")}, volume mask {cd?.volumeLayerMask.value}");
                }
            });

            Section("Volumes", () =>
            {
                foreach (var v in FindObjectsOfType<Volume>())
                {
                    var comps = v.sharedProfile ? string.Join(", ", v.sharedProfile.components.Select(c => c.GetType().Name + (c.active ? "" : "(off)"))) : "-";
                    sb.AppendLine($"  {v.name} global {v.isGlobal} prio {v.priority} weight {v.weight} layer {LayerMask.LayerToName(v.gameObject.layer)}: {comps}");
                }
            });

            Section("Destructible types in scene", () =>
            {
                foreach (var g in FindObjectsOfType<MonoBehaviour>().Where(m => m.GetType().Name.StartsWith("Destructible"))
                                                                     .GroupBy(m => m.GetType().Name).OrderByDescending(g => g.Count()))
                    sb.AppendLine($"  {g.Count(),5}  {g.Key}");
            });

            Plugin.Log.LogInfo(sb.ToString());
        }

        private static Transform Root(Transform t)
        {
            while (t.parent && t.parent.name.IndexOf("tree", StringComparison.OrdinalIgnoreCase) >= 0) t = t.parent;
            return t;
        }

        private static string Clean(string n) => new string(n.TakeWhile(c => c != '(' && !char.IsDigit(c)).ToArray()).Trim();

        private static void Dump(StringBuilder sb, Transform t, int indent, int depth)
        {
            var comps = t.GetComponents<Component>().Where(c => c && !(c is Transform)).Select(c =>
            {
                string s = c.GetType().Name;
                if (c is Renderer r && r.sharedMaterial)
                {
                    var sh = r.sharedMaterial.shader;
                    var props = new List<string>();
                    for (int i = 0; i < sh.GetPropertyCount() && props.Count < 12; i++)
                        if (sh.GetPropertyType(i) == ShaderPropertyType.Color) props.Add(sh.GetPropertyName(i));
                    s += $"[{r.sharedMaterial.name} / {sh.name} colors: {string.Join(" ", props)}]";
                }
                if (c is ParticleSystem ps) s += $"[{ps.name} max {ps.main.maxParticles}]";
                return s;
            });
            sb.AppendLine($"{new string(' ', indent)}{t.name} active {t.gameObject.activeSelf}: {string.Join(", ", comps)}");
            if (depth < 4)
                foreach (Transform c in t) Dump(sb, c, indent + 2, depth + 1);
        }
    }
}
