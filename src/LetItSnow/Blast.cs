using HarmonyLib;
using UnityEngine;

namespace LetItSnow
{
    /// <summary>Fireballs and trap explosions melt a crater into the snow (both the cover and the 3D layer).
    /// Hooked on the game's wind impact, which every blast makes; her footsteps make one too and are skipped.</summary>
    [HarmonyPatch]
    internal static class Blast
    {
        private static bool step;

        [HarmonyPrefix, HarmonyPatch(typeof(FootType), nameof(FootType.ProcessWindImpact))]
        private static void StepIn() { step = true; }
        [HarmonyFinalizer, HarmonyPatch(typeof(FootType), nameof(FootType.ProcessWindImpact))]
        private static void StepOut() { step = false; }

        [HarmonyPostfix, HarmonyPatch(typeof(WindShaderManager), nameof(WindShaderManager.CreateImpact))]
        private static void Impact(Vector3 origin)
        {
            if (step || Plugin.Cov <= 0) return;
            try
            {
                float r = Plugin.BlastRadius.Value;
                if (r <= 0) return;
                Prints.Stamp(origin, r, true);
                Puffs.At(origin, r * 0.6f, 10);
                Prints.Stamp(origin, r * 1.6f, false);   // the rim: snow thrown around, compressed
            }
            catch (System.Exception e) { Plugin.Log.LogWarning("[Blast] " + e.Message); }
        }
    }
}
