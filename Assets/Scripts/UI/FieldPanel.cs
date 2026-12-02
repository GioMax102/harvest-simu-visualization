using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace HarvestSim.Visualization
{
    /// <summary>
    /// Panel «Campo nuevo» (plan de costos y flota, F8): medidas del campo, flota y plazo; botones para simular, pedir
    /// una recomendación de flota, reproducir la recomendada y abrir el dashboard. Solo arma y muestra: el servidor
    /// hace la simulación, las cuentas y la recomendación (TraceClient). La jerarquía la genera HarvestHudBuilder.
    /// </summary>
    public sealed class FieldPanel : MonoBehaviour
    {
        public TMP_InputField lengthInput, widthInput, deadlineInput;
        public TMP_Dropdown harvestersDropdown, cartsDropdown;
        public TMP_Text summaryText, statusText;
        public Button simulateButton, recommendButton, playRecommendedButton, dashboardButton, closeButton;

        public FieldLimits Limits { get; private set; } = new();
        public int Harvesters => (harvestersDropdown ? harvestersDropdown.value : 1) + 1;
        public int Carts => (cartsDropdown ? cartsDropdown.value : 1) + 1;
        public bool IsOpen => gameObject.activeSelf;

        void Awake()
        {
            foreach (var input in new[] { lengthInput, widthInput, deadlineInput })
                if (input) input.onValueChanged.AddListener(_ => RefreshSummary());
            if (closeButton) closeButton.onClick.AddListener(() => SetOpen(false));
            RefreshSummary();
        }

        public void SetOpen(bool open) => gameObject.SetActive(open);
        public void Toggle() => SetOpen(!IsOpen);

        /// <summary>Límites del servidor: opciones de flota y, si están vacías, las medidas por defecto (100 ha).</summary>
        public void SetLimits(FieldLimits limits)
        {
            Limits = limits ?? new FieldLimits();
            static void Options(TMP_Dropdown dropdown, int max, int keep)
            {
                if (!dropdown) return;
                var options = new List<string>();
                for (int i = 1; i <= max; i++) options.Add(i.ToString());
                dropdown.ClearOptions(); dropdown.AddOptions(options);
                dropdown.SetValueWithoutNotify(Mathf.Clamp(keep - 1, 0, max - 1));
            }
            Options(harvestersDropdown, Limits.MaxHarvesters, Harvesters);
            Options(cartsDropdown, Limits.MaxCarts, Carts);
            string side = Limits.DefaultSide.ToString("0");
            if (lengthInput && string.IsNullOrWhiteSpace(lengthInput.text)) lengthInput.SetTextWithoutNotify(side);
            if (widthInput && string.IsNullOrWhiteSpace(widthInput.text)) widthInput.SetTextWithoutNotify(side);
            RefreshSummary();
        }

        public bool TryRead(out FieldInput input, out string error) =>
            FieldRequests.TryRead(lengthInput ? lengthInput.text : null, widthInput ? widthInput.text : null,
                deadlineInput ? deadlineInput.text : null, Limits, out input, out error);

        public void SetFleet(int harvesters, int carts)
        {
            if (harvestersDropdown) harvestersDropdown.SetValueWithoutNotify(Mathf.Clamp(harvesters - 1, 0, harvestersDropdown.options.Count - 1));
            if (cartsDropdown) cartsDropdown.SetValueWithoutNotify(Mathf.Clamp(carts - 1, 0, cartsDropdown.options.Count - 1));
        }

        public void ShowStatus(string text) { if (statusText) statusText.text = text ?? ""; }

        /// <summary>Mientras corre una petición no se manda otra; «Reproducir» y «Dashboard» solo con algo que mostrar.</summary>
        public void SetBusy(bool busy, bool hasRecommendation, bool hasDashboard)
        {
            if (simulateButton) simulateButton.interactable = !busy;
            if (recommendButton) recommendButton.interactable = !busy;
            if (playRecommendedButton) playRecommendedButton.interactable = !busy && hasRecommendation;
            if (dashboardButton) dashboardButton.interactable = hasDashboard;
        }

        public void RefreshSummary()
        {
            if (summaryText)
                summaryText.text = FieldRequests.Summary(lengthInput ? lengthInput.text : null, widthInput ? widthInput.text : null,
                    deadlineInput ? deadlineInput.text : null, Limits);
        }
    }
}
