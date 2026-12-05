using LastSignal.Environment;
using UnityEditor;
using UnityEngine;

namespace LastSignal.Environment.Editor
{
    [CustomEditor(typeof(IslandEnvironmentPopulator))]
    public sealed class IslandEnvironmentPopulatorEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            DrawDefaultInspector();
            serializedObject.ApplyModifiedProperties();

            var populator = (IslandEnvironmentPopulator)target;
            if (populator == null)
                return;

            EditorGUILayout.Space(10f);
            EditorGUILayout.LabelField("Island Environment Tool", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                "Recommended: assign URP/SpeedTree prefabs → Populate Nature → Setup Atmosphere.\n" +
                "Do not carve lakes/rivers when restoring from TerrainData_Backup. Trees use Terrain treeInstances.",
                MessageType.Info);

            EditorGUILayout.Space(4f);

            using (new EditorGUI.DisabledScope(EditorApplication.isPlaying))
            {
                if (GUILayout.Button("Refresh Exclusion Zones", GUILayout.Height(24f)))
                {
                    Undo.RecordObject(populator, "Refresh Exclusion Zones");
                    populator.RefreshExclusionZones();
                    EditorUtility.SetDirty(populator);
                }

                EditorGUILayout.Space(6f);

                if (ButtonStep("1. Save Terrain Snapshot"))
                {
                    populator.SaveTerrainSnapshot();
                    EditorUtility.SetDirty(populator);
                }

                if (ButtonStep("2. Carve Lake & Coastal River"))
                {
                    populator.CarveLakeAndCoastalRiver();
                    EditorUtility.SetDirty(populator);
                }

                if (ButtonStep("3. Populate Nature (Trees, Rocks, Bushes)"))
                {
                    populator.PopulateNature();
                    EditorUtility.SetDirty(populator);
                }

                if (ButtonStep("4. Setup Atmosphere & Ocean"))
                {
                    populator.SetupAtmosphereAndOcean();
                    EditorUtility.SetDirty(populator);
                }

                EditorGUILayout.Space(8f);
                EditorGUILayout.LabelField("Cleanup", EditorStyles.boldLabel);

                if (GUILayout.Button("Clear Populated Nature", GUILayout.Height(28f)))
                {
                    populator.ClearPopulatedNature();
                    EditorUtility.SetDirty(populator);
                }

                GUI.backgroundColor = new Color(1f, 0.75f, 0.75f);
                if (GUILayout.Button("Restore Terrain Snapshot", GUILayout.Height(28f)))
                {
                    populator.RestoreTerrainSnapshot();
                    EditorUtility.SetDirty(populator);
                }

                GUI.backgroundColor = Color.white;
            }
        }

        private static bool ButtonStep(string label)
        {
            return GUILayout.Button(label, GUILayout.Height(32f));
        }
    }
}
