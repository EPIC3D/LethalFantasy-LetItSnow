using UnityEngine;

namespace LetItSnow
{
    /// <summary>
    /// Falling snowflakes around the camera while it snows (the same snowfall that refills trails and prints):
    /// light flurries are a few flakes, heavy snowfall a dense drift. Only outdoors in the sense of the camera
    /// box; flakes die when they hit something.
    /// </summary>
    internal class Flakes : MonoBehaviour
    {
        private ParticleSystem ps;
        private ParticleSystem.EmissionModule em;

        private void LateUpdate()
        { long __pt = Perf.Now(); try {
            var cam = Camera.main;
            // only the level's own winter snowfall shows flakes; the little snow from her breath does not (user)
            float rate = Plugin.ModeNow == WinterMode.DeepWinter ? Plugin.WinterSnowNow * 0.5f : 0f;
            var me = PlayerDriver.LocalPlayer;
            bool on = cam != null && rate > 0.01f && Plugin.Cov > 0 && !(me != null && me.shrunk);
            if (!on) { if (ps != null && ps.isPlaying) ps.Stop(true, ParticleSystemStopBehavior.StopEmitting); return; }
            if (ps == null) Make();
            if (ps == null) return;
            float size = Mathf.Max(0.05f, me != null ? me.transform.lossyScale.y : 1f);
            transform.position = cam.transform.position + Vector3.up * 8f * size + cam.transform.forward * 6f * size;
            transform.localScale = Vector3.one * size;
            em.rateOverTime = Mathf.Clamp(rate * 400f, 20f, 1200f);
            var vel = ps.velocityOverLifetime;   // follow the breeze as it changes
            float b = Mathf.Clamp(Weather.Breeze, 0f, 10f) * 0.15f;
            vel.x = new ParticleSystem.MinMaxCurve(b); vel.z = new ParticleSystem.MinMaxCurve(b * 0.5f);
            if (!ps.isPlaying) ps.Play();
        } catch (System.Exception e) { Plugin.Log.LogWarning("[Flakes] " + e.Message); enabled = false; } finally { Perf.Add("Flakes", __pt); } }

        private void Make()
        {
            var go = gameObject;
            ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = true;
            main.startLifetime = 6f;
            main.startSpeed = 0f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.03f, 0.08f);
            main.startColor = new Color(1f, 1f, 1f, 0.9f);
            main.gravityModifier = 0.06f;
            main.maxParticles = 3000;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;
            em = ps.emission;
            var sh = ps.shape;
            sh.shapeType = ParticleSystemShapeType.Box;
            sh.scale = new Vector3(40f, 1f, 40f);
            var noise = ps.noise;   // flakes drift and flutter
            noise.enabled = true; noise.strength = 0.4f; noise.frequency = 0.3f; noise.scrollSpeed = 0.2f;
            var vel = ps.velocityOverLifetime;   // the breeze carries them
            vel.enabled = true; vel.space = ParticleSystemSimulationSpace.World;
            float b = Mathf.Clamp(Weather.Breeze, 0f, 10f) * 0.15f;
            vel.x = new ParticleSystem.MinMaxCurve(b); vel.y = new ParticleSystem.MinMaxCurve(-0.6f); vel.z = new ParticleSystem.MinMaxCurve(b * 0.5f);
            var col = ps.collision;   // they end on roofs and ground instead of falling through
            col.enabled = true; col.type = ParticleSystemCollisionType.World; col.mode = ParticleSystemCollisionMode.Collision3D;
            col.lifetimeLoss = 1f; col.quality = ParticleSystemCollisionQuality.Low;
            var r = go.GetComponent<ParticleSystemRenderer>();
            Shader sh2 = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Particles/Standard Unlit") ?? Shader.Find("Sprites/Default");
            var m = new Material(sh2) { name = "LetItSnow_Flake" };
            m.mainTexture = Dot();
            if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", m.mainTexture);
            if (m.HasProperty("_Surface")) { m.SetFloat("_Surface", 1); m.SetFloat("_Blend", 0); m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT"); m.renderQueue = 3000;
                m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha); m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha); m.SetFloat("_ZWrite", 0); }
            r.sharedMaterial = m;
            r.renderMode = ParticleSystemRenderMode.Billboard;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            Plugin.Log.LogInfo("[Flakes] snowfall with " + sh2.name);
        }

        private static Texture2D Dot()
        {
            var t = new Texture2D(16, 16, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
            for (int y = 0; y < 16; y++)
                for (int x = 0; x < 16; x++)
                {
                    float d = new Vector2(x - 7.5f, y - 7.5f).magnitude / 7.5f;
                    t.SetPixel(x, y, new Color(1, 1, 1, Mathf.Clamp01(1.4f - d * 1.4f)));
                }
            t.Apply();
            return t;
        }
    }
}
