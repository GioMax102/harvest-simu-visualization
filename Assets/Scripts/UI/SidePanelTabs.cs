using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace HarvestSim.Visualization
{
    /// <summary>
    /// Pestañas del panel lateral (Escenario · Agentes · Campo · Eventos · Leyenda): una sola página visible a la vez,
    /// cada una con su información. La jerarquía la genera HarvestHudBuilder; aquí solo se cambia de página.
    /// </summary>
    public sealed class SidePanelTabs : MonoBehaviour
    {
        public Button[] tabs = Array.Empty<Button>();
        public GameObject[] pages = Array.Empty<GameObject>();
        public ScrollRect scroll;
        public Color activeColor = new(.95f, .70f, .24f), activeText = new(.12f, .1f, .06f);
        public Color idleColor = new(1, 1, 1, 0), idleText = new(.64f, .68f, .64f);
        [Tooltip("Pestaña que se muestra al abrir.")]
        public int initialTab;

        public int Selected { get; private set; } = -1;
        public string SelectedName => Selected >= 0 && Selected < pages.Length ? PageName(pages[Selected]) : null;

        static string PageName(GameObject page) => page ? page.name.Replace("Pagina_", "") : null;

        void Awake()
        {
            for (int i = 0; i < tabs.Length; i++)
            {
                if (!tabs[i]) continue;
                int index = i;
                tabs[i].onClick.AddListener(() => Select(index));
            }
            Select(Mathf.Clamp(initialTab, 0, Mathf.Max(0, pages.Length - 1)));
        }

        /// <summary>Muestra la página `index` y marca su pestaña; vuelve al inicio del desplazamiento.</summary>
        public void Select(int index)
        {
            if (index < 0 || index >= pages.Length) return;
            Selected = index;
            for (int i = 0; i < pages.Length; i++)
                if (pages[i]) pages[i].SetActive(i == index);
            for (int i = 0; i < tabs.Length; i++)
            {
                if (!tabs[i]) continue;
                bool on = i == index;
                if (tabs[i].targetGraphic) tabs[i].targetGraphic.color = on ? activeColor : idleColor;
                var label = tabs[i].GetComponentInChildren<TMP_Text>(true);
                if (label) { label.color = on ? activeText : idleText; label.fontStyle = on ? FontStyles.Bold : FontStyles.Normal; }
            }
            if (scroll && scroll.content) LayoutRebuilder.ForceRebuildLayoutImmediate(scroll.content);
            if (scroll) scroll.verticalNormalizedPosition = 1;
        }

        /// <summary>Por nombre: «Escenario», «Agentes», «Campo», «Eventos» o «Leyenda».</summary>
        public bool Select(string name)
        {
            int index = Array.FindIndex(pages, p => PageName(p) == name);
            if (index >= 0) Select(index);
            return index >= 0;
        }
    }
}
