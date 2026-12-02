using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace HarvestSim.Visualization
{
    /// <summary>
    /// Da vida a los vehículos al moverse y cosechar:
    /// gira las ruedas existentes dentro del hijo "Body" (si las hay), anima un molinete frontal
    /// en cosechadoras, emite polvo trasero proporcional a la velocidad (más polvo y paja al cosechar)
    /// y humo gris tenue en el tubo de escape.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class VehicleFx : MonoBehaviour
    {
        const string RigName = "Fx_Vehiculo";
        const float TeleportThresholdMeters = 25f;
        const float MovingThresholdMps = 0.08f;

        static readonly string[] WheelKeywords = { "wheel", "rueda", "tire", "llanta" };

        struct WheelEntry
        {
            public Transform Transform;
            public float Radius;
        }

        readonly List<WheelEntry> wheels = new List<WheelEntry>();

        Transform rigRoot;
        Transform reelPivot;
        ParticleSystem dustParticles;
        ParticleSystem chaffParticles;
        ParticleSystem exhaustParticles;

        Mesh reelMesh;
        Material reelMaterial;
        Material dustMaterial;
        Material chaffMaterial;
        Material exhaustMaterial;

        bool isHarvester;
        bool harvesting;
        bool hasLastPosition;
        Vector3 lastWorldPosition;
        float smoothedSpeed;
        float vehicleScale = 1f;

        /// <summary>Velocidad instantánea suavizada del vehículo en metros por segundo (solo lectura).</summary>
        public float SpeedMetersPerSecond => smoothedSpeed;

        /// <summary>Indica si el vehículo está en estado de cosecha activa.</summary>
        public bool IsHarvesting => harvesting;

        /// <summary>Cantidad de ruedas detectadas automáticamente dentro de "Body".</summary>
        public int WheelCount => wheels.Count;

        /// <summary>
        /// Adjunta (o reconstruye) los efectos de movimiento y cosecha en la raíz de un vehículo.
        /// </summary>
        public static VehicleFx Attach(Transform vehicle, Bounds bodyLocalBounds, bool isHarvester)
        {
            if (vehicle == null)
                return null;

            if (!vehicle.TryGetComponent(out VehicleFx fx))
                fx = vehicle.gameObject.AddComponent<VehicleFx>();

            fx.Build(bodyLocalBounds, isHarvester);
            return fx;
        }

        /// <summary>Activa o desactiva el modo cosecha (molinete, mayor polvo y paja en cosechadoras).</summary>
        public void SetHarvesting(bool isHarvestingNow)
        {
            harvesting = isHarvestingNow;
        }

        void Build(Bounds bodyLocalBounds, bool harvester)
        {
            CleanupOwnedResources();
            isHarvester = harvester;
            harvesting = false;
            wheels.Clear();
            reelPivot = null;
            dustParticles = null;
            chaffParticles = null;
            exhaustParticles = null;

            Transform existing = transform.Find(RigName);
            if (existing != null)
            {
                if (Application.isPlaying) Destroy(existing.gameObject);
                else DestroyImmediate(existing.gameObject);
            }

            if (bodyLocalBounds.size.sqrMagnitude < 0.01f)
            {
                Vector3 fallbackSize = harvester ? new Vector3(4.2f, 3.8f, 9.0f) : new Vector3(2.8f, 2.9f, 7.5f);
                bodyLocalBounds = new Bounds(new Vector3(0f, fallbackSize.y * 0.5f, 0f), fallbackSize);
            }

            Vector3 min = bodyLocalBounds.min;
            Vector3 max = bodyLocalBounds.max;
            Vector3 size = bodyLocalBounds.size;
            Vector3 center = bodyLocalBounds.center;
            vehicleScale = Mathf.Clamp(size.z / 8f, 0.5f, 2.0f);

            var rootGo = new GameObject(RigName);
            rigRoot = rootGo.transform;
            rigRoot.SetParent(transform, false);

            // 1. Detección de ruedas existentes dentro del hijo "Body" (sin inventar ruedas si no hay).
            DiscoverWheels();

            // 2. Molinete frontal (solo cosechadoras).
            if (isHarvester)
                BuildReel(min, max, size, center);

            // 3. Polvo detrás del vehículo (+ paja adicional para cosechadoras).
            BuildDustSystem(min, size, center);
            if (isHarvester)
                BuildChaffSystem(min, max, size, center);

            // 4. Humo de escape tenue (85% de altura, 30% hacia atrás del centro).
            BuildExhaustSystem(min, max, size, center);

            lastWorldPosition = transform.position;
            hasLastPosition = true;
            smoothedSpeed = 0f;
        }

        void DiscoverWheels()
        {
            Transform body = transform.Find("Body");
            if (body == null)
                return;

            var matchedSet = new HashSet<Transform>();
            Transform[] descendants = body.GetComponentsInChildren<Transform>(true);

            for (int i = 0; i < descendants.Length; i++)
            {
                Transform candidate = descendants[i];
                if (candidate == body)
                    continue;

                if (!MatchesWheelName(candidate.name))
                    continue;

                // Evita rotar dos veces un hijo de una rueda ya registrada.
                if (HasMatchedAncestor(candidate, body, matchedSet))
                    continue;

                matchedSet.Add(candidate);
                wheels.Add(new WheelEntry
                {
                    Transform = candidate,
                    Radius = EstimateWheelRadius(candidate)
                });
            }
        }

        static bool MatchesWheelName(string name)
        {
            if (string.IsNullOrEmpty(name))
                return false;

            for (int i = 0; i < WheelKeywords.Length; i++)
            {
                if (name.IndexOf(WheelKeywords[i], StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }
            return false;
        }

        static bool HasMatchedAncestor(Transform candidate, Transform stopAt, HashSet<Transform> matched)
        {
            Transform p = candidate.parent;
            while (p != null && p != stopAt)
            {
                if (matched.Contains(p))
                    return true;
                p = p.parent;
            }
            return false;
        }

        static float EstimateWheelRadius(Transform wheelTransform)
        {
            Renderer[] renderers = wheelTransform.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0)
                return 0.6f;

            Bounds b = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++)
                b.Encapsulate(renderers[i].bounds);

            float radius = Mathf.Max(b.extents.y, b.extents.z);
            return Mathf.Clamp(radius, 0.25f, 1.6f);
        }

        void BuildReel(Vector3 min, Vector3 max, Vector3 size, Vector3 center)
        {
            float reelWidth = Mathf.Max(1.8f, size.x * 0.92f);
            float reelRadius = Mathf.Clamp(size.y * 0.13f, 0.22f, 0.58f);
            float shaftRadius = reelRadius * 0.18f;

            // Frente (+Z local), a ~12% de la altura (con margen mínimo sobre el suelo).
            float reelY = Mathf.Max(Mathf.Lerp(min.y, max.y, 0.12f), min.y + reelRadius + 0.08f);
            float reelZ = max.z + reelRadius * 0.65f;

            var pivotGo = new GameObject("Molinete_Pivote");
            reelPivot = pivotGo.transform;
            reelPivot.SetParent(rigRoot, false);
            reelPivot.localPosition = new Vector3(center.x, reelY, reelZ);

            var mb = new MeshBuilder();

            // Eje cilíndrico horizontal a lo largo del eje X (AddCylinder construye en +Y; rotamos -90° en Z).
            mb.Transform = Matrix4x4.TRS(
                new Vector3(-reelWidth * 0.5f, 0f, 0f),
                Quaternion.Euler(0f, 0f, -90f),
                Vector3.one);
            mb.AddCylinder(Vector3.zero, shaftRadius, reelWidth, 12, capTop: true, capBottom: true);

            // 5 aspas (cajas delgadas) distribuidas uniformemente alrededor del eje X + brazos radiales.
            const int batCount = 5;
            float batThickness = Mathf.Max(0.035f, reelRadius * 0.11f);
            float batDepth = Mathf.Max(0.06f, reelRadius * 0.24f);
            float spokeWidth = batThickness * 0.9f;
            float spokeXOffset = reelWidth * 0.42f;

            for (int i = 0; i < batCount; i++)
            {
                float angleDeg = i * (360f / batCount);
                Quaternion rotX = Quaternion.Euler(angleDeg, 0f, 0f);

                // Aspa longitudinal paralela al eje X.
                mb.Transform = Matrix4x4.TRS(Vector3.zero, rotX, Vector3.one);
                mb.AddBox(new Vector3(0f, reelRadius, 0f), new Vector3(reelWidth, batDepth, batThickness));

                // Brazos radiales izquierdo y derecho que sujetan el aspa al cilindro central.
                mb.AddBox(new Vector3(-spokeXOffset, reelRadius * 0.5f, 0f), new Vector3(spokeWidth, reelRadius, spokeWidth));
                mb.AddBox(new Vector3(spokeXOffset, reelRadius * 0.5f, 0f), new Vector3(spokeWidth, reelRadius, spokeWidth));
            }

            mb.Transform = Matrix4x4.identity;
            reelMesh = mb.ToMesh("Malla_Molinete");

            var meshGo = new GameObject("Molinete_Malla");
            meshGo.transform.SetParent(reelPivot, false);
            var mf = meshGo.AddComponent<MeshFilter>();
            mf.sharedMesh = reelMesh;
            var mr = meshGo.AddComponent<MeshRenderer>();

            Shader lit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            reelMaterial = new Material(lit) { name = "Mat_Molinete" };
            var reelColor = new Color(0.84f, 0.54f, 0.12f, 1f);
            if (reelMaterial.HasProperty("_BaseColor")) reelMaterial.SetColor("_BaseColor", reelColor);
            if (reelMaterial.HasProperty("_Color")) reelMaterial.SetColor("_Color", reelColor);
            if (reelMaterial.HasProperty("_Metallic")) reelMaterial.SetFloat("_Metallic", 0.45f);
            if (reelMaterial.HasProperty("_Smoothness")) reelMaterial.SetFloat("_Smoothness", 0.35f);

            mr.sharedMaterial = reelMaterial;
            mr.shadowCastingMode = ShadowCastingMode.On;
            mr.receiveShadows = true;
        }

        void BuildDustSystem(Vector3 min, Vector3 size, Vector3 center)
        {
            var go = new GameObject("Polvo_Trasero");
            go.transform.SetParent(rigRoot, false);
            go.transform.localPosition = new Vector3(center.x, min.y + 0.35f, min.z - 0.35f);

            dustParticles = go.AddComponent<ParticleSystem>();
            dustParticles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            ParticleSystem.MainModule main = dustParticles.main;
            main.playOnAwake = false;
            main.loop = true;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(2.2f, 2.8f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.4f, 1.3f);
            main.startSize = new ParticleSystem.MinMaxCurve(1.5f, 3.0f);
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(0.64f, 0.53f, 0.38f, 0.24f),
                new Color(0.55f, 0.45f, 0.32f, 0.15f));
            main.gravityModifier = -0.04f;
            main.maxParticles = 240;

            ParticleSystem.EmissionModule emission = dustParticles.emission;
            emission.enabled = true;
            emission.rateOverTime = 0f;

            ParticleSystem.ShapeModule shape = dustParticles.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(size.x * 0.85f, 0.3f, 0.4f);

            ParticleSystem.SizeOverLifetimeModule sizeOverLife = dustParticles.sizeOverLifetime;
            sizeOverLife.enabled = true;
            sizeOverLife.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0.55f, 1f, 1.65f));

            ParticleSystem.ColorOverLifetimeModule colorOverLife = dustParticles.colorOverLifetime;
            colorOverLife.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.9f, 0.18f), new GradientAlphaKey(0f, 1f) });
            colorOverLife.color = grad;

            var psRenderer = go.GetComponent<ParticleSystemRenderer>();
            dustMaterial = GrainStreamMesh.CreateParticleMaterial(new Color(0.66f, 0.56f, 0.40f, 0.65f));
            psRenderer.sharedMaterial = dustMaterial;
            psRenderer.renderMode = ParticleSystemRenderMode.Billboard;
            psRenderer.shadowCastingMode = ShadowCastingMode.Off;
            psRenderer.receiveShadows = false;
        }

        void BuildChaffSystem(Vector3 min, Vector3 max, Vector3 size, Vector3 center)
        {
            var go = new GameObject("Paja_Cosecha");
            go.transform.SetParent(rigRoot, false);
            go.transform.localPosition = new Vector3(center.x, Mathf.Lerp(min.y, max.y, 0.32f), min.z - 0.25f);
            go.transform.localRotation = Quaternion.Euler(15f, 180f, 0f);

            chaffParticles = go.AddComponent<ParticleSystem>();
            chaffParticles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            ParticleSystem.MainModule main = chaffParticles.main;
            main.playOnAwake = false;
            main.loop = true;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(1.1f, 2.0f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(2.0f, 4.2f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.14f * vehicleScale, 0.34f * vehicleScale);
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(0.86f, 0.74f, 0.36f, 0.78f),
                new Color(0.76f, 0.64f, 0.30f, 0.62f));
            main.gravityModifier = 0.42f;
            main.maxParticles = 260;

            ParticleSystem.EmissionModule emission = chaffParticles.emission;
            emission.enabled = true;
            emission.rateOverTime = 0f;

            ParticleSystem.ShapeModule shape = chaffParticles.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 32f;
            shape.radius = size.x * 0.28f;

            ParticleSystem.ColorOverLifetimeModule colorOverLife = chaffParticles.colorOverLifetime;
            colorOverLife.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0.95f, 0f), new GradientAlphaKey(0.8f, 0.65f), new GradientAlphaKey(0f, 1f) });
            colorOverLife.color = grad;

            var psRenderer = go.GetComponent<ParticleSystemRenderer>();
            chaffMaterial = GrainStreamMesh.CreateParticleMaterial(new Color(0.88f, 0.75f, 0.36f, 0.85f));
            psRenderer.sharedMaterial = chaffMaterial;
            psRenderer.renderMode = ParticleSystemRenderMode.Billboard;
            psRenderer.shadowCastingMode = ShadowCastingMode.Off;
            psRenderer.receiveShadows = false;
        }

        void BuildExhaustSystem(Vector3 min, Vector3 max, Vector3 size, Vector3 center)
        {
            // Tubo de escape: 85% de la altura, 30% hacia atrás del centro.
            float exhaustX = min.x + size.x * 0.22f;
            float exhaustY = Mathf.Lerp(min.y, max.y, 0.85f);
            float exhaustZ = Mathf.Lerp(center.z, min.z, 0.30f);

            var go = new GameObject("Humo_Escape");
            go.transform.SetParent(rigRoot, false);
            go.transform.localPosition = new Vector3(exhaustX, exhaustY, exhaustZ);
            go.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);

            exhaustParticles = go.AddComponent<ParticleSystem>();
            exhaustParticles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            ParticleSystem.MainModule main = exhaustParticles.main;
            main.playOnAwake = false;
            main.loop = true;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(1.4f, 2.2f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.8f, 1.5f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.32f * vehicleScale, 0.68f * vehicleScale);
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(0.35f, 0.36f, 0.38f, 0.18f),
                new Color(0.45f, 0.46f, 0.48f, 0.10f));
            main.gravityModifier = -0.08f;
            main.maxParticles = 80;

            ParticleSystem.EmissionModule emission = exhaustParticles.emission;
            emission.enabled = true;
            emission.rateOverTime = 5f;

            ParticleSystem.ShapeModule shape = exhaustParticles.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 14f;
            shape.radius = 0.08f * vehicleScale;

            ParticleSystem.SizeOverLifetimeModule sizeOverLife = exhaustParticles.sizeOverLifetime;
            sizeOverLife.enabled = true;
            sizeOverLife.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0.5f, 1f, 2.2f));

            ParticleSystem.ColorOverLifetimeModule colorOverLife = exhaustParticles.colorOverLifetime;
            colorOverLife.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.75f, 0.2f), new GradientAlphaKey(0f, 1f) });
            colorOverLife.color = grad;

            var psRenderer = go.GetComponent<ParticleSystemRenderer>();
            exhaustMaterial = GrainStreamMesh.CreateParticleMaterial(new Color(0.42f, 0.43f, 0.45f, 0.55f));
            psRenderer.sharedMaterial = exhaustMaterial;
            psRenderer.renderMode = ParticleSystemRenderMode.Billboard;
            psRenderer.shadowCastingMode = ShadowCastingMode.Off;
            psRenderer.receiveShadows = false;

            exhaustParticles.Play();
        }

        void Update()
        {
            float dt = Time.deltaTime;
            Vector3 currentPos = transform.position;

            if (!hasLastPosition)
            {
                lastWorldPosition = currentPos;
                hasLastPosition = true;
                return;
            }

            Vector3 delta = currentPos - lastWorldPosition;
            lastWorldPosition = currentPos;

            float dist = delta.magnitude;
            float signedDist = Vector3.Dot(delta, transform.forward);

            if (dt <= 1e-6f || dist > TeleportThresholdMeters)
            {
                smoothedSpeed = 0f;
                UpdateParticles(0f);
                return;
            }

            float rawSpeed = dist / dt;
            float smoothFactor = 1f - Mathf.Exp(-10f * dt);
            smoothedSpeed = Mathf.Lerp(smoothedSpeed, rawSpeed, smoothFactor);

            // 1. Giro de ruedas alrededor de su eje X local.
            if (wheels.Count > 0 && Mathf.Abs(signedDist) > 1e-5f)
            {
                for (int i = 0; i < wheels.Count; i++)
                {
                    WheelEntry wheel = wheels[i];
                    if (wheel.Transform == null) continue;
                    float angleDeg = (signedDist / wheel.Radius) * Mathf.Rad2Deg;
                    wheel.Transform.Rotate(angleDeg, 0f, 0f, Space.Self);
                }
            }

            // 2. Giro del molinete en cosechadoras cuando avanza y está cosechando.
            if (isHarvester && reelPivot != null && harvesting && smoothedSpeed > MovingThresholdMps)
            {
                float reelDegPerSec = 140f + smoothedSpeed * 28f;
                reelPivot.Rotate(reelDegPerSec * dt, 0f, 0f, Space.Self);
            }

            // 3. Polvo, paja y escape.
            UpdateParticles(smoothedSpeed);
        }

        void UpdateParticles(float speedMps)
        {
            bool moving = speedMps > MovingThresholdMps;

            if (dustParticles != null)
            {
                float harvestBoost = (isHarvester && harvesting) ? 2.4f : 1.0f;
                float dustRate = moving ? Mathf.Clamp(speedMps * 2.2f * harvestBoost, 2f, 42f) : 0f;
                ParticleSystem.EmissionModule em = dustParticles.emission;
                em.rateOverTime = dustRate;

                if (dustRate > 0.1f && !dustParticles.isPlaying)
                    dustParticles.Play();
                else if (dustRate <= 0.1f && dustParticles.isPlaying)
                    dustParticles.Stop(false, ParticleSystemStopBehavior.StopEmitting);
            }

            if (chaffParticles != null)
            {
                float chaffRate = (isHarvester && harvesting && moving)
                    ? Mathf.Clamp(18f + speedMps * 6f, 18f, 65f)
                    : 0f;
                ParticleSystem.EmissionModule em = chaffParticles.emission;
                em.rateOverTime = chaffRate;

                if (chaffRate > 0.1f && !chaffParticles.isPlaying)
                    chaffParticles.Play();
                else if (chaffRate <= 0.1f && chaffParticles.isPlaying)
                    chaffParticles.Stop(false, ParticleSystemStopBehavior.StopEmitting);
            }

            if (exhaustParticles != null)
            {
                float exhaustRate = 4f + Mathf.Clamp(speedMps * 0.9f, 0f, 10f) + (harvesting ? 4f : 0f);
                ParticleSystem.EmissionModule em = exhaustParticles.emission;
                em.rateOverTime = exhaustRate;
                if (!exhaustParticles.isPlaying)
                    exhaustParticles.Play();
            }
        }

        void CleanupOwnedResources()
        {
            DestroyObject(ref reelMesh);
            DestroyObject(ref reelMaterial);
            DestroyObject(ref dustMaterial);
            DestroyObject(ref chaffMaterial);
            DestroyObject(ref exhaustMaterial);
        }

        static void DestroyObject<T>(ref T obj) where T : UnityEngine.Object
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
