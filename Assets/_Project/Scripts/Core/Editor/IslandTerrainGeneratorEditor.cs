using UnityEditor;
using UnityEngine;

namespace LastSignal.Core
{
    [CustomEditor(typeof(IslandTerrainGenerator))]
    public sealed class IslandTerrainGeneratorEditor : Editor
    {
        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            DrawDefaultInspector();
            serializedObject.ApplyModifiedProperties();

            EditorGUILayout.Space(8f);

            var generator = (IslandTerrainGenerator)target;
            using (new EditorGUI.DisabledScope(generator == null))
            {
                if (GUILayout.Button("Generate Island", GUILayout.Height(32f)))
                    Generate(generator);
            }
        }

        private static void Generate(IslandTerrainGenerator generator)
        {
            var terrain = generator.GetComponent<Terrain>();
            if (terrain == null || terrain.terrainData == null)
            {
                Debug.LogError("IslandTerrainGenerator needs a Terrain with TerrainData.", generator);
                return;
            }

            Undo.RegisterCompleteObjectUndo(terrain.terrainData, "Generate Island");
            Undo.RecordObject(generator, "Generate Island");
            generator.GenerateIsland();
            EditorUtility.SetDirty(terrain.terrainData);
            EditorUtility.SetDirty(generator);
        }
    }
}
