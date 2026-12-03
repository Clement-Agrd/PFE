using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace PFE.Vegetation.Editor
{
    public sealed class IndirectGrassPainterWindow : EditorWindow
    {
        [SerializeField] private PaintedIndirectGrass layer;
        [SerializeField] private bool brushEnabled;
        [SerializeField] private int mode;
        [SerializeField] private float radius = 2.5f;
        [SerializeField] private float density = 45f;
        [SerializeField] private float maximumSlope = 35f;
        private bool _painting;
        private int _undoGroup, _control;
        private Vector3 _lastStamp;
        private int _seed = 1821;
        [SerializeField] private Vector2 _scroll;
        private readonly GrassBrush _brush = new GrassBrush();
        private readonly RaycastHit[] _hits = new RaycastHit[48];
        private const string Package = "Assets/Arts/Terrain/HerbeGPU";

        [MenuItem("Tools/Village/Peindre l'herbe GPU")]
        public static void Open()
        {
            var window = GetWindow<IndirectGrassPainterWindow>("Herbe GPU");
            window.minSize = new Vector2(330, 330); window.Show();
            if (Selection.activeGameObject != null) window.layer = Selection.activeGameObject.GetComponent<PaintedIndirectGrass>();
        }
        private void OnEnable() { if(layer==null)layer=UnityEngine.Object.FindAnyObjectByType<PaintedIndirectGrass>(); SceneView.duringSceneGui += SceneGUI; Undo.undoRedoPerformed += UndoRedo; }
        private void OnDisable() { EndStroke(); SceneView.duringSceneGui -= SceneGUI; Undo.undoRedoPerformed -= UndoRedo; }
        private void UndoRedo()
        {
            _brush.Invalidate();
            if (layer != null && layer.Data != null) { layer.Data.Touch(); layer.Refresh(); EditorUtility.SetDirty(layer.Data); AssetDatabase.SaveAssetIfDirty(layer.Data); }
            SceneView.RepaintAll(); Repaint();
        }
        private void OnGUI()
        {
            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            try { DrawGUI(); } finally { EditorGUILayout.EndScrollView(); }
        }
        private void DrawGUI()
        {
            EditorGUILayout.LabelField("Peindre l'herbe du depot", EditorStyles.boldLabel);
            layer = (PaintedIndirectGrass)EditorGUILayout.ObjectField("Couche d'herbe", layer, typeof(PaintedIndirectGrass), true);
            if (layer == null)
            {
                EditorGUILayout.HelpBox("Creer une couche puis peindre directement sur le Terrain dans la vue Scene.", MessageType.Info);
                if (GUILayout.Button("Creer une couche sur le terrain"))
                {
                    Terrain terrain = Selection.activeGameObject != null ? Selection.activeGameObject.GetComponent<Terrain>() : null;
                    if (terrain == null) terrain = Terrain.activeTerrain;
                    if (terrain != null) { layer = CreateForTerrain(terrain); Selection.activeGameObject = layer.gameObject; }
                    else ShowNotification(new GUIContent("Aucun Terrain ouvert"));
                }
                return;
            }
            EditorGUILayout.Space();
            brushEnabled = GUILayout.Toggle(brushEnabled, brushEnabled ? "Pinceau actif" : "Activer le pinceau", "Button", GUILayout.Height(30));
            mode = GUILayout.Toolbar(mode, new[] { "Peindre", "Effacer" });
            radius = EditorGUILayout.Slider("Rayon (metres)", radius, .25f, 12f);
            EditorGUI.BeginChangeCheck();
            density = EditorGUILayout.Slider("Densite (brins/m2)", density, 1, 150);
            if(EditorGUI.EndChangeCheck() && layer.FillTerrain != null)
            {
                var settings = new SerializedObject(layer);
                settings.FindProperty("fillDensity").floatValue = density;
                settings.ApplyModifiedProperties(); layer.Refresh();
            }
            if(layer.Coverage != null)
                EditorGUILayout.HelpBox("Le remplissage automatique utilise cette densité et cet aspect. Le pinceau peut aussi peindre ou effacer sa couverture.",MessageType.None);
            maximumSlope = EditorGUILayout.Slider("Pente maximale", maximumSlope, 0, 60);
            EditorGUILayout.Space();
            EditorGUILayout.HelpBox("Clic gauche + glisser : peindre\nMaj : gomme temporaire\nCtrl+Z / Ctrl+Y : annuler / retablir\nAlt + souris : navigation Unity", MessageType.Info);
            EditorGUILayout.LabelField("Brins peints", layer.BladeCount.ToString("N0"));
            if (layer.Data != null) EditorGUILayout.ObjectField("Dessin sauvegarde", layer.Data, typeof(IndirectGrassPaintData), false);
            if (GUILayout.Button("Selectionner la couche")) { Selection.activeGameObject = layer.gameObject; EditorGUIUtility.PingObject(layer.gameObject); }
            AppearanceGUI();
        }
        private void AppearanceGUI()
        {
            var material = layer.GrassMaterial;
            if (material == null) return;
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Dimensions des brins", EditorStyles.boldLabel);
            EditorGUI.BeginChangeCheck();
            float height = EditorGUILayout.Slider("Hauteur moyenne (m)", material.GetFloat("_BladeHeight"), .05f, 2f);
            float width = EditorGUILayout.Slider("Largeur moyenne (m)", material.GetFloat("_BladeWidth"), .01f, .3f);
            float heightVariation = EditorGUILayout.Slider("Variation de hauteur", material.GetFloat("_HeightVariation"), 0, .9f);
            float widthVariation = EditorGUILayout.Slider("Variation de largeur", material.GetFloat("_WidthVariation"), 0, .9f);
            float curve = EditorGUILayout.Slider("Courbure", material.GetFloat("_Curvature"), 0, 1.2f);
            float overhead = EditorGUILayout.Slider("Taille vue du dessus", material.GetFloat("_TopViewScale"), .05f, .8f);
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Couleurs selon la hauteur du brin", EditorStyles.boldLabel);
            Color root = EditorGUILayout.ColorField("Racines", material.GetColor("_GroundColor"));
            Color small = EditorGUILayout.ColorField("Petits brins", material.GetColor("_BaseColor"));
            Color tall = EditorGUILayout.ColorField("Grands brins", material.GetColor("_TallColor"));
            float low = Mathf.Max(0, EditorGUILayout.FloatField("Seuil petits brins (m)", material.GetFloat("_ColorHeightMin")));
            float high = Mathf.Max(low + .01f, EditorGUILayout.FloatField("Seuil grands brins (m)", material.GetFloat("_ColorHeightMax")));
            float colorVariation = EditorGUILayout.Slider("Variation de couleur", material.GetFloat("_ColorVariation"), 0, 1);
            if (EditorGUI.EndChangeCheck())
            {
                Undo.RecordObject(material, "Modifier l'aspect de l'herbe");
                material.SetFloat("_BladeHeight", height); material.SetFloat("_BladeWidth", width);
                material.SetFloat("_HeightVariation", heightVariation); material.SetFloat("_WidthVariation", widthVariation);
                material.SetFloat("_Curvature", curve); material.SetFloat("_TopViewScale", overhead);
                material.SetColor("_GroundColor", root); material.SetColor("_BaseColor", small); material.SetColor("_TallColor", tall);
                material.SetFloat("_ColorHeightMin", low); material.SetFloat("_ColorHeightMax", high); material.SetFloat("_ColorVariation", colorVariation);
                EditorUtility.SetDirty(material); AssetDatabase.SaveAssetIfDirty(material); SceneView.RepaintAll();
            }
            EditorGUILayout.HelpBox("Ces reglages actualisent aussi les brins deja peints utilisant ce materiau. Les seuils concernent leur hauteur reelle, pas l'altitude du terrain.", MessageType.None);
        }

        private void SceneGUI(SceneView view)
        {
            var e = Event.current;
            if (e.rawType == EventType.MouseUp && _painting) { EndStroke(); e.Use(); return; }
            if (!brushEnabled || layer == null || layer.Data == null || Application.isPlaying || e.alt) return;
            _control = GUIUtility.GetControlID(FocusType.Passive);
            if (e.type == EventType.Layout) HandleUtility.AddDefaultControl(_control);
            Ray ray = HandleUtility.GUIPointToWorldRay(e.mousePosition);
            int count = Physics.RaycastNonAlloc(ray, _hits, 100000f, ~0, QueryTriggerInteraction.Ignore);
            float closest = float.PositiveInfinity; RaycastHit hit = default; Terrain terrain = null;
            for (int i = 0; i < count; i++)
                if (_hits[i].collider is TerrainCollider && _hits[i].distance < closest)
                { var candidate = _hits[i].collider.GetComponent<Terrain>(); if (candidate == null) continue; hit = _hits[i]; closest = hit.distance; terrain = candidate; }
            if (terrain == null) return;
            bool erase = mode == 1 || e.shift;
            Handles.color = erase ? new Color(1,.3f,.2f,.15f) : new Color(.2f,1,.45f,.13f);
            Handles.DrawSolidDisc(hit.point + hit.normal * .025f, hit.normal, radius);
            Handles.color = erase ? new Color(1,.35f,.2f) : new Color(.2f,1,.45f);
            Handles.DrawWireDisc(hit.point + hit.normal * .03f, hit.normal, radius);
            if (e.type == EventType.MouseMove) view.Repaint();
            if (e.type == EventType.MouseDown && e.button == 0)
            {
                Undo.IncrementCurrentGroup(); _undoGroup = Undo.GetCurrentGroup();
                Undo.SetCurrentGroupName(erase ? "Effacer herbe GPU" : "Peindre herbe GPU");
                Undo.RegisterCompleteObjectUndo(layer.Data, "Herbe GPU");
                if(layer.Coverage != null) Undo.RegisterCompleteObjectUndo(layer.Coverage, "Couverture herbe GPU");
                _painting = true; GUIUtility.hotControl = _control;
                Stamp(terrain, hit.point, erase); e.Use();
            }
            else if (e.type == EventType.MouseDrag && e.button == 0 && _painting)
            {
                if (Vector3.Distance(_lastStamp, hit.point) >= Mathf.Max(.12f, radius * .15f)) Stamp(terrain, hit.point, erase);
                e.Use();
            }
        }
        private void Stamp(Terrain terrain, Vector3 center, bool erase)
        {
            _brush.Stamp(layer, terrain, center, radius, density, maximumSlope, erase, _seed++);
            EditorUtility.SetDirty(layer.Data); _lastStamp = center;
            SceneView.RepaintAll(); Repaint();
        }
        private void EndStroke()
        {
            if (!_painting) return;
            _painting = false; GUIUtility.hotControl = 0; Undo.CollapseUndoOperations(_undoGroup);
            if (layer != null && layer.Data != null) AssetDatabase.SaveAssetIfDirty(layer.Data);
            if (layer != null && layer.Coverage != null) AssetDatabase.SaveAssetIfDirty(layer.Coverage);
        }
        public static PaintedIndirectGrass CreateForTerrain(Terrain terrain)
        {
            string scene = terrain.gameObject.scene.path;
            string folder = string.IsNullOrEmpty(scene) ? Package + "/Dessins" : Path.ChangeExtension(scene, null).Replace('\\','/') + "/VegetationGPU";
            EnsureFolder(folder);
            string path = AssetDatabase.GenerateUniqueAssetPath(folder + "/HerbePeinte.asset");
            var data = CreateInstance<IndirectGrassPaintData>(); AssetDatabase.CreateAsset(data, path);
            var go = new GameObject("Herbe_GPU_Peinte");
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(go, terrain.gameObject.scene);
            go.transform.position = terrain.transform.position;
            Undo.RegisterCreatedObjectUndo(go, "Creer couche d'herbe GPU");
            var result = go.AddComponent<PaintedIndirectGrass>();
            var so = new SerializedObject(result); so.FindProperty("paintData").objectReferenceValue = data;
            so.FindProperty("grassMaterial").objectReferenceValue = AssetDatabase.LoadAssetAtPath<Material>(Package + "/Herbe_ColinLeung.mat");
            so.FindProperty("cullingShader").objectReferenceValue = AssetDatabase.LoadAssetAtPath<ComputeShader>(Package + "/PaintedGrassCulling.compute");
            so.ApplyModifiedProperties(); EditorUtility.SetDirty(result); AssetDatabase.SaveAssetIfDirty(data);
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(go.scene); return result;
        }
        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path).Replace('\\','/'); EnsureFolder(parent); AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }
    }

    public sealed class GrassBrush
    {
        private readonly Dictionary<Vector2Int, List<Vector3>> _grid = new Dictionary<Vector2Int, List<Vector3>>();
        private int _version = -1;
        private IndirectGrassPaintData _cachedData;
        private float _spacing;
        private Matrix4x4 _matrix;
        public void Invalidate() => _version = -1;
        private Vector2Int Key(Vector3 p) => new Vector2Int(Mathf.FloorToInt(p.x / _spacing), Mathf.FloorToInt(p.z / _spacing));
        private void Insert(Vector3 p) { var key = Key(p); if (!_grid.TryGetValue(key, out var list)) { list = new List<Vector3>(); _grid.Add(key, list); } list.Add(p); }
        private bool Nearby(Vector3 p)
        {
            var key = Key(p); float squared = _spacing * _spacing;
            for (int z=-1;z<=1;z++)for(int x=-1;x<=1;x++) if (_grid.TryGetValue(key + new Vector2Int(x,z),out var points))
                foreach(var other in points) if ((new Vector2(p.x-other.x,p.z-other.z)).sqrMagnitude < squared && Mathf.Abs(p.y-other.y)<1) return true;
            return false;
        }
        public int Stamp(PaintedIndirectGrass layer, Terrain terrain, Vector3 center, float radius, float density, float maxSlope, bool erase, int seed)
        {
            if (layer == null || layer.Data == null || terrain == null) return 0;
            if(layer.Coverage != null && layer.FillTerrain == terrain)
            {
                var mask=layer.Coverage;var maskSize=terrain.terrainData.size;var maskOrigin=terrain.transform.position;
                int x0=Mathf.Clamp(Mathf.FloorToInt((center.x-radius-maskOrigin.x)/maskSize.x*mask.width),0,mask.width-1);
                int z0=Mathf.Clamp(Mathf.FloorToInt((center.z-radius-maskOrigin.z)/maskSize.z*mask.height),0,mask.height-1);
                int x1=Mathf.Clamp(Mathf.CeilToInt((center.x+radius-maskOrigin.x)/maskSize.x*mask.width),0,mask.width-1);
                int z1=Mathf.Clamp(Mathf.CeilToInt((center.z+radius-maskOrigin.z)/maskSize.z*mask.height),0,mask.height-1);
                int count=0;
                for(int z=z0;z<=z1;z++)for(int x=x0;x<=x1;x++)
                {
                    float u=x/(float)(mask.width-1),v=z/(float)(mask.height-1);
                    float dx=maskOrigin.x+u*maskSize.x-center.x,dz=maskOrigin.z+v*maskSize.z-center.z;
                    float distance=Mathf.Sqrt(dx*dx+dz*dz);if(distance>=radius)continue;
                    if(!erase && terrain.terrainData.GetSteepness(u,v)>maxSlope)continue;
                    float edge=Mathf.SmoothStep(0,1,Mathf.InverseLerp(radius*.65f,radius,distance));
                    var c=mask.GetPixel(x,z);c.r=erase?Mathf.Min(c.r,edge):Mathf.Max(c.r,1-edge);
                    if(!erase)c.g=1;mask.SetPixel(x,z,c);count++;
                }
                if(erase)layer.Data.Erase(layer.transform.InverseTransformPoint(center),radius/Mathf.Max(.001f,layer.transform.lossyScale.x));
                mask.Apply();EditorUtility.SetDirty(mask);layer.Refresh();Invalidate();return count;
            }
            if (erase) { int n = layer.Data.Erase(layer.transform.InverseTransformPoint(center), radius / Mathf.Max(.001f, layer.transform.lossyScale.x)); Invalidate(); return n; }
            float spacing = 1f / Mathf.Sqrt(Mathf.Max(1,density));
            if (_cachedData != layer.Data || _version != layer.Data.Version || !Mathf.Approximately(spacing,_spacing) || _matrix != layer.transform.localToWorldMatrix)
            {
                _spacing=spacing;_matrix=layer.transform.localToWorldMatrix;_grid.Clear();_cachedData=layer.Data;
                foreach(var p in layer.Data.Roots) Insert(layer.transform.TransformPoint(p));
            }
            var accepted = new List<Vector3>(); var random = new System.Random(seed);
            int attempts = Mathf.Min(3000,Mathf.CeilToInt(Mathf.PI * radius * radius * density * 2));
            var origin = terrain.transform.position; var size=terrain.terrainData.size;
            for(int i=0;i<attempts && layer.Data.Count+accepted.Count<500000;i++)
            {
                float angle=(float)random.NextDouble()*Mathf.PI*2;float distance=Mathf.Sqrt((float)random.NextDouble())*radius;
                Vector3 p=center+new Vector3(Mathf.Cos(angle),0,Mathf.Sin(angle))*distance;
                float u=(p.x-origin.x)/size.x,v=(p.z-origin.z)/size.z;if(u<0||u>1||v<0||v>1)continue;
                if(Vector3.Angle(terrain.terrainData.GetInterpolatedNormal(u,v),Vector3.up)>maxSlope)continue;
                p.y=terrain.SampleHeight(p)+origin.y;if(Nearby(p))continue;
                accepted.Add(layer.transform.InverseTransformPoint(p));Insert(p);
            }
            layer.Data.Add(accepted);_version=layer.Data.Version;return accepted.Count;
        }
    }

    [CustomEditor(typeof(PaintedIndirectGrass))]
    public sealed class PaintedIndirectGrassEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            DrawDefaultInspector(); var grass=(PaintedIndirectGrass)target;
            EditorGUILayout.LabelField("Brins",grass.BladeCount.ToString("N0"));
            if(GUILayout.Button("Ouvrir le pinceau")){Selection.activeGameObject=grass.gameObject;IndirectGrassPainterWindow.Open();}
            if(GUILayout.Button("Rafraichir")){grass.Refresh();SceneView.RepaintAll();}
        }
    }
}
