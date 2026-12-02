using UnityEngine;

namespace LetItSnow
{
    /// <summary>
    /// What the sky sees: a grid around the camera, each cell raycast straight down onto the colliders;
    /// the first hit height is stored in a float texture. The snow shader lays snow only on surfaces that
    /// are that top surface (roofs, open ground) – not inside houses, under eaves or under trees.
    /// Spread over frames; the grid recentres when you move away.
    /// </summary>
    internal static class Occlusion
    {
        private const int N = 256;          // cells per side
        private const float Cell = 0.5f;    // units per cell → 128 units across
        private const double BudgetMs = 1.5;   // per frame: raycasts and openness spread so moving never stutters
        private static readonly System.Diagnostics.Stopwatch watch = new System.Diagnostics.Stopwatch();
        private static int openRow = -1;
        private static bool pendingRays;      // next row of openness to work out; -1 = idle

        private static Texture2D tex;
        private static float[] heights = new float[N * N * 4];   // per cell: top height, interior flag, roof flag, unused
        private static float builtAt = -100;
        private static int floorLayer = -1, ceilingLayer = -1;
        private static Vector2 origin, buildOrigin;
        private static int next = -1;       // next cell to cast; -1 = idle
        private static bool valid;
        private static int mask;
        // second map: ground height under everything (lowest visible hit) and how open the sky is around that
        // ground point (snow blown in under eaves and trees), worked out once per build instead of per pixel
        private static Texture2D tex2;
        private static float[] ground = new float[N * N * 4];
        private static float blowInBuilt = -1;

        private static readonly int OccTex = Shader.PropertyToID("_SnowOcc"), OccRect = Shader.PropertyToID("_SnowOccRect"),
            OccGround = Shader.PropertyToID("_SnowGround");

        /// <summary>
        /// For the ground point of every cell: how much open sky is around it (here and on two rings at half and
        /// full blow-in distance), the same weighting the shader used to do per pixel every frame.
        /// </summary>
        private static void OpennessRows()
        {
            float r1 = blowInBuilt * 0.5f / Cell, r2 = blowInBuilt / Cell;
            var dirs = new Vector2[8];
            for (int k = 0; k < 8; k++) dirs[k] = new Vector2(Mathf.Cos(k * 0.7854f), Mathf.Sin(k * 0.7854f));
            for (; openRow < openEnd && watch.Elapsed.TotalMilliseconds < BudgetMs; openRow++)
                for (int x = 0, z = openRow; x < N; x++)
                {
                    int i = z * N + x;
                    float g = ground[i * 4];
                    float open = OpenAt(x, z, g) * 4, wsum = 4;
                    for (int k = 0; k < 8; k++)
                    {
                        open += OpenAt(Mathf.RoundToInt(x + dirs[k].x * r1), Mathf.RoundToInt(z + dirs[k].y * r1), g) * 1.5f
                              + OpenAt(Mathf.RoundToInt(x + dirs[k].x * r2), Mathf.RoundToInt(z + dirs[k].y * r2), g);
                        wsum += 2.5f;
                    }
                    float o = Mathf.Clamp01(open / wsum / 0.5f);
                    ground[i * 4 + 1] = o * o * (3 - 2 * o);   // smoothstep(0, 0.5, open): screen-space cover
                    ground[i * 4 + 2] = open / wsum;           // raw share of open sky: how deep the blown-in 3D snow is
                }
        }

        private static float OpenAt(int x, int z, float y)
        {
            x = Mathf.Clamp(x, 0, N - 1); z = Mathf.Clamp(z, 0, N - 1);
            float t = Mathf.Clamp01((heights[(z * N + x) * 4] - y - 1f) / 1f);
            return 1 - t * t * (3 - 2 * t);
        }

        internal static void Tick(Vector3 cam)
        {
            if (tex == null)
            {
                floorLayer = LayerMask.NameToLayer("HouseFloor");
                ceilingLayer = LayerMask.NameToLayer("Ceilings");
                tex = new Texture2D(N, N, TextureFormat.RGBAFloat, false, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.HideAndDontSave };
                tex2 = new Texture2D(N, N, TextureFormat.RGBAFloat, false, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.HideAndDontSave };
                mask = ~LayerMask.GetMask("Player", "Giantess", "Item", "UI", "Map", "Ignore Raycast");
            }
            float half = N * Cell / 2;
            Vector2 want = new Vector2(Mathf.Floor((cam.x - half) / Cell) * Cell, Mathf.Floor((cam.z - half) / Cell) * Cell);
            if (next < 0 && openRow < 0)
            {
                if (!valid || (want - origin).magnitude > half / 2 || (dirtyAt > 0 && Time.time > dirtyAt && dirtyFull))
                { dirtyAt = -1; dirtyFull = false; ClearDirtyRect(); patch = false; rx0 = 0; rz0 = 0; rx1 = N; rz1 = N; buildOrigin = want; next = 0; }
                else if (dirtyAt > 0 && Time.time > dirtyAt && dx1 > dx0 && dz1 > dz0)
                {
                    // only the cells where something collapsed or came back (and their blow-in ring below)
                    dirtyAt = -1; patch = true; rx0 = dx0; rz0 = dz0; rx1 = dx1; rz1 = dz1; ClearDirtyRect();
                    buildOrigin = origin; next = 0;
                }
                else if (dirtyAt > 0 && Time.time > dirtyAt) dirtyAt = -1;
            }

            if (next >= 0)
            {
                float top = cam.y + 2000, len = 4000;
                watch.Restart();
                int rw = rx1 - rx0, total = rw * (rz1 - rz0);
                for (; next < total && ((next & 63) != 0 || watch.Elapsed.TotalMilliseconds < BudgetMs); next++)
                {
                    int x = rx0 + next % rw, z = rz0 + next / rw, ci = z * N + x;
                    var p = new Vector3(buildOrigin.x + (x + 0.5f) * Cell, top, buildOrigin.y + (z + 0.5f) * Cell);
                    bool h = FirstVisible(p, len, out var hit, out bool interior, out float low);
                    ground[ci * 4] = h ? low : -1e6f;
                    heights[ci * 4] = h ? hit.point.y : -1e6f;
                    ground[ci * 4 + 3] = 1f - (1f - Plugin.RoadDepth.Value) * (h ? Roads.At(p, hit.collider) : 0f);
                    heights[ci * 4 + 1] = interior ? 1 : 0;
                    heights[ci * 4 + 2] = h && IsRoof(hit.collider) ? 1 : 0;
                    heights[ci * 4 + 3] = FreshSince(p);
                }
                if (next >= total)
                {
                    next = -1; blowInBuilt = Plugin.BlowIn.Value; pendingRays = true;
                    int ring = Mathf.CeilToInt(blowInBuilt / Cell) + 1;
                    openRow = patch ? Mathf.Max(0, rz0 - ring) : 0; openEnd = patch ? Mathf.Min(N, rz1 + ring) : N;
                }
            }
            // the blow-in distance changed in the settings: redo the openness (no raycasts)
            else if (openRow < 0 && valid && blowInBuilt != Plugin.BlowIn.Value) { openRow = 0; openEnd = N; blowInBuilt = Plugin.BlowIn.Value; }
            if (openRow >= 0 && next < 0)
            {
                watch.Restart();
                OpennessRows();
                if (openRow >= openEnd)
                {
                    // both maps ready: swap them in together
                    if (pendingRays) { tex.SetPixelData(heights, 0); tex.Apply(false); origin = buildOrigin; valid = true; builtAt = Time.time; pendingRays = false; }
                    tex2.SetPixelData(ground, 0);
                    tex2.Apply(false);
                    openRow = -1;
                }
            }
            Shader.SetGlobalTexture(OccTex, tex);
            Shader.SetGlobalTexture(OccGround, tex2);
            Shader.SetGlobalFloat("_SnowNow", Time.time);
            Shader.SetGlobalVector(OccRect, new Vector4(origin.x, origin.y, N * Cell, valid && Plugin.UseOcclusion.Value ? 1 : 0));
        }

        private static readonly RaycastHit[] hits = new RaycastHit[16];
        private static readonly System.Collections.Generic.Dictionary<int, bool> visible = new System.Collections.Generic.Dictionary<int, bool>();

        /// <summary>
        /// First hit that belongs to something you can see (invisible blockers are skipped). Interior = the next
        /// visible surface below that top one is a house floor: you are under a roof inside a house.
        /// </summary>
        private static bool FirstVisible(Vector3 from, float len, out RaycastHit best, out bool interior, out float low)
        {
            best = default;
            interior = false;
            low = -1e6f;
            int n = Physics.RaycastNonAlloc(from, Vector3.down, hits, len, mask, QueryTriggerInteraction.Ignore);
            float bestDist = float.MaxValue, secondDist = float.MaxValue;
            int second = -1;
            for (int i = 0; i < n; i++)
            {
                if (!IsVisible(hits[i].collider)) continue;
                float d = hits[i].distance;
                if (d < bestDist)
                {
                    if (bestDist < float.MaxValue) { secondDist = bestDist; second = -2; }
                    best = hits[i]; bestDist = d;
                }
                else if (d < secondDist) { secondDist = d; second = i; }
            }
            if (bestDist == float.MaxValue) return false;
            // the surface right under the cover (awning, eave, canopy): the highest visible hit at least 1 unit
            // below the top - a stall's table or a step, not the terrain hidden under them; open sky: the top itself
            low = best.point.y;
            float under = -1e6f;
            for (int i = 0; i < n; i++)
            {
                float y = hits[i].point.y;
                if (y < best.point.y - 1f && y > under && IsVisible(hits[i].collider)) under = y;
            }
            if (under > -1e5f) low = under;
            // inside a house: a ceiling or a house floor somewhere under the top surface
            for (int i = 0; i < n && !interior; i++)
            {
                int l = hits[i].collider.gameObject.layer;
                interior = hits[i].distance > bestDist + 0.5f && (l == floorLayer || l == ceilingLayer) && IsVisible(hits[i].collider);
            }
            return true;
        }

        private static readonly System.Collections.Generic.Dictionary<int, bool> roofs = new System.Collections.Generic.Dictionary<int, bool>();

        /// <summary>Part of a building (its roof): snow lies over it as one blanket.</summary>
        private static bool IsRoof(Collider c)
        {
            int id = c.GetInstanceID();
            if (roofs.TryGetValue(id, out bool v)) return v;
            v = c.name.IndexOf("Roof", System.StringComparison.OrdinalIgnoreCase) >= 0 || c.GetComponentInParent<DestructibleBuilding>() != null;
            roofs[id] = v;
            return v;
        }

        private static bool IsVisible(Collider c)
        {
            int id = c.GetInstanceID();
            if (visible.TryGetValue(id, out bool v)) return v;
            v = c is TerrainCollider || c is MeshCollider;   // real geometry; only helper boxes need the check
            if (c.name.StartsWith("OOB") || (c.attachedRigidbody != null && !c.attachedRigidbody.isKinematic && !ScreenSnow.IsTree(c.transform))
                || Sled.IsSled(c) || c.GetComponentInParent<TurretEnemy>() != null || c.GetComponentInParent<TrapEnemy>() != null || c.GetComponentInParent<TrapExplosiveEnemy>() != null) { visible[id] = false; return false; }   // loose physics objects move: not a roof
            if (!v)
            {
                var b = c.bounds;
                b.Expand(0.5f);
                // a renderer on the collider, its parent or siblings whose bounds overlap the collider
                var root = c.transform.parent != null ? c.transform.parent : c.transform;
                foreach (var r in root.GetComponentsInChildren<Renderer>())
                    if (r.enabled && !(r is ParticleSystemRenderer) && r.bounds.Intersects(b)) { v = true; break; }
            }
            visible[id] = v;
            return v;
        }

        private static float dirtyAt = -1;

        /// <summary>A building collapsed or came back: rebuild the map once things settle (short delay
        /// gathers a whole collapse into one rebuild). Ground and houses are otherwise cast only once.</summary>
        internal static void MarkDirty()
        {
            dirtyFull = true;
            if (dirtyAt < 0) dirtyAt = Time.time + 0.5f;
        }

        /// <summary>Only this area changed (a tree fell, a house collapsed or came back): recast just its cells.</summary>
        internal static void MarkDirty(Bounds b)
        {
            if (!valid) { MarkDirty(); return; }
            int x0 = Mathf.FloorToInt((b.min.x - 1f - origin.x) / Cell), z0 = Mathf.FloorToInt((b.min.z - 1f - origin.y) / Cell);
            int x1 = Mathf.CeilToInt((b.max.x + 1f - origin.x) / Cell), z1 = Mathf.CeilToInt((b.max.z + 1f - origin.y) / Cell);
            x0 = Mathf.Clamp(x0, 0, N); z0 = Mathf.Clamp(z0, 0, N); x1 = Mathf.Clamp(x1, 0, N); z1 = Mathf.Clamp(z1, 0, N);
            if (x1 <= x0 || z1 <= z0) return;   // off the map: nothing to redo
            dx0 = Mathf.Min(dx0, x0); dz0 = Mathf.Min(dz0, z0); dx1 = Mathf.Max(dx1, x1); dz1 = Mathf.Max(dz1, z1);
            if (dirtyAt < 0) dirtyAt = Time.time + 0.5f;
        }

        private static bool dirtyFull, patch;
        private static int dx0 = int.MaxValue, dz0 = int.MaxValue, dx1 = int.MinValue, dz1 = int.MinValue;
        private static int rx0, rz0, rx1 = N, rz1 = N, openEnd = N;
        private static void ClearDirtyRect() { dx0 = dz0 = int.MaxValue; dx1 = dz1 = int.MinValue; }

        // rebuilt buildings and trees: bare until fresh snow falls on them (world bounds, time it came back)
        private static readonly System.Collections.Generic.List<(Bounds b, float t)> fresh = new System.Collections.Generic.List<(Bounds, float)>();

        internal static void AddFresh(Bounds b)
        {
            b.Expand(0.6f);
            fresh.Add((b, Time.time));
            MarkDirty(b);
        }

        private static float FreshSince(Vector3 p)
        {
            float t = -1e6f;
            foreach (var f in fresh) if (f.t > t && p.x >= f.b.min.x && p.x <= f.b.max.x && p.z >= f.b.min.z && p.z <= f.b.max.z) t = f.t;   // whole footprint, eave rims too
            return t;
        }

        /// <summary>
        /// The 3D snow at a point (CPU copy of the shader's rule, without slope and sun): the surface it lies on
        /// and how deep it is. False outside the map, inside houses and on roofs.
        /// </summary>
        internal static bool SnowAt(Vector3 p, out float baseY, out float depth)
        {
            baseY = 0; depth = 0;
            if (!valid || (!patch && (next >= 0 || openRow >= 0))) return false;   // a rebuild is overwriting the arrays
            int x = Mathf.FloorToInt((p.x - origin.x) / Cell), z = Mathf.FloorToInt((p.z - origin.y) / Cell);
            if (x < 0 || z < 0 || x >= N || z >= N) return false;
            int i = z * N + x;
            float top = heights[i * 4], interior = heights[i * 4 + 1], roof = heights[i * 4 + 2], t = heights[i * 4 + 3];
            float g = ground[i * 4], raw = ground[i * 4 + 2], road = ground[i * 4 + 3];
            float k = 1;
            baseY = top;
            if (interior < 0.5f && top - g > 1f && g > -1e5f) { baseY = g; k = Mathf.Clamp01(raw * 1.3f); }
            else if (roof > 0.5f) return false;
            if (t > -1e5f) k *= Mathf.Clamp01((Time.time - t) * Weather.RefillPerMin / 60f);
            if (baseY < Flood.LevelY - 0.02f) { if (!Flood.Frozen) return false; baseY = Flood.LevelY; }   // open water: no snow; ice: snow on it
            depth = Plugin.SnowDepth.Value * Weather.Depth3 * Plugin.Cov * Weather.Left * k * (road > 0 ? road : 1);
            return top > -1e5f;
        }

        internal static void Reset() { fresh.Clear(); valid = false; next = -1; openRow = -1; pendingRays = false; patch = false; dirtyFull = false; dirtyAt = -1; ClearDirtyRect(); visible.Clear(); roofs.Clear(); Roads.Reset(); }
    }
}
