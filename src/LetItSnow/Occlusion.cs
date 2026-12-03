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
        private const double BudgetMs = 0.8;   // per frame: raycasts and openness spread so moving never stutters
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
        private static Texture2D tex2, coverTex;   // coverTex: the fading snow cover alone, half floats (4x smaller to upload)
        private static float[] ground = new float[N * N * 4];
        private static float blowInBuilt = -1;

        private static readonly int OccTex = Shader.PropertyToID("_SnowOcc"), OccRect = Shader.PropertyToID("_SnowOccRect"),
            OccGround = Shader.PropertyToID("_SnowGround"), CoverId = Shader.PropertyToID("_SnowCover");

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
        { long __pt = Perf.Now(); try {
            if (tex == null)
            {
                floorLayer = LayerMask.NameToLayer("HouseFloor");
                ceilingLayer = LayerMask.NameToLayer("Ceilings");
                tex = new Texture2D(N, N, TextureFormat.RGBAFloat, false, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.HideAndDontSave };
                tex2 = new Texture2D(N, N, TextureFormat.RGBAFloat, false, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.HideAndDontSave };
                coverTex = new Texture2D(N, N, TextureFormat.RGHalf, false, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.HideAndDontSave };
                mask = ~LayerMask.GetMask("Player", "Giantess", "Item", "UI", "Map", "Ignore Raycast");
            }
            float half = N * Cell / 2;
            Vector2 want = new Vector2(Mathf.Floor((cam.x - half) / Cell) * Cell, Mathf.Floor((cam.z - half) / Cell) * Cell);
            if (next < 0 && openRow < 0)
            {
                if (!valid || (want - origin).magnitude > half / 2 || (dirtyAt > 0 && Time.time > dirtyAt && dirtyFull))
                { dirtyAt = -1; dirtyFull = false; ClearDirtyRect(); patch = false; rx0 = 0; rz0 = 0; rx1 = N; rz1 = N; buildOrigin = want; next = 0; }
                else if (TakeRect(out var dr))
                {
                    // only the cells where something collapsed or came back (and their blow-in ring below)
                    patch = true; rx0 = dr.x0; rz0 = dr.z0; rx1 = dr.x1; rz1 = dr.z1;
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
                    openRow = patch ? Mathf.Max(0, rz0 - ring) : 0; openEnd = patch ? Mathf.Min(N, rz1 + ring) : N; settleZ0 = openRow;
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
                    if (pendingRays) { bool moved = !valid || buildOrigin != origin; origin = buildOrigin; Settle(moved, settleZ0, openEnd); tex.SetPixelData(stableH, 0); tex.Apply(false); valid = true; builtAt = Time.time; pendingRays = false; }
                    else for (int i = 0; i < N * N; i++) { stableG[i * 4 + 1] = ground[i * 4 + 1]; stableG[i * 4 + 2] = ground[i * 4 + 2]; }   // openness redone only: just those channels
                    StartFade();
                    openRow = -1;
                }
            }
            if (fading) FadeStep();
            // level start: things are still loading and the map gets rebuilt a few times - the snow waits until the
            // map has been quiet for 2 s, then fades in over 3 s instead of blinking through every rebuild
            if (!Plugin.UseOcclusion.Value) Warmup = 1f;
            if (Warmup < 1f)
            {
                bool busy = !valid || next >= 0 || openRow >= 0 || dirtyAt > 0 || rects.Count > 0;
                if (busy && Time.time - resetAt < 12f) quietSince = Time.time;   // never waits more than ~12 s
                else if (Time.time - quietSince > 2f) Warmup = Mathf.Min(1f, Warmup + Time.deltaTime / 3f);
            }
            Shader.SetGlobalTexture(OccTex, tex);
            Shader.SetGlobalTexture(OccGround, tex2);
            Shader.SetGlobalTexture(CoverId, coverTex);
            Shader.SetGlobalFloat("_SnowNow", Time.time);
            Shader.SetGlobalVector(OccRect, new Vector4(origin.x, origin.y, N * Cell, valid && Plugin.UseOcclusion.Value ? 1 : 0));
        } finally { Perf.Add("Occlusion", __pt); } }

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
            // checked live, not cached: a standing piece becomes flying debris when she breaks it
            var rb = c.attachedRigidbody;
            if (rb != null && !rb.isKinematic && !ScreenSnow.IsTree(c.transform)) return false;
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
            AddRect(x0, z0, x1, z1, Time.time + 0.5f);
        }

        private static bool dirtyFull, patch;
        // Each collapse keeps its own small area (two houses at opposite ends are not one map-wide box);
        // areas that overlap or touch are merged. Worked off one after another, each after its short delay.
        private struct Rect4 { public int x0, z0, x1, z1; public float due; }
        private static readonly System.Collections.Generic.List<Rect4> rects = new System.Collections.Generic.List<Rect4>();
        private static void AddRect(int x0, int z0, int x1, int z1, float due)
        {
            for (int i = 0; i < rects.Count; i++)
            {
                var r = rects[i];
                if (x0 <= r.x1 + 2 && x1 >= r.x0 - 2 && z0 <= r.z1 + 2 && z1 >= r.z0 - 2)
                {
                    r.x0 = Mathf.Min(r.x0, x0); r.z0 = Mathf.Min(r.z0, z0); r.x1 = Mathf.Max(r.x1, x1); r.z1 = Mathf.Max(r.z1, z1);
                    r.due = Mathf.Max(r.due, due);
                    rects[i] = r;
                    return;
                }
            }
            rects.Add(new Rect4 { x0 = x0, z0 = z0, x1 = x1, z1 = z1, due = due });
        }
        private static bool TakeRect(out Rect4 r)
        {
            for (int i = 0; i < rects.Count; i++)
                if (rects[i].due <= Time.time) { r = rects[i]; rects.RemoveAt(i); return true; }
            r = default;
            return false;
        }
        private static int rx0, rz0, rx1 = N, rz1 = N, openEnd = N;
        private static void ClearDirtyRect() => rects.Clear();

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

        // Like a car's dusk sensor that does not switch the lights off for one oncoming car: a cell only takes a
        // new value once two builds in a row agree on it. A one-off different hit (debris flying through, a
        // body in the way for a moment) is ignored; a real change is checked once more ~1 s later and then taken.
        private static readonly float[] stableH = new float[N * N * 4], stableG = new float[N * N * 4];
        private static readonly float[] rawH = new float[N * N * 4], rawG = new float[N * N * 4];
        private const float Tol = 0.15f;
        private static int confirmTries, settleZ0;
        private static void Settle(bool all, int z0, int z1)
        {
            // only the rows this build touched (a patch and its blow-in ring); direct float copies, no per-cell calls
            bool wait = false; int wx0 = N, wz0 = N, wx1 = 0, wz1 = 0;
            if (all) { z0 = 0; z1 = N; }
            for (int z = z0; z < z1; z++)
                for (int x = 0; x < N; x++)
                {
                    int j = (z * N + x) * 4;
                    float h = heights[j], g0 = ground[j], g1 = ground[j + 1];
                    bool keep = all
                        || (Mathf.Abs(h - stableH[j]) <= Tol && Mathf.Abs(g0 - stableG[j]) <= Tol && Mathf.Abs(g1 - stableG[j + 1]) <= Tol)
                        || (Mathf.Abs(h - rawH[j]) <= Tol && Mathf.Abs(g0 - rawG[j]) <= Tol && Mathf.Abs(g1 - rawG[j + 1]) <= Tol);
                    if (keep)
                    {
                        stableH[j] = h; stableH[j + 1] = heights[j + 1]; stableH[j + 2] = heights[j + 2]; stableH[j + 3] = heights[j + 3];
                        stableG[j] = g0; stableG[j + 1] = g1; stableG[j + 2] = ground[j + 2]; stableG[j + 3] = ground[j + 3];
                    }
                    else
                    {
                        wait = true;
                        if (x < wx0) wx0 = x;
                        if (z < wz0) wz0 = z;
                        if (x + 1 > wx1) wx1 = x + 1;
                        if (z + 1 > wz1) wz1 = z + 1;
                    }
                }
            System.Array.Copy(heights, z0 * N * 4, rawH, z0 * N * 4, (z1 - z0) * N * 4);
            System.Array.Copy(ground, z0 * N * 4, rawG, z0 * N * 4, (z1 - z0) * N * 4);
            if (wait && confirmTries < 2)
            {
                // look again in a moment; if it says the same twice, it is real (at most two extra looks)
                confirmTries++;
                AddRect(wx0, wz0, wx1, wz1, Time.time + 1f);
            }
            else confirmTries = 0;
        }

        // The snow cover (openness channels of the ground map) never pops: after a rebuild it moves to the new
        // values over a few seconds, so snow that comes or goes fades instead of square blocks blinking.
        // Stepped 10 times a second (one texture upload per step), not every frame.
        private const float FadeSeconds = 6f, FadeEvery = 0.1f;
        private static readonly float[] shown = new float[N * N * 2], oldShown = new float[N * N * 2];
        private static readonly ushort[] upload = new ushort[N * N * 2];
        private static bool fading, shownValid;
        private static float fadeAt;
        private static Vector2 shownOrigin;

        // the cover softened over the neighbourhood (about 4 m): a bare area thins the snow around it gradually.
        // Box blur with running sums (the cost does not grow with the radius).
        private const int BlurR = 4;
        private static readonly float[] target = new float[N * N * 2], tmp = new float[N * N * 2];
        private static void BlurTarget()
        {
            for (int z = 0; z < N; z++)   // along x: stableG -> tmp
                for (int c = 0; c < 2; c++)
                {
                    float sum = 0; int n = 0;
                    for (int x = 0; x < BlurR; x++) { sum += stableG[(z * N + x) * 4 + 1 + c]; n++; }
                    for (int x = 0; x < N; x++)
                    {
                        int add = x + BlurR, rem = x - BlurR - 1;
                        if (add < N) { sum += stableG[(z * N + add) * 4 + 1 + c]; n++; }
                        if (rem >= 0) { sum -= stableG[(z * N + rem) * 4 + 1 + c]; n--; }
                        tmp[(z * N + x) * 2 + c] = sum / n;
                    }
                }
            for (int x = 0; x < N; x++)   // along z: tmp -> target, never more than the cell itself allows
                for (int c = 0; c < 2; c++)
                {
                    float sum = 0; int n = 0;
                    for (int z = 0; z < BlurR; z++) { sum += tmp[(z * N + x) * 2 + c]; n++; }
                    for (int z = 0; z < N; z++)
                    {
                        int add = z + BlurR, rem = z - BlurR - 1;
                        if (add < N) { sum += tmp[(add * N + x) * 2 + c]; n++; }
                        if (rem >= 0) { sum -= tmp[(rem * N + x) * 2 + c]; n--; }
                        int i = z * N + x;
                        target[i * 2 + c] = Mathf.Min(stableG[i * 4 + 1 + c], sum / n);
                    }
                }
        }

        private static void StartFade()
        {
            BlurTarget();
            tex2.SetPixelData(stableG, 0); tex2.Apply(false);   // heights and roads straight away (once per build); the cover fades below
            if (!shownValid)
            {
                System.Array.Copy(target, shown, shown.Length);
                shownValid = true; shownOrigin = origin;
            }
            else if (shownOrigin != origin)
            {
                // the map moved with you: shift what is shown by whole cells; cells new to the map start at their value
                int ox = Mathf.RoundToInt((origin.x - shownOrigin.x) / Cell), oz = Mathf.RoundToInt((origin.y - shownOrigin.y) / Cell);
                System.Array.Copy(shown, oldShown, shown.Length);
                for (int z = 0; z < N; z++)
                    for (int x = 0; x < N; x++)
                    {
                        int sx = x + ox, sz = z + oz, i = z * N + x;
                        if (sx >= 0 && sx < N && sz >= 0 && sz < N) { int j = sz * N + sx; shown[i * 2] = oldShown[j * 2]; shown[i * 2 + 1] = oldShown[j * 2 + 1]; }
                        else { shown[i * 2] = target[i * 2]; shown[i * 2 + 1] = target[i * 2 + 1]; }
                    }
                shownOrigin = origin;
            }
            fading = true; fadeAt = -1;
            FadeStep();
        }

        private static void FadeStep()
        {
            float now = Time.time;
            if (fadeAt >= 0 && now - fadeAt < FadeEvery) return;
            float step = (fadeAt < 0 ? Time.deltaTime : now - fadeAt) / FadeSeconds;
            fadeAt = now;
            bool moving = false;
            for (int i = 0; i < N * N; i++)
            {
                int i2 = i * 2;
                float t0 = target[i2], v0 = shown[i2], t1 = target[i2 + 1], v1 = shown[i2 + 1];
                if (v0 != t0) { v0 = Mathf.MoveTowards(v0, t0, step); shown[i2] = v0; if (v0 != t0) moving = true; }
                if (v1 != t1) { v1 = Mathf.MoveTowards(v1, t1, step); shown[i2 + 1] = v1; if (v1 != t1) moving = true; }
                upload[i2] = Mathf.FloatToHalf(v0); upload[i2 + 1] = Mathf.FloatToHalf(v1);
            }
            coverTex.SetPixelData(upload, 0); coverTex.Apply(false);
            fading = moving;
        }

        internal static float Warmup;
        /// <summary>Back out of the shrink house: the snow fades in again over 3 s.</summary>
        internal static void Resume() { Warmup = 0; quietSince = Time.time - 3f; }
        private static float quietSince, resetAt;
        internal static void Reset() { Warmup = 0; quietSince = resetAt = Time.time; shownValid = false; fading = false; fresh.Clear(); valid = false; next = -1; openRow = -1; pendingRays = false; patch = false; dirtyFull = false; dirtyAt = -1; ClearDirtyRect(); visible.Clear(); roofs.Clear(); Roads.Reset(); }
    }
}
