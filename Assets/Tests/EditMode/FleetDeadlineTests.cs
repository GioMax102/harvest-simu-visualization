using HarvestSim.Visualization;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace HarvestSim.Tests
{
    /// <summary>Flota por límite de tiempo (harvest_sim POST /api/flota_por_limite): lo que escribe el usuario, las
    /// peticiones y los textos. Sin red.</summary>
    public class FleetDeadlineTests
    {
        [TestCase("1.5", 1.5)]
        [TestCase("1,5", 1.5)]
        [TestCase("1:30", 1.5)]
        [TestCase("90 min", 1.5)]
        [TestCase("2 h", 2.0)]
        [TestCase(" 0.75 ", 0.75)]
        [TestCase("8", 8.0)]
        public void ParsesHours(string text, double hours)
        {
            Assert.That(FleetDeadline.TryParseHours(text, out var parsed, out string error), Is.True, error);
            Assert.That(parsed, Is.EqualTo(hours).Within(1e-9));
        }

        [Test]
        public void EmptyMeansNoLimit()
        {
            Assert.That(FleetDeadline.TryParseHours("  ", out var parsed, out _), Is.True);
            Assert.That(parsed, Is.Null);
        }

        [TestCase("0")]
        [TestCase("9")]
        [TestCase("1:75")]
        [TestCase("mañana")]
        [TestCase("-1")]
        public void RejectsInvalidLimits(string text)
        {
            Assert.That(FleetDeadline.TryParseHours(text, out _, out string error), Is.False);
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
            var body = JObject.Parse(FleetDeadline.RequestBody("escenario_medio_circulo", "anticipada_plus", 0, 1.5));
            Assert.That((string)body["escenario"], Is.EqualTo("escenario_medio_circulo"));
            Assert.That((double)body["limite_h"], Is.EqualTo(1.5));
            Assert.That((bool)body["verificar"], Is.True);
            var choice = new FleetChoice { Harvesters = 3, Carts = 1 };
            var sim = JObject.Parse(FleetDeadline.SimulationBody("escenario_g_real", "anticipada_plus", 2, choice));
            Assert.That((int)sim["cambios"]["num_cosechadoras"], Is.EqualTo(3));
            Assert.That((int)sim["cambios"]["num_carros"], Is.EqualTo(1));
            Assert.That((int)sim["seed"], Is.EqualTo(2));
            Assert.That(FleetDeadline.TraceLabel("escenario_g_real", "anticipada_plus", 2, choice), Is.EqualTo("escenario_g_real__anticipada_plus__seed2__3+1"));
        }

        const string Response = @"{""escenario"": ""escenario_medio_circulo"", ""limite_h"": 1.5, ""cosechadoras"": 2, ""carros"": 1,
            ""alcanza"": true, ""horas_estimadas"": 1.31, ""horas_simuladas"": 1.3276, ""costo_renta"": 54083.66,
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
            StringAssert.Contains("terminó en 1 h 20 min", text);
            StringAssert.Contains("límite 1 h 30 min", text);
        }

        [Test]
        public void SaysWhenNoFleetFits()
        {
            var json = JObject.Parse(Response);
            json["alcanza"] = false; json["limite_h"] = 0.5;
            json["probadas"] = JArray.Parse(@"[{""cosechadoras"": 4, ""carros"": 3, ""horas"": 0.72, ""completa"": true},
                                               {""cosechadoras"": 4, ""carros"": 2, ""horas"": 0.75, ""completa"": true}]");
            string text = FleetDeadline.ResultText(FleetDeadline.Parse(json));
            StringAssert.Contains("Ninguna flota termina en 30 min", text);
            StringAssert.Contains("Se simularon 2", text);
        }

        [Test]
        public void RejectsBadResponses() => Assert.Throws<System.FormatException>(() => FleetDeadline.Parse(JToken.Parse("{}")));

        [Test]
        public void CatalogMarksTheScenariosWithFleetByLimit()
        {
            var catalog = ScenarioCatalog.Parse(JToken.Parse(@"{""escenarios"": [
                {""nombre"": ""escenario_g_real"", ""flota_por_limite"": true, ""parametros"": {""num_cosechadoras"": 2, ""num_carros"": 2}},
                {""nombre"": ""escenario_a""}]}"));
            var real = catalog.Find("escenario_g_real");
            Assert.That(real.FleetByDeadline, Is.True);
            Assert.That((real.BaseHarvesters, real.BaseCarts), Is.EqualTo(((int?)2, (int?)2)));
            Assert.That(catalog.Find("escenario_a").FleetByDeadline, Is.False);
            StringAssert.Contains("(2+2)", FleetDeadline.Hint(real, ""));
            StringAssert.Contains("1 h 30 min", FleetDeadline.Hint(real, "1:30"));
            Assert.That(FleetDeadline.Hint(catalog.Find("escenario_a"), "1"), Is.Empty);
        }
    }
}
