using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace HarvestSim.Visualization
{
    /// <summary>
    /// Estructuras y paisaje alrededor de la cuadrícula: silos junto a la bodega, gasolinera por base, obstáculos
    /// según su forma (seto o arboleda), cerca y árboles en el margen. Todo es presentación y se genera por código;
    /// las mallas se agrupan por material para dibujar con pocas llamadas.
    /// </summary>
    public sealed class SceneryBuilder
    {
        public const float SiloRadius = 4.2f, SiloHeight = 11f;

        // Rocas de las arboledas de obstáculo con la roca escaneada (Gaussian splats, HarvestArt.rockSplat).
        /// <summary>Alto de cada roca, en metros: un poco más que las rocas procedurales (0.44–1.2 m) para que se lean a media distancia junto a árboles de 9–15 m.</summary>
        public const float RockMinHeight = .9f, RockMaxHeight = 1.8f;
        /// <summary>La huella completa de la roca queda dentro de esta fracción del lado de la celda, medida desde su centro.</summary>
        public const float RockCellMargin = .45f;
        /// <summary>Inclinación máxima (grados), proporciones por eje y hundimiento en el suelo (fracción del alto).</summary>
        public const float RockMaxTiltDeg = 10f, RockMinStretch = .85f, RockMaxStretch = 1.15f, RockSink = .06f;
        /// <summary>Distancia libre entre la huella de una roca y el tronco de un árbol.</summary>
        public const float TreeClearance = .6f;
        /// <summary>Densidad mínima de las rocas de obstáculo (1 de cada N splats; sube si hace falta) y tope de splats entre todas ellas.</summary>
        public const int ObstacleRockStride = 4, ObstacleSplatBudget = 1_500_000;

        /// <summary>Una roca escaneada colocada en una celda de obstáculo (para pruebas y depuración).</summary>
        public readonly struct ScannedRock
        {
            public readonly Vector2Int Cell;
            public readonly Vector3 CellCenter, Position, Scale;
            public readonly Quaternion Rotation;
            public readonly float Height, TiltDeg, FootprintRadius;

            public ScannedRock(Vector2Int cell, Vector3 cellCenter, Vector3 position, Quaternion rotation, Vector3 scale,
                float height, float tiltDeg, float footprintRadius)
            {
                Cell = cell; CellCenter = cellCenter; Position = position; Rotation = rotation; Scale = scale;
                Height = height; TiltDeg = tiltDeg; FootprintRadius = footprintRadius;
            }
        }
        readonly List<Mesh> meshes = new();
        readonly List<GameObject> objects = new();
        FieldGrid grid;
        HarvestArt art;
        System.Random random;

        // Una malla por material.
        MeshBuilder steel, painted, bark, foliage, rock, wood, concrete;

        public IReadOnlyList<GameObject> Objects => objects;
        public IReadOnlyList<ScannedRock> ScannedRocks => scannedRocks;
        /// <summary>Densidad con que se dibujaron las rocas de obstáculo (0 si no hay roca escaneada).</summary>
        public int ScannedRockStride { get; private set; }
        public int ScannedRockSplats { get; private set; }

        readonly List<ScannedRock> scannedRocks = new();
        bool useScannedRocks;
        float rockAssetHeight, rockAssetRadius;
        int rockAssetCount;

        public void Build(FieldGrid layout, HarvestArt artSet, Transform parent, int seed = 11)
        {
            grid = layout; art = artSet; random = new System.Random(seed);
            scannedRocks.Clear(); ScannedRockStride = 0; ScannedRockSplats = 0;
            MeasureScannedRock();
            steel = new MeshBuilder(); painted = new MeshBuilder(); bark = new MeshBuilder(); foliage = new MeshBuilder();
            rock = new MeshBuilder(); wood = new MeshBuilder(); concrete = new MeshBuilder();

            SiloComplex(grid.CellToWorld(grid.Warehouse.x, grid.Warehouse.y));
            foreach (var home in grid.Bases) FuelStation(grid.CellToWorld(home.Value.x, home.Value.y));
            foreach (var group in grid.ObstacleGroups)
                if (group.IsLinear) Hedgerow(group); else Grove(group);
            if (!grid.HasMap) Fence(); // con el mapa real, los lotes los rodean caminos, no una cerca rectangular
            MarginTrees();

            Emit("Silos y estructuras", steel, art.steelMaterial, ShadowCastingMode.On, parent);
            Emit("Pintura", painted, art.paintedMetalMaterial, ShadowCastingMode.On, parent);
            Emit("Troncos", bark, art.barkMaterial, ShadowCastingMode.On, parent);
            Emit("Follaje", foliage, art.foliageMaterial, ShadowCastingMode.On, parent);
            Emit("Rocas", rock, art.rockMaterial, ShadowCastingMode.On, parent);
            Emit("Cerca", wood, art.woodMaterial, ShadowCastingMode.On, parent);
            Emit("Patios", concrete, art.concreteMaterial, ShadowCastingMode.Off, parent);
            EmitScannedRocks(parent);
        }

        /// <summary>
        /// Mide la roca escaneada desde la cabecera del .splat.bytes: alto (descansa en y = 0) y radio horizontal de la
        /// caja que la contiene, que es lo que se usa para que ninguna copia salga de su celda.
        /// </summary>
        void MeasureScannedRock()
        {
            useScannedRocks = false;
            if (!art || !art.rockSplat) return;
            try
            {
                var (count, bounds) = SplatAsset.ReadHeader(art.rockSplat.bytes);
                float rx = Mathf.Max(Mathf.Abs(bounds.min.x), Mathf.Abs(bounds.max.x));
                float rz = Mathf.Max(Mathf.Abs(bounds.min.z), Mathf.Abs(bounds.max.z));
                rockAssetHeight = bounds.max.y;
                rockAssetRadius = Mathf.Sqrt(rx * rx + rz * rz);
                rockAssetCount = count;
                useScannedRocks = count > 0 && rockAssetHeight > .01f;
            }
            catch (System.IO.InvalidDataException e)
            {
                Debug.LogWarning($"Roca escaneada inválida, se usan rocas procedurales: {e.Message}");
            }
        }

        /// <summary>
        /// Coloca una roca escaneada en la celda con alto, giro, inclinación y proporciones al azar (deterministas por la
        /// semilla), de modo que su huella completa quede dentro de la celda y lejos de las rocas ya puestas en ella.
        /// </summary>
        bool PlaceScannedRock(Vector2Int cell, Vector3 center, List<ScannedRock> inCell)
        {
            float half = grid.CellSize * RockCellMargin;
            float height = Range(RockMinHeight, RockMaxHeight);
            float s = height / rockAssetHeight;
            var scale = new Vector3(s * Range(RockMinStretch, RockMaxStretch), s, s * Range(RockMinStretch, RockMaxStretch));
            float tilt = Range(0, RockMaxTiltDeg);
            float footprint = rockAssetRadius * Mathf.Max(scale.x, scale.z) + height * Mathf.Sin(tilt * Mathf.Deg2Rad);
            float limit = Mathf.Max(0, half - footprint);
            float yaw = Range(0, 360), tiltAxis = Range(0, 360);
            for (int attempt = 0; attempt < 8; attempt++)
            {
                var p = center + new Vector3(Range(-limit, limit), 0, Range(-limit, limit));
                bool clear = true;
                foreach (var other in inCell)
                    if (Flat(p - other.Position).magnitude < footprint + other.FootprintRadius) { clear = false; break; }
                if (!clear) continue;
                p.y = grid.GroundHeight(p) - RockSink * height;
                var rotation = Quaternion.AngleAxis(tilt, Quaternion.Euler(0, tiltAxis, 0) * Vector3.right)
                               * Quaternion.Euler(0, yaw, 0);
                var rock = new ScannedRock(cell, center, p, rotation, scale, height, tilt, footprint);
                inCell.Add(rock);
                scannedRocks.Add(rock);
                return true;
            }
            return false;
        }

        static Vector3 Flat(Vector3 v) => new(v.x, 0, v.z);

        /// <summary>¿El punto deja libre <paramref name="clearance"/> alrededor de las rocas de la celda?</summary>
        static bool AwayFromRocks(Vector3 p, List<ScannedRock> rocks, float clearance)
        {
            foreach (var rock in rocks)
                if (Flat(p - rock.Position).magnitude < rock.FootprintRadius + clearance) return false;
            return true;
        }

        /// <summary>
        /// Crea las rocas escaneadas, todas con la misma densidad para compartir una sola malla. La densidad parte de
        /// <see cref="ObstacleRockStride"/> y sube si el total pasaría de <see cref="ObstacleSplatBudget"/> (G tiene 66
        /// celdas de obstáculo: con el escaneo completo serían ~24 millones de quads).
        /// </summary>
        void EmitScannedRocks(Transform parent)
        {
            if (scannedRocks.Count == 0) return;
            long total = (long)scannedRocks.Count * rockAssetCount;
            ScannedRockStride = Mathf.Max(ObstacleRockStride, (int)((total + ObstacleSplatBudget - 1) / ObstacleSplatBudget));
            int perRock = (rockAssetCount + ScannedRockStride - 1) / ScannedRockStride;
            ScannedRockSplats = perRock * scannedRocks.Count;
            foreach (var rock in scannedRocks)
            {
                var r = SplatRenderer.Create(parent, art.rockSplat, rock.Position, rock.Rotation, rock.Scale,
                    ScannedRockStride, art.splatMaterial);
                r.name = $"Roca_Obstaculo_{rock.Cell.x}_{rock.Cell.y}";
                objects.Add(r.gameObject);
            }
        }

        void Emit(string name, MeshBuilder builder, Material material, ShadowCastingMode shadows, Transform parent)
        {
            if (builder.VertexCount == 0 || !material) return;
            var mesh = builder.ToMesh(name);
            meshes.Add(mesh);
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = shadows;
            objects.Add(go);
        }

        float Range(float min, float max) => min + (float)random.NextDouble() * (max - min);

        /// <summary>Silos de lámina corrugada al noroeste de la bodega, pierna elevadora y tolva de recepción en la celda.
        /// «Noroeste» es con el campo al sur; todo se gira con <see cref="FieldGrid.StationYaw"/> para no caer sobre el campo.</summary>
        void SiloComplex(Vector3 bodega)
        {
            float half = grid.CellSize / 2;
            Vector3 At(Vector3 offset) => bodega + grid.StationOffset(offset); // desde la bodega, girado
            // Tolva de recepción (rejilla) sobre la celda de la bodega.
            steel.AddBox(At(new Vector3(0, .12f, 0)), new Vector3(3.2f, .24f, 3.2f));
            var siloCenters = new[]
            {
                At(new Vector3(-7, 0, half + 9)), At(new Vector3(-17, 0, half + 9)),
                At(new Vector3(-7, 0, half + 19)), At(new Vector3(-17, 0, half + 19))
            };
            float circumference = 2 * Mathf.PI * SiloRadius;
            foreach (var c in siloCenters)
            {
                concrete.AddCylinder(c, SiloRadius + .6f, .3f, 32, true, false, -1, 4);
                steel.AddCylinder(c + Vector3.up * .3f, SiloRadius, SiloHeight, 40, false, false, -1, circumference / .14f);
                steel.AddCone(c + Vector3.up * (SiloHeight + .3f), SiloRadius + .15f, 3.2f, 40, 40);
                steel.AddCylinder(c + Vector3.up * (SiloHeight + 3.4f), .5f, .5f, 12);
            }
            // Pierna elevadora: torre delgada con cabeza, y ductos inclinados hacia cada silo.
            var leg = At(new Vector3(-2, 0, half + 2.5f));
            float legHeight = SiloHeight + 9;
            painted.AddBox(leg + Vector3.up * legHeight / 2, new Vector3(1.2f, legHeight, 1.6f));
            painted.AddBox(leg + Vector3.up * (legHeight + .6f), new Vector3(2f, 1.2f, 2.4f));
            foreach (var c in siloCenters)
                Pipe(steel, leg + Vector3.up * (legHeight - .3f), c + Vector3.up * (SiloHeight + 3.6f), .18f);
            // Ducto de la tolva de recepción al pie de la pierna.
            Pipe(steel, At(new Vector3(0, .3f, 1.4f)), leg + Vector3.up * .8f, .25f);
        }

        void Pipe(MeshBuilder builder, Vector3 from, Vector3 to, float radius)
        {
            var dir = to - from;
            var previous = builder.Transform;
            builder.Transform = previous * Matrix4x4.TRS(from, Quaternion.FromToRotation(Vector3.up, dir.normalized), Vector3.one);
            builder.AddCylinder(Vector3.zero, radius, dir.magnitude, 8, false);
            builder.Transform = previous;
        }

        /// <summary>Gasolinera de la base: patio, tanque horizontal sobre soportes, bomba y tambos. Va al norte de la celda.</summary>
        void FuelStation(Vector3 home)
        {
            float half = grid.CellSize / 2;
            var pad = home + new Vector3(0, 0, half + 5.5f);
            concrete.AddBox(pad + Vector3.up * .1f, new Vector3(grid.CellSize * .8f, .2f, 8f), 1);
            var previous = painted.Transform;
            painted.Transform = Matrix4x4.TRS(pad + new Vector3(-1.5f, 1.7f, 1.2f), Quaternion.Euler(0, 0, 90), Vector3.one);
            painted.AddCylinder(new Vector3(0, -2.2f, 0), 1.1f, 4.4f, 20, true, true);
            painted.Transform = previous;
            steel.AddBox(pad + new Vector3(-3, .6f, 1.2f), new Vector3(.25f, 1.1f, 2f));
            steel.AddBox(pad + new Vector3(0, .6f, 1.2f), new Vector3(.25f, 1.1f, 2f));
            painted.AddBox(pad + new Vector3(2.8f, .95f, -1.5f), new Vector3(.7f, 1.7f, .55f));
            for (int i = 0; i < 2; i++) painted.AddCylinder(pad + new Vector3(3.6f + i * .7f, .2f, 1.8f), .3f, .9f, 12);
        }

        /// <summary>Árbol de copa irregular. La copa usa varias esferas deformadas.</summary>
        void Tree(Vector3 basePosition, float height, int seed)
        {
            var r = new System.Random(seed);
            float trunkHeight = height * .45f;
            bark.AddCylinder(basePosition, height * .035f, trunkHeight + height * .1f, 7, false, false, height * .02f, 2);
            int blobs = 3 + r.Next(0, 3);
            float crown = height * .32f;
            for (int i = 0; i < blobs; i++)
            {
                var offset = new Vector3((float)(r.NextDouble() - .5) * crown, (float)r.NextDouble() * crown * .7f, (float)(r.NextDouble() - .5) * crown);
                var radii = new Vector3(crown, crown * .85f, crown) * (float)(.6 + r.NextDouble() * .35);
                foliage.AddBlob(basePosition + Vector3.up * (trunkHeight + crown * .55f) + offset, radii, 2, .35f, seed * 13 + i);
            }
        }

        void Shrub(Vector3 position, float size, int seed) =>
            foliage.AddBlob(position + Vector3.up * size * .35f, new Vector3(size, size * .6f, size), 1, .4f, seed);

        void Boulder(Vector3 position, float size, int seed) =>
            rock.AddBlob(position + Vector3.up * size * .2f, new Vector3(size, size * .55f, size * .8f), 1, .5f, seed, true);

        /// <summary>Obstáculo lineal (por ejemplo el muro de E): línea de árboles y arbustos.</summary>
        void Hedgerow(ObstacleGroup group)
        {
            float size = grid.CellSize;
            foreach (var cell in group.Cells)
            {
                var c = grid.CellToWorld(cell.x, cell.y);
                for (int i = 0; i < 2; i++)
                    Tree(c + new Vector3(Range(-size * .3f, size * .3f), 0, Range(-size * .3f, size * .3f)), Range(8, 13), random.Next());
                for (int i = 0; i < 5; i++)
                    Shrub(c + new Vector3(Range(-size * .45f, size * .45f), 0, Range(-size * .45f, size * .45f)), Range(1.6f, 3f), random.Next());
            }
        }

        /// <summary>
        /// Obstáculo en bloque: arboleda con rocas. Con la roca escaneada se ponen primero 1 o 2 rocas por celda y los
        /// árboles y arbustos evitan su huella; sin ella quedan las rocas procedurales de siempre.
        /// </summary>
        void Grove(ObstacleGroup group)
        {
            float size = grid.CellSize;
            var rocks = new List<ScannedRock>();
            foreach (var cell in group.Cells)
            {
                var c = grid.CellToWorld(cell.x, cell.y);
                if (!useScannedRocks)
                {
                    for (int i = 0; i < 3; i++)
                        Tree(c + new Vector3(Range(-size * .32f, size * .32f), 0, Range(-size * .32f, size * .32f)), Range(9, 15), random.Next());
                    for (int i = 0; i < 3; i++)
                        Boulder(c + new Vector3(Range(-size * .4f, size * .4f), 0, Range(-size * .4f, size * .4f)), Range(.8f, 2.2f), random.Next());
                    for (int i = 0; i < 3; i++)
                        Shrub(c + new Vector3(Range(-size * .45f, size * .45f), 0, Range(-size * .45f, size * .45f)), Range(1.2f, 2.4f), random.Next());
                    continue;
                }

                rocks.Clear();
                int count = random.NextDouble() < .5 ? 1 : 2;
                for (int i = 0; i < count; i++) PlaceScannedRock(new Vector2Int(cell.x, cell.y), c, rocks);
                for (int i = 0; i < 3; i++)
                    PlaceAvoiding(c, size * .32f, rocks, TreeClearance, p => Tree(p, Range(9, 15), random.Next()));
                for (int i = 0; i < 3; i++)
                    PlaceAvoiding(c, size * .45f, rocks, 0, p => Shrub(p, Range(1.2f, 2.4f), random.Next()));
            }
        }

        /// <summary>Busca hasta 8 veces un punto de la celda libre de rocas; si no hay, no pone nada.</summary>
        void PlaceAvoiding(Vector3 center, float spread, List<ScannedRock> rocks, float clearance, System.Action<Vector3> place)
        {
            for (int attempt = 0; attempt < 8; attempt++)
            {
                var p = center + new Vector3(Range(-spread, spread), 0, Range(-spread, spread));
                if (!AwayFromRocks(p, rocks, clearance)) continue;
                place(p);
                return;
            }
        }

        /// <summary>Cerca de postes y alambre en los lados O, S y E; el lado norte es el camino de servicio.</summary>
        void Fence()
        {
            var b = grid.WorldBounds;
            float offset = 2.5f, spacing = 4f;
            var corners = new[]
            {
                new Vector3(b.min.x - offset, 0, b.max.z), new Vector3(b.min.x - offset, 0, b.min.z - offset),
                new Vector3(b.max.x + offset, 0, b.min.z - offset), new Vector3(b.max.x + offset, 0, b.max.z)
            };
            for (int side = 0; side < 3; side++)
            {
                var from = corners[side]; var to = corners[side + 1];
                int posts = Mathf.Max(1, Mathf.CeilToInt(Vector3.Distance(from, to) / spacing));
                for (int i = 0; i <= posts; i++)
                {
                    var p = Vector3.Lerp(from, to, i / (float)posts);
                    wood.AddCylinder(p, .07f, 1.35f, 6, true, false, .06f);
                }
                foreach (float h in new[] { .55f, .9f, 1.25f })
                    Pipe(wood, from + Vector3.up * h, to + Vector3.up * h, .012f);
            }
        }

        /// <summary>Árboles sueltos fuera de la cerca, lejos del camino de servicio y de los silos.</summary>
        void MarginTrees()
        {
            var b = grid.WorldBounds;
            float inner = grid.CellSize * 1.3f, outer = grid.CellSize * Mathf.Max(3, art.marginCells);
            int count = Mathf.RoundToInt((b.size.x + b.size.z) / 14f);
            for (int i = 0; i < count; i++)
            {
                for (int attempt = 0; attempt < 8; attempt++)
                {
                    var p = new Vector3(Range(b.min.x - outer, b.max.x + outer), 0, Range(b.min.z - outer, b.max.z + outer * .3f));
                    bool insideRing = p.x > b.min.x - inner && p.x < b.max.x + inner && p.z > b.min.z - inner;
                    if (insideRing) continue;
                    p.y = grid.GroundHeight(p);
                    Tree(p, Range(8, 16), random.Next());
                    if (random.NextDouble() < .5)
                    {
                        var q = p + new Vector3(Range(-4, 4), 0, Range(-4, 4));
                        q.y = grid.GroundHeight(q);
                        Shrub(q, Range(1.5f, 3f), random.Next());
                    }
                    break;
                }
            }
        }

        public void Destroy()
        {
            foreach (var go in objects) if (go) DestroyObject(go);
            foreach (var mesh in meshes) DestroyObject(mesh);
            objects.Clear(); meshes.Clear();
        }

        static void DestroyObject(Object target)
        {
            if (Application.isPlaying) Object.Destroy(target); else Object.DestroyImmediate(target);
        }
    }
}
