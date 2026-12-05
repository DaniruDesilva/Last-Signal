using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace LastSignal.Environment
{
    [Serializable]
    public struct ExclusionZone
    {
        public string name;
        public Transform target;
        public Vector3 fallbackWorldPos;
        public float radius;

        public Vector3 ResolveWorldPosition()
        {
            return target != null ? target.position : fallbackWorldPos;
        }
    }

    /// <summary>
    /// Nature population and URP atmosphere setup for the island Terrain.
    /// Attach to the scene Terrain. Drive via the custom Inspector (Editor folder).
    /// Does not generate terrain heightmaps; lake/river carving is optional and unused by the restore flow.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Terrain))]
    public sealed class IslandEnvironmentPopulator : MonoBehaviour
    {
        private const string RocksContainerName = "Environment_Rocks";
        private const string FoliageContainerName = "Environment_Foliage";
        private const string TreesContainerName = "Environment_Trees";
        private const string OceanMaterialPath = "Assets/_Project/Art/Mat_RealisticOcean.mat";
        private const string OceanNormalPath = "Assets/TerrainSampleAssets/Prefabs/Water/Textures/Water_Normal.png";
        private const string SnapshotAssetPath = "Assets/_Project/ScriptableObjects/TerrainSnapshot_IslandBackup.asset";
        private const float SandMaxHeightMeters = 5.5f;
        private const float RockCliffSlopeDegrees = 20f;

        [Header("Backup")]
        [SerializeField] private TerrainSnapshotAsset terrainSnapshot;

        [Header("Exclusion Zones")]
        [SerializeField] private List<ExclusionZone> exclusionZones = new List<ExclusionZone>();

        [Header("Prefabs")]
        [SerializeField] private GameObject[] treePrefabs;
        [SerializeField] private GameObject[] rockPrefabs;
        [SerializeField] private GameObject[] bushPrefabs;

        [Header("Population")]
        [SerializeField] private int randomSeed = 42;
        [SerializeField, Range(0, 2000)] private int treeCount = 165;
        [SerializeField, Range(0, 800)] private int rockCount = 130;
        [SerializeField, Range(0, 2000)] private int bushCount = 400;
        [SerializeField] private float minTreeSpacingMeters = 4.2f;

        [Header("Heights & Slopes")]
        [SerializeField] private float seaLevelY = 0f;
        [SerializeField] private float minTreeHeight = 4.5f;
        [SerializeField, Range(5f, 60f)] private float maxTreeSlope = 26f;

        [Header("Water Carve (optional — do not run during backup restore)")]
        [SerializeField] private Vector2 lakeUv = new Vector2(0.38f, 0.48f);
        [SerializeField, Range(8f, 40f)] private float lakeRadiusMeters = 22f;
        [SerializeField, Range(3f, 16f)] private float riverHalfWidthMeters = 7f;
        [SerializeField, Range(6f, 28f)] private float bankBlendMeters = 14f;

        private Terrain _terrain;
        private Transform _rocksRoot;
        private Transform _foliageRoot;
        private Transform _treesRoot;
        private readonly List<Vector2> _treeWorldPositionsXZ = new List<Vector2>(256);
        private readonly List<Vector2> _rockWorldPositionsXZ = new List<Vector2>(256);

        // Normalized 0..1 mask of carved water (heightmap resolution). Cleared on restore.
        private float[,] _waterCarveMask;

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

        private TerrainData Data
        {
            get
            {
                CacheTerrain();
                return _terrain != null ? _terrain.terrainData : null;
            }
        }

        // ─── Public API (Inspector buttons) ───────────────────────────────────

        [ContextMenu("1. Save Terrain Snapshot")]
        public void SaveTerrainSnapshot()
        {
            TerrainData data = Data;
            if (data == null)
            {
                Debug.LogError($"{nameof(IslandEnvironmentPopulator)} needs TerrainData.", this);
                return;
            }

#if UNITY_EDITOR
            if (terrainSnapshot == null)
            {
                terrainSnapshot = AssetDatabase.LoadAssetAtPath<TerrainSnapshotAsset>(SnapshotAssetPath);
                if (terrainSnapshot == null)
                {
                    terrainSnapshot = ScriptableObject.CreateInstance<TerrainSnapshotAsset>();
                    AssetDatabase.CreateAsset(terrainSnapshot, SnapshotAssetPath);
                }
            }

            Undo.RecordObject(terrainSnapshot, "Save Terrain Snapshot");
#endif
            if (terrainSnapshot == null)
            {
                terrainSnapshot = ScriptableObject.CreateInstance<TerrainSnapshotAsset>();
                terrainSnapshot.name = "TerrainSnapshot_Runtime";
            }

            terrainSnapshot.Capture(data);
#if UNITY_EDITOR
            EditorUtility.SetDirty(terrainSnapshot);
            EditorUtility.SetDirty(this);
            AssetDatabase.SaveAssets();
#endif
            Debug.Log($"{nameof(IslandEnvironmentPopulator)}: terrain snapshot saved.", this);
        }

        [ContextMenu("Restore Terrain Snapshot")]
        public void RestoreTerrainSnapshot()
        {
            TerrainData data = Data;
            if (data == null)
            {
                Debug.LogError($"{nameof(IslandEnvironmentPopulator)} needs TerrainData.", this);
                return;
            }

            if (terrainSnapshot == null || !terrainSnapshot.HasData)
            {
                Debug.LogWarning($"{nameof(IslandEnvironmentPopulator)}: no snapshot to restore.", this);
                return;
            }

#if UNITY_EDITOR
            Undo.RegisterCompleteObjectUndo(data, "Restore Terrain Snapshot");
#endif
            if (!terrainSnapshot.TryRestore(data))
                return;

            _waterCarveMask = null;
            _terrain.Flush();
#if UNITY_EDITOR
            EditorUtility.SetDirty(data);
#endif
            Debug.Log($"{nameof(IslandEnvironmentPopulator)}: terrain snapshot restored.", this);
        }

        [ContextMenu("Refresh Exclusion Zones")]
        public void RefreshExclusionZones()
        {
            EnsureDefaultExclusionZones();
            BindExclusionZoneTargets();
            EnsureHilltopPeakZone();
#if UNITY_EDITOR
            EditorUtility.SetDirty(this);
#endif
            Debug.Log($"{nameof(IslandEnvironmentPopulator)}: refreshed {exclusionZones.Count} exclusion zones.", this);
        }

        [ContextMenu("2. Carve Lake & Coastal River")]
        public void CarveLakeAndCoastalRiver()
        {
            TerrainData data = Data;
            if (data == null)
            {
                Debug.LogError($"{nameof(IslandEnvironmentPopulator)} needs TerrainData.", this);
                return;
            }

            EnsureDefaultExclusionZones();
            BindExclusionZoneTargets();
            EnsureHilltopPeakZone();

            if (terrainSnapshot == null || !terrainSnapshot.HasData)
                SaveTerrainSnapshot();

            int res = data.heightmapResolution;
            float[,] heights = data.GetHeights(0, 0, res, res);
            _waterCarveMask = new float[res, res];

            Vector3 terrainPos = _terrain.transform.position;
            Vector3 terrainSize = data.size;
            float waterFloorWorldY = seaLevelY - 2.5f;
            float waterFloorNorm = WorldYToNormalized(waterFloorWorldY, terrainPos.y, terrainSize.y);

            Vector2 lakeCenterXZ = UvToWorldXZ(lakeUv, terrainPos, terrainSize);
            if (IsInsideAnyExclusion(lakeCenterXZ))
            {
                lakeCenterXZ = FindSafeLakeCenter(terrainPos, terrainSize, data);
                lakeUv = WorldXZToUv(lakeCenterXZ, terrainPos, terrainSize);
            }

            CarveBasin(heights, _waterCarveMask, res, terrainPos, terrainSize, lakeCenterXZ, lakeRadiusMeters, waterFloorNorm);

            Vector2 coastPoint = FindCoastPointFromLake(lakeCenterXZ, terrainPos, terrainSize, data);
            List<Vector2> riverPath = BuildMeanderingPath(lakeCenterXZ, coastPoint, randomSeed);

            for (int i = 0; i < riverPath.Count - 1; i++)
            {
                CarveChannelSegment(
                    heights, _waterCarveMask, res,
                    terrainPos, terrainSize,
                    riverPath[i], riverPath[i + 1],
                    riverHalfWidthMeters, bankBlendMeters, waterFloorNorm);
            }

            SmoothBanks(heights, _waterCarveMask, res, bankBlendMeters, terrainSize, res);

#if UNITY_EDITOR
            Undo.RegisterCompleteObjectUndo(data, "Carve Lake & Coastal River");
#endif
            data.SetHeights(0, 0, heights);
            _terrain.Flush();
#if UNITY_EDITOR
            EditorUtility.SetDirty(data);
#endif
            Debug.Log($"{nameof(IslandEnvironmentPopulator)}: carved inland lake + coastal river.", this);
        }

        [ContextMenu("3. Populate Nature (Trees, Rocks, Bushes)")]
        public void PopulateNature()
        {
            TerrainData data = Data;
            if (data == null)
            {
                Debug.LogError($"{nameof(IslandEnvironmentPopulator)} needs TerrainData.", this);
                return;
            }

            EnsureDefaultExclusionZones();
            BindExclusionZoneTargets();
            EnsureHilltopPeakZone();
            ClearPopulatedNature();

            var rng = new System.Random(randomSeed);
            _treeWorldPositionsXZ.Clear();
            _rockWorldPositionsXZ.Clear();

            PopulateTrees(data, rng);
            PopulateRocks(data, rng);
            PopulateBushes(data, rng);

            _terrain.Flush();
            Debug.Log(
                $"{nameof(IslandEnvironmentPopulator)}: populated trees≈{_treeWorldPositionsXZ.Count}, rocks≈{_rockWorldPositionsXZ.Count}, bushes target={bushCount}.",
                this);
        }

        [ContextMenu("Clear Populated Nature")]
        public void ClearPopulatedNature()
        {
            TerrainData data = Data;
            if (data != null)
            {
#if UNITY_EDITOR
                Undo.RegisterCompleteObjectUndo(data, "Clear Terrain Trees");
#endif
                data.SetTreeInstances(Array.Empty<TreeInstance>(), true);
#if UNITY_EDITOR
                EditorUtility.SetDirty(data);
#endif
            }

            DestroyChildContainer(RocksContainerName);
            DestroyChildContainer(FoliageContainerName);
            DestroyChildContainer(TreesContainerName);
            _rocksRoot = null;
            _foliageRoot = null;
            _treesRoot = null;
            _treeWorldPositionsXZ.Clear();
            _rockWorldPositionsXZ.Clear();
        }

        [ContextMenu("4. Setup Atmosphere & Ocean")]
        public void SetupAtmosphereAndOcean()
        {
            SetupDirectionalLight();
            SetupFog();
            SetupOceanMaterial();
            SetupGlobalVolume();
            SetupUrpShadows();
            Debug.Log($"{nameof(IslandEnvironmentPopulator)}: atmosphere & ocean configured.", this);
        }

        // ─── Exclusion zones ─────────────────────────────────────────────────

        private void EnsureDefaultExclusionZones()
        {
            EnsureZone("PlayerArmature", 18f, new Vector3(125f, 4.93f, 55f));
            EnsureZone("Pickup_FuelCanister", 10f, new Vector3(125f, 4.66f, 60f));
            EnsureZone("Pickup_PowerFuse", 10f, new Vector3(140f, 5f, 125f));
            EnsureZone("Pickup_SignalAmplifier", 10f, new Vector3(125f, 5f, 150f));
            EnsureZone("Hilltop Peak", 18f, Vector3.zero);
        }

        private void EnsureZone(string zoneName, float radius, Vector3 fallback)
        {
            for (int i = 0; i < exclusionZones.Count; i++)
            {
                if (!string.Equals(exclusionZones[i].name, zoneName, StringComparison.Ordinal))
                    continue;

                ExclusionZone existing = exclusionZones[i];
                existing.radius = radius;
                if (existing.target == null && existing.fallbackWorldPos == Vector3.zero)
                    existing.fallbackWorldPos = fallback;
                exclusionZones[i] = existing;
                return;
            }

            exclusionZones.Add(new ExclusionZone
            {
                name = zoneName,
                target = null,
                fallbackWorldPos = fallback,
                radius = radius
            });
        }

        private void BindExclusionZoneTargets()
        {
            for (int i = 0; i < exclusionZones.Count; i++)
            {
                ExclusionZone zone = exclusionZones[i];
                if (zone.target != null || string.IsNullOrEmpty(zone.name))
                    continue;

                if (string.Equals(zone.name, "Hilltop Peak", StringComparison.Ordinal))
                    continue;

                GameObject go = GameObject.Find(zone.name);
                if (go == null)
                    continue;

                // Never mutate PlayerArmature / Pickup_* — only read Transform for exclusion.
                zone.target = go.transform;
                exclusionZones[i] = zone;
            }
        }

        private void EnsureHilltopPeakZone()
        {
            TerrainData data = Data;
            if (data == null)
                return;

            Vector3 peak = FindHighestPointWorld();
            for (int i = 0; i < exclusionZones.Count; i++)
            {
                if (!string.Equals(exclusionZones[i].name, "Hilltop Peak", StringComparison.Ordinal))
                    continue;

                ExclusionZone zone = exclusionZones[i];
                zone.fallbackWorldPos = peak;
                zone.target = null;
                if (zone.radius < 1f)
                    zone.radius = 18f;
                exclusionZones[i] = zone;
                return;
            }
        }

        private Vector3 FindHighestPointWorld()
        {
            TerrainData data = Data;
            Vector3 pos = _terrain.transform.position;
            Vector3 size = data.size;
            int res = data.heightmapResolution;
            float[,] heights = data.GetHeights(0, 0, res, res);

            float best = -1f;
            int bestX = res / 2;
            int bestY = res / 2;
            for (int y = 0; y < res; y++)
            {
                for (int x = 0; x < res; x++)
                {
                    float h = heights[y, x];
                    if (h > best)
                    {
                        best = h;
                        bestX = x;
                        bestY = y;
                    }
                }
            }

            float u = bestX / (float)(res - 1);
            float v = bestY / (float)(res - 1);
            return new Vector3(
                pos.x + u * size.x,
                pos.y + best * size.y,
                pos.z + v * size.z);
        }

        private bool IsInsideAnyExclusion(Vector2 worldXZ)
        {
            for (int i = 0; i < exclusionZones.Count; i++)
            {
                ExclusionZone zone = exclusionZones[i];
                Vector3 p = zone.ResolveWorldPosition();
                float dx = worldXZ.x - p.x;
                float dz = worldXZ.y - p.z;
                float r = Mathf.Max(0.5f, zone.radius);
                if (dx * dx + dz * dz <= r * r)
                    return true;
            }

            return false;
        }

        private bool IsInsideAnyExclusion(Vector3 worldPos)
        {
            return IsInsideAnyExclusion(new Vector2(worldPos.x, worldPos.z));
        }

        // ─── Water carving ───────────────────────────────────────────────────

        private Vector2 FindSafeLakeCenter(Vector3 terrainPos, Vector3 terrainSize, TerrainData data)
        {
            var candidates = new[]
            {
                new Vector2(0.38f, 0.48f),
                new Vector2(0.62f, 0.46f),
                new Vector2(0.45f, 0.40f),
                new Vector2(0.55f, 0.42f),
                new Vector2(0.35f, 0.55f)
            };

            foreach (Vector2 uv in candidates)
            {
                Vector2 xz = UvToWorldXZ(uv, terrainPos, terrainSize);
                if (!IsInsideAnyExclusion(xz))
                    return xz;
            }

            return UvToWorldXZ(new Vector2(0.5f, 0.45f), terrainPos, terrainSize);
        }

        private Vector2 FindCoastPointFromLake(Vector2 lakeXZ, Vector3 terrainPos, Vector3 terrainSize, TerrainData data)
        {
            Vector2 best = lakeXZ;
            float bestScore = float.PositiveInfinity;

            for (int i = 0; i < 36; i++)
            {
                float angle = i * Mathf.PI * 2f / 36f;
                Vector2 dir = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));

                for (float dist = 20f; dist < Mathf.Max(terrainSize.x, terrainSize.z) * 0.55f; dist += 4f)
                {
                    Vector2 p = lakeXZ + dir * dist;
                    if (p.x < terrainPos.x + 8f || p.x > terrainPos.x + terrainSize.x - 8f ||
                        p.y < terrainPos.z + 8f || p.y > terrainPos.z + terrainSize.z - 8f)
                        break;

                    if (IsInsideAnyExclusion(p))
                        continue;

                    float u = (p.x - terrainPos.x) / terrainSize.x;
                    float v = (p.y - terrainPos.z) / terrainSize.z;
                    float h = data.GetInterpolatedHeight(u, v) + terrainPos.y;
                    if (h > seaLevelY + 3.5f)
                        continue;

                    float southBias = Mathf.Abs(p.y - (terrainPos.z + terrainSize.z * 0.18f));
                    float score = Mathf.Abs(h - seaLevelY) + southBias * 0.02f;
                    if (score < bestScore)
                    {
                        bestScore = score;
                        best = p;
                    }

                    break;
                }
            }

            return best;
        }

        private List<Vector2> BuildMeanderingPath(Vector2 start, Vector2 end, int seed)
        {
            var path = new List<Vector2>();
            const int segments = 18;
            Vector2 delta = end - start;
            Vector2 perp = new Vector2(-delta.y, delta.x);
            if (perp.sqrMagnitude > 0.0001f)
                perp.Normalize();

            float pathLen = delta.magnitude;
            float meanderAmp = Mathf.Clamp(pathLen * 0.12f, 4f, 18f);
            float ox = (seed % 997) * 0.173f;
            float oy = (seed % 991) * 0.211f;

            for (int i = 0; i <= segments; i++)
            {
                float t = i / (float)segments;
                Vector2 p = Vector2.Lerp(start, end, t);
                float envelope = Mathf.Sin(t * Mathf.PI);
                float n = Mathf.PerlinNoise(t * 3.5f + ox, oy) * 2f - 1f;
                p += perp * (n * meanderAmp * envelope);
                path.Add(p);
            }

            return path;
        }

        private void CarveBasin(
            float[,] heights,
            float[,] mask,
            int res,
            Vector3 terrainPos,
            Vector3 terrainSize,
            Vector2 centerXZ,
            float radiusMeters,
            float waterFloorNorm)
        {
            float blend = Mathf.Max(radiusMeters * 0.65f, bankBlendMeters);

            for (int y = 0; y < res; y++)
            {
                float v = y / (float)(res - 1);
                float worldZ = terrainPos.z + v * terrainSize.z;
                for (int x = 0; x < res; x++)
                {
                    float u = x / (float)(res - 1);
                    float worldX = terrainPos.x + u * terrainSize.x;
                    Vector2 xz = new Vector2(worldX, worldZ);
                    if (IsInsideAnyExclusion(xz))
                        continue;

                    float dist = Vector2.Distance(xz, centerXZ);
                    if (dist > radiusMeters + blend)
                        continue;

                    float carve = 1f - SmoothStepRange(radiusMeters * 0.35f, radiusMeters + blend, dist);
                    if (carve <= 0f)
                        continue;

                    float target = Mathf.Lerp(heights[y, x], waterFloorNorm, carve);
                    if (target < heights[y, x])
                        heights[y, x] = target;

                    mask[y, x] = Mathf.Max(mask[y, x], carve);
                }
            }
        }

        private void CarveChannelSegment(
            float[,] heights,
            float[,] mask,
            int res,
            Vector3 terrainPos,
            Vector3 terrainSize,
            Vector2 a,
            Vector2 b,
            float halfWidth,
            float blend,
            float waterFloorNorm)
        {
            Vector2 ab = b - a;
            float abLenSq = ab.sqrMagnitude;
            if (abLenSq < 0.0001f)
                return;

            float search = halfWidth + blend + 4f;
            float minX = Mathf.Min(a.x, b.x) - search;
            float maxX = Mathf.Max(a.x, b.x) + search;
            float minZ = Mathf.Min(a.y, b.y) - search;
            float maxZ = Mathf.Max(a.y, b.y) + search;

            int x0 = Mathf.Clamp(Mathf.FloorToInt((minX - terrainPos.x) / terrainSize.x * (res - 1)), 0, res - 1);
            int x1 = Mathf.Clamp(Mathf.CeilToInt((maxX - terrainPos.x) / terrainSize.x * (res - 1)), 0, res - 1);
            int y0 = Mathf.Clamp(Mathf.FloorToInt((minZ - terrainPos.z) / terrainSize.z * (res - 1)), 0, res - 1);
            int y1 = Mathf.Clamp(Mathf.CeilToInt((maxZ - terrainPos.z) / terrainSize.z * (res - 1)), 0, res - 1);

            for (int y = y0; y <= y1; y++)
            {
                float v = y / (float)(res - 1);
                float worldZ = terrainPos.z + v * terrainSize.z;
                for (int x = x0; x <= x1; x++)
                {
                    float u = x / (float)(res - 1);
                    float worldX = terrainPos.x + u * terrainSize.x;
                    Vector2 xz = new Vector2(worldX, worldZ);
                    if (IsInsideAnyExclusion(xz))
                        continue;

                    float t = Mathf.Clamp01(Vector2.Dot(xz - a, ab) / abLenSq);
                    Vector2 closest = a + ab * t;
                    float dist = Vector2.Distance(xz, closest);
                    if (dist > halfWidth + blend)
                        continue;

                    float carve = 1f - SmoothStepRange(halfWidth * 0.4f, halfWidth + blend, dist);
                    if (carve <= 0f)
                        continue;

                    float target = Mathf.Lerp(heights[y, x], waterFloorNorm, carve);
                    if (target < heights[y, x])
                        heights[y, x] = target;

                    mask[y, x] = Mathf.Max(mask[y, x], carve);
                }
            }
        }

        private void SmoothBanks(
            float[,] heights,
            float[,] mask,
            int res,
            float blendMeters,
            Vector3 terrainSize,
            int heightmapRes)
        {
            float cell = terrainSize.x / (heightmapRes - 1);
            int radius = Mathf.Max(1, Mathf.CeilToInt(blendMeters / Mathf.Max(0.01f, cell) * 0.35f));
            float[,] copy = (float[,])heights.Clone();

            for (int y = 1; y < res - 1; y++)
            {
                for (int x = 1; x < res - 1; x++)
                {
                    if (mask[y, x] <= 0.05f)
                        continue;

                    float sum = 0f;
                    float wSum = 0f;
                    for (int oy = -radius; oy <= radius; oy++)
                    {
                        int yy = y + oy;
                        if (yy < 0 || yy >= res)
                            continue;
                        for (int ox = -radius; ox <= radius; ox++)
                        {
                            int xx = x + ox;
                            if (xx < 0 || xx >= res)
                                continue;
                            float w = 1f / (1f + ox * ox + oy * oy);
                            sum += copy[yy, xx] * w;
                            wSum += w;
                        }
                    }

                    if (wSum > 0f)
                    {
                        float smoothed = sum / wSum;
                        float edge = Mathf.Clamp01(mask[y, x]);
                        heights[y, x] = Mathf.Lerp(copy[y, x], smoothed, edge * 0.85f);
                    }
                }
            }
        }

        // ─── Nature population ───────────────────────────────────────────────

        private void PopulateTrees(TerrainData data, System.Random rng)
        {
            if (treePrefabs == null || treePrefabs.Length == 0 || treeCount <= 0)
                return;

            var validPrefabs = new List<GameObject>();
            for (int i = 0; i < treePrefabs.Length; i++)
            {
                if (treePrefabs[i] != null)
                    validPrefabs.Add(treePrefabs[i]);
            }

            if (validPrefabs.Count == 0)
                return;

            var prototypes = new TreePrototype[validPrefabs.Count];
            for (int i = 0; i < validPrefabs.Count; i++)
            {
                prototypes[i] = new TreePrototype
                {
                    prefab = validPrefabs[i],
                    bendFactor = 0.1f
                };
            }

#if UNITY_EDITOR
            Undo.RegisterCompleteObjectUndo(data, "Set Terrain Tree Prototypes");
#endif
            data.treePrototypes = prototypes;

            Vector3 terrainPos = _terrain.transform.position;
            Vector3 terrainSize = data.size;
            var instances = new List<TreeInstance>(treeCount);
            int attempts = 0;
            int maxAttempts = treeCount * 60;
            float minSpacingSq = minTreeSpacingMeters * minTreeSpacingMeters;

            while (instances.Count < treeCount && attempts < maxAttempts)
            {
                attempts++;
                float nx = (float)rng.NextDouble();
                float nz = (float)rng.NextDouble();

                // Soft multi-octave clustering: groves + wider inland cover (avoid only the hilltop blob).
                float clusterA = Mathf.PerlinNoise(nx * 5.2f + randomSeed * 0.01f, nz * 5.2f + 17.3f);
                float clusterB = Mathf.PerlinNoise(nx * 11.0f + 4.7f, nz * 11.0f + randomSeed * 0.03f);
                float cluster = clusterA * 0.65f + clusterB * 0.35f;
                if (cluster < 0.30f)
                    continue;
                // Thin sparse fringe so trees reach mid-island slopes, not only dense cores.
                if (cluster < 0.42f && (float)rng.NextDouble() > 0.35f)
                    continue;

                float worldX = terrainPos.x + nx * terrainSize.x;
                float worldZ = terrainPos.z + nz * terrainSize.z;
                Vector2 xz = new Vector2(worldX, worldZ);
                if (IsInsideAnyExclusion(xz))
                    continue;

                if (IsTooCloseToExisting(xz, _treeWorldPositionsXZ, minSpacingSq))
                    continue;

                float height = data.GetInterpolatedHeight(nx, nz) + terrainPos.y;
                if (height < minTreeHeight)
                    continue;

                if (IsCarvedWater(nx, nz, data, terrainPos))
                    continue;

                float slope = data.GetSteepness(nx, nz);
                if (slope > maxTreeSlope)
                    continue;

                int proto = rng.Next(0, prototypes.Length);
                float scale = Mathf.Lerp(0.8f, 1.25f, (float)rng.NextDouble());
                float rotY = (float)(rng.NextDouble() * 360.0) * Mathf.Deg2Rad;

                // TreeInstance xz are normalized terrain UVs; y=0 sits on the heightmap surface
                // (non-zero y is an extra offset and floats trees when terrain size.y is large).
                instances.Add(new TreeInstance
                {
                    position = new Vector3(nx, 0f, nz),
                    widthScale = scale,
                    heightScale = scale,
                    rotation = rotY,
                    color = Color.white,
                    lightmapColor = Color.white,
                    prototypeIndex = proto
                });

                _treeWorldPositionsXZ.Add(xz);
            }

            data.SetTreeInstances(instances.ToArray(), true);

            // Keep foliage draw on. Tree colliders are exposed as serialized m_EnableTreeColliders
            // (no public property on TerrainCollider in Unity 6000.6).
            _terrain.drawTreesAndFoliage = true;
#if UNITY_EDITOR
            if (_terrain.TryGetComponent(out TerrainCollider terrainCollider))
            {
                var colSo = new SerializedObject(terrainCollider);
                SerializedProperty enableTrees = colSo.FindProperty("m_EnableTreeColliders");
                if (enableTrees != null)
                {
                    enableTrees.boolValue = true;
                    colSo.ApplyModifiedPropertiesWithoutUndo();
                }
                EditorUtility.SetDirty(terrainCollider);
            }
#endif

#if UNITY_EDITOR
            EditorUtility.SetDirty(data);
            EditorUtility.SetDirty(_terrain);
#endif
            // Ensure no leftover scene tree container from older populate passes.
            DestroyChildContainer(TreesContainerName);
            _treesRoot = null;
        }

        private void PopulateRocks(TerrainData data, System.Random rng)
        {
            if (rockPrefabs == null || rockPrefabs.Length == 0 || rockCount <= 0)
                return;

            _rocksRoot = GetOrCreateContainer(RocksContainerName);
            Vector3 terrainPos = _terrain.transform.position;
            Vector3 terrainSize = data.size;
            int placed = 0;
            int attempts = 0;
            int maxAttempts = rockCount * 60;

            while (placed < rockCount && attempts < maxAttempts)
            {
                attempts++;
                float nx = (float)rng.NextDouble();
                float nz = (float)rng.NextDouble();
                float worldX = terrainPos.x + nx * terrainSize.x;
                float worldZ = terrainPos.z + nz * terrainSize.z;
                Vector2 xz = new Vector2(worldX, worldZ);
                if (IsInsideAnyExclusion(xz))
                    continue;

                float height = data.GetInterpolatedHeight(nx, nz) + terrainPos.y;
                float waterSurface = seaLevelY;
                // Never place on submerged flat seabed / underwater terrain.
                if (height < waterSurface + 0.5f)
                    continue;

                float slope = data.GetSteepness(nx, nz);
                // Curved coastline band: just above water up the first beach/cliff rise.
                bool nearShore = height < waterSurface + 6.5f;
                bool steepCliff = slope > RockCliffSlopeDegrees && height < waterSurface + 18f;
                bool coveBias = nearShore && Mathf.PerlinNoise(nx * 8f + 2.2f, nz * 8f + 9.7f) > 0.42f;

                // Focus on shoreline, coves, and cliff bases — reject inland sand flats.
                float accept = 0.02f;
                if (nearShore) accept = 0.72f;
                if (coveBias) accept = 0.88f;
                if (steepCliff) accept = 0.92f;
                if ((float)rng.NextDouble() > accept)
                    continue;

                GameObject prefab = rockPrefabs[rng.Next(0, rockPrefabs.Length)];
                if (prefab == null)
                    continue;

                float sinkFraction = Mathf.Lerp(0.38f, 0.48f, (float)rng.NextDouble());
                // Normalize wildly different prefab sizes (Flooded rocks are ~7m tall) to ~1–2.6m.
                float prefabHeight = Mathf.Max(0.25f, EstimatePrefabHeight(prefab));
                float targetHeight = Mathf.Lerp(1.0f, 2.6f, (float)rng.NextDouble());
                float scale = targetHeight / prefabHeight;
                // Mild tilt only — full random spin made large rocks look airborne.
                Quaternion rot = Quaternion.Euler(
                    Mathf.Lerp(-8f, 8f, (float)rng.NextDouble()),
                    (float)(rng.NextDouble() * 360.0),
                    Mathf.Lerp(-8f, 8f, (float)rng.NextDouble()));

                GameObject instance = InstantiatePrefabLinked(prefab, _rocksRoot);
                instance.transform.SetPositionAndRotation(new Vector3(worldX, height, worldZ), rot);
                instance.transform.localScale = Vector3.one * scale;
                SnapRockToTerrain(instance, height, sinkFraction);
                _rockWorldPositionsXZ.Add(xz);
                placed++;
            }
        }

        private void PopulateBushes(TerrainData data, System.Random rng)
        {
            if (bushPrefabs == null || bushPrefabs.Length == 0 || bushCount <= 0)
                return;

            _foliageRoot = GetOrCreateContainer(FoliageContainerName);
            Vector3 terrainPos = _terrain.transform.position;
            Vector3 terrainSize = data.size;
            int placed = 0;
            int attempts = 0;
            int maxAttempts = bushCount * 70;

            while (placed < bushCount && attempts < maxAttempts)
            {
                attempts++;
                float nx;
                float nz;
                bool clustered = false;

                // Prefer clustering near tree trunks and boulders for lush forest floor.
                float mode = (float)rng.NextDouble();
                if (mode < 0.58f && _treeWorldPositionsXZ.Count > 0)
                {
                    Vector2 anchor = _treeWorldPositionsXZ[rng.Next(0, _treeWorldPositionsXZ.Count)];
                    float ang = (float)(rng.NextDouble() * Math.PI * 2.0);
                    float rad = Mathf.Lerp(0.8f, 5.5f, (float)rng.NextDouble());
                    float worldX = anchor.x + Mathf.Cos(ang) * rad;
                    float worldZ = anchor.y + Mathf.Sin(ang) * rad;
                    nx = (worldX - terrainPos.x) / terrainSize.x;
                    nz = (worldZ - terrainPos.z) / terrainSize.z;
                    clustered = true;
                }
                else if (mode < 0.78f && _rockWorldPositionsXZ.Count > 0)
                {
                    Vector2 anchor = _rockWorldPositionsXZ[rng.Next(0, _rockWorldPositionsXZ.Count)];
                    float ang = (float)(rng.NextDouble() * Math.PI * 2.0);
                    float rad = Mathf.Lerp(0.6f, 3.5f, (float)rng.NextDouble());
                    float worldX = anchor.x + Mathf.Cos(ang) * rad;
                    float worldZ = anchor.y + Mathf.Sin(ang) * rad;
                    nx = (worldX - terrainPos.x) / terrainSize.x;
                    nz = (worldZ - terrainPos.z) / terrainSize.z;
                    clustered = true;
                }
                else
                {
                    nx = (float)rng.NextDouble();
                    nz = (float)rng.NextDouble();
                    float patch = Mathf.PerlinNoise(nx * 10f + 3.1f, nz * 10f + randomSeed * 0.02f);
                    if (patch < 0.40f)
                        continue;
                }

                if (nx < 0.02f || nx > 0.98f || nz < 0.02f || nz > 0.98f)
                    continue;

                float worldXFinal = terrainPos.x + nx * terrainSize.x;
                float worldZFinal = terrainPos.z + nz * terrainSize.z;
                if (IsInsideAnyExclusion(new Vector2(worldXFinal, worldZFinal)))
                    continue;

                float height = data.GetInterpolatedHeight(nx, nz) + terrainPos.y;
                float waterSurface = seaLevelY;
                // Forest floor / grassy inland only — keep Crash Beach sand clear.
                if (height < waterSurface + 2.2f)
                    continue;
                if (height < SandMaxHeightMeters && !clustered)
                    continue;

                if (IsCarvedWater(nx, nz, data, terrainPos))
                    continue;

                float slope = data.GetSteepness(nx, nz);
                if (slope > 32f)
                    continue;

                // Prefer grassy forest floor (higher + mild slope) for non-clustered samples.
                if (!clustered && height < SandMaxHeightMeters + 1.5f)
                    continue;

                GameObject prefab = bushPrefabs[rng.Next(0, bushPrefabs.Length)];
                if (prefab == null)
                    continue;

                Vector3 pos = new Vector3(worldXFinal, height, worldZFinal);
                // Low undergrowth: 0.4–1.2 m world height for lush ground-level cover.
                float prefabH = Mathf.Max(0.15f, EstimatePrefabHeight(prefab));
                float targetH = Mathf.Lerp(0.4f, 1.2f, (float)rng.NextDouble());
                float scale = targetH / prefabH;

                GameObject instance = InstantiatePrefabLinked(prefab, _foliageRoot);
                instance.transform.position = pos;
                instance.transform.rotation = Quaternion.Euler(0f, (float)(rng.NextDouble() * 360.0), 0f);
                instance.transform.localScale = Vector3.one * scale;
                placed++;
            }
        }

        private static void SnapRockToTerrain(GameObject instance, float groundY, float sinkFraction)
        {
            if (instance == null)
                return;

            var renderers = instance.GetComponentsInChildren<Renderer>(true);
            if (renderers == null || renderers.Length == 0)
            {
                instance.transform.position = new Vector3(
                    instance.transform.position.x,
                    groundY - 0.25f,
                    instance.transform.position.z);
                return;
            }

            Bounds b = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++)
                b.Encapsulate(renderers[i].bounds);

            float sink = Mathf.Clamp(b.size.y * sinkFraction, 0.15f, b.size.y * 0.55f);
            float delta = groundY - b.min.y - sink;
            instance.transform.position += Vector3.up * delta;
        }

        private static bool IsTooCloseToExisting(Vector2 xz, List<Vector2> existing, float minSpacingSq)
        {
            for (int i = 0; i < existing.Count; i++)
            {
                Vector2 d = existing[i] - xz;
                if (d.sqrMagnitude < minSpacingSq)
                    return true;
            }

            return false;
        }

        private static float EstimatePrefabWorldSize(GameObject prefab)
        {
            if (prefab == null)
                return 1f;

            var renderers = prefab.GetComponentsInChildren<Renderer>(true);
            if (renderers == null || renderers.Length == 0)
                return 1f;

            Bounds b = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++)
                b.Encapsulate(renderers[i].bounds);

            float size = Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z));
            return size > 0.01f ? size : 1f;
        }

        private static float EstimatePrefabHeight(GameObject prefab)
        {
            if (prefab == null)
                return 1f;

            var renderers = prefab.GetComponentsInChildren<Renderer>(true);
            if (renderers == null || renderers.Length == 0)
                return 1f;

            Bounds b = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++)
                b.Encapsulate(renderers[i].bounds);

            return b.size.y > 0.01f ? b.size.y : 1f;
        }

        private bool IsCarvedWater(float nx, float nz, TerrainData data, Vector3 terrainPos)
        {
            float height = data.GetInterpolatedHeight(nx, nz) + terrainPos.y;
            if (height < GetEffectiveWaterSurfaceY() + 0.35f)
                return true;

            return SampleWaterMask(nx, nz) > 0.55f;
        }

        private float GetEffectiveWaterSurfaceY()
        {
            GameObject ocean = GameObject.Find("blue Ocean Plane");
            if (ocean != null)
                return Mathf.Max(seaLevelY, ocean.transform.position.y);
            return seaLevelY;
        }

        private float SampleWaterMask(float nx, float nz)
        {
            if (_waterCarveMask == null)
                return 0f;

            int res = _waterCarveMask.GetLength(0);
            int x = Mathf.Clamp(Mathf.RoundToInt(nx * (res - 1)), 0, res - 1);
            int y = Mathf.Clamp(Mathf.RoundToInt(nz * (res - 1)), 0, res - 1);
            return _waterCarveMask[y, x];
        }

        private Transform GetOrCreateContainer(string containerName)
        {
            Transform existing = transform.Find(containerName);
            if (existing != null)
                return existing;

            var go = new GameObject(containerName);
#if UNITY_EDITOR
            Undo.RegisterCreatedObjectUndo(go, "Create " + containerName);
#endif
            go.transform.SetParent(transform, false);
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = Vector3.one;
            return go.transform;
        }

        private void DestroyChildContainer(string containerName)
        {
            Transform existing = transform.Find(containerName);
            if (existing == null)
                return;

#if UNITY_EDITOR
            Undo.DestroyObjectImmediate(existing.gameObject);
#else
            Destroy(existing.gameObject);
#endif
        }

        private static GameObject InstantiatePrefabLinked(GameObject prefab, Transform parent)
        {
#if UNITY_EDITOR
            if (!Application.isPlaying && PrefabUtility.GetPrefabAssetType(prefab) != PrefabAssetType.NotAPrefab)
            {
                var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
                Undo.RegisterCreatedObjectUndo(instance, "Instantiate Environment Prefab");
                return instance;
            }
#endif
            GameObject runtime = Instantiate(prefab, parent);
            return runtime;
        }

        // ─── Atmosphere & ocean ──────────────────────────────────────────────

        private void SetupDirectionalLight()
        {
            Light sun = null;
            Transform lightsRoot = GameObject.Find("Lights")?.transform;
            if (lightsRoot != null)
            {
                for (int i = 0; i < lightsRoot.childCount; i++)
                {
                    if (lightsRoot.GetChild(i).TryGetComponent(out Light light) &&
                        light.type == LightType.Directional)
                    {
                        sun = light;
                        break;
                    }
                }
            }

            if (sun == null)
            {
                Light[] lights = FindObjectsByType<Light>();
                for (int i = 0; i < lights.Length; i++)
                {
                    if (lights[i].type == LightType.Directional)
                    {
                        sun = lights[i];
                        break;
                    }
                }
            }

            if (sun == null)
            {
                Debug.LogWarning($"{nameof(IslandEnvironmentPopulator)}: no Directional Light found.", this);
                return;
            }

#if UNITY_EDITOR
            Undo.RecordObject(sun.transform, "Setup Atmosphere Light");
            Undo.RecordObject(sun, "Setup Atmosphere Light");
#endif
            sun.transform.rotation = Quaternion.Euler(38f, -45f, 0f);
            if (ColorUtility.TryParseHtmlString("#FFF0D6", out Color warm))
                sun.color = warm;
            sun.intensity = 1.45f;
            sun.shadows = LightShadows.Soft;
            sun.shadowStrength = 1f;
            sun.shadowBias = 0.04f;
            sun.shadowNormalBias = 0.3f;
            RenderSettings.ambientIntensity = 1.05f;
#if UNITY_EDITOR
            EditorUtility.SetDirty(sun);
            UnityEditor.SceneManagement.EditorSceneManager.MarkAllScenesDirty();
#endif
        }

        private static void SetupFog()
        {
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            // Keep horizon haze without washing the island from Scene View overlooks.
            RenderSettings.fogStartDistance = 110f;
            RenderSettings.fogEndDistance = 520f;
            if (ColorUtility.TryParseHtmlString("#B8C9D9", out Color fogColor))
                RenderSettings.fogColor = fogColor;
#if UNITY_EDITOR
            UnityEditor.SceneManagement.EditorSceneManager.MarkAllScenesDirty();
#endif
        }

        private static void SetupUrpShadows()
        {
            UniversalRenderPipelineAsset urp = UniversalRenderPipeline.asset;
            if (urp == null)
                return;

#if UNITY_EDITOR
            Undo.RecordObject(urp, "Increase URP Shadow Distance");
#endif
            // Island is 250m — default 50m shadow distance made Scene View look unshadowed.
            urp.shadowDistance = 180f;
#if UNITY_EDITOR
            EditorUtility.SetDirty(urp);
            AssetDatabase.SaveAssets();
#endif
        }

        private void SetupOceanMaterial()
        {
            GameObject ocean = GameObject.Find("blue Ocean Plane");
            if (ocean == null || !ocean.TryGetComponent(out Renderer renderer))
            {
                Debug.LogWarning($"{nameof(IslandEnvironmentPopulator)}: 'blue Ocean Plane' not found.", this);
                return;
            }

            TerrainData data = Data;
            float oceanY = 1.25f;
            if (data != null && _terrain != null)
            {
                Vector3 terrainPos = _terrain.transform.position;
                Vector3 size = data.size;
                float cornerY = SampleFlatOuterCornerY(data, terrainPos);
                // Raise water ABOVE the flat square border / beach shelf so the curved mound coastline shows.
                // +2.0 keeps PlayerArmature (~Y4) and pickups dry with >1.5m clearance.
                oceanY = cornerY + 2.0f;
                Vector3 center = new Vector3(
                    terrainPos.x + size.x * 0.5f,
                    oceanY,
                    terrainPos.z + size.z * 0.5f);
#if UNITY_EDITOR
                Undo.RecordObject(ocean.transform, "Center Ocean Plane");
                Undo.RecordObject(this, "Sync Sea Level");
#endif
                ocean.transform.position = center;
                // Unity Plane is 10u — scale 400 => 4000 world units (horizon coverage).
                ocean.transform.localScale = new Vector3(400f, 1f, 400f);
                seaLevelY = oceanY;
#if UNITY_EDITOR
                EditorUtility.SetDirty(ocean);
                EditorUtility.SetDirty(this);
#endif
            }

            Material mat = null;
#if UNITY_EDITOR
            mat = AssetDatabase.LoadAssetAtPath<Material>(OceanMaterialPath);
            if (mat == null)
            {
                Shader lit = Shader.Find("Universal Render Pipeline/Lit");
                if (lit == null)
                {
                    Debug.LogError($"{nameof(IslandEnvironmentPopulator)}: URP Lit shader not found.", this);
                    return;
                }

                mat = new Material(lit) { name = "Mat_RealisticOcean" };
                AssetDatabase.CreateAsset(mat, OceanMaterialPath);
            }

            Undo.RecordObject(mat, "Setup Ocean Material");
            Undo.RecordObject(renderer, "Assign Ocean Material");
#else
            mat = renderer.sharedMaterial;
            if (mat == null)
            {
                Shader lit = Shader.Find("Universal Render Pipeline/Lit");
                if (lit == null)
                    return;
                mat = new Material(lit);
            }
#endif
            if (ColorUtility.TryParseHtmlString("#0B3142", out Color deepTeal))
            {
                if (mat.HasProperty("_BaseColor"))
                    mat.SetColor("_BaseColor", deepTeal);
                else
                    mat.color = deepTeal;
            }

            if (mat.HasProperty("_Smoothness"))
                mat.SetFloat("_Smoothness", 0.88f);
            if (mat.HasProperty("_Metallic"))
                mat.SetFloat("_Metallic", 0.05f);

#if UNITY_EDITOR
            Texture2D normal = AssetDatabase.LoadAssetAtPath<Texture2D>(OceanNormalPath);
            if (normal != null && mat.HasProperty("_BumpMap"))
            {
                mat.SetTexture("_BumpMap", normal);
                // Scale 400 / 55 ≈ 7.27× — keep wave density vs prior scale-55 tiling of 120.
                float tile = 120f * (400f / 55f);
                mat.SetTextureScale("_BumpMap", new Vector2(tile, tile));
                if (mat.HasProperty("_BumpScale"))
                    mat.SetFloat("_BumpScale", 0.35f);
                mat.EnableKeyword("_NORMALMAP");
                mat.SetFloat("_NORMALMAP", 1f);
            }
#endif

            renderer.sharedMaterial = mat;
#if UNITY_EDITOR
            EditorUtility.SetDirty(mat);
            EditorUtility.SetDirty(renderer);
            AssetDatabase.SaveAssets();
#endif
        }

        private static float SampleFlatOuterCornerY(TerrainData data, Vector3 terrainPos)
        {
            Vector2[] uvs =
            {
                new Vector2(0.02f, 0.02f), new Vector2(0.98f, 0.02f),
                new Vector2(0.02f, 0.98f), new Vector2(0.98f, 0.98f)
            };

            float maxY = float.MinValue;
            for (int i = 0; i < uvs.Length; i++)
            {
                float y = data.GetInterpolatedHeight(uvs[i].x, uvs[i].y) + terrainPos.y;
                if (y > maxY)
                    maxY = y;
            }

            return maxY;
        }

        private void SetupGlobalVolume()
        {
            Volume volume = null;
            GameObject volumeGo = GameObject.Find("Global Volume");
            if (volumeGo != null)
                volumeGo.TryGetComponent(out volume);

            if (volume == null)
                volume = FindFirstObjectByType<Volume>();

            if (volume == null)
            {
                Debug.LogWarning($"{nameof(IslandEnvironmentPopulator)}: Global Volume not found.", this);
                return;
            }

            VolumeProfile profile = volume.sharedProfile;
            if (profile == null)
            {
                Debug.LogWarning($"{nameof(IslandEnvironmentPopulator)}: Global Volume has no profile.", this);
                return;
            }

#if UNITY_EDITOR
            Undo.RecordObject(profile, "Setup Atmosphere Volume");
#endif
            if (!profile.TryGet(out Tonemapping tonemapping))
            {
                tonemapping = profile.Add<Tonemapping>(true);
#if UNITY_EDITOR
                if (EditorUtility.IsPersistent(profile))
                    AssetDatabase.AddObjectToAsset(tonemapping, profile);
#endif
            }
            tonemapping.mode.Override(TonemappingMode.ACES);

            if (!profile.TryGet(out Bloom bloom))
            {
                bloom = profile.Add<Bloom>(true);
#if UNITY_EDITOR
                if (EditorUtility.IsPersistent(profile))
                    AssetDatabase.AddObjectToAsset(bloom, profile);
#endif
            }
            bloom.threshold.Override(1.1f);
            bloom.intensity.Override(0.2f);

            if (!profile.TryGet(out Vignette vignette))
            {
                vignette = profile.Add<Vignette>(true);
#if UNITY_EDITOR
                if (EditorUtility.IsPersistent(profile))
                    AssetDatabase.AddObjectToAsset(vignette, profile);
#endif
            }
            vignette.intensity.Override(0.15f);

#if UNITY_EDITOR
            EditorUtility.SetDirty(profile);
            AssetDatabase.SaveAssets();
#endif
        }

        // ─── Math helpers ────────────────────────────────────────────────────

        private static float WorldYToNormalized(float worldY, float terrainY, float terrainHeight)
        {
            if (terrainHeight <= 0.0001f)
                return 0f;
            return Mathf.Clamp01((worldY - terrainY) / terrainHeight);
        }

        private static Vector2 UvToWorldXZ(Vector2 uv, Vector3 terrainPos, Vector3 terrainSize)
        {
            return new Vector2(terrainPos.x + uv.x * terrainSize.x, terrainPos.z + uv.y * terrainSize.z);
        }

        private static Vector2 WorldXZToUv(Vector2 xz, Vector3 terrainPos, Vector3 terrainSize)
        {
            return new Vector2(
                (xz.x - terrainPos.x) / Mathf.Max(0.0001f, terrainSize.x),
                (xz.y - terrainPos.z) / Mathf.Max(0.0001f, terrainSize.z));
        }

        private static float SmoothStepRange(float edge0, float edge1, float x)
        {
            if (Mathf.Approximately(edge0, edge1))
                return x < edge0 ? 0f : 1f;

            float t = Mathf.Clamp01((x - edge0) / (edge1 - edge0));
            return t * t * (3f - 2f * t);
        }
    }
}
