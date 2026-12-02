using UnityEngine;

namespace LetItSnow
{
    /// <summary>
    /// Her footprints: each step (the game's own footstep event) presses an oval into the snow, sized and
    /// turned like her foot. They stay bare until fresh snow fills them (Snowfall). Newest 32 kept, sent to the shader.
    /// </summary>
    internal static class Prints
    {
        private static int used;   // her step slots filled so far
        private const int Max = 96, Hers = 32, Trails = 64;   // 0-31 her footprints, 32-63 your trail, 64-95 her body now
        private static readonly Vector4[] posT = new Vector4[Max];   // world x, y, z, time pressed
        private static readonly Vector4[] shape = new Vector4[Max];  // forward x, z, half length, half width
        private static int next;
        private static readonly int PosId = Shader.PropertyToID("_PrintPos"), ShapeId = Shader.PropertyToID("_PrintShape");

        static Prints() { Reset(); }

        internal static void Step(Armature a)
        {
            var anim = a.giantess != null ? a.giantess.animator : null;
            if (anim == null || !anim.isHuman) return;
            bool left = a.humanBodyBones == HumanBodyBones.LeftFoot || a.humanBodyBones == HumanBodyBones.LeftToes;
            var foot = anim.GetBoneTransform(left ? HumanBodyBones.LeftFoot : HumanBodyBones.RightFoot);
            var toes = anim.GetBoneTransform(left ? HumanBodyBones.LeftToes : HumanBodyBones.RightToes);
            if (foot == null || toes == null) return;
            Vector3 f = foot.position, t = toes.position;
            if (!Area.Counts(f)) return;   // beyond the walls or far from you: nothing
            Vector3 fwd = t - f; fwd.y = 0;
            float d = fwd.magnitude;
            if (d < 1e-4f) return;
            fwd /= d;
            // ankle to toe base is about 60 % of the foot; the heel sits a little behind the ankle
            float halfLen = d * 0.85f, halfWid = halfLen * 0.4f;
            Vector3 centre = f + fwd * (d * 0.35f);
            float y = Physics.Raycast(centre + Vector3.up * halfLen, Vector3.down, out var hit, halfLen * 4,
                ~LayerMask.GetMask("Player", "Giantess", "Item"), QueryTriggerInteraction.Ignore) ? hit.point.y : Mathf.Min(f.y, t.y);
            posT[next] = new Vector4(centre.x, y, centre.z, Time.time);
            shape[next] = new Vector4(fwd.x, fwd.z, halfLen, halfWid);
            next = (next + 1) % Hers;
            if (used < Hers) used++;
        }

        // Your trail: painted into a world-space map (512² cells of 0.25 units around you) that stores when each
        // spot was trodden. It stays until fresh snow fills it (Snowfall) - no slot that gets reused, no fast regrowth.
        // Uploaded to the GPU at most twice a second.
        private const int TN = 512;
        private const float TCell = 0.25f;
        private static readonly float[] trail = new float[TN * TN];
        private static Texture2D trailTex;
        private static Vector2 trailOrigin;
        private static bool trailValid, trailDirty;
        private static float trailSentAt;
        private static Vector3 lastTrail = new Vector3(0, -1e6f, 0);
        private static PlayerDriver player;
        private static float playerAt = -10;
        private static readonly int TrailId = Shader.PropertyToID("_SnowTrail"), TrailRectId = Shader.PropertyToID("_SnowTrailRect");

        private static void Trail()
        {
            if (trailTex == null)
            {
                trailTex = new Texture2D(TN, TN, TextureFormat.RFloat, false, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.HideAndDontSave };
                ClearTrail();
            }
            if (player == null && Time.unscaledTime - playerAt > 2f) { playerAt = Time.unscaledTime; player = Object.FindObjectOfType<PlayerDriver>(); }
            if (player != null && !SnowWalk.OnTop && !Sled.Riding) Tread(player.transform.position, Mathf.Max(0.05f, player.transform.lossyScale.y));
            else lastTrail = new Vector3(0, -1e6f, 0);
            if (trailDirty && Time.unscaledTime - trailSentAt > 1f)
            {
                trailSentAt = Time.unscaledTime; trailDirty = false;
                trailTex.SetPixelData(trail, 0);
                trailTex.Apply(false);
            }
            Shader.SetGlobalTexture(TrailId, trailTex);
            Shader.SetGlobalVector(TrailRectId, new Vector4(trailOrigin.x, trailOrigin.y, TN * TCell, trailValid ? 1 : 0));
        }

        private static void ClearTrail()
        {
            for (int i = 0; i < trail.Length; i++) trail[i] = -1e6f;
            trailDirty = true;
        }

        private static void Tread(Vector3 pos, float size)
        {
            // keep the map centred on you: move its contents by whole cells when you wander off
            float half = TN * TCell / 2;
            Vector2 want = new Vector2(Mathf.Floor((pos.x - half) / TCell) * TCell, Mathf.Floor((pos.z - half) / TCell) * TCell);
            if (!trailValid) { trailOrigin = want; trailValid = true; ClearTrail(); }
            else if ((want - trailOrigin).magnitude > half / 2) Shift(want);

            Vector3 d = pos - lastTrail; d.y = 0;
            if (lastTrail.y < -1e5f || Mathf.Abs(pos.y - lastTrail.y) > 2f * size) { lastTrail = pos; return; }
            if (d.magnitude < 0.1f * size) return;
            // stamp circles along the way since the last stamp
            float r = 0.35f * size;
            int steps = Mathf.CeilToInt(d.magnitude / (r * 0.5f));
            for (int k = 1; k <= steps; k++) Stamp(Vector3.Lerp(lastTrail, pos, (float)k / steps), r);
            lastTrail = pos;
        }

        internal static void Stamp(Vector3 p, float r, bool her = false)
        {
            int cx = Mathf.FloorToInt((p.x - trailOrigin.x) / TCell), cz = Mathf.FloorToInt((p.z - trailOrigin.y) / TCell);
            int rc = Mathf.CeilToInt(r / TCell);
            float now = Time.time;
            for (int z = cz - rc; z <= cz + rc; z++)
                for (int x = cx - rc; x <= cx + rc; x++)
                {
                    if (x < 0 || z < 0 || x >= TN || z >= TN) continue;
                    float dx = (x + 0.5f) * TCell + trailOrigin.x - p.x, dz = (z + 0.5f) * TCell + trailOrigin.y - p.z;
                    if (dx * dx + dz * dz > r * r) continue;
                    int k = z * TN + x;
                    if (her) trail[k] = now + 1e6f;                  // her body: pushed away completely
                    else if (trail[k] < 5e5f) trail[k] = now;        // your path never undoes her press
                }
            trailDirty = true;
        }

        private static readonly float[] shiftBuf = new float[TN * TN];

        private static void Shift(Vector2 want)
        {
            int ox = Mathf.RoundToInt((want.x - trailOrigin.x) / TCell), oz = Mathf.RoundToInt((want.y - trailOrigin.y) / TCell);
            for (int z = 0; z < TN; z++)
                for (int x = 0; x < TN; x++)
                {
                    int sx = x + ox, sz = z + oz;
                    shiftBuf[z * TN + x] = sx >= 0 && sz >= 0 && sx < TN && sz < TN ? trail[sz * TN + sx] : -1e6f;
                }
            System.Array.Copy(shiftBuf, trail, trail.Length);
            trailOrigin = want;
            trailDirty = true;
        }

        /// <summary>On your own trodden path (no slowdown there).</summary>
        internal static bool OnTrail(Vector3 p)
        {
            if (!trailValid) return false;
            int x = Mathf.FloorToInt((p.x - trailOrigin.x) / TCell), z = Mathf.FloorToInt((p.z - trailOrigin.y) / TCell);
            if (x < 0 || z < 0 || x >= TN || z >= TN) return false;
            float t = trail[z * TN + x];
            if (t > 5e5f) t -= 1e6f;   // her press
            // trodden before this frame's stamp (a moment ago), and not snowed over yet
            return t > -1e5f && Time.time - t > 0.3f && (Time.time - t) * Weather.RefillPerMin / 60f < 1f;
        }

        // Where her body rests on the ground right now (sitting, kneeling, lying, standing feet): the snow is
        // pushed away under it, every frame, even without a step event (the lobby twins sit from the start).
        private static Giantess[] giants = new Giantess[0];
        private static float giantsAt = -10;
        private static readonly (HumanBodyBones bone, float r)[] Contacts =
        {
            (HumanBodyBones.Hips, 1.6f), (HumanBodyBones.LeftUpperLeg, 1.0f), (HumanBodyBones.RightUpperLeg, 1.0f),
            (HumanBodyBones.LeftLowerLeg, 0.8f), (HumanBodyBones.RightLowerLeg, 0.8f),
            (HumanBodyBones.LeftFoot, 0.7f), (HumanBodyBones.RightFoot, 0.7f),
            (HumanBodyBones.LeftToes, 0.6f), (HumanBodyBones.RightToes, 0.6f),
            (HumanBodyBones.LeftHand, 0.5f), (HumanBodyBones.RightHand, 0.5f),
            (HumanBodyBones.Chest, 1.4f), (HumanBodyBones.Head, 0.9f),
        };

        private static float bodyAt = -10;
        private static int bodyMask;
        private static int BodyMask => bodyMask != 0 ? bodyMask : (bodyMask = ~LayerMask.GetMask("Player", "Giantess", "Item"));

        private static void Body()
        {
            if (Time.unscaledTime - giantsAt > 10f || (giants.Length == 0 && Time.unscaledTime - giantsAt > 2f)) { giantsAt = Time.unscaledTime; giants = Object.FindObjectsOfType<Giantess>(); }
            if (Time.unscaledTime - bodyAt < 0.25f || !trailValid) return;   // four times a second is plenty
            bodyAt = Time.unscaledTime;
            int mask = BodyMask;
            bool lobby = SetupManager.Instance != null && SetupManager.Instance.isLobby;
            foreach (var g in giants)
            {
                var anim = g != null ? g.animator : null;
                if (anim == null || !anim.isHuman || !g.gameObject.activeInHierarchy) continue;
                var foot = anim.GetBoneTransform(HumanBodyBones.LeftFoot);
                var toes = anim.GetBoneTransform(HumanBodyBones.LeftToes);
                if (foot == null || toes == null) continue;
                float unit = Vector3.Distance(foot.position, toes.position) * 1.4f;   // ~ half a foot length: her size
                foreach (var (bone, rel) in Contacts)
                {
                    if (!lobby && bone != HumanBodyBones.LeftFoot && bone != HumanBodyBones.RightFoot && bone != HumanBodyBones.LeftToes && bone != HumanBodyBones.RightToes) continue;   // missions: soles only (user)
                    var t = anim.GetBoneTransform(bone);
                    if (t == null) continue;
                    float r = rel * unit;
                    Vector3 p = t.position;
                    if (!Area.Counts(p)) continue;
                    if (!Physics.Raycast(p + Vector3.up * r, Vector3.down, out var hit, r * 3f, mask, QueryTriggerInteraction.Ignore)) continue;
                    if (p.y - hit.point.y > r) continue;   // not touching the ground
                    Stamp(p, r, true);   // stays pushed away until fresh snow falls
                }
            }
        }

        internal static void Upload()
        {
            Trail();
            Body();
            Shader.SetGlobalVectorArray(PosId, posT);
            Shader.SetGlobalFloat("_PrintCount", used);
            Shader.SetGlobalVectorArray(ShapeId, shape);
        }

        internal static void Reset()
        {
            next = 0; used = 0; lastTrail = new Vector3(0, -1e6f, 0); player = null; trailValid = false;
            for (int i = 0; i < Max; i++) { posT[i] = new Vector4(0, -1e6f, 0, -1e6f); shape[i] = new Vector4(1, 0, 1, 1); }
        }
    }
}
