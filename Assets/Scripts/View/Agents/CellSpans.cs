using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace HarvestSim.Visualization
{
    /// <summary>
    /// G realista (trace 2.5): cada máquina tarda k ticks en cruzar una celda (cosechadora cosechando 5, carro vacío 2…).
    /// El trace solo dice el tick en que llega a la celda siguiente; interpolar tick a tick lo vería «avanzar y frenar».
    /// Aquí se guardan los cambios de celda de cada agente y la pose se interpola desde que empieza a cruzar
    /// (a lo más `maxTicks` antes de llegar, el k más grande del trace) hasta que llega. No decide nada: usa los ticks
    /// del trace.
    /// </summary>
    public sealed class CellSpans
    {
        readonly Dictionary<string, List<(int tick, AgentState pose)>> changes = new();
        readonly int maxTicks;

        CellSpans(int maxTicks) { this.maxTicks = Mathf.Max(1, maxTicks); }

        /// <summary>null si el trace no es 2.5 (sin segundos_por_tick): el movimiento de siempre, tick a tick.</summary>
        public static CellSpans From(TraceData data)
        {
            if (data.SecondsPerTick == null) return null;
            int k = 1;
            if (data.Json["config"]?["real"]?["ticks_por_celda"] is JObject perType)
                foreach (var type in perType.Properties())
                    foreach (var mode in ((JObject)type.Value).Properties())
                        k = Mathf.Max(k, (int)mode.Value);
            var spans = new CellSpans(k);
            var ticks = new List<int>(data.Changes.Keys);
            ticks.Sort();
            foreach (int tick in ticks)
                foreach (var e in data.Changes[tick])
                {
                    if ((string)e["tipo"] != "AGENTE" || e["set"]?["pose"] is not JObject pose) continue;
                    string id = (string)e["id"];
                    if (!spans.changes.TryGetValue(id, out var list)) spans.changes[id] = list = new List<(int, AgentState)>();
                    list.Add((tick, new AgentState { X = (int)pose["x"], Y = (int)pose["y"], Orientation = (string)pose["orientacion"] }));
                }
            return spans;
        }

        public int MaxTicks => maxTicks;

        /// <summary>Pose en el tick + fracción si el agente está cruzando hacia una celda vecina; false si está quieto
        /// (o el siguiente cambio no es a una vecina) y la pose sale del resto de las reglas.</summary>
        public bool TryPose(FieldGrid grid, string agent, int tick, float fraction, out VehiclePose pose)
        {
            pose = default;
            if (!changes.TryGetValue(agent, out var list) || list.Count < 2) return false;
            int lo = 0, hi = list.Count - 1;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) / 2;
                if (list[mid].tick <= tick) lo = mid; else hi = mid - 1;
            }
            if (list[lo].tick > tick || lo + 1 >= list.Count) return false;
            var (t0, from) = list[lo];
            var (t1, to) = list[lo + 1];
            if (Mathf.Abs(to.X - from.X) + Mathf.Abs(to.Y - from.Y) != 1) return false;
            float start = Mathf.Max(t0, t1 - maxTicks);
            float now = tick + fraction;
            if (now < start) return false;
            pose = VehicleMotion.Sample(grid, from, to, Mathf.Clamp01((now - start) / (t1 - start)));
            return true;
        }
    }
}
