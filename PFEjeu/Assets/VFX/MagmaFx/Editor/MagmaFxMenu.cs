using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace MagmaFx.Editor
{
    /// <summary>
    /// Installeur :
    ///   Tools > Magma FX > 1 Installer                       : crée les matériaux M_MagmaOverlay / M_MagmaFlame / M_MagmaEmbers dans Assets/MagmaFx/Materials
    ///   Tools > Magma FX > 2 Ajouter à la sélection          : ajoute MagmaFxController sur l'ennemi sélectionné + crée la flamme du crâne
    ///   Tools > Magma FX > 3 Vérifier URP                    : HDR (bloom)
    /// Tout est annulable (Ctrl+Z). Sur un prefab : fais-le dans le mode Prefab (double-clic sur le prefab) puis sauvegarde.
    /// </summary>
    public static class MagmaFxMenu
    {
        #region Constantes
        private const string Root = "Assets/MagmaFx";
        private const string MaterialsDir = Root + "/Materials";
        private const string TexturesDir = Root + "/Textures";
        private const string FlameObjectName = "MagmaFlame";
        private const string EmbersObjectName = "MagmaEmbers";
        private const float SkullHeightFraction = 0.98f;      // la flamme naît à ce % de la hauteur du modèle
        private const float FlameLift = 0.02f;                // petit décalage vers le haut (m, en espace monde)
        #endregion

        #region Menu
        [MenuItem("Tools/Magma FX/1 Installer (matériaux)")]
        public static void Install()
        {
            AssetDatabase.Refresh();
            EnsureFolder(MaterialsDir);
            LoadOrCreateOverlayMaterial();
            LoadOrCreateParticleMaterial("M_MagmaFlame", "T_MagmaFlame", 0.9f);
            LoadOrCreateParticleMaterial("M_MagmaEmbers", "T_MagmaSpark", 1.6f);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[MagmaFx] Matériaux créés dans " + MaterialsDir + ". Sélectionne ton ennemi puis Tools > Magma FX > 2 Ajouter à la sélection.");
        }

        [MenuItem("Tools/Magma FX/2 Ajouter à la sélection (magma + flamme)")]
        public static void AddToSelection()
        {
            GameObject selected = Selection.activeGameObject;
            if (selected == null)
            {
                Debug.LogError("[MagmaFx] Sélectionne d'abord l'ennemi (objet racine du modèle) dans la Hierarchy.");
                return;
            }
            if (selected.GetComponent<MagmaFxController>() != null)
            {
                Debug.LogWarning("[MagmaFx] " + selected.name + " a déjà un MagmaFxController.");
                return;
            }

            Install();      // idempotent : garantit que les matériaux existent
            var overlay = AssetDatabase.LoadAssetAtPath<Material>(MaterialsDir + "/M_MagmaOverlay.mat");
            var flameMaterial = AssetDatabase.LoadAssetAtPath<Material>(MaterialsDir + "/M_MagmaFlame.mat");
            var embersMaterial = AssetDatabase.LoadAssetAtPath<Material>(MaterialsDir + "/M_MagmaEmbers.mat");

            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();

            var controller = Undo.AddComponent<MagmaFxController>(selected);      // Reset() choisit le plus gros renderer
            Renderer main = FirstRenderer(controller);

            ParticleSystem flame = CreateParticles(FlameObjectName, MagmaParticleKind.Flame, selected.transform, flameMaterial);
            ParticleSystem embers = CreateParticles(EmbersObjectName, MagmaParticleKind.Embers, flame.transform, embersMaterial);
            PlaceOnSkull(flame.transform, main, selected.transform);

            var so = new SerializedObject(controller);
            so.FindProperty("overlayMaterial").objectReferenceValue = overlay;
            so.FindProperty("flame").objectReferenceValue = flame;
            so.FindProperty("embers").objectReferenceValue = embers;
            so.FindProperty("flameScale").floatValue = SuggestFlameScale(main);
            so.FindProperty("overlayMode").enumValueIndex = (int)SuggestMode(main);
            so.ApplyModifiedProperties();

            Undo.CollapseUndoOperations(group);
            Selection.activeGameObject = selected;
            EditorGUIUtility.PingObject(flame);
            Debug.Log("[MagmaFx] Ajouté sur '" + selected.name + "'. 1) Déplace '" + FlameObjectName + "' sur le crâne si besoin. " +
                      "2) Si les zones ne s'allument pas : coche 'Show Mask' et ajuste 'Key Color' / tolérances. 3) Lance 'Vérifier URP' pour le bloom.", selected);
        }

        [MenuItem("Tools/Magma FX/2 Ajouter à la sélection (magma + flamme)", true)]
        private static bool ValidateAddToSelection() => Selection.activeGameObject != null;

        [MenuItem("Tools/Magma FX/3 Vérifier URP (HDR)")]
        public static void CheckUrp()
        {
            RenderPipelineAsset asset = GraphicsSettings.currentRenderPipeline;
            if (asset == null)
            {
                Debug.LogError("[MagmaFx] Aucun Render Pipeline Asset actif : le kit cible URP.");
                return;
            }

            var so = new SerializedObject(asset);
            SerializedProperty hdr = so.FindProperty("m_SupportsHDR");
            if (hdr == null) Debug.LogWarning("[MagmaFx] Réglage HDR introuvable dans cette version d'URP : vérifie-le à la main (Quality > HDR).");
            else if (hdr.boolValue) Debug.Log("[MagmaFx] HDR : OK.");
            else Debug.LogWarning("[MagmaFx] HDR est DÉSACTIVÉ dans l'asset URP : active-le, sinon le magma ne dépasse pas 1 et ne fait pas de bloom.");
            Debug.Log("[MagmaFx] Pour le bloom : un Volume avec l'override Bloom (seuil ~1) et Post Processing activé sur la caméra.");
        }
        #endregion

        #region Flamme
        private static ParticleSystem CreateParticles(string name, MagmaParticleKind kind, Transform parent, Material material)
        {
            var go = new GameObject(name);
            Undo.RegisterCreatedObjectUndo(go, "Magma FX");
            go.transform.SetParent(parent, false);
            var system = go.AddComponent<ParticleSystem>();
            MagmaParticleSetup.Configure(system, kind);
            go.GetComponent<ParticleSystemRenderer>().sharedMaterial = material;
            MagmaParticleSetup.Apply(system, kind, 1f, 0f);
            return system;
        }

        /// <summary>Place la flamme au sommet du modèle, centrée (le crâne est supposé en haut ; sinon déplace l'objet à la main).</summary>
        private static void PlaceOnSkull(Transform flame, Renderer main, Transform root)
        {
            if (main == null) return;
            Bounds bounds = main.bounds;
            var world = new Vector3(bounds.center.x, bounds.min.y + bounds.size.y * SkullHeightFraction + FlameLift, bounds.center.z);
            flame.position = world;
        }

        private static float SuggestFlameScale(Renderer main)
        {
            if (main == null) return 1f;
            return Mathf.Clamp(main.bounds.size.y * 0.6f, 0.3f, 3f);     // flamme ~ 60 % de la hauteur : "petite" mais lisible
        }
        #endregion

        #region Détection
        private static Renderer FirstRenderer(MagmaFxController controller)
        {
            var so = new SerializedObject(controller);
            SerializedProperty targets = so.FindProperty("targets");
            return targets != null && targets.arraySize > 0 ? targets.GetArrayElementAtIndex(0).objectReferenceValue as Renderer : null;
        }

        /// <summary>Un seul sous-mesh : AppendMaterial (le plus léger). Plusieurs : ChildRenderer.</summary>
        private static MagmaOverlayMode SuggestMode(Renderer main)
        {
            Mesh mesh = null;
            if (main is SkinnedMeshRenderer skinned) mesh = skinned.sharedMesh;
            else if (main != null) mesh = main.GetComponent<MeshFilter>() != null ? main.GetComponent<MeshFilter>().sharedMesh : null;
            return mesh != null && mesh.subMeshCount > 1 ? MagmaOverlayMode.ChildRenderer : MagmaOverlayMode.AppendMaterial;
        }
        #endregion

        #region Matériaux
        private static Material LoadOrCreateOverlayMaterial()
        {
            Material material = LoadOrCreateMaterial("M_MagmaOverlay", "MagmaFx/MagmaOverlay");
            EditorUtility.SetDirty(material);
            return material;
        }

        private static Material LoadOrCreateParticleMaterial(string name, string textureName, float intensity)
        {
            Material material = LoadOrCreateMaterial(name, "MagmaFx/Particle");
            material.SetTexture("_MainTex", AssetDatabase.LoadAssetAtPath<Texture2D>(TexturesDir + "/" + textureName + ".png"));
            material.SetFloat("_Intensity", intensity);
            material.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            material.SetFloat("_DstBlend", (float)BlendMode.One);       // additif
            EditorUtility.SetDirty(material);
            return material;
        }

        private static Material LoadOrCreateMaterial(string name, string shaderName)
        {
            Shader shader = Shader.Find(shaderName);
            if (shader == null)
                throw new System.InvalidOperationException("[MagmaFx] Shader introuvable : " + shaderName + ". Regarde la Console (erreur de compilation ? URP installé ?).");

            string path = MaterialsDir + "/" + name + ".mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                material = new Material(shader) { name = name };
                AssetDatabase.CreateAsset(material, path);
            }
            else
            {
                material.shader = shader;
            }
            return material;
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path).Replace('\\', '/');
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }
        #endregion
    }
}
