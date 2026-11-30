using System.IO;
using System.Linq;
using HarvestSim.Visualization;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;

namespace HarvestSim.Tests
{
    /// <summary>
    /// G realista (harvest_sim, docs/planes/plan_g_realista.md, R6): trace 2.5 con segundos por tick y grano en kg.
    /// Cada máquina cruza una celda en k ticks; Unity interpola el cruce completo (no «avanzar y frenar»).
    /// </summary>
    public class GRealTests
    {
        const string G = "Assets/Data/Traces/g_real/escenario_g_real__anticipada_plus__seed0.json";
        static TraceData Load() => TraceLoader.Parse(File.ReadAllText(G));

        [Test]
        public void Trace25LoadsWithClockAndKg()
        {
            var trace = Load();
            Assert.That((string)trace.Json["schema_version"], Is.EqualTo("2.5"));
            Assert.That(trace.SecondsPerTick, Is.EqualTo(1.44).Within(1e-9));
            Assert.That(trace.GrainInKg, Is.True);
            var playback = new TracePlayback(trace);
            playback.Seek(trace.TotalTicks);
            Assert.That(playback.State.Harvested.Count, Is.EqualTo(FieldGrid.FromTrace(trace).FieldCellCount));
        }

        [Test]
        public void Trace25WithoutSecondsPerTickIsRejected()
        {
            var json = JObject.Parse(File.ReadAllText(G));
            ((JObject)json["mundo"]).Remove("segundos_por_tick");
            Assert.Throws<System.FormatException>(() => TraceLoader.Parse(json.ToString()));
        }

        [Test]
        public void Trace24WithRealFieldsIsRejected()
        {
            var json = JObject.Parse(File.ReadAllText(G));
            json["schema_version"] = "2.4";
            Assert.Throws<System.FormatException>(() => TraceLoader.Parse(json.ToString()));
        }

        [Test]
        public void OlderTracesHaveNoSpans()
        {
            var old = TraceLoader.Parse(File.ReadAllText("Assets/Data/Traces/hileras/escenario_g_hileras__anticipada_plus__seed0.json"));
            Assert.That(CellSpans.From(old), Is.Null);
            Assert.That(old.SecondsPerTick, Is.Null);
        }

        [Test]
        public void CrossingACellIsContinuous()
        {
            var trace = Load();
            var grid = FieldGrid.FromTrace(trace);
            var spans = CellSpans.From(trace);
            Assert.That(spans.MaxTicks, Is.EqualTo(6), "el k más grande: la vuelta de la cosechadora");
            // un cambio de celda de cosechadora_1 cosechando: 5 ticks entre llegadas
            var moves = trace.Changes.OrderBy(p => p.Key).SelectMany(p => p.Value.OfType<JObject>()
                .Where(e => (string)e["tipo"] == "AGENTE" && (string)e["id"] == "cosechadora_1" && e["set"]?["pose"] != null)
                .Select(e => (tick: p.Key, x: (int)e["set"]["pose"]["x"], y: (int)e["set"]["pose"]["y"]))).ToList();
            int i = Enumerable.Range(1, moves.Count - 1).First(j => moves[j].tick - moves[j - 1].tick == 5
                && Mathf.Abs(moves[j].x - moves[j - 1].x) + Mathf.Abs(moves[j].y - moves[j - 1].y) == 1);
            int t0 = moves[i - 1].tick, t1 = moves[i].tick;
            var a = grid.CellToWorld(moves[i - 1].x, moves[i - 1].y);
            var b = grid.CellToWorld(moves[i].x, moves[i].y);
            float total = Vector3.Distance(a, b);
            float previous = -1;
            for (int t = t0; t < t1; t++)
            {
                Assert.That(spans.TryPose(grid, "cosechadora_1", t, .5f, out var pose), Is.True);
                float done = Vector3.Distance(a, pose.Position) / total;
                Assert.That(done, Is.GreaterThan(previous), "avanza en cada tick del cruce, no solo en el último");
                Assert.That(done, Is.InRange(0f, 1f));
                previous = done;
            }
            Assert.That(previous, Is.InRange(.85f, 1f));
        }

        [Test]
        public void ClockAndTons()
        {
            Assert.That(HudFormat.Clock(2500, 1.44), Is.EqualTo("1:00:00"));
            Assert.That(HudFormat.Clock(7007, 1.44), Is.EqualTo("2:48:10"));
            Assert.That(HudFormat.Tons(7641), Is.EqualTo("7.6 t"));
        }
    }
}
