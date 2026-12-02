using HarvestSim.Visualization;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace HarvestSim.Tests
{
    /// <summary>
    /// Filtros de visualización (tecla V): cuentas de color, matrices de daltonismo, volumen propio sobre el de la
    /// escena, pase de pantalla completa (invertir y daltonismo), panel y PlayerPrefs.
    /// </summary>
    public sealed class AccesibilidadTests
    {
        static HarvestArt Art => AssetDatabase.LoadAssetAtPath<HarvestArt>("Assets/Art/HarvestArt.asset");

        GameObject sceneVolume;
        AccessibilityFilters filters;

        [SetUp]
        public void SceneWithVolume()
        {
            // como HarvestVolume: exposición 0.15, contraste 12, saturación −4
            sceneVolume = new GameObject("Volumen_Escena_Prueba");
            var volume = sceneVolume.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.priority = 0;
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            var color = profile.Add<ColorAdjustments>();
            color.postExposure.Override(.15f);
            color.contrast.Override(12);
            color.saturation.Override(-4);
            volume.sharedProfile = profile;
        }

        [TearDown]
        public void Cleanup()
        {
            if (filters) { filters.Restore(); Object.DestroyImmediate(filters.gameObject); }
            if (sceneVolume) { Object.DestroyImmediate(sceneVolume.GetComponent<Volume>().sharedProfile); Object.DestroyImmediate(sceneVolume); }
        }

        AccessibilityFilters Make(bool withPanel = false) => filters = AccessibilityFilters.Create(null, Art, withPanel, persist: false);

        // ------------------------------------------------------------------ cuentas puras

        [TestCase(ColorVision.Normal)]
        [TestCase(ColorVision.Protanopia)]
        [TestCase(ColorVision.Deuteranopia)]
        [TestCase(ColorVision.Tritanopia)]
        public void VisionMatricesKeepWhiteAndBlack(ColorVision vision)
        {
            var m = AccessibilitySettings.VisionMatrix(vision);
            var white = m.MultiplyVector(Vector3.one);
            Assert.That(Vector3.Distance(white, Vector3.one), Is.LessThan(.01f), $"blanco con {vision}: {white}");
            Assert.That(m.MultiplyVector(Vector3.zero), Is.EqualTo(Vector3.zero));
        }

        [Test]
        public void VisionCorrectionSeparatesRedFromGreenForDeuteranopia()
        {
            // rojo y verde que un deuteranope confunde: tras corregir, su diferencia en azul/brillo crece
            var m = AccessibilitySettings.VisionMatrix(ColorVision.Deuteranopia);
            var red = m.MultiplyVector(new Vector3(.8f, .2f, .1f));
            var green = m.MultiplyVector(new Vector3(.2f, .8f, .1f));
            Assert.That(Mathf.Abs(red.z - green.z), Is.GreaterThan(.1f));
            Assert.That(AccessibilitySettings.VisionMatrix(ColorVision.Normal), Is.EqualTo(Matrix4x4.identity));
        }

        [Test]
        public void AdjustmentsAddToTheSceneAndClamp()
        {
            var adjust = AccessibilitySettings.Neutral;
            adjust.contrast = 20; adjust.saturation = -100; adjust.brightness = .5f;
            var (exposure, contrast, saturation) = AccessibilitySettings.Combine((.15f, 12, -4), adjust);
            Assert.That(exposure, Is.EqualTo(.65f).Within(1e-5f));
            Assert.That(contrast, Is.EqualTo(32));
            Assert.That(saturation, Is.EqualTo(-100), "no baja de −100 aunque la escena ya reste");
            var wild = new AccessibilitySettings { brightness = 9, contrast = 500, saturation = -500, uiScale = 7 }.Clamped();
            Assert.That(wild.brightness, Is.EqualTo(AccessibilitySettings.MaxBrightness));
            Assert.That(wild.contrast, Is.EqualTo(AccessibilitySettings.MaxContrast));
            Assert.That(wild.saturation, Is.EqualTo(AccessibilitySettings.MinSaturation));
            Assert.That(wild.uiScale, Is.EqualTo(1.5f));
        }

        [Test]
        public void SettingsSurviveAPlayerPrefsRoundTrip()
        {
            try
            {
                var s = new AccessibilitySettings { brightness = -.4f, contrast = 35, saturation = -100, invert = true, vision = ColorVision.Tritanopia, uiScale = 1.25f };
                s.Save();
                var back = AccessibilitySettings.Load();
                Assert.That(back.brightness, Is.EqualTo(-.4f).Within(1e-5f));
                Assert.That(back.contrast, Is.EqualTo(35));
                Assert.That(back.saturation, Is.EqualTo(-100));
                Assert.That(back.invert, Is.True);
                Assert.That(back.vision, Is.EqualTo(ColorVision.Tritanopia));
                Assert.That(back.uiScale, Is.EqualTo(1.25f));
            }
            finally { AccessibilitySettings.Forget(); }
            Assert.That(AccessibilitySettings.Load().NeutralGrading, Is.True);
        }

        // ------------------------------------------------------------------ componente

        [Test]
        public void VolumeWritesSceneValuesPlusTheAdjustmentAndTurnsOffWhenNeutral()
        {
            var f = Make();
            Assert.That(f.SceneGrading.contrast, Is.EqualTo(12), "lee el volumen de la escena");
            Assert.That(f.Volume.priority, Is.GreaterThan(sceneVolume.GetComponent<Volume>().priority));
            Assert.That(f.Volume.enabled, Is.False, "en neutro no cambia nada");

            var s = AccessibilitySettings.Neutral; s.contrast = 20; s.brightness = .3f;
            f.Apply(s, save: false);
            Assert.That(f.Volume.enabled, Is.True);
            Assert.That(f.Volume.sharedProfile.TryGet<ColorAdjustments>(out var c), Is.True);
            Assert.That(c.contrast.value, Is.EqualTo(32));
            Assert.That(c.postExposure.value, Is.EqualTo(.45f).Within(1e-5f));
            Assert.That(c.saturation.value, Is.EqualTo(-4), "la saturación de la escena se conserva");
            Assert.That(c.colorFilter.overrideState, Is.False, "solo sobreescribe exposición, contraste y saturación");

            f.ResetToNeutral();
            Assert.That(f.Volume.enabled, Is.False);
        }

        [Test]
        public void InvertAndColorBlindUseTheFullScreenPassAndRestoreIt()
        {
            Assume.That(Art && Art.accessibilityFeature && Art.accessibilityMaterial, "falta generar el arte (Harvest Sim > Generar arte)");
            var feature = (FullScreenPassRendererFeature)Art.accessibilityFeature;
            var original = feature.passMaterial;
            Assert.That(feature.isActive, Is.False, "la feature vive inactiva en el renderer");

            var f = Make();
            var s = AccessibilitySettings.Neutral; s.invert = true;
            f.Apply(s, save: false);
            Assert.That(feature.isActive, Is.True);
            Assert.That(feature.passMaterial, Is.SameAs(f.FullScreenInstance), "usa una copia: el asset no se ensucia");
            Assert.That(f.FullScreenInstance.GetFloat("_Invert"), Is.EqualTo(1));

            s.invert = false; s.vision = ColorVision.Protanopia;
            f.Apply(s, save: false);
            Assert.That(feature.isActive, Is.True);
            Assert.That(f.FullScreenInstance.GetFloat("_Invert"), Is.EqualTo(0));
            Assert.That((Vector3)f.FullScreenInstance.GetVector("_Row1"), Is.Not.EqualTo(new Vector3(0, 1, 0)));

            f.ResetToNeutral();
            Assert.That(feature.isActive, Is.False, "sin invertir ni daltonismo el pase no corre");

            f.Restore();
            Assert.That(feature.isActive, Is.False);
            Assert.That(feature.passMaterial, Is.SameAs(original), "al cerrar se devuelve el material del asset");
        }

        [Test]
        public void PanelControlsDriveTheFilters()
        {
            var f = Make(withPanel: true);
            var panel = f.Panel;
            Assert.That(panel, Is.Not.Null);
            Assert.That(panel.IsVisible, Is.False, "empieza oculto; se abre con V");
            panel.Toggle();
            Assert.That(panel.IsVisible, Is.True);

            panel.ContrastSlider.value = 25;
            Assert.That(f.Settings.contrast, Is.EqualTo(25));
            panel.SaturationSlider.value = AccessibilitySettings.MinSaturation;
            Assert.That(f.Settings.saturation, Is.EqualTo(-100));
            panel.BrightnessSlider.value = .74f;
            Assert.That(f.Settings.brightness, Is.EqualTo(.7f).Within(1e-5f), "el brillo va en pasos de 0.1 EV");

            f.UseHighContrast();
            Assert.That(panel.ContrastSlider.value, Is.EqualTo(AccessibilitySettings.HighContrast.contrast), "el panel refleja el atajo");
        }
    }
}
