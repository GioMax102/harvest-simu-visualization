using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace HarvestSim.Visualization
{
    /// <summary>Un escenario como lo muestra el selector: el Id interno (lo que se manda al servidor) y sus textos.</summary>
    public sealed class ScenarioInfo
    {
        public string Id, Title, Description, Group, GroupLabel, SuggestedStrategy;
        public int GroupOrder = 999, Order = 999;
        public bool Recommended, Seeded = true;
        /// <summary>Admite «plazo para cosechar»: el servidor elige la flota (POST /api/flota_por_plazo).</summary>
        public bool FleetByDeadline;
        /// <summary>Horas de trabajo de un día de plazo (la jornada del escenario, 8 h); null sin tiempo real.</summary>
        public double? HoursPerDay;
        /// <summary>La flota del escenario (parametros.num_cosechadoras y num_carros), la que se usa sin límite.</summary>
        public int? BaseHarvesters, BaseCarts;
        public double? DurationSeconds;
        public List<string> Strategies = new();

        /// <summary>Texto de la opción: «El Pueblito · máquinas reales (recomendado)», «Estudio · …», «Prueba · …».</summary>
        public string Label => (string.IsNullOrEmpty(GroupLabel) ? "" : GroupLabel + " · ") + Title + (Recommended ? " (recomendado)" : "");
    }

    /// <summary>Una estrategia con su nombre para el usuario.</summary>
    public sealed class StrategyInfo
    {
        public string Id, Title, Description;
        public bool Recommended;
        public string Label => Title + (Recommended ? " (recomendada)" : "");
    }

    /// <summary>
    /// Plan del selector de escenarios (harvest_sim docs/planes/plan_selector_escenarios.md, S2): lee GET /api/escenarios.
    /// Con un servidor nuevo trae títulos, descripciones, grupos, orden, duración, azar y estrategia sugerida
    /// (config/catalogo_escenarios.json); con uno viejo, o con una lista de nombres, usa el nombre interno como título.
    /// Los textos viven solo en harvest_sim: Unity no guarda una copia.
    /// </summary>
    public sealed class ScenarioCatalog
    {
        public readonly List<ScenarioInfo> Scenarios = new();
        public readonly Dictionary<string, StrategyInfo> Strategies = new();

        public ScenarioInfo Find(string id) => Scenarios.FirstOrDefault(s => s.Id == id);
        public ScenarioInfo Recommended => Scenarios.FirstOrDefault(s => s.Recommended);

        public StrategyInfo Strategy(string id) =>
            id != null && Strategies.TryGetValue(id, out var info) ? info : new StrategyInfo { Id = id, Title = id };

        /// <summary>Catálogo mínimo sin servidor: los nombres tal cual, en el orden recibido.</summary>
        public static ScenarioCatalog FromNames(IEnumerable<string> names)
        {
            var catalog = new ScenarioCatalog();
            int order = 0;
            foreach (var name in names) catalog.Scenarios.Add(new ScenarioInfo { Id = name, Title = name, Order = order++ });
            return catalog;
        }

        public static ScenarioCatalog Parse(JToken response)
        {
            var entries = response is JArray array ? array : response?["escenarios"] as JArray;
            if (entries == null) throw new FormatException("lista de escenarios inválida");
            static List<string> Texts(JToken token) =>
                token is JArray list ? list.Where(t => t.Type == JTokenType.String).Select(t => (string)t).ToList() : null;
            var root = response as JObject;
            var general = root != null ? Texts(root["estrategias"]) : null;
            var groups = root?["grupos"] as JObject;
            var catalog = new ScenarioCatalog();
            int position = 0;
            foreach (var entry in entries)
            {
                string id = entry.Type == JTokenType.String ? (string)entry : (string)entry["nombre"];
                if (string.IsNullOrWhiteSpace(id)) continue;
                var item = entry as JObject;
                string group = (string)item?["grupo"];
                var groupInfo = group != null ? groups?[group] as JObject : null;
                var info = new ScenarioInfo
                {
                    Id = id,
                    Title = (string)item?["titulo"] is { Length: > 0 } title ? title : id,
                    Description = (string)item?["descripcion"] ?? "",
                    Group = group,
                    GroupLabel = (string)groupInfo?["etiqueta"] ?? "",
                    GroupOrder = (int?)groupInfo?["orden"] ?? 999,
                    Order = (int?)item?["orden"] ?? position,
                    Recommended = (bool?)item?["recomendado"] ?? false,
                    Seeded = (bool?)item?["con_azar"] ?? true,  // sin dato, la semilla se deja activa (como antes)
                    DurationSeconds = (double?)item?["duracion_aprox_s"],
                    SuggestedStrategy = (string)item?["estrategia_sugerida"],
                    FleetByDeadline = (bool?)item?["flota_por_plazo"] ?? false,
                    HoursPerDay = (double?)item?["horas_por_dia"],
                    BaseHarvesters = (int?)item?["parametros"]?["num_cosechadoras"],
                    BaseCarts = (int?)item?["parametros"]?["num_carros"],
                    Strategies = (item != null ? Texts(item["estrategias"]) : null) ?? general ?? new List<string>(),
                };
                catalog.Scenarios.Add(info);
                position++;
            }
            if (catalog.Scenarios.Count == 0) throw new FormatException("lista de escenarios vacía");
            // el servidor ya los manda ordenados; se reordena igual por si viene de otra fuente (estable)
            var sorted = catalog.Scenarios.Select((s, i) => (s, i)).OrderBy(p => p.s.GroupOrder).ThenBy(p => p.s.Order).ThenBy(p => p.i)
                .Select(p => p.s).ToList();
            catalog.Scenarios.Clear(); catalog.Scenarios.AddRange(sorted);
            if (root?["estrategias_info"] is JObject strategies)
                foreach (var pair in strategies)
                    catalog.Strategies[pair.Key] = new StrategyInfo
                    {
                        Id = pair.Key, Title = (string)pair.Value["titulo"] ?? pair.Key,
                        Description = (string)pair.Value["descripcion"] ?? "", Recommended = (bool?)pair.Value["recomendada"] ?? false
                    };
            return catalog;
        }

        /// <summary>«Tarda unos 40 s · la semilla cambia el resultado» (o «… · sin azar: la semilla no cambia nada»).</summary>
        public static string Summary(ScenarioInfo info)
        {
            if (info == null) return "";
            var parts = new List<string>();
            if (info.DurationSeconds is double seconds)
                parts.Add(seconds < 2 ? "Tarda menos de 2 s" : seconds < 90
                    ? $"Tarda unos {Math.Round(seconds).ToString(CultureInfo.InvariantCulture)} s"
                    : $"Tarda unos {Math.Round(seconds / 60).ToString(CultureInfo.InvariantCulture)} min");
            parts.Add(info.Seeded ? "la semilla cambia el resultado" : "sin azar: la semilla no cambia nada");
            string text = string.Join(" · ", parts);
            return char.ToUpperInvariant(text[0]) + text.Substring(1);
        }
    }
}
