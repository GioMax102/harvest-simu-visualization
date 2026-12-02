using System.IO;
using System.Linq;
using HarvestSim.Visualization;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace HarvestSim.Tests
{
    /// <summary>
    /// Plan del selector de escenarios (harvest_sim docs/planes/plan_selector_escenarios.md, S2): el catálogo que manda
    /// GET /api/escenarios (títulos, grupos, descripción, duración, azar y estrategia sugerida) y los textos que arma.
    /// El JSON imita la respuesta de harvest_sim/servidor.py con config/catalogo_escenarios.json.
    /// </summary>
    public class SelectorEscenariosTests
    {
        public const string Respuesta = @"{
          'escenarios': [
            {'nombre':'escenario_a','estrategias':['base','subasta','anticipada','anticipada_plus'],'titulo':'A · campo chico, 1 cosechadora y 1 carro',
             'descripcion':'Cuadrícula de 8 × 7.','grupo':'prueba','orden':1,'recomendado':false,'duracion_aprox_s':1,'con_azar':false,'estrategia_sugerida':'anticipada_plus'},
            {'nombre':'escenario_g_real','estrategias':['base','subasta','anticipada','anticipada_plus'],'titulo':'El Pueblito · máquinas reales',
             'descripcion':'El campo real de Teocaltiche.','grupo':'principal','orden':1,'recomendado':true,'duracion_aprox_s':40,'con_azar':true,'estrategia_sugerida':'anticipada_plus'},
            {'nombre':'escenario_g','estrategias':['base','subasta','anticipada','anticipada_plus','qlearning','sarsa'],'titulo':'El Pueblito · cuadrícula simple',
             'descripcion':'Celda por celda.','grupo':'estudio','orden':1,'recomendado':false,'duracion_aprox_s':6,'con_azar':false,'estrategia_sugerida':'anticipada_plus'}
          ],
          'estrategias':['base','subasta','anticipada','anticipada_plus','qlearning','sarsa'],
          'grupos':{'principal':{'titulo':'Campo real','etiqueta':'','orden':1},'estudio':{'titulo':'Estudio','etiqueta':'Estudio','orden':2},
                    'prueba':{'titulo':'Prueba','etiqueta':'Prueba','orden':3}},
          'estrategias_info':{'anticipada_plus':{'titulo':'Aviso anticipado + desde la bodega','descripcion':'Pide antes de llenarse.','recomendada':true},
                              'base':{'titulo':'Reactiva: pide carro al llenarse','descripcion':'Avisa al llenarse.'}}
        }";

        static ScenarioCatalog Catalog() => ScenarioCatalog.Parse(JToken.Parse(Respuesta));

        [Test]
        public void ScenariosAreOrderedByGroupWithTheirLabels()
        {
            var catalog = Catalog();
            Assert.That(catalog.Scenarios.Select(s => s.Id), Is.EqualTo(new[] { "escenario_g_real", "escenario_g", "escenario_a" }));
            Assert.That(catalog.Scenarios.Select(s => s.Label), Is.EqualTo(new[]
            {
                "El Pueblito · máquinas reales (recomendado)",
                "Estudio · El Pueblito · cuadrícula simple",
                "Prueba · A · campo chico, 1 cosechadora y 1 carro",
            }));
            Assert.That(catalog.Recommended.Id, Is.EqualTo("escenario_g_real"));
            var a = catalog.Find("escenario_a");
            Assert.That((a.Seeded, a.SuggestedStrategy, a.DurationSeconds), Is.EqualTo((false, "anticipada_plus", (double?)1)));
            Assert.That(catalog.Find("escenario_g").Strategies.Last(), Is.EqualTo("sarsa"));
        }

        [Test]
        public void StrategiesHavePlainNames()
        {
            var catalog = Catalog();
            Assert.That(catalog.Strategy("anticipada_plus").Label, Is.EqualTo("Aviso anticipado + desde la bodega (recomendada)"));
            Assert.That(catalog.Strategy("base").Label, Is.EqualTo("Reactiva: pide carro al llenarse"));
            Assert.That(catalog.Strategy("sarsa").Label, Is.EqualTo("sarsa"), "sin texto en el catálogo, el nombre interno");
        }

        [Test]
        public void OldServerResponsesStillWork()
        {
            var names = ScenarioCatalog.Parse(JToken.Parse("['escenario_a','escenario_b']"));
            Assert.That(names.Scenarios.Select(s => s.Label), Is.EqualTo(new[] { "escenario_a", "escenario_b" }));
            Assert.That(names.Scenarios.All(s => s.Seeded), Is.True, "sin dato, la semilla queda activa como antes");
            Assert.That(names.Recommended, Is.Null);
            var old = ScenarioCatalog.Parse(JToken.Parse("{'escenarios':[{'nombre':'escenario_g','estrategias':['base','sarsa']}],'estrategias':['base']}"));
            Assert.That(old.Scenarios[0].Title, Is.EqualTo("escenario_g"));
            Assert.That(old.Scenarios[0].Strategies, Is.EqualTo(new[] { "base", "sarsa" }));
            Assert.Throws<System.FormatException>(() => ScenarioCatalog.Parse(JToken.Parse("{'x':1}")));
            Assert.Throws<System.FormatException>(() => ScenarioCatalog.Parse(JToken.Parse("[]")));
        }

        [Test]
        public void SummarySaysHowLongAndWhetherTheSeedMatters()
        {
            var catalog = Catalog();
            Assert.That(ScenarioCatalog.Summary(catalog.Find("escenario_g_real")), Is.EqualTo("Tarda unos 40 s · la semilla cambia el resultado"));
            Assert.That(ScenarioCatalog.Summary(catalog.Find("escenario_a")), Is.EqualTo("Tarda menos de 2 s · sin azar: la semilla no cambia nada"));
            Assert.That(ScenarioCatalog.Summary(new ScenarioInfo { Seeded = true, DurationSeconds = 1800 }), Is.EqualTo("Tarda unos 30 min · la semilla cambia el resultado"));
            Assert.That(ScenarioCatalog.Summary(new ScenarioInfo { Id = "x", Seeded = false }), Is.EqualTo("Sin azar: la semilla no cambia nada"));
        }

        [Test]
        public void SubtitleUsesTheTitlesWhenKnown()
        {
            var trace = TraceLoader.Parse(File.ReadAllText("Assets/Data/Traces/g_real/escenario_g_real__anticipada_plus__seed0.json"));
            string label = "escenario_g_real__anticipada_plus__seed0";
            Assert.That(HudFormat.Subtitle(trace, label, Catalog()), Is.EqualTo("El Pueblito · máquinas reales · Aviso anticipado + desde la bodega · semilla 0"));
            Assert.That(HudFormat.Subtitle(trace, label), Is.EqualTo("escenario_g_real · anticipada_plus · semilla 0"), "sin catálogo, como antes");
        }

        [Test]
        public void SimulateSendsTheInternalIds()
        {
            Assert.That(TraceClient.TraceUrl("http://127.0.0.1:8000/", "escenario_g_real", "anticipada_plus", 3),
                Is.EqualTo("http://127.0.0.1:8000/api/escenarios/escenario_g_real/trace?seed=3&estrategia=anticipada_plus"));
        }
    }
}
