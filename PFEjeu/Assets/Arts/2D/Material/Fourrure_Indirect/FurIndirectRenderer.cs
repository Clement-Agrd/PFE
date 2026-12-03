// Surface strands adapted from the GPU-instanced blade approach in
// ColinLeung-NiloCat/UnityURP-MobileDrawMeshInstancedIndirectExample (MIT).
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Rendering;

namespace PFE.Rendering
{
    [DisallowMultipleComponent]
    public sealed class FurIndirectRenderer : MonoBehaviour
    {
        [SerializeField] private MeshFilter meshSource;
        [SerializeField] private SkinnedMeshRenderer skinnedSource;
        [SerializeField] private Material furMaterial;
        [SerializeField, Range(1000, 100000)] private int strandCount = 35000;
        [SerializeField] private int seed = 7521;
        [SerializeField, Min(0)] private float drawDistance = 35f;

        [StructLayout(LayoutKind.Sequential)]
        private struct SurfaceVertex { public Vector3 position, normal; }
        [StructLayout(LayoutKind.Sequential)]
        private struct StrandRoot
        {
            public uint a, b, c;
            public Vector3 barycentric;
            public Vector2 random;
        }
        private GraphicsBuffer _vertices, _roots, _commands;
        private MaterialPropertyBlock _properties;
        private Mesh _strandMesh, _bakedMesh, _source;
        private SurfaceVertex[] _surface;
        private readonly List<Vector3> _positions = new List<Vector3>();
        private readonly List<Vector3> _normals = new List<Vector3>();
        private bool _rebuild = true;
        private int _builtCount;
        private Camera _camera;
        private Renderer _sourceRenderer;
        private static readonly int VerticesId = Shader.PropertyToID("_FurVertices");
        private static readonly int RootsId = Shader.PropertyToID("_FurRoots");
        private static readonly int MatrixId = Shader.PropertyToID("_FurLocalToWorld");
        private static readonly int NormalMatrixId = Shader.PropertyToID("_FurNormalMatrix");
        private static readonly int LengthId = Shader.PropertyToID("_FurLength");
        public int ActiveStrands => _roots != null ? _builtCount : 0;
        public string Status { get; private set; }

        private void OnEnable() => _rebuild = true;
        private void OnValidate() { strandCount = Mathf.Clamp(strandCount, 1000, 100000); _rebuild = true; }
        private void OnDisable() => Release();
        private void OnDestroy() => Release();

        [ContextMenu("Regenerer les poils")]
        public void Rebuild()
        {
            Release(); _rebuild = false;
            if (!Application.isPlaying) { Status = "Lancer Play pour generer les poils."; return; }
            if (meshSource == null && skinnedSource == null)
            {
                skinnedSource = GetComponent<SkinnedMeshRenderer>();
                if (skinnedSource == null) meshSource = GetComponent<MeshFilter>();
            }
            _sourceRenderer = skinnedSource != null ? (Renderer)skinnedSource : meshSource != null ? meshSource.GetComponent<Renderer>() : null;
            _source = skinnedSource != null ? skinnedSource.sharedMesh : meshSource != null ? meshSource.sharedMesh : null;
            if (_source == null || furMaterial == null) { Status = "Assigner un mesh et le materiau de fourrure."; return; }
            if (!SystemInfo.supportsComputeShaders || !SystemInfo.supportsInstancing)
            { Status = "Le rendu indirect necessite le support GPU compute et instancing."; return; }
            if (!_source.isReadable) { Status = "Activer Read/Write dans l'import du mesh source."; return; }
            try
            {
                if (skinnedSource != null) _bakedMesh = new Mesh { name = "Fur deformed surface", hideFlags = HideFlags.DontSave };
                _surface = new SurfaceVertex[_source.vertexCount];
                _positions.Capacity = Mathf.Max(_positions.Capacity, _source.vertexCount);
                _normals.Capacity = Mathf.Max(_normals.Capacity, _source.vertexCount);
                _vertices = new GraphicsBuffer(GraphicsBuffer.Target.Structured, _surface.Length, 24);
                UploadSurface();
                var triangles = _source.triangles;
                var cumulative = new double[triangles.Length / 3];
                double total = 0;
                for (int i = 0; i < cumulative.Length; i++)
                {
                    Vector3 a = _surface[triangles[i * 3]].position;
                    Vector3 b = _surface[triangles[i * 3 + 1]].position;
                    Vector3 c = _surface[triangles[i * 3 + 2]].position;
                    total += Vector3.Cross(b - a, c - a).magnitude * .5;
                    cumulative[i] = total;
                }
                if (total <= 0) throw new InvalidOperationException("Le mesh n'a pas de surface exploitable.");
                var random = new System.Random(seed);
                _builtCount = strandCount;
                var roots = new StrandRoot[_builtCount];
                for (int i = 0; i < roots.Length; i++)
                {
                    int tri = Array.BinarySearch(cumulative, random.NextDouble() * total);
                    if (tri < 0) tri = ~tri;
                    tri = Mathf.Min(tri, cumulative.Length - 1) * 3;
                    float u = Mathf.Sqrt((float)random.NextDouble()), v = (float)random.NextDouble();
                    roots[i] = new StrandRoot { a = (uint)triangles[tri], b = (uint)triangles[tri + 1], c = (uint)triangles[tri + 2],
                        barycentric = new Vector3(1 - u, u * (1 - v), u * v),
                        random = new Vector2((float)random.NextDouble(), (float)random.NextDouble()) };
                }
                _roots = new GraphicsBuffer(GraphicsBuffer.Target.Structured, roots.Length, 32);
                _roots.SetData(roots);
                _strandMesh = CreateStrandMesh();
                _commands = new GraphicsBuffer(GraphicsBuffer.Target.IndirectArguments, 1, GraphicsBuffer.IndirectDrawIndexedArgs.size);
                _commands.SetData(new[] { new GraphicsBuffer.IndirectDrawIndexedArgs {
                    indexCountPerInstance = _strandMesh.GetIndexCount(0), instanceCount = (uint)_builtCount,
                    startIndex = _strandMesh.GetIndexStart(0), baseVertexIndex = _strandMesh.GetBaseVertex(0), startInstance = 0 } });
                _properties = new MaterialPropertyBlock();
                _properties.SetBuffer(VerticesId, _vertices); _properties.SetBuffer(RootsId, _roots);
                Status = _builtCount + " poils actifs";
            }
            catch (Exception e) { Release(); Status = e.Message; Debug.LogException(e, this); }
        }

        private void UploadSurface()
        {
            Mesh mesh = _source;
            if (skinnedSource != null) { skinnedSource.BakeMesh(_bakedMesh); mesh = _bakedMesh; }
            mesh.GetVertices(_positions); mesh.GetNormals(_normals);
            for (int i = 0; i < _surface.Length; i++)
                _surface[i] = new SurfaceVertex { position = _positions[i], normal = _normals.Count == _surface.Length ? _normals[i] : Vector3.up };
            _vertices.SetData(_surface);
        }

        private void LateUpdate()
        {
            var current = skinnedSource != null ? skinnedSource.sharedMesh : meshSource != null ? meshSource.sharedMesh : null;
            if (_rebuild || (_source != null && current != _source)) Rebuild();
            if (_roots == null || furMaterial == null) return;
            var sourceRenderer = _sourceRenderer;
            if (sourceRenderer == null || !sourceRenderer.enabled || !sourceRenderer.gameObject.activeInHierarchy) return;
            Bounds bounds = sourceRenderer.bounds;
            float reach = Mathf.Max(.01f, furMaterial.GetFloat(LengthId)) * 2f;
            bounds.Expand(reach * 2f);
            if (_camera == null) _camera = Camera.main;
            if (_camera != null && drawDistance > 0 && Vector3.Distance(_camera.transform.position, bounds.center) > drawDistance + bounds.extents.magnitude) return;
            if (skinnedSource != null) UploadSurface();
            Transform sourceTransform = sourceRenderer.transform;
            _properties.SetMatrix(MatrixId, sourceTransform.localToWorldMatrix);
            _properties.SetMatrix(NormalMatrixId, sourceTransform.worldToLocalMatrix.transpose);
            var parameters = new RenderParams(furMaterial) { worldBounds = bounds, matProps = _properties,
                layer = sourceRenderer.gameObject.layer, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = true };
            Graphics.RenderMeshIndirect(parameters, _strandMesh, _commands);
        }

        private static Mesh CreateStrandMesh()
        {
            const int segments = 4;
            var vertices = new Vector3[(segments + 1) * 2];
            var indices = new int[segments * 6];
            for (int i = 0; i <= segments; i++)
            { vertices[i * 2] = new Vector3(-.5f, i / (float)segments, 0); vertices[i * 2 + 1] = new Vector3(.5f, i / (float)segments, 0); }
            for (int i = 0; i < segments; i++)
            { int k = i * 6, v = i * 2; indices[k] = v; indices[k + 1] = v + 2; indices[k + 2] = v + 1; indices[k + 3] = v + 1; indices[k + 4] = v + 2; indices[k + 5] = v + 3; }
            var mesh = new Mesh { name = "Fur strand ribbon", hideFlags = HideFlags.DontSave };
            mesh.vertices = vertices; mesh.triangles = indices; mesh.RecalculateBounds(); return mesh;
        }

        private void Release()
        {
            _vertices?.Release(); _vertices = null; _roots?.Release(); _roots = null; _commands?.Release(); _commands = null;
            if (_strandMesh != null) { if (Application.isPlaying) Destroy(_strandMesh); else DestroyImmediate(_strandMesh); }
            if (_bakedMesh != null) { if (Application.isPlaying) Destroy(_bakedMesh); else DestroyImmediate(_bakedMesh); }
            _strandMesh = null; _bakedMesh = null; _builtCount = 0;
        }
    }
}
