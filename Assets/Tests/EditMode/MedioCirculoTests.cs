using System.IO;
using System.Linq;
using HarvestSim.Visualization;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace HarvestSim.Tests
{
    /// <summary>
    /// Campo de pivote en medio círculo (harvest_sim: config/escenario_medio_circulo.json, mapa
    /// config/mapas/campo_medio_circulo.json). Trace 2.5 con la configuración final: máquinas reales, hileras,
    /// velocidad por suelo y descarga en marcha, con anticipada_plus. La bodega y las bases van en la estación de
    /// trabajo del KML, al norte del campo.
    /// </summary>
    public class MedioCirculoTests
    {
        const string TracePath = "Assets/Data/Traces/medio_circulo/escenario_medio_circulo__anticipada_plus__seed0.json";
        static TraceData Load() => TraceLoader.Parse(File.ReadAllText(TracePath));

        [Test]
        public void LoadsAsRealTraceWithMap()
        {
            var trace = Load();
            Assert.That((string)trace.Json["schema_version"], Is.EqualTo("2.5"));
            Assert.That(trace.SecondsPerTick, Is.EqualTo(1.44).Within(1e-9));
            Assert.That(trace.GrainInKg, Is.True);
            var grid = FieldGrid.FromTrace(trace);
            Assert.That(grid.HasMap && grid.HasRelief, Is.True);
            Assert.That(grid.FieldCellCount, Is.EqualTo(966));
            var lotes = (JObject)trace.World["lotes"];
            Assert.That(lotes.Properties().Select(p => p.Name), Is.EquivalentTo(new[] { "pivote_oeste", "pivote_este" }));
            var bodega = (JArray)trace.World["bodega"];
            Assert.That(grid.KindAt((int)bodega[0], (int)bodega[1]), Is.Not.EqualTo(CellKind.Field));
            Assert.That(grid.KindAt((int)bodega[0], (int)bodega[1]), Is.Not.EqualTo(CellKind.Obstacle));
        }

        [Test]
        public void PlaysTickByTickToTheEndAndHarvestsEverything()
        {
            var trace = Load();
            var grid = FieldGrid.FromTrace(trace);
            var playback = new TracePlayback(trace);
            for (int t = 1; t <= trace.TotalTicks; t++) playback.Seek(t);
            Assert.That(playback.State.Harvested.Count, Is.EqualTo(grid.FieldCellCount));
            Assert.That(playback.State.Agents.Count, Is.EqualTo(4));
            playback.Seek(0);
            Assert.That(playback.State.Harvested.Count, Is.Zero, "retrocede al inicio");
        }

        /// <summary>
        /// El acomodo de la estación supone el campo al sur de la bodega. Aquí el campo queda al oeste: la estación gira
        /// 90° y ni la tolva ni los silos caen sobre el campo o el camino. En El Pueblito y en A no gira.
        /// </summary>
        [Test]
        public void StationTurnsAwayFromTheField()
        {
            var grid = FieldGrid.FromTrace(Load());
            Assert.That(grid.StationYaw, Is.EqualTo(90f));
            var pueblito = FieldGrid.FromTrace(TraceLoader.Parse(File.ReadAllText("Assets/Data/Traces/g_real/escenario_g_real__anticipada_plus__seed0.json")));
            Assert.That(pueblito.StationYaw, Is.Zero);
            Assert.That(FieldGrid.FromTrace(TraceLoader.Parse(File.ReadAllText("Assets/Data/Traces/escenario_a.json"))).StationYaw, Is.Zero);

            var bodega = grid.CellToWorld(grid.Warehouse.x, grid.Warehouse.y);
            float half = grid.CellSize / 2;
            foreach (var silo in new[] { new UnityEngine.Vector3(-7, 0, half + 9), new UnityEngine.Vector3(-17, 0, half + 19),
                                         new UnityEngine.Vector3(-7, 0, half + 19), new UnityEngine.Vector3(-17, 0, half + 9) })
            {
                var cell = grid.WorldToCell(bodega + grid.StationOffset(silo));
                Assert.That(grid.KindAt(cell.x, cell.y), Is.Not.EqualTo(CellKind.Field), $"silo en {cell}");
                Assert.That(cell.x, Is.GreaterThan(grid.Warehouse.x), "del lado contrario al campo");
            }
        }

        [Test]
        public void SmoothMotionDataBuilds()
        {
            var trace = Load();
            var grid = FieldGrid.FromTrace(trace);
            var spans = CellSpans.From(trace);
            Assert.That(spans, Is.Not.Null);
            Assert.That(RoadRoutes.Build(grid, trace, spans.MaxTicks).RunCount, Is.GreaterThan(0));
        }
    }
}
