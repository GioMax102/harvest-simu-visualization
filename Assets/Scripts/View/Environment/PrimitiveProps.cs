using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace HarvestSim.Visualization
{
    /// <summary>
    /// Constructor de props de entorno utilizando exclusivamente primitivas nativas de Unity
    /// (Cube, Cylinder, Sphere, Capsule, Plane, Quad) sin colliders y compatibles con static batching.
    /// </summary>
    public static class PrimitiveProps
    {
        static readonly Dictionary<string, Material> fallbackMaterials = new Dictionary<string, Material>();

        static Material defaultMetal;
        static Material defaultMadera;
        static Material defaultPintura;
        static Material defaultConcreto;
        static Material defaultPaja;

        /// <summary>
        /// Configura una paleta compartida opcional que usarán los métodos cuando no se pasen materiales explícitos.
        /// Cualquier argumento puede ser null para usar el material Lit generado automáticamente.
        /// </summary>
        public static void ConfigurePalette(
            Material metal = null,
            Material madera = null,
            Material pintura = null,
            Material concreto = null,
            Material paja = null)
        {
            defaultMetal = metal;
            defaultMadera = madera;
            defaultPintura = pintura;
            defaultConcreto = concreto;
            defaultPaja = paja;
        }

        /// <summary>Poste de alumbrado con base, mástil, brazo, luminaria emisiva y luz nocturna.</summary>
        public static GameObject LampPost(
            Transform parent,
            Vector3 pos,
            float height = 7f,
            Material metal = null,
            Material concreto = null,
            float yaw = 0f)
        {
            height = Mathf.Max(2.5f, height);
            Material matMetal = ResolveMetal(metal);
            Material matConc = ResolveConcreto(concreto);
            Material matLamp = GetFallbackMaterial("Luminaria_Emisiva", new Color(0.98f, 0.94f, 0.80f), 0.1f, 0.6f, enableEmission: true);

            GameObject root = CreateRoot("Poste_Luz", parent, pos, yaw, isStatic: true);
            Transform t = root.transform;

            // Pedestal de concreto.
            AddPart(PrimitiveType.Cylinder, "Base_Concreto", t, new Vector3(0f, 0.25f, 0f), Vector3.zero, new Vector3(0.42f, 0.25f, 0.42f), matConc);
            // Mástil metálico.
            float mastH = height - 0.35f;
            AddPart(PrimitiveType.Cylinder, "Mastil", t, new Vector3(0f, 0.35f + mastH * 0.5f, 0f), Vector3.zero, new Vector3(0.14f, mastH * 0.5f, 0.14f), matMetal);
            // Brazo inclinado superior.
            float armLen = 1.45f;
            AddPart(PrimitiveType.Cylinder, "Brazo", t, new Vector3(0f, height - 0.15f, armLen * 0.48f), new Vector3(82f, 0f, 0f), new Vector3(0.08f, armLen * 0.5f, 0.08f), matMetal);
            // Carcasa y difusor luminoso.
            AddPart(PrimitiveType.Cube, "Carcasa", t, new Vector3(0f, height + 0.04f, armLen), Vector3.zero, new Vector3(0.46f, 0.12f, 0.72f), matMetal);
            GameObject bulb = AddPart(PrimitiveType.Cube, "Difusor", t, new Vector3(0f, height - 0.04f, armLen), Vector3.zero, new Vector3(0.38f, 0.06f, 0.60f), matLamp);

            // Luz Spot apuntando al suelo, encendida solo de noche.
            var lightGo = new GameObject("Luz_Poste");
            lightGo.transform.SetParent(t, false);
            lightGo.transform.localPosition = new Vector3(0f, height - 0.12f, armLen);
            lightGo.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);

            var l = lightGo.AddComponent<Light>();
            l.type = LightType.Spot;
            l.color = new Color(1.0f, 0.86f, 0.62f, 1f);
            l.range = height * 3.1f;
            l.spotAngle = 112f;
            l.innerSpotAngle = 55f;
            l.intensity = 0f;
            l.shadows = LightShadows.None;
            l.enabled = false;

            var nl = lightGo.AddComponent<NightLight>();
            nl.light = l;
            nl.emissive = bulb.GetComponent<Renderer>();
            nl.emissionColor = new Color(2.4f, 1.95f, 1.25f, 1f);
            nl.intensityDay = 0f;
            nl.intensityNight = 14f;
            nl.Apply(NightLight.CurrentNight01);

            return root;
        }

        /// <summary>Paca cilíndrica de heno/rastrojo acostada sobre el terreno.</summary>
        public static GameObject HayBale(Transform parent, Vector3 pos, float yaw, Material paja = null)
        {
            Material matPaja = ResolvePaja(paja);
            GameObject root = CreateRoot("Paca_Heno", parent, pos, yaw, isStatic: true);

            const float radius = 0.72f;
            const float length = 1.45f;
            AddPart(
                PrimitiveType.Cylinder,
                "Cuerpo_Paca",
                root.transform,
                new Vector3(0f, radius, 0f),
                new Vector3(0f, 0f, 90f),
                new Vector3(radius * 2f, length * 0.5f, radius * 2f),
                matPaja);

            return root;
        }

        /// <summary>Pirámide apilada de pacas cilíndricas de heno.</summary>
        public static GameObject HayStack(
            Transform parent,
            Vector3 pos,
            int rows,
            float yaw = 0f,
            Material paja = null)
        {
            rows = Mathf.Clamp(rows, 1, 6);
            Material matPaja = ResolvePaja(paja);
            GameObject root = CreateRoot("Pila_Pacas", parent, pos, yaw, isStatic: true);

            const float radius = 0.72f;
            const float diameter = radius * 2f;
            const float spacingZ = diameter * 1.03f;
            const float layerStepY = diameter * 0.866f; // Empaquetado triangular (sqrt(3)/2).
            const float length = 1.45f;

            for (int r = 0; r < rows; r++)
            {
                int cols = rows - r;
                float zStart = -(cols - 1) * spacingZ * 0.5f;
                float y = radius + r * layerStepY;

                for (int c = 0; c < cols; c++)
                {
                    float z = zStart + c * spacingZ;
                    AddPart(
                        PrimitiveType.Cylinder,
                        $"Paca_F{r + 1}_{c + 1}",
                        root.transform,
                        new Vector3(0f, y, z),
                        new Vector3(0f, 0f, 90f),
                        new Vector3(diameter, length * 0.5f, diameter),
                        matPaja);
                }
            }

            return root;
        }

        /// <summary>Letrero sobre postes con tablero (Cube) y texto 3D opcional con TextMeshPro.</summary>
        public static GameObject Sign(
            Transform parent,
            Vector3 pos,
            float yaw,
            string text,
            Material board = null,
            Material madera = null,
            Material metal = null,
            TMP_FontAsset font = null)
        {
            Material matBoard = board != null ? board : ResolvePintura(null);
            Material matPost = madera != null ? madera : ResolveMadera(null);
            Material matFrame = ResolveMetal(metal);

            GameObject root = CreateRoot("Letrero", parent, pos, yaw, isStatic: true);
            Transform t = root.transform;

            // Dos postes de soporte.
            AddPart(PrimitiveType.Cylinder, "Poste_Izq", t, new Vector3(-0.82f, 1.15f, 0f), Vector3.zero, new Vector3(0.11f, 1.15f, 0.11f), matPost);
            AddPart(PrimitiveType.Cylinder, "Poste_Der", t, new Vector3(0.82f, 1.15f, 0f), Vector3.zero, new Vector3(0.11f, 1.15f, 0.11f), matPost);

            // Marco y tablero principal.
            AddPart(PrimitiveType.Cube, "Marco", t, new Vector3(0f, 1.85f, 0f), Vector3.zero, new Vector3(2.28f, 0.98f, 0.08f), matFrame);
            AddPart(PrimitiveType.Cube, "Tablero", t, new Vector3(0f, 1.85f, -0.02f), Vector3.zero, new Vector3(2.14f, 0.84f, 0.07f), matBoard);

            if (!string.IsNullOrWhiteSpace(text))
            {
                var txtGo = new GameObject("Texto_Letrero");
                txtGo.transform.SetParent(t, false);
                txtGo.transform.localPosition = new Vector3(0f, 1.85f, -0.062f);
                txtGo.transform.localRotation = Quaternion.identity;

                var tmp = txtGo.AddComponent<TextMeshPro>();
                if (font != null) tmp.font = font;
                tmp.text = text;
                tmp.fontSize = 3.2f;
                tmp.alignment = TextAlignmentOptions.Center;
                tmp.textWrappingMode = TextWrappingModes.Normal;
                tmp.color = new Color(0.96f, 0.96f, 0.94f, 1f);
                tmp.rectTransform.sizeDelta = new Vector2(1.98f, 0.74f);
            }

            return root;
        }

        /// <summary>Bebedero de concreto/metal con lámina de agua simulada con primitiva Quad.</summary>
        public static GameObject WaterTrough(
            Transform parent,
            Vector3 pos,
            float yaw = 0f,
            Material concreto = null,
            Material metal = null)
        {
            Material matConc = ResolveConcreto(concreto);
            Material matMetal = ResolveMetal(metal);
            Material matAgua = GetFallbackMaterial("Agua_Bebedero", new Color(0.14f, 0.42f, 0.56f), 0.05f, 0.85f);

            GameObject root = CreateRoot("Bebedero", parent, pos, yaw, isStatic: true);
            Transform t = root.transform;

            // Base y paredes del tanque.
            AddPart(PrimitiveType.Cube, "Base", t, new Vector3(0f, 0.09f, 0f), Vector3.zero, new Vector3(2.4f, 0.18f, 1.0f), matConc);
            AddPart(PrimitiveType.Cube, "Pared_Norte", t, new Vector3(0f, 0.42f, 0.44f), Vector3.zero, new Vector3(2.4f, 0.56f, 0.12f), matConc);
            AddPart(PrimitiveType.Cube, "Pared_Sur", t, new Vector3(0f, 0.42f, -0.44f), Vector3.zero, new Vector3(2.4f, 0.56f, 0.12f), matConc);
            AddPart(PrimitiveType.Cube, "Pared_Este", t, new Vector3(1.14f, 0.42f, 0f), Vector3.zero, new Vector3(0.12f, 0.56f, 0.76f), matConc);
            AddPart(PrimitiveType.Cube, "Pared_Oeste", t, new Vector3(-1.14f, 0.42f, 0f), Vector3.zero, new Vector3(0.12f, 0.56f, 0.76f), matConc);

            // Superficie de agua y tubo surtidor metálico.
            AddPart(PrimitiveType.Quad, "Agua", t, new Vector3(0f, 0.56f, 0f), new Vector3(90f, 0f, 0f), new Vector3(2.16f, 0.76f, 1f), matAgua);
            AddPart(PrimitiveType.Cylinder, "Tubo_Surtidor", t, new Vector3(-1.02f, 0.72f, 0f), Vector3.zero, new Vector3(0.07f, 0.25f, 0.07f), matMetal);
            AddPart(PrimitiveType.Cylinder, "Llave", t, new Vector3(-0.88f, 0.90f, 0f), new Vector3(0f, 0f, 90f), new Vector3(0.05f, 0.14f, 0.05f), matMetal);

            return root;
        }

        /// <summary>Poste de cerca de madera con opción de travesaños horizontales.</summary>
        public static GameObject FencePost(
            Transform parent,
            Vector3 pos,
            float yaw = 0f,
            Material madera = null,
            bool withRails = false,
            float railLength = 3.0f)
        {
            Material matMadera = ResolveMadera(madera);
            GameObject root = CreateRoot("Poste_Cerca", parent, pos, yaw, isStatic: true);
            Transform t = root.transform;

            AddPart(PrimitiveType.Cylinder, "Poste", t, new Vector3(0f, 0.70f, 0f), Vector3.zero, new Vector3(0.13f, 0.70f, 0.13f), matMadera);
            AddPart(PrimitiveType.Sphere, "Remate", t, new Vector3(0f, 1.40f, 0f), Vector3.zero, new Vector3(0.13f, 0.08f, 0.13f), matMadera);

            if (withRails && railLength > 0.1f)
            {
                AddPart(PrimitiveType.Cube, "Travesano_Superior", t, new Vector3(railLength * 0.5f, 1.12f, 0f), Vector3.zero, new Vector3(railLength, 0.09f, 0.05f), matMadera);
                AddPart(PrimitiveType.Cube, "Travesano_Inferior", t, new Vector3(railLength * 0.5f, 0.58f, 0f), Vector3.zero, new Vector3(railLength, 0.09f, 0.05f), matMadera);
            }

            return root;
        }

        /// <summary>Estación/bomba de combustible agrícola (base, cuerpo, manguera de cilindros y letrero).</summary>
        public static GameObject FuelPump(
            Transform parent,
            Vector3 pos,
            float yaw,
            Material metal = null,
            Material pintura = null,
            Material concreto = null)
        {
            Material matMetal = ResolveMetal(metal);
            Material matPintura = ResolvePintura(pintura);
            Material matConc = ResolveConcreto(concreto);
            Material matHule = GetFallbackMaterial("Manguera_Hule", new Color(0.12f, 0.12f, 0.13f), 0.05f, 0.25f);
            Material matPantalla = GetFallbackMaterial("Pantalla_Bomba", new Color(0.16f, 0.24f, 0.20f), 0.1f, 0.75f, enableEmission: true);

            GameObject root = CreateRoot("Bomba_Combustible", parent, pos, yaw, isStatic: true);
            Transform t = root.transform;

            // Isla de concreto.
            AddPart(PrimitiveType.Cube, "Base_Isla", t, new Vector3(0f, 0.10f, 0f), Vector3.zero, new Vector3(1.55f, 0.20f, 1.05f), matConc);
            // Cuerpo principal pintado y moldura metálica.
            AddPart(PrimitiveType.Cube, "Cuerpo_Bomba", t, new Vector3(0f, 0.95f, 0f), Vector3.zero, new Vector3(0.86f, 1.50f, 0.58f), matPintura);
            AddPart(PrimitiveType.Cube, "Tapa_Superior", t, new Vector3(0f, 1.76f, 0f), Vector3.zero, new Vector3(0.94f, 0.12f, 0.64f), matMetal);
            // Pantalla frontal.
            AddPart(PrimitiveType.Cube, "Pantalla", t, new Vector3(0f, 1.32f, -0.30f), Vector3.zero, new Vector3(0.56f, 0.34f, 0.04f), matPantalla);

            // Manguera construida con cilindros articulados y pistola.
            AddPart(PrimitiveType.Cylinder, "Manguera_Tramo1", t, new Vector3(0.50f, 1.25f, 0f), new Vector3(0f, 0f, -24f), new Vector3(0.055f, 0.36f, 0.055f), matHule);
            AddPart(PrimitiveType.Cylinder, "Manguera_Tramo2", t, new Vector3(0.62f, 0.76f, 0f), new Vector3(0f, 0f, 10f), new Vector3(0.055f, 0.28f, 0.055f), matHule);
            AddPart(PrimitiveType.Capsule, "Pistola", t, new Vector3(0.52f, 1.06f, -0.10f), new Vector3(18f, 0f, 0f), new Vector3(0.08f, 0.14f, 0.08f), matMetal);

            // Letrero superior de combustible.
            AddPart(PrimitiveType.Cylinder, "Soporte_Letrero", t, new Vector3(0f, 2.02f, 0f), Vector3.zero, new Vector3(0.07f, 0.22f, 0.07f), matMetal);
            AddPart(PrimitiveType.Cube, "Letrero_Diesel", t, new Vector3(0f, 2.34f, 0f), Vector3.zero, new Vector3(1.12f, 0.36f, 0.10f), matPintura);

            return root;
        }

        /// <summary>Tarima (pallet) estándar de madera armada con tablones Cube.</summary>
        public static GameObject Pallet(Transform parent, Vector3 pos, float yaw = 0f, Material madera = null)
        {
            Material matMadera = ResolveMadera(madera);
            GameObject root = CreateRoot("Tarima", parent, pos, yaw, isStatic: true);
            Transform t = root.transform;

            // Tres largueros inferiores.
            float[] runnerX = { -0.52f, 0f, 0.52f };
            for (int i = 0; i < runnerX.Length; i++)
                AddPart(PrimitiveType.Cube, $"Larguero_{i + 1}", t, new Vector3(runnerX[i], 0.055f, 0f), Vector3.zero, new Vector3(0.09f, 0.11f, 1.05f), matMadera);

            // Cinco tablas superiores.
            for (int i = 0; i < 5; i++)
            {
                float z = Mathf.Lerp(-0.44f, 0.44f, i / 4f);
                AddPart(PrimitiveType.Cube, $"Tabla_{i + 1}", t, new Vector3(0f, 0.125f, z), Vector3.zero, new Vector3(1.20f, 0.03f, 0.15f), matMadera);
            }

            return root;
        }

        /// <summary>Barril metálico de 200 L con aros de refuerzo.</summary>
        public static GameObject Barrel(
            Transform parent,
            Vector3 pos,
            Material pintura = null,
            Material metal = null)
        {
            Material matPintura = ResolvePintura(pintura);
            Material matMetal = ResolveMetal(metal);
            GameObject root = CreateRoot("Barril", parent, pos, 0f, isStatic: true);
            Transform t = root.transform;

            AddPart(PrimitiveType.Cylinder, "Cuerpo_Barril", t, new Vector3(0f, 0.46f, 0f), Vector3.zero, new Vector3(0.58f, 0.46f, 0.58f), matPintura);
            AddPart(PrimitiveType.Cylinder, "Aro_Inferior", t, new Vector3(0f, 0.28f, 0f), Vector3.zero, new Vector3(0.61f, 0.025f, 0.61f), matMetal);
            AddPart(PrimitiveType.Cylinder, "Aro_Superior", t, new Vector3(0f, 0.64f, 0f), Vector3.zero, new Vector3(0.61f, 0.025f, 0.61f), matMetal);
            AddPart(PrimitiveType.Cylinder, "Tapon", t, new Vector3(0.14f, 0.93f, 0f), Vector3.zero, new Vector3(0.07f, 0.02f, 0.07f), matMetal);

            return root;
        }

        static GameObject CreateRoot(string objName, Transform parent, Vector3 pos, float yaw, bool isStatic)
        {
            var go = new GameObject(objName);
            if (parent != null)
                go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
            go.isStatic = isStatic;
            return go;
        }

        static GameObject AddPart(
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

            // Quita el collider por requisito de rendimiento y visualización.
            if (go.TryGetComponent(out Collider col))
            {
                if (Application.isPlaying) Object.Destroy(col);
                else Object.DestroyImmediate(col);
            }

            if (go.TryGetComponent(out Renderer rend) && material != null)
                rend.sharedMaterial = material;

            return go;
        }

        static Material ResolveMetal(Material m) =>
            m != null ? m : (defaultMetal != null ? defaultMetal : GetFallbackMaterial("Metal", new Color(0.42f, 0.45f, 0.48f), 0.78f, 0.55f));

        static Material ResolveMadera(Material m) =>
            m != null ? m : (defaultMadera != null ? defaultMadera : GetFallbackMaterial("Madera", new Color(0.46f, 0.31f, 0.18f), 0.0f, 0.22f));

        static Material ResolvePintura(Material m) =>
            m != null ? m : (defaultPintura != null ? defaultPintura : GetFallbackMaterial("Pintura", new Color(0.76f, 0.20f, 0.14f), 0.2f, 0.45f));

        static Material ResolveConcreto(Material m) =>
            m != null ? m : (defaultConcreto != null ? defaultConcreto : GetFallbackMaterial("Concreto", new Color(0.62f, 0.61f, 0.58f), 0.0f, 0.18f));

        static Material ResolvePaja(Material m) =>
            m != null ? m : (defaultPaja != null ? defaultPaja : GetFallbackMaterial("Paja", new Color(0.79f, 0.66f, 0.34f), 0.0f, 0.12f));

        static Material GetFallbackMaterial(string key, Color color, float metallic, float smoothness, bool enableEmission = false)
        {
            if (fallbackMaterials.TryGetValue(key, out Material cached) && cached != null)
                return cached;

            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null)
                shader = Shader.Find("Standard");

            var mat = new Material(shader) { name = $"PropLit_{key}" };
            mat.SetColor("_BaseColor", color);
            mat.SetFloat("_Metallic", metallic);
            mat.SetFloat("_Smoothness", smoothness);
            if (enableEmission)
            {
                mat.EnableKeyword("_EMISSION");
                mat.SetColor("_EmissionColor", Color.black);
            }

            fallbackMaterials[key] = mat;
            return mat;
        }
    }
}
