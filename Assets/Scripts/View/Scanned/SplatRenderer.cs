using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace HarvestSim.Visualization
{
    /// <summary>
    /// Construye y dibuja un objeto escaneado de Gaussian Splats (.splat.bytes) como una malla
    /// de quads billboard utilizando el shader Harvest/GaussianSplat.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class SplatRenderer : MonoBehaviour
    {
        const string DefaultShaderName = "Harvest/GaussianSplat";

        [Header("Datos y material")]
        [SerializeField] TextAsset data;
        [SerializeField] Material material;

        [Header("Nivel de detalle y renderizado")]
        [Tooltip("Usa 1 de cada N splats para instancias lejanas (1 = detalle completo).")]
        [SerializeField, Min(1)] int lodStride = 1;
        [Tooltip("Activa mezcla alfa premultiplicada (_SPLAT_BLEND) en lugar de Alpha-to-Coverage + dither.")]
        [SerializeField] bool useAlphaBlend;

        Mesh generatedMesh;
        Material ownedMaterial;
        MeshFilter meshFilter;
        MeshRenderer meshRenderer;

        public SplatAsset Asset { get; private set; }
        public Mesh GeneratedMesh => generatedMesh;
        public Material ActiveMaterial => material != null ? material : ownedMaterial;
        public int RenderedSplats { get; private set; }

        void Awake()
        {
            if (data != null && generatedMesh == null)
                Rebuild();
        }

        void OnDestroy()
        {
            ReleaseResources();
        }

        /// <summary>Reconstruye la malla y asigna MeshFilter/MeshRenderer a partir del TextAsset actual.</summary>
        public void Rebuild()
        {
            if (data == null)
            {
                Debug.LogWarning($"[{nameof(SplatRenderer)}] '{name}' no tiene un TextAsset asignado.", this);
                return;
            }

            ReleaseMeshOnly();

            int stride = Mathf.Max(1, lodStride);
            // La malla se comparte entre todas las copias del mismo escaneo y densidad: armarla cuesta
            // (4 vértices por splat) y las rocas son iguales salvo su transformación.
            var key = (data.GetInstanceID(), stride);
            if (!SharedMeshes.TryGetValue(key, out var shared) || shared.mesh == null)
            {
                var asset = SplatAsset.Load(data);
                shared = (asset, BuildMesh(asset, stride, data.name + "_x" + stride));
                SharedMeshes[key] = shared;
            }
            Asset = shared.asset;
            generatedMesh = shared.mesh;
            RenderedSplats = (Asset.Count + stride - 1) / stride;

            if (!TryGetComponent(out meshFilter))
                meshFilter = gameObject.AddComponent<MeshFilter>();
            if (!TryGetComponent(out meshRenderer))
                meshRenderer = gameObject.AddComponent<MeshRenderer>();

            meshFilter.sharedMesh = generatedMesh;
            meshRenderer.sharedMaterial = EnsureMaterial();
            meshRenderer.shadowCastingMode = ShadowCastingMode.On;
            meshRenderer.receiveShadows = false;
        }

        /// <summary>Configura un nuevo conjunto de datos y reconstruye la geometría.</summary>
        public void Configure(TextAsset splatData, Material customMaterial = null, int stride = 1, bool alphaBlend = false)
        {
            data = splatData;
            if (customMaterial != null)
            {
                if (ownedMaterial != null)
                {
                    DestroySafe(ownedMaterial);
                    ownedMaterial = null;
                }
                material = customMaterial;
            }
            lodStride = Mathf.Max(1, stride);
            useAlphaBlend = alphaBlend;
            Rebuild();
        }

        /// <summary>Instancia un objeto escaneado en la jerarquía con posición, orientación Y y escala.</summary>
        public static SplatRenderer Create(Transform parent, TextAsset data, Vector3 pos, float yawDeg, float scale)
        {
            return Create(parent, data, pos, yawDeg, scale, 1, null);
        }

        /// <summary>Instancia un objeto escaneado permitiendo especificar stride de LOD y material compartido.</summary>
        public static SplatRenderer Create(
            Transform parent,
            TextAsset data,
            Vector3 pos,
            float yawDeg,
            float scale,
            int lodStride,
            Material sharedMaterial)
        {
            return Create(parent, data, pos, Quaternion.Euler(0f, yawDeg, 0f), Vector3.one * scale, lodStride, sharedMaterial);
        }

        /// <summary>
        /// Instancia un objeto escaneado con rotación completa y escala por eje (rocas de obstáculo: giro, inclinación
        /// y proporciones distintas). El shader transforma el centro de cada splat con la matriz completa y escala su
        /// radio con la escala promedio, así que una escala no uniforme moderada deforma la roca sin romper los splats.
        /// </summary>
        public static SplatRenderer Create(
            Transform parent,
            TextAsset data,
            Vector3 pos,
            Quaternion rotation,
            Vector3 scale,
            int lodStride,
            Material sharedMaterial)
        {
            if (data == null)
                throw new ArgumentNullException(nameof(data), "Se requiere un TextAsset .splat.bytes para crear SplatRenderer.");

            var go = new GameObject($"Splat_{data.name}");
            if (parent != null)
                go.transform.SetParent(parent, false);

            go.transform.localPosition = pos;
            go.transform.localRotation = rotation;
            go.transform.localScale = scale;

            var renderer = go.AddComponent<SplatRenderer>();
            renderer.data = data;
            renderer.material = sharedMaterial;
            renderer.lodStride = Mathf.Max(1, lodStride);
            renderer.Rebuild();
            return renderer;
        }

        Material EnsureMaterial()
        {
            if (material != null)
            {
                ApplyBlendMode(material, useAlphaBlend);
                return material;
            }

            if (ownedMaterial == null)
            {
                Shader shader = Shader.Find(DefaultShaderName);
                if (shader == null)
                {
                    Debug.LogError($"[{nameof(SplatRenderer)}] No se encontró el shader '{DefaultShaderName}'.", this);
                    shader = Shader.Find("Universal Render Pipeline/Unlit");
                }

                ownedMaterial = new Material(shader) { name = "GaussianSplat_Runtime" };
            }

            ApplyBlendMode(ownedMaterial, useAlphaBlend);
            return ownedMaterial;
        }

        /// <summary>Alterna el material entre modo opaco con dither/Alpha-to-Coverage y mezcla transparente.</summary>
        public static void ApplyBlendMode(Material mat, bool alphaBlend)
        {
            if (mat == null) return;

            if (alphaBlend)
            {
                mat.EnableKeyword("_SPLAT_BLEND");
                mat.SetFloat("_SplatBlend", 1f);
                mat.SetFloat("_SrcBlend", (float)BlendMode.One);
                mat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
                mat.SetFloat("_ZWrite", 0f);
                mat.SetFloat("_AlphaToMask", 0f);
                mat.renderQueue = (int)RenderQueue.Transparent;
            }
            else
            {
                mat.DisableKeyword("_SPLAT_BLEND");
                mat.SetFloat("_SplatBlend", 0f);
                mat.SetFloat("_SrcBlend", (float)BlendMode.One);
                mat.SetFloat("_DstBlend", (float)BlendMode.Zero);
                mat.SetFloat("_ZWrite", 1f);
                mat.SetFloat("_AlphaToMask", 1f);
                mat.renderQueue = (int)RenderQueue.AlphaTest;
            }
        }

        static Mesh BuildMesh(SplatAsset asset, int stride, string objectName)
        {
            int count = (asset.Count + stride - 1) / stride;
            int vertCount = count * 4;
            int triCount = count * 6;

            var vertices = new Vector3[vertCount];
            var uv0 = new Vector2[vertCount];
            var uv1 = new Vector2[vertCount];
            var colors = new Color32[vertCount];
            var triangles = new int[triCount];

            // Compensación del radio cuando se omiten splats: moderada en LOD lejano (≤ 3) y casi completa con
            // densidades bajas (rocas de obstáculo, 1 de cada 4 a 16), para que la roca no se vea salpicada.
            float radiusComp = stride <= 1 ? 1f : stride <= 3 ? Mathf.Min(Mathf.Sqrt(stride), 1.85f) : Mathf.Min(Mathf.Sqrt(stride), 3.6f);
            float maxRadius = 0f;

            var c0 = new Vector2(-1f, -1f);
            var c1 = new Vector2(1f, -1f);
            var c2 = new Vector2(1f, 1f);
            var c3 = new Vector2(-1f, 1f);

            int dst = 0;
            for (int src = 0; src < asset.Count; src += stride)
            {
                Vector3 p = asset.Positions[src];
                float r = asset.Radii[src] * radiusComp;
                if (r > maxRadius) maxRadius = r;
                Color32 col = asset.Colors[src];
                var rVec = new Vector2(r, 0f);

                int v = dst * 4;
                vertices[v] = p;
                vertices[v + 1] = p;
                vertices[v + 2] = p;
                vertices[v + 3] = p;

                uv0[v] = c0;
                uv0[v + 1] = c1;
                uv0[v + 2] = c2;
                uv0[v + 3] = c3;

                uv1[v] = rVec;
                uv1[v + 1] = rVec;
                uv1[v + 2] = rVec;
                uv1[v + 3] = rVec;

                colors[v] = col;
                colors[v + 1] = col;
                colors[v + 2] = col;
                colors[v + 3] = col;

                int t = dst * 6;
                triangles[t] = v;
                triangles[t + 1] = v + 1;
                triangles[t + 2] = v + 2;
                triangles[t + 3] = v;
                triangles[t + 4] = v + 2;
                triangles[t + 5] = v + 3;

                dst++;
            }

            var mesh = new Mesh
            {
                name = $"{objectName}_Splats_{count}",
                indexFormat = IndexFormat.UInt32
            };
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uv0);
            mesh.SetUVs(1, uv1);
            mesh.SetColors(colors);
            mesh.SetTriangles(triangles, 0, false);

            Bounds bounds = asset.Bounds;
            bounds.Expand(maxRadius * 2f);
            mesh.bounds = bounds;
            mesh.UploadMeshData(markNoLongerReadable: true);
            return mesh;
        }

        static readonly System.Collections.Generic.Dictionary<(int, int), (SplatAsset asset, Mesh mesh)> SharedMeshes = new();

        void ReleaseMeshOnly()
        {
            // la malla es compartida (SharedMeshes): no se destruye con una copia
            generatedMesh = null;
        }

        void ReleaseResources()
        {
            ReleaseMeshOnly();
            if (ownedMaterial != null)
            {
                DestroySafe(ownedMaterial);
                ownedMaterial = null;
            }
        }

        static void DestroySafe(UnityEngine.Object obj)
        {
            if (Application.isPlaying)
                Destroy(obj);
            else
                DestroyImmediate(obj);
        }
    }
}
