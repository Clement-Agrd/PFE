using System.Collections.Generic;
using UnityEngine;

namespace PFE.Vegetation
{
    public sealed partial class PaintedIndirectGrass
    {
        [Header("Couverture du terrain")]
        [SerializeField, InspectorName("Terrain à couvrir")] private Terrain fillTerrain;
        [SerializeField, InspectorName("Masque de couverture")] private Texture2D terrainCoverage;
        [SerializeField, Range(1,150), InspectorName("Densité automatique (brins/m²)")] private float fillDensity = 103.2f;
        [SerializeField, Range(.03f,1), InspectorName("Taille minimale en bordure")] private float edgeHeightScale = .16f;
        private readonly Dictionary<Vector2Int, Cell> _terrainCells = new Dictionary<Vector2Int, Cell>();
        private readonly Dictionary<Vector2Int, double> _cellUse = new Dictionary<Vector2Int, double>();
        private readonly List<Vector2Int> _expiredCells = new List<Vector2Int>();
        private Color32[] _coveragePixels;
        private float[,] _terrainHeights;
        private int _maskWidth, _maskHeight, _heightResolution;
        private Vector3 _terrainOrigin, _terrainSize;
        private int _streamBudget;
        private static readonly int CoverageId = Shader.PropertyToID("_GrassCoverage");
        private static readonly int CoverageWorldId = Shader.PropertyToID("_GrassCoverageWorld");
        private static readonly int CoverageEnabledId = Shader.PropertyToID("_UseGrassCoverage");
        private static readonly int EdgeScaleId = Shader.PropertyToID("_EdgeHeightScale");
        public int LoadedTerrainCells => _terrainCells.Count;
        public int LoadedTerrainBlades { get; private set; }
        public Texture2D Coverage => terrainCoverage;
        public Terrain FillTerrain => fillTerrain;

        private void SetCullingCoverage()
        {
            bool enabled = fillTerrain && terrainCoverage;
            _culling.SetInt("_UseGrassCoverage", enabled ? 1 : 0);
            _culling.SetTexture(_kernel, CoverageId, enabled ? terrainCoverage : Texture2D.whiteTexture);
            if (enabled)
            {
                var p=fillTerrain.transform.position; var size=fillTerrain.terrainData.size;
                _culling.SetVector(CoverageWorldId,new Vector4(p.x,p.z,1/size.x,1/size.z));
            }
        }

        private void ResetTerrainFill()
        {
            _terrainCells.Clear(); _cellUse.Clear(); _coveragePixels = null; _terrainHeights = null;
            LoadedTerrainBlades = 0;
        }
        private void PrepareTerrainFill()
        {
            if (!fillTerrain || !terrainCoverage || _coveragePixels != null) return;
            _coveragePixels = terrainCoverage.GetPixels32();
            _maskWidth = terrainCoverage.width; _maskHeight = terrainCoverage.height;
            var data = fillTerrain.terrainData;
            _heightResolution = data.heightmapResolution;
            _terrainHeights = data.GetHeights(0,0,_heightResolution,_heightResolution);
            _terrainOrigin = fillTerrain.transform.position; _terrainSize = data.size;
        }
        private void SetCoverage(MaterialPropertyBlock properties)
        {
            bool enabled = fillTerrain && terrainCoverage;
            properties.SetFloat(CoverageEnabledId, enabled ? 1 : 0);
            properties.SetFloat(EdgeScaleId, edgeHeightScale);
            if (!enabled) return;
            var p = fillTerrain.transform.position; var size = fillTerrain.terrainData.size;
            properties.SetTexture(CoverageId, terrainCoverage);
            properties.SetVector(CoverageWorldId, new Vector4(p.x,p.z,1/size.x,1/size.z));
        }
        private Color SampleCoverage(float u, float v)
        {
            float x = Mathf.Clamp01(u)*(_maskWidth-1), z = Mathf.Clamp01(v)*(_maskHeight-1);
            int x0=(int)x,z0=(int)z,x1=Mathf.Min(x0+1,_maskWidth-1),z1=Mathf.Min(z0+1,_maskHeight-1);
            return Color.Lerp(Color.Lerp(_coveragePixels[z0*_maskWidth+x0],_coveragePixels[z0*_maskWidth+x1],x-x0),
                Color.Lerp(_coveragePixels[z1*_maskWidth+x0],_coveragePixels[z1*_maskWidth+x1],x-x0),z-z0);
        }
        private float TerrainHeight(float u,float v)
        {
            float x=Mathf.Clamp01(u)*(_heightResolution-1),z=Mathf.Clamp01(v)*(_heightResolution-1);
            int x0=(int)x,z0=(int)z,x1=Mathf.Min(x0+1,_heightResolution-1),z1=Mathf.Min(z0+1,_heightResolution-1);
            // Match the Terrain triangles (00 to 11 diagonal), rather than bilinear
            // interpolation which can leave roots above the rendered slope.
            float fx=x-x0,fz=z-z0;
            float a=_terrainHeights[z0,x0],b=_terrainHeights[z0,x1];
            float c=_terrainHeights[z1,x0],d=_terrainHeights[z1,x1];
            float height=fx>fz?a+(b-a)*fx+(d-b)*fz:a+(d-c)*fx+(c-a)*fz;
            return height*_terrainSize.y+_terrainOrigin.y;
        }
        private void StreamTerrain(Camera camera)
        {
            PrepareTerrainFill(); if (_coveragePixels == null) return;
            double now=Time.realtimeSinceStartupAsDouble;
            _expiredCells.Clear();
            foreach(var pair in _cellUse) if(now-pair.Value>4) _expiredCells.Add(pair.Key);
            foreach(var key in _expiredCells)
            {
                var cell=_terrainCells[key];
                if(cell!=null){LoadedTerrainBlades-=cell.count;cell.Release();_cells.Remove(cell);}
                _terrainCells.Remove(key);_cellUse.Remove(key);
            }
            _streamBudget=3;
            // World grid, near cells first. A bounded cache is shared by game and scene cameras.
            int cx=Mathf.FloorToInt(camera.transform.position.x/cellSize),cz=Mathf.FloorToInt(camera.transform.position.z/cellSize);
            int radius=Mathf.CeilToInt(drawDistance/cellSize)+1;
            for(int ring=0;ring<=radius;ring++)for(int dz=-ring;dz<=ring;dz++)for(int dx=-ring;dx<=ring;dx++)
            {
                if(Mathf.Max(Mathf.Abs(dx),Mathf.Abs(dz))!=ring)continue;
                var key=new Vector2Int(cx+dx,cz+dz);
                float wx=key.x*cellSize,wz=key.y*cellSize;
                if(wx+cellSize<_terrainOrigin.x||wz+cellSize<_terrainOrigin.z||wx>_terrainOrigin.x+_terrainSize.x||wz>_terrainOrigin.z+_terrainSize.z)continue;
                var bounds=new Bounds(new Vector3(wx+cellSize*.5f,_terrainOrigin.y+_terrainSize.y*.5f,wz+cellSize*.5f),new Vector3(cellSize+4,_terrainSize.y+4,cellSize+4));
                if(!GeometryUtility.TestPlanesAABB(_planes,bounds)||bounds.SqrDistance(camera.transform.position)>drawDistance*drawDistance)continue;
                if(_terrainCells.ContainsKey(key)){_cellUse[key]=now;continue;}
                if(_streamBudget<=0||_terrainCells.Count>=320)continue;
                _streamBudget--;BuildTerrainCell(key);_cellUse[key]=now;
            }
#if UNITY_EDITOR
            if(!Application.isPlaying && _streamBudget==0)
            {
                UnityEditor.EditorApplication.QueuePlayerLoopUpdate();
            }
#endif
        }
        private void BuildTerrainCell(Vector2Int key)
        {
            var cell=new Cell();
            int count=Mathf.CeilToInt(cellSize*cellSize*fillDensity);
            uint state=unchecked((uint)(key.x*73856093 ^ key.y*19349663 ^ 603));if(state==0)state=1;
            float Random01(){state^=state<<13;state^=state>>17;state^=state<<5;return (state&0xFFFFFF)/16777216f;}
            var matrix=transform.worldToLocalMatrix;
            for(int i=0;i<count;i++)
            {
                float x=(key.x+Random01())*cellSize,z=(key.y+Random01())*cellSize;
                float u=(x-_terrainOrigin.x)/_terrainSize.x,v=(z-_terrainOrigin.z)/_terrainSize.z;
                if(u<0||u>1||v<0||v>1)continue;
                var mask=SampleCoverage(u,v);
                // R: edge growth; G: fraction missing from the manually painted coverage.
                if(mask.r<.025f||Random01()>mask.g)continue;
                var point=matrix.MultiplyPoint3x4(new Vector3(x,TerrainHeight(u,v),z));
                if(cell.positions.Count==0)cell.bounds=new Bounds(point,Vector3.zero);else cell.bounds.Encapsulate(point);
                cell.positions.Add(point);
            }
            if(cell.positions.Count==0){_terrainCells[key]=null;return;}
            cell.count=cell.positions.Count;
            cell.roots=new GraphicsBuffer(GraphicsBuffer.Target.Structured,cell.count,12);cell.roots.SetData(cell.positions);
            cell.visible=new GraphicsBuffer(GraphicsBuffer.Target.Append,cell.count,4);
            InitializeArguments(cell);
            cell.properties=new MaterialPropertyBlock();cell.properties.SetBuffer(RootsId,cell.roots);cell.properties.SetBuffer(VisibleId,cell.visible);
            cell.positions.Clear();cell.positions.TrimExcess();
            _terrainCells[key]=cell;_cells.Add(cell);LoadedTerrainBlades+=cell.count;
        }
    }
}
