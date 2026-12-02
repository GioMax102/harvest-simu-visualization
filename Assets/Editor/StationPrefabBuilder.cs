using System;
using System.Collections.Generic;
using System.IO;
using HarvestSim.Visualization;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.ProBuilder;
using UnityEngine.ProBuilder.MeshOperations;
using PbEditorMeshUtility = UnityEditor.ProBuilder.EditorMeshUtility;
using PbMath = UnityEngine.ProBuilder.Math;

/// <summary>
/// Generador en el editor de los materiales URP, mapa normal de lámina corrugada, prefabs ProBuilder
/// de la estación de trabajo agrícola y el ScriptableObject StationKit.
/// Se mantiene en el espacio de nombres global para permitir su ejecución directa en modo batch:
///   Unity -batchmode -quit -projectPath . -executeMethod StationPrefabBuilder.Build
/// Es idempotente: volver a ejecutarlo reemplaza/actualiza todos los assets manteniendo sus referencias.
/// </summary>
public static class StationPrefabBuilder
{
    public const string PrefabsFolder = "Assets/Prefabs/Station";
    public const string MaterialsFolder = "Assets/Art/Materials/Station";
    public const string GeneratedFolder = "Assets/Art/Generated/Station";
    public const string KitAssetPath = "Assets/Art/StationKit.asset";

    const string ConcreteDiffPath = "Assets/Art/Environment/Textures/concrete_floor_02_diff_1k.jpg";
    const string ConcreteNormalPath = "Assets/Art/Environment/Textures/concrete_floor_02_nor_gl_1k.jpg";
    const string CorrugatedPngPath = GeneratedFolder + "/Lamina_Corrugada_Normal.png";
    const string FontPath = "Assets/TextMesh Pro/Resources/Fonts & Materials/LiberationSans SDF.asset";

    sealed class StationMaterials
    {
        public Material LaminaNave;
        public Material TechoRojo;
        public Material ConcretoEstacion;
        public Material MetalAmarillo;
        public Material VidrioOscuro;
        public Material MaderaPuerta;
        public Material AceroOscuro;
    }

    [MenuItem("Harvest Sim/Generar estación (ProBuilder)")]
    public static void Build()
    {
        EnsureDirectories();
        AssetDatabase.Refresh();

        Texture2D corrugatedNormal = BuildCorrugatedNormalPng();
        StationMaterials mats = BuildMaterials(corrugatedNormal);
        TMP_FontAsset font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontPath);

        GameObject navePrefab = BuildAndSavePrefab("Nave_Almacen", root => PopulateNave(root, mats));
        GameObject oficinaPrefab = BuildAndSavePrefab("Oficina", root => PopulateOficina(root, mats, font));
        GameObject basculaPrefab = BuildAndSavePrefab("Bascula", root => PopulateBascula(root, mats));
        GameObject tolvaPrefab = BuildAndSavePrefab("Tolva_Recepcion", root => PopulateTolva(root, mats));
        GameObject bandaPrefab = BuildAndSavePrefab("Banda_Transportadora", root => PopulateBanda(root, mats));
        GameObject cobertizoPrefab = BuildAndSavePrefab("Cobertizo_Maquinaria", root => PopulateCobertizo(root, mats));

        StationKit kit = SaveStationKit(
            navePrefab,
            oficinaPrefab,
            basculaPrefab,
            tolvaPrefab,
            bandaPrefab,
            cobertizoPrefab,
            mats.VidrioOscuro);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        Debug.Log(
            $"[StationPrefabBuilder] Estación generada correctamente:\n" +
            $"  - Normal corrugado: {CorrugatedPngPath}\n" +
            $"  - Materiales ({MaterialsFolder}): Lamina_Nave, Techo_Rojo, Concreto_Estacion, Metal_Amarillo, Vidrio_Oscuro, Madera_Puerta, Acero_Oscuro\n" +
            $"  - Prefabs ({PrefabsFolder}): Nave_Almacen, Oficina, Bascula, Tolva_Recepcion, Banda_Transportadora, Cobertizo_Maquinaria\n" +
            $"  - Kit: {KitAssetPath} ({(kit != null ? "OK" : "ERROR")})");
    }

    static void EnsureDirectories()
    {
        Directory.CreateDirectory(PrefabsFolder);
        Directory.CreateDirectory(MaterialsFolder);
        Directory.CreateDirectory(GeneratedFolder);
        Directory.CreateDirectory("Assets/Art");
    }

    // =========================================================================
    // Textura procedural y materiales URP Lit
    // =========================================================================

    static Texture2D BuildCorrugatedNormalPng()
    {
        const int width = 256;
        const int height = 64;
        const float cycles = 8f;
        const float slopeStrength = 0.65f;

        var tex = new Texture2D(width, height, TextureFormat.RGBA32, false, true);
        var pixels = new Color32[width * height];

        for (int x = 0; x < width; x++)
        {
            float phase = (x / (float)width) * cycles * Mathf.PI * 2f;
            float dx = Mathf.Cos(phase) * slopeStrength;
            Vector3 n = new Vector3(dx, 0f, 1f).normalized;
            byte r = (byte)Mathf.Clamp(Mathf.RoundToInt((n.x * 0.5f + 0.5f) * 255f), 0, 255);
            byte g = (byte)Mathf.Clamp(Mathf.RoundToInt((n.y * 0.5f + 0.5f) * 255f), 0, 255);
            byte b = (byte)Mathf.Clamp(Mathf.RoundToInt((n.z * 0.5f + 0.5f) * 255f), 0, 255);
            var c = new Color32(r, g, b, 255);
            for (int y = 0; y < height; y++)
                pixels[y * width + x] = c;
        }

        tex.SetPixels32(pixels);
        tex.Apply(false, false);

        byte[] pngBytes = ImageConversion.EncodeToPNG(tex);
        UnityEngine.Object.DestroyImmediate(tex);

        File.WriteAllBytes(CorrugatedPngPath, pngBytes);
        AssetDatabase.ImportAsset(CorrugatedPngPath, ImportAssetOptions.ForceUpdate);

        if (AssetImporter.GetAtPath(CorrugatedPngPath) is TextureImporter importer)
        {
            importer.textureType = TextureImporterType.NormalMap;
            importer.wrapMode = TextureWrapMode.Repeat;
            importer.filterMode = FilterMode.Trilinear;
            importer.anisoLevel = 8;
            importer.mipmapEnabled = true;
            importer.SaveAndReimport();
        }

        return AssetDatabase.LoadAssetAtPath<Texture2D>(CorrugatedPngPath);
    }

    static StationMaterials BuildMaterials(Texture2D corrugatedNormal)
    {
        var mats = new StationMaterials();

        // 1. Lamina_Nave: lámina metálica pintada con mapa normal corrugado.
        mats.LaminaNave = CreateOrUpdateLit(
            "Lamina_Nave",
            new Color(0.79f, 0.81f, 0.83f, 1f),
            metallic: 0.55f,
            smoothness: 0.46f,
            normalMap: corrugatedNormal,
            normalScale: 0.85f,
            tiling: new Vector2(0.8f, 0.8f));

        // 2. Techo_Rojo: lámina acanalada roja agrícola.
        mats.TechoRojo = CreateOrUpdateLit(
            "Techo_Rojo",
            new Color(0.56f, 0.16f, 0.13f, 1f),
            metallic: 0.35f,
            smoothness: 0.42f,
            normalMap: corrugatedNormal,
            normalScale: 0.75f,
            tiling: new Vector2(1.0f, 1.0f));

        // 3. Concreto_Estacion: concreto usando las texturas 1k existentes en el proyecto.
        Texture2D concreteDiff = AssetDatabase.LoadAssetAtPath<Texture2D>(ConcreteDiffPath);
        Texture2D concreteNormal = AssetDatabase.LoadAssetAtPath<Texture2D>(ConcreteNormalPath);
        mats.ConcretoEstacion = CreateOrUpdateLit(
            "Concreto_Estacion",
            new Color(0.88f, 0.87f, 0.84f, 1f),
            metallic: 0f,
            smoothness: 0.22f,
            baseMap: concreteDiff,
            normalMap: concreteNormal,
            normalScale: 1.0f,
            tiling: new Vector2(0.25f, 0.25f));

        // 4. Metal_Amarillo: estructura/seguridad industrial.
        mats.MetalAmarillo = CreateOrUpdateLit(
            "Metal_Amarillo",
            new Color(0.88f, 0.67f, 0.11f, 1f),
            metallic: 0.45f,
            smoothness: 0.52f);

        // 5. Vidrio_Oscuro: emisión cálida controlada de noche (en negro de día, _EMISSION activa).
        mats.VidrioOscuro = CreateOrUpdateLit(
            "Vidrio_Oscuro",
            new Color(0.08f, 0.13f, 0.17f, 1f),
            metallic: 0.15f,
            smoothness: 0.88f,
            enableEmission: true);

        // 6. Madera_Puerta: madera cálida para puertas y marcos.
        mats.MaderaPuerta = CreateOrUpdateLit(
            "Madera_Puerta",
            new Color(0.42f, 0.26f, 0.14f, 1f),
            metallic: 0f,
            smoothness: 0.24f);

        // 7. Acero_Oscuro: herrajes, marcos, rejilla y banda (nunca se usa en ventanas).
        mats.AceroOscuro = CreateOrUpdateLit(
            "Acero_Oscuro",
            new Color(0.21f, 0.23f, 0.26f, 1f),
            metallic: 0.68f,
            smoothness: 0.44f);

        return mats;
    }

    static Material CreateOrUpdateLit(
        string matName,
        Color baseColor,
        float metallic,
        float smoothness,
        Texture2D baseMap = null,
        Texture2D normalMap = null,
        float normalScale = 1f,
        Vector2? tiling = null,
        bool enableEmission = false)
    {
        string path = $"{MaterialsFolder}/{matName}.mat";
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null)
            throw new InvalidOperationException("No se encontró el shader 'Universal Render Pipeline/Lit'.");

        Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat == null)
        {
            mat = new Material(shader) { name = matName };
            AssetDatabase.CreateAsset(mat, path);
        }
        else if (mat.shader != shader)
        {
            mat.shader = shader;
        }

        mat.SetColor("_BaseColor", baseColor);
        mat.SetFloat("_Metallic", metallic);
        mat.SetFloat("_Smoothness", smoothness);
        mat.SetTexture("_BaseMap", baseMap);

        Vector2 scale = tiling ?? Vector2.one;
        mat.SetTextureScale("_BaseMap", scale);
        mat.SetTextureOffset("_BaseMap", Vector2.zero);

        if (normalMap != null)
        {
            mat.SetTexture("_BumpMap", normalMap);
            mat.SetTextureScale("_BumpMap", scale);
            mat.SetFloat("_BumpScale", normalScale);
            mat.EnableKeyword("_NORMALMAP");
        }
        else
        {
            mat.SetTexture("_BumpMap", null);
            mat.DisableKeyword("_NORMALMAP");
        }

        if (enableEmission)
        {
            mat.EnableKeyword("_EMISSION");
            mat.SetColor("_EmissionColor", Color.black);
            mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
        }
        else
        {
            mat.DisableKeyword("_EMISSION");
            mat.SetColor("_EmissionColor", Color.black);
        }

        mat.enableInstancing = true;
        EditorUtility.SetDirty(mat);
        return mat;
    }

    // =========================================================================
    // Prefab 1: Nave_Almacen.prefab (14 m X x 24 m Z, muros 6 m, techo a dos aguas)
    // =========================================================================

    static void PopulateNave(Transform root, StationMaterials mats)
    {
        const float widthX = 14f;
        const float lengthZ = 24f;
        const float wallH = 6f;
        const float slabH = 0.28f;
        const float wallT = 0.34f;

        // Losa de concreto del piso.
        MakeCube("Losa_Concreto", root, new Vector3(0f, slabH * 0.5f, 0f), new Vector3(widthX + 1.0f, slabH, lengthZ + 1.0f), mats.ConcretoEstacion);

        // Muro frontal (+X) con portón grande mediante ShapeGenerator.GenerateDoor (abertura de 7.0 m x 4.6 m).
        ProBuilderMesh frontDoorWall = ShapeGenerator.GenerateDoor(
            PivotLocation.Center,
            totalWidth: lengthZ,
            totalHeight: wallH,
            ledgeHeight: 1.4f,
            legWidth: 8.5f,
            depth: wallT);
        SetupPb(frontDoorWall, "Muro_Frontal_Porton", root, new Vector3(widthX * 0.5f - wallT * 0.5f, slabH + wallH * 0.5f, 0f), Quaternion.Euler(0f, 90f, 0f), mats.LaminaNave);
        // Caras interiores del marco del portón pintadas de amarillo de seguridad.
        var doorTrimFaces = SelectFaces(frontDoorWall, n => Mathf.Abs(n.x) > 0.85f || n.y < -0.85f);
        if (doorTrimFaces.Count > 0)
            frontDoorWall.SetMaterial(doorTrimFaces, mats.MetalAmarillo);
        FinalizePb(frontDoorWall);

        // Cortina enrollable recogida arriba del portón y fondo oscuro interior para dar profundidad.
        MakeCube("Cortina_Porton", root, new Vector3(widthX * 0.5f - 0.05f, slabH + 4.45f, 0f), new Vector3(0.45f, 0.42f, 7.3f), mats.AceroOscuro);
        MakeCube("Fondo_Interior", root, new Vector3(widthX * 0.5f - 1.15f, slabH + 2.3f, 0f), new Vector3(0.20f, 4.6f, 7.6f), mats.AceroOscuro);

        // Bolardos de protección junto al portón (cilindros ProBuilder).
        MakeCylinder("Bolardo_Izq", root, new Vector3(widthX * 0.5f + 0.42f, slabH + 0.55f, -3.9f), Quaternion.identity, 12, 0.14f, 1.1f, mats.MetalAmarillo);
        MakeCylinder("Bolardo_Der", root, new Vector3(widthX * 0.5f + 0.42f, slabH + 0.55f, 3.9f), Quaternion.identity, 12, 0.14f, 1.1f, mats.MetalAmarillo);

        // Muro trasero (-X) y muros hastiales (±Z).
        MakeCube("Muro_Trasero", root, new Vector3(-widthX * 0.5f + wallT * 0.5f, slabH + wallH * 0.5f, 0f), new Vector3(wallT, wallH, lengthZ), mats.LaminaNave);
        MakeCube("Muro_Hastial_Norte", root, new Vector3(0f, slabH + wallH * 0.5f, lengthZ * 0.5f - wallT * 0.5f), new Vector3(widthX, wallH, wallT), mats.LaminaNave);

        // Columnas metálicas en las 4 esquinas para sellar las aristas exteriores de GenerateDoor.
        float cx = widthX * 0.5f - wallT * 0.5f;
        float cz = lengthZ * 0.5f - wallT * 0.5f;
        MakeCube("Esquina_NE", root, new Vector3(cx, slabH + wallH * 0.5f, cz), new Vector3(0.42f, wallH, 0.42f), mats.AceroOscuro);
        MakeCube("Esquina_SE", root, new Vector3(cx, slabH + wallH * 0.5f, -cz), new Vector3(0.42f, wallH, 0.42f), mats.AceroOscuro);
        MakeCube("Esquina_NO", root, new Vector3(-cx, slabH + wallH * 0.5f, cz), new Vector3(0.42f, wallH, 0.42f), mats.AceroOscuro);
        MakeCube("Esquina_SO", root, new Vector3(-cx, slabH + wallH * 0.5f, -cz), new Vector3(0.42f, wallH, 0.42f), mats.AceroOscuro);

        // Muro hastial sur (-Z) con puerta peatonal de acceso hacia la oficina.
        ProBuilderMesh southGableWall = ShapeGenerator.GenerateDoor(
            PivotLocation.Center,
            totalWidth: widthX - wallT * 2f,
            totalHeight: wallH,
            ledgeHeight: 3.65f,
            legWidth: 5.95f,
            depth: wallT);
        SetupPb(southGableWall, "Muro_Hastial_Sur", root, new Vector3(0f, slabH + wallH * 0.5f, -lengthZ * 0.5f + wallT * 0.5f), Quaternion.identity, mats.LaminaNave);
        FinalizePb(southGableWall);
        MakeCube("Puerta_Lateral_Madera", root, new Vector3(0f, slabH + 1.15f, -lengthZ * 0.5f + wallT * 0.5f), new Vector3(1.32f, 2.30f, 0.12f), mats.MaderaPuerta);

        // Zoclo perimetral de concreto en muros exteriores.
        MakeCube("Zoclo_Trasero", root, new Vector3(-widthX * 0.5f - 0.04f, slabH + 0.55f, 0f), new Vector3(0.14f, 1.1f, lengthZ + 0.12f), mats.ConcretoEstacion);
        MakeCube("Zoclo_Norte", root, new Vector3(0f, slabH + 0.55f, lengthZ * 0.5f + 0.04f), new Vector3(widthX + 0.12f, 1.1f, 0.14f), mats.ConcretoEstacion);

        // Techo a dos aguas con GeneratePrism (cumbrera a lo largo de Z) y materiales por cara.
        const float roofH = 3.1f;
        ProBuilderMesh roof = ShapeGenerator.GeneratePrism(PivotLocation.Center, new Vector3(widthX + 1.2f, roofH, lengthZ + 1.1f));
        SetupPb(roof, "Techo_Dos_Aguas", root, new Vector3(0f, slabH + wallH + roofH * 0.5f, 0f), Quaternion.identity, mats.LaminaNave);
        var roofSlopes = SelectFaces(roof, n => n.y > 0.15f);
        var roofBottom = SelectFaces(roof, n => n.y < -0.85f);
        if (roofSlopes.Count > 0) roof.SetMaterial(roofSlopes, mats.TechoRojo);
        if (roofBottom.Count > 0) roof.SetMaterial(roofBottom, mats.AceroOscuro);
        FinalizePb(roof);

        // Ventilador / caballete de cumbrera extruido con ExtrudeElements.Extrude.
        ProBuilderMesh ridge = ShapeGenerator.GenerateCube(PivotLocation.Center, new Vector3(1.1f, 0.24f, lengthZ * 0.72f));
        SetupPb(ridge, "Caballete_Cumbrera", root, new Vector3(0f, slabH + wallH + roofH + 0.05f, 0f), Quaternion.identity, mats.AceroOscuro);
        var ridgeTop = SelectFaces(ridge, n => n.y > 0.85f);
        Face[] ridgeSides = ExtrudeElements.Extrude(ridge, ridgeTop, ExtrudeMethod.FaceNormal, 0.36f);
        if (ridgeTop.Count > 0) ridge.SetMaterial(ridgeTop, mats.TechoRojo);
        if (ridgeSides != null && ridgeSides.Length > 0) ridge.SetMaterial(ridgeSides, mats.LaminaNave);
        FinalizePb(ridge);

        // Franja de ventanas altas (clerestory) a lo largo de ambos muros largos (+X y -X).
        // Los paneles de Vidrio_Oscuro son GameObjects separados para que NightLight ilumine solo los cristales.
        float windowY = slabH + wallH - 0.72f;
        for (int side = -1; side <= 1; side += 2)
        {
            float xFrame = side * (widthX * 0.5f + 0.03f);
            float xGlass = side * (widthX * 0.5f + 0.06f);
            string tag = side > 0 ? "Frente" : "Atras";

            MakeCube($"Marco_Ventana_Alta_{tag}_Inf", root, new Vector3(xFrame, windowY - 0.42f, 0f), new Vector3(0.14f, 0.09f, lengthZ - 2.4f), mats.AceroOscuro);
            MakeCube($"Marco_Ventana_Alta_{tag}_Sup", root, new Vector3(xFrame, windowY + 0.42f, 0f), new Vector3(0.14f, 0.09f, lengthZ - 2.4f), mats.AceroOscuro);

            // Seis tramos de ventana con parteluces entre contrafuertes.
            for (int i = 0; i < 5; i++)
            {
                float zCenter = -8.8f + i * 4.4f;
                MakeCube($"Ventana_Alta_{tag}_{i + 1}", root, new Vector3(xGlass, windowY, zCenter), new Vector3(0.06f, 0.74f, 3.65f), mats.VidrioOscuro);
            }
        }

        // Contrafuertes estructurales extruidos (base de concreto + columna metálica) a lo largo de ambos muros largos.
        for (int side = -1; side <= 1; side += 2)
        {
            string tag = side > 0 ? "Frente" : "Atras";
            for (int i = 0; i < 6; i++)
            {
                float z = -11.0f + i * 4.4f;
                // Evita invadir el vano del portón frontal (z ∈ [-3.5, +3.5]).
                if (side > 0 && Mathf.Abs(z) < 3.6f)
                    continue;

                ProBuilderMesh buttress = ShapeGenerator.GenerateCube(PivotLocation.Center, new Vector3(0.56f, 1.1f, 0.44f));
                SetupPb(buttress, $"Contrafuerte_{tag}_{i + 1}", root, new Vector3(side * (widthX * 0.5f + 0.24f), slabH + 0.55f, z), Quaternion.identity, mats.ConcretoEstacion);
                var topFaces = SelectFaces(buttress, n => n.y > 0.85f);
                Face[] shaftSides = ExtrudeElements.Extrude(buttress, topFaces, ExtrudeMethod.FaceNormal, wallH - 1.15f);
                if (shaftSides != null && shaftSides.Length > 0) buttress.SetMaterial(shaftSides, mats.MetalAmarillo);
                if (topFaces.Count > 0) buttress.SetMaterial(topFaces, mats.AceroOscuro);
                FinalizePb(buttress);
            }
        }
    }

    // =========================================================================
    // Prefab 2: Oficina.prefab (6 x 4 x 3 m, puerta, ventana, techito volado, escalones, letrero)
    // =========================================================================

    static void PopulateOficina(Transform root, StationMaterials mats, TMP_FontAsset font)
    {
        const float widthX = 6f;
        const float depthZ = 4f;
        const float wallH = 3f;
        const float baseH = 0.45f;
        const float wallT = 0.22f;

        // Plataforma elevada de concreto.
        MakeCube("Base_Concreto", root, new Vector3(0f, baseH * 0.5f, 0f), new Vector3(widthX + 0.6f, baseH, depthZ + 0.6f), mats.ConcretoEstacion);

        // Muro frontal (-Z) con abertura de puerta usando GenerateDoor (encajado entre los muros laterales).
        ProBuilderMesh frontWall = ShapeGenerator.GenerateDoor(
            PivotLocation.Center,
            totalWidth: widthX - wallT * 2f,
            totalHeight: wallH,
            ledgeHeight: 0.78f,
            legWidth: 2.16f,
            depth: wallT);
        SetupPb(frontWall, "Muro_Frontal_Puerta", root, new Vector3(0f, baseH + wallH * 0.5f, -depthZ * 0.5f + wallT * 0.5f), Quaternion.identity, mats.LaminaNave);
        var frameFaces = SelectFaces(frontWall, n => Mathf.Abs(n.x) > 0.85f || n.y < -0.85f);
        if (frameFaces.Count > 0) frontWall.SetMaterial(frameFaces, mats.AceroOscuro);
        FinalizePb(frontWall);

        // Hoja de puerta de madera + manija metálica.
        MakeCube("Hoja_Puerta", root, new Vector3(0f, baseH + 1.11f, -depthZ * 0.5f + wallT * 0.5f), new Vector3(1.18f, 2.20f, 0.08f), mats.MaderaPuerta);
        MakeCube("Manija_Puerta", root, new Vector3(0.44f, baseH + 1.05f, -depthZ * 0.5f - 0.03f), new Vector3(0.14f, 0.04f, 0.08f), mats.MetalAmarillo);

        // Muros trasero y laterales (cubren las aristas exteriores de GenerateDoor).
        MakeCube("Muro_Trasero", root, new Vector3(0f, baseH + wallH * 0.5f, depthZ * 0.5f - wallT * 0.5f), new Vector3(widthX, wallH, wallT), mats.LaminaNave);
        MakeCube("Muro_Oeste", root, new Vector3(-widthX * 0.5f + wallT * 0.5f, baseH + wallH * 0.5f, 0f), new Vector3(wallT, wallH, depthZ), mats.LaminaNave);
        MakeCube("Muro_Este", root, new Vector3(widthX * 0.5f - wallT * 0.5f, baseH + wallH * 0.5f, 0f), new Vector3(wallT, wallH, depthZ), mats.LaminaNave);

        // Ventanas (frontal derecha, frontal izquierda y laterales) con marco extruido y cristal Vidrio_Oscuro.
        AddWindowAssembly("Ventana_Frente_Der", root, new Vector3(1.85f, baseH + 1.65f, -depthZ * 0.5f - 0.02f), Quaternion.identity, 1.45f, 1.12f, mats);
        AddWindowAssembly("Ventana_Frente_Izq", root, new Vector3(-1.85f, baseH + 1.65f, -depthZ * 0.5f - 0.02f), Quaternion.identity, 1.25f, 1.12f, mats);
        AddWindowAssembly("Ventana_Oeste", root, new Vector3(-widthX * 0.5f - 0.02f, baseH + 1.65f, 0f), Quaternion.Euler(0f, 90f, 0f), 1.65f, 1.12f, mats);
        AddWindowAssembly("Ventana_Este", root, new Vector3(widthX * 0.5f + 0.02f, baseH + 1.65f, 0f), Quaternion.Euler(0f, -90f, 0f), 1.65f, 1.12f, mats);

        // Techo principal a dos aguas (GeneratePrism girado 90° para que la cumbrera corra a lo largo de X).
        const float roofH = 0.95f;
        ProBuilderMesh roof = ShapeGenerator.GeneratePrism(PivotLocation.Center, new Vector3(depthZ + 0.9f, roofH, widthX + 0.8f));
        SetupPb(roof, "Techo_Oficina", root, new Vector3(0f, baseH + wallH + roofH * 0.5f, 0f), Quaternion.Euler(0f, 90f, 0f), mats.LaminaNave);
        var roofSlopes = SelectFaces(roof, n => n.y > 0.15f);
        var roofBottom = SelectFaces(roof, n => n.y < -0.85f);
        if (roofSlopes.Count > 0) roof.SetMaterial(roofSlopes, mats.TechoRojo);
        if (roofBottom.Count > 0) roof.SetMaterial(roofBottom, mats.AceroOscuro);
        FinalizePb(roof);

        // Techito volado sobre la puerta de entrada con cenefa extruida (inclinado hacia -Z para escurrir agua).
        ProBuilderMesh canopy = ShapeGenerator.GenerateCube(PivotLocation.Center, new Vector3(2.4f, 0.12f, 1.25f));
        SetupPb(canopy, "Techito_Volado", root, new Vector3(0f, baseH + 2.55f, -depthZ * 0.5f - 0.62f), Quaternion.Euler(-7f, 0f, 0f), mats.TechoRojo);
        var frontFace = SelectFaces(canopy, n => n.z < -0.85f);
        Face[] lipFaces = ExtrudeElements.Extrude(canopy, frontFace, ExtrudeMethod.FaceNormal, 0.12f);
        if (lipFaces != null && lipFaces.Length > 0) canopy.SetMaterial(lipFaces, mats.MetalAmarillo);
        if (frontFace.Count > 0) canopy.SetMaterial(frontFace, mats.MetalAmarillo);
        FinalizePb(canopy);

        // Mensulas / soportes diagonales del techito volado.
        MakeCube("Soporte_Volado_Izq", root, new Vector3(-0.98f, baseH + 2.28f, -depthZ * 0.5f - 0.45f), new Vector3(0.08f, 0.08f, 0.95f), mats.AceroOscuro, Quaternion.Euler(32f, 0f, 0f));
        MakeCube("Soporte_Volado_Der", root, new Vector3(0.98f, baseH + 2.28f, -depthZ * 0.5f - 0.45f), new Vector3(0.08f, 0.08f, 0.95f), mats.AceroOscuro, Quaternion.Euler(32f, 0f, 0f));

        // Escalones de acceso frente a la puerta usando ShapeGenerator.GenerateStair (suben hacia +Z).
        ProBuilderMesh stairs = ShapeGenerator.GenerateStair(PivotLocation.Center, new Vector3(1.55f, baseH, 0.96f), 3, true);
        SetupPb(stairs, "Escalones_Entrada", root, new Vector3(0f, baseH * 0.5f, -depthZ * 0.5f - 0.30f - 0.48f), Quaternion.identity, mats.ConcretoEstacion);
        FinalizePb(stairs);

        // Letrero de oficina montado sobre el alero frontal.
        MakeCube("Marco_Letrero_Oficina", root, new Vector3(0f, baseH + wallH + 0.28f, -depthZ * 0.5f - 0.44f), new Vector3(2.35f, 0.56f, 0.09f), mats.MetalAmarillo);
        MakeCube("Tablero_Letrero_Oficina", root, new Vector3(0f, baseH + wallH + 0.28f, -depthZ * 0.5f - 0.47f), new Vector3(2.20f, 0.44f, 0.07f), mats.MaderaPuerta);

        var labelGo = new GameObject("Texto_Oficina");
        labelGo.transform.SetParent(root, false);
        labelGo.transform.localPosition = new Vector3(0f, baseH + wallH + 0.28f, -depthZ * 0.5f - 0.515f);
        labelGo.transform.localRotation = Quaternion.identity;
        var tmp = labelGo.AddComponent<TextMeshPro>();
        if (font != null) tmp.font = font;
        tmp.text = "OFICINA · RECEPCIÓN";
        tmp.fontSize = 1.9f;
        tmp.alignment = TextAlignmentOptions.Center;
        tmp.color = new Color(0.97f, 0.96f, 0.92f, 1f);
        tmp.rectTransform.sizeDelta = new Vector2(2.12f, 0.40f);
    }

    static void AddWindowAssembly(
        string name,
        Transform parent,
        Vector3 localPos,
        Quaternion localRot,
        float width,
        float height,
        StationMaterials mats)
    {
        var group = new GameObject(name);
        group.transform.SetParent(parent, false);
        group.transform.localPosition = localPos;
        group.transform.localRotation = localRot;

        // Marco exterior extruido.
        ProBuilderMesh frame = ShapeGenerator.GenerateCube(PivotLocation.Center, new Vector3(width + 0.14f, height + 0.14f, 0.08f));
        SetupPb(frame, "Marco", group.transform, Vector3.zero, Quaternion.identity, mats.AceroOscuro);
        FinalizePb(frame);

        // Panel de vidrio separado con material Vidrio_Oscuro para emisión nocturna limpia.
        MakeCube("Vidrio", group.transform, new Vector3(0f, 0f, -0.025f), new Vector3(width, height, 0.05f), mats.VidrioOscuro);
        // Parteluz central vertical.
        MakeCube("Parteluz", group.transform, new Vector3(0f, 0f, -0.055f), new Vector3(0.05f, height, 0.03f), mats.AceroOscuro);
    }

    // =========================================================================
    // Prefab 3: Bascula.prefab (18 x 3.5 m, rampas en extremos, caseta de control)
    // =========================================================================

    static void PopulateBascula(Transform root, StationMaterials mats)
    {
        const float deckLen = 14.0f;
        const float deckWidth = 3.5f;
        const float deckH = 0.42f;
        const float rampLen = 2.0f; // 14 + 2 + 2 = 18 m totales

        // Losa central de la báscula (concreto arriba + acero lateral).
        ProBuilderMesh deck = ShapeGenerator.GenerateCube(PivotLocation.Center, new Vector3(deckLen, deckH, deckWidth));
        SetupPb(deck, "Losa_Bascula", root, new Vector3(0f, deckH * 0.5f, 0f), Quaternion.identity, mats.ConcretoEstacion);
        var sideFaces = SelectFaces(deck, n => Mathf.Abs(n.z) > 0.85f);
        if (sideFaces.Count > 0) deck.SetMaterial(sideFaces, mats.AceroOscuro);
        FinalizePb(deck);

        // Placas metálicas de rodamiento sobre la losa.
        MakeCube("Riel_Rodamiento_Norte", root, new Vector3(0f, deckH + 0.015f, 0.88f), new Vector3(deckLen - 0.4f, 0.03f, 0.72f), mats.AceroOscuro);
        MakeCube("Riel_Rodamiento_Sur", root, new Vector3(0f, deckH + 0.015f, -0.88f), new Vector3(deckLen - 0.4f, 0.03f, 0.72f), mats.AceroOscuro);

        // Bordillos amarillos de seguridad a lo largo de los costados.
        MakeCube("Bordillo_Norte", root, new Vector3(0f, deckH + 0.09f, deckWidth * 0.5f - 0.08f), new Vector3(deckLen, 0.18f, 0.16f), mats.MetalAmarillo);
        MakeCube("Bordillo_Sur", root, new Vector3(0f, deckH + 0.09f, -deckWidth * 0.5f + 0.08f), new Vector3(deckLen, 0.18f, 0.16f), mats.MetalAmarillo);

        // Rampas inclinadas en ambos extremos (Oeste y Este) a partir de GeneratePrism con cumbrera desplazada al borde de la losa.
        BuildScaleRamp("Rampa_Oeste", root, new Vector3(-(deckLen * 0.5f + rampLen * 0.5f), deckH * 0.5f, 0f), rampLen, deckH, deckWidth, slopeTowardPositiveX: true, mats.ConcretoEstacion);
        BuildScaleRamp("Rampa_Este", root, new Vector3(deckLen * 0.5f + rampLen * 0.5f, deckH * 0.5f, 0f), rampLen, deckH, deckWidth, slopeTowardPositiveX: false, mats.ConcretoEstacion);

        // Cuatro bolardos guía en las esquinas de entrada/salida.
        float bx = deckLen * 0.5f + rampLen - 0.25f;
        float bz = deckWidth * 0.5f + 0.22f;
        MakeCylinder("Guia_NO", root, new Vector3(-bx, 0.45f, bz), Quaternion.identity, 10, 0.09f, 0.9f, mats.MetalAmarillo);
        MakeCylinder("Guia_SO", root, new Vector3(-bx, 0.45f, -bz), Quaternion.identity, 10, 0.09f, 0.9f, mats.MetalAmarillo);
        MakeCylinder("Guia_NE", root, new Vector3(bx, 0.45f, bz), Quaternion.identity, 10, 0.09f, 0.9f, mats.MetalAmarillo);
        MakeCylinder("Guia_SE", root, new Vector3(bx, 0.45f, -bz), Quaternion.identity, 10, 0.09f, 0.9f, mats.MetalAmarillo);

        // Caseta pequeña de control al lado norte de la báscula.
        var booth = new GameObject("Caseta_Control");
        booth.transform.SetParent(root, false);
        booth.transform.localPosition = new Vector3(-4.2f, 0f, deckWidth * 0.5f + 1.35f);

        MakeCube("Base_Caseta", booth.transform, new Vector3(0f, 0.11f, 0f), new Vector3(2.4f, 0.22f, 2.2f), mats.ConcretoEstacion);
        MakeCube("Cuerpo_Caseta", booth.transform, new Vector3(0f, 0.22f + 1.25f, 0f), new Vector3(2.1f, 2.5f, 1.9f), mats.LaminaNave);
        MakeCube("Puerta_Caseta", booth.transform, new Vector3(1.06f, 0.22f + 1.02f, 0f), new Vector3(0.08f, 2.02f, 0.88f), mats.MaderaPuerta);

        // Ventana de observación hacia la plataforma (Vidrio_Oscuro para iluminación nocturna).
        AddWindowAssembly("Ventana_Control", booth.transform, new Vector3(0f, 0.22f + 1.52f, -0.96f), Quaternion.identity, 1.35f, 0.92f, mats);

        // Techo a dos aguas de la caseta.
        ProBuilderMesh boothRoof = ShapeGenerator.GeneratePrism(PivotLocation.Center, new Vector3(2.35f, 0.55f, 2.55f));
        SetupPb(boothRoof, "Techo_Caseta", booth.transform, new Vector3(0f, 0.22f + 2.5f + 0.275f, 0f), Quaternion.Euler(0f, 90f, 0f), mats.LaminaNave);
        var bSlopes = SelectFaces(boothRoof, n => n.y > 0.15f);
        if (bSlopes.Count > 0) boothRoof.SetMaterial(bSlopes, mats.TechoRojo);
        FinalizePb(boothRoof);

        // Poste con tablero indicador de pesaje.
        MakeCylinder("Poste_Indicador", booth.transform, new Vector3(1.65f, 1.35f, -0.65f), Quaternion.identity, 10, 0.07f, 2.7f, mats.AceroOscuro);
        MakeCube("Tablero_Peso", booth.transform, new Vector3(1.65f, 2.55f, -0.65f), new Vector3(0.95f, 0.42f, 0.14f), mats.MetalAmarillo);
    }

    static void BuildScaleRamp(
        string name,
        Transform parent,
        Vector3 localPos,
        float lengthX,
        float heightY,
        float widthZ,
        bool slopeTowardPositiveX,
        Material mat)
    {
        ProBuilderMesh prism = ShapeGenerator.GeneratePrism(PivotLocation.Center, new Vector3(lengthX, heightY, widthZ));
        SetupPb(prism, name, parent, localPos, Quaternion.identity, mat);

        // Convierte el prisma simétrico en una rampa rectangular desplazando los vértices de la cresta hacia el borde de la losa.
        IList<Vector3> src = prism.positions;
        var updated = new Vector3[src.Count];
        float targetX = slopeTowardPositiveX ? lengthX * 0.5f : -lengthX * 0.5f;
        for (int i = 0; i < src.Count; i++)
        {
            Vector3 p = src[i];
            if (p.y > 0f)
                p.x = targetX;
            updated[i] = p;
        }
        prism.positions = updated;
        FinalizePb(prism);
    }

    // =========================================================================
    // Prefab 4: Tolva_Recepcion.prefab (fosa con rejilla + techo metálico sobre 4 postes con arcos)
    // =========================================================================

    static void PopulateTolva(Transform root, StationMaterials mats)
    {
        const float padX = 5.8f;
        const float padZ = 5.4f;
        const float postH = 4.4f;
        const float archRadius = 2.95f;

        // Plataforma / brocal perimetral de concreto alrededor de la fosa de recepción.
        MakeCube("Losa_Base_Tolva", root, new Vector3(0f, 0.08f, 0f), new Vector3(padX, 0.16f, padZ), mats.ConcretoEstacion);
        MakeCube("Fosa_Interior", root, new Vector3(0f, 0.17f, 0f), new Vector3(3.9f, 0.06f, 3.5f), mats.AceroOscuro);

        // Topes amarillos laterales para guiar los carros tolva al pasar por encima.
        MakeCube("Guia_Rueda_Norte", root, new Vector3(0f, 0.24f, 1.98f), new Vector3(4.6f, 0.16f, 0.22f), mats.MetalAmarillo);
        MakeCube("Guia_Rueda_Sur", root, new Vector3(0f, 0.24f, -1.98f), new Vector3(4.6f, 0.16f, 0.22f), mats.MetalAmarillo);

        // Rejilla metálica de la tolva (barras longitudinales y transversales).
        for (int i = -4; i <= 4; i++)
            MakeCube($"Rejilla_L_{i + 5}", root, new Vector3(0f, 0.25f, i * 0.38f), new Vector3(3.95f, 0.06f, 0.08f), mats.AceroOscuro);
        for (int i = -2; i <= 2; i++)
            MakeCube($"Rejilla_T_{i + 3}", root, new Vector3(i * 0.85f, 0.25f, 0f), new Vector3(0.08f, 0.06f, 3.35f), mats.AceroOscuro);

        // 4 postes metálicos con pedestal de concreto extruido.
        Vector2[] postXZ =
        {
            new Vector2(-2.68f, -2.35f),
            new Vector2(2.68f, -2.35f),
            new Vector2(-2.68f, 2.35f),
            new Vector2(2.68f, 2.35f)
        };
        for (int i = 0; i < postXZ.Length; i++)
        {
            ProBuilderMesh post = ShapeGenerator.GenerateCube(PivotLocation.Center, new Vector3(0.42f, 0.60f, 0.42f));
            SetupPb(post, $"Poste_Tolva_{i + 1}", root, new Vector3(postXZ[i].x, 0.30f, postXZ[i].y), Quaternion.identity, mats.ConcretoEstacion);
            var topFaces = SelectFaces(post, n => n.y > 0.85f);
            Face[] shaftSides = ExtrudeElements.Extrude(post, topFaces, ExtrudeMethod.FaceNormal, postH - 0.60f);
            if (shaftSides != null && shaftSides.Length > 0) post.SetMaterial(shaftSides, mats.MetalAmarillo);
            if (topFaces.Count > 0) post.SetMaterial(topFaces, mats.AceroOscuro);
            FinalizePb(post);
        }

        // Vigas longitudinales sobre los 4 postes.
        MakeCube("Viga_Oeste", root, new Vector3(-2.68f, postH + 0.12f, 0f), new Vector3(0.24f, 0.24f, 5.4f), mats.MetalAmarillo);
        MakeCube("Viga_Este", root, new Vector3(2.68f, postH + 0.12f, 0f), new Vector3(0.24f, 0.24f, 5.4f), mats.MetalAmarillo);

        // 3 arcos estructurales de acero con ShapeGenerator.GenerateArch (180°).
        float archCenterY = postH + 0.18f + archRadius * 0.5f;
        float[] archZs = { -2.35f, 0f, 2.35f };
        for (int i = 0; i < archZs.Length; i++)
        {
            ProBuilderMesh archRib = ShapeGenerator.GenerateArch(
                PivotLocation.Center,
                angle: 180f,
                radius: archRadius - 0.08f,
                width: 0.22f,
                depth: 0.22f,
                radialCuts: 10,
                insideFaces: true,
                outsideFaces: true,
                frontFaces: true,
                backFaces: true,
                endCaps: true);
            SetupPb(archRib, $"Arco_Viga_{i + 1}", root, new Vector3(0f, archCenterY - 0.04f, archZs[i]), Quaternion.identity, mats.MetalAmarillo);
            FinalizePb(archRib);
        }

        // Cubierta metálica curva (bóveda) con GenerateArch y materiales distintos por cara (exterior rojo, interior lámina).
        ProBuilderMesh canopyArch = ShapeGenerator.GenerateArch(
            PivotLocation.Center,
            angle: 180f,
            radius: archRadius + 0.10f,
            width: 0.14f,
            depth: 6.1f,
            radialCuts: 12,
            insideFaces: true,
            outsideFaces: true,
            frontFaces: true,
            backFaces: true,
            endCaps: true);
        SetupPb(canopyArch, "Techo_Curvo_Tolva", root, new Vector3(0f, archCenterY + 0.05f, 0f), Quaternion.identity, mats.LaminaNave);
        // Caras exteriores del arco apuntan hacia afuera/arriba; pintamos las superiores de Techo_Rojo.
        var outerRoofFaces = SelectFaces(canopyArch, n => n.y > 0.05f && Mathf.Abs(n.z) < 0.7f);
        if (outerRoofFaces.Count > 0) canopyArch.SetMaterial(outerRoofFaces, mats.TechoRojo);
        FinalizePb(canopyArch);
    }

    // =========================================================================
    // Prefab 5: Banda_Transportadora.prefab (transportador inclinado 14 m: viga + rodillos + patas)
    // =========================================================================

    static void PopulateBanda(Transform root, StationMaterials mats)
    {
        const float beltLength = 14.0f;
        const float angleDeg = 18.2f;
        float angleRad = angleDeg * Mathf.Deg2Rad;
        float runZ = beltLength * Mathf.Cos(angleRad);   // ~13.30 m
        float riseY = beltLength * Mathf.Sin(angleRad);  // ~4.37 m
        const float startY = 0.58f;

        Vector3 midPos = new Vector3(0f, startY + riseY * 0.5f, runZ * 0.5f);
        Quaternion inclineRot = Quaternion.Euler(-angleDeg, 0f, 0f);

        // Chasis inclinado: dos vigas laterales + fondo + banda oscura.
        MakeCube("Viga_Izq", root, midPos + new Vector3(-0.46f, 0f, 0f), new Vector3(0.11f, 0.34f, beltLength), mats.MetalAmarillo, inclineRot);
        MakeCube("Viga_Der", root, midPos + new Vector3(0.46f, 0f, 0f), new Vector3(0.11f, 0.34f, beltLength), mats.MetalAmarillo, inclineRot);
        MakeCube("Bandeja_Inferior", root, midPos + inclineRot * new Vector3(0f, -0.10f, 0f), new Vector3(0.84f, 0.08f, beltLength - 0.1f), mats.LaminaNave, inclineRot);
        MakeCube("Banda_Hule", root, midPos + inclineRot * new Vector3(0f, 0.08f, 0f), new Vector3(0.76f, 0.06f, beltLength - 0.2f), mats.AceroOscuro, inclineRot);

        // Tolva de carga en el extremo inferior y deflector en el extremo superior.
        MakeCube("Embudo_Entrada", root, new Vector3(0f, startY + 0.30f, 0.55f), new Vector3(1.18f, 0.52f, 1.15f), mats.MetalAmarillo);
        MakeCube("Cabezal_Descarga", root, new Vector3(0f, startY + riseY + 0.06f, runZ), new Vector3(1.06f, 0.62f, 0.85f), mats.MetalAmarillo);

        // Rodillos cilíndricos de ProBuilder a lo largo de la banda (14 rodillos + 2 tambores extremos).
        Quaternion rollerRot = Quaternion.Euler(0f, 0f, 90f);
        const int rollerCount = 15;
        for (int i = 0; i < rollerCount; i++)
        {
            float t = i / (float)(rollerCount - 1);
            float dist = Mathf.Lerp(0.2f, beltLength - 0.2f, t);
            Vector3 p = new Vector3(0f, startY, 0f) + inclineRot * new Vector3(0f, 0.02f, dist);
            bool isDrum = (i == 0 || i == rollerCount - 1);
            float radius = isDrum ? 0.16f : 0.075f;
            Material rollerMat = isDrum ? mats.AceroOscuro : mats.LaminaNave;
            MakeCylinder($"Rodillo_{i + 1}", root, p, rollerRot, 12, radius, 0.82f, rollerMat);
        }

        // Tres pares de patas metálicas en A con zapatas de concreto y travesaños.
        float[] legFractions = { 0.26f, 0.58f, 0.88f };
        for (int i = 0; i < legFractions.Length; i++)
        {
            float z = runZ * legFractions[i];
            float topY = startY + riseY * legFractions[i] - 0.12f;
            float spread = 0.52f + topY * 0.08f;

            // Zapatas de concreto.
            MakeCube($"Zapata_Izq_{i + 1}", root, new Vector3(-spread, 0.08f, z), new Vector3(0.36f, 0.16f, 0.36f), mats.ConcretoEstacion);
            MakeCube($"Zapata_Der_{i + 1}", root, new Vector3(spread, 0.08f, z), new Vector3(0.36f, 0.16f, 0.36f), mats.ConcretoEstacion);

            // Columnas verticales ligeramente inclinadas hacia el chasis.
            float legLen = Mathf.Sqrt(topY * topY + (spread - 0.46f) * (spread - 0.46f));
            float tiltDeg = Mathf.Atan2(spread - 0.46f, topY) * Mathf.Rad2Deg;
            MakeCube($"Pata_Izq_{i + 1}", root, new Vector3(-(spread + 0.46f) * 0.5f, topY * 0.5f, z), new Vector3(0.14f, legLen, 0.14f), mats.AceroOscuro, Quaternion.Euler(0f, 0f, -tiltDeg));
            MakeCube($"Pata_Der_{i + 1}", root, new Vector3((spread + 0.46f) * 0.5f, topY * 0.5f, z), new Vector3(0.14f, legLen, 0.14f), mats.AceroOscuro, Quaternion.Euler(0f, 0f, tiltDeg));

            // Travesaño horizontal de arriostramiento.
            MakeCube($"Travesano_{i + 1}", root, new Vector3(0f, topY * 0.52f, z), new Vector3(spread * 1.85f, 0.10f, 0.10f), mats.MetalAmarillo);
        }
    }

    // =========================================================================
    // Prefab 6: Cobertizo_Maquinaria.prefab (techo abierto sobre postes, 10 x 8 m)
    // =========================================================================

    static void PopulateCobertizo(Transform root, StationMaterials mats)
    {
        const float widthX = 10f;
        const float depthZ = 8f;
        const float postH = 4.6f;
        const float slabH = 0.20f;

        // Losa de estacionamiento de concreto.
        MakeCube("Losa_Cobertizo", root, new Vector3(0f, slabH * 0.5f, 0f), new Vector3(widthX + 0.6f, slabH, depthZ + 0.6f), mats.ConcretoEstacion);

        // 8 postes estructurales (4 al frente, 4 atrás) con pedestal de concreto extruido.
        float[] xs = { -4.65f, -1.55f, 1.55f, 4.65f };
        float[] zs = { -3.65f, 3.65f };
        int idx = 1;
        foreach (float x in xs)
        {
            foreach (float z in zs)
            {
                ProBuilderMesh post = ShapeGenerator.GenerateCube(PivotLocation.Center, new Vector3(0.36f, 0.55f, 0.36f));
                SetupPb(post, $"Poste_Cobertizo_{idx++}", root, new Vector3(x, slabH + 0.275f, z), Quaternion.identity, mats.ConcretoEstacion);
                var topFaces = SelectFaces(post, n => n.y > 0.85f);
                Face[] shaftSides = ExtrudeElements.Extrude(post, topFaces, ExtrudeMethod.FaceNormal, postH - 0.55f);
                if (shaftSides != null && shaftSides.Length > 0) post.SetMaterial(shaftSides, mats.MetalAmarillo);
                if (topFaces.Count > 0) post.SetMaterial(topFaces, mats.AceroOscuro);
                FinalizePb(post);
            }
        }

        // Vigas longitudinales y cerchas transversales.
        MakeCube("Viga_Frontal", root, new Vector3(0f, slabH + postH + 0.12f, -3.65f), new Vector3(widthX + 0.2f, 0.24f, 0.22f), mats.AceroOscuro);
        MakeCube("Viga_Trasera", root, new Vector3(0f, slabH + postH + 0.12f, 3.65f), new Vector3(widthX + 0.2f, 0.24f, 0.22f), mats.AceroOscuro);
        for (int i = 0; i < xs.Length; i++)
            MakeCube($"Cercha_{i + 1}", root, new Vector3(xs[i], slabH + postH + 0.10f, 0f), new Vector3(0.18f, 0.22f, depthZ - 0.4f), mats.AceroOscuro);

        // Muro trasero bajo (paraviento de lámina) para dar protección visual a la maquinaria estacionada.
        MakeCube("Paraviento_Trasero", root, new Vector3(0f, slabH + 1.35f, 3.72f), new Vector3(widthX - 0.3f, 2.70f, 0.14f), mats.LaminaNave);

        // Techo a dos aguas con GeneratePrism (girado 90° para que la cumbrera corra a lo largo de X = 10 m).
        const float roofH = 1.65f;
        ProBuilderMesh roof = ShapeGenerator.GeneratePrism(PivotLocation.Center, new Vector3(depthZ + 1.0f, roofH, widthX + 1.0f));
        SetupPb(roof, "Techo_Cobertizo", root, new Vector3(0f, slabH + postH + 0.22f + roofH * 0.5f, 0f), Quaternion.Euler(0f, 90f, 0f), mats.LaminaNave);
        var roofSlopes = SelectFaces(roof, n => n.y > 0.15f);
        var roofBottom = SelectFaces(roof, n => n.y < -0.85f);
        if (roofSlopes.Count > 0) roof.SetMaterial(roofSlopes, mats.TechoRojo);
        if (roofBottom.Count > 0) roof.SetMaterial(roofBottom, mats.AceroOscuro);
        FinalizePb(roof);
    }

    // =========================================================================
    // Auxiliares ProBuilder y guardado de prefabs / ScriptableObject
    // =========================================================================

    static ProBuilderMesh MakeCube(
        string name,
        Transform parent,
        Vector3 localPos,
        Vector3 size,
        Material mat,
        Quaternion? localRot = null)
    {
        ProBuilderMesh pb = ShapeGenerator.GenerateCube(PivotLocation.Center, size);
        SetupPb(pb, name, parent, localPos, localRot ?? Quaternion.identity, mat);
        FinalizePb(pb);
        return pb;
    }

    static ProBuilderMesh MakeCylinder(
        string name,
        Transform parent,
        Vector3 localPos,
        Quaternion localRot,
        int axisDivisions,
        float radius,
        float height,
        Material mat)
    {
        ProBuilderMesh pb = ShapeGenerator.GenerateCylinder(PivotLocation.Center, axisDivisions, radius, height, heightCuts: 0, smoothing: 1);
        SetupPb(pb, name, parent, localPos, localRot, mat);
        FinalizePb(pb);
        return pb;
    }

    static void SetupPb(
        ProBuilderMesh pb,
        string objName,
        Transform parent,
        Vector3 localPos,
        Quaternion localRot,
        Material defaultMaterial)
    {
        pb.gameObject.name = objName;
        pb.transform.SetParent(parent, false);
        pb.transform.localPosition = localPos;
        pb.transform.localRotation = localRot;
        pb.transform.localScale = Vector3.one;
        pb.gameObject.isStatic = true;

        // Inicializa sharedMaterials con al menos un material antes de llamar SetMaterial (evita array vacío en ProBuilder 6).
        MeshRenderer mr = pb.GetComponent<MeshRenderer>();
        if (mr != null && defaultMaterial != null)
            mr.sharedMaterials = new[] { defaultMaterial };

        foreach (Face f in pb.faces)
            f.submeshIndex = 0;
    }

    static void FinalizePb(ProBuilderMesh pb)
    {
        pb.ToMesh();
        pb.Refresh();
        PbEditorMeshUtility.Optimize(pb, generateLightmapUVs: false);
    }

    static List<Face> SelectFaces(ProBuilderMesh pb, Func<Vector3, bool> normalPredicate)
    {
        var result = new List<Face>();
        IList<Face> faces = pb.faces;
        for (int i = 0; i < faces.Count; i++)
        {
            Vector3 normal = PbMath.Normal(pb, faces[i]);
            if (normalPredicate(normal))
                result.Add(faces[i]);
        }
        return result;
    }

    static GameObject BuildAndSavePrefab(string prefabName, Action<Transform> populate)
    {
        string path = $"{PrefabsFolder}/{prefabName}.prefab";
        var root = new GameObject(prefabName) { isStatic = true };

        try
        {
            populate(root.transform);
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, path, out bool success);
            if (!success || prefab == null)
                throw new InvalidOperationException($"No se pudo guardar el prefab en {path}.");
            return prefab;
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(root);
        }
    }

    static StationKit SaveStationKit(
        GameObject nave,
        GameObject oficina,
        GameObject bascula,
        GameObject tolva,
        GameObject banda,
        GameObject cobertizo,
        Material vidrioNoche)
    {
        StationKit kit = AssetDatabase.LoadAssetAtPath<StationKit>(KitAssetPath);
        if (kit == null)
        {
            kit = ScriptableObject.CreateInstance<StationKit>();
            AssetDatabase.CreateAsset(kit, KitAssetPath);
        }

        kit.nave = nave;
        kit.oficina = oficina;
        kit.bascula = bascula;
        kit.tolva = tolva;
        kit.banda = banda;
        kit.cobertizo = cobertizo;
        kit.vidrioNoche = vidrioNoche;

        EditorUtility.SetDirty(kit);
        return kit;
    }
}
