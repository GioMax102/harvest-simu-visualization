using UnityEngine;
using UnityEngine.Rendering;

namespace HarvestSim.Visualization
{
    /// <summary>
    /// Carga visible de grano en la tolva de un carro tolva y sinfín lateral de descarga en bodega.
    /// Genera el montón de grano como una caja con domo paramétrico <c>h(u, v) = (1 − u²)(1 − v²)</c>
    /// sobre una rejilla de 12×8 celdas, y reutiliza <see cref="GrainStreamMesh"/> para el chorro al descargar.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CartLoad : MonoBehaviour
    {
        const string RigName = "Carga_Carro";
        const int GridU = 12;
        const int GridV = 8;
        const float FillSmoothSpeed = 3.2f;
        const float DumpTransitionSeconds = 0.85f;
        const float FlowRampSeconds = 0.35f;
        const float FoldedTiltDeg = 18f;
        const float DumpingTiltDeg = 64f;

        Transform rigRoot;
        Transform moundTransform;
        MeshRenderer moundRenderer;
        Transform chutePivot;
        GrainStreamMesh grainStream;

        Mesh moundMesh;
        Mesh chuteMesh;
        Material ownedGrainMaterial;
        Material ownedMetalMaterial;

        float hopperBaseY;
        float hopperFillSpanY;
        float targetFill01;
        float currentFill01;

        bool dumping;
        bool hasExplicitTarget;
        Vector3 explicitTargetWorld;
        float linearDumpT;
        float linearFlowT;

        /// <summary>Nivel de llenado suavizado actual en [0, 1].</summary>
        public float Fill01 => currentFill01;

        /// <summary>Nivel de llenado objetivo en [0, 1].</summary>
        public float TargetFill01 => targetFill01;

        /// <summary>Indica si el carro está descargando en bodega.</summary>
        public bool IsDumping => dumping;

        /// <summary>Boquilla del sinfín/tubo lateral del remolque.</summary>
        public Transform Spout { get; private set; }

        /// <summary>
        /// Adjunta (o reconstruye) el montón de grano y el tubo lateral de descarga en un carro.
        /// </summary>
        public static CartLoad Attach(Transform cart, Bounds bodyLocalBounds, Material grain)
        {
            if (cart == null)
                return null;

            if (!cart.TryGetComponent(out CartLoad load))
                load = cart.gameObject.AddComponent<CartLoad>();

            load.Build(bodyLocalBounds, grain);
            return load;
        }

        /// <summary>Define el llenado objetivo del carro en [0, 1] (se interpola suavemente).</summary>
        public void SetFill(float fill01)
        {
            targetFill01 = Mathf.Clamp01(fill01);
        }

        /// <summary>Activa o desactiva la descarga lateral del carro hacia el suelo/bodega.</summary>
        public void SetDumping(bool on)
        {
            SetDumping(on, null);
        }

        /// <summary>Activa o desactiva la descarga lateral con un punto destino opcional en espacio mundo.</summary>
        public void SetDumping(bool on, Vector3? targetWorld)
        {
            dumping = on;
            if (targetWorld.HasValue)
            {
                hasExplicitTarget = true;
                explicitTargetWorld = targetWorld.Value;
            }
            else
            {
                hasExplicitTarget = false;
            }
        }

        void Build(Bounds bodyLocalBounds, Material grain)
        {
            CleanupOwnedResources();

            Transform existing = transform.Find(RigName);
            if (existing != null)
            {
                if (Application.isPlaying) Destroy(existing.gameObject);
                else DestroyImmediate(existing.gameObject);
            }

            if (bodyLocalBounds.size.sqrMagnitude < 0.01f)
            {
                var fallbackSize = new Vector3(2.8f, 2.9f, 7.5f);
                bodyLocalBounds = new Bounds(new Vector3(0f, fallbackSize.y * 0.5f, 0f), fallbackSize);
            }

            Vector3 min = bodyLocalBounds.min;
            Vector3 max = bodyLocalBounds.max;
            Vector3 size = bodyLocalBounds.size;
            Vector3 center = bodyLocalBounds.center;

            var rootGo = new GameObject(RigName);
            rigRoot = rootGo.transform;
            rigRoot.SetParent(transform, false);

            // Tolva en el 55% trasero del largo, ~55% de altura y 80% del ancho.
            float hopperWidth = size.x * 0.80f;
            float hopperLength = size.z * 0.51f;
            float hopperCenterZ = min.z + size.z * (0.55f * 0.5f);
            hopperBaseY = min.y + size.y * 0.42f;
            float hopperTopY = min.y + size.y * 0.55f;
            hopperFillSpanY = Mathf.Max(0.25f, (max.y - hopperBaseY) * 0.72f);
            float baseBoxHeight = Mathf.Max(0.18f, hopperTopY - hopperBaseY);
            float domeHeight = Mathf.Max(0.22f, size.y * 0.24f);

            moundMesh = BuildGrainMoundMesh(hopperWidth, hopperLength, baseBoxHeight, domeHeight);

            var moundGo = new GameObject("Monton_Grano");
            moundTransform = moundGo.transform;
            moundTransform.SetParent(rigRoot, false);
            moundTransform.localPosition = new Vector3(center.x, hopperBaseY, hopperCenterZ);

            var mf = moundGo.AddComponent<MeshFilter>();
            mf.sharedMesh = moundMesh;
            moundRenderer = moundGo.AddComponent<MeshRenderer>();
            moundRenderer.sharedMaterial = ResolveGrainMaterial(grain);
            moundRenderer.shadowCastingMode = ShadowCastingMode.On;
            moundRenderer.receiveShadows = true;

            // Pequeño sinfín/tubo lateral de descarga en el costado izquierdo del remolque.
            BuildSideChute(min, max, size, hopperCenterZ, grain);

            currentFill01 = 0f;
            targetFill01 = 0f;
            linearDumpT = 0f;
            linearFlowT = 0f;
            ApplyMoundFill(0f);
            ApplyDumpPose(0f);
            if (grainStream != null) grainStream.SetFlow(0f);
        }

        /// <summary>
        /// Construye la malla del montón de grano: caja base + tapa abombada con
        /// <c>h(u, v) = (1 − u²)(1 − v²)</c> sobre una rejilla de 12×8 celdas.
        /// </summary>
        static Mesh BuildGrainMoundMesh(float width, float length, float boxHeight, float domeHeight)
        {
            var mb = new MeshBuilder();
            float halfW = width * 0.5f;
            float halfL = length * 0.5f;

            // Rejilla superior 12×8 (13×9 vértices) con h(u, v) = (1 - u²)(1 - v²).
            int cols = GridU + 1;
            int rows = GridV + 1;
            int topStart = mb.VertexCount;

            for (int r = 0; r < rows; r++)
            {
                float tv = (float)r / GridV;
                float v = tv * 2f - 1f; // [-1, 1] a lo largo de Z
                float oneMinusV2 = 1f - v * v;
                float z = v * halfL;

                for (int c = 0; c < cols; c++)
                {
                    float tu = (float)c / GridU;
                    float u = tu * 2f - 1f; // [-1, 1] a lo ancho de X
                    float oneMinusU2 = 1f - u * u;
                    float x = u * halfW;

                    float h = oneMinusU2 * oneMinusV2;
                    float y = boxHeight + domeHeight * h;

                    // Normal analítica a partir de las derivadas parciales de y(x, z).
                    float dydx = (-2f * domeHeight * u * oneMinusV2) / Mathf.Max(halfW, 1e-4f);
                    float dydz = (-2f * domeHeight * v * oneMinusU2) / Mathf.Max(halfL, 1e-4f);
                    Vector3 normal = new Vector3(-dydx, 1f, -dydz).normalized;

                    mb.AddVertex(new Vector3(x, y, z), normal, new Vector2(tu * width, tv * length));
                }
            }

            for (int r = 0; r < GridV; r++)
            {
                for (int c = 0; c < GridU; c++)
                {
                    int i0 = topStart + r * cols + c;
                    int i1 = i0 + 1;
                    int i2 = i0 + cols;
                    int i3 = i2 + 1;
                    // Giro horario visto desde +Y para que la normal apunte hacia arriba.
                    mb.AddTriangle(i0, i2, i3);
                    mb.AddTriangle(i0, i3, i1);
                }
            }

            // Paredes laterales de la caja desde y=0 hasta y=boxHeight (donde h=0 en los bordes).
            var bl0 = new Vector3(-halfW, 0f, -halfL);
            var br0 = new Vector3(halfW, 0f, -halfL);
            var fl0 = new Vector3(-halfW, 0f, halfL);
            var fr0 = new Vector3(halfW, 0f, halfL);
            var bl1 = new Vector3(-halfW, boxHeight, -halfL);
            var br1 = new Vector3(halfW, boxHeight, -halfL);
            var fl1 = new Vector3(-halfW, boxHeight, halfL);
            var fr1 = new Vector3(halfW, boxHeight, halfL);

            mb.AddQuad(bl0, bl1, br1, br0, Vector3.back, Vector2.zero, new Vector2(width, boxHeight));
            mb.AddQuad(fr0, fr1, fl1, fl0, Vector3.forward, Vector2.zero, new Vector2(width, boxHeight));
            mb.AddQuad(fl0, fl1, bl1, bl0, Vector3.left, Vector2.zero, new Vector2(length, boxHeight));
            mb.AddQuad(br0, br1, fr1, fr0, Vector3.right, Vector2.zero, new Vector2(length, boxHeight));

            return mb.ToMesh("Malla_Monton_Grano");
        }

        void BuildSideChute(Vector3 min, Vector3 max, Vector3 size, float hopperCenterZ, Material grain)
        {
            float chuteX = min.x + size.x * 0.06f;
            float chuteY = Mathf.Lerp(min.y, max.y, 0.62f);
            float chuteZ = hopperCenterZ + size.z * 0.14f;

            var pivotGo = new GameObject("Tubo_Descarga_Pivote");
            chutePivot = pivotGo.transform;
            chutePivot.SetParent(rigRoot, false);
            chutePivot.localPosition = new Vector3(chuteX, chuteY, chuteZ);

            float chuteLength = Mathf.Max(1.0f, size.y * 0.72f);
            float chuteRadius = Mathf.Max(0.07f, size.x * 0.045f);

            var mb = new MeshBuilder();
            // Base del tubo y segmento principal a lo largo de +Y del pivote (se inclina hacia -X con rotación Z).
            mb.AddCylinder(Vector3.zero, chuteRadius * 1.35f, chuteRadius * 1.4f, 10, capTop: true, capBottom: true);
            mb.AddCylinder(Vector3.zero, chuteRadius, chuteLength, 12, capTop: true, capBottom: false);
            // Pequeña boquilla en la punta.
            mb.AddCylinder(
                new Vector3(0f, chuteLength - chuteRadius * 0.3f, 0f),
                chuteRadius * 1.18f,
                chuteRadius * 1.4f,
                12,
                capTop: false,
                capBottom: true,
                topRadius: chuteRadius * 1.35f);

            chuteMesh = mb.ToMesh("Malla_Tubo_Carro");

            var meshGo = new GameObject("Tubo_Descarga");
            meshGo.transform.SetParent(chutePivot, false);
            var mf = meshGo.AddComponent<MeshFilter>();
            mf.sharedMesh = chuteMesh;
            var mr = meshGo.AddComponent<MeshRenderer>();
            mr.sharedMaterial = ResolveMetalMaterial();
            mr.shadowCastingMode = ShadowCastingMode.On;
            mr.receiveShadows = true;

            var spoutGo = new GameObject("Boquilla_Carro");
            Spout = spoutGo.transform;
            Spout.SetParent(chutePivot, false);
            Spout.localPosition = new Vector3(0f, chuteLength + chuteRadius * 0.8f, 0f);
            Spout.localRotation = Quaternion.LookRotation(Vector3.down, Vector3.forward);

            float streamR0 = Mathf.Max(0.05f, chuteRadius * 0.8f);
            grainStream = GrainStreamMesh.Create(rigRoot, grain, streamR0, streamR0 * 1.5f, 14, 10, "Chorro_Grano_Carro");
        }

        Material ResolveGrainMaterial(Material grain)
        {
            if (grain != null)
                return grain;

            Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            ownedGrainMaterial = new Material(shader) { name = "Mat_Grano_Tolva" };
            var gold = new Color(0.92f, 0.74f, 0.18f, 1f);
            if (ownedGrainMaterial.HasProperty("_BaseColor")) ownedGrainMaterial.SetColor("_BaseColor", gold);
            if (ownedGrainMaterial.HasProperty("_Color")) ownedGrainMaterial.SetColor("_Color", gold);
            if (ownedGrainMaterial.HasProperty("_Smoothness")) ownedGrainMaterial.SetFloat("_Smoothness", 0.25f);
            return ownedGrainMaterial;
        }

        Material ResolveMetalMaterial()
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            ownedMetalMaterial = new Material(shader) { name = "Mat_Tubo_Carro" };
            var darkMetal = new Color(0.32f, 0.35f, 0.38f, 1f);
            if (ownedMetalMaterial.HasProperty("_BaseColor")) ownedMetalMaterial.SetColor("_BaseColor", darkMetal);
            if (ownedMetalMaterial.HasProperty("_Color")) ownedMetalMaterial.SetColor("_Color", darkMetal);
            if (ownedMetalMaterial.HasProperty("_Metallic")) ownedMetalMaterial.SetFloat("_Metallic", 0.65f);
            if (ownedMetalMaterial.HasProperty("_Smoothness")) ownedMetalMaterial.SetFloat("_Smoothness", 0.4f);
            return ownedMetalMaterial;
        }

        void Update()
        {
            float frame = Time.timeScale <= 1e-6f ? Time.unscaledDeltaTime : Time.deltaTime;
            if (frame > 0f) Step(frame);
        }

        /// <summary>Lleva la animación a su estado final sin esperar cuadros (capturas en el editor).</summary>
        public void Settle()
        {
            for (int i = 0; i < 120; i++) Step(0.05f);
        }

        void Step(float dt)
        {

            // Interpolación suave del nivel de grano.
            if (!Mathf.Approximately(currentFill01, targetFill01))
            {
                float factor = 1f - Mathf.Exp(-FillSmoothSpeed * dt);
                currentFill01 = Mathf.Lerp(currentFill01, targetFill01, factor);
                if (Mathf.Abs(currentFill01 - targetFill01) < 0.001f)
                    currentFill01 = targetFill01;
                ApplyMoundFill(currentFill01);
            }

            // Inclinación del tubo lateral y control del chorro al descargar en bodega.
            if (dumping)
            {
                linearDumpT = Mathf.MoveTowards(linearDumpT, 1f, dt / DumpTransitionSeconds);
                if (linearDumpT >= 0.9f)
                    linearFlowT = Mathf.MoveTowards(linearFlowT, 1f, dt / FlowRampSeconds);
            }
            else
            {
                linearFlowT = Mathf.MoveTowards(linearFlowT, 0f, dt / FlowRampSeconds);
                if (linearFlowT <= 0.15f)
                    linearDumpT = Mathf.MoveTowards(linearDumpT, 0f, dt / DumpTransitionSeconds);
            }

            float dump01 = GrainStreamMesh.Hermite01(linearDumpT);
            float flow01 = GrainStreamMesh.Hermite01(linearFlowT);

            ApplyDumpPose(dump01);

            if (grainStream != null && Spout != null)
            {
                if (flow01 > 0.001f || dumping)
                    grainStream.UpdateEndpoints(Spout.position, ResolveDumpTargetWorld());
                grainStream.SetFlow(flow01);
            }
        }

        void ApplyMoundFill(float fill01)
        {
            if (moundTransform == null || moundRenderer == null)
                return;

            bool visible = fill01 > 0.005f;
            moundRenderer.enabled = visible;
            if (!visible)
                return;

            float scaleY = Mathf.Lerp(0.15f, 1.0f, fill01);
            Vector3 pos = moundTransform.localPosition;
            pos.y = hopperBaseY + hopperFillSpanY * fill01 * 0.45f;
            moundTransform.localPosition = pos;
            moundTransform.localScale = new Vector3(1f, scaleY, 1f);
        }

        void ApplyDumpPose(float dump01)
        {
            if (chutePivot == null)
                return;

            // Rotación positiva alrededor de +Z inclina el eje +Y del tubo hacia la izquierda (-X).
            float tiltDeg = Mathf.Lerp(FoldedTiltDeg, DumpingTiltDeg, dump01);
            chutePivot.localRotation = Quaternion.Euler(0f, 0f, tiltDeg);
        }

        Vector3 ResolveDumpTargetWorld()
        {
            if (hasExplicitTarget)
                return explicitTargetWorld;

            Vector3 spoutPos = Spout.position;
            Vector3 leftWorld = -transform.right;
            Vector3 target = spoutPos + leftWorld * 2.4f;
            target.y = transform.position.y;
            return target;
        }

        void CleanupOwnedResources()
        {
            DestroyObject(ref moundMesh);
            DestroyObject(ref chuteMesh);
            DestroyObject(ref ownedGrainMaterial);
            DestroyObject(ref ownedMetalMaterial);
        }

        static void DestroyObject<T>(ref T obj) where T : Object
        {
            if (obj == null) return;
            if (Application.isPlaying) Destroy(obj);
            else DestroyImmediate(obj);
            obj = null;
        }

        void OnDestroy()
        {
            CleanupOwnedResources();
        }
    }
}
