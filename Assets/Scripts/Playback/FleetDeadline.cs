using System;
using System.Globalization;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace HarvestSim.Visualization
{
    /// <summary>Respuesta de POST /api/flota_por_limite: la flota elegida y si terminó dentro del límite.</summary>
    public sealed class FleetChoice
    {
        public int Harvesters, Carts;
        public double LimitHours, EstimatedHours;
        public double? SimulatedHours, RentCost;
        public bool Fits;
        public int Tried;
        public string Tries;  // "2+1 (1.6 h), 2+2 (1.3 h)"
        public JObject Changes;
    }

    /// <summary>
    /// Flota por límite de tiempo (mapas reales: El Pueblito y medio círculo). Antes de simular se escribe el límite
    /// en horas; el servidor (harvest_sim, datos/flota.py) estima las 16 flotas, elige la más barata que termina a
    /// tiempo y la verifica simulando. Aquí solo se arma la petición y se leen y muestran las respuestas: se prueba en
    /// EditMode, sin red.
    /// </summary>
    public static class FleetDeadline
    {
        static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
        public const double MaxHours = 8;

        /// <summary>«1.5», «1,5», «1:30», «90 min» o «2 h» → horas. Vacío: sin límite (la flota del escenario).</summary>
        public static bool TryParseHours(string text, out double? hours, out string error)
        {
            hours = null; error = null;
            string s = (text ?? "").Trim().ToLowerInvariant();
            if (s.Length == 0) return true;
            double value;
            var clock = Regex.Match(s, @"^(\d{1,2}):(\d{1,2})$");
            var minutes = Regex.Match(s, @"^(\d+(?:[.,]\d+)?)\s*min(utos)?$");
            var plain = Regex.Match(s, @"^(\d+(?:[.,]\d+)?)\s*(h|hr|hrs|horas?)?$");
            if (clock.Success && int.Parse(clock.Groups[2].Value, Invariant) < 60)
                value = int.Parse(clock.Groups[1].Value, Invariant) + int.Parse(clock.Groups[2].Value, Invariant) / 60.0;
            else if (minutes.Success) value = Number(minutes.Groups[1].Value) / 60;
            else if (plain.Success) value = Number(plain.Groups[1].Value);
            else
            {
                error = "El límite de tiempo va en horas: 1.5, 1:30 o 90 min (vacío: la flota del escenario).";
                return false;
            }
            if (value <= 0 || value > MaxHours + 1e-9)
            {
                error = $"El límite de tiempo debe ser mayor que 0 y de {MaxHours:0} h o menos.";
                return false;
            }
            hours = value;
            return true;
        }

        static double Number(string text) => double.Parse(text.Replace(',', '.'), NumberStyles.Float, Invariant);

        /// <summary>«1 h 30 min», «45 min», «2 h».</summary>
        public static string Duration(double hours)
        {
            int total = (int)Math.Round(hours * 60);
            int h = total / 60, m = total % 60;
            return h == 0 ? $"{m} min" : m == 0 ? $"{h} h" : $"{h} h {m} min";
        }

        public static string RequestBody(string scenario, string strategy, int seed, double hours) => new JObject
        {
            ["escenario"] = scenario, ["estrategia"] = strategy, ["seed"] = seed, ["limite_h"] = hours, ["verificar"] = true
        }.ToString(Newtonsoft.Json.Formatting.None);

        /// <summary>Cuerpo de POST /api/simulaciones con la flota elegida (los «cambios» que devolvió el servidor):
        /// la misma configuración que ya simuló, así que sale de su caché.</summary>
        public static string SimulationBody(string scenario, string strategy, int seed, FleetChoice choice) => new JObject
        {
            ["escenario"] = scenario, ["estrategia"] = strategy, ["seed"] = seed,
            ["cambios"] = choice.Changes ?? new JObject { ["num_cosechadoras"] = choice.Harvesters, ["num_carros"] = choice.Carts }
        }.ToString(Newtonsoft.Json.Formatting.None);

        public static FleetChoice Parse(JToken json)
        {
            if (json is not JObject o || o["cosechadoras"] == null || o["carros"] == null)
                throw new FormatException("respuesta de flota por límite inválida");
            var choice = new FleetChoice
            {
                Harvesters = (int)o["cosechadoras"], Carts = (int)o["carros"],
                LimitHours = (double?)o["limite_h"] ?? 0, EstimatedHours = (double?)o["horas_estimadas"] ?? 0,
                SimulatedHours = (double?)o["horas_simuladas"], RentCost = (double?)o["costo_renta"],
                Fits = (bool?)o["alcanza"] ?? false, Changes = o["cambios"] as JObject,
            };
            if (o["probadas"] is JArray tried)
            {
                choice.Tried = tried.Count;
                var parts = new System.Collections.Generic.List<string>();
                foreach (var t in tried)
                    parts.Add($"{t["cosechadoras"]}+{t["carros"]} ({Duration((double)t["horas"])}" +
                              ((bool?)t["completa"] == false ? ", no terminó" : "") + ")");
                choice.Tries = string.Join(", ", parts);
            }
            return choice;
        }

        static string Fleet(int c, int k) => $"{c} cosechadora{(c == 1 ? "" : "s")} y {k} carro{(k == 1 ? "" : "s")}";

        /// <summary>Lo que muestra el panel al terminar.</summary>
        public static string ResultText(FleetChoice c)
        {
            string time = c.SimulatedHours is double h ? $"terminó en {Duration(h)}" : $"≈{Duration(c.EstimatedHours)} estimadas";
            string rent = c.RentCost is double r ? $" · renta {r.ToString("N0", Invariant)} MXN" : "";
            string head = c.Fits
                ? $"<b>{Fleet(c.Harvesters, c.Carts)}</b>: {time} (límite {Duration(c.LimitHours)}){rent}"
                : $"<b>Ninguna flota termina en {Duration(c.LimitHours)}.</b> La más rápida probada: {Fleet(c.Harvesters, c.Carts)}, {time}{rent}";
            string tries = c.Tried > 1 ? $"\n<size=85%>Se simularon {c.Tried}: {c.Tries}.</size>" : "";
            return head + tries;
        }

        /// <summary>Texto bajo el campo mientras no se ha simulado: qué pasa con el límite escrito o vacío.</summary>
        public static string Hint(ScenarioInfo info, string text)
        {
            if (info == null || !info.FleetByDeadline) return "";
            string base_ = info.BaseHarvesters is int c && info.BaseCarts is int k ? $" ({c}+{k})" : "";
            if (!TryParseHours(text, out var hours, out string error)) return error;
            return hours is double h
                ? $"Al simular se elige la flota más barata que cosecha todo en {Duration(h)} o menos, y se verifica simulando."
                : $"Vacío: la flota del escenario{base_}. Escribe un límite (1.5, 1:30, 90 min) para que se elija la flota.";
        }

        public static string TraceLabel(string scenario, string strategy, int seed, FleetChoice c) =>
            $"{scenario}__{strategy}__seed{seed}__{c.Harvesters}+{c.Carts}";
    }
}
