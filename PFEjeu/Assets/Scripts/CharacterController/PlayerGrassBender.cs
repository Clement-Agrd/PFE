using UnityEngine;

namespace ProfessionalTPS
{
    [DisallowMultipleComponent]
    public sealed class PlayerGrassBender : MonoBehaviour
    {
        private const int PointCount = 8;
        [SerializeField, Min(.1f)] private float radius = 1.05f;
        [SerializeField, Range(0f, 1.5f)] private float strength = 1f;
        [SerializeField, Min(.05f)] private float recoveryTime = .8f;
        [SerializeField, Min(.02f)] private float trailSpacing = .18f;
        [SerializeField, Min(.1f)] private float verticalReach = .7f;

        private static readonly int PointsId = Shader.PropertyToID("_PFE_GrassBendPoints");
        private static readonly int CountId = Shader.PropertyToID("_PFE_GrassBendCount");
        private static readonly int ParametersId = Shader.PropertyToID("_PFE_GrassBendParameters");
        private static readonly int BoundsId = Shader.PropertyToID("_PFE_GrassBendBounds");
        private static readonly int DirectionId = Shader.PropertyToID("_PFE_GrassBendDirection");
        private readonly Vector4[] _points = new Vector4[PointCount];
        private readonly Vector3[] _trail = new Vector3[PointCount - 1];
        private readonly float[] _trailTimes = new float[PointCount - 1];
        private CharacterController _controller;
        private ThirdPersonMotor _motor;
        private Vector3 _lastSample;
        private Vector3 _direction = Vector3.forward;
        private int _next;

        private void Awake()
        {
            _controller = GetComponent<CharacterController>();
            _motor = GetComponent<ThirdPersonMotor>();
        }

        private void OnEnable()
        {
            for (int i = 0; i < _trailTimes.Length; i++) _trailTimes[i] = float.NegativeInfinity;
            _lastSample = FeetPosition();
            _next = 0;
        }

        private Vector3 FeetPosition() => _controller != null
            ? new Vector3(transform.position.x, _controller.bounds.min.y, transform.position.z)
            : transform.position;

        private void LateUpdate()
        {
            Vector3 feet = FeetPosition();
            Vector3 travel = feet - _lastSample;
            bool grounded = _motor == null || _motor.IsGrounded;
            if (travel.sqrMagnitude > 64f)
            {
                for (int i = 0; i < _trailTimes.Length; i++) _trailTimes[i] = float.NegativeInfinity;
                _lastSample = feet;
            }
            else if (grounded && travel.sqrMagnitude >= trailSpacing * trailSpacing)
            {
                _trail[_next] = _lastSample;
                _trailTimes[_next] = Time.time;
                _next = (_next + 1) % _trail.Length;
                _lastSample = feet;
                travel.y = 0;
                if (travel.sqrMagnitude > .0001f) _direction = travel.normalized;
            }
            else if (!grounded) _lastSample = feet;

            _points[0] = new Vector4(feet.x, feet.y, feet.z, grounded ? 1f : 0f);
            float outerRadius = radius;
            for (int i = 0; i < _trail.Length; i++)
            {
                float age = Mathf.Clamp01((Time.time - _trailTimes[i]) / Mathf.Max(.05f, recoveryTime));
                float weight = 1f - age * age * (3f - 2f * age);
                Vector3 p = _trail[i];
                _points[i + 1] = new Vector4(p.x, p.y, p.z, weight);
                if (weight > 0f)
                    outerRadius = Mathf.Max(outerRadius, Vector2.Distance(new Vector2(p.x, p.z),
                        new Vector2(feet.x, feet.z)) + radius);
            }
            Shader.SetGlobalVector(BoundsId, new Vector4(feet.x, feet.z, outerRadius * outerRadius, 0));
            Shader.SetGlobalVectorArray(PointsId, _points);
            Shader.SetGlobalVector(ParametersId, new Vector4(radius, strength, verticalReach, 0));
            Shader.SetGlobalVector(DirectionId, _direction);
            Shader.SetGlobalInt(CountId, PointCount);
        }

        private void OnDisable() => Shader.SetGlobalInt(CountId, 0);
    }
}
