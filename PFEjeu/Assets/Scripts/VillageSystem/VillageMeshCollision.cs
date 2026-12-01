using UnityEngine;

namespace Core.Village
{
    public static class VillageMeshCollision
    {
        public static void Apply(GameObject visual)
        {
            foreach (var filter in visual.GetComponentsInChildren<MeshFilter>(true))
            {
                if (filter.sharedMesh == null) continue;
                var body = filter.GetComponent<MeshCollider>();
                if (body == null) body = filter.gameObject.AddComponent<MeshCollider>();
                body.convex = false;
                body.isTrigger = false;
                body.sharedMesh = filter.sharedMesh;
                body.enabled = true;
            }
        }

        // Mesh origins are not necessarily on the feet of the building.
        public static void Ground(Transform root, GameObject visual)
        {
            Terrain terrain = null;
            foreach (var candidate in Terrain.activeTerrains)
            {
                var p = root.position - candidate.transform.position;
                var size = candidate.terrainData.size;
                if (p.x >= 0 && p.z >= 0 && p.x <= size.x && p.z <= size.z)
                { terrain = candidate; break; }
            }
            if (terrain == null) return;
            float bottom = float.PositiveInfinity;
            foreach (var renderer in visual.GetComponentsInChildren<Renderer>())
                bottom = Mathf.Min(bottom, renderer.bounds.min.y);
            if (float.IsInfinity(bottom)) return;
            float floor = terrain.SampleHeight(root.position) + terrain.transform.position.y;
            visual.transform.position += Vector3.up * (floor - .03f - bottom);
        }
    }
}
