using UnityEditor;
using UnityEngine;

namespace MagmaFx.Editor
{
    /// <summary>Inspector de MagmaFxController : conseils selon le mode de masque, boutons de test (Play).</summary>
    [CustomEditor(typeof(MagmaFxController))]
    public sealed class MagmaFxControllerEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();

            var controller = (MagmaFxController)target;
            EditorGUILayout.Space();

            if (Application.isPlaying)
            {
                EditorGUILayout.LabelField("Test (en Play)", EditorStyles.boldLabel);
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("Ignite")) controller.Ignite();
                    if (GUILayout.Button("Extinguish")) controller.Extinguish();
                    if (GUILayout.Button("Flare")) controller.Flare();
                }
            }
            else
            {
                EditorGUILayout.HelpBox(
                    "Le magma (matériau en plus) n'apparaît qu'en mode Play ; la flamme se règle à la main en déplaçant l'objet 'MagmaFlame'.\n" +
                    "Zones mal repérées ? Coche 'Show Mask' en Play : blanc = enflammé. Ajuste 'Key Color' (pipette sur l'orange) puis les tolérances.",
                    MessageType.Info);
            }
        }
    }
}
