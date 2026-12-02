using System.Collections.Generic;
using UnityEngine;

namespace HarvestSim.Visualization
{
    /// <summary>
    /// Agrega faros delanteros, luz trasera roja y (en cosechadoras) luces de trabajo sobre la cabina.
    /// Todas las luces llevan NightLight para permanecer apagadas de día y encenderse de noche.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class VehicleLights : MonoBehaviour
    {
        const string RigName = "Luces_Vehiculo";

        readonly List<NightLight> managedLights = new List<NightLight>();
        Transform rigRoot;

        public IReadOnlyList<NightLight> Lights => managedLights;
        public bool IsHarvester { get; private set; }

        /// <summary>
        /// Adjunta (o reconstruye) el conjunto de luces nocturnas sobre un vehículo usando sus límites locales.
        /// </summary>
        public static VehicleLights Attach(Transform vehicle, Bounds localBounds, bool isHarvester)
        {
            if (vehicle == null)
                return null;

            if (!vehicle.TryGetComponent(out VehicleLights comp))
                comp = vehicle.gameObject.AddComponent<VehicleLights>();

            comp.Build(localBounds, isHarvester);
            return comp;
        }

        void Build(Bounds localBounds, bool isHarvester)
        {
            IsHarvester = isHarvester;
            managedLights.Clear();

            Transform existing = transform.Find(RigName);
            if (existing != null)
            {
                if (Application.isPlaying) Destroy(existing.gameObject);
                else DestroyImmediate(existing.gameObject);
            }

            // Fallback sensato si el llamador pasa Bounds vacíos.
            if (localBounds.size.sqrMagnitude < 0.01f)
            {
                Vector3 fallbackSize = isHarvester ? new Vector3(3.6f, 3.4f, 7.2f) : new Vector3(2.6f, 2.8f, 6.0f);
                localBounds = new Bounds(new Vector3(0f, fallbackSize.y * 0.5f, 0f), fallbackSize);
            }

            var rootGo = new GameObject(RigName);
            rigRoot = rootGo.transform;
            rigRoot.SetParent(transform, false);

            Vector3 min = localBounds.min;
            Vector3 max = localBounds.max;
            Vector3 size = localBounds.size;
            Vector3 center = localBounds.center;

            float halfWidth = size.x * 0.34f;
            float headlightY = Mathf.Lerp(min.y, max.y, isHarvester ? 0.52f : 0.44f);
            float frontZ = max.z + 0.08f;

            // Dos faros delanteros cálidos (Spot, 35 m, 70°); solo el primero proyecta sombras.
            Color warmHeadlight = new Color(1.0f, 0.92f, 0.74f, 1f);
            CreateSpotLight(
                "Faro_Izquierdo",
                new Vector3(center.x - halfWidth, headlightY, frontZ),
                Quaternion.Euler(11f, -3f, 0f),
                warmHeadlight,
                range: 35f,
                spotAngle: 70f,
                intensityNight: 18f,
                castShadows: true);

            CreateSpotLight(
                "Faro_Derecho",
                new Vector3(center.x + halfWidth, headlightY, frontZ),
                Quaternion.Euler(11f, 3f, 0f),
                warmHeadlight,
                range: 35f,
                spotAngle: 70f,
                intensityNight: 18f,
                castShadows: false);

            // Luz trasera roja pequeña (Point).
            float tailY = Mathf.Lerp(min.y, max.y, 0.38f);
            float rearZ = min.z - 0.12f;
            CreatePointLight(
                "Luz_Trasera",
                new Vector3(center.x, tailY, rearZ),
                new Color(1.0f, 0.12f, 0.08f, 1f),
                range: 5.5f,
                intensityNight: 2.2f);

            // En cosechadoras: dos luces de trabajo sobre la cabina apuntando al cabezal.
            if (isHarvester)
            {
                Color workColor = new Color(0.95f, 0.97f, 1.0f, 1f);
                float cabY = max.y + 0.12f;
                float cabZ = Mathf.Lerp(center.z, max.z, 0.55f);
                float cabX = size.x * 0.24f;

                CreateSpotLight(
                    "Faro_Trabajo_Izq",
                    new Vector3(center.x - cabX, cabY, cabZ),
                    Quaternion.Euler(34f, -10f, 0f),
                    workColor,
                    range: 20f,
                    spotAngle: 84f,
                    intensityNight: 14f,
                    castShadows: false);

                CreateSpotLight(
                    "Faro_Trabajo_Der",
                    new Vector3(center.x + cabX, cabY, cabZ),
                    Quaternion.Euler(34f, 10f, 0f),
                    workColor,
                    range: 20f,
                    spotAngle: 84f,
                    intensityNight: 14f,
                    castShadows: false);
            }
        }

        void CreateSpotLight(
            string lightName,
            Vector3 localPos,
            Quaternion localRot,
            Color color,
            float range,
            float spotAngle,
            float intensityNight,
            bool castShadows)
        {
            var go = new GameObject(lightName);
            go.transform.SetParent(rigRoot, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = localRot;

            var l = go.AddComponent<Light>();
            l.type = LightType.Spot;
            l.color = color;
            l.range = range;
            l.spotAngle = spotAngle;
            l.innerSpotAngle = spotAngle * 0.5f;
            l.intensity = 0f;
            l.shadows = castShadows ? LightShadows.Soft : LightShadows.None;
            l.shadowStrength = 0.75f;
            l.enabled = false;

            var nl = go.AddComponent<NightLight>();
            nl.light = l;
            nl.intensityDay = 0f;
            nl.intensityNight = intensityNight;
            nl.Apply(NightLight.CurrentNight01);
            managedLights.Add(nl);
        }

        void CreatePointLight(string lightName, Vector3 localPos, Color color, float range, float intensityNight)
        {
            var go = new GameObject(lightName);
            go.transform.SetParent(rigRoot, false);
            go.transform.localPosition = localPos;

            var l = go.AddComponent<Light>();
            l.type = LightType.Point;
            l.color = color;
            l.range = range;
            l.intensity = 0f;
            l.shadows = LightShadows.None;
            l.enabled = false;

            var nl = go.AddComponent<NightLight>();
            nl.light = l;
            nl.intensityDay = 0f;
            nl.intensityNight = intensityNight;
            nl.Apply(NightLight.CurrentNight01);
            managedLights.Add(nl);
        }
    }
}
