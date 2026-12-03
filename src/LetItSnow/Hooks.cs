using HarmonyLib;

namespace LetItSnow
{
    /// <summary>Buildings and trees that collapse or come back change what the sky sees: rebuild the map.</summary>
    [HarmonyPatch]
    internal static class Hooks
    {
        // A collapsed building leaves its footprint bare (it was under the roof): measured before it vanishes.
        [HarmonyPrefix, HarmonyPatch(typeof(DestructibleBuilding), nameof(DestructibleBuilding.ApplyForce))]
        private static void BuildingHitPre(DestructibleBuilding __instance, out bool __state) => __state = __instance.gameObject.activeSelf;

        [HarmonyPostfix, HarmonyPatch(typeof(DestructibleBuilding), nameof(DestructibleBuilding.ApplyForce))]
        private static void BuildingHit(DestructibleBuilding __instance, bool __state)
        {
            if (__state && !__instance.gameObject.activeSelf) Fresh(__instance.gameObject);
        }

        [HarmonyPrefix, HarmonyPatch(typeof(DestructibleCreateCacheItem), nameof(DestructibleCreateCacheItem.ApplyForce))]
        private static void ItemHitPre(DestructibleCreateCacheItem __instance, out bool __state) => __state = __instance.enabled;

        [HarmonyPostfix, HarmonyPatch(typeof(DestructibleCreateCacheItem), nameof(DestructibleCreateCacheItem.ApplyForce))]
        private static void ItemHit(DestructibleCreateCacheItem __instance, bool __state)
        {
            if (!__state || __instance.enabled) return;
            Dirty(__instance.gameObject);   // a tree: the ground under it keeps its snow
            // a roof taken off on its own (the shrink house lifts its roof): the roof snow map is redrawn too
            if (__instance.name.IndexOf("Roof", System.StringComparison.OrdinalIgnoreCase) >= 0) RoofMap.MarkDirty();
        }

        // your steps in the snow: one of the game's own step sounds (crunchy grass by default)
        [HarmonyPostfix, HarmonyPatch(typeof(PlayerSourceController), nameof(PlayerSourceController.GetFootstepSoundType))]
        private static void SnowStep(PlayerSourceController __instance, ref SoundType __result)
        {
            if (!SnowWalk.InSnow || Plugin.SnowStep.Value == SnowStepSound.GameDefault) return;
            var me = PlayerDriver.LocalPlayer;
            if (me == null || me.controller != __instance) return;
            __result = (SoundType)(int)Plugin.SnowStep.Value;
        }

        // grass and small plants are under the snow
        [HarmonyPrefix, HarmonyPatch(typeof(GrassRenderer), nameof(GrassRenderer.UpdateRender))]
        private static bool Grass() => !(Plugin.HideGrass.Value && Plugin.Cov > 0);

        // her steps press footprints into the snow (feet only; hands and knees have impacts too)
        [HarmonyPostfix, HarmonyPatch(typeof(Armature), nameof(Armature.PlayFootstepImpactSound))]
        private static void StepLanded(Armature __instance)
        { long __pt = Perf.Now(); try {
            try
            {
                var b = __instance.humanBodyBones;
                if (b == UnityEngine.HumanBodyBones.LeftFoot || b == UnityEngine.HumanBodyBones.RightFoot ||
                    b == UnityEngine.HumanBodyBones.LeftToes || b == UnityEngine.HumanBodyBones.RightToes)
                    Prints.Step(__instance);
            }
            catch (System.Exception e) { Plugin.Log.LogWarning("[Prints] " + e.Message); }
        } finally { Perf.Add("HerStep", __pt); } }

        [HarmonyPostfix, HarmonyPatch(typeof(CacheRendererParent), nameof(CacheRendererParent.Setup))]
        private static void DebrisShown(CacheRendererParent __instance) => ScreenSnow.AddDebris(__instance);

        [HarmonyPostfix, HarmonyPatch(typeof(DestructibleParent), nameof(DestructibleParent.Restore))]
        private static void Restored(DestructibleParent __instance) => Fresh(__instance.gameObject);

        [HarmonyPostfix, HarmonyPatch(typeof(DestructibleCreateCacheItem), nameof(DestructibleCreateCacheItem.RepairToCacheValues))]
        private static void Repaired(DestructibleCreateCacheItem __instance)
            => Fresh(__instance.targetGameObject != null ? __instance.targetGameObject : __instance.gameObject);

        /// <summary>Came back without snow on it: remember where.</summary>
        private static void Dirty(UnityEngine.GameObject go)
        { long __pt = Perf.Now(); try {
            if (Plugin.Cov <= 0) return;   // no snow: nothing to redo (these run for every hit object of a step)
            // the whole object's bounds (all its parts; a reused list, no array per hit)
            bool any = BoundsOf(go, out var b);
            if (any) b.Expand(1f);
            if (any && !Area.Counts(b.center)) return;   // beyond the walls: the map does not care
            if (any) Occlusion.MarkDirty(b); else Occlusion.MarkDirty();
        } finally { Perf.Add("HooksDirty", __pt); } }

        private static void Fresh(UnityEngine.GameObject go)
        { long __pt = Perf.Now(); try {
            if (Plugin.Cov <= 0) return;   // no snow: nothing to redo (these run for every hit object of a step)
            RoofMap.MarkDirty();
            if (UnityEngine.Time.timeSinceLevelLoad < 15f) return;   // the level setting itself up, not a rebuild
            // the whole object's bounds (all its parts; a reused list, no array per hit)
            bool any = BoundsOf(go, out var b);
            if (any) b.Expand(1f);
            if (any && !Area.Counts(b.center)) return;
            if (any) Occlusion.MarkDirty(b); else Occlusion.MarkDirty();   // re-check, never punch a bare hole
        } finally { Perf.Add("HooksFresh", __pt); } }

        private static readonly System.Collections.Generic.List<UnityEngine.MeshRenderer> parts = new System.Collections.Generic.List<UnityEngine.MeshRenderer>();
        // a step hits dozens of objects: each one's bounds are worked out once and remembered (they do not move)
        private static readonly System.Collections.Generic.Dictionary<int, (bool any, UnityEngine.Bounds b)> boundsCache = new System.Collections.Generic.Dictionary<int, (bool, UnityEngine.Bounds)>();
        internal static void ClearCache() => boundsCache.Clear();
        private static bool BoundsOf(UnityEngine.GameObject go, out UnityEngine.Bounds b)
        {
            int id = go.GetInstanceID();
            if (boundsCache.TryGetValue(id, out var c)) { b = c.b; return c.any; }
            bool any = Measure(go, out b);
            if (any) boundsCache[id] = (any, b);   // a hidden object measures empty: try again next time
            return any;
        }
        private static bool Measure(UnityEngine.GameObject go, out UnityEngine.Bounds b)
        {
            b = new UnityEngine.Bounds(); bool any = false;
            go.GetComponentsInChildren(true, parts);
            foreach (var r in parts)
            {
                var rb = r.bounds;
                if (rb.size.sqrMagnitude < 1e-6f) continue;   // inactive part with no bounds
                if (!any) { b = rb; any = true; } else b.Encapsulate(rb);
            }
            parts.Clear();
            if (any && b.size.x > 200f) any = false;   // something map-sized: let the full rebuild handle it
            return any;
        }
    }
}
