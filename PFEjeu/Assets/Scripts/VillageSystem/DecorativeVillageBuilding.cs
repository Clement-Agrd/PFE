using UnityEngine;

namespace Core.Village
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public sealed class DecorativeVillageBuilding : MonoBehaviour
    {
        [SerializeField] private Building townHall;
        [SerializeField] private GameObject[] levelVisuals;
        public int VisualLevel { get; private set; }

        private void OnEnable()
        {
            if (townHall != null) townHall.OnLevelChanged += LevelChanged;
            RefreshVisual();
        }

        private void OnDisable()
        {
            if (townHall != null) townHall.OnLevelChanged -= LevelChanged;
        }

        private void LevelChanged(int _) => RefreshVisual();

        public void RefreshVisual()
        {
            if (townHall == null || levelVisuals == null || levelVisuals.Length == 0) return;
            int index = Mathf.Clamp(townHall.CurrentLevel - 1, 0, levelVisuals.Length - 1);
            var prefab = levelVisuals[index];
            if (prefab == null) return;
            var source = prefab.GetComponent<MeshFilter>();
            var sourceRenderer = prefab.GetComponent<MeshRenderer>();
            if (source == null || sourceRenderer == null) return;
            GetComponent<MeshFilter>().sharedMesh = source.sharedMesh;
            GetComponent<MeshRenderer>().sharedMaterials = sourceRenderer.sharedMaterials;
            foreach (var body in GetComponents<Collider>())
                if (!body.isTrigger && !(body is MeshCollider)) body.enabled = false;
            VillageMeshCollision.Ground(transform, gameObject);
            VillageMeshCollision.Apply(gameObject);
            VisualLevel = index + 1;
        }
    }
}
