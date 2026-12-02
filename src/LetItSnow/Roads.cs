using System.Collections.Generic;
using UnityEngine;

namespace LetItSnow
{
    /// <summary>
    /// Roads and paths get thinner snow: the terrain's paint layers whose name or texture reads like a road
    /// (road, path, street, dirt, cobble, stone, gravel), weighted by how much they are painted there, and road
    /// meshes (a collider named like a road). The alphamaps are read once per terrain.
    /// </summary>
    internal static class Roads
    {
        private static readonly string[] Words = { "road", "path", "street", "dirt", "cobble", "gravel", "pave", "brick" };
        private class Map { internal float[,,] a; internal bool[] road; internal int w, h, layers; }
        private static readonly Dictionary<TerrainData, Map> maps = new Dictionary<TerrainData, Map>();
        private static readonly Dictionary<int, bool> meshes = new Dictionary<int, bool>();

        private static bool IsRoadName(string n)
        {
            n = n.ToLowerInvariant();
            foreach (var w in Words) if (n.Contains(w)) return true;
            return false;
        }

        /// <summary>0 = no road, 1 = fully road.</summary>
        internal static float At(Vector3 p, Collider hit)
        {
            if (hit is TerrainCollider tc)
            {
                var t = tc.GetComponent<Terrain>();
                if (t == null || t.terrainData == null) return 0;
                var m = Get(t.terrainData);
                if (m == null) return 0;
                Vector3 local = p - t.transform.position, size = t.terrainData.size;
                int x = Mathf.Clamp(Mathf.FloorToInt(local.x / size.x * m.w), 0, m.w - 1);
                int z = Mathf.Clamp(Mathf.FloorToInt(local.z / size.z * m.h), 0, m.h - 1);
                float r = 0;
                for (int l = 0; l < m.layers; l++) if (m.road[l]) r += m.a[z, x, l];
                return Mathf.Clamp01(r);
            }
            int id = hit.GetInstanceID();
            if (!meshes.TryGetValue(id, out bool v)) meshes[id] = v = IsRoadName(hit.name) || (hit.transform.parent != null && IsRoadName(hit.transform.parent.name));
            return v ? 1 : 0;
        }

        private static Map Get(TerrainData d)
        {
            if (maps.TryGetValue(d, out var m)) return m;
            m = null;
            try
            {
                var layers = d.terrainLayers;
                if (layers != null && layers.Length > 0 && d.alphamapLayers == layers.Length)
                {
                    m = new Map { w = d.alphamapWidth, h = d.alphamapHeight, layers = layers.Length, road = new bool[layers.Length] };
                    var names = new List<string>();
                    for (int i = 0; i < layers.Length; i++)
                    {
                        var L = layers[i];
                        string n = L == null ? "" : L.name + " " + (L.diffuseTexture != null ? L.diffuseTexture.name : "");
                        m.road[i] = L != null && IsRoadName(n);
                        names.Add((m.road[i] ? "*" : "") + n.Trim());
                    }
                    m.a = d.GetAlphamaps(0, 0, m.w, m.h);
                    if (maps.Count == 0) Plugin.Log.LogInfo("[Roads] terrain layers (* = road): " + string.Join(", ", names));
                }
            }
            catch (System.Exception e) { Plugin.Log.LogWarning("[Roads] " + e.Message); m = null; }
            maps[d] = m;
            return m;
        }

        internal static void Reset() { maps.Clear(); meshes.Clear(); }
    }
}
