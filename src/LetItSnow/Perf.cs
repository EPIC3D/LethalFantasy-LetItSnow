using System.Collections.Generic;
using System.Diagnostics;

namespace LetItSnow
{
    /// <summary>A tiny profiler: milliseconds per frame of each part of the mod, logged every 10 s
    /// (config Debug/Profile).</summary>
    internal static class Perf
    {
        private static readonly Dictionary<string, (double ms, int calls)> acc = new Dictionary<string, (double, int)>();
        private static float since = -1;
        private static int frames, lastFrame = -1;

        internal static long Now() => Stopwatch.GetTimestamp();

        internal static void Add(string name, long t0)
        {
            if (!Plugin.Profile.Value) return;
            double ms = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
            acc.TryGetValue(name, out var v);
            acc[name] = (v.ms + ms, v.calls + 1);
            int f = UnityEngine.Time.frameCount;
            if (f != lastFrame) { lastFrame = f; frames++; }
            float now = UnityEngine.Time.unscaledTime;
            if (since < 0) since = now;
            if (now - since < 10f) return;
            var sb = new System.Text.StringBuilder($"[Perf] {frames / (now - since):F0} fps, ms per frame:");
            var list = new List<KeyValuePair<string, (double ms, int calls)>>(acc);
            list.Sort((a, b) => b.Value.ms.CompareTo(a.Value.ms));
            foreach (var kv in list) sb.Append($" {kv.Key} {kv.Value.ms / frames:F2} ({kv.Value.calls / (now - since):F0}/s)");
            Plugin.Log.LogInfo(sb.ToString());
            acc.Clear(); frames = 0; since = now;
        }
    }
}
