using UnityEngine;

namespace LetItSnow
{
    /// <summary>
    /// Where her foot (or a blast) pushes the snow away, it goes up as a soft white puff of snow dust and vapour
    /// instead of just vanishing. A white copy of the game's own footstep smoke; emitted by hand, near you only.
    /// </summary>
    internal static class Puffs
    {
        private static ParticleSystem ps, template;
        private static Material white;
        private static float nextFind;
        private static int finds;
        /// <summary>New level: the template may have gone with the old one, look again.</summary>
        internal static void Reset() { finds = 0; nextFind = 0; }
        private const int MaxParticles = 160;

        internal static void At(Vector3 p, float radius, int count = 6)
        {
            try
            {
                if (Plugin.Cov <= 0 || Weather.Left <= 0.05f) return;
                var cam = Camera.main;
                if (cam == null || (p - cam.transform.position).sqrMagnitude > 150f * 150f) return;
                if (ps == null && !Make()) return;
                var ep = new ParticleSystem.EmitParams { applyShapeToPosition = false };
                for (int i = 0; i < count; i++)
                {
                    Vector2 o = Random.insideUnitCircle * radius;
                    ep.position = p + new Vector3(o.x, 0.1f * radius, o.y);
                    ep.velocity = new Vector3(o.x, radius * 1.2f, o.y) * Random.Range(0.4f, 0.9f);
                    ep.startSize = radius * Random.Range(0.6f, 1.1f);
                    ep.startLifetime = Random.Range(1.2f, 2.2f);
                    ep.startColor = new Color(1, 1, 1, Random.Range(0.45f, 0.7f));
                    ps.Emit(ep, 1);
                }
            }
            catch (System.Exception e) { Plugin.Log.LogWarning("[Puffs] " + e.Message); ps = null; }
        }

        private static bool Make()
        {
            if (template == null)
            {
                if (Time.unscaledTime < nextFind || finds >= 3) return false;   // the search is costly: a few tries only
                finds++;
                nextFind = Time.unscaledTime + 20f;
                foreach (var t in Resources.FindObjectsOfTypeAll<ParticleSystem>())
                    if (t != null && t.name == "Foot Toon Smoke") { template = t; break; }
                if (template == null) return false;
            }
            var go = Object.Instantiate(template.gameObject);
            go.name = "LetItSnow_Puffs";
            go.transform.SetParent(null, false);
            go.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            go.transform.localScale = Vector3.one;
            go.SetActive(true);
            ps = go.GetComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = true; main.playOnAwake = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;
            main.maxParticles = MaxParticles;
            main.gravityModifier = 0; main.startSize3D = false;
            var em = ps.emission; em.enabled = false;
            var shape = ps.shape; shape.enabled = false;
            var vel = ps.velocityOverLifetime; vel.enabled = false;
            var force = ps.forceOverLifetime; force.enabled = false;
            var lim = ps.limitVelocityOverLifetime; lim.enabled = true; lim.dampen = 0.08f; lim.limit = float.MaxValue;
            var col = ps.collision; col.enabled = false;
            var sub = ps.subEmitters; sub.enabled = false;
            var ext = ps.externalForces; ext.enabled = false;
            var noise = ps.noise; noise.enabled = false;
            var inherit = ps.inheritVelocity; inherit.enabled = false;
            var size = ps.sizeOverLifetime; size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0, 0.5f), new Keyframe(0.3f, 1.2f), new Keyframe(1, 2f)));
            var fade = ps.colorOverLifetime; fade.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(new[] { new GradientColorKey(Color.white, 0), new GradientColorKey(Color.white, 1) },
                         new[] { new GradientAlphaKey(0, 0), new GradientAlphaKey(1, 0.1f), new GradientAlphaKey(0.5f, 0.55f), new GradientAlphaKey(0, 1) });
            fade.color = grad;
            var rend = ps.GetComponent<ParticleSystemRenderer>();
            if (rend != null && rend.sharedMaterial != null)
            {
                if (white == null)
                {
                    white = new Material(rend.sharedMaterial) { name = "LetItSnow_Puff", hideFlags = HideFlags.DontUnloadUnusedAsset };
                    foreach (var c in new[] { "_Color", "_BaseColor", "_TintColor", "_MainColor", "_ShadowColor", "_ShadeColor" })
                        if (white.HasProperty(c)) { var old = white.GetColor(c); white.SetColor(c, new Color(1, 1, 1, old.a)); }
                }
                rend.sharedMaterial = white;
                rend.maxParticleSize = 0.35f;
            }
            ps.Play();
            return true;
        }
    }
}
