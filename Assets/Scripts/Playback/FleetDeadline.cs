using System;
using System.Globalization;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace HarvestSim.Visualization
{
    /// <summary>Un plazo escrito por el usuario: en días (de trabajo) o en horas de trabajo.</summary>
    public readonly struct HarvestDeadline
    {
        public readonly double? Days, Hours;
        HarvestDeadline(double? days, double? hours) { Days = days; Hours = hours; }
        public static HarvestDeadline InDays(double days) => new(days, null);
        public static HarvestDeadline InHours(double hours) => new(null, hours);
        /// <summary>Horas de trabajo del plazo con días de `hoursPerDay` horas.</summary>
        public double WorkHours(double hoursPerDay) => Hours ?? Days.Value * hoursPerDay;
    }

    /// <summary>Respuesta de POST /api/flota_por_plazo: la flota elegida y si terminó dentro del plazo.</summary>
    public sealed class FleetChoice
    {
        public int Harvesters, Carts, Days;
        public double DeadlineHours, HoursPerDay = 8, EstimatedHours;
        public double? DeadlineDays, SimulatedHours, Profit;
        public bool Fits, DeadlineToSpare;
        public int Tried;
        public string Tries;  // "2+1 (1 h 20 min), 3+1 (1 h)"
        public JObject Changes;
    }

    /// <summary>
    /// Flota por plazo (mapas reales: El Pueblito y medio círculo). Antes de simular se escribe cuánto tiempo hay para
    /// cosechar antes de que el grano se eche a perder: «2 semanas», «14 días» (8 h de trabajo al día) o «5 h». El
    /// servidor (harvest_sim, datos/flota.py) estima las flotas, elige la de mayor ganancia que termina a tiempo (renta y
    /// grano perdido por día de retraso) y la verifica simulando. Aquí solo se lee lo escrito, se arman las peticiones y
    /// se muestran las respuestas: se prueba en EditMode, sin red.
    /// </summary>
    public static class FleetDeadline
    {
        static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
        public const double MaxDays = 30, MaxHours = MaxDays * 24, DefaultHoursPerDay = 8;
        const string Num = @"(\d+(?:[.,]\d+)?)";

        /// <summary>«2 semanas», «14 días», «14 d», «14» (sin unidad: días), «5 h», «1:30» o «90 min». Vacío: sin plazo
        /// (la flota del escenario).</summary>
        public static bool TryParse(string text, out HarvestDeadline? deadline, out string error)
        {
            deadline = null; error = null;
            string s = Regex.Replace((text ?? "").Trim().ToLowerInvariant(), @"\s+", " ");
            if (s.Length == 0) return true;
            Match m;
            if ((m = Regex.Match(s, $@"^{Num} ?(semanas?|sem|s)$")).Success) deadline = HarvestDeadline.InDays(Number(m) * 7);
            else if ((m = Regex.Match(s, $@"^{Num} ?(d[ií]as?|d)?$")).Success) deadline = HarvestDeadline.InDays(Number(m));
            else if ((m = Regex.Match(s, $@"^{Num} ?(h|hr|hrs|horas?)$")).Success) deadline = HarvestDeadline.InHours(Number(m));
            else if ((m = Regex.Match(s, $@"^{Num} ?min(utos)?$")).Success) deadline = HarvestDeadline.InHours(Number(m) / 60);
            else if ((m = Regex.Match(s, @"^(\d{1,3}):([0-5]\d)$")).Success)
                deadline = HarvestDeadline.InHours(int.Parse(m.Groups[1].Value, Invariant) + int.Parse(m.Groups[2].Value, Invariant) / 60.0);
            else
            {
                error = "Escribe el plazo como «2 semanas», «14 días» o «14»; también en horas de trabajo: «5 h» o «1:30».";
                return false;
            }
            var d = deadline.Value;
            if ((d.Days ?? d.Hours) <= 0 || d.Days > MaxDays + 1e-9 || d.Hours > MaxHours + 1e-9)
            {
                deadline = null;
                error = $"El plazo debe ser mayor que 0 y de {MaxDays:0} días o menos.";
                return false;
            }
            return true;
        }

        static double Number(Match m) => double.Parse(m.Groups[1].Value.Replace(',', '.'), NumberStyles.Float, Invariant);

        /// <summary>«1 h 30 min», «45 min», «2 h», «112 h».</summary>
        public static string Duration(double hours)
        {
            int total = (int)Math.Round(hours * 60);
            int h = total / 60, m = total % 60;
            return h == 0 ? $"{m} min" : m == 0 ? $"{h} h" : $"{h} h {m} min";
        }

        /// <summary>«14 días», «1 día», «1.5 días».</summary>
        public static string DaysText(double days) =>
            $"{Math.Round(days, 2).ToString("0.##", Invariant)} día{(Math.Abs(days - 1) < 1e-9 ? "" : "s")}";

        static string Weeks(double days) =>
            days >= 7 && Math.Abs(days % 7) < 1e-9 ? $" ({days / 7:0} semana{(Math.Abs(days - 7) < 1e-9 ? "" : "s")})" : "";

        public static string RequestBody(string scenario, string strategy, int seed, HarvestDeadline deadline)
        {
            var body = new JObject { ["escenario"] = scenario, ["estrategia"] = strategy, ["seed"] = seed, ["verificar"] = true };
            if (deadline.Days is double days) body["plazo_dias"] = days;
            else body["limite_h"] = deadline.Hours;
            return body.ToString(Newtonsoft.Json.Formatting.None);
        }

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
                throw new FormatException("respuesta de flota por plazo inválida");
            var choice = new FleetChoice
            {
                Harvesters = (int)o["cosechadoras"], Carts = (int)o["carros"], Days = (int?)o["dias"] ?? 1,
                DeadlineHours = (double?)o["plazo_h"] ?? 0, HoursPerDay = (double?)o["horas_por_dia"] ?? DefaultHoursPerDay,
                DeadlineDays = (double?)o["plazo_dias"], EstimatedHours = (double?)o["horas_estimadas"] ?? 0,
                SimulatedHours = (double?)o["horas_simuladas"], Profit = (double?)o["ganancia_cosecha"],
                Fits = (bool?)o["alcanza"] ?? false, DeadlineToSpare = (bool?)o["sobra_plazo"] ?? false,
                Changes = o["cambios"] as JObject,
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

        /// <summary>El plazo en palabras: «14 días (2 semanas) · 8 h de trabajo al día = 112 h» o «1 h 30 min de trabajo».</summary>
        static string DeadlineText(double? days, double workHours, double hoursPerDay) => days is double d
            ? $"{DaysText(d)}{Weeks(d)} · {hoursPerDay.ToString("0.#", Invariant)} h de trabajo al día = {Duration(workHours)}"
            : $"{Duration(workHours)} de trabajo";

        /// <summary>Lo que muestra el panel al terminar.</summary>
        public static string ResultText(FleetChoice c)
        {
            double hours = c.SimulatedHours ?? c.EstimatedHours;
            string time = c.SimulatedHours != null ? "cosechan todo en " + Duration(hours) : "≈" + Duration(hours) + " estimadas";
            string day = $"{(c.Days == 1 ? "el primer día" : $"en {c.Days} días")}";
            string plazo = DeadlineText(c.DeadlineDays, c.DeadlineHours, c.HoursPerDay);
            string profit = c.Profit is double p ? $" · ganancia {p.ToString("N0", Invariant)} MXN" : "";
            string head = c.Fits
                ? $"<b>{Fleet(c.Harvesters, c.Carts)}</b>: {time}, {day}. Plazo: {plazo}{profit}"
                : $"<b>Ninguna flota termina dentro del plazo</b> ({plazo}). La más rápida probada: {Fleet(c.Harvesters, c.Carts)}, {time}";
            string spare = c.Fits && c.DeadlineToSpare
                ? $"\n<size=85%>Hasta 1 cosechadora y 1 carro terminan dentro del plazo: el plazo no obliga a rentar más; se elige la de mayor ganancia.</size>"
                : "";
            string tries = c.Tried > 1 ? $"\n<size=85%>Se simularon {c.Tried}: {c.Tries}.</size>" : "";
            return head + spare + tries;
        }

        /// <summary>Texto bajo el campo mientras no se ha simulado: qué pasa con el plazo escrito o vacío.</summary>
        public static string Hint(ScenarioInfo info, string text)
        {
            if (info == null || !info.FleetByDeadline) return "";
            string base_ = info.BaseHarvesters is int c && info.BaseCarts is int k ? $" ({c}+{k})" : "";
            if (!TryParse(text, out var deadline, out string error)) return error;
            if (deadline is not HarvestDeadline d)
                return $"Vacío: la flota del escenario{base_}. Escribe el plazo antes de que se eche a perder («2 semanas», «14 días») y se elige la flota.";
            double perDay = info.HoursPerDay ?? DefaultHoursPerDay;
            return $"Plazo: {DeadlineText(d.Days, d.WorkHours(perDay), perDay)}. Al simular se elige la flota de mayor ganancia que termina a tiempo, y se verifica simulando.";
        }

        public static string TraceLabel(string scenario, string strategy, int seed, FleetChoice c) =>
            $"{scenario}__{strategy}__seed{seed}__{c.Harvesters}+{c.Carts}";
    }
}
