using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace HarvestSim.Visualization
{
    /// <summary>
    /// Aviso arriba al centro con la cámara activa («Cámara 5 · Dron — cosechadora_1»). Aparece al cambiar de toma y
    /// se desvanece a los 2.5 s. Lo crea <see cref="CameraDirector"/>.
    /// </summary>
    public sealed class ShotBanner : MonoBehaviour
    {
        public float visibleSeconds = 2.5f, fadeSeconds = .6f;
        CanvasGroup group;
        TextMeshProUGUI text;
        float shownAt = -10;

        public static ShotBanner Create(Transform parent)
        {
            var go = new GameObject("Aviso_Camara", typeof(Canvas), typeof(CanvasScaler), typeof(CanvasGroup));
            go.transform.SetParent(parent, false);
            var canvas = go.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 120;
            var scaler = go.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1600, 900);
            var banner = go.AddComponent<ShotBanner>();
            banner.group = go.GetComponent<CanvasGroup>();
            banner.group.alpha = 0; banner.group.blocksRaycasts = false; banner.group.interactable = false;

            var panel = new GameObject("Fondo", typeof(RectTransform), typeof(Image));
            panel.transform.SetParent(go.transform, false);
            var pr = (RectTransform)panel.transform;
            pr.anchorMin = pr.anchorMax = new Vector2(.5f, 1); pr.pivot = new Vector2(.5f, 1);
            pr.anchoredPosition = new Vector2(0, -78); pr.sizeDelta = new Vector2(520, 46);
            var image = panel.GetComponent<Image>();
            image.color = new Color(.06f, .08f, .06f, .78f); image.raycastTarget = false;

            var label = new GameObject("Texto", typeof(RectTransform), typeof(TextMeshProUGUI));
            label.transform.SetParent(panel.transform, false);
            var lr = (RectTransform)label.transform;
            lr.anchorMin = Vector2.zero; lr.anchorMax = Vector2.one; lr.offsetMin = new Vector2(16, 4); lr.offsetMax = new Vector2(-16, -4);
            banner.text = label.GetComponent<TextMeshProUGUI>();
            banner.text.alignment = TextAlignmentOptions.Center;
            banner.text.fontSize = 22; banner.text.color = Color.white; banner.text.raycastTarget = false;
            banner.text.textWrappingMode = TextWrappingModes.NoWrap;
            return banner;
        }

        public void Show(string message)
        {
            if (!text) return;
            text.text = message;
            shownAt = Time.unscaledTime;
            group.alpha = 1;
        }

        void Update()
        {
            if (!group) return;
            float age = Time.unscaledTime - shownAt;
            group.alpha = age < visibleSeconds ? 1 : Mathf.Clamp01(1 - (age - visibleSeconds) / fadeSeconds);
        }
    }
}
