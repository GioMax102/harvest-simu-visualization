using System.Collections.Generic;
using UnityEngine;

namespace HarvestSim.Visualization
{
    /// <summary>
    /// Marca una luz o un Renderer emisivo para que se encienda gradualmente al anochecer.
    /// Se registra automáticamente en una lista estática para que DayNightController lo controle.
    /// </summary>
    public sealed class NightLight : MonoBehaviour
    {
        static readonly List<NightLight> activeLights = new List<NightLight>();
        static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
        static float currentNight01;

        [Header("Referencias")]
        [Tooltip("Luz opcional controlada por el ciclo día/noche.")]
        public new Light light;
        [Tooltip("Renderer opcional cuya emisión se enciende de noche.")]
        public Renderer emissive;

        [Header("Emisión e intensidad")]
        [ColorUsage(false, true)]
        public Color emissionColor = new Color(1.8f, 1.45f, 0.9f, 1f);
        public float intensityDay = 0f;
        public float intensityNight = 2.5f;

        MaterialPropertyBlock propBlock;
        bool emissionKeywordChecked;

        /// <summary>Lista de solo lectura de todas las luces nocturnas habilitadas en escena.</summary>
        public static IReadOnlyList<NightLight> ActiveLights => activeLights;

        /// <summary>Último factor nocturno (0..1) aplicado globalmente.</summary>
        public static float CurrentNight01 => currentNight01;

        /// <summary>Aplica el factor nocturno (0 = día, 1 = noche) a todas las instancias activas.</summary>
        public static void ApplyAll(float night01)
        {
            currentNight01 = Mathf.Clamp01(night01);
            for (int i = activeLights.Count - 1; i >= 0; i--)
            {
                NightLight item = activeLights[i];
                if (item == null)
                {
                    activeLights.RemoveAt(i);
                    continue;
                }
                item.Apply(currentNight01);
            }
        }

        void OnEnable()
        {
            if (light == null)
                light = GetComponent<Light>();

            if (!activeLights.Contains(this))
                activeLights.Add(this);

            Apply(currentNight01);
        }

        void OnDisable()
        {
            activeLights.Remove(this);
        }

        /// <summary>Interpola la intensidad de la luz y la emisión del material según night01 (0..1).</summary>
        public void Apply(float night01)
        {
            float t = Mathf.Clamp01(night01);

            if (light != null)
            {
                float intensity = Mathf.Lerp(intensityDay, intensityNight, t);
                light.intensity = intensity;
                light.enabled = intensity > 0.001f;
            }

            if (emissive != null)
            {
                if (!emissionKeywordChecked)
                {
                    emissionKeywordChecked = true;
                    Material shared = emissive.sharedMaterial;
                    if (shared != null)
                        shared.EnableKeyword("_EMISSION");
                }

                propBlock ??= new MaterialPropertyBlock();
                emissive.GetPropertyBlock(propBlock);
                propBlock.SetColor(EmissionColorId, emissionColor * t);
                emissive.SetPropertyBlock(propBlock);
            }
        }
    }
}
