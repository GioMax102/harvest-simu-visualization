#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using HarvestSim.Visualization;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace HarvestSim.Tests
{
    /// <summary>Plan del selector de escenarios, S2: en la escena, el selector muestra títulos, elige el recomendado,
    /// explica el escenario y desactiva la semilla cuando no tiene azar; al abrir se ve G real.</summary>
    public class SelectorEscenariosPlayModeTests
    {
        // la misma respuesta de ejemplo que SelectorEscenariosTests (EditMode); los ensamblados de prueba no se ven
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

        static IEnumerator LoadScene()
        {
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode("Assets/Scenes/HarvestPlayback.unity", new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
        }

        [UnityTest]
        public IEnumerator OpensWithRealFieldAndTheSelectorExplainsEachScenario()
        {
            yield return LoadScene();
            var controller = Object.FindFirstObjectByType<PlaybackController>();
            var hud = controller.hud;
            Assert.That(controller.initialTrace.name, Is.EqualTo("escenario_g_real__anticipada_plus__seed0"), "al abrir se ve G real");
            Assert.That(hud.scenarioInfoText, Is.Not.Null, "la escena tiene la sección «ESCENARIO»");
            Assert.That(hud.strategyTooltip, Is.Not.Null);

            // primero termina la consulta al servidor que hace el cliente al abrir (si no, podría pisar el catálogo fijo)
            float deadline = Time.realtimeSinceStartup + 15;
            while (!hud.refreshScenariosButton.interactable && Time.realtimeSinceStartup < deadline) yield return null;
            hud.SetScenarios(ScenarioCatalog.Parse(JToken.Parse(Respuesta)));
            Assert.That(hud.scenarioDropdown.options.Select(o => o.text).First(), Is.EqualTo("El Pueblito · máquinas reales (recomendado)"));
            Assert.That(hud.SelectedScenarioId, Is.EqualTo("escenario_g_real"), "el recomendado queda elegido");
            Assert.That(hud.SelectedStrategyId, Is.EqualTo("anticipada_plus"), "con su estrategia sugerida");
            Assert.That(hud.strategyDropdown.options[hud.strategyDropdown.value].text, Is.EqualTo("Aviso anticipado + desde la bodega (recomendada)"));
            StringAssert.Contains("El campo real de Teocaltiche.", hud.scenarioInfoText.text);
            Assert.That(hud.seedInput.interactable, Is.True, "G real tiene azar");
            StringAssert.Contains("nombre interno: anticipada_plus", hud.strategyTooltip.text);

            hud.seedInput.text = "5";
            hud.scenarioDropdown.SetValueWithoutNotify(2);  // A
            hud.ApplyScenarioSelection();
            Assert.That(hud.SelectedScenarioId, Is.EqualTo("escenario_a"));
            Assert.That(hud.seedInput.interactable, Is.False, "A no tiene azar");
            Assert.That(hud.seedInput.text, Is.EqualTo("0"));
            StringAssert.Contains("sin azar", hud.scenarioInfoText.text);

            hud.scenarioDropdown.SetValueWithoutNotify(1);  // G cuadrícula: tiene las aprendidas
            hud.ApplyScenarioSelection();
            Assert.That(hud.strategyDropdown.options.Count, Is.EqualTo(6));
            Assert.That(hud.strategyDropdown.options.Last().text, Is.EqualTo("sarsa"));
        }

        /// <summary>De punta a punta con harvest_sim encendido (se omite sin servidor): la lista llega con títulos y el
        /// recomendado arriba.</summary>
        [UnityTest, Timeout(60000)]
        public IEnumerator LiveServerSendsTheCatalog()
        {
            var health = UnityEngine.Networking.UnityWebRequest.Get("http://127.0.0.1:8000/api/escenarios");
            health.timeout = 3;
            yield return health.SendWebRequest();
            bool online = health.result == UnityEngine.Networking.UnityWebRequest.Result.Success && health.downloadHandler.text.Contains("titulo");
            health.Dispose();
            if (!online) { Assert.Ignore("No hay un servidor de harvest_sim con catálogo en 127.0.0.1:8000."); yield break; }
            yield return LoadScene();
            var hud = Object.FindFirstObjectByType<PlaybackController>().hud;
            float end = Time.realtimeSinceStartup + 30;
            while (hud.Server != ServerState.Online && Time.realtimeSinceStartup < end) yield return null;
            Assert.That(hud.Server, Is.EqualTo(ServerState.Online));
            Assert.That(hud.scenarioDropdown.options[0].text, Is.EqualTo("El Pueblito · máquinas reales (recomendado)"));
            Assert.That(hud.SelectedScenarioId, Is.EqualTo("escenario_g_real"));
            Assert.That(hud.scenarioDropdown.options.Count(o => o.text.StartsWith("Prueba · ")), Is.EqualTo(6));
        }
    }
}
#endif
