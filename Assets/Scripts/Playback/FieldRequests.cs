using System;
using System.Globalization;
using Newtonsoft.Json.Linq;

namespace HarvestSim.Visualization
{
    /// <summary>Lo que el servidor acepta para un campo nuevo (GET /api/campos/limites).</summary>
    public sealed class FieldLimits
    {
        public double MinSide = 60, MaxHectares = 200, DefaultHectares = 100, WorkdayHours = 10;
        public int MaxHarvesters = 4, MaxCarts = 4, MaxDeadlineDays = 30;

        public static FieldLimits Parse(JToken json)
        {
            var limits = new FieldLimits();
            if (json is not JObject o) return limits;
            limits.MinSide = (double?)o["lado_minimo_m"] ?? limits.MinSide;
            limits.MaxHectares = (double?)o["hectareas_max"] ?? limits.MaxHectares;
            limits.DefaultHectares = (double?)o["hectareas_por_defecto"] ?? limits.DefaultHectares;
            limits.WorkdayHours = (double?)o["jornada_h"] ?? limits.WorkdayHours;
            limits.MaxHarvesters = (int?)o["max_cosechadoras"] ?? limits.MaxHarvesters;
            limits.MaxCarts = (int?)o["max_carros"] ?? limits.MaxCarts;
            limits.MaxDeadlineDays = (int?)o["plazo_dias_max"] ?? limits.MaxDeadlineDays;
            return limits;
        }

        /// <summary>Lado del cuadrado del área por defecto (100 ha → 1000 m).</summary>
        public double DefaultSide => Math.Round(Math.Sqrt(DefaultHectares * 1e4));
    }

    /// <summary>Un campo pedido desde el panel, ya validado.</summary>
    public readonly struct FieldInput
    {
        public readonly double Length, Width;
        public readonly int? DeadlineDays;
        public FieldInput(double length, double width, int? deadlineDays) { Length = length; Width = width; DeadlineDays = deadlineDays; }
        public double Hectares => Length * Width / 1e4;
    }

    /// <summary>Estado de una recomendación (GET /api/recomendaciones/{id}).</summary>
    public sealed class RecommendationStatus
    {
        public string Id, State, Error;
        public int Done, PlaceInQueue;
        public int? Total;
        public (int harvesters, int carts)? Recommended;
        public bool Tie;
        public double? Profit, Hours;
        public string Discarded;  // descartadas por el plazo, "1+1 (17.8 h)"
        public bool Finished => State is "terminada" or "error";
    }

    /// <summary>
    /// Plan de costos y flota, F8 (harvest_sim docs/planes/plan_finanzas_flota.md D8): el panel «Campo nuevo» arma las
    /// peticiones y lee las respuestas; las cuentas y la recomendación las hace el servidor (Python). Sin red ni Unity:
    /// se prueba en EditMode.
    /// </summary>
    public static class FieldRequests
    {
        static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

        static bool TryNumber(string text, out double value) =>
            double.TryParse((text ?? "").Trim().Replace(',', '.'), NumberStyles.Float, Invariant, out value);

        /// <summary>Valida lo escrito en el panel contra los límites. El plazo vacío es «sin plazo».</summary>
        public static bool TryRead(string length, string width, string deadline, FieldLimits limits, out FieldInput input, out string error)
        {
            input = default; error = null;
            if (!TryNumber(length, out double l) || !TryNumber(width, out double w) || l <= 0 || w <= 0)
            {
                error = "Largo y ancho deben ser números positivos (metros).";
                return false;
            }
            if (Math.Min(l, w) < limits.MinSide)
            {
                error = $"El lado más corto debe medir al menos {limits.MinSide:0} m (la vuelta de cabecera no cabe).";
                return false;
            }
            double ha = l * w / 1e4;
            if (ha > limits.MaxHectares + 1e-9)
            {
                error = $"El campo mide {ha:0.#} ha y el límite es {limits.MaxHectares:0} ha (pequeña propiedad de temporal).";
                return false;
            }
            int? days = null;
            if (!string.IsNullOrWhiteSpace(deadline))
            {
                if (!int.TryParse(deadline.Trim(), NumberStyles.Integer, Invariant, out int d) || d < 1 || d > limits.MaxDeadlineDays)
                {
                    error = $"El plazo debe ser un número entero de días entre 1 y {limits.MaxDeadlineDays}, o vacío (sin plazo).";
                    return false;
                }
                days = d;
            }
            input = new FieldInput(l, w, days);
            return true;
        }

        /// <summary>Texto bajo las medidas: «100 ha · plazo de 2 días (20 h de cosecha)».</summary>
        public static string Summary(string length, string width, string deadline, FieldLimits limits)
        {
            if (!TryNumber(length, out double l) || !TryNumber(width, out double w) || l <= 0 || w <= 0) return "—";
            string ha = (l * w / 1e4).ToString("0.##", Invariant) + " ha";
            if (!int.TryParse((deadline ?? "").Trim(), out int d) || d < 1) return ha + " · sin plazo";
            return ha + $" · plazo de {d} día{(d == 1 ? "" : "s")} ({(d * limits.WorkdayHours).ToString("0.#", Invariant)} h de cosecha)";
        }

        static JObject Field(FieldInput input) => new() { ["largo_m"] = input.Length, ["ancho_m"] = input.Width };

        /// <summary>Cuerpo de POST /api/simulaciones (y /api/economia) para un campo generado.</summary>
        public static string SimulationBody(FieldInput input, int harvesters, int carts, int seed) => new JObject
        {
            ["campo"] = Field(input), ["cosechadoras"] = harvesters, ["carros"] = carts, ["seed"] = seed
        }.ToString(Newtonsoft.Json.Formatting.None);

        /// <summary>Cuerpo de POST /api/recomendaciones.</summary>
        public static string RecommendationBody(FieldInput input, FieldLimits limits)
        {
            var body = new JObject
            {
                ["campo"] = Field(input), ["max_cosechadoras"] = limits.MaxHarvesters, ["max_carros"] = limits.MaxCarts
            };
            if (input.DeadlineDays is int days) body["plazo_dias"] = days;
            return body.ToString(Newtonsoft.Json.Formatting.None);
        }

        static string Base(string baseUrl) => (baseUrl ?? "").TrimEnd('/');

        public static string SimulationDashboardUrl(string baseUrl, FieldInput input, int harvesters, int carts, int seed) =>
            Base(baseUrl) + "/dashboard/simulacion?largo_m=" + input.Length.ToString(Invariant) + "&ancho_m=" +
            input.Width.ToString(Invariant) + $"&cosechadoras={harvesters}&carros={carts}&seed={seed}";

        public static string RecommendationDashboardUrl(string baseUrl, string id) => Base(baseUrl) + "/dashboard/" + Uri.EscapeDataString(id);

        /// <summary>Etiqueta del trace de un campo generado: «campo_1000x1000__2+2__seed0».</summary>
        public static string TraceLabel(FieldInput input, int harvesters, int carts, int seed) =>
            $"campo_{input.Length.ToString("0", Invariant)}x{input.Width.ToString("0", Invariant)}__{harvesters}+{carts}__seed{seed}";

        public static RecommendationStatus ParseStatus(JToken json)
        {
            if (json is not JObject o || o["id"] == null || o["estado"] == null) throw new FormatException("estado de recomendación inválido");
            var status = new RecommendationStatus
            {
                Id = (string)o["id"], State = (string)o["estado"], Error = (string)o["error"],
                Done = (int?)o["avance"]?["hechas"] ?? 0, Total = (int?)o["avance"]?["total"],
                PlaceInQueue = (int?)o["lugar_en_fila"] ?? 0,
            };
            if (o["resultado"] is JObject r)
            {
                if (r["recomendada"] is JArray { Count: 2 } best)
                {
                    status.Recommended = ((int)best[0], (int)best[1]);
                    status.Tie = (bool?)r["empate"] ?? false;
                    foreach (var row in r["flotas"] as JArray ?? new JArray())
                        if (row["flota"] is JArray f && (int)f[0] == (int)best[0] && (int)f[1] == (int)best[1])
                        {
                            status.Profit = (double?)row["ganancia_media"];
                            status.Hours = (double?)row["horas_medias"];
                        }
                }
                var discarded = r["fuera_de_plazo"] as JArray;
                if (discarded is { Count: > 0 })
                {
                    var parts = new System.Collections.Generic.List<string>();
                    foreach (var f in discarded)
                        parts.Add($"{f["flota"][0]}+{f["flota"][1]} ({((double)f["horas_max"]).ToString("0.#", Invariant)} h)");
                    status.Discarded = string.Join(", ", parts);
                }
            }
            return status;
        }

        /// <summary>Lo que el panel muestra mientras corre y al terminar.</summary>
        public static string StatusText(RecommendationStatus s)
        {
            switch (s.State)
            {
                case "en_fila":
                    return $"En fila (lugar {s.PlaceInQueue}): otra recomendación está corriendo.";
                case "corriendo":
                    return s.Total is int total && total > 0
                        ? $"Recomendando… {s.Done} de {total} corridas ({100 * s.Done / total}%)."
                        : "Recomendando… estimando las flotas.";
                case "error":
                    return "La recomendación falló: " + s.Error;
                case "terminada" when s.Recommended is (int c, int k):
                    string profit = s.Profit is double p ? $" · ganancia de la cosecha {p.ToString("N0", Invariant)} MXN" : "";
                    string hours = s.Hours is double h ? $" · {h.ToString("0.#", Invariant)} h" : "";
                    string tie = s.Tie ? "\n<size=85%>Empata con otra flota; se recomienda la más barata.</size>" : "";
                    string discarded = s.Discarded != null ? $"\n<size=85%>Fuera de plazo: {s.Discarded}.</size>" : "";
                    return $"<b>Recomendada: {c} cosechadora{(c == 1 ? "" : "s")} y {k} carro{(k == 1 ? "" : "s")}</b>{hours}{profit}{tie}{discarded}";
                case "terminada":
                    return "Ninguna flota termina dentro del plazo" + (s.Discarded != null ? $" (las más rápidas: {s.Discarded})" : "") +
                           ". Alarga el plazo o la jornada.";
                default:
                    return s.State;
            }
        }
    }
}
