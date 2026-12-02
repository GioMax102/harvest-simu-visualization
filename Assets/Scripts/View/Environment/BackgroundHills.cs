using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace HarvestSim.Visualization
{
    /// <summary>
    /// Construye el terreno de cerros de fondo a partir de un heightmap RAW de 16 bits (.r16.bytes):
    /// aplana la zona de cultivo y su margen con una máscara smoothstep, eleva progresivamente las
    /// laderas hacia el horizonte, genera un splatmap 512² por pendiente/altura y expone muestreo
    /// determinista sobre laderas para colocar vegetación existente.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class BackgroundHills : MonoBehaviour
    {
        const int DefaultHeightmapResolution = 1025;
        const int AlphamapResolution = 512;
        const string DefaultTerrainShaderName = "Universal Render Pipeline/Terrain/Lit";

        Terrain terrain;
        TerrainData ownedTerrainData;
        Material ownedMaterial;
        Rect cachedFieldRectXZ;
        float cachedFlatMargin;
        float cachedFalloff;

        /// <summary>Componente <see cref="Terrain"/> generado.</summary>
        public Terrain Terrain => terrain;

        /// <summary>Datos del terreno generados en runtime.</summary>
        public TerrainData TerrainData => ownedTerrainData;

        /// <summary>Rectángulo del campo en el plano XZ (xMin..xMax, zMin..zMax).</summary>
        public Rect FieldRectXZ => cachedFieldRectXZ;

        /// <summary>
        /// Construye el terreno de fondo centrado en <paramref name="fieldBounds"/> a altura <paramref name="groundY"/>.
        /// Orden sugerido de <paramref name="layers"/>: [0] pasto seco (planos), [1] pasto verde (zonas medias), [2] tierra (pendientes fuertes).
        /// </summary>
        public static BackgroundHills Build(
            Transform parent,
            Bounds fieldBounds,
            TextAsset heightmapR16,
            Material terrainMaterial,
            TerrainLayer[] layers,
            float maxHeight = 90f,
            float sizeMultiplier = 5f,
            float flatMargin = 60f,
            float falloff = 220f,
            float groundY = -0.35f)
        {
            float baseExtent = Mathf.Max(fieldBounds.size.x, fieldBounds.size.z);
            if (baseExtent < 1f) baseExtent = 100f;
            float terrainSize = Mathf.Max(100f, baseExtent * Mathf.Max(1f, sizeMultiplier));
            float safeMaxHeight = Mathf.Max(1f, maxHeight);

            byte[] rawBytes = heightmapR16 != null ? heightmapR16.bytes : null;
            int resolution = ResolveHeightmapResolution(rawBytes);

            var data = new TerrainData
            {
                name = "Datos_Cerros_Fondo",
                heightmapResolution = resolution,
                size = new Vector3(terrainSize, safeMaxHeight, terrainSize)
            };

            Vector3 terrainOrigin = new Vector3(
                fieldBounds.center.x - terrainSize * 0.5f,
                groundY,
                fieldBounds.center.z - terrainSize * 0.5f);

            Rect fieldRectXZ = Rect.MinMaxRect(
                fieldBounds.min.x,
                fieldBounds.min.z,
                fieldBounds.max.x,
                fieldBounds.max.z);

            float[,] heights = BuildHeights(
                rawBytes,
                resolution,
                terrainOrigin,
                terrainSize,
                fieldRectXZ,
                new Vector2(fieldBounds.center.x, fieldBounds.center.z),
                flatMargin,
                falloff);

            data.SetHeights(0, 0, heights);

            if (layers != null && layers.Length > 0)
            {
                data.terrainLayers = layers;
                BuildAndApplySplatmap(data, layers.Length, safeMaxHeight);
            }

            GameObject terrainGo = Terrain.CreateTerrainGameObject(data);
            terrainGo.name = "Cerros_Fondo";
            terrainGo.transform.position = terrainOrigin;
            if (parent != null)
                terrainGo.transform.SetParent(parent, true);

            Terrain terrainComp = terrainGo.GetComponent<Terrain>();
            Material ownedMat = null;
            if (terrainMaterial != null)
            {
                terrainComp.materialTemplate = terrainMaterial;
            }
            else
            {
                Shader shader = Shader.Find(DefaultTerrainShaderName) ?? Shader.Find("Nature/Terrain/Standard");
                if (shader != null)
                {
                    ownedMat = new Material(shader) { name = "Mat_Cerros_Fondo_URP" };
                    terrainComp.materialTemplate = ownedMat;
                }
            }

            terrainComp.drawInstanced = true;
            terrainComp.basemapDistance = 600f;
            terrainComp.shadowCastingMode = ShadowCastingMode.On;
            terrainComp.heightmapPixelError = 8f;

            var hills = terrainGo.AddComponent<BackgroundHills>();
            hills.terrain = terrainComp;
            hills.ownedTerrainData = data;
            hills.ownedMaterial = ownedMat;
            hills.cachedFieldRectXZ = fieldRectXZ;
            hills.cachedFlatMargin = flatMargin;
            hills.cachedFalloff = falloff;
            return hills;
        }

        /// <summary>
        /// Máscara de aplanado en el plano XZ:
        /// vale 0 dentro de <paramref name="fieldRectXZ"/> ampliado por <paramref name="flatMargin"/>,
        /// sube de forma monótona con smoothstep cúbico (<c>3t² − 2t³</c>) a lo largo de <paramref name="falloff"/> metros,
        /// y vale 1 fuera de esa banda.
        /// </summary>
        public static float Mask(Vector2 pointXZ, Rect fieldRectXZ, float flatMargin, float falloff)
        {
            float margin = Mathf.Max(0f, flatMargin);
            float minX = fieldRectXZ.xMin - margin;
            float maxX = fieldRectXZ.xMax + margin;
            float minZ = fieldRectXZ.yMin - margin;
            float maxZ = fieldRectXZ.yMax + margin;

            float dx = 0f;
            if (pointXZ.x < minX) dx = minX - pointXZ.x;
            else if (pointXZ.x > maxX) dx = pointXZ.x - maxX;

            float dz = 0f;
            if (pointXZ.y < minZ) dz = minZ - pointXZ.y;
            else if (pointXZ.y > maxZ) dz = pointXZ.y - maxZ;

            float dist = Mathf.Sqrt(dx * dx + dz * dz);
            if (dist <= 0f)
                return 0f;

            if (falloff <= 1e-5f)
                return 1f;

            float t = Mathf.Clamp01(dist / falloff);
            return t * t * (3f - 2f * t);
        }

        /// <summary>Crea un <see cref="TerrainLayer"/> configurado con albedo, mapa normal y tamaño de mosaico.</summary>
        public static TerrainLayer MakeLayer(Texture2D diffuse, Texture2D normal, float tile)
        {
            float safeTile = Mathf.Max(0.01f, tile);
            return new TerrainLayer
            {
                name = diffuse != null ? $"Capa_{diffuse.name}" : "Capa_Terreno",
                diffuseTexture = diffuse,
                normalMapTexture = normal,
                tileSize = new Vector2(safeTile, safeTile),
                tileOffset = Vector2.zero
            };
        }

        /// <summary>
        /// Muestrea hasta <paramref name="count"/> puntos deterministas sobre las laderas del terreno
        /// (fuera de la zona plana del campo) cuya pendiente esté entre <paramref name="minSlope"/> y
        /// <paramref name="maxSlope"/> grados, con altura real mediante <see cref="Terrain.SampleHeight"/>.
        /// </summary>
        public IEnumerable<Vector3> SampleScatter(int count, float minSlope, float maxSlope, int seed)
        {
            if (count <= 0 || terrain == null || ownedTerrainData == null)
                yield break;

            float loSlope = Mathf.Min(minSlope, maxSlope);
            float hiSlope = Mathf.Max(minSlope, maxSlope);

            Vector3 origin = terrain.transform.position;
            Vector3 size = ownedTerrainData.size;
            var rng = new System.Random(seed);

            int yielded = 0;
            int maxAttempts = Mathf.Max(count * 50, 250);

            for (int attempt = 0; attempt < maxAttempts && yielded < count; attempt++)
            {
                // Margen del 3% respecto a los bordes exteriores del terreno.
                float u = 0.03f + (float)rng.NextDouble() * 0.94f;
                float v = 0.03f + (float)rng.NextDouble() * 0.94f;

                float wx = origin.x + u * size.x;
                float wz = origin.z + v * size.z;

                // Solo laderas fuera del área plana de cultivo y su margen.
                if (Mask(new Vector2(wx, wz), cachedFieldRectXZ, cachedFlatMargin, cachedFalloff) <= 0.05f)
                    continue;

                float slope = ownedTerrainData.GetSteepness(u, v);
                if (slope < loSlope || slope > hiSlope)
                    continue;

                float wy = terrain.SampleHeight(new Vector3(wx, 0f, wz)) + origin.y;
                yielded++;
                yield return new Vector3(wx, wy, wz);
            }
        }

        static int ResolveHeightmapResolution(byte[] rawBytes)
        {
            if (rawBytes == null || rawBytes.Length < 2)
                return DefaultHeightmapResolution;

            int samples = rawBytes.Length / 2;
            int side = Mathf.RoundToInt(Mathf.Sqrt(samples));
            if (side * side == samples && IsPowerOfTwoPlusOne(side))
                return side;

            return DefaultHeightmapResolution;
        }

        static bool IsPowerOfTwoPlusOne(int value)
        {
            int n = value - 1;
            return n >= 32 && (n & (n - 1)) == 0;
        }

        static float[,] BuildHeights(
            byte[] rawBytes,
            int resolution,
            Vector3 terrainOrigin,
            float terrainSize,
            Rect fieldRectXZ,
            Vector2 fieldCenterXZ,
            float flatMargin,
            float falloff)
        {
            var heights = new float[resolution, resolution];
            bool hasRaw = rawBytes != null && rawBytes.Length >= resolution * resolution * 2;

            // Rango real del heightmap de 16 bits para aprovechar toda la altura [0..1] sin escalón en valles.
            ushort minRaw = ushort.MaxValue;
            ushort maxRaw = 0;
            if (hasRaw)
            {
                int total = resolution * resolution;
                for (int i = 0; i < total; i++)
                {
                    int o = i * 2;
                    ushort val = (ushort)(rawBytes[o] | (rawBytes[o + 1] << 8));
                    if (val < minRaw) minRaw = val;
                    if (val > maxRaw) maxRaw = val;
                }
            }

            float rawSpan = maxRaw > minRaw ? (maxRaw - minRaw) : 1f;
            float invRes = 1f / (resolution - 1);
            float halfTerrain = Mathf.Max(1f, terrainSize * 0.5f);

            for (int y = 0; y < resolution; y++)
            {
                // En .r16.bytes la fila 0 es el norte (+Z); en TerrainData.SetHeights y=0 es el sur (-Z).
                int srcRow = (resolution - 1) - y;
                float worldZ = terrainOrigin.z + (y * invRes) * terrainSize;

                for (int x = 0; x < resolution; x++)
                {
                    float worldX = terrainOrigin.x + (x * invRes) * terrainSize;
                    var pXZ = new Vector2(worldX, worldZ);

                    float mask = Mask(pXZ, fieldRectXZ, flatMargin, falloff);
                    if (mask <= 0f)
                    {
                        heights[y, x] = 0f;
                        continue;
                    }

                    float hNorm;
                    if (hasRaw)
                    {
                        int offset = (srcRow * resolution + x) * 2;
                        ushort raw = (ushort)(rawBytes[offset] | (rawBytes[offset + 1] << 8));
                        hNorm = (raw - minRaw) / rawSpan;
                    }
                    else
                    {
                        hNorm = Mathf.PerlinNoise(worldX * 0.0025f + 13.7f, worldZ * 0.0025f + 7.3f);
                    }

                    // Factor radial creciente: colinas bajas cerca del margen, cerros más altos en el horizonte.
                    float distCenter = Vector2.Distance(pXZ, fieldCenterXZ);
                    float radial01 = Mathf.Clamp01(distCenter / halfTerrain);
                    float radialFactor = Mathf.Lerp(0.40f, 1.0f, Mathf.Pow(radial01, 0.85f));

                    heights[y, x] = Mathf.Clamp01(hNorm * mask * radialFactor);
                }
            }

            return heights;
        }

        static void BuildAndApplySplatmap(TerrainData data, int layerCount, float maxHeight)
        {
            data.alphamapResolution = AlphamapResolution;
            var alphamaps = new float[AlphamapResolution, AlphamapResolution, layerCount];
            float invAlpha = 1f / (AlphamapResolution - 1);

            for (int y = 0; y < AlphamapResolution; y++)
            {
                float v = y * invAlpha;
                for (int x = 0; x < AlphamapResolution; x++)
                {
                    float u = x * invAlpha;

                    if (layerCount == 1)
                    {
                        alphamaps[y, x, 0] = 1f;
                        continue;
                    }

                    float steepness = data.GetSteepness(u, v);
                    float heightNorm = Mathf.Clamp01(data.GetInterpolatedHeight(u, v) / maxHeight);

                    if (layerCount == 2)
                    {
                        float wSlope = Smooth01((steepness - 10f) / 18f);
                        float wElev = Smooth01((heightNorm - 0.14f) / 0.42f);
                        float wSecond = Mathf.Clamp01(wSlope * 0.75f + wElev * 0.45f);
                        alphamaps[y, x, 0] = 1f - wSecond;
                        alphamaps[y, x, 1] = wSecond;
                        continue;
                    }

                    // 3 o más capas: [0] pasto seco (planos), [1] pasto verde (zonas medias), [2] tierra (pendientes fuertes).
                    float wDirt = Smooth01((steepness - 18f) / 18f);
                    float wMidHeight = Smooth01((heightNorm - 0.08f) / 0.28f);
                    float wMidSlope = Smooth01((steepness - 6f) / 12f);

                    float wGreen = Mathf.Clamp01((wMidHeight * 0.72f + wMidSlope * 0.55f) * (1f - 0.65f * wDirt));
                    float wDry = Mathf.Clamp01((1f - wDirt) * (1f - wGreen * 0.85f));

                    float sum = wDry + wGreen + wDirt;
                    if (sum <= 1e-5f)
                    {
                        alphamaps[y, x, 0] = 1f;
                    }
                    else
                    {
                        float invSum = 1f / sum;
                        alphamaps[y, x, 0] = wDry * invSum;
                        alphamaps[y, x, 1] = wGreen * invSum;
                        alphamaps[y, x, 2] = wDirt * invSum;
                    }
                }
            }

            data.SetAlphamaps(0, 0, alphamaps);
        }

        static float Smooth01(float x)
        {
            float c = Mathf.Clamp01(x);
            return c * c * (3f - 2f * c);
        }

        void OnDestroy()
        {
            if (ownedTerrainData != null)
            {
                if (Application.isPlaying) Destroy(ownedTerrainData);
                else DestroyImmediate(ownedTerrainData);
                ownedTerrainData = null;
            }

            if (ownedMaterial != null)
            {
                if (Application.isPlaying) Destroy(ownedMaterial);
                else DestroyImmediate(ownedMaterial);
                ownedMaterial = null;
            }
        }
    }
}
