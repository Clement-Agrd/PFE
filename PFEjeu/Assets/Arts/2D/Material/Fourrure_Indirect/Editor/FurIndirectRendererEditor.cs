using UnityEditor;
using UnityEngine;

namespace PFE.Rendering.Editor
{
    [CustomEditor(typeof(FurIndirectRenderer))]
    public sealed class FurIndirectRendererEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();
            var fur = (FurIndirectRenderer)target;
            EditorGUILayout.Space();
            EditorGUILayout.HelpBox(Application.isPlaying ? fur.Status ?? "Initialisation..." :
                "Lancer Play pour voir les poils. Garder un materiau de sous-couche sur le Renderer.", MessageType.Info);
            using (new EditorGUI.DisabledScope(!Application.isPlaying))
                if (GUILayout.Button("Regenerer les poils")) fur.Rebuild();
        }
    }
}
