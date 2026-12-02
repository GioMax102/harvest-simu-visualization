using System.IO;
using System.Linq;
using HarvestSim.Visualization;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace HarvestSim.Tests
{
    /// <summary>
    /// Rocas escaneadas (Gaussian splats) en las arboledas de obstáculo: no salen de su celda, se ven (0.7–1.5 m),
    /// tienen giro, inclinación y proporciones distintas, son deterministas y respetan el tope de splats.
    /// </summary>
    public sealed class RocasObstaculoTests
    {
        const string TraceF = "Assets/Data/Traces/entrega2/escenario_f__subasta__seed0.json"; // E solo tiene setos (sin rocas)
        const string TraceG = "Assets/Data/Traces/terreno/escenario_g__anticipada_plus__seed0.json";

        static HarvestArt Art => AssetDatabase.LoadAssetAtPath<HarvestArt>("Assets/Art/HarvestArt.asset");

        static (SceneryBuilder scenery, GameObject root, FieldGrid grid) Build(string tracePath, HarvestArt art, int seed = 11)
        {
            var grid = FieldGrid.FromTrace(TraceLoader.Parse(File.ReadAllText(tracePath)));
            var root = new GameObject("RocasTest");
            var scenery = new SceneryBuilder();
            scenery.Build(grid, art, root.transform, seed);
            return (scenery, root, grid);
        }

        static void Cleanup(SceneryBuilder scenery, GameObject root)
        {
            scenery.Destroy();
            Object.DestroyImmediate(root);
        }

        [TestCase(TraceF)]
        [TestCase(TraceG)]
        public void EachRockStaysInsideItsObstacleCellAndIsVisible(string trace)
        {
            Assume.That(Art != null && Art.rockSplat != null, "falta la roca escaneada en HarvestArt");
            var (scenery, root, grid) = Build(trace, Art);
            try
            {
                Assert.That(scenery.ScannedRocks, Is.Not.Empty);
                var obstacles = grid.ObstacleGroups.SelectMany(g => g.Cells).Select(c => new Vector2Int(c.x, c.y)).ToHashSet();
                float half = grid.CellSize * SceneryBuilder.RockCellMargin;
                foreach (var rock in scenery.ScannedRocks)
                {
                    Assert.That(obstacles, Does.Contain(rock.Cell), "la roca debe estar en una celda de obstáculo");
                    float dx = Mathf.Abs(rock.Position.x - rock.CellCenter.x), dz = Mathf.Abs(rock.Position.z - rock.CellCenter.z);
                    Assert.That(dx + rock.FootprintRadius, Is.LessThanOrEqualTo(half + 1e-3f), $"sale en x de la celda {rock.Cell}");
                    Assert.That(dz + rock.FootprintRadius, Is.LessThanOrEqualTo(half + 1e-3f), $"sale en z de la celda {rock.Cell}");
                    Assert.That(rock.Height, Is.InRange(SceneryBuilder.RockMinHeight, SceneryBuilder.RockMaxHeight));
                    Assert.That(rock.Position.y, Is.LessThan(grid.GroundHeight(rock.Position)), "debe hundirse un poco, no flotar");
                }
            }
            finally { Cleanup(scenery, root); }
        }

        [Test]
        public void RocksVaryInYawTiltAndProportions()
        {
            Assume.That(Art != null && Art.rockSplat != null);
            var (scenery, root, _) = Build(TraceG, Art);
            try
            {
                var rocks = scenery.ScannedRocks;
                Assert.That(rocks.Count, Is.GreaterThanOrEqualTo(20));
                var yaws = rocks.Select(r => Mathf.Round(r.Rotation.eulerAngles.y)).Distinct().Count();
                Assert.That(yaws, Is.GreaterThan(rocks.Count * 3 / 4), "los giros no deben repetirse");
                Assert.That(rocks.Any(r => r.TiltDeg > 5), "alguna roca debe ir inclinada");
                Assert.That(rocks.All(r => r.TiltDeg <= SceneryBuilder.RockMaxTiltDeg + 1e-4f));
                Assert.That(rocks.Any(r => Mathf.Abs(r.Scale.x / r.Scale.y - r.Scale.z / r.Scale.y) > .05f),
                    "las proporciones deben variar entre ejes");
                Assert.That(rocks.Select(r => r.Height).Distinct().Count(), Is.EqualTo(rocks.Count), "alturas distintas");
            }
            finally { Cleanup(scenery, root); }
        }

        [Test]
        public void SameSeedGivesTheSameRocks()
        {
            Assume.That(Art != null && Art.rockSplat != null);
            var (a, rootA, _) = Build(TraceF, Art);
            var (b, rootB, _) = Build(TraceF, Art);
            try
            {
                Assert.That(b.ScannedRocks.Count, Is.EqualTo(a.ScannedRocks.Count));
                for (int i = 0; i < a.ScannedRocks.Count; i++)
                {
                    Assert.That(b.ScannedRocks[i].Position, Is.EqualTo(a.ScannedRocks[i].Position));
                    Assert.That(b.ScannedRocks[i].Rotation, Is.EqualTo(a.ScannedRocks[i].Rotation));
                    Assert.That(b.ScannedRocks[i].Scale, Is.EqualTo(a.ScannedRocks[i].Scale));
                }
            }
            finally { Cleanup(a, rootA); Cleanup(b, rootB); }
        }

        [Test]
        public void RocksRespectTheSplatBudgetAndShareOneDensity()
        {
            Assume.That(Art != null && Art.rockSplat != null);
            var (scenery, root, _) = Build(TraceG, Art);
            try
            {
                Assert.That(scenery.ScannedRockStride, Is.GreaterThanOrEqualTo(SceneryBuilder.ObstacleRockStride));
                Assert.That(scenery.ScannedRockSplats, Is.LessThanOrEqualTo(SceneryBuilder.ObstacleSplatBudget));
                var renderers = root.GetComponentsInChildren<SplatRenderer>();
                Assert.That(renderers.Length, Is.EqualTo(scenery.ScannedRocks.Count));
                Assert.That(renderers.Select(r => r.GeneratedMesh).Distinct().Count(), Is.EqualTo(1), "una sola malla compartida");
                Assert.That(root.transform.Find("Rocas"), Is.Null, "ya no hay rocas procedurales en los obstáculos");
            }
            finally { Cleanup(scenery, root); }
        }

        [Test]
        public void WithoutScannedRockTheProceduralBouldersRemain()
        {
            Assume.That(Art != null);
            var art = Object.Instantiate(Art);
            art.rockSplat = null;
            var (scenery, root, _) = Build(TraceF, art);
            try
            {
                Assert.That(scenery.ScannedRocks, Is.Empty);
                Assert.That(scenery.ScannedRockStride, Is.EqualTo(0));
                Assert.That(root.transform.Find("Rocas"), Is.Not.Null);
                Assert.That(root.GetComponentsInChildren<SplatRenderer>(), Is.Empty);
            }
            finally { Cleanup(scenery, root); Object.DestroyImmediate(art); }
        }
    }
}
