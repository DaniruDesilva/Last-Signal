using UnityEngine;

namespace LastSignal.Environment
{
    /// <summary>
    /// Serializable backup of TerrainData heightmap + alphamap for restore after river carving.
    /// </summary>
    [CreateAssetMenu(
        fileName = "TerrainSnapshot",
        menuName = "Last Signal/Terrain Snapshot",
        order = 50)]
    public sealed class TerrainSnapshotAsset : ScriptableObject
    {
        [SerializeField] private int heightmapResolution;
        [SerializeField] private int alphamapWidth;
        [SerializeField] private int alphamapHeight;
        [SerializeField] private int alphamapLayers;
        [SerializeField] private float[] heightsFlat;
        [SerializeField] private float[] alphamapsFlat;

        public bool HasData =>
            heightsFlat != null &&
            heightsFlat.Length > 0 &&
            heightmapResolution > 0;

        public void Capture(TerrainData data)
        {
            if (data == null)
                return;

            heightmapResolution = data.heightmapResolution;
            float[,] heights = data.GetHeights(0, 0, heightmapResolution, heightmapResolution);
            heightsFlat = new float[heightmapResolution * heightmapResolution];
            for (int y = 0; y < heightmapResolution; y++)
            {
                for (int x = 0; x < heightmapResolution; x++)
                    heightsFlat[y * heightmapResolution + x] = heights[y, x];
            }

            alphamapWidth = data.alphamapWidth;
            alphamapHeight = data.alphamapHeight;
            alphamapLayers = data.alphamapLayers;
            float[,,] alphas = data.GetAlphamaps(0, 0, alphamapWidth, alphamapHeight);
            alphamapsFlat = new float[alphamapWidth * alphamapHeight * alphamapLayers];
            int i = 0;
            for (int y = 0; y < alphamapHeight; y++)
            {
                for (int x = 0; x < alphamapWidth; x++)
                {
                    for (int l = 0; l < alphamapLayers; l++)
                        alphamapsFlat[i++] = alphas[y, x, l];
                }
            }
        }

        public bool TryRestore(TerrainData data)
        {
            if (data == null || !HasData)
                return false;

            if (data.heightmapResolution != heightmapResolution)
            {
                Debug.LogError(
                    $"{nameof(TerrainSnapshotAsset)}: heightmap resolution mismatch " +
                    $"(snapshot {heightmapResolution}, terrain {data.heightmapResolution}).");
                return false;
            }

            float[,] heights = new float[heightmapResolution, heightmapResolution];
            for (int y = 0; y < heightmapResolution; y++)
            {
                for (int x = 0; x < heightmapResolution; x++)
                    heights[y, x] = heightsFlat[y * heightmapResolution + x];
            }

            data.SetHeights(0, 0, heights);

            if (alphamapsFlat != null &&
                alphamapsFlat.Length > 0 &&
                data.alphamapWidth == alphamapWidth &&
                data.alphamapHeight == alphamapHeight &&
                data.alphamapLayers == alphamapLayers)
            {
                float[,,] alphas = new float[alphamapHeight, alphamapWidth, alphamapLayers];
                int i = 0;
                for (int y = 0; y < alphamapHeight; y++)
                {
                    for (int x = 0; x < alphamapWidth; x++)
                    {
                        for (int l = 0; l < alphamapLayers; l++)
                            alphas[y, x, l] = alphamapsFlat[i++];
                    }
                }

                data.SetAlphamaps(0, 0, alphas);
            }

            return true;
        }
    }
}
