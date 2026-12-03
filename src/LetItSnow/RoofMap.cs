using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace LetItSnow
{
    /// <summary>
    /// Roof snow as a "mattress": the roof meshes are drawn from straight above into a fine height map
    /// (512², 0.125 units, 64 units around you); the same 3D snow sheet as on the ground is laid over it,
    /// so it rounds off at the roof edges down onto the tiles and is closed from every side.
    /// Redrawn once a second (houses collapse and come back).
    /// </summary>
    internal static class RoofMap
    {
        private const int Res = 256;   // as the sheet's grid and the shader's neighbour step: no aliasing at the edges
        private const float Size = 64f;
        private static RenderTexture rt;
        private static Texture2D noGround;
        private static Material writeMat;
        private static float drawnAt = -10;
        private static Vector2 origin;
        internal static bool Ready;
        /// <summary>Roofs in the map now: none, and the mattress is not drawn at all.</summary>
        internal static int drawn;
        internal static readonly MaterialPropertyBlock Block = new MaterialPropertyBlock();

        internal static void Setup(Shader write)
        {
            if (write == null || !write.isSupported) { Plugin.Log.LogWarning("[RoofMap] HeightWrite shader missing"); return; }
            writeMat = new Material(write) { hideFlags = HideFlags.HideAndDontSave };
            noGround = new Texture2D(1, 1, TextureFormat.RGBAFloat, false, true) { hideFlags = HideFlags.HideAndDontSave };
            noGround.SetPixel(0, 0, new Color(-1e6f, 0, 0, 1));
            noGround.Apply();
        }

        /// <summary>Redraws the map when due; fills <see cref="Block"/> for the mattress draw.</summary>
        internal static void Tick(Vector3 cam, IList<(MeshRenderer r, Mesh m)> roofs, float lift)
        { long __pt = Perf.Now(); try {
            if (writeMat == null) return;
            if (rt == null)
            {
                rt = new RenderTexture(Res, Res, 24, RenderTextureFormat.ARGBFloat) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
                rt.Create();
            }
            float cell = Size / Res;
            Vector2 want = new Vector2(Mathf.Floor((cam.x - Size / 2) / cell) * cell, Mathf.Floor((cam.z - Size / 2) / cell) * cell);
            if ((dirty && Time.unscaledTime - drawnAt > 0.5f) || Time.unscaledTime - drawnAt > 30f || (want - origin).magnitude > Size / 4)
            {
                drawnAt = Time.unscaledTime; dirty = false;
                origin = want;
                Draw(cam.y, roofs);
                Ready = true;
            }
            Block.SetTexture("_SnowOcc", rt);
            Block.SetTexture("_SnowGround", noGround);
            Block.SetVector("_SnowOccRect", new Vector4(origin.x, origin.y, Size, Ready ? 1 : 0));
            Block.SetFloat("_SnowDepth", lift);
            Block.SetFloat("_DriftAmount", 0f);
        } finally { Perf.Add("RoofMap", __pt); } }

        private static void Draw(float camY, IList<(MeshRenderer r, Mesh m)> roofs)
        {
            var cmd = new CommandBuffer { name = "LetItSnow roof map" };
            cmd.SetRenderTarget(rt);
            cmd.ClearRenderTarget(true, true, new Color(-1e6f, 0, 0, -1e6f));
            float top = camY + 500;
            Vector3 centre = new Vector3(origin.x + Size / 2, top, origin.y + Size / 2);
            // looking straight down: right = +x, up = +z
            var view = Matrix4x4.TRS(centre, Quaternion.Euler(90, 0, 0), new Vector3(1, 1, -1)).inverse;
            var proj = Matrix4x4.Ortho(-Size / 2, Size / 2, -Size / 2, Size / 2, 0.1f, 1500f);   // the command buffer adapts it to the GPU itself (a second flip mirrored the map)
            cmd.SetViewProjectionMatrices(view, proj);
            var bounds = new Bounds(centre, new Vector3(Size, 4000, Size));
            drawn = 0;
            foreach (var (r, m) in roofs)
            {
                if (r == null || !r.enabled || !r.gameObject.activeInHierarchy || !bounds.Intersects(r.bounds)) continue;
                for (int i = 0; i < m.subMeshCount; i++) cmd.DrawMesh(m, r.localToWorldMatrix, writeMat, i, 0);
                drawn++;
            }
            Graphics.ExecuteCommandBuffer(cmd);
            cmd.Release();
        }

        /// <summary>A house collapsed or came back: redraw (otherwise only when you move far or every 30 s).</summary>
        internal static void MarkDirty() { dirty = true; Snow3D.roofsDirty = true; }
        private static bool dirty;

        internal static void Reset() { Ready = false; drawnAt = -10; }
    }
}
