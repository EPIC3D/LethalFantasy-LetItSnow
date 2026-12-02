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
            if (__state && !__instance.enabled) Dirty(__instance.gameObject);   // a tree: the ground under it keeps its snow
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
        {
            try
            {
                var b = __instance.humanBodyBones;
                if (b == UnityEngine.HumanBodyBones.LeftFoot || b == UnityEngine.HumanBodyBones.RightFoot ||
                    b == UnityEngine.HumanBodyBones.LeftToes || b == UnityEngine.HumanBodyBones.RightToes)
                    Prints.Step(__instance);
            }
            catch (System.Exception e) { Plugin.Log.LogWarning("[Prints] " + e.Message); }
        }

        [HarmonyPostfix, HarmonyPatch(typeof(CacheRendererParent), nameof(CacheRendererParent.Setup))]
        private static void DebrisShown(CacheRendererParent __instance) => ScreenSnow.AddDebris(__instance);

        [HarmonyPostfix, HarmonyPatch(typeof(DestructibleParent), nameof(DestructibleParent.Restore))]
        private static void Restored(DestructibleParent __instance) => Fresh(__instance.gameObject);

        [HarmonyPostfix, HarmonyPatch(typeof(DestructibleCreateCacheItem), nameof(DestructibleCreateCacheItem.RepairToCacheValues))]
        private static void Repaired(DestructibleCreateCacheItem __instance)
            => Fresh(__instance.targetGameObject != null ? __instance.targetGameObject : __instance.gameObject);

        /// <summary>Came back without snow on it: remember where.</summary>
        private static void Dirty(UnityEngine.GameObject go)
        {
            bool any = false;
            var b = new UnityEngine.Bounds();
            foreach (var r in go.GetComponentsInChildren<UnityEngine.Renderer>(true))
            {
                if (r is UnityEngine.ParticleSystemRenderer) continue;
                if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
            }
            if (any && !Area.Counts(b.center)) return;   // beyond the walls: the map does not care
            if (any) Occlusion.MarkDirty(b); else Occlusion.MarkDirty();
        }

        private static void Fresh(UnityEngine.GameObject go)
        {
            bool any = false;
            var b = new UnityEngine.Bounds();
            foreach (var r in go.GetComponentsInChildren<UnityEngine.Renderer>(true))
            {
                if (r is UnityEngine.ParticleSystemRenderer) continue;
                if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
            }
            RoofMap.MarkDirty();
            if (any && !Area.Counts(b.center)) return;
            if (any) Occlusion.AddFresh(b); else Occlusion.MarkDirty();
        }
    }
}
