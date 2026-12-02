using UnityEngine;
using UnityEngine.Rendering;

namespace HarvestSim.Visualization
{
    /// <summary>
    /// Malla tubular procedural a lo largo de una curva de Bézier cúbica para el chorro de grano.
    /// Reutilizada por <see cref="UnloadAuger"/> (cosechadora) y <see cref="CartLoad"/> (carro).
    /// Usa el shader <c>Harvest/GrainStream</c> (propiedades <c>_Flow</c>, <c>_Speed</c>, <c>_Color</c>)
    /// y regenera la geometría únicamente cuando los extremos se desplazan más de 5 cm.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class GrainStreamMesh : MonoBehaviour
    {
        const string GrainStreamShaderName = "Harvest/GrainStream";
        const float RebuildThresholdMeters = 0.05f;
        const float RebuildThresholdSqr = RebuildThresholdMeters * RebuildThresholdMeters;

        static readonly int PropFlow = Shader.PropertyToID("_Flow");
        static readonly int PropSpeed = Shader.PropertyToID("_Speed");
        static readonly int PropColor = Shader.PropertyToID("_Color");
        static readonly int PropBaseColor = Shader.PropertyToID("_BaseColor");
        static readonly int PropEdgeFade = Shader.PropertyToID("_EdgeFade");
        static readonly int PropBaseMap = Shader.PropertyToID("_BaseMap");
        static readonly int PropMainTex = Shader.PropertyToID("_MainTex");
        static readonly int PropSurface = Shader.PropertyToID("_Surface");
        static readonly int PropBlend = Shader.PropertyToID("_Blend");
        static readonly int PropSrcBlend = Shader.PropertyToID("_SrcBlend");
        static readonly int PropDstBlend = Shader.PropertyToID("_DstBlend");
        static readonly int PropZWrite = Shader.PropertyToID("_ZWrite");

        static readonly Color DefaultGrainColor = new Color(0.96f, 0.78f, 0.16f, 1f);
        static Texture2D cachedSoftParticleTexture;

        MeshFilter meshFilter;
        MeshRenderer meshRenderer;
        Mesh runtimeMesh;
        Material runtimeMaterial;

        int lengthSegments = 16;
        int radialSegments = 10;
        float startRadius = 0.16f;
        float endRadius = 0.24f;

        Vector3[] vertices;
        Vector3[] normals;
        Vector2[] uvs;
        int[] triangles;

        bool hasBuilt;
        Vector3 cachedStartLocal;
        Vector3 cachedEndLocal;
        float currentFlow;

        /// <summary>Valor actual del parámetro <c>_Flow</c> en [0, 1].</summary>
        public float Flow01 => currentFlow;

        /// <summary>Material instanciado que usa este chorro.</summary>
        public Material StreamMaterial => runtimeMaterial;

        /// <summary>Renderer de la malla del chorro.</summary>
        public MeshRenderer Renderer => meshRenderer;

        /// <summary>
        /// Crea un objeto hijo con <see cref="GrainStreamMesh"/> configurado con el shader <c>Harvest/GrainStream</c>.
        /// </summary>
        public static GrainStreamMesh Create(
            Transform parent,
            Material grainSource,
            float startRadius = 0.16f,
            float endRadius = 0.24f,
            int lengthSegments = 16,
            int radialSegments = 10,
            string objectName = "Chorro_Grano")
        {
            var go = new GameObject(objectName);
            if (parent != null)
                go.transform.SetParent(parent, false);

            var stream = go.AddComponent<GrainStreamMesh>();
            stream.Initialize(grainSource, startRadius, endRadius, lengthSegments, radialSegments);
            return stream;
        }

        /// <summary>
        /// Interpolación paramétrica cúbica de Hermite: <c>h(t) = 3t² − 2t³</c> para <c>t ∈ [0, 1]</c>.
        /// </summary>
        public static float Hermite01(float t)
        {
            float c = Mathf.Clamp01(t);
            return c * c * (3f - 2f * c);
        }

        /// <summary>
        /// Evalúa una curva de Bézier cúbica:
        /// <c>B(t) = (1−t)³ P₀ + 3(1−t)² t P₁ + 3(1−t) t² P₂ + t³ P₃</c>.
        /// </summary>
        public static Vector3 EvaluateCubicBezier(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
        {
            float u = 1f - t;
            float u2 = u * u;
            float t2 = t * t;
            return (u2 * u) * p0
                 + (3f * u2 * t) * p1
                 + (3f * u * t2) * p2
                 + (t2 * t) * p3;
        }

        /// <summary>
        /// Derivada (tangente) de una curva de Bézier cúbica en <paramref name="t"/>.
        /// </summary>
        public static Vector3 EvaluateCubicBezierTangent(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
        {
            float u = 1f - t;
            return 3f * u * u * (p1 - p0)
                 + 6f * u * t * (p2 - p1)
                 + 3f * t * t * (p3 - p2);
        }

        /// <summary>
        /// Crea un material URP transparente para sistemas de partículas usando
        /// <c>Universal Render Pipeline/Particles/Unlit</c> y una textura radial suave generada por código.
        /// </summary>
        public static Material CreateParticleMaterial(Color baseColor, bool additive = false)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (shader == null)
                shader = Shader.Find("Particles/Standard Unlit");
            if (shader == null)
                shader = Shader.Find("Sprites/Default");

            var mat = new Material(shader) { name = "Mat_Particula_URP" };
            Texture2D tex = GetSoftParticleTexture();
            if (mat.HasProperty(PropBaseMap)) mat.SetTexture(PropBaseMap, tex);
            if (mat.HasProperty(PropMainTex)) mat.SetTexture(PropMainTex, tex);
            if (mat.HasProperty(PropBaseColor)) mat.SetColor(PropBaseColor, baseColor);
            if (mat.HasProperty(PropColor)) mat.SetColor(PropColor, baseColor);

            // Configuración de superficie transparente para URP Particles/Unlit.
            if (mat.HasProperty(PropSurface)) mat.SetFloat(PropSurface, 1f);
            if (mat.HasProperty(PropBlend)) mat.SetFloat(PropBlend, additive ? 2f : 0f);
            if (mat.HasProperty(PropSrcBlend)) mat.SetFloat(PropSrcBlend, (float)BlendMode.SrcAlpha);
            if (mat.HasProperty(PropDstBlend))
                mat.SetFloat(PropDstBlend, (float)(additive ? BlendMode.One : BlendMode.OneMinusSrcAlpha));
            if (mat.HasProperty(PropZWrite)) mat.SetFloat(PropZWrite, 0f);

            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.renderQueue = (int)RenderQueue.Transparent;
            return mat;
        }

        /// <summary>
        /// Devuelve una textura circular suave 32×32 generada proceduralmente (en caché estático).
        /// </summary>
        public static Texture2D GetSoftParticleTexture()
        {
            if (cachedSoftParticleTexture != null)
                return cachedSoftParticleTexture;

            const int size = 32;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = "Tex_Particula_Suave",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };

            var pixels = new Color32[size * size];
            float half = (size - 1) * 0.5f;
            for (int y = 0; y < size; y++)
            {
                float dy = (y - half) / half;
                for (int x = 0; x < size; x++)
                {
                    float dx = (x - half) / half;
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);
                    float alpha = 1f - Hermite01(dist);
                    byte a = (byte)Mathf.Clamp(Mathf.RoundToInt(alpha * 255f), 0, 255);
                    pixels[y * size + x] = new Color32(255, 255, 255, a);
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(false, true);
            cachedSoftParticleTexture = tex;
            return tex;
        }

        void Initialize(Material grainSource, float rStart, float rEnd, int lenSegs, int radSegs)
        {
            startRadius = Mathf.Max(0.02f, rStart);
            endRadius = Mathf.Max(0.02f, rEnd);
            lengthSegments = Mathf.Max(4, lenSegs);
            radialSegments = Mathf.Max(4, radSegs);

            meshFilter = gameObject.GetComponent<MeshFilter>();
            if (meshFilter == null) meshFilter = gameObject.AddComponent<MeshFilter>();

            meshRenderer = gameObject.GetComponent<MeshRenderer>();
            if (meshRenderer == null) meshRenderer = gameObject.AddComponent<MeshRenderer>();

            runtimeMesh = new Mesh { name = "Malla_Chorro_Grano" };
            runtimeMesh.MarkDynamic();
            meshFilter.sharedMesh = runtimeMesh;

            runtimeMaterial = CreateStreamMaterial(grainSource);
            meshRenderer.sharedMaterial = runtimeMaterial;
            meshRenderer.shadowCastingMode = ShadowCastingMode.Off;
            meshRenderer.receiveShadows = false;
            meshRenderer.enabled = false;

            AllocateBuffers();
            SetFlow(0f);
        }

        static Material CreateStreamMaterial(Material grainSource)
        {
            Color color = ExtractColor(grainSource);

            if (grainSource != null && grainSource.shader != null && grainSource.shader.name == GrainStreamShaderName)
            {
                var clone = new Material(grainSource) { name = "Mat_Chorro_Grano_Inst" };
                clone.SetFloat(PropFlow, 0f);
                return clone;
            }

            Shader shader = Shader.Find(GrainStreamShaderName);
            if (shader != null)
            {
                var mat = new Material(shader) { name = "Mat_Chorro_Grano" };
                mat.SetColor(PropColor, color);
                mat.SetFloat(PropSpeed, 3.5f);
                mat.SetFloat(PropFlow, 0f);
                // Borde suave angosto para que un tubo cerrado se vea continuo desde cualquier ángulo.
                mat.SetFloat(PropEdgeFade, 0.08f);
                return mat;
            }

            if (grainSource != null)
                return new Material(grainSource) { name = "Mat_Chorro_Grano_Fallback" };

            Shader fallback = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Sprites/Default");
            var fallbackMat = new Material(fallback) { name = "Mat_Chorro_Grano_Fallback" };
            if (fallbackMat.HasProperty(PropBaseColor)) fallbackMat.SetColor(PropBaseColor, color);
            if (fallbackMat.HasProperty(PropColor)) fallbackMat.SetColor(PropColor, color);
            return fallbackMat;
        }

        static Color ExtractColor(Material source)
        {
            if (source == null) return DefaultGrainColor;
            if (source.HasProperty(PropColor)) return source.GetColor(PropColor);
            if (source.HasProperty(PropBaseColor)) return source.GetColor(PropBaseColor);
            return DefaultGrainColor;
        }

        void AllocateBuffers()
        {
            int ringVerts = radialSegments + 1;
            int totalVerts = (lengthSegments + 1) * ringVerts;
            int totalTris = lengthSegments * radialSegments * 6;

            vertices = new Vector3[totalVerts];
            normals = new Vector3[totalVerts];
            uvs = new Vector2[totalVerts];
            triangles = new int[totalTris];

            int t = 0;
            for (int i = 0; i < lengthSegments; i++)
            {
                int rowA = i * ringVerts;
                int rowB = (i + 1) * ringVerts;
                for (int j = 0; j < radialSegments; j++)
                {
                    int a0 = rowA + j;
                    int a1 = a0 + 1;
                    int b0 = rowB + j;
                    int b1 = b0 + 1;

                    triangles[t++] = a0;
                    triangles[t++] = b0;
                    triangles[t++] = a1;

                    triangles[t++] = a1;
                    triangles[t++] = b0;
                    triangles[t++] = b1;
                }
            }
        }

        /// <summary>
        /// Actualiza el nivel de flujo <c>_Flow</c> en [0, 1] y habilita/deshabilita el renderer.
        /// </summary>
        public void SetFlow(float flow01)
        {
            currentFlow = Mathf.Clamp01(flow01);
            if (runtimeMaterial != null && runtimeMaterial.HasProperty(PropFlow))
                runtimeMaterial.SetFloat(PropFlow, currentFlow);

            if (meshRenderer != null)
                meshRenderer.enabled = currentFlow > 0.001f && hasBuilt;
        }

        /// <summary>
        /// Actualiza la malla tubular entre <paramref name="startWorld"/> (boquilla, UV.y=0)
        /// y <paramref name="endWorld"/> (destino, UV.y=1). Regenera solo si algún extremo cambió &gt; 5 cm.
        /// </summary>
        public void UpdateEndpoints(Vector3 startWorld, Vector3 endWorld, bool force = false)
        {
            if (runtimeMesh == null) return;

            Vector3 startLocal = transform.InverseTransformPoint(startWorld);
            Vector3 endLocal = transform.InverseTransformPoint(endWorld);

            if (!force && hasBuilt
                && (startLocal - cachedStartLocal).sqrMagnitude <= RebuildThresholdSqr
                && (endLocal - cachedEndLocal).sqrMagnitude <= RebuildThresholdSqr)
            {
                return;
            }

            cachedStartLocal = startLocal;
            cachedEndLocal = endLocal;
            RebuildMesh(startLocal, endLocal);
            hasBuilt = true;

            if (meshRenderer != null)
                meshRenderer.enabled = currentFlow > 0.001f;
        }

        void RebuildMesh(Vector3 startLocal, Vector3 endLocal)
        {
            Vector3 downLocal = transform.InverseTransformDirection(Vector3.down);
            if (downLocal.sqrMagnitude < 1e-6f) downLocal = Vector3.down;
            else downLocal.Normalize();

            Vector3 delta = endLocal - startLocal;
            float drop = Vector3.Dot(delta, downLocal);
            Vector3 horiz = delta - downLocal * drop;
            float effectiveDrop = Mathf.Max(drop, 0.45f);

            // Puntos de control de la Bézier cúbica: salida suave desde la boquilla y caída por gravedad.
            Vector3 p0 = startLocal;
            Vector3 p1 = startLocal + horiz * 0.28f + downLocal * (effectiveDrop * 0.12f);
            Vector3 p2 = startLocal + horiz * 0.78f + downLocal * (effectiveDrop * 0.52f);
            Vector3 p3 = endLocal;

            // Marco de transporte paralelo (Bishop frame) para evitar torsiones del tubo.
            Vector3 tangent0 = EvaluateCubicBezierTangent(p0, p1, p2, p3, 0f);
            if (tangent0.sqrMagnitude < 1e-6f) tangent0 = downLocal;
            else tangent0.Normalize();

            Vector3 refAxis = Mathf.Abs(Vector3.Dot(tangent0, Vector3.right)) < 0.9f
                ? Vector3.right
                : Vector3.forward;
            Vector3 frameRight = Vector3.Cross(tangent0, refAxis).normalized;
            Vector3 frameUp = Vector3.Cross(frameRight, tangent0).normalized;
            Vector3 prevTangent = tangent0;

            int ringVerts = radialSegments + 1;
            float invLen = 1f / lengthSegments;
            float invRad = 1f / radialSegments;

            for (int i = 0; i <= lengthSegments; i++)
            {
                float v = i * invLen;
                Vector3 center = EvaluateCubicBezier(p0, p1, p2, p3, v);
                Vector3 tangent = EvaluateCubicBezierTangent(p0, p1, p2, p3, v);
                if (tangent.sqrMagnitude < 1e-6f) tangent = prevTangent;
                else tangent.Normalize();

                if (i > 0)
                {
                    Quaternion rot = Quaternion.FromToRotation(prevTangent, tangent);
                    frameRight = (rot * frameRight).normalized;
                    frameUp = Vector3.Cross(frameRight, tangent).normalized;
                    frameRight = Vector3.Cross(tangent, frameUp).normalized;
                }
                prevTangent = tangent;

                float radius = Mathf.Lerp(startRadius, endRadius, v);
                int row = i * ringVerts;

                for (int j = 0; j <= radialSegments; j++)
                {
                    float u = j * invRad;
                    float angle = u * Mathf.PI * 2f;
                    Vector3 radialDir = frameRight * Mathf.Cos(angle) + frameUp * Mathf.Sin(angle);

                    int idx = row + j;
                    vertices[idx] = center + radialDir * radius;
                    normals[idx] = radialDir;
                    uvs[idx] = new Vector2(u, v);
                }
            }

            runtimeMesh.Clear(false);
            runtimeMesh.vertices = vertices;
            runtimeMesh.normals = normals;
            runtimeMesh.uv = uvs;
            runtimeMesh.triangles = triangles;
            runtimeMesh.RecalculateBounds();
        }

        void OnDestroy()
        {
            if (runtimeMesh != null)
            {
                if (Application.isPlaying) Destroy(runtimeMesh);
                else DestroyImmediate(runtimeMesh);
                runtimeMesh = null;
            }

            if (runtimeMaterial != null)
            {
                if (Application.isPlaying) Destroy(runtimeMaterial);
                else DestroyImmediate(runtimeMaterial);
                runtimeMaterial = null;
            }
        }
    }
}
