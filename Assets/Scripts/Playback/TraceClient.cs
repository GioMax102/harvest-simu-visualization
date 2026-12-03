using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Networking;

namespace HarvestSim.Visualization
{
    public sealed class TraceClient : MonoBehaviour
    {
        public string baseUrl = "http://127.0.0.1:8000";
        [Tooltip("Segundos de espera para una simulación: un campo de 60×40 tarda alrededor de 1.5 min en el servidor.")]
        public int simulationTimeout = 300;
        public PlaybackController controller;
        bool busy;
        bool serverHealthy;

        IEnumerator Start()
        {
            if (!controller) controller = GetComponent<PlaybackController>();
            if (!controller || !controller.hud) yield break;
            controller.hud.BindClient(this);
            yield return RefreshScenariosRoutine();
        }

        public void RefreshScenarios()
        {
            if (!busy) StartCoroutine(RefreshScenariosRoutine());
        }

        IEnumerator RefreshScenariosRoutine()
        {
            SetBusy(true);
            controller.hud.SetServerState(ServerState.Checking);
            serverHealthy = false;
            yield return CheckHealth();
            if (serverHealthy) yield return GetScenarios();
            if (serverHealthy) yield return GetFieldLimits();
            controller.hud.SetServerState(serverHealthy ? ServerState.Online : ServerState.Offline);
            SetBusy(false);
        }

        void SetBusy(bool value)
        {
            busy = value;
            controller.hud.simulateButton.interactable = !value;
            controller.hud.refreshScenariosButton.interactable = !value;
            SyncFieldButtons();
        }

        void LoadLocalAfterError(string message)
        {
            controller.LoadTrace(controller.initialTrace);
            controller.hud.ShowStatus(message + (controller.Playback != null
                ? "; trace local cargado." : "; no se pudo cargar el trace local: " + controller.hud.errorText.text));
        }

        static IEnumerator Request(string url, int timeout, Action<string, string> completed, string jsonBody = null)
        {
            UnityWebRequest request = null;
            UnityWebRequestAsyncOperation operation = null;
            string error = null;
            try
            {
                if (jsonBody == null) request = UnityWebRequest.Get(url);
                else
                {
                    request = new UnityWebRequest(url, "POST")
                    {
                        uploadHandler = new UploadHandlerRaw(System.Text.Encoding.UTF8.GetBytes(jsonBody)),
                        downloadHandler = new DownloadHandlerBuffer()
                    };
                    request.SetRequestHeader("Content-Type", "application/json");
                }
                request.timeout = timeout;
                operation = request.SendWebRequest();
            }
            catch (Exception exception) { error = exception.Message; }
            using (request)
            {
                if (error == null)
                {
                    yield return operation;
                    if (request.result != UnityWebRequest.Result.Success)
                        error = ErrorText(request.error, request.downloadHandler?.text);
                }
                string body = error == null ? request.downloadHandler.text : null;
                completed(body, error);
            }
        }

        IEnumerator CheckHealth()
        {
            string body = null, requestError = null;
            yield return Request((baseUrl ?? "").TrimEnd('/') + "/api/salud", 5,
                (response, error) => { body = response; requestError = error; });
            if (requestError != null)
            {
                LoadLocalAfterError("Servidor no disponible: " + requestError);
                yield break;
            }
            try
            {
                var health = JObject.Parse(body);
                serverHealthy = (string)health["estado"] == "ok" && (string)health["schema_version"] is "2.2" or "2.3" or "2.4" or "2.5";
                if (!serverHealthy) LoadLocalAfterError("El servidor no ofrece el contrato trace 2.2");
            }
            catch (Exception error)
            {
                LoadLocalAfterError("No se pudo leer la salud del servidor: " + error.Message);
            }
        }

        IEnumerator GetScenarios()
        {
            string body = null, requestError = null;
            yield return Request((baseUrl ?? "").TrimEnd('/') + "/api/escenarios", 5,
                (response, error) => { body = response; requestError = error; });
            if (requestError != null)
            {
                LoadLocalAfterError("Servidor no disponible: " + requestError);
                yield break;
            }
            try
            {
                // títulos, grupos, descripciones y estrategia sugerida (config/catalogo_escenarios.json en harvest_sim)
                controller.hud.SetScenarios(ScenarioCatalog.Parse(JToken.Parse(body)));
                if (controller.hud.scenarioDropdown && !strategiesListener)
                {
                    controller.hud.scenarioDropdown.onValueChanged.AddListener(_ => SyncStrategies());
                    if (controller.hud.strategyDropdown)
                        controller.hud.strategyDropdown.onValueChanged.AddListener(_ => controller.hud.RefreshStrategyTooltip());
                    strategiesListener = true;
                }
                controller.hud.ClearError();
            }
            catch (Exception error)
            {
                LoadLocalAfterError("No se pudo leer la lista de escenarios: " + error.Message);
            }
        }

        bool strategiesListener;

        /// <summary>Al cambiar de escenario: sus estrategias (M1: las aprendidas solo donde hay tabla entrenada), con la
        /// sugerida puesta, su descripción y la semilla según tenga azar.</summary>
        void SyncStrategies() => controller.hud.ApplyScenarioSelection(suggestStrategy: true);

        /// <summary>Lee la respuesta de /api/escenarios: nombres y, por escenario, sus estrategias (si el servidor
        /// no las da por escenario, se usa la lista general "estrategias").</summary>
        public static (List<string> names, Dictionary<string, List<string>> strategies) ParseScenarios(JToken response)
        {
            var entries = response is JArray array ? array : response["escenarios"] as JArray;
            if (entries == null) throw new FormatException("lista de escenarios inválida");
            static List<string> Texts(JToken token) =>
                token is JArray list ? list.Where(t => t.Type == JTokenType.String).Select(t => (string)t).ToList() : null;
            var general = response is JObject root ? Texts(root["estrategias"]) : null;
            var names = new List<string>();
            var strategies = new Dictionary<string, List<string>>();
            foreach (var entry in entries)
            {
                string name = entry.Type == JTokenType.String ? (string)entry : (string)entry["nombre"];
                if (string.IsNullOrWhiteSpace(name)) continue;
                names.Add(name);
                var own = entry is JObject item ? Texts(item["estrategias"]) : null;
                if ((own ?? general) is { Count: > 0 } chosen) strategies[name] = chosen;
            }
            if (names.Count == 0) throw new FormatException("lista de escenarios vacía");
            return (names, strategies);
        }

        public void Simulate()
        {
            if (busy) return;
            if (!int.TryParse(controller.hud.seedInput.text, out int seed) || seed < 0)
            {
                controller.hud.ShowStatus("La semilla debe ser un entero no negativo.");
                return;
            }
            // el Id interno, no el texto de la opción (que es el título)
            string scenario = controller.hud.SelectedScenarioId;
            string strategy = controller.hud.SelectedStrategyId;
            string limit = controller.hud.FleetLimitText;
            if (limit != null)
            {
                if (!FleetDeadline.TryParse(limit, out HarvestDeadline? deadline, out string error))
                {
                    controller.hud.ShowFleetResult($"<color={HudFormat.Bad}>{error}</color>");
                    controller.hud.ShowStatus(error);
                    return;
                }
                if (deadline is HarvestDeadline d) { StartCoroutine(GetTraceWithinLimit(scenario, strategy, seed, d)); return; }
            }
            StartCoroutine(GetTrace(scenario, strategy, seed));
        }

        [Tooltip("Segundos de espera para elegir la flota por plazo: simula hasta 3 flotas (El Pueblito tarda ~40 s cada una).")]
        public int fleetLimitTimeout = 600;

        /// <summary>Plazo para cosechar: el servidor elige y verifica la flota (POST /api/flota_por_plazo) y luego se
        /// pide el trace de esa flota (POST /api/simulaciones con sus «cambios», ya en la caché del servidor).</summary>
        IEnumerator GetTraceWithinLimit(string scenario, string strategy, int seed, HarvestDeadline deadline)
        {
            SetBusy(true);
            string title = controller.hud.Catalog.Find(scenario)?.Title ?? scenario;
            string root = (baseUrl ?? "").TrimEnd('/');
            string limit = deadline.Days is double days ? FleetDeadline.DaysText(days) : FleetDeadline.Duration(deadline.Hours.Value);
            controller.hud.SetServerState(ServerState.Simulating, $"Eligiendo la flota para {limit}…");
            controller.hud.ShowFleetResult($"Eligiendo la flota de mayor ganancia que cosecha {title} en {limit}: estima las flotas y simula la elegida para verificarla…");
            string body = null, requestError = null;
            yield return Request(root + "/api/flota_por_plazo", Mathf.Max(60, fleetLimitTimeout),
                (response, error) => { body = response; requestError = error; }, FleetDeadline.RequestBody(scenario, strategy, seed, deadline));
            FleetChoice choice = null;
            if (requestError == null)
            {
                try { choice = FleetDeadline.Parse(JToken.Parse(body)); }
                catch (Exception e) { requestError = e.Message; }
            }
            if (choice != null)
            {
                controller.hud.SetServerState(ServerState.Simulating, $"Simulando {title} con {choice.Harvesters}+{choice.Carts}…");
                yield return Request(root + "/api/simulaciones", Mathf.Max(30, simulationTimeout),
                    (response, error) => { body = response; requestError = error; }, FleetDeadline.SimulationBody(scenario, strategy, seed, choice));
                if (requestError == null) controller.LoadTraceJson(body, FleetDeadline.TraceLabel(scenario, strategy, seed, choice));
            }
            if (requestError != null || controller.Playback == null)
            {
                string error = requestError ?? controller.hud.errorText.text;
                controller.hud.ShowFleetResult($"<color={HudFormat.Bad}>No se pudo elegir la flota: {error}</color>");
                LoadLocalAfterError("No se pudo simular " + scenario + " con plazo: " + error);
            }
            else controller.hud.ShowFleetResult(FleetDeadline.ResultText(choice));
            controller.hud.SetServerState(requestError == null ? ServerState.Online : ServerState.Offline);
            SetBusy(false);
        }

        /// <summary>GET /api/escenarios/{id}/trace?seed=&amp;estrategia=, con los Id internos.</summary>
        public static string TraceUrl(string baseUrl, string scenarioId, string strategyId, int seed) =>
            (baseUrl ?? "").TrimEnd('/') + "/api/escenarios/" + Uri.EscapeDataString(scenarioId) +
            "/trace?seed=" + seed + "&estrategia=" + Uri.EscapeDataString(strategyId);

        IEnumerator GetTrace(string scenario, string strategy, int seed)
        {
            SetBusy(true);
            string title = controller.hud.Catalog.Find(scenario)?.Title ?? scenario;
            controller.hud.SetServerState(ServerState.Simulating, $"Simulando {title}…");
            string url = TraceUrl(baseUrl, scenario, strategy, seed);
            string body = null, requestError = null;
            yield return Request(url, Mathf.Max(30, simulationTimeout), (response, error) => { body = response; requestError = error; });
            if (requestError == null) controller.LoadTraceJson(body, $"{scenario}__{strategy}__seed{seed}");
            if (requestError != null || controller.Playback == null)
            {
                string error = requestError ?? controller.hud.errorText.text;
                LoadLocalAfterError("No se pudo simular " + scenario + ": " + error);
            }
            controller.hud.SetServerState(requestError == null ? ServerState.Online : ServerState.Offline);
            SetBusy(false);
        }

        /// <summary>El mensaje del servidor (FastAPI: {"detail": {"mensaje", "errores"}}) o el error de red.</summary>
        public static string ErrorText(string networkError, string body)
        {
            try
            {
                var detail = string.IsNullOrEmpty(body) ? null : JObject.Parse(body)["detail"];
                if (detail is JObject d)
                    return (string)d["mensaje"] + (d["errores"] is JArray { Count: > 0 } e ? ": " + string.Join("; ", e.Select(x => x.ToString())) : "");
                if (detail is JArray list && list.Count > 0) return (string)list[0]["msg"] ?? list[0].ToString();
                if (detail != null) return detail.ToString();
            }
            catch (Exception) { }
            return networkError ?? "Error de conexión";
        }

        // ---------------------------------------------------------------- campo nuevo (plan de costos y flota, F8)

        [Tooltip("Cada cuántos segundos se pregunta por el avance de una recomendación.")]
        public float recommendationPollSeconds = 2;
        bool recommending;
        string dashboardUrl;
        (int harvesters, int carts)? recommendedFleet;

        FieldPanel Field => controller && controller.hud ? controller.hud.fieldPanel : null;

        void SyncFieldButtons()
        {
            if (Field) Field.SetBusy(busy, recommendedFleet != null && !recommending, dashboardUrl != null);
            if (Field && Field.recommendButton) Field.recommendButton.interactable = !busy && !recommending;
        }

        IEnumerator GetFieldLimits()
        {
            if (!Field) yield break;
            string body = null, requestError = null;
            yield return Request((baseUrl ?? "").TrimEnd('/') + "/api/campos/limites", 5,
                (response, error) => { body = response; requestError = error; });
            try { Field.SetLimits(requestError == null ? FieldLimits.Parse(JToken.Parse(body)) : new FieldLimits()); }
            catch (Exception) { Field.SetLimits(new FieldLimits()); }
            SyncFieldButtons();
        }

        int Seed() => controller.hud.seedInput && int.TryParse(controller.hud.seedInput.text, out int seed) && seed >= 0 ? seed : 0;

        public void SimulateField()
        {
            if (!Field) return;
            if (!Field.TryRead(out var input, out string error)) { Field.ShowStatus(error); return; }
            if (busy) { Field.ShowStatus("Espera a que termine la petición en curso."); return; }
            StartCoroutine(SimulateFieldRoutine(input, Field.Harvesters, Field.Carts, Seed()));
        }

        IEnumerator SimulateFieldRoutine(FieldInput input, int harvesters, int carts, int seed)
        {
            SetBusy(true);
            string what = $"{input.Hectares:0.#} ha con {harvesters}+{carts}";
            controller.hud.SetServerState(ServerState.Simulating, $"Simulando {what}…");
            Field.ShowStatus($"Simulando {what}… (100 ha tardan unos 3 min)");
            string body = null, requestError = null;
            yield return Request((baseUrl ?? "").TrimEnd('/') + "/api/simulaciones", Mathf.Max(60, simulationTimeout * 4),
                (response, error) => { body = response; requestError = error; }, FieldRequests.SimulationBody(input, harvesters, carts, seed));
            if (requestError == null) controller.LoadTraceJson(body, FieldRequests.TraceLabel(input, harvesters, carts, seed));
            if (requestError != null || controller.Playback == null)
            {
                Field.ShowStatus("No se pudo simular el campo: " + (requestError ?? controller.hud.errorText.text));
                controller.hud.SetServerState(requestError == null ? ServerState.Online : ServerState.Offline);
            }
            else
            {
                dashboardUrl = FieldRequests.SimulationDashboardUrl(baseUrl, input, harvesters, carts, seed);
                Field.ShowStatus($"Listo: {what}. «Dashboard» abre sus costos y su ganancia en el navegador.");
                controller.hud.SetServerState(ServerState.Online);
            }
            SetBusy(false);
        }

        public void RecommendFleet()
        {
            if (!Field) return;
            if (!Field.TryRead(out var input, out string error)) { Field.ShowStatus(error); return; }
            if (busy || recommending) { Field.ShowStatus("Espera a que termine la petición en curso."); return; }
            StartCoroutine(RecommendRoutine(input));
        }

        IEnumerator RecommendRoutine(FieldInput input)
        {
            recommending = true; recommendedFleet = null;
            SyncFieldButtons();
            Field.ShowStatus("Pidiendo la recomendación…");
            string root = (baseUrl ?? "").TrimEnd('/');
            string body = null, requestError = null;
            yield return Request(root + "/api/recomendaciones", 15, (response, error) => { body = response; requestError = error; },
                FieldRequests.RecommendationBody(input, Field.Limits));
            RecommendationStatus status = null;
            if (requestError == null)
            {
                try { status = FieldRequests.ParseStatus(JToken.Parse(body)); }
                catch (Exception e) { requestError = e.Message; }
            }
            if (status != null) dashboardUrl = FieldRequests.RecommendationDashboardUrl(baseUrl, status.Id);
            while (requestError == null && status is { Finished: false })
            {
                Field.ShowStatus(FieldRequests.StatusText(status));
                SyncFieldButtons();
                yield return new WaitForSecondsRealtime(Mathf.Max(.2f, recommendationPollSeconds));
                yield return Request(root + "/api/recomendaciones/" + Uri.EscapeDataString(status.Id), 10,
                    (response, error) => { body = response; requestError = error; });
                if (requestError != null) break;
                try { status = FieldRequests.ParseStatus(JToken.Parse(body)); }
                catch (Exception e) { requestError = e.Message; }
            }
            if (requestError != null) Field.ShowStatus("No se pudo recomendar: " + requestError);
            else
            {
                recommendedFleet = status.Recommended;
                Field.ShowStatus(FieldRequests.StatusText(status));
            }
            recommending = false;
            SyncFieldButtons();
        }

        /// <summary>Simula la flota recomendada en el mismo campo, para verla trabajar.</summary>
        public void PlayRecommended()
        {
            if (recommendedFleet is not (int c, int k) || !Field) return;
            Field.SetFleet(c, k);
            SimulateField();
        }

        public void OpenDashboard()
        {
            if (!string.IsNullOrEmpty(dashboardUrl)) Application.OpenURL(dashboardUrl);
        }
    }
}
