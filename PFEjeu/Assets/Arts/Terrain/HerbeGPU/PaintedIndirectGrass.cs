// GPU-instanced blade approach adapted from ColinLeung-NiloCat (MIT, licence included).
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace PFE.Vegetation
{
    [ExecuteAlways, DisallowMultipleComponent]
    public sealed partial class PaintedIndirectGrass : MonoBehaviour
    {
        [SerializeField] private IndirectGrassPaintData paintData;
        [SerializeField] private Material grassMaterial;
        [SerializeField] private ComputeShader cullingShader;
        [SerializeField, Range(10, 200)] private float drawDistance = 70;
        [SerializeField, Range(4, 32)] private float cellSize = 12;
        private sealed class Cell
        {
            public readonly List<Vector3> positions = new List<Vector3>();
            public Bounds bounds;
            public int count;
            public GraphicsBuffer roots, visible, arguments;
            public MaterialPropertyBlock properties;
            public void Release() { roots?.Release(); visible?.Release(); arguments?.Release(); }
        }
        private readonly List<Cell> _cells = new List<Cell>();
        private readonly Plane[] _planes = new Plane[6];
        private readonly Vector4[] _planeVectors = new Vector4[6];
        private int _version = -1;
        private double _nextRefresh;
        private Mesh _blade;
        private ComputeShader _culling;
        private int _kernel;
        private static readonly int RootsId = Shader.PropertyToID("_AllInstancesTransformBuffer");
        private static readonly int VisibleId = Shader.PropertyToID("_VisibleInstanceOnlyTransformIDBuffer");
        private static readonly int MatrixId = Shader.PropertyToID("_GrassLocalToWorld");
        private static readonly int CountId = Shader.PropertyToID("_RootCount");
        private static readonly int PlanesId = Shader.PropertyToID("_FrustumPlanes");
        private static readonly int CameraId = Shader.PropertyToID("_CullCamera");
        private static readonly int DistanceId = Shader.PropertyToID("_MaxDistance");
        private static readonly int MarginId = Shader.PropertyToID("_CullMargin");
        // Unity 6 indexed indirect layout: index count (uint), then instance count (uint).
        private const int InstanceCountOffset = sizeof(uint);
        public IndirectGrassPaintData Data => paintData;
        public Material GrassMaterial => grassMaterial;
        public int BladeCount => paintData != null ? paintData.Count : 0;
        public int CellCount => _cells.Count;
        public string Status { get; private set; }

        private void OnEnable() { _version = -1; RenderPipelineManager.beginCameraRendering += RenderCamera; }
        private void OnDisable() { RenderPipelineManager.beginCameraRendering -= RenderCamera; Release(); }
        private void OnDestroy() => Release();
        private void OnValidate() { _version = -1; _nextRefresh = 0; }
        public void Refresh() { _version = -1; _nextRefresh = 0; }

        private void Rebuild()
        {
            ReleaseCells();
            _version = paintData != null ? paintData.Version : 0;
            if (paintData == null || grassMaterial == null || cullingShader == null) { Status = "Assigner dessin, materiau et culling."; return; }
            if (!SystemInfo.supportsComputeShaders || !SystemInfo.supportsInstancing) { Status = "GPU compute/instancing non supporte."; return; }
            if (paintData.Count == 0 && fillTerrain == null) { Status = "Couche vide : peindre dans la vue Scene."; return; }
            if (_culling == null) { _culling = Instantiate(cullingShader); _culling.hideFlags = HideFlags.HideAndDontSave; }
            _kernel = _culling.FindKernel("CullGrass");
            if (_blade == null) _blade = new Mesh { name = "ColinLeung grass triangle", hideFlags = HideFlags.HideAndDontSave };
            const int segments = 4;
            var vertices = new Vector3[(segments+1)*2];
            var indices = new int[segments*6];
            for(int i=0;i<=segments;i++)
            { vertices[i*2]=new Vector3(-.5f,i/(float)segments,0);vertices[i*2+1]=new Vector3(.5f,i/(float)segments,0); }
            for(int i=0;i<segments;i++)
            { int k=i*6,v=i*2;indices[k]=v;indices[k+1]=v+2;indices[k+2]=v+1;indices[k+3]=v+1;indices[k+4]=v+2;indices[k+5]=v+3; }
            _blade.vertices=vertices;_blade.triangles=indices;_blade.RecalculateBounds();
            var groups = new Dictionary<Vector2Int, Cell>();
            foreach (Vector3 p in paintData.Roots)
            {
                var key = new Vector2Int(Mathf.FloorToInt(p.x / cellSize), Mathf.FloorToInt(p.z / cellSize));
                if (!groups.TryGetValue(key, out var cell)) { cell = new Cell { bounds = new Bounds(p, Vector3.zero) }; groups.Add(key, cell); _cells.Add(cell); }
                cell.positions.Add(p); cell.bounds.Encapsulate(p);
            }
            foreach (var cell in _cells)
            {
                int count = cell.positions.Count; cell.count = count;
                cell.roots = new GraphicsBuffer(GraphicsBuffer.Target.Structured, count, 12); cell.roots.SetData(cell.positions);
                cell.visible = new GraphicsBuffer(GraphicsBuffer.Target.Append, count, 4);
                cell.arguments = new GraphicsBuffer(GraphicsBuffer.Target.IndirectArguments, 1, GraphicsBuffer.IndirectDrawIndexedArgs.size);
                cell.arguments.SetData(new[] { new GraphicsBuffer.IndirectDrawIndexedArgs { indexCountPerInstance = _blade.GetIndexCount(0), instanceCount = 0 } });
                cell.properties = new MaterialPropertyBlock(); cell.properties.SetBuffer(RootsId, cell.roots); cell.properties.SetBuffer(VisibleId, cell.visible);
            }
            Status = paintData.Count + " brins · " + _cells.Count + " cellules";
        }

        private void RenderCamera(ScriptableRenderContext context, Camera camera)
        {
            if (camera.cameraType != CameraType.Game && camera.cameraType != CameraType.SceneView) return;
            if ((camera.cullingMask & (1 << gameObject.layer)) == 0) return;
            int version = paintData != null ? paintData.Version : 0;
            if (_version != version && Time.realtimeSinceStartupAsDouble >= _nextRefresh)
            { Rebuild(); _nextRefresh = Time.realtimeSinceStartupAsDouble + .12; }
            if (_culling == null || _blade == null || grassMaterial == null) return;
            GeometryUtility.CalculateFrustumPlanes(camera, _planes);
            for (int i = 0; i < 6; i++) _planeVectors[i] = new Vector4(_planes[i].normal.x, _planes[i].normal.y, _planes[i].normal.z, _planes[i].distance);
            StreamTerrain(camera);
            float margin = Mathf.Max(1f, grassMaterial.GetFloat("_BladeHeight") *
                (1+grassMaterial.GetFloat("_HeightVariation")) * (1+grassMaterial.GetFloat("_Curvature")) + .5f);
            _culling.SetMatrix(MatrixId, transform.localToWorldMatrix); _culling.SetVectorArray(PlanesId, _planeVectors);
            _culling.SetVector(CameraId, camera.transform.position); _culling.SetFloat(DistanceId, drawDistance); _culling.SetFloat(MarginId, margin);
            var matrix = transform.localToWorldMatrix;
            foreach (var cell in _cells)
            {
                Vector3 ext = cell.bounds.extents;
                Vector3 worldExt = Abs(matrix.MultiplyVector(new Vector3(ext.x,0,0))) + Abs(matrix.MultiplyVector(new Vector3(0,ext.y,0))) + Abs(matrix.MultiplyVector(new Vector3(0,0,ext.z)));
                var bounds = new Bounds(matrix.MultiplyPoint3x4(cell.bounds.center), worldExt * 2f); bounds.Expand(margin * 2);
                if (!GeometryUtility.TestPlanesAABB(_planes, bounds) || bounds.SqrDistance(camera.transform.position) > drawDistance * drawDistance) continue;
                cell.visible.SetCounterValue(0);
                _culling.SetBuffer(_kernel, RootsId, cell.roots); _culling.SetBuffer(_kernel, VisibleId, cell.visible); _culling.SetInt(CountId, cell.count);
                _culling.Dispatch(_kernel, Mathf.CeilToInt(cell.count / 64f), 1, 1);
                GraphicsBuffer.CopyCount(cell.visible, cell.arguments, InstanceCountOffset);
                cell.properties.SetMatrix(MatrixId, matrix); SetCoverage(cell.properties);
                var parameters = new RenderParams(grassMaterial) { worldBounds = bounds, matProps = cell.properties, camera = camera,
                    layer = gameObject.layer, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = true };
                Graphics.RenderMeshIndirect(parameters, _blade, cell.arguments);
            }
        }
        private static Vector3 Abs(Vector3 v) => new Vector3(Mathf.Abs(v.x), Mathf.Abs(v.y), Mathf.Abs(v.z));
        private void ReleaseCells() { foreach (var cell in _cells) cell.Release(); _cells.Clear(); ResetTerrainFill(); }
        private void Release()
        {
            ReleaseCells();
            if (_blade != null) { if (Application.isPlaying) Destroy(_blade); else DestroyImmediate(_blade); }
            if (_culling != null) { if (Application.isPlaying) Destroy(_culling); else DestroyImmediate(_culling); }
            _blade = null; _culling = null;
        }
    }
}
