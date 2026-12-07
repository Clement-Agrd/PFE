using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Splines;

namespace ProfessionalTPS
{
    [DisallowMultipleComponent]
    public sealed class VillageStaminaZone : MonoBehaviour
    {
        [SerializeField] private SplineContainer boundary;
        private static readonly List<VillageStaminaZone> Active = new List<VillageStaminaZone>();
        private Vector2[] _outline;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetRegistry() => Active.Clear();

        private void OnEnable()
        {
            if (boundary == null) boundary = GetComponent<SplineContainer>();
            if (boundary == null || boundary.Spline == null || !boundary.Spline.Closed) return;
            const int samples = 256;
            _outline = new Vector2[samples];
            for (int i = 0; i < samples; i++)
            {
                Vector3 p = boundary.transform.TransformPoint((Vector3)SplineUtility.EvaluatePosition(boundary.Spline, i / (float)samples));
                _outline[i] = new Vector2(p.x, p.z);
            }
            if (!Active.Contains(this)) Active.Add(this);
        }

        private void OnDisable() => Active.Remove(this);

        public static bool Contains(Vector3 position)
        {
            foreach (var zone in Active)
                if (zone != null && zone.ContainsPoint(position)) return true;
            return false;
        }

        private bool ContainsPoint(Vector3 p)
        {
            if (_outline == null) return false;
            bool inside = false;
            for (int i = 0, j = _outline.Length - 1; i < _outline.Length; j = i++)
            {
                var a = _outline[i]; var b = _outline[j];
                if ((a.y > p.z) != (b.y > p.z) &&
                    p.x < (b.x - a.x) * (p.z - a.y) / (b.y - a.y) + a.x)
                    inside = !inside;
            }
            return inside;
        }
    }
}
