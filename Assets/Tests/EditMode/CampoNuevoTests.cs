using HarvestSim.Visualization;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace HarvestSim.Tests
{
    /// <summary>
    /// Plan de costos y flota, F8 (harvest_sim docs/planes/plan_finanzas_flota.md): el panel «Campo nuevo» valida las
    /// medidas contra los límites del servidor, arma las peticiones y lee el avance y el resultado de la recomendación.
    /// Los JSON imitan lo que devuelve harvest_sim/servidor.py (rutas /api/campos/limites y /api/recomendaciones).
    /// </summary>
    public class CampoNuevoTests
    {
        static readonly FieldLimits Limits = FieldLimits.Parse(JToken.Parse(
            "{'lado_minimo_m':60.0,'hectareas_max':200.0,'hectareas_por_defecto':100.0,'max_cosechadoras':4,'max_carros':4," +
            "'plazo_dias_max':30,'jornada_h':10.0,'modos_de_cobro':['hora','dia','ha']}"));

        [Test]
        public void LimitsComeFromTheServerWithSafeDefaults()
        {
            Assert.That((Limits.MinSide, Limits.MaxHectares, Limits.DefaultSide, Limits.MaxHarvesters, Limits.WorkdayHours),
                Is.EqualTo((60.0, 200.0, 1000.0, 4, 10.0)));
            var offline = FieldLimits.Parse(null);
            Assert.That((offline.MaxHectares, offline.MaxDeadlineDays), Is.EqualTo((200.0, 30)));
        }

        [TestCase("1000", "1000", "", 100.0, null)]
        [TestCase("1414,2", "1414.2", "2", 199.996, 2)]
        [TestCase(" 300 ", "200", " 1 ", 6.0, 1)]
        public void ValidFieldIsRead(string length, string width, string deadline, double hectares, int? days)
        {
            Assert.That(FieldRequests.TryRead(length, width, deadline, Limits, out var input, out string error), Is.True, error);
            Assert.That(input.Hectares, Is.EqualTo(hectares).Within(1e-3));
            Assert.That(input.DeadlineDays, Is.EqualTo(days));
        }

        [TestCase("abc", "100", "", "números positivos")]
        [TestCase("-5", "100", "", "números positivos")]
        [TestCase("50", "1000", "", "al menos 60 m")]
        [TestCase("2000", "2000", "", "límite es 200 ha")]
        [TestCase("1000", "1000", "0", "entre 1 y 30")]
        [TestCase("1000", "1000", "1.5", "entre 1 y 30")]
        [TestCase("1000", "1000", "31", "entre 1 y 30")]
        public void InvalidFieldIsRejectedWithAClearMessage(string length, string width, string deadline, string message)
        {
            Assert.That(FieldRequests.TryRead(length, width, deadline, Limits, out _, out string error), Is.False);
            StringAssert.Contains(message, error);
        }

        [Test]
        public void SummaryShowsHectaresAndTheDeadlineInHours()
        {
            Assert.That(FieldRequests.Summary("1000", "1000", "", Limits), Is.EqualTo("100 ha · sin plazo"));
            Assert.That(FieldRequests.Summary("1000", "500", "2", Limits), Is.EqualTo("50 ha · plazo de 2 días (20 h de cosecha)"));
            Assert.That(FieldRequests.Summary("1000", "500", "1", Limits), Is.EqualTo("50 ha · plazo de 1 día (10 h de cosecha)"));
            Assert.That(FieldRequests.Summary("", "500", "1", Limits), Is.EqualTo("—"));
        }

        [Test]
        public void RequestBodiesMatchTheServer()
        {
            FieldRequests.TryRead("1000", "800", "2", Limits, out var input, out _);
            var simulation = JObject.Parse(FieldRequests.SimulationBody(input, 3, 2, 7));
            Assert.That(JToken.DeepEquals(simulation, JObject.Parse(
                "{'campo':{'largo_m':1000.0,'ancho_m':800.0},'cosechadoras':3,'carros':2,'seed':7}")), Is.True, simulation.ToString());
            var recommendation = JObject.Parse(FieldRequests.RecommendationBody(input, Limits));
            Assert.That((int)recommendation["plazo_dias"], Is.EqualTo(2));
            Assert.That((int)recommendation["max_cosechadoras"], Is.EqualTo(4));
            FieldRequests.TryRead("1000", "800", "", Limits, out var noDeadline, out _);
            Assert.That(JObject.Parse(FieldRequests.RecommendationBody(noDeadline, Limits))["plazo_dias"], Is.Null, "sin plazo no se manda");
        }

        [Test]
        public void DashboardUrlsAndTraceLabel()
        {
            FieldRequests.TryRead("1000.5", "800", "", Limits, out var input, out _);
            Assert.That(FieldRequests.SimulationDashboardUrl("http://127.0.0.1:8000/", input, 2, 1, 3),
                Is.EqualTo("http://127.0.0.1:8000/dashboard/simulacion?largo_m=1000.5&ancho_m=800&cosechadoras=2&carros=1&seed=3"));
            Assert.That(FieldRequests.RecommendationDashboardUrl("http://127.0.0.1:8000", "r3"), Is.EqualTo("http://127.0.0.1:8000/dashboard/r3"));
            Assert.That(FieldRequests.TraceLabel(input, 2, 1, 3), Is.EqualTo("campo_1001x800__2+1__seed3"), "1000.5 m se redondea al metro");
        }

        [Test]
        public void StatusWhileQueuedAndRunning()
        {
            var queued = FieldRequests.ParseStatus(JToken.Parse("{'id':'r2','estado':'en_fila','avance':{'hechas':0,'total':null},'lugar_en_fila':1,'resultado':null,'error':null}"));
            Assert.That(queued.Finished, Is.False);
            StringAssert.Contains("lugar 1", FieldRequests.StatusText(queued));
            var running = FieldRequests.ParseStatus(JToken.Parse("{'id':'r2','estado':'corriendo','avance':{'hechas':3,'total':12},'resultado':null,'error':null}"));
            Assert.That(FieldRequests.StatusText(running), Is.EqualTo("Recomendando… 3 de 12 corridas (25%)."));
            var starting = FieldRequests.ParseStatus(JToken.Parse("{'id':'r2','estado':'corriendo','avance':{'hechas':0,'total':null}}"));
            StringAssert.Contains("estimando", FieldRequests.StatusText(starting));
        }

        [Test]
        public void FinishedRecommendationWithDeadline()
        {
            var done = FieldRequests.ParseStatus(JToken.Parse(
                "{'id':'r1','estado':'terminada','avance':{'hechas':12,'total':12},'error':null,'resultado':{" +
                "'recomendada':[4,3],'mayor_ganancia':[4,3],'empate':true,'flotas':[" +
                "{'flota':[4,3],'ganancia_media':3659196.4,'horas_medias':12.365},{'flota':[3,2],'ganancia_media':3610811.0,'horas_medias':17.4}]," +
                "'fuera_de_plazo':[{'flota':[2,2],'dias_max':3,'horas_max':22.963}]}}"));
            Assert.That(done.Finished, Is.True);
            Assert.That(done.Recommended, Is.EqualTo((4, 3)));
            string text = System.Text.RegularExpressions.Regex.Replace(FieldRequests.StatusText(done), "<[^>]+>", "");
            StringAssert.Contains("Recomendada: 4 cosechadoras y 3 carros · 12.4 h · ganancia de la cosecha 3,659,196 MXN", text);
            StringAssert.Contains("Empata", text);
            StringAssert.Contains("Fuera de plazo: 2+2 (23 h)", text);
        }

        [Test]
        public void NoFleetFitsOrItFailed()
        {
            var none = FieldRequests.ParseStatus(JToken.Parse(
                "{'id':'r1','estado':'terminada','resultado':{'recomendada':null,'flotas':[],'fuera_de_plazo':[{'flota':[4,4],'dias_max':2,'horas_max':10.2}]}}"));
            Assert.That(none.Recommended, Is.Null);
            StringAssert.Contains("Ninguna flota termina dentro del plazo (las más rápidas: 4+4 (10.2 h))", FieldRequests.StatusText(none));
            var failed = FieldRequests.ParseStatus(JToken.Parse("{'id':'r1','estado':'error','error':'sin memoria'}"));
            Assert.That(failed.Finished, Is.True);
            Assert.That(FieldRequests.StatusText(failed), Is.EqualTo("La recomendación falló: sin memoria"));
            Assert.Throws<System.FormatException>(() => FieldRequests.ParseStatus(JToken.Parse("{'estado':'x'}")));
        }

        [Test]
        public void ServerErrorsAreReadable()
        {
            Assert.That(TraceClient.ErrorText("HTTP/1.1 422", "{'detail':{'mensaje':'campo inválido','errores':['el lado más corto debe medir al menos 60 m']}}"),
                Is.EqualTo("campo inválido: el lado más corto debe medir al menos 60 m"));
            Assert.That(TraceClient.ErrorText("HTTP/1.1 404", "{'detail':\"recomendación 'r9' no existe\"}"), Is.EqualTo("recomendación 'r9' no existe"));
            Assert.That(TraceClient.ErrorText("HTTP/1.1 422", "{'detail':[{'msg':'Input should be greater than 0'}]}"), Is.EqualTo("Input should be greater than 0"));
            Assert.That(TraceClient.ErrorText("Cannot connect", null), Is.EqualTo("Cannot connect"));
            Assert.That(TraceClient.ErrorText("Cannot connect", "<html>"), Is.EqualTo("Cannot connect"));
        }
    }
}
