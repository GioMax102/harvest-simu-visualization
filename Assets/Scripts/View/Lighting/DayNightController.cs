using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;

namespace HarvestSim.Visualization
{
    /// <summary>
    /// Controla la transición entre día y noche (tecla N) y un ciclo solar continuo opcional.
    /// Ajusta la luz direccional (sol/luna), luz ambiental, niebla, skybox procedural y NightLights.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class DayNightController : MonoBehaviour
    {
        static readonly int BlendPropId = Shader.PropertyToID("_Blend");
        static readonly int MoonDirPropId = Shader.PropertyToID("_MoonDir");

        [Header("Referencias de escena (opcionales)")]
        public Light sun;
        public Material daySkybox;
        public Material nightSkybox;

        [Header("Transición día/noche")]
        [Min(0.05f)]
        public float transitionSeconds = 2.5f;
        public bool startAtNight;

        [Header("Ciclo continuo (opcional)")]
        [Tooltip("Activa la rotación continua del sol a lo largo del día.")]
        public bool cycle;
        [Min(10f)]
        public float dayLengthSeconds = 120f;

        [Header("Parámetros nocturnos")]
        public Color moonColor = new Color(0.56f, 0.72f, 0.96f, 1f);
        [Range(0.05f, 0.5f)]
        public float moonIntensity = 0.18f;
        public Vector3 moonEulerAngles = new Vector3(36f, -38f, 0f);
        public Color nightAmbientSky = new Color(0.055f, 0.085f, 0.165f, 1f);
        public Color nightAmbientEquator = new Color(0.040f, 0.060f, 0.115f, 1f);
        public Color nightAmbientGround = new Color(0.020f, 0.025f, 0.040f, 1f);
        public float nightAmbientIntensity = 0.30f;
        public Color nightFogColor = new Color(0.032f, 0.048f, 0.088f, 1f);
        public float nightFogDensity = 0.0055f;

        // Estado capturado del día al iniciar la escena.
        Color daySunColor = new Color(1f, 0.96f, 0.88f, 1f);
        float daySunIntensity = 1.4f;
        float daySunShadowStrength = 0.85f;
        Quaternion daySunRotation = Quaternion.Euler(46f, -32f, 0f);
        LightShadows daySunShadows = LightShadows.Soft;

        AmbientMode dayAmbientMode = AmbientMode.Skybox;
        Color dayAmbientSky = new Color(0.45f, 0.56f, 0.72f, 1f);
        Color dayAmbientEquator = new Color(0.35f, 0.38f, 0.36f, 1f);
        Color dayAmbientGround = new Color(0.18f, 0.16f, 0.13f, 1f);
        float dayAmbientIntensity = 1f;
        bool dayFogEnabled;
        Color dayFogColor = new Color(0.68f, 0.76f, 0.85f, 1f);
        float dayFogDensity = 0.002f;

        Material ownedNightSkybox;
        float night01;
        float targetNight01;
        float cycleTime01 = 0.25f; // 0.25 = mañana/mediodía al activar ciclo.
        float nextGiUpdateTime;
        bool lastNotifiedNight;
        bool initialized;

        /// <summary>Indica si el estado objetivo actual corresponde a noche.</summary>
        public bool IsNight => cycle ? night01 >= 0.5f : targetNight01 >= 0.5f;

        /// <summary>Factor continuo de transición (0 = día pleno, 1 = noche plena).</summary>
        public float Night01 => night01;

        /// <summary>Se dispara cuando cambia el estado día/noche (true = noche, false = día).</summary>
        public event Action<bool> Changed;

        void Awake()
        {
            InitializeIfNeeded();
        }

        void Start()
        {
            SetNight(startAtNight, instant: true);
        }

        void OnDestroy()
        {
            if (ownedNightSkybox != null)
            {
                if (RenderSettings.skybox == ownedNightSkybox)
                    RenderSettings.skybox = daySkybox;

                if (Application.isPlaying)
                    Destroy(ownedNightSkybox);
                else
                    DestroyImmediate(ownedNightSkybox);
                ownedNightSkybox = null;
            }
        }

        void Update()
        {
            // Atajo de teclado N (nuevo Input System), ignorado mientras el usuario escribe en el HUD.
            var keyboard = Keyboard.current;
            if (keyboard != null && !UiFocus.Typing && keyboard.nKey.wasPressedThisFrame)
                Toggle();

            if (cycle)
            {
                UpdateContinuousCycle(Time.deltaTime);
                return;
            }

            if (Mathf.Approximately(night01, targetNight01))
                return;

            float step = transitionSeconds > 0.01f ? Time.deltaTime / transitionSeconds : 1f;
            night01 = Mathf.MoveTowards(night01, targetNight01, step);
            ApplyLighting(night01, allowThrottledGi: true, forceGi: Mathf.Approximately(night01, targetNight01));
        }

        /// <summary>Activa o desactiva el modo noche con transición suave o inmediata.</summary>
        public void SetNight(bool night, bool instant = false)
        {
            InitializeIfNeeded();
            cycle = false;
            targetNight01 = night ? 1f : 0f;

            if (instant)
            {
                night01 = targetNight01;
                ApplyLighting(night01, allowThrottledGi: false, forceGi: true);
            }

            if (lastNotifiedNight != night)
            {
                lastNotifiedNight = night;
                Changed?.Invoke(night);
            }
        }

        /// <summary>Alterna entre modo día y modo noche.</summary>
        public void Toggle()
        {
            SetNight(!IsNight, instant: false);
        }

        void InitializeIfNeeded()
        {
            if (initialized) return;
            initialized = true;

            if (sun == null)
                sun = FindDirectionalLight();

            if (sun != null)
            {
                daySunColor = sun.color;
                daySunIntensity = sun.intensity;
                daySunShadowStrength = sun.shadowStrength;
                daySunRotation = sun.transform.rotation;
                daySunShadows = sun.shadows;
            }

            if (daySkybox == null)
                daySkybox = RenderSettings.skybox;

            if (nightSkybox == null)
            {
                Shader skyShader = Shader.Find("Harvest/NightSky");
                if (skyShader != null)
                {
                    ownedNightSkybox = new Material(skyShader) { name = "NightSky_Runtime" };
                    nightSkybox = ownedNightSkybox;
                }
            }

            dayAmbientMode = RenderSettings.ambientMode;
            dayAmbientSky = RenderSettings.ambientSkyColor;
            dayAmbientEquator = RenderSettings.ambientEquatorColor;
            dayAmbientGround = RenderSettings.ambientGroundColor;
            dayAmbientIntensity = RenderSettings.ambientIntensity;
            dayFogEnabled = RenderSettings.fog;
            dayFogColor = RenderSettings.fogColor;
            dayFogDensity = RenderSettings.fogDensity;

            lastNotifiedNight = startAtNight;
        }

        void UpdateContinuousCycle(float dt)
        {
            cycleTime01 = (cycleTime01 + dt / Mathf.Max(dayLengthSeconds, 10f)) % 1f;
            // Elevación solar: 0 = amanecer, 0.25 = cenit, 0.5 = atardecer, 0.75 = medianoche.
            float sunAngleDeg = cycleTime01 * 360f;
            float sinElev = Mathf.Sin(cycleTime01 * Mathf.PI * 2f);

            // Transición suave alrededor del horizonte (-0.18 .. +0.18).
            night01 = Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(-0.18f, 0.18f, sinElev));
            targetNight01 = night01 >= 0.5f ? 1f : 0f;

            ApplyLighting(night01, allowThrottledGi: true, forceGi: false, overrideSunRotation: Quaternion.Euler(sunAngleDeg, -32f, 0f));

            bool nowNight = night01 >= 0.5f;
            if (nowNight != lastNotifiedNight)
            {
                lastNotifiedNight = nowNight;
                Changed?.Invoke(nowNight);
            }
        }

        void ApplyLighting(float t, bool allowThrottledGi, bool forceGi, Quaternion? overrideSunRotation = null)
        {
            t = Mathf.Clamp01(t);
            float smoothT = Mathf.SmoothStep(0f, 1f, t);

            // 1. Sol -> Luna (color frío, intensidad baja 0.12-0.25, sombras suaves).
            if (sun != null)
            {
                Quaternion moonRot = Quaternion.Euler(moonEulerAngles);
                Quaternion targetRot = overrideSunRotation ?? Quaternion.Slerp(daySunRotation, moonRot, smoothT);
                sun.transform.rotation = targetRot;

                // Tinte cálido breve en el atardecer (t cerca de 0.5).
                float dusk = Mathf.Sin(smoothT * Mathf.PI);
                Color warmDusk = new Color(1.0f, 0.58f, 0.34f, 1f);
                Color baseLightCol = Color.Lerp(daySunColor, moonColor, smoothT);
                sun.color = Color.Lerp(baseLightCol, warmDusk, dusk * 0.45f);

                sun.intensity = Mathf.Lerp(daySunIntensity, moonIntensity, smoothT);
                sun.shadows = smoothT > 0.1f ? LightShadows.Soft : daySunShadows;
                sun.shadowStrength = Mathf.Lerp(daySunShadowStrength, 0.55f, smoothT);
            }

            // 2. Iluminación ambiental (Trilight de noche para mantener volumen legible en sombras).
            if (smoothT > 0.01f)
            {
                RenderSettings.ambientMode = AmbientMode.Trilight;
                RenderSettings.ambientSkyColor = Color.Lerp(dayAmbientSky, nightAmbientSky, smoothT);
                RenderSettings.ambientEquatorColor = Color.Lerp(dayAmbientEquator, nightAmbientEquator, smoothT);
                RenderSettings.ambientGroundColor = Color.Lerp(dayAmbientGround, nightAmbientGround, smoothT);
            }
            else
            {
                RenderSettings.ambientMode = dayAmbientMode;
                RenderSettings.ambientSkyColor = dayAmbientSky;
                RenderSettings.ambientEquatorColor = dayAmbientEquator;
                RenderSettings.ambientGroundColor = dayAmbientGround;
            }
            RenderSettings.ambientIntensity = Mathf.Lerp(dayAmbientIntensity, nightAmbientIntensity, smoothT);

            // 3. Niebla atmosférica.
            RenderSettings.fog = dayFogEnabled || smoothT > 0.05f;
            RenderSettings.fogColor = Color.Lerp(dayFogColor, nightFogColor, smoothT);
            RenderSettings.fogDensity = Mathf.Lerp(dayFogEnabled ? dayFogDensity : 0.0005f, nightFogDensity, smoothT);

            // 4. Skybox: cambio en el punto medio (t >= 0.5) + mezcla crepuscular _Blend en NightSky.
            if (nightSkybox != null)
            {
                float duskBlend = 1f - Mathf.Clamp01((smoothT - 0.5f) * 2f);
                nightSkybox.SetFloat(BlendPropId, duskBlend);

                Vector3 moonDir = sun != null ? -sun.transform.forward : new Vector3(-0.42f, 0.56f, 0.71f).normalized;
                if (moonDir.y < 0.15f)
                    moonDir = new Vector3(moonDir.x, 0.48f, moonDir.z).normalized;
                nightSkybox.SetVector(MoonDirPropId, new Vector4(moonDir.x, moonDir.y, moonDir.z, 0f));

                Material desiredSky = smoothT >= 0.5f ? nightSkybox : daySkybox;
                if (desiredSky != null && RenderSettings.skybox != desiredSky)
                {
                    RenderSettings.skybox = desiredSky;
                    forceGi = true;
                }
            }

            // 5. Actualización de GI limitada a un máximo de 4 veces por segundo durante la transición.
            if (forceGi || (allowThrottledGi && Time.unscaledTime >= nextGiUpdateTime))
            {
                nextGiUpdateTime = Time.unscaledTime + 0.25f;
                DynamicGI.UpdateEnvironment();
            }

            // 6. Luces nocturnas (faros de vehículos, postes, luminarias de bodega).
            NightLight.ApplyAll(smoothT);
        }

        static Light FindDirectionalLight()
        {
            Light[] lights = FindObjectsByType<Light>(FindObjectsSortMode.None);
            foreach (Light candidate in lights)
            {
                if (candidate != null && candidate.type == LightType.Directional)
                    return candidate;
            }
            return null;
        }
    }
}
