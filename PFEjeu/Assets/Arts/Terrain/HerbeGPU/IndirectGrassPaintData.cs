using System.Collections.Generic;
using UnityEngine;

namespace PFE.Vegetation
{
    [CreateAssetMenu(menuName = "PFE/Herbe GPU/Dessin d'herbe")]
    public sealed class IndirectGrassPaintData : ScriptableObject
    {
        [SerializeField] private List<Vector3> roots = new List<Vector3>();
        public IReadOnlyList<Vector3> Roots => roots;
        public int Count => roots.Count;
        public int Version { get; private set; }
        public void Add(IList<Vector3> points) { if (points.Count == 0) return; roots.AddRange(points); Touch(); }
        public int Erase(Vector3 center, float radius)
        {
            int removed = 0; float squared = radius * radius;
            for (int i = roots.Count - 1; i >= 0; i--)
            {
                Vector3 p = roots[i];
                if ((new Vector2(p.x - center.x, p.z - center.z)).sqrMagnitude > squared) continue;
                roots[i] = roots[roots.Count - 1]; roots.RemoveAt(roots.Count - 1); removed++;
            }
            if (removed > 0) Touch();
            return removed;
        }
        public void Touch() => Version++;
        private void OnEnable() => Touch();
        private void OnValidate() => Touch();
    }
}
