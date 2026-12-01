#if UNITY_EDITOR
using System.Collections;
using HarvestSim.Visualization;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace HarvestSim.Tests
{
    /// <summary>Plan de costos y flota, F8: el panel «Campo nuevo» está en la escena, se abre desde la barra superior y
    /// valida antes de pedir nada al servidor.</summary>
    public class CampoNuevoPlayModeTests
    {
        [UnityTest]
        public IEnumerator PanelOpensValidatesAndTakesTheServerLimits()
        {
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode("Assets/Scenes/HarvestPlayback.unity", new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            var hud = Object.FindFirstObjectByType<PlaybackController>().hud;
            var panel = hud.fieldPanel;
            Assert.That(panel, Is.Not.Null, "la escena tiene el panel");
            Assert.That(panel.IsOpen, Is.False, "empieza cerrado");
            hud.fieldButton.onClick.Invoke();
            yield return null;
            Assert.That(panel.IsOpen, Is.True);

            panel.SetLimits(new FieldLimits());  // lo que haría el servidor (o los valores por defecto sin él)
            Assert.That(panel.lengthInput.text, Is.EqualTo("1000"));
            Assert.That(panel.harvestersDropdown.options.Count, Is.EqualTo(4));
            panel.deadlineInput.text = "2";
            yield return null;
            Assert.That(panel.summaryText.text, Is.EqualTo("100 ha · plazo de 2 días (20 h de cosecha)"));

            panel.widthInput.text = "30";
            panel.simulateButton.onClick.Invoke();  // no llega al servidor: la validación lo detiene
            StringAssert.Contains("al menos 60 m", panel.statusText.text);
            panel.widthInput.text = "1000";
            panel.SetFleet(3, 2);
            Assert.That((panel.Harvesters, panel.Carts), Is.EqualTo((3, 2)));

            panel.closeButton.onClick.Invoke();
            Assert.That(panel.IsOpen, Is.False);
        }

        /// <summary>
        /// De punta a punta con harvest_sim: simula un campo de 6 ha y pide su recomendación con plazo de 1 día. Solo
        /// corre si hay un servidor en 127.0.0.1:8000 (`bash scripts/servidor.sh` en harvest_sim); si no, se omite.
        /// No abre el dashboard (abriría el navegador).
        /// </summary>
        [UnityTest, Timeout(300000)]
        public IEnumerator LiveServerSimulatesAFieldAndRecommendsAFleet()
        {
            var health = UnityEngine.Networking.UnityWebRequest.Get("http://127.0.0.1:8000/api/campos/limites");
            health.timeout = 3;
            yield return health.SendWebRequest();
            bool online = health.result == UnityEngine.Networking.UnityWebRequest.Result.Success;
            health.Dispose();
            if (!online) { Assert.Ignore("No hay servidor de harvest_sim en 127.0.0.1:8000."); yield break; }

            yield return EditorSceneManager.LoadSceneAsyncInPlayMode("Assets/Scenes/HarvestPlayback.unity", new LoadSceneParameters(LoadSceneMode.Single));
            var controller = Object.FindFirstObjectByType<PlaybackController>();
            var hud = controller.hud;
            var panel = hud.fieldPanel;
            float end = Time.realtimeSinceStartup + 30;
            while (hud.Server != ServerState.Online && Time.realtimeSinceStartup < end) yield return null;
            Assert.That(hud.Server, Is.EqualTo(ServerState.Online), "el cliente se conecta");
            Assert.That(panel.Limits.MaxHectares, Is.EqualTo(200), "los límites vienen del servidor");

            hud.fieldButton.onClick.Invoke();
            panel.lengthInput.text = "300"; panel.widthInput.text = "200"; panel.deadlineInput.text = "1";
            panel.SetFleet(1, 1);
            panel.simulateButton.onClick.Invoke();
            end = Time.realtimeSinceStartup + 120;
            while ((controller.TraceLabel ?? "") != "campo_300x200__1+1__seed0" && Time.realtimeSinceStartup < end) yield return null;
            Assert.That(controller.TraceLabel, Is.EqualTo("campo_300x200__1+1__seed0"), panel.statusText.text);
            Assert.That(controller.Trace.SecondsPerTick, Is.Not.Null, "trace 2.5 con reloj real");
            Assert.That(panel.dashboardButton.interactable, Is.True, "ya hay un dashboard que abrir");

            end = Time.realtimeSinceStartup + 120;
            while (!panel.recommendButton.interactable && Time.realtimeSinceStartup < end) yield return null;
            panel.recommendButton.onClick.Invoke();
            yield return null;
            Assert.That(panel.recommendButton.interactable, Is.False, "una recomendación a la vez");
            end = Time.realtimeSinceStartup + 240;
            while (!panel.statusText.text.Contains("Recomendada") && !panel.statusText.text.Contains("falló") &&
                   Time.realtimeSinceStartup < end) yield return null;
            StringAssert.Contains("Recomendada:", panel.statusText.text);
            Assert.That(panel.playRecommendedButton.interactable, Is.True);
        }
    }
}
#endif
