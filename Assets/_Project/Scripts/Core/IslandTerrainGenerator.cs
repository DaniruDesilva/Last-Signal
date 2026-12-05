using UnityEngine;

namespace LastSignal.Core
{
    /// <summary>
    /// Procedural tropical island heightmap + splat painter for a Terrain (intended 250x250).
    /// Use Context Menu or the custom Inspector button to regenerate with the current seed/sliders.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Terrain))]
    public sealed class IslandTerrainGenerator : MonoBehaviour
    {
        private const float SandMaxHeight = 5.5f;
        private const float RockSlopeDegrees = 28f;

        [Header("Seed")]
        [SerializeField] private int seed = 42;

        [Header("Island Shape")]
        [SerializeField, Range(0.28f, 0.48f)] private float islandRadius = 0.40f;
        [SerializeField, Range(0.02f, 0.18f)] private float coastNoiseStrength = 0.10f;
        [SerializeField, Range(0.01f, 0.12f)] private float borderFalloff = 0.06f;
        [SerializeField, Range(0f, 8f)] private float underwaterDepth = 2.5f;

        [Header("Noise")]
        [SerializeField, Range(1, 8)] private int noiseOctaves = 5;
        [SerializeField, Range(0.5f, 8f)] private float noiseScale = 3.2f;
        [SerializeField, Range(0f, 1f)] private float noisePersistence = 0.48f;
        [SerializeField, Range(1.5f, 3.5f)] private float noiseLacunarity = 2.15f;
        [SerializeField, Range(0f, 1f)] private float domainWarp = 0.22f;
        [SerializeField, Range(2f, 30f)] private float noiseHeightMeters = 14f;
        [SerializeField, Range(0f, 16f)] private float baseElevationMeters = 6f;

        [Header("Gameplay Zones (UV 0-1)")]
        [SerializeField] private Vector2 beachUv = new Vector2(0.50f, 0.22f);
        [SerializeField, Range(8f, 48f)] private float beachRadiusMeters = 28f;
        [SerializeField, Range(1f, 12f)] private float beachHeightMeters = 4f;

        [SerializeField] private Vector2 campUv = new Vector2(0.50f, 0.52f);
        [SerializeField, Range(8f, 48f)] private float campRadiusMeters = 24f;
        [SerializeField, Range(4f, 20f)] private float campHeightMeters = 10f;

        [SerializeField] private Vector2 peakUv = new Vector2(0.50f, 0.80f);
        [SerializeField, Range(6f, 32f)] private float peakRadiusMeters = 14f;
        [SerializeField, Range(12f, 40f)] private float peakHeightMeters = 25f;

        [Header("Walkable Ramps")]
        [SerializeField, Range(6f, 28f)] private float rampHalfWidthMeters = 14f;
        [SerializeField, Range(0.4f, 1f)] private float rampBlendStrength = 0.85f;

        [Header("Splat Paint")]
        [SerializeField, Range(0f, 12f)] private float grassMaxSlopeDegrees = 18f;
        [SerializeField, Range(0.5f, 8f)] private float splatBlendMeters = 2.5f;

        private Terrain _terrain;

        private void Awake()
        {
            CacheTerrain();
        }

        private void OnValidate()
        {
            CacheTerrain();
        }

        private void CacheTerrain()
        {
            if (_terrain == null)
                _terrain = GetComponent<Terrain>();
        }

        /// <summary>
        /// HLSL-style smoothstep(edge0, edge1, x) → 0..1 hermite.
        /// Do not use Mathf.SmoothStep here: that API lerps from→to using t, not edge-range evaluation.
        /// </summary>
        private static float SmoothStepRange(float edge0, float edge1, float x)
        {
            if (Mathf.Approximately(edge0, edge1))
                return x < edge0 ? 0f : 1f;

            float t = Mathf.Clamp01((x - edge0) / (edge1 - edge0));
            return t * t * (3f - 2f * t);
        }

        [ContextMenu("Generate Island")]
        public void GenerateIsland()
        {
            CacheTerrain();
            if (_terrain == null || _terrain.terrainData == null)
            {
                Debug.LogError($"{nameof(IslandTerrainGenerator)} requires a Terrain with TerrainData.", this);
                return;
            }

            TerrainData data = _terrain.terrainData;
            int res = data.heightmapResolution;
            float terrainWidth = data.size.x;
            float terrainLength = data.size.z;
            float terrainHeight = data.size.y;

            if (terrainHeight < peakHeightMeters + 2f)
            {
                Debug.LogWarning(
                    $"{nameof(IslandTerrainGenerator)}: TerrainData height ({terrainHeight:F1}m) is lower than Peak ({peakHeightMeters:F1}m). Raise Terrain height scale.",
                    this);
            }

            float[,] heights = new float[res, res];
            Vector2 noiseOffset = SeedToOffset(seed);
            float minM = float.PositiveInfinity;
            float maxM = float.NegativeInfinity;

            for (int y = 0; y < res; y++)
            {
                float v = y / (float)(res - 1);
                for (int x = 0; x < res; x++)
                {
                    float u = x / (float)(res - 1);
                    float heightMeters = SampleIslandHeightMeters(u, v, noiseOffset, terrainWidth, terrainLength);
                    // Outer shelf may go slightly negative before clamp; store meters then normalize once.
                    if (heightMeters < minM) minM = heightMeters;
                    if (heightMeters > maxM) maxM = heightMeters;
                    heights[y, x] = Mathf.Clamp01(heightMeters / terrainHeight);
                }
            }

            data.SetHeights(0, 0, heights);
            TryPaintSplatmap(data);
            _terrain.Flush();

            Debug.Log($"Island generated: min={minM:F2}m, max={maxM:F2}m, size={data.size}", this);
        }

        private float SampleIslandHeightMeters(
            float u,
            float v,
            Vector2 noiseOffset,
            float terrainWidth,
            float terrainLength)
        {
            float warpedU = u;
            float warpedV = v;
            if (domainWarp > 0f)
            {
                float wx = FractalNoise(u + 3.1f, v + 1.7f, noiseOffset + new Vector2(19.2f, 7.4f));
                float wy = FractalNoise(u + 8.3f, v + 4.9f, noiseOffset + new Vector2(2.6f, 13.8f));
                warpedU = u + (wx * 2f - 1f) * domainWarp;
                warpedV = v + (wy * 2f - 1f) * domainWarp;
            }

            float n = FractalNoise(warpedU * noiseScale, warpedV * noiseScale, noiseOffset);
            float shapedNoise = Mathf.Pow(Mathf.Max(0f, n), 1.15f);
            float organic = baseElevationMeters + shapedNoise * noiseHeightMeters;

            float falloff = IslandFalloff(u, v, noiseOffset);
            float border = BorderMask(u, v);
            float height = organic * falloff * border - underwaterDepth * (1f - falloff);

            height = BlendFlatZone(height, u, v, beachUv, beachRadiusMeters, beachHeightMeters, terrainWidth, terrainLength, 1f);
            height = BlendFlatZone(height, u, v, campUv, campRadiusMeters, campHeightMeters, terrainWidth, terrainLength, 1f);
            height = BlendFlatZone(height, u, v, peakUv, peakRadiusMeters, peakHeightMeters, terrainWidth, terrainLength, 1f);

            height = BlendRamp(
                height, u, v,
                beachUv, beachHeightMeters,
                campUv, campHeightMeters,
                terrainWidth, terrainLength);

            height = BlendRamp(
                height, u, v,
                campUv, campHeightMeters,
                peakUv, peakHeightMeters,
                terrainWidth, terrainLength);

            // Keep outer rim at / below sea floor so coasts stay open (clamped to 0m on write).
            height = Mathf.Lerp(height, 0f, 1f - border);
            return height;
        }

        private float IslandFalloff(float u, float v, Vector2 noiseOffset)
        {
            float dx = u - 0.5f;
            float dy = v - 0.5f;
            float dist = Mathf.Sqrt(dx * dx + dy * dy);
            float angle = Mathf.Atan2(dy, dx);

            float cove = Mathf.PerlinNoise(
                Mathf.Cos(angle) * 0.5f + 0.5f + noiseOffset.x * 0.01f,
                Mathf.Sin(angle) * 0.5f + 0.5f + noiseOffset.y * 0.01f);

            float detail = Mathf.PerlinNoise(
                u * 6.5f + noiseOffset.x,
                v * 6.5f + noiseOffset.y);

            float radius = islandRadius * (1f + (cove * 2f - 1f) * coastNoiseStrength + (detail * 2f - 1f) * coastNoiseStrength * 0.35f);
            radius = Mathf.Max(0.18f, radius);

            float inner = radius * 0.55f;
            return 1f - SmoothStepRange(inner, radius, dist);
        }

        private float BorderMask(float u, float v)
        {
            float w = Mathf.Max(0.001f, borderFalloff);
            float mx = Mathf.Min(SmoothStepRange(0f, w, u), SmoothStepRange(0f, w, 1f - u));
            float my = Mathf.Min(SmoothStepRange(0f, w, v), SmoothStepRange(0f, w, 1f - v));
            return Mathf.Min(mx, my);
        }

        private static float BlendFlatZone(
            float height,
            float u,
            float v,
            Vector2 centerUv,
            float radiusMeters,
            float targetHeight,
            float terrainWidth,
            float terrainLength,
            float strength)
        {
            float dx = (u - centerUv.x) * terrainWidth;
            float dy = (v - centerUv.y) * terrainLength;
            float dist = Mathf.Sqrt(dx * dx + dy * dy);
            float t = 1f - SmoothStepRange(0f, Mathf.Max(0.01f, radiusMeters), dist);
            t *= strength;
            return Mathf.Lerp(height, targetHeight, t);
        }

        private float BlendRamp(
            float height,
            float u,
            float v,
            Vector2 aUv,
            float aHeight,
            Vector2 bUv,
            float bHeight,
            float terrainWidth,
            float terrainLength)
        {
            Vector2 point = new Vector2(u * terrainWidth, v * terrainLength);
            Vector2 a = new Vector2(aUv.x * terrainWidth, aUv.y * terrainLength);
            Vector2 b = new Vector2(bUv.x * terrainWidth, bUv.y * terrainLength);
            Vector2 ab = b - a;
            float abLenSq = ab.sqrMagnitude;
            if (abLenSq < 0.0001f)
                return height;

            float t = Mathf.Clamp01(Vector2.Dot(point - a, ab) / abLenSq);
            Vector2 closest = a + ab * t;
            float dist = Vector2.Distance(point, closest);
            float influence = 1f - SmoothStepRange(0f, rampHalfWidthMeters, dist);
            influence *= rampBlendStrength;
            if (influence <= 0f)
                return height;

            float pathHeight = Mathf.Lerp(aHeight, bHeight, t);
            // Softly lift dips and shave spikes so the corridor stays walkable.
            float blended = Mathf.Lerp(height, pathHeight, influence);
            if (height < pathHeight)
                blended = Mathf.Lerp(height, pathHeight, Mathf.Sqrt(influence));
            return blended;
        }

        private void TryPaintSplatmap(TerrainData data)
        {
            TerrainLayer[] layers = data.terrainLayers;
            if (layers == null || layers.Length < 3)
            {
                Debug.LogWarning(
                    $"{nameof(IslandTerrainGenerator)}: Assign at least 3 TerrainLayers (0 Sand, 1 Grass, 2 Rock) to auto-paint splats.",
                    this);
                return;
            }

            int aw = data.alphamapWidth;
            int ah = data.alphamapHeight;
            int layerCount = layers.Length;
            float[,,] map = new float[ah, aw, layerCount];
            float blend = Mathf.Max(0.01f, splatBlendMeters);

            for (int y = 0; y < ah; y++)
            {
                float v = y / (float)(ah - 1);
                for (int x = 0; x < aw; x++)
                {
                    float u = x / (float)(aw - 1);
                    float height = data.GetInterpolatedHeight(u, v);
                    float steepness = data.GetSteepness(u, v);

                    float sand = 1f - SmoothStepRange(SandMaxHeight - blend, SandMaxHeight + blend, height);
                    float rock = SmoothStepRange(RockSlopeDegrees - 4f, RockSlopeDegrees + 6f, steepness);
                    float grassFlat = 1f - SmoothStepRange(grassMaxSlopeDegrees, grassMaxSlopeDegrees + 10f, steepness);
                    float midElevation = SmoothStepRange(SandMaxHeight - blend, SandMaxHeight + blend, height);
                    float grass = midElevation * grassFlat * (1f - rock);

                    float w0 = sand * (1f - rock);
                    float w1 = grass;
                    float w2 = rock + sand * rock * 0.25f;

                    float sum = w0 + w1 + w2;
                    if (sum < 1e-4f)
                    {
                        w0 = height < SandMaxHeight ? 1f : 0f;
                        w1 = height < SandMaxHeight ? 0f : 1f;
                        w2 = 0f;
                        sum = 1f;
                    }

                    map[y, x, 0] = w0 / sum;
                    map[y, x, 1] = w1 / sum;
                    map[y, x, 2] = w2 / sum;

                    for (int i = 3; i < layerCount; i++)
                        map[y, x, i] = 0f;
                }
            }

            data.SetAlphamaps(0, 0, map);
        }

        private float FractalNoise(float x, float y, Vector2 offset)
        {
            float amp = 1f;
            float freq = 1f;
            float sum = 0f;
            float ampSum = 0f;

            for (int i = 0; i < noiseOctaves; i++)
            {
                sum += Mathf.PerlinNoise(x * freq + offset.x, y * freq + offset.y) * amp;
                ampSum += amp;
                amp *= noisePersistence;
                freq *= noiseLacunarity;
            }

            return ampSum > 0f ? sum / ampSum : 0f;
        }

        private static Vector2 SeedToOffset(int s)
        {
            float x = (s * 0.754877666f % 1f + 1f) % 1f * 1000f;
            float y = (s * 0.569840291f % 1f + 1f) % 1f * 1000f;
            return new Vector2(x, y);
        }
    }
}
