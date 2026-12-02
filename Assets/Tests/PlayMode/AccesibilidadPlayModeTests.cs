#if UNITY_EDITOR
using System.Collections;
using HarvestSim.Visualization;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace HarvestSim.Tests
{
    /// <summary>
    /// Filtros de visualización en Play: existen al cargar un trace, el panel empieza oculto y se abre, invertir enciende
    /// el pase de pantalla completa y, al limpiar la vista, la feature del renderer queda apagada otra vez.
    /// </summary>
    public class AccesibilidadPlayModeTests
    {
        [UnityTest]
        public IEnumerator FiltersLiveWithTheWorldAndLeaveTheRendererClean()
        {
            AccessibilitySettings.Forget();
            try
            {
                yield return EditorSceneManager.LoadSceneAsyncInPlayMode("Assets/Scenes/HarvestPlayback.unity", new LoadSceneParameters(LoadSceneMode.Single));
                yield return null;
                var controller = Object.FindFirstObjectByType<PlaybackController>();
                controller.LoadTrace(AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Data/Traces/entrega2/escenario_f__subasta__seed0.json"));
                yield return null;

                var filters = controller.worldView.Extras.Filters;
                Assert.That(filters, Is.Not.Null, "WorldExtras crea los filtros en Play");
                Assert.That(filters.Panel.IsVisible, Is.False);
                Assert.That(filters.Volume.enabled, Is.False, "sin ajustes guardados la vista no cambia");
                filters.Panel.Toggle();
                Assert.That(filters.Panel.IsVisible, Is.True);

                var feature = controller.worldView.art.accessibilityFeature;
                Assume.That(feature != null, "falta generar el arte");
                var s = AccessibilitySettings.Neutral; s.invert = true; s.contrast = 30;
                filters.Apply(s);
                yield return null;
                Assert.That(feature.isActive, Is.True);
                Assert.That(filters.Volume.enabled, Is.True);
                Assert.That(AccessibilitySettings.Load().invert, Is.True, "en Play los ajustes se guardan");

                controller.worldView.Clear();
                yield return null;
                Assert.That(feature.isActive, Is.False, "al destruir la vista, el renderer vuelve a como estaba");
            }
            finally { AccessibilitySettings.Forget(); }
        }
    }
}
#endif
