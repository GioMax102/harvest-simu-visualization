using HarvestSim.Visualization;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace HarvestSim.Tests
{
    /// <summary>Flota por plazo para cosechar (harvest_sim POST /api/flota_por_plazo): lo que escribe el usuario, las
    /// peticiones y los textos. Sin red.</summary>
    public class FleetDeadlineTests
    {
        [TestCase("2 semanas", 14.0)]
        [TestCase("1 semana", 7.0)]
        [TestCase("14 días", 14.0)]
        [TestCase("14 dias", 14.0)]
        [TestCase("3 d", 3.0)]
        [TestCase("10", 10.0)]
        [TestCase("1,5", 1.5)]
        [TestCase("30", 30.0)]
        public void ParsesDaysAndWeeks(string text, double days)
        {
            Assert.That(FleetDeadline.TryParse(text, out var parsed, out string error), Is.True, error);
            Assert.That(parsed.Value.Days, Is.EqualTo(days).Within(1e-9));
            Assert.That(parsed.Value.WorkHours(8), Is.EqualTo(days * 8).Within(1e-9), "8 h de trabajo al día");
        }

        [TestCase("5 h", 5.0)]
        [TestCase("1:30", 1.5)]
        [TestCase("90 min", 1.5)]
        [TestCase("2 horas", 2.0)]
        public void ParsesWorkHours(string text, double hours)
        {
            Assert.That(FleetDeadline.TryParse(text, out var parsed, out string error), Is.True, error);
            Assert.That(parsed.Value.Days, Is.Null);
            Assert.That(parsed.Value.Hours, Is.EqualTo(hours).Within(1e-9));
        }

        [Test]
        public void EmptyMeansNoDeadline()
        {
            Assert.That(FleetDeadline.TryParse("  ", out var parsed, out _), Is.True);
            Assert.That(parsed, Is.Null);
        }

        [TestCase("0")]
        [TestCase("31")]
        [TestCase("5 semanas")]
        [TestCase("1:75")]
        [TestCase("mañana")]
        [TestCase("-1")]
        public void RejectsInvalidDeadlines(string text)
        {
            Assert.That(FleetDeadline.TryParse(text, out var parsed, out string error), Is.False);
            Assert.That(parsed, Is.Null);
            Assert.That(error, Is.Not.Empty);
        }

        [TestCase(1.5, "1 h 30 min")]
        [TestCase(0.75, "45 min")]
        [TestCase(2, "2 h")]
        [TestCase(1.2536, "1 h 15 min")]
        public void FormatsDurations(double hours, string text) => Assert.That(FleetDeadline.Duration(hours), Is.EqualTo(text));

        [Test]
        public void BuildsRequestsWithInternalIds()
        {
            var body = JObject.Parse(FleetDeadline.RequestBody("escenario_medio_circulo", "anticipada_plus", 0, HarvestDeadline.InDays(14)));
            Assert.That((string)body["escenario"], Is.EqualTo("escenario_medio_circulo"));
            Assert.That((double)body["plazo_dias"], Is.EqualTo(14));
            Assert.That(body["limite_h"], Is.Null);
            Assert.That((bool)body["verificar"], Is.True);
            var hours = JObject.Parse(FleetDeadline.RequestBody("escenario_g_real", "anticipada_plus", 0, HarvestDeadline.InHours(1.5)));
            Assert.That((double)hours["limite_h"], Is.EqualTo(1.5));
            Assert.That(hours["plazo_dias"], Is.Null);
            var choice = new FleetChoice { Harvesters = 3, Carts = 1 };
            var sim = JObject.Parse(FleetDeadline.SimulationBody("escenario_g_real", "anticipada_plus", 2, choice));
            Assert.That((int)sim["cambios"]["num_cosechadoras"], Is.EqualTo(3));
            Assert.That((int)sim["cambios"]["num_carros"], Is.EqualTo(1));
            Assert.That((int)sim["seed"], Is.EqualTo(2));
            Assert.That(FleetDeadline.TraceLabel("escenario_g_real", "anticipada_plus", 2, choice), Is.EqualTo("escenario_g_real__anticipada_plus__seed2__3+1"));
        }

        const string Response = @"{""escenario"": ""escenario_medio_circulo"", ""plazo_h"": 112, ""plazo_dias"": 14, ""horas_por_dia"": 8,
            ""cosechadoras"": 2, ""carros"": 1, ""dias"": 1, ""sobra_plazo"": true,
            ""alcanza"": true, ""horas_estimadas"": 1.31, ""horas_simuladas"": 1.3276, ""ganancia_cosecha"": 261857.0,
            ""probadas"": [{""cosechadoras"": 2, ""carros"": 1, ""horas"": 1.3276, ""completa"": true, ""alcanza"": true}],
            ""cambios"": {""num_cosechadoras"": 2, ""num_carros"": 1}}";

        [Test]
        public void ReadsTheChosenFleet()
        {
            var c = FleetDeadline.Parse(JToken.Parse(Response));
            Assert.That((c.Harvesters, c.Carts, c.Fits, c.Tried), Is.EqualTo((2, 1, true, 1)));
            Assert.That(c.SimulatedHours, Is.EqualTo(1.3276).Within(1e-9));
            string text = FleetDeadline.ResultText(c);
            StringAssert.Contains("2 cosechadoras y 1 carro", text);
            StringAssert.Contains("cosechan todo en 1 h 20 min, el primer día", text);
            StringAssert.Contains("14 días (2 semanas) · 8 h de trabajo al día = 112 h", text);
            StringAssert.Contains("ganancia 261,857 MXN", text);
            StringAssert.Contains("el plazo no obliga a rentar más", text);
        }

        [Test]
        public void SaysWhenNoFleetFits()
        {
            var json = JObject.Parse(Response);
            json["alcanza"] = false; json["plazo_h"] = 0.5; json["plazo_dias"] = null; json["sobra_plazo"] = false;
            json["probadas"] = JArray.Parse(@"[{""cosechadoras"": 4, ""carros"": 3, ""horas"": 0.72, ""completa"": true},
                                               {""cosechadoras"": 4, ""carros"": 2, ""horas"": 0.75, ""completa"": true}]");
            string text = FleetDeadline.ResultText(FleetDeadline.Parse(json));
            StringAssert.Contains("Ninguna flota termina dentro del plazo", text);
            StringAssert.Contains("30 min de trabajo", text);
            StringAssert.DoesNotContain("no obliga", text);
            StringAssert.Contains("Se simularon 2", text);
        }

        [Test]
        public void RejectsBadResponses() => Assert.Throws<System.FormatException>(() => FleetDeadline.Parse(JToken.Parse("{}")));

        [Test]
        public void CatalogMarksTheScenariosWithFleetByDeadline()
        {
            var catalog = ScenarioCatalog.Parse(JToken.Parse(@"{""escenarios"": [
                {""nombre"": ""escenario_g_real"", ""flota_por_plazo"": true, ""horas_por_dia"": 8, ""parametros"": {""num_cosechadoras"": 2, ""num_carros"": 2}},
                {""nombre"": ""escenario_a""}]}"));
            var real = catalog.Find("escenario_g_real");
            Assert.That(real.FleetByDeadline, Is.True);
            Assert.That((real.BaseHarvesters, real.BaseCarts), Is.EqualTo(((int?)2, (int?)2)));
            Assert.That(catalog.Find("escenario_a").FleetByDeadline, Is.False);
            StringAssert.Contains("(2+2)", FleetDeadline.Hint(real, ""));
            StringAssert.Contains("14 días (2 semanas) · 8 h de trabajo al día = 112 h", FleetDeadline.Hint(real, "2 semanas"));
            StringAssert.Contains("1 h 30 min de trabajo", FleetDeadline.Hint(real, "1:30"));
            Assert.That(FleetDeadline.Hint(catalog.Find("escenario_a"), "1"), Is.Empty);
        }
    }
}
