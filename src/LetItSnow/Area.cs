using UnityEngine;

namespace LetItSnow
{
    /// <summary>
    /// Where her prints, her body and heat count: inside the castle walls (the level's enemy nav-mesh area)
    /// and near you (the 3D snow map reaches ~64 units around you). Beyond the walls nothing is computed.
    /// </summary>
    internal static class Area
    {
        private const float Near = 70f;
        private static Bounds walls;
        private static bool haveWalls;
        private static int scene = -1;
        private static float findAt = -10;

        internal static bool Counts(Vector3 p)
        {
            var cam = Camera.main;
            if (cam != null)
            {
                Vector3 d = p - cam.transform.position; d.y = 0;
                if (d.sqrMagnitude > Near * Near) return false;
            }
            int sc = UnityEngine.SceneManagement.SceneManager.GetActiveScene().handle;
            if (sc != scene) { scene = sc; haveWalls = false; findAt = -10; }
            if (!haveWalls && Time.unscaledTime - findAt > 5f)
            {
                findAt = Time.unscaledTime;
                var nav = Object.FindObjectOfType<EnemyNavMesh>();
                if (nav != null) { walls = nav.GetWorldBounds; haveWalls = walls.size.x > 1f; }
            }
            if (!haveWalls) return true;   // the lobby: no walls, the distance alone decides
            return p.x >= walls.min.x && p.x <= walls.max.x && p.z >= walls.min.z && p.z <= walls.max.z;
        }
    }
}
