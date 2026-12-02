using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace HarvestSim.Visualization
{
    /// <summary>
    /// Panel «Visualización» (tecla V): brillo, contraste, saturación, invertir colores, ayuda para daltonismo, tamaño de
    /// la interfaz y dos atajos (Normal, Alto contraste). Se arma por código en su propio Canvas, como la ayuda (H), y
    /// solo habla con <see cref="AccessibilityFilters"/>.
    /// </summary>
    public sealed class AccessibilityPanel : MonoBehaviour
    {
        public const int SortingOrder = 210;
        static readonly Color PanelColor = new(.06f, .08f, .11f, .92f), Accent = new(.92f, .72f, .22f, 1f),
            ButtonColor = new(.18f, .21f, .26f, 1f), Selected = new(.85f, .62f, .16f, 1f), Text = new(.93f, .95f, .97f, 1f);

        AccessibilityFilters filters;
        GameObject panel;
        Slider brightness, contrast, saturation;
        TextMeshProUGUI brightnessValue, contrastValue, saturationValue, invertLabel;
        readonly List<(Button button, ColorVision vision)> visionButtons = new();
        readonly List<(Button button, float scale)> scaleButtons = new();
        bool updating;

        public bool IsVisible => panel && panel.activeSelf;
        public Slider BrightnessSlider => brightness;
        public Slider ContrastSlider => contrast;
        public Slider SaturationSlider => saturation;

        public static AccessibilityPanel Create(AccessibilityFilters filters)
        {
            var go = new GameObject("Canvas_Visualizacion", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            var canvas = go.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = SortingOrder;
            var scaler = go.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1600, 900);
            scaler.matchWidthOrHeight = .5f;
            var panel = go.AddComponent<AccessibilityPanel>();
            panel.filters = filters;
            panel.Build();
            panel.Show(filters.Settings);
            panel.SetVisible(false);
            return panel;
        }

        public void Toggle() => SetVisible(!IsVisible);
        public void SetVisible(bool visible) { if (panel) panel.SetActive(visible); }

        /// <summary>Refleja los ajustes en los controles sin volver a aplicarlos.</summary>
        public void Show(AccessibilitySettings s)
        {
            if (!panel) return;
            updating = true;
            brightness.SetValueWithoutNotify(s.brightness);
            contrast.SetValueWithoutNotify(s.contrast);
            saturation.SetValueWithoutNotify(s.saturation);
            brightnessValue.text = $"{s.brightness:+0.0;-0.0;0.0} EV";
            contrastValue.text = $"{s.contrast:+0;-0;0}";
            saturationValue.text = s.saturation <= AccessibilitySettings.MinSaturation + .5f ? "grises" : $"{s.saturation:+0;-0;0}";
            invertLabel.text = s.invert ? "Invertir colores: sí" : "Invertir colores: no";
            foreach (var (button, vision) in visionButtons) Paint(button, vision == s.vision);
            foreach (var (button, scale) in scaleButtons) Paint(button, Mathf.Approximately(scale, s.uiScale));
            updating = false;
        }

        void Change(System.Func<AccessibilitySettings, AccessibilitySettings> edit)
        {
            if (updating || !filters) return;
            filters.Apply(edit(filters.Settings));
        }

        void Build()
        {
            panel = new GameObject("Panel_Visualizacion", typeof(RectTransform), typeof(Image), typeof(VerticalLayoutGroup));
            panel.transform.SetParent(transform, false);
            var rect = (RectTransform)panel.transform;
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(1, .5f);
            rect.anchoredPosition = new Vector2(-24, 0);
            rect.sizeDelta = new Vector2(380, 0);
            panel.GetComponent<Image>().color = PanelColor;
            var layout = panel.GetComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(20, 20, 16, 18);
            layout.spacing = 8;
            layout.childControlHeight = layout.childControlWidth = true;
            layout.childForceExpandHeight = false;
            var fitter = panel.AddComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            Label(panel.transform, "VISUALIZACIÓN  (V para cerrar)", 19, FontStyles.Bold, Accent, 28);
            Label(panel.transform, "Filtros para ver mejor la escena y el minimapa.", 14, FontStyles.Italic, new Color(.75f, .78f, .82f), 20);

            brightness = SliderRow("Brillo", AccessibilitySettings.MinBrightness, AccessibilitySettings.MaxBrightness, false, out brightnessValue,
                v => Change(s => { s.brightness = v; return s; }));
            contrast = SliderRow("Contraste", AccessibilitySettings.MinContrast, AccessibilitySettings.MaxContrast, true, out contrastValue,
                v => Change(s => { s.contrast = v; return s; }));
            saturation = SliderRow("Saturación (−100 = grises)", AccessibilitySettings.MinSaturation, AccessibilitySettings.MaxSaturation, true, out saturationValue,
                v => Change(s => { s.saturation = v; return s; }));

            var invert = MakeButton(panel.transform, "Invertir colores: no", () => Change(s => { s.invert = !s.invert; return s; }));
            invertLabel = invert.GetComponentInChildren<TextMeshProUGUI>();

            Label(panel.transform, "Ayuda para daltonismo", 15, FontStyles.Normal, Text, 22);
            var visionRow = Row(panel.transform);
            foreach (var (vision, text) in new[] { (ColorVision.Normal, "Ninguna"), (ColorVision.Protanopia, "Protan."), (ColorVision.Deuteranopia, "Deutan."), (ColorVision.Tritanopia, "Tritan.") })
            {
                var v = vision;
                visionButtons.Add((MakeButton(visionRow, text, () => Change(s => { s.vision = v; return s; })), v));
            }

            Label(panel.transform, "Tamaño de la interfaz", 15, FontStyles.Normal, Text, 22);
            var scaleRow = Row(panel.transform);
            foreach (float scale in AccessibilitySettings.UiScales)
            {
                float k = scale;
                scaleButtons.Add((MakeButton(scaleRow, $"{scale * 100:0} %", () => Change(s => { s.uiScale = k; return s; })), k));
            }

            var presets = Row(panel.transform);
            MakeButton(presets, "Normal", () => { if (filters) filters.ResetToNeutral(); });
            MakeButton(presets, "Alto contraste", () => { if (filters) filters.UseHighContrast(); });
        }

        Slider SliderRow(string title, float min, float max, bool whole, out TextMeshProUGUI valueLabel, System.Action<float> onChange)
        {
            var header = Row(panel.transform);
            Label(header, title, 15, FontStyles.Normal, Text, 22).alignment = TextAlignmentOptions.MidlineLeft;
            valueLabel = Label(header, "", 15, FontStyles.Bold, Accent, 22);
            valueLabel.alignment = TextAlignmentOptions.MidlineRight;

            var go = DefaultControls.CreateSlider(new DefaultControls.Resources());
            go.name = "Slider_" + title.Split(' ')[0];
            go.transform.SetParent(panel.transform, false);
            go.AddComponent<LayoutElement>().preferredHeight = 20;
            var slider = go.GetComponent<Slider>();
            slider.minValue = min; slider.maxValue = max; slider.wholeNumbers = whole;
            foreach (var image in go.GetComponentsInChildren<Image>())
                image.color = image.name switch { "Background" => ButtonColor, "Fill" => Accent, "Handle" => Text, _ => image.color };
            slider.onValueChanged.AddListener(v => onChange(whole ? v : Mathf.Round(v * 10) / 10f));
            return slider;
        }

        static Transform Row(Transform parent)
        {
            var go = new GameObject("Fila", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            go.transform.SetParent(parent, false);
            var layout = go.GetComponent<HorizontalLayoutGroup>();
            layout.spacing = 6;
            layout.childControlHeight = layout.childControlWidth = true;
            layout.childForceExpandWidth = true;
            go.AddComponent<LayoutElement>().preferredHeight = 30;
            return go.transform;
        }

        static TextMeshProUGUI Label(Transform parent, string text, float size, FontStyles style, Color color, float height)
        {
            var go = new GameObject("Texto", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var label = go.AddComponent<TextMeshProUGUI>();
            label.text = text; label.fontSize = size; label.fontStyle = style; label.color = color;
            label.raycastTarget = false;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            go.AddComponent<LayoutElement>().preferredHeight = height;
            return label;
        }

        static Button MakeButton(Transform parent, string text, UnityEngine.Events.UnityAction onClick)
        {
            var go = new GameObject("Boton_" + text, typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);
            go.GetComponent<Image>().color = ButtonColor;
            go.AddComponent<LayoutElement>().preferredHeight = 30;
            var button = go.GetComponent<Button>();
            button.onClick.AddListener(onClick);
            var label = Label(go.transform, text, 14, FontStyles.Normal, Text, 30);
            label.alignment = TextAlignmentOptions.Center;
            var lr = label.rectTransform;
            lr.anchorMin = Vector2.zero; lr.anchorMax = Vector2.one; lr.offsetMin = lr.offsetMax = Vector2.zero;
            return button;
        }

        static void Paint(Button button, bool selected) => button.GetComponent<Image>().color = selected ? Selected : ButtonColor;
    }
}
