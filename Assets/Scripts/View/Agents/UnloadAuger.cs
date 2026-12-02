using UnityEngine;
using UnityEngine.Rendering;

namespace HarvestSim.Visualization
{
    /// <summary>
    /// Sinfín articulado de descarga para la cosechadora:
    /// se monta en el costado izquierdo (-X local), se despliega con una curva paramétrica
    /// cúbica de Hermite <c>h(t) = 3t² − 2t³</c>, emite un chorro de grano en curva de Bézier
    /// cúbica (<see cref="GrainStreamMesh"/>) y sistemas de partículas en la boquilla y destino.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class UnloadAuger : MonoBehaviour
    {
        const string RigName = "Sinfin_Descarga";
        const string PivotName = "Sinfin_Pivote";
        const float FoldedYawDeg = 175f;
        const float UnfoldedYawDeg = 90f;
        const float MinAimYawDeg = 60f;
        const float MaxAimYawDeg = 165f;
        const float FoldedPitchDeg = 3f;
        const float UnfoldedPitchDeg = 8f;
        const float FlowRampSeconds = 0.4f;
        const float GrainEmissionRate = 180f;
        const float DustEmissionRate = 18f;
        const float DefaultTargetLeftOffset = 6f;

        /// <summary>Duración (en segundos) de la transición de despliegue/plegado.</summary>
        public float unfoldSeconds = 1.6f;

        Transform rigRoot;
        Transform pivot;
        GrainStreamMesh grainStream;
        ParticleSystem spoutParticles;
        ParticleSystem targetDustParticles;
        Transform targetDustTransform;

        Mesh augerMesh;
        Material ownedMetalMaterial;
        Material grainParticleMaterial;
        Material dustParticleMaterial;

        bool unloading;
        /// <summary>Lado (±1) al que hay que pasar el sinfín en cuanto se pliegue; 0 si no hay cambio pendiente.</summary>
        float pendingSide;
        const float SideDeadZone = 0.75f;
        bool hasExplicitTarget;
        Vector3 explicitTargetWorld;
        float linearUnfoldT;
        float linearFlowT;
        float vehicleScale = 1f;

        /// <summary>Indica si el sinfín tiene ordenada la descarga.</summary>
        public bool IsUnloading => unloading;

        /// <summary>Progreso suave del despliegue en [0, 1] evaluado con Hermite cúbica.</summary>
        public float Unfold01 { get; private set; }

        /// <summary>Intensidad actual del flujo de grano en [0, 1].</summary>
        public float Flow01 { get; private set; }

        /// <summary>Transform de la boquilla al final del sinfín (apunta hacia abajo).</summary>
        public Transform Spout { get; private set; }

        /// <summary>
        /// Adjunta (o reconstruye) el sinfín de descarga en la raíz de una cosechadora.
        /// </summary>
        public static UnloadAuger Attach(Transform vehicle, Bounds bodyLocalBounds, Material metal, Material grain)
        {
            if (vehicle == null)
                return null;

            if (!vehicle.TryGetComponent(out UnloadAuger auger))
                auger = vehicle.gameObject.AddComponent<UnloadAuger>();

            auger.Build(bodyLocalBounds, metal, grain);
            return auger;
        }

        /// <summary>
        /// Activa o desactiva la descarga; opcionalmente fija la posición destino en espacio mundo.
        /// Si <paramref name="on"/> es verdadero y no se pasa destino, apunta 6 m a la izquierda de la boquilla en el suelo.
        /// </summary>
        public void SetUnloading(bool on, Vector3? targetWorld = null)
        {
            unloading = on;
            if (targetWorld.HasValue)
            {
                hasExplicitTarget = true;
                explicitTargetWorld = targetWorld.Value;
                // El sinfín sale del lado donde está el carro: si el carro queda a la derecha (+X local), el armado
                // se refleja en X (escala −1). Si el carro cambia de lado con el tubo desplegado (en marcha va por
                // las 8 vecinas), se pliega, cambia de lado y vuelve a desplegarse; nunca salta de golpe. El margen
                // lateral evita que tiemble cuando el carro va justo detrás.
                if (rigRoot != null)
                {
                    float lateral = transform.InverseTransformPoint(targetWorld.Value).x;
                    if (Mathf.Abs(lateral) > SideDeadZone)
                    {
                        float side = lateral > 0f ? -1f : 1f;
                        if (Mathf.Approximately(rigRoot.localScale.x, side)) pendingSide = 0f;
                        else if (Unfold01 < 0.05f) { FlipTo(side); pendingSide = 0f; }
                        else pendingSide = side;
                    }
                }
            }
            else if (!on)
            {
                hasExplicitTarget = false;
            }
        }

        /// <summary>Actualiza la posición destino del chorro de grano en espacio mundo.</summary>
        public void SetTarget(Vector3 world)
        {
            hasExplicitTarget = true;
            explicitTargetWorld = world;
        }

        void Build(Bounds bodyLocalBounds, Material metal, Material grain)
        {
            CleanupOwnedResources();

            Transform existing = transform.Find(RigName);
            if (existing != null)
            {
                if (Application.isPlaying) Destroy(existing.gameObject);
                else DestroyImmediate(existing.gameObject);
            }

            // Fallback razonable si los bounds vienen vacíos.
            if (bodyLocalBounds.size.sqrMagnitude < 0.01f)
            {
                var fallbackSize = new Vector3(4.2f, 3.8f, 9.0f);
                bodyLocalBounds = new Bounds(new Vector3(0f, fallbackSize.y * 0.5f, 0f), fallbackSize);
            }

            Vector3 min = bodyLocalBounds.min;
            Vector3 max = bodyLocalBounds.max;
            Vector3 size = bodyLocalBounds.size;
            Vector3 center = bodyLocalBounds.center;
            vehicleScale = Mathf.Clamp(size.z / 8f, 0.45f, 2.2f);

            var rootGo = new GameObject(RigName);
            rigRoot = rootGo.transform;
            rigRoot.SetParent(transform, false);

            // Pivote en costado izquierdo (-X), ~75% de altura y ~40% hacia atrás del centro.
            float pivotX = min.x + size.x * 0.06f;
            float pivotY = Mathf.Lerp(min.y, max.y, 0.75f);
            float pivotZ = Mathf.Lerp(center.z, min.z, 0.40f);

            var pivotGo = new GameObject(PivotName);
            pivot = pivotGo.transform;
            pivot.SetParent(rigRoot, false);
            pivot.localPosition = new Vector3(pivotX, pivotY, pivotZ);

            // Geometría del tubo, torreta, codo y boquilla con MeshBuilder (sin colliders).
            float tubeLength = Mathf.Max(1.5f, size.z * 0.90f);
            float tubeRadius = Mathf.Max(0.08f, size.x * 0.03f);
            float spoutDrop = Mathf.Max(0.28f, tubeRadius * 3.0f);

            augerMesh = BuildAugerMesh(tubeLength, tubeRadius, spoutDrop);

            var tubeGo = new GameObject("Tubo_Sinfin");
            tubeGo.transform.SetParent(pivot, false);
            var mf = tubeGo.AddComponent<MeshFilter>();
            mf.sharedMesh = augerMesh;
            var mr = tubeGo.AddComponent<MeshRenderer>();
            mr.sharedMaterial = ResolveMetalMaterial(metal);
            mr.shadowCastingMode = ShadowCastingMode.On;
            mr.receiveShadows = true;

            // Transform público Spout al final de la boquilla, apuntando hacia abajo.
            var spoutGo = new GameObject("Boquilla");
            Spout = spoutGo.transform;
            Spout.SetParent(pivot, false);
            Spout.localPosition = new Vector3(0f, -spoutDrop, tubeLength + tubeRadius * 0.7f);
            Spout.localRotation = Quaternion.LookRotation(Vector3.down, Vector3.back);

            // Chorro de grano compartido en Bézier cúbica.
            float streamR0 = Mathf.Max(0.06f, tubeRadius * 0.85f);
            float streamR1 = streamR0 * 1.55f;
            grainStream = GrainStreamMesh.Create(rigRoot, grain, streamR0, streamR1, 16, 10, "Chorro_Grano");

            // Partículas de grano en la boquilla y polvo fino en el punto de impacto.
            BuildSpoutParticles(Spout, tubeRadius);
            BuildTargetDustParticles(rigRoot);

            linearUnfoldT = 0f;
            linearFlowT = 0f;
            Unfold01 = 0f;
            Flow01 = 0f;
            ApplyPivotPose(0f);
            ApplyFlowEffects(0f, ResolveTargetWorld());
        }

        static Mesh BuildAugerMesh(float tubeLength, float tubeRadius, float spoutDrop)
        {
            var mb = new MeshBuilder();

            // Base articulada / torreta en el pivote.
            float collarR = tubeRadius * 1.55f;
            mb.Transform = Matrix4x4.identity;
            mb.AddCylinder(new Vector3(0f, -collarR * 0.85f, 0f), collarR, collarR * 1.7f, 12, capTop: true, capBottom: true);

            // Tubo principal a lo largo de +Z local (AddCylinder construye en +Y, rotamos +90° en X).
            mb.Transform = Matrix4x4.Rotate(Quaternion.Euler(90f, 0f, 0f));
            mb.AddCylinder(Vector3.zero, tubeRadius, tubeLength, 14, capTop: true, capBottom: false);

            // Anillo de refuerzo a mitad del tubo.
            mb.AddCylinder(new Vector3(0f, tubeLength * 0.45f, 0f), tubeRadius * 1.18f, tubeRadius * 1.1f, 14, capTop: true, capBottom: true);

            // Codo curvo (segmento intermedio inclinado 45° hacia abajo).
            float elbowLen = tubeRadius * 1.5f;
            mb.Transform = Matrix4x4.TRS(
                new Vector3(0f, 0f, tubeLength - tubeRadius * 0.2f),
                Quaternion.Euler(135f, 0f, 0f),
                Vector3.one);
            mb.AddCylinder(Vector3.zero, tubeRadius * 1.08f, elbowLen, 12, capTop: true, capBottom: true);

            // Boquilla vertical apuntando hacia abajo (-Y) ligeramente abocinada.
            mb.Transform = Matrix4x4.identity;
            mb.AddCylinder(
                new Vector3(0f, -spoutDrop, tubeLength + tubeRadius * 0.7f),
                radius: tubeRadius * 1.25f,
                height: spoutDrop * 0.92f,
                segments: 12,
                capTop: true,
                capBottom: false,
                topRadius: tubeRadius * 0.95f);

            mb.Transform = Matrix4x4.identity;
            return mb.ToMesh("Malla_Sinfin_Descarga");
        }

        Material ResolveMetalMaterial(Material metal)
        {
            if (metal != null)
                return metal;

            Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            ownedMetalMaterial = new Material(shader) { name = "Mat_Sinfin_Metal" };
            var steel = new Color(0.58f, 0.60f, 0.63f, 1f);
            if (ownedMetalMaterial.HasProperty("_BaseColor")) ownedMetalMaterial.SetColor("_BaseColor", steel);
            if (ownedMetalMaterial.HasProperty("_Color")) ownedMetalMaterial.SetColor("_Color", steel);
            if (ownedMetalMaterial.HasProperty("_Metallic")) ownedMetalMaterial.SetFloat("_Metallic", 0.75f);
            if (ownedMetalMaterial.HasProperty("_Smoothness")) ownedMetalMaterial.SetFloat("_Smoothness", 0.45f);
            return ownedMetalMaterial;
        }

        void BuildSpoutParticles(Transform parent, float tubeRadius)
        {
            var go = new GameObject("Particulas_Grano");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;

            spoutParticles = go.AddComponent<ParticleSystem>();
            spoutParticles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            ParticleSystem.MainModule main = spoutParticles.main;
            main.playOnAwake = false;
            main.loop = true;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.55f, 0.95f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(1.4f, 2.8f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.07f * vehicleScale, 0.14f * vehicleScale);
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(0.98f, 0.82f, 0.20f, 0.95f),
                new Color(0.90f, 0.66f, 0.10f, 0.95f));
            main.gravityModifier = 1f;
            main.maxParticles = 450;

            ParticleSystem.EmissionModule emission = spoutParticles.emission;
            emission.enabled = true;
            emission.rateOverTime = 0f;

            ParticleSystem.ShapeModule shape = spoutParticles.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 12f;
            shape.radius = Mathf.Max(0.05f, tubeRadius * 0.7f);

            var psRenderer = go.GetComponent<ParticleSystemRenderer>();
            grainParticleMaterial = GrainStreamMesh.CreateParticleMaterial(new Color(1f, 0.84f, 0.22f, 1f));
            psRenderer.sharedMaterial = grainParticleMaterial;
            psRenderer.renderMode = ParticleSystemRenderMode.Billboard;
            psRenderer.shadowCastingMode = ShadowCastingMode.Off;
            psRenderer.receiveShadows = false;
        }

        void BuildTargetDustParticles(Transform parent)
        {
            var go = new GameObject("Polvo_Descarga");
            targetDustTransform = go.transform;
            targetDustTransform.SetParent(parent, false);

            targetDustParticles = go.AddComponent<ParticleSystem>();
            targetDustParticles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            ParticleSystem.MainModule main = targetDustParticles.main;
            main.playOnAwake = false;
            main.loop = true;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.9f, 1.6f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.4f, 1.2f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.6f * vehicleScale, 1.4f * vehicleScale);
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(0.86f, 0.76f, 0.48f, 0.28f),
                new Color(0.78f, 0.68f, 0.44f, 0.16f));
            main.gravityModifier = -0.06f;
            main.maxParticles = 120;

            ParticleSystem.EmissionModule emission = targetDustParticles.emission;
            emission.enabled = true;
            emission.rateOverTime = 0f;

            ParticleSystem.ShapeModule shape = targetDustParticles.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Hemisphere;
            shape.radius = 0.45f * vehicleScale;

            ParticleSystem.SizeOverLifetimeModule sizeOverLife = targetDustParticles.sizeOverLifetime;
            sizeOverLife.enabled = true;
            sizeOverLife.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0.6f, 1f, 1.9f));

            ParticleSystem.ColorOverLifetimeModule colorOverLife = targetDustParticles.colorOverLifetime;
            colorOverLife.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.85f, 0.25f), new GradientAlphaKey(0f, 1f) });
            colorOverLife.color = grad;

            var psRenderer = go.GetComponent<ParticleSystemRenderer>();
            dustParticleMaterial = GrainStreamMesh.CreateParticleMaterial(new Color(0.85f, 0.76f, 0.52f, 0.45f));
            psRenderer.sharedMaterial = dustParticleMaterial;
            psRenderer.renderMode = ParticleSystemRenderMode.Billboard;
            psRenderer.shadowCastingMode = ShadowCastingMode.Off;
            psRenderer.receiveShadows = false;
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
            if (pivot == null || Spout == null)
                return;


            float unfoldDuration = Mathf.Max(0.05f, unfoldSeconds);

            // Con un cambio de lado pendiente se pliega primero, aunque siga la descarga.
            if (unloading && pendingSide == 0f)
            {
                linearUnfoldT = Mathf.MoveTowards(linearUnfoldT, 1f, dt / unfoldDuration);
                if (linearUnfoldT >= 0.999f)
                    linearFlowT = Mathf.MoveTowards(linearFlowT, 1f, dt / FlowRampSeconds);
            }
            else
            {
                // Al plegar, primero corta suavemente el flujo (1 -> 0) y luego recoge el tubo.
                linearFlowT = Mathf.MoveTowards(linearFlowT, 0f, dt / FlowRampSeconds);
                if (linearFlowT <= 0.15f)
                    linearUnfoldT = Mathf.MoveTowards(linearUnfoldT, 0f, dt / unfoldDuration);
            }

            // Fórmula explícita de curva paramétrica cúbica de Hermite: h(t) = 3t² − 2t³.
            Unfold01 = HermiteCubic(linearUnfoldT);
            Flow01 = HermiteCubic(linearFlowT);
            if (pendingSide != 0f && Unfold01 < 0.05f) { FlipTo(pendingSide); pendingSide = 0f; }

            ApplyPivotPose(Unfold01);
            ApplyFlowEffects(Flow01, ResolveTargetWorld());
        }

        void FlipTo(float side)
        {
            var scale = rigRoot.localScale;
            rigRoot.localScale = new Vector3(side, scale.y, scale.z);
        }

        /// <summary>
        /// Curva paramétrica cúbica de Hermite: <c>h(t) = 3t² − 2t³</c> para <c>t ∈ [0, 1]</c>.
        /// </summary>
        public static float HermiteCubic(float t)
        {
            float c = Mathf.Clamp01(t);
            return 3f * c * c - 2f * c * c * c;
        }

        /// <summary>
        /// Yaw del tubo desplegado: apunta al carro, acotado a [60°, 165°] (de casi al frente a casi atrás); sin carro,
        /// 90° perpendicular. Se mide en el espacio del armado, que ya incluye el reflejo de lado.
        /// </summary>
        float UnfoldedYaw()
        {
            if (!hasExplicitTarget || rigRoot == null) return UnfoldedYawDeg;
            Vector3 d = rigRoot.InverseTransformPoint(explicitTargetWorld) - pivot.localPosition;
            if (new Vector2(d.x, d.z).sqrMagnitude < 1e-4f) return UnfoldedYawDeg;
            // atan2 da (−180°, 180°]: atrás hacia el otro costado sale cerca de −180°; se pasa a (180°, 270°) para
            // que el tope sea el de atrás (165°) y no el del frente (60°).
            float yaw = Mathf.Atan2(-d.x, d.z) * Mathf.Rad2Deg;
            if (yaw < -90f) yaw += 360f;
            return Mathf.Clamp(yaw, MinAimYawDeg, MaxAimYawDeg);
        }

        void ApplyPivotPose(float unfold01)
        {
            // Plegado: yaw = 175° hacia atrás por el costado izquierdo; desplegado: hacia el carro (90° si no hay carro)
            // y +8° de elevación.
            float yawDeg = Mathf.Lerp(FoldedYawDeg, UnfoldedYaw(), unfold01);
            float pitchDeg = Mathf.Lerp(FoldedPitchDeg, UnfoldedPitchDeg, unfold01);
            pivot.localRotation = Quaternion.Euler(-pitchDeg, -yawDeg, 0f);
        }

        Vector3 ResolveTargetWorld()
        {
            if (hasExplicitTarget)
                return explicitTargetWorld;

            Vector3 spoutPos = Spout.position;
            Vector3 leftWorld = -transform.right;
            Vector3 fallback = spoutPos + leftWorld * DefaultTargetLeftOffset;
            fallback.y = transform.position.y;
            return fallback;
        }

        void ApplyFlowEffects(float flow01, Vector3 targetWorld)
        {
            if (grainStream != null)
            {
                if (flow01 > 0.001f || unloading)
                    grainStream.UpdateEndpoints(Spout.position, targetWorld);
                grainStream.SetFlow(flow01);
            }

            if (spoutParticles != null)
            {
                ParticleSystem.EmissionModule em = spoutParticles.emission;
                em.rateOverTime = GrainEmissionRate * flow01;
                if (flow01 > 0.01f && !spoutParticles.isPlaying)
                    spoutParticles.Play();
                else if (flow01 <= 0.01f && spoutParticles.isPlaying)
                    spoutParticles.Stop(false, ParticleSystemStopBehavior.StopEmitting);
            }

            if (targetDustParticles != null && targetDustTransform != null)
            {
                targetDustTransform.position = targetWorld;
                ParticleSystem.EmissionModule em = targetDustParticles.emission;
                em.rateOverTime = DustEmissionRate * flow01;
                if (flow01 > 0.01f && !targetDustParticles.isPlaying)
                    targetDustParticles.Play();
                else if (flow01 <= 0.01f && targetDustParticles.isPlaying)
                    targetDustParticles.Stop(false, ParticleSystemStopBehavior.StopEmitting);
            }
        }

        void CleanupOwnedResources()
        {
            DestroyObject(ref augerMesh);
            DestroyObject(ref ownedMetalMaterial);
            DestroyObject(ref grainParticleMaterial);
            DestroyObject(ref dustParticleMaterial);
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
