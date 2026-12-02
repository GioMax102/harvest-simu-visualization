using UnityEngine;

namespace HarvestSim.Visualization
{
    /// <summary>
    /// Conjunto de prefabs ProBuilder y materiales de la estación de trabajo agrícola
    /// (nave de almacén, oficina, báscula, tolva de recepción, banda transportadora y cobertizo).
    /// Se genera automáticamente con StationPrefabBuilder.Build() en Assets/Art/StationKit.asset.
    /// </summary>
    [CreateAssetMenu(fileName = "StationKit", menuName = "Harvest Sim/Kit de estación")]
    public class StationKit : ScriptableObject
    {
        [Header("Prefabs de estructuras")]
        public GameObject nave;
        public GameObject oficina;
        public GameObject bascula;
        public GameObject tolva;
        public GameObject banda;
        public GameObject cobertizo;

        [Header("Materiales nocturnos")]
        [Tooltip("Material de vidrio oscuro cuyas ventanas se iluminan automáticamente de noche con NightLight.")]
        public Material vidrioNoche;
    }
}
