using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

namespace HarvestSim.Visualization
{
    /// <summary>
    /// Segunda cámara del proyecto (requisito «uso de cámaras»): una cámara ortográfica cenital que dibuja todo el
    /// campo en una <see cref="RenderTexture"/>, mostrada en una esquina con un <see cref="RawImage"/>. Se muestra u
    /// oculta con M (lo maneja <see cref="CameraDirector"/>). Como es otra cámara, se renderiza aparte de la principal:
    /// sin sombras ni posproceso, para que cueste poco.
    /// </summary>
    public sealed class Minimap : MonoBehaviour
    {
        public int resolution = 512;
        public float sizeOnScreen = .22f; // fracción del alto de la pantalla
        public bool visible = true;

        Camera cam;
        RenderTexture texture;
        RawImage image;
        GameObject panel;
        WorldView world;

        public Camera Camera => cam;

        public void Initialize(WorldView view)
        {
            world = view;
            if (!cam)
            {
                cam = gameObject.AddComponent<Camera>();
                cam.orthographic = true;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(.12f, .16f, .12f);
                cam.depth = -10;                       // la principal se dibuja después en pantalla
                cam.useOcclusionCulling = false;
                var data = cam.GetUniversalAdditionalCameraData();
                data.renderShadows = false;
                data.renderPostProcessing = false;
                data.antialiasing = AntialiasingMode.None;
                texture = new RenderTexture(resolution, resolution, 16) { name = "Minimapa", antiAliasing = 1 };
                cam.targetTexture = texture;
                BuildPanel();
            }
            Frame();
            SetVisible(visible);
        }

        void BuildPanel()
        {
            panel = new GameObject("Minimapa_UI", typeof(Canvas), typeof(CanvasScaler));
            panel.transform.SetParent(transform, false);
            var canvas = panel.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 50;
            var frame = new GameObject("Marco", typeof(RectTransform), typeof(Image));
            frame.transform.SetParent(panel.transform, false);
            var fr = (RectTransform)frame.transform;
            fr.anchorMin = fr.anchorMax = fr.pivot = new Vector2(1, 0);
            fr.anchoredPosition = new Vector2(-16, 120);
            frame.GetComponent<Image>().color = new Color(0, 0, 0, .55f);
            var img = new GameObject("Imagen", typeof(RectTransform), typeof(RawImage));
            img.transform.SetParent(frame.transform, false);
            var ir = (RectTransform)img.transform;
            ir.anchorMin = Vector2.zero; ir.anchorMax = Vector2.one;
            ir.offsetMin = Vector2.one * 3; ir.offsetMax = -Vector2.one * 3;
            image = img.GetComponent<RawImage>();
            image.texture = texture;
            image.raycastTarget = false;
            frame.GetComponent<Image>().raycastTarget = false;
        }

        public void Frame()
        {
            if (!cam || world == null || world.Grid == null) return;
            var area = world.Grid.WorldBounds;
            float half = Mathf.Max(area.extents.x, area.extents.z) * 1.08f;
            cam.orthographicSize = half;
            cam.transform.SetPositionAndRotation(area.center + Vector3.up * 600, Quaternion.Euler(90, 0, 0));
            cam.nearClipPlane = 1; cam.farClipPlane = 1500;
            if (image)
            {
                var fr = (RectTransform)image.transform.parent;
                float h = Screen.height * sizeOnScreen;
                fr.sizeDelta = new Vector2(h, h);
            }
        }

        public void Toggle() => SetVisible(!visible);

        public void SetVisible(bool on)
        {
            visible = on;
            if (cam) cam.enabled = on;
            if (panel) panel.SetActive(on);
        }

        void LateUpdate()
        {
            if (!visible || !image) return;
            var fr = (RectTransform)image.transform.parent;
            float h = Screen.height * sizeOnScreen;
            if (Mathf.Abs(fr.sizeDelta.y - h) > 1) fr.sizeDelta = new Vector2(h, h);
        }

        void OnDestroy()
        {
            if (texture) { texture.Release(); Destroy(texture); }
        }
    }
}
