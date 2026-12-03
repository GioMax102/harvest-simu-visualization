using System;
using System.Collections.Generic;
using UnityEngine;

namespace HarvestSim.Visualization
{
    /// <summary>
    /// Construye la estación de trabajo alrededor de la bodega (al norte del campo, sin invadir
    /// la cuadrícula ni los silos existentes) instanciando los prefabs de <see cref="StationKit"/>,
    /// props complementarios de <see cref="PrimitiveProps"/> y luces nocturnas en ventanas.
    /// Si el kit es nulo o faltan prefabs, genera un respaldo limpio con primitivas.
    /// </summary>
    public static class StationDressing
    {
        const float NominalConveyorRun = 13.3f;
        static readonly Color WindowEmissionColor = new Color(2.15f, 1.55f, 0.78f, 1f);
        static readonly Dictionary<string, Material> fallbackMaterials = new Dictionary<string, Material>();

        /// <summary>
        /// Instancia la estación completa alrededor de <paramref name="warehouseCenter"/>.
        /// Las estructuras principales se colocan al norte del campo (z &gt; warehouseCenter.z + cellSize/2 + 2)
        /// evitando la zona de silos (x ∈ [-22, -2], z ∈ [half+4, half+24] relativo a la bodega)
        /// y la pierna elevadora en (-2, 0, half+2.5). Todo eso es con el campo al sur; <paramref name="yaw"/>
        /// (<see cref="FieldGrid.StationYaw"/>) gira la estación completa alrededor de la bodega para que no caiga sobre él.
        /// </summary>
        public static GameObject Build(
            Transform parent,
            Vector3 warehouseCenter,
            float cellSize,
            StationKit kit,
            Func<float, float, float> groundHeight,
            float yaw = 0f)
        {
            float safeCell = Mathf.Max(4f, cellSize);
            float half = safeCell * 0.5f;
            float minNorthZ = warehouseCenter.z + half + 2.2f;

            // Las piezas se colocan como si el campo quedara al sur y al final se gira la raíz; el suelo se muestrea
            // donde cada punto queda ya girado.
            Quaternion turn = Quaternion.Euler(0f, yaw, 0f);
            Func<float, float, float> sampleGround = groundHeight == null
                ? ((x, z) => warehouseCenter.y)
                : (x, z) =>
                {
                    Vector3 turned = warehouseCenter + turn * new Vector3(x - warehouseCenter.x, 0f, z - warehouseCenter.z);
                    return groundHeight(turned.x, turned.z);
                };

            var root = new GameObject("Estacion_Trabajo");
            if (parent != null)
                root.transform.SetParent(parent, false);
            Transform rootTransform = root.transform;

            // 1. Tolva de recepción sobre la celda de la bodega (0, 0, 0).
            Vector3 tolvaPos = GroundedPoint(warehouseCenter.x, warehouseCenter.z, sampleGround);
            PlaceOrFallback(
                kit != null ? kit.tolva : null,
                "Tolva_Recepcion",
                rootTransform,
                tolvaPos,
                Quaternion.identity,
                CreateFallbackTolva);

            // 2. Banda transportadora desde el borde norte de la tolva hacia la pierna elevadora (-2, 0, half + 2.5).
            Vector3 conveyorStart = GroundedPoint(warehouseCenter.x - 0.35f, warehouseCenter.z + 1.9f, sampleGround);
            Vector3 elevatorFoot = GroundedPoint(warehouseCenter.x - 2f, warehouseCenter.z + half + 2.5f, sampleGround);
            Vector3 conveyorDelta = elevatorFoot - conveyorStart;
            Vector3 horizontalDelta = new Vector3(conveyorDelta.x, 0f, conveyorDelta.z);
            float horizontalRun = Mathf.Max(3.5f, horizontalDelta.magnitude - 0.55f);
            Quaternion conveyorRot = horizontalDelta.sqrMagnitude > 0.001f
                ? Quaternion.LookRotation(horizontalDelta.normalized, Vector3.up)
                : Quaternion.identity;

            GameObject bandaGo = PlaceOrFallback(
                kit != null ? kit.banda : null,
                "Banda_Transportadora",
                rootTransform,
                conveyorStart,
                conveyorRot,
                CreateFallbackBanda);
            if (bandaGo != null)
            {
                float scaleZ = Mathf.Clamp(horizontalRun / NominalConveyorRun, 0.45f, 1.45f);
                bandaGo.transform.localScale = new Vector3(1f, 1f, scaleZ);
            }

            // 3. Nave de almacén en (+20, 0, half + 16) girada 90°.
            // Con la nave de 14 m (X local) x 24 m (Z local), al girarla 90° ocupa X ∈ [+8, +32] y Z ∈ [half+9, half+23],
            // dejando el portón frontal mirando hacia el sur (báscula y patio) y libre de los silos.
            Vector3 navePos = GroundedPoint(warehouseCenter.x + 20f, Mathf.Max(minNorthZ + 7f, warehouseCenter.z + half + 16f), sampleGround);
            PlaceOrFallback(
                kit != null ? kit.nave : null,
                "Nave_Almacen",
                rootTransform,
                navePos,
                Quaternion.Euler(0f, 90f, 0f),
                CreateFallbackNave);

            // 4. Oficina en (+7.2, 0, half + 5.2) al oeste de la báscula y al este de la pierna elevadora.
            // (Oficina mide 6x4 m -> X ∈ [+4.2, +10.2], Z ∈ [half+3.2, half+7.2], sin tocar la báscula en X=+11).
            Vector3 oficinaPos = GroundedPoint(warehouseCenter.x + 7.2f, Mathf.Max(minNorthZ + 2f, warehouseCenter.z + half + 5.2f), sampleGround);
            PlaceOrFallback(
                kit != null ? kit.oficina : null,
                "Oficina",
                rootTransform,
                oficinaPos,
                Quaternion.identity,
                CreateFallbackOficina);

            // 5. Báscula camionera en (+20, 0, half + 4) paralela al eje X.
            // Ocupa X ∈ [+11, +29], Z ∈ [half+2.25, half+5.75] (siempre > half + 2).
            Vector3 basculaPos = GroundedPoint(warehouseCenter.x + 20f, Mathf.Max(minNorthZ + 1.8f, warehouseCenter.z + half + 4f), sampleGround);
            PlaceOrFallback(
                kit != null ? kit.bascula : null,
                "Bascula",
                rootTransform,
                basculaPos,
                Quaternion.identity,
                CreateFallbackBascula);

            // 6. Cobertizo de maquinaria al este de la nave (+37.5, 0, half + 14), girado 90° (8 m en X x 10 m en Z)
            // para ocupar X ∈ [+33.5, +41.5], Z ∈ [half+9, half+19] con pasillo de 1.5 m respecto a la nave.
            Vector3 cobertizoPos = GroundedPoint(warehouseCenter.x + 37.5f, Mathf.Max(minNorthZ + 5f, warehouseCenter.z + half + 14f), sampleGround);
            PlaceOrFallback(
                kit != null ? kit.cobertizo : null,
                "Cobertizo_Maquinaria",
                rootTransform,
                cobertizoPos,
                Quaternion.Euler(0f, 90f, 0f),
                CreateFallbackCobertizo);

            // 7. Ambientación con PrimitiveProps (postes con NightLight, pacas, tambos, tarimas y letrero).
            BuildStationProps(rootTransform, warehouseCenter, half, minNorthZ, sampleGround);

            // 8. Iluminación nocturna en todas las ventanas con material Vidrio_Oscuro.
            AttachWindowNightLights(rootTransform, kit != null ? kit.vidrioNoche : null);

            // 9. Giro alrededor de la bodega (en el espacio del padre): p -> bodega + giro·(p − bodega).
            if (!Mathf.Approximately(yaw, 0f))
            {
                rootTransform.localRotation = turn;
                rootTransform.localPosition = warehouseCenter - turn * warehouseCenter;
            }

            return root;
        }

        static void BuildStationProps(
            Transform root,
            Vector3 warehouseCenter,
            float half,
            float minNorthZ,
            Func<float, float, float> sampleGround)
        {
            var propsGroup = new GameObject("Ambientacion_Estacion");
            propsGroup.transform.SetParent(root, false);
            Transform propsParent = propsGroup.transform;

            Vector3 ToLocalGrounded(float relX, float relZ, float yOffset = 0f)
            {
                float wx = warehouseCenter.x + relX;
                float wz = Mathf.Max(minNorthZ + 0.3f, warehouseCenter.z + half + relZ);
                float wy = sampleGround(wx, wz) + yOffset;
                return propsParent.InverseTransformPoint(new Vector3(wx, wy, wz));
            }

            // Letrero de entrada mirando al sur (-Z) frente a la oficina.
            PrimitiveProps.Sign(
                propsParent,
                ToLocalGrounded(2.6f, 3.0f),
                0f,
                "BODEGA · EL PUEBLITO");

            // Postes de luz alrededor del patio (PrimitiveProps.LampPost ya incluye NightLight).
            PrimitiveProps.LampPost(propsParent, ToLocalGrounded(1.8f, 5.5f), 7.2f, yaw: 90f);
            PrimitiveProps.LampPost(propsParent, ToLocalGrounded(11.4f, 8.2f), 7.5f, yaw: 180f);
            PrimitiveProps.LampPost(propsParent, ToLocalGrounded(28.6f, 8.2f), 7.5f, yaw: 180f);
            PrimitiveProps.LampPost(propsParent, ToLocalGrounded(33.0f, 5.8f), 7.5f, yaw: -90f);
            PrimitiveProps.LampPost(propsParent, ToLocalGrounded(42.5f, 10.5f), 7.2f, yaw: -90f);
            PrimitiveProps.LampPost(propsParent, ToLocalGrounded(20.0f, 24.4f), 7.5f, yaw: 180f);

            // Pilas y pacas de heno al este del cobertizo.
            PrimitiveProps.HayStack(propsParent, ToLocalGrounded(45.2f, 15.5f), rows: 3, yaw: 12f);
            PrimitiveProps.HayBale(propsParent, ToLocalGrounded(44.2f, 11.4f), yaw: 28f);
            PrimitiveProps.HayBale(propsParent, ToLocalGrounded(45.9f, 12.1f), yaw: -16f);

            // Tambos (barriles metálicos) junto al pasillo oficina-nave y tras el cobertizo.
            PrimitiveProps.Barrel(propsParent, ToLocalGrounded(10.6f, 8.1f));
            PrimitiveProps.Barrel(propsParent, ToLocalGrounded(11.3f, 8.3f));
            PrimitiveProps.Barrel(propsParent, ToLocalGrounded(10.9f, 7.5f));
            PrimitiveProps.Barrel(propsParent, ToLocalGrounded(34.2f, 20.1f));
            PrimitiveProps.Barrel(propsParent, ToLocalGrounded(35.0f, 20.2f));

            // Tarimas de carga frente a la nave (incluye una apilada).
            PrimitiveProps.Pallet(propsParent, ToLocalGrounded(13.4f, 8.2f), yaw: 4f);
            PrimitiveProps.Pallet(propsParent, ToLocalGrounded(13.4f, 8.2f, 0.145f), yaw: 11f);
            PrimitiveProps.Pallet(propsParent, ToLocalGrounded(15.0f, 8.2f), yaw: -3f);
            PrimitiveProps.Pallet(propsParent, ToLocalGrounded(25.8f, 8.2f), yaw: 6f);
        }

        static void AttachWindowNightLights(Transform root, Material vidrioNoche)
        {
            Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer rend = renderers[i];
                if (rend == null || !UsesWindowGlassMaterial(rend, vidrioNoche))
                    continue;

                if (rend.TryGetComponent<NightLight>(out _))
                    continue;

                NightLight nl = rend.gameObject.AddComponent<NightLight>();
                nl.emissive = rend;
                nl.emissionColor = WindowEmissionColor;
                nl.intensityDay = 0f;
                nl.intensityNight = 0f;
                nl.Apply(NightLight.CurrentNight01);
            }
        }

        static bool UsesWindowGlassMaterial(Renderer renderer, Material vidrioNoche)
        {
            Material[] mats = renderer.sharedMaterials;
            if (mats == null || mats.Length == 0)
                return false;

            for (int i = 0; i < mats.Length; i++)
            {
                Material m = mats[i];
                if (m == null)
                    continue;
                if (vidrioNoche != null && m == vidrioNoche)
                    return true;
                if (!string.IsNullOrEmpty(m.name) &&
                    m.name.IndexOf("Vidrio_Oscuro", StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }
            return false;
        }

        static Vector3 GroundedPoint(float x, float z, Func<float, float, float> sampleGround)
        {
            return new Vector3(x, sampleGround(x, z), z);
        }

        static GameObject PlaceOrFallback(
            GameObject prefab,
            string instanceName,
            Transform parent,
            Vector3 worldPos,
            Quaternion worldRot,
            Func<string, GameObject> fallbackFactory)
        {
            GameObject instance;
            if (prefab != null)
            {
                instance = UnityEngine.Object.Instantiate(prefab, worldPos, worldRot, parent);
                instance.name = instanceName;
            }
            else
            {
                instance = fallbackFactory(instanceName);
                instance.transform.SetParent(parent, false);
                instance.transform.SetPositionAndRotation(worldPos, worldRot);
            }
            return instance;
        }

        // ---------------------------------------------------------------------
        // Respaldos simples con primitivas si StationKit es null o faltan prefabs
        // ---------------------------------------------------------------------

        static GameObject CreateFallbackNave(string name)
        {
            var go = new GameObject(name);
            Transform t = go.transform;
            Material lamina = GetFallbackMaterial("Lamina_Nave", new Color(0.80f, 0.82f, 0.84f), 0.50f, 0.45f);
            Material techo = GetFallbackMaterial("Techo_Rojo", new Color(0.56f, 0.16f, 0.13f), 0.35f, 0.40f);
            Material concreto = GetFallbackMaterial("Concreto_Estacion", new Color(0.66f, 0.65f, 0.62f), 0f, 0.20f);
            Material vidrio = GetFallbackMaterial("Vidrio_Oscuro", new Color(0.08f, 0.13f, 0.17f), 0.15f, 0.88f, true);
            Material amarillo = GetFallbackMaterial("Metal_Amarillo", new Color(0.88f, 0.67f, 0.11f), 0.45f, 0.50f);

            AddPrimitive(PrimitiveType.Cube, "Losa", t, new Vector3(0f, 0.15f, 0f), Vector3.zero, new Vector3(14.6f, 0.3f, 24.6f), concreto);
            AddPrimitive(PrimitiveType.Cube, "Cuerpo", t, new Vector3(0f, 3.15f, 0f), Vector3.zero, new Vector3(14f, 6f, 24f), lamina);
            AddPrimitive(PrimitiveType.Cube, "Techo_Izq", t, new Vector3(-3.8f, 7.1f, 0f), new Vector3(0f, 0f, 20f), new Vector3(8.2f, 0.25f, 24.8f), techo);
            AddPrimitive(PrimitiveType.Cube, "Techo_Der", t, new Vector3(3.8f, 7.1f, 0f), new Vector3(0f, 0f, -20f), new Vector3(8.2f, 0.25f, 24.8f), techo);
            AddPrimitive(PrimitiveType.Cube, "Marco_Porton", t, new Vector3(7.05f, 2.5f, 0f), Vector3.zero, new Vector3(0.25f, 4.6f, 7.2f), amarillo);
            AddPrimitive(PrimitiveType.Cube, "Ventana_Alta_Frente", t, new Vector3(7.04f, 5.2f, 0f), Vector3.zero, new Vector3(0.12f, 0.72f, 20f), vidrio);
            AddPrimitive(PrimitiveType.Cube, "Ventana_Alta_Atras", t, new Vector3(-7.04f, 5.2f, 0f), Vector3.zero, new Vector3(0.12f, 0.72f, 20f), vidrio);
            return go;
        }

        static GameObject CreateFallbackOficina(string name)
        {
            var go = new GameObject(name);
            Transform t = go.transform;
            Material lamina = GetFallbackMaterial("Lamina_Nave", new Color(0.80f, 0.82f, 0.84f), 0.45f, 0.40f);
            Material techo = GetFallbackMaterial("Techo_Rojo", new Color(0.56f, 0.16f, 0.13f), 0.35f, 0.40f);
            Material concreto = GetFallbackMaterial("Concreto_Estacion", new Color(0.66f, 0.65f, 0.62f), 0f, 0.20f);
            Material madera = GetFallbackMaterial("Madera_Puerta", new Color(0.42f, 0.26f, 0.14f), 0f, 0.24f);
            Material vidrio = GetFallbackMaterial("Vidrio_Oscuro", new Color(0.08f, 0.13f, 0.17f), 0.15f, 0.88f, true);

            AddPrimitive(PrimitiveType.Cube, "Base", t, new Vector3(0f, 0.22f, 0f), Vector3.zero, new Vector3(6.4f, 0.44f, 4.4f), concreto);
            AddPrimitive(PrimitiveType.Cube, "Caseta", t, new Vector3(0f, 1.94f, 0f), Vector3.zero, new Vector3(6f, 3f, 4f), lamina);
            AddPrimitive(PrimitiveType.Cube, "Techo", t, new Vector3(0f, 3.55f, -0.2f), Vector3.zero, new Vector3(6.6f, 0.28f, 5.2f), techo);
            AddPrimitive(PrimitiveType.Cube, "Puerta", t, new Vector3(-0.7f, 1.54f, -2.02f), Vector3.zero, new Vector3(1.1f, 2.2f, 0.1f), madera);
            AddPrimitive(PrimitiveType.Cube, "Ventana_Frente", t, new Vector3(1.45f, 2.0f, -2.02f), Vector3.zero, new Vector3(1.9f, 1.15f, 0.1f), vidrio);
            AddPrimitive(PrimitiveType.Cube, "Escalones", t, new Vector3(-0.7f, 0.22f, -2.55f), Vector3.zero, new Vector3(1.5f, 0.44f, 0.8f), concreto);
            return go;
        }

        static GameObject CreateFallbackBascula(string name)
        {
            var go = new GameObject(name);
            Transform t = go.transform;
            Material concreto = GetFallbackMaterial("Concreto_Estacion", new Color(0.66f, 0.65f, 0.62f), 0f, 0.20f);
            Material amarillo = GetFallbackMaterial("Metal_Amarillo", new Color(0.88f, 0.67f, 0.11f), 0.45f, 0.50f);
            Material lamina = GetFallbackMaterial("Lamina_Nave", new Color(0.80f, 0.82f, 0.84f), 0.45f, 0.40f);
            Material techo = GetFallbackMaterial("Techo_Rojo", new Color(0.56f, 0.16f, 0.13f), 0.35f, 0.40f);
            Material vidrio = GetFallbackMaterial("Vidrio_Oscuro", new Color(0.08f, 0.13f, 0.17f), 0.15f, 0.88f, true);

            AddPrimitive(PrimitiveType.Cube, "Plataforma", t, new Vector3(0f, 0.21f, 0f), Vector3.zero, new Vector3(14f, 0.42f, 3.5f), concreto);
            AddPrimitive(PrimitiveType.Cube, "Rampa_Oeste", t, new Vector3(-8f, 0.12f, 0f), new Vector3(0f, 0f, 11f), new Vector3(2.1f, 0.22f, 3.5f), concreto);
            AddPrimitive(PrimitiveType.Cube, "Rampa_Este", t, new Vector3(8f, 0.12f, 0f), new Vector3(0f, 0f, -11f), new Vector3(2.1f, 0.22f, 3.5f), concreto);
            AddPrimitive(PrimitiveType.Cube, "Borde_Norte", t, new Vector3(0f, 0.48f, 1.68f), Vector3.zero, new Vector3(14f, 0.16f, 0.14f), amarillo);
            AddPrimitive(PrimitiveType.Cube, "Borde_Sur", t, new Vector3(0f, 0.48f, -1.68f), Vector3.zero, new Vector3(14f, 0.16f, 0.14f), amarillo);
            AddPrimitive(PrimitiveType.Cube, "Caseta_Control", t, new Vector3(-4.5f, 1.35f, 3.0f), Vector3.zero, new Vector3(2.2f, 2.5f, 2.0f), lamina);
            AddPrimitive(PrimitiveType.Cube, "Techo_Caseta", t, new Vector3(-4.5f, 2.7f, 3.0f), Vector3.zero, new Vector3(2.6f, 0.22f, 2.4f), techo);
            AddPrimitive(PrimitiveType.Cube, "Ventana_Caseta", t, new Vector3(-4.5f, 1.65f, 1.98f), Vector3.zero, new Vector3(1.4f, 0.9f, 0.08f), vidrio);
            return go;
        }

        static GameObject CreateFallbackTolva(string name)
        {
            var go = new GameObject(name);
            Transform t = go.transform;
            Material concreto = GetFallbackMaterial("Concreto_Estacion", new Color(0.66f, 0.65f, 0.62f), 0f, 0.20f);
            Material amarillo = GetFallbackMaterial("Metal_Amarillo", new Color(0.88f, 0.67f, 0.11f), 0.45f, 0.50f);
            Material techo = GetFallbackMaterial("Techo_Rojo", new Color(0.56f, 0.16f, 0.13f), 0.35f, 0.40f);
            Material acero = GetFallbackMaterial("Acero_Oscuro", new Color(0.22f, 0.24f, 0.26f), 0.65f, 0.42f);

            AddPrimitive(PrimitiveType.Cube, "Losa_Fosa", t, new Vector3(0f, 0.09f, 0f), Vector3.zero, new Vector3(5.6f, 0.18f, 5.2f), concreto);
            AddPrimitive(PrimitiveType.Cube, "Rejilla", t, new Vector3(0f, 0.24f, 0f), Vector3.zero, new Vector3(3.8f, 0.08f, 3.4f), acero);
            Vector3[] posts =
            {
                new Vector3(-2.55f, 2.3f, -2.35f),
                new Vector3(2.55f, 2.3f, -2.35f),
                new Vector3(-2.55f, 2.3f, 2.35f),
                new Vector3(2.55f, 2.3f, 2.35f)
            };
            for (int i = 0; i < posts.Length; i++)
                AddPrimitive(PrimitiveType.Cube, $"Poste_{i + 1}", t, posts[i], Vector3.zero, new Vector3(0.28f, 4.6f, 0.28f), amarillo);
            AddPrimitive(PrimitiveType.Cube, "Techo_Tolva", t, new Vector3(0f, 4.85f, 0f), Vector3.zero, new Vector3(6.2f, 0.35f, 5.8f), techo);
            return go;
        }

        static GameObject CreateFallbackBanda(string name)
        {
            var go = new GameObject(name);
            Transform t = go.transform;
            Material amarillo = GetFallbackMaterial("Metal_Amarillo", new Color(0.88f, 0.67f, 0.11f), 0.45f, 0.50f);
            Material acero = GetFallbackMaterial("Acero_Oscuro", new Color(0.22f, 0.24f, 0.26f), 0.65f, 0.42f);

            AddPrimitive(PrimitiveType.Cube, "Viga_Banda", t, new Vector3(0f, 2.75f, 6.65f), new Vector3(-18.2f, 0f, 0f), new Vector3(0.95f, 0.32f, 14f), amarillo);
            AddPrimitive(PrimitiveType.Cube, "Cinta", t, new Vector3(0f, 2.94f, 6.65f), new Vector3(-18.2f, 0f, 0f), new Vector3(0.75f, 0.08f, 13.8f), acero);
            AddPrimitive(PrimitiveType.Cube, "Pata_Media", t, new Vector3(0f, 1.35f, 6.4f), Vector3.zero, new Vector3(0.9f, 2.7f, 0.22f), acero);
            AddPrimitive(PrimitiveType.Cube, "Pata_Alta", t, new Vector3(0f, 2.35f, 12.2f), Vector3.zero, new Vector3(0.9f, 4.7f, 0.22f), acero);
            return go;
        }

        static GameObject CreateFallbackCobertizo(string name)
        {
            var go = new GameObject(name);
            Transform t = go.transform;
            Material concreto = GetFallbackMaterial("Concreto_Estacion", new Color(0.66f, 0.65f, 0.62f), 0f, 0.20f);
            Material amarillo = GetFallbackMaterial("Metal_Amarillo", new Color(0.88f, 0.67f, 0.11f), 0.45f, 0.50f);
            Material techo = GetFallbackMaterial("Techo_Rojo", new Color(0.56f, 0.16f, 0.13f), 0.35f, 0.40f);

            AddPrimitive(PrimitiveType.Cube, "Losa", t, new Vector3(0f, 0.10f, 0f), Vector3.zero, new Vector3(10.4f, 0.2f, 8.4f), concreto);
            float[] xs = { -4.6f, 0f, 4.6f };
            float[] zs = { -3.6f, 3.6f };
            int idx = 1;
            foreach (float x in xs)
                foreach (float z in zs)
                    AddPrimitive(PrimitiveType.Cube, $"Poste_{idx++}", t, new Vector3(x, 2.3f, z), Vector3.zero, new Vector3(0.24f, 4.6f, 0.24f), amarillo);
            AddPrimitive(PrimitiveType.Cube, "Techo", t, new Vector3(0f, 4.8f, 0f), Vector3.zero, new Vector3(10.8f, 0.32f, 8.8f), techo);
            return go;
        }

        static GameObject AddPrimitive(
            PrimitiveType type,
            string partName,
            Transform parent,
            Vector3 localPos,
            Vector3 localEuler,
            Vector3 localScale,
            Material material)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = partName;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = Quaternion.Euler(localEuler);
            go.transform.localScale = localScale;
            go.isStatic = true;

            if (go.TryGetComponent(out Collider col))
            {
                if (Application.isPlaying) UnityEngine.Object.Destroy(col);
                else UnityEngine.Object.DestroyImmediate(col);
            }

            if (go.TryGetComponent(out Renderer rend) && material != null)
                rend.sharedMaterial = material;

            return go;
        }

        static Material GetFallbackMaterial(string key, Color color, float metallic, float smoothness, bool enableEmission = false)
        {
            if (fallbackMaterials.TryGetValue(key, out Material cached) && cached != null)
                return cached;

            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null)
                shader = Shader.Find("Standard");

            var mat = new Material(shader) { name = key };
            mat.SetColor("_BaseColor", color);
            mat.SetFloat("_Metallic", metallic);
            mat.SetFloat("_Smoothness", smoothness);
            mat.enableInstancing = true;
            if (enableEmission)
            {
                mat.EnableKeyword("_EMISSION");
                mat.SetColor("_EmissionColor", Color.black);
                mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            }

            fallbackMaterials[key] = mat;
            return mat;
        }
    }
}
