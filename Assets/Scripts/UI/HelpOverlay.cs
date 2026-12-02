using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace HarvestSim.Visualization
{
    /// <summary>
    /// Superposición de ayuda en pantalla creada dinámicamente en tiempo de ejecución (uGUI + TMP).
    /// Las teclas H o F1 muestran/ocultan el panel centrado de controles; un aviso inferior breve
    /// se desvanece automáticamente a los 6 segundos.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class HelpOverlay : MonoBehaviour
    {
        public const string DefaultControlsText =
            "CÁMARA\n" +
            "  1 Libre · 2 Orbital · 3 Cenital · 4 Seguir · 5 Dron · 6 Primera persona · 7 Tour cinematográfico\n" +
            "  C  siguiente cámara      Tab  siguiente vehículo      F  encuadrar el campo\n" +
            "  WASD mover · Q/E bajar/subir · Shift rápido · Clic derecho mirar · Rueda zoom\n" +
            "SIMULACIÓN\n" +
            "  Espacio reproducir/pausa · , . tick anterior/siguiente · Inicio/Fin\n" +
            "VISTA\n" +
            "  N modo noche · V filtros de visualización (brillo, contraste, colores) · H ayuda";

        [Header("Contenido")]
        [TextArea(6, 16)]
        public string controlsText = DefaultControlsText;
        public string hintText = "H: ayuda · C: cámara · N: noche · V: filtros";
        public TMP_FontAsset font;

        [Header("Presentación")]
        public int canvasSortOrder = 200;
        public float hintVisibleSeconds = 6f;
        public float hintFadeSeconds = 1.2f;
        public bool startVisible;

        GameObject canvasRoot;
        GameObject helpPanel;
        TextMeshProUGUI bodyLabel;
        CanvasGroup hintGroup;
        float hintTimer;

        /// <summary>Indica si el panel central de ayuda está visible actualmente.</summary>
        public bool IsVisible => helpPanel != null && helpPanel.activeSelf;

        void Awake()
        {
            BuildUi();
            SetVisible(startVisible);
        }

        void OnDestroy()
        {
            if (canvasRoot != null)
            {
                if (Application.isPlaying) Destroy(canvasRoot);
                else DestroyImmediate(canvasRoot);
                canvasRoot = null;
            }
        }

        void Update()
        {
            var kb = Keyboard.current;
            if (kb != null && !UiFocus.Typing)
            {
                if (kb.hKey.wasPressedThisFrame || kb.f1Key.wasPressedThisFrame)
                    Toggle();
                else if (IsVisible && kb.escapeKey.wasPressedThisFrame)
                    Hide();
            }

            UpdateHintFade(Time.unscaledDeltaTime);
        }

        public void Show() => SetVisible(true);
        public void Hide() => SetVisible(false);
        public void Toggle() => SetVisible(!IsVisible);

        public void SetVisible(bool visible)
        {
            if (helpPanel == null) return;
            helpPanel.SetActive(visible);
            if (visible && bodyLabel != null)
                bodyLabel.text = controlsText;
        }

        /// <summary>Actualiza el texto mostrado tras editar controlsText por código.</summary>
        public void RefreshText()
        {
            if (bodyLabel != null)
                bodyLabel.text = controlsText;
        }

        void UpdateHintFade(float dt)
        {
            if (hintGroup == null || !hintGroup.gameObject.activeSelf)
                return;

            hintTimer += dt;
            float fadeStart = Mathf.Max(0f, hintVisibleSeconds - hintFadeSeconds);

            if (hintTimer >= hintVisibleSeconds)
            {
                hintGroup.alpha = 0f;
                hintGroup.gameObject.SetActive(false);
            }
            else if (hintTimer > fadeStart && hintFadeSeconds > 0.01f)
            {
                float t = (hintTimer - fadeStart) / hintFadeSeconds;
                hintGroup.alpha = Mathf.Clamp01(1f - t);
            }
        }

        void BuildUi()
        {
            if (canvasRoot != null) return;

            canvasRoot = new GameObject("Canvas_Ayuda");
            canvasRoot.transform.SetParent(transform, false);

            var canvas = canvasRoot.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = canvasSortOrder;

            var scaler = canvasRoot.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1600f, 900f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            // --- Panel centrado de controles ---
            helpPanel = new GameObject("Panel_Controles");
            helpPanel.transform.SetParent(canvasRoot.transform, false);
            var panelRect = helpPanel.AddComponent<RectTransform>();
            panelRect.anchorMin = new Vector2(0.5f, 0.5f);
            panelRect.anchorMax = new Vector2(0.5f, 0.5f);
            panelRect.pivot = new Vector2(0.5f, 0.5f);
            panelRect.sizeDelta = new Vector2(920f, 360f);

            var panelBg = helpPanel.AddComponent<Image>();
            panelBg.color = new Color(0.06f, 0.08f, 0.11f, 0.86f);
            panelBg.raycastTarget = false;

            // Borde sutil superior.
            var accent = new GameObject("Barra_Titulo");
            accent.transform.SetParent(helpPanel.transform, false);
            var accentRect = accent.AddComponent<RectTransform>();
            accentRect.anchorMin = new Vector2(0f, 1f);
            accentRect.anchorMax = new Vector2(1f, 1f);
            accentRect.pivot = new Vector2(0.5f, 1f);
            accentRect.sizeDelta = new Vector2(0f, 4f);
            var accentImg = accent.AddComponent<Image>();
            accentImg.color = new Color(0.92f, 0.72f, 0.22f, 0.95f);
            accentImg.raycastTarget = false;

            // Encabezado.
            TextMeshProUGUI title = CreateLabel(
                "Titulo_Ayuda",
                helpPanel.transform,
                "CONTROLES  (H / F1 para cerrar)",
                fontSize: 22f,
                style: FontStyles.Bold,
                color: new Color(0.96f, 0.80f, 0.30f, 1f),
                alignment: TextAlignmentOptions.MidlineLeft);
            var titleRect = title.rectTransform;
            titleRect.anchorMin = new Vector2(0f, 1f);
            titleRect.anchorMax = new Vector2(1f, 1f);
            titleRect.pivot = new Vector2(0.5f, 1f);
            titleRect.offsetMin = new Vector2(28f, -54f);
            titleRect.offsetMax = new Vector2(-28f, -14f);

            // Cuerpo con la lista de controles.
            bodyLabel = CreateLabel(
                "Lista_Controles",
                helpPanel.transform,
                controlsText,
                fontSize: 18f,
                style: FontStyles.Normal,
                color: new Color(0.93f, 0.95f, 0.97f, 1f),
                alignment: TextAlignmentOptions.TopLeft);
            bodyLabel.lineSpacing = 8f;
            var bodyRect = bodyLabel.rectTransform;
            bodyRect.anchorMin = new Vector2(0f, 0f);
            bodyRect.anchorMax = new Vector2(1f, 1f);
            bodyRect.offsetMin = new Vector2(28f, 22f);
            bodyRect.offsetMax = new Vector2(-28f, -64f);

            // --- Aviso inferior temporal ---
            var hintGo = new GameObject("Aviso_Atajos");
            hintGo.transform.SetParent(canvasRoot.transform, false);
            var hintRect = hintGo.AddComponent<RectTransform>();
            hintRect.anchorMin = new Vector2(0.5f, 0f);
            hintRect.anchorMax = new Vector2(0.5f, 0f);
            hintRect.pivot = new Vector2(0.5f, 0f);
            hintRect.anchoredPosition = new Vector2(0f, 18f);
            hintRect.sizeDelta = new Vector2(440f, 34f);

            var hintBg = hintGo.AddComponent<Image>();
            hintBg.color = new Color(0.06f, 0.08f, 0.11f, 0.72f);
            hintBg.raycastTarget = false;

            hintGroup = hintGo.AddComponent<CanvasGroup>();
            hintGroup.alpha = 1f;
            hintGroup.blocksRaycasts = false;
            hintGroup.interactable = false;

            TextMeshProUGUI hintLabel = CreateLabel(
                "Texto_Aviso",
                hintGo.transform,
                hintText,
                fontSize: 15f,
                style: FontStyles.Normal,
                color: new Color(0.92f, 0.94f, 0.96f, 0.95f),
                alignment: TextAlignmentOptions.Center);
            hintLabel.rectTransform.anchorMin = Vector2.zero;
            hintLabel.rectTransform.anchorMax = Vector2.one;
            hintLabel.rectTransform.offsetMin = Vector2.zero;
            hintLabel.rectTransform.offsetMax = Vector2.zero;
        }

        TextMeshProUGUI CreateLabel(
            string objName,
            Transform parent,
            string text,
            float fontSize,
            FontStyles style,
            Color color,
            TextAlignmentOptions alignment)
        {
            var go = new GameObject(objName);
            go.transform.SetParent(parent, false);
            var tmp = go.AddComponent<TextMeshProUGUI>();
            if (font != null) tmp.font = font;
            tmp.text = text;
            tmp.fontSize = fontSize;
            tmp.fontStyle = style;
            tmp.color = color;
            tmp.alignment = alignment;
            tmp.textWrappingMode = TextWrappingModes.Normal;
            tmp.raycastTarget = false;
            return tmp;
        }
    }
}
