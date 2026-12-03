using HarmonyLib;
using UnityEngine;

namespace LetItSnow
{
    /// <summary>
    /// A sled made from the game's raft (the one that floats on the stomach acid). On every snowy mission
    /// (not the lobby) you get the raft bottle at the start; use it to call the sled up. It rides on top of the 3D snow: fast, it glides
    /// on (little braking), speeds up downhill, does not sink in and leaves no trail. Off the snow it drags slowly.
    /// The raft's own movement reads the acid level; here a Harmony prefix replaces it with this sled motion.
    /// Local only (as the raft itself): every player gets their own.
    /// </summary>
    [HarmonyPatch]
    internal class Sled : MonoBehaviour
    {
        private class Tag : MonoBehaviour { internal float lastSnowAt = -10, lastSurface, smoothY = -1e6f; }
        private static readonly RaycastHit[] hits = new RaycastHit[16];

        private static readonly AccessTools.FieldRef<TerrainVehicleMotor, Rigidbody> Rb = AccessTools.FieldRefAccess<TerrainVehicleMotor, Rigidbody>("rb");
        private static readonly AccessTools.FieldRef<TerrainVehicleMotor, BoxCollider> Box = AccessTools.FieldRefAccess<TerrainVehicleMotor, BoxCollider>("boxCollider");
        private static readonly AccessTools.FieldRef<TerrainVehicleMotor, RaftInteraction> Interaction = AccessTools.FieldRefAccess<TerrainVehicleMotor, RaftInteraction>("interaction");
        private static readonly AccessTools.FieldRef<TerrainVehicleMotor, float> MaxSpeed = AccessTools.FieldRefAccess<TerrainVehicleMotor, float>("maxSpeed");
        private static readonly AccessTools.FieldRef<TerrainVehicleMotor, float> Accel = AccessTools.FieldRefAccess<TerrainVehicleMotor, float>("acceleration");
        private static readonly AccessTools.FieldRef<TerrainVehicleMotor, LayerMask> GroundLayer = AccessTools.FieldRefAccess<TerrainVehicleMotor, LayerMask>("groundLayer");
        private static readonly AccessTools.FieldRef<TerrainVehicleMotor, Vector3> Velocity = AccessTools.FieldRefAccess<TerrainVehicleMotor, Vector3>("horizontalVelocity");

        /// <summary>True while you ride a sled or raft: no trail, no slowdown.</summary>
        internal static bool Riding;

        private static TerrainVehicleMotor sled;
        private int scene = -1;
        private float sceneAt;
        private bool spawned;
        private PlayerDriver player;
        private float findAt = -10;

        private void Update()
        { long __pt = Perf.Now(); try {
            if (player == null && Time.unscaledTime - findAt > 2f) { findAt = Time.unscaledTime; player = FindObjectOfType<PlayerDriver>(); }
            Riding = player != null && player.controller != null && player.controller.m_PhysicsObject is TerrainVehicleMotor;
            if (sled != null) ScreenSnow.Exclude(sled);   // again after the snow forgot the level's objects (cheap: seen once)

            int sc = UnityEngine.SceneManagement.SceneManager.GetActiveScene().handle;
            if (sc != scene) { scene = sc; sceneAt = Time.time; spawned = false; }
            if (spawned || !Plugin.SledOn.Value || !(Weather.Has3D && Plugin.Cov > 0) && Flood.DepthM < 0.5) return;   // it comes once the 3D snow lies, or the water
            if (player == null || SetupManager.Instance == null || SetupManager.Instance.isLobby) return;
            if (LevelEnvironmentStomach.Instance != null && LevelEnvironmentStomach.Instance.isActiveAndEnabled) { spawned = true; return; }   // the acid level has its own rafts
            if (Time.time - sceneAt < 4f) return;   // let the level and the snow map settle
            spawned = true;
            Spawn();
        } finally { Perf.Add("Sled", __pt); } }

        // you get the game's raft bottle (as on the stomach level): use it to call the sled up, use again to put it away
        private void Spawn()
        {
            foreach (var r in FindObjectsOfType<RaftSpell>())
                if (r.owner != null && r.owner == player.inventoryDriver) { Plugin.Log.LogInfo("[Sled] you already carry the raft bottle"); return; }
            ItemProperties item = null;
            foreach (var p in Resources.FindObjectsOfTypeAll<ItemProperties>())
                if (p != null && p.spawnPrefab != null && p.spawnPrefab.GetComponentInChildren<RaftSpell>(true) != null) { item = p; break; }
            if (item == null) { Plugin.Log.LogWarning("[Sled] raft bottle item not found"); return; }
            var it = Instantiate(item.spawnPrefab, player.transform.position + Vector3.up, Quaternion.identity).GetComponent<GrabbableItem>();
            if (it == null) { Plugin.Log.LogWarning("[Sled] raft bottle has no item"); return; }
            it.OnMainInteract(player);   // straight into your hands / inventory
            Plugin.Log.LogInfo("[Sled] raft bottle given");
        }

        // a raft called up from the bottle away from the acid is our sled
        [HarmonyPostfix, HarmonyPatch(typeof(RaftSpell), "CreateRaft")]
        private static void Created(RaftSpell __instance)
        {
            var m = __instance.raft;
            if (m == null || (LevelEnvironmentStomach.Instance != null && LevelEnvironmentStomach.Instance.isActiveAndEnabled)) return;
            if (m.GetComponent<Tag>() == null) m.gameObject.AddComponent<Tag>();
            ScreenSnow.Exclude(m);
            m.name = "LetItSnow_Sled";
            sled = m;
        }

        internal static bool IsSled(Collider c) => c.GetComponentInParent<TerrainVehicleMotor>() != null;

        // our sled (and any raft away from the acid) moves here instead of the raft's acid-bound FixedUpdate
        [HarmonyPrefix, HarmonyPatch(typeof(TerrainVehicleMotor), "FixedUpdate")]
        private static bool Drive(TerrainVehicleMotor __instance)
        {
            var tag = __instance.GetComponent<Tag>();
            if (tag == null) return LevelEnvironmentStomach.Instance != null;   // a raft without acid would throw: hold it still
            try { Move(__instance, tag, Time.fixedDeltaTime); } catch (System.Exception e) { Plugin.Log.LogWarning("[Sled] " + e.Message); }
            return false;
        }

        private static readonly RaycastHit[] wallHits = new RaycastHit[16];
        private static int wallMask;

        private static bool Wall(TerrainVehicleMotor m, Vector3 from, Vector3 dir, float len, out RaycastHit best)
        {
            if (wallMask == 0) wallMask = ~LayerMask.GetMask("Player", "Giantess", "Item", "UI", "Ignore Raycast");
            best = default; float d = float.MaxValue;
            int n = Physics.SphereCastNonAlloc(from, 0.35f, dir, wallHits, len, wallMask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                var h = wallHits[i];
                if (h.distance <= 0f || h.collider.transform.IsChildOf(m.transform) || h.collider.GetComponentInParent<PlayerDriver>() != null) continue;
                if (Vector3.Angle(h.normal, Vector3.up) <= 50f) continue;
                if (h.distance < d) { d = h.distance; best = h; }
            }
            return d < float.MaxValue;
        }

        private static void Move(TerrainVehicleMotor m, Tag tag, float dt)
        {
            var rb = Rb(m);
            var box = Box(m);
            Vector3 pos = rb.position;
            float half = box != null ? Vector3.Scale(box.size, m.transform.lossyScale).y * 0.5f : 0.25f;

            // the ground under it, and the snow on top
            // (not its own collider, nor you riding on it)
            bool hit = false; RaycastHit gh = default; float best = float.MaxValue;
            int nh = Physics.RaycastNonAlloc(pos + Vector3.up * 2f, Vector3.down, hits, 30f, GroundLayer(m), QueryTriggerInteraction.Ignore);
            for (int i = 0; i < nh; i++)
            {
                var c = hits[i].collider;
                if (c.transform.IsChildOf(m.transform) || c.GetComponentInParent<PlayerDriver>() != null) continue;
                if (hits[i].distance < best) { best = hits[i].distance; gh = hits[i]; hit = true; }
            }
            float groundY = hit ? gh.point.y : -1e6f;
            Vector3 normal = hit ? gh.normal : Vector3.up;
            float surface = groundY;
            bool onSnow = false;
            if (Occlusion.SnowAt(pos, out float baseY, out float depth) && depth > 0.02f && baseY > groundY - 1.5f)
            {
                surface = Mathf.Max(groundY, baseY + depth * 1.3f);
                onSnow = true;
                tag.lastSnowAt = Time.time; tag.lastSurface = surface;
            }
            else if (Time.time - tag.lastSnowAt < 3f && Mathf.Abs(tag.lastSurface - groundY) < 1.5f)
            {
                surface = Mathf.Max(groundY, tag.lastSurface);   // the snow map is being rebuilt: keep riding on top
                onSnow = true;
            }

            // on the flood it floats: a raft again (user)
            if (Flood.LevelY > surface - 0.05f) { surface = Flood.LevelY; onSnow = true; hit = true; normal = Vector3.up; }

            // steering: hold the use key and it goes where you look (as the raft)
            var inter = Interaction(m);
            Vector3 want = Vector3.zero;
            if (inter != null && inter.InputActive && Camera.main != null)
            {
                Vector3 f = Camera.main.transform.forward; f.y = 0;
                if (f.sqrMagnitude > 1e-4f) want = f.normalized;
            }
            // it glides as on snow everywhere (bare patches, trails, under eaves too) while snow lies on the map;
            // only when it has all melted (warm air) does it drag over the bare ground (user)
            bool glide = onSnow || (Plugin.Cov > 0 && Weather.Left > 0.03f);
            float top = MaxSpeed(m) * (glide ? 1.6f : 0.5f);
            float brake = glide ? 0.6f : 8f;
            Vector3 v = Velocity(m); v.y = 0;
            bool ridden = m.IsPlayerOnRaft();
            if (!ridden) v = Vector3.MoveTowards(v, Vector3.zero, 25f * dt);   // nobody on it: it stops, it does not slide away (user)
            else if (want != Vector3.zero) v = Vector3.MoveTowards(v, want * top, Accel(m) * (glide ? 0.6f : 1f) * dt);
            else v = Vector3.MoveTowards(v, Vector3.zero, brake * dt);
            // downhill on snow it speeds up by itself
            if (glide && hit && ridden)
            {
                Vector3 down = Vector3.ProjectOnPlane(Vector3.down, normal); down.y = 0;
                v += down * 9.81f * 0.8f * dt;
            }
            if (v.magnitude > top * 1.5f) v = Vector3.MoveTowards(v, v.normalized * top * 1.5f, 20f * dt);

            // walls and steep slopes in front: bounce back
            // any solid thing counts (walls, fences, houses are not on the raft's ground layer)
            if (v.sqrMagnitude > 0.01f && Wall(m, pos + Vector3.up * 0.7f, v.normalized, 1.0f + v.magnitude * dt, out var wh))
            {
                Vector3 n = wh.normal; n.y = 0; n.Normalize();
                v = Vector3.Reflect(v, n) * 0.4f;
            }

            pos += v * dt;
            float targetY = surface + half;
            // smooth the surface it follows (cells step), never below the snow
            tag.smoothY = tag.smoothY < -1e5f || Mathf.Abs(tag.smoothY - targetY) > 3f ? targetY : Mathf.Lerp(tag.smoothY, targetY, 1f - Mathf.Exp(-10f * dt));
            float follow = Mathf.Max(tag.smoothY, targetY - 0.05f);
            if (!hit && !onSnow) pos.y -= 12f * dt;
            else if (pos.y > follow + 0.3f) pos.y = Mathf.Max(follow, pos.y - 9f * dt);   // a real drop: fall onto it
            else pos.y = follow;

            Vector3 face = v.sqrMagnitude > 0.05f ? v.normalized : Vector3.ProjectOnPlane(m.transform.forward, Vector3.up).normalized;
            if (face.sqrMagnitude < 1e-4f) face = Vector3.forward;
            Vector3 up = Vector3.Slerp(Vector3.up, normal, 0.7f);
            Quaternion rot = Quaternion.Slerp(rb.rotation, Quaternion.LookRotation(Vector3.ProjectOnPlane(face, up), up), 1f - Mathf.Exp(-8f * dt));

            rb.MovePosition(pos);
            rb.MoveRotation(rot);
            Velocity(m) = v;
        }
    }
}
