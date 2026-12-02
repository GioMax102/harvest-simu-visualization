using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

namespace HarvestSim.Visualization
{
    /// <summary>Ayuda para daltonismo: tipo de visión del color que se corrige.</summary>
    public enum ColorVision { Normal, Protanopia, Deuteranopia, Tritanopia }

    /// <summary>
    /// Ajustes de accesibilidad de la vista. Brillo, contraste y saturación son <b>ajustes</b> que se suman a los de la
    /// escena (HarvestVolume ya trae contraste 12, saturación −4 y exposición 0.15); invertir y daltonismo van en un
    /// pase de pantalla completa. Todo en cero es la vista de siempre.
    /// </summary>
    [System.Serializable]
    public struct AccessibilitySettings
    {
        public const float MinBrightness = -2f, MaxBrightness = 2f;      // EV
        public const float MinContrast = -50f, MaxContrast = 80f;
        public const float MinSaturation = -100f, MaxSaturation = 50f;   // −100 = escala de grises
        public static readonly float[] UiScales = { 1f, 1.25f, 1.5f };

        public float brightness, contrast, saturation;
        public bool invert;
        public ColorVision vision;
        public float uiScale;

        public static AccessibilitySettings Neutral => new() { uiScale = 1 };
        public static AccessibilitySettings HighContrast => new() { brightness = .2f, contrast = 50, saturation = 0, uiScale = 1 };

        /// <summary>¿Brillo, contraste y saturación sin cambio? Entonces el volumen de accesibilidad se apaga.</summary>
        public bool NeutralGrading => Mathf.Approximately(brightness, 0) && Mathf.Approximately(contrast, 0) && Mathf.Approximately(saturation, 0);
        /// <summary>¿Hace falta el pase de pantalla completa (invertir o daltonismo)?</summary>
        public bool NeedsFullScreenPass => invert || vision != ColorVision.Normal;

        public AccessibilitySettings Clamped() => new()
        {
            brightness = Mathf.Clamp(brightness, MinBrightness, MaxBrightness),
            contrast = Mathf.Clamp(contrast, MinContrast, MaxContrast),
            saturation = Mathf.Clamp(saturation, MinSaturation, MaxSaturation),
            invert = invert,
            vision = vision,
            uiScale = uiScale <= 0 ? 1 : Mathf.Clamp(uiScale, UiScales[0], UiScales[^1]),
        };

        /// <summary>Valores finales del volumen: los de la escena más el ajuste, dentro de los rangos de URP.</summary>
        public static (float exposure, float contrast, float saturation) Combine(
            (float exposure, float contrast, float saturation) scene, AccessibilitySettings adjust) =>
            (scene.exposure + adjust.brightness,
             Mathf.Clamp(scene.contrast + adjust.contrast, -100, 100),
             Mathf.Clamp(scene.saturation + adjust.saturation, -100, 100));

        // Simulación de Machado, Oliveira y Fernandes (2009), severidad 1.0, en RGB lineal.
        static readonly Matrix4x4 SimProtan = Rows(new Vector3(.152286f, 1.052583f, -.204868f), new Vector3(.114503f, .786281f, .099216f), new Vector3(-.003882f, -.048116f, 1.051998f));
        static readonly Matrix4x4 SimDeutan = Rows(new Vector3(.367322f, .860646f, -.227968f), new Vector3(.280085f, .672501f, .047413f), new Vector3(-.011820f, .042940f, .968881f));
        static readonly Matrix4x4 SimTritan = Rows(new Vector3(1.255528f, -.076749f, -.178779f), new Vector3(-.078411f, .930809f, .147602f), new Vector3(.004733f, .691367f, .303900f));

        /// <summary>
        /// Matriz de corrección (daltonización): c' = c + E·(c − S·c), con S la simulación del tipo de visión y E la
        /// redistribución del error perdido hacia canales que sí se distinguen. Conserva el blanco y el negro.
        /// </summary>
        public static Matrix4x4 VisionMatrix(ColorVision vision)
        {
            Matrix4x4 sim;
            Matrix4x4 shift;
            switch (vision)
            {
                case ColorVision.Protanopia:
                    sim = SimProtan;
                    shift = Rows(Vector3.zero, new Vector3(.7f, 1, 0), new Vector3(.7f, 0, 1));
                    break;
                case ColorVision.Deuteranopia:
                    sim = SimDeutan;
                    shift = Rows(Vector3.zero, new Vector3(.7f, 1, 0), new Vector3(.7f, 0, 1));
                    break;
                case ColorVision.Tritanopia:
                    sim = SimTritan;
                    shift = Rows(new Vector3(1, 0, .7f), new Vector3(0, 1, .7f), Vector3.zero);
                    break;
                default:
                    return Matrix4x4.identity;
            }
            // I + E·(I − S)
            var error = Sub(Matrix4x4.identity, sim);
            var result = Add(Matrix4x4.identity, shift * error);
            result.m33 = 1;
            return result;
        }

        static Matrix4x4 Rows(Vector3 r0, Vector3 r1, Vector3 r2)
        {
            var m = Matrix4x4.zero;
            m.SetRow(0, new Vector4(r0.x, r0.y, r0.z, 0));
            m.SetRow(1, new Vector4(r1.x, r1.y, r1.z, 0));
            m.SetRow(2, new Vector4(r2.x, r2.y, r2.z, 0));
            m.m33 = 1;
            return m;
        }

        static Matrix4x4 Sub(Matrix4x4 a, Matrix4x4 b)
        {
            var m = Matrix4x4.zero;
            for (int i = 0; i < 16; i++) m[i] = a[i] - b[i];
            return m;
        }

        static Matrix4x4 Add(Matrix4x4 a, Matrix4x4 b)
        {
            var m = Matrix4x4.zero;
            for (int i = 0; i < 16; i++) m[i] = a[i] + b[i];
            return m;
        }

        // ------------------------------------------------------------------ guardar y leer (PlayerPrefs)
        const string Prefix = "HarvestSim.Accesibilidad.";

        public void Save()
        {
            PlayerPrefs.SetFloat(Prefix + "brillo", brightness);
            PlayerPrefs.SetFloat(Prefix + "contraste", contrast);
            PlayerPrefs.SetFloat(Prefix + "saturacion", saturation);
            PlayerPrefs.SetInt(Prefix + "invertir", invert ? 1 : 0);
            PlayerPrefs.SetInt(Prefix + "vision", (int)vision);
            PlayerPrefs.SetFloat(Prefix + "escala_ui", uiScale);
            PlayerPrefs.Save();
        }

        public static AccessibilitySettings Load() => new AccessibilitySettings
        {
            brightness = PlayerPrefs.GetFloat(Prefix + "brillo", 0),
            contrast = PlayerPrefs.GetFloat(Prefix + "contraste", 0),
            saturation = PlayerPrefs.GetFloat(Prefix + "saturacion", 0),
            invert = PlayerPrefs.GetInt(Prefix + "invertir", 0) == 1,
            vision = (ColorVision)Mathf.Clamp(PlayerPrefs.GetInt(Prefix + "vision", 0), 0, 3),
            uiScale = PlayerPrefs.GetFloat(Prefix + "escala_ui", 1),
        }.Clamped();

        public static void Forget()
        {
            foreach (var key in new[] { "brillo", "contraste", "saturacion", "invertir", "vision", "escala_ui" })
                PlayerPrefs.DeleteKey(Prefix + key);
        }
    }

    /// <summary>
    /// Filtros de visualización para accesibilidad (tecla V): brillo, contraste, saturación, invertir colores, ayuda
    /// para daltonismo y tamaño de la interfaz. Afectan a toda la escena, incluido el minimapa; el HUD se escala aparte.
    /// <list type="bullet">
    /// <item>Brillo, contraste y saturación: un <see cref="Volume"/> global propio, con más prioridad que el de la escena,
    /// que escribe escena + ajuste (los overrides de URP no se suman entre volúmenes). En neutro se apaga.</item>
    /// <item>Invertir y daltonismo: <see cref="FullScreenPassRendererFeature"/> del renderer (HarvestArt.accessibilityFeature)
    /// con una copia del material; se apaga cuando no hace falta y se restaura al destruirse.</item>
    /// </list>
    /// </summary>
    public sealed class AccessibilityFilters : MonoBehaviour
    {
        public const int VolumePriority = 100;

        public ScriptableRendererFeature fullScreenFeature;
        public Material fullScreenMaterial;
        [Tooltip("Lee y guarda los ajustes en PlayerPrefs (apagado en pruebas).")]
        public bool persist = true;

        public AccessibilitySettings Settings { get; private set; } = AccessibilitySettings.Neutral;
        public (float exposure, float contrast, float saturation) SceneGrading { get; private set; }
        public Volume Volume => volume;
        public Material FullScreenInstance => materialInstance;
        public AccessibilityPanel Panel { get; private set; }

        public static event System.Action<AccessibilitySettings> Changed;

        Volume volume;
        VolumeProfile profile;
        ColorAdjustments adjustments;
        Material materialInstance, originalPassMaterial;
        bool featureTouched;
        readonly Dictionary<CanvasScaler, Vector2> scalerReference = new();
        readonly Dictionary<Camera, bool> minimapPost = new();

        static readonly int Row0 = Shader.PropertyToID("_Row0"), Row1 = Shader.PropertyToID("_Row1"),
            Row2 = Shader.PropertyToID("_Row2"), InvertId = Shader.PropertyToID("_Invert");

        /// <summary>Crea el componente con su volumen y su panel. <paramref name="art"/> aporta la feature y el material.</summary>
        public static AccessibilityFilters Create(Transform parent, HarvestArt art, bool withPanel = true, bool persist = true)
        {
            var go = new GameObject("Accesibilidad");
            go.transform.SetParent(parent, false);
            go.SetActive(false);                     // configurar antes de Awake
            var filters = go.AddComponent<AccessibilityFilters>();
            filters.fullScreenFeature = art ? art.accessibilityFeature : null;
            filters.fullScreenMaterial = art ? art.accessibilityMaterial : null;
            filters.persist = persist;
            go.SetActive(true);
            filters.Initialize();                    // en EditMode no hay Awake
            if (withPanel) filters.Panel = AccessibilityPanel.Create(filters);
            return filters;
        }

        void Awake() => Initialize();

        /// <summary>Crea el volumen propio y aplica los ajustes guardados. Idempotente.</summary>
        public void Initialize()
        {
            if (volume) return;
            SceneGrading = ReadSceneGrading();
            var volumeObject = new GameObject("Volumen_Accesibilidad");
            volumeObject.transform.SetParent(transform, false);
            volume = volumeObject.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.priority = VolumePriority;
            profile = ScriptableObject.CreateInstance<VolumeProfile>();
            profile.name = "Accesibilidad (runtime)";
            adjustments = profile.Add<ColorAdjustments>(false); // solo se sobreescriben exposición, contraste y saturación
            volume.sharedProfile = profile;
            Apply(persist ? AccessibilitySettings.Load() : AccessibilitySettings.Neutral, save: false);
        }

        void OnDestroy() => Restore();

        /// <summary>Deja la escena como estaba: feature inactiva con su material, escalas del HUD y minimapa originales.</summary>
        public void Restore()
        {
            if (featureTouched && fullScreenFeature)
            {
                fullScreenFeature.SetActive(false);
                if (fullScreenFeature is FullScreenPassRendererFeature pass) pass.passMaterial = originalPassMaterial;
            }
            foreach (var pair in scalerReference) if (pair.Key) pair.Key.referenceResolution = pair.Value;
            foreach (var pair in minimapPost)
                if (pair.Key) pair.Key.GetUniversalAdditionalCameraData().renderPostProcessing = pair.Value;
            scalerReference.Clear(); minimapPost.Clear(); featureTouched = false;
            if (Panel) DestroyObject(Panel.gameObject);
            if (materialInstance) DestroyObject(materialInstance);
            if (profile) DestroyObject(profile);
        }

        void Update()
        {
            var keyboard = Keyboard.current;
            if (keyboard != null && !UiFocus.Typing && keyboard.vKey.wasPressedThisFrame && Panel) Panel.Toggle();
        }

        /// <summary>Aplica los ajustes a la escena (y los guarda si <see cref="persist"/>).</summary>
        public void Apply(AccessibilitySettings requested, bool save = true)
        {
            var s = requested.Clamped();
            Settings = s;

            // 1. Brillo, contraste y saturación: escena + ajuste.
            var (exposure, contrast, saturation) = AccessibilitySettings.Combine(SceneGrading, s);
            adjustments.postExposure.Override(exposure);
            adjustments.contrast.Override(contrast);
            adjustments.saturation.Override(saturation);
            volume.enabled = !s.NeutralGrading;

            // 2. Invertir y daltonismo: pase de pantalla completa con una copia del material.
            ApplyFullScreen(s);

            // 3. El minimapa (segunda cámara) recibe el mismo posproceso mientras haya filtros de color.
            foreach (var map in FindObjectsByType<Minimap>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                var cam = map.Camera;
                if (!cam) continue;
                var data = cam.GetUniversalAdditionalCameraData();
                if (!minimapPost.ContainsKey(cam)) minimapPost[cam] = data.renderPostProcessing;
                data.renderPostProcessing = minimapPost[cam] || !s.NeutralGrading;
            }

            // 4. Tamaño de la interfaz: resolución de referencia más chica = HUD más grande.
            foreach (var scaler in FindObjectsByType<CanvasScaler>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (scaler.uiScaleMode != CanvasScaler.ScaleMode.ScaleWithScreenSize) continue;
                if (!scalerReference.ContainsKey(scaler)) scalerReference[scaler] = scaler.referenceResolution;
                scaler.referenceResolution = scalerReference[scaler] / s.uiScale;
            }

            if (save && persist) s.Save();
            if (Panel) Panel.Show(s);
            Changed?.Invoke(s);
        }

        public void ResetToNeutral() => Apply(AccessibilitySettings.Neutral);
        public void UseHighContrast() => Apply(AccessibilitySettings.HighContrast);

        void ApplyFullScreen(AccessibilitySettings s)
        {
            if (!fullScreenFeature || !fullScreenMaterial)
            {
                if (s.NeedsFullScreenPass) Debug.LogWarning("Accesibilidad: falta la feature o el material de pantalla completa; invertir y daltonismo no se aplican.");
                return;
            }
            if (!materialInstance)
            {
                materialInstance = new Material(fullScreenMaterial) { name = "Accesibilidad_Color (runtime)" };
                if (fullScreenFeature is FullScreenPassRendererFeature pass)
                {
                    originalPassMaterial = pass.passMaterial;
                    pass.passMaterial = materialInstance;
                }
            }
            var m = AccessibilitySettings.VisionMatrix(s.vision);
            materialInstance.SetVector(Row0, m.GetRow(0));
            materialInstance.SetVector(Row1, m.GetRow(1));
            materialInstance.SetVector(Row2, m.GetRow(2));
            materialInstance.SetFloat(InvertId, s.invert ? 1 : 0);
            fullScreenFeature.SetActive(s.NeedsFullScreenPass);
            featureTouched = true;
        }

        /// <summary>
        /// Valores de color de la escena: el volumen global de más prioridad (sin contar el propio) que trae
        /// ColorAdjustments; si no hay, cero.
        /// </summary>
        (float, float, float) ReadSceneGrading()
        {
            Volume best = null;
            foreach (var v in FindObjectsByType<Volume>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (!v.isGlobal || v.transform.IsChildOf(transform) || !v.sharedProfile) continue;
                if (!v.sharedProfile.TryGet<ColorAdjustments>(out _)) continue;
                if (!best || v.priority > best.priority) best = v;
            }
            if (!best || !best.sharedProfile.TryGet<ColorAdjustments>(out var c)) return (0, 0, 0);
            return (c.postExposure.overrideState ? c.postExposure.value : 0,
                    c.contrast.overrideState ? c.contrast.value : 0,
                    c.saturation.overrideState ? c.saturation.value : 0);
        }

        static void DestroyObject(Object target)
        {
            if (Application.isPlaying) Destroy(target); else DestroyImmediate(target);
        }
    }
}
