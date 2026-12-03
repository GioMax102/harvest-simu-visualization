using System.Collections.Generic;
using UnityEngine;

namespace HarvestSim.Visualization
{
    /// <summary>
    /// Lo que se agregó a la vista para el curso de gráficas, conectado con el estado del trace:
    /// cerros de fondo con heightmap (Terrain), la estación de ProBuilder, la roca escaneada (Gaussian splats),
    /// el modo noche con faros y postes, la ayuda en pantalla, y en cada vehículo la animación de descarga
    /// (sinfín y chorro de grano), el grano visible en el carro, ruedas, molinete y polvo.
    /// Solo lee el estado; no cambia nada de la simulación.
    /// </summary>
    public sealed class WorldExtras
    {
        readonly List<GameObject> objects = new();
        readonly Dictionary<string, UnloadAuger> augers = new();
        readonly Dictionary<string, CartLoad> loads = new();
        readonly Dictionary<string, VehicleFx> effects = new();
        WorldView world;

        public BackgroundHills Hills { get; private set; }
        public DayNightController DayNight { get; private set; }
        /// <summary>Filtros de visualización (tecla V); solo existen en Play.</summary>
        public AccessibilityFilters Filters { get; private set; }

        public void Build(WorldView view, TraceData trace)
        {
            world = view;
            var art = view.art;
            var grid = view.Grid;
            float cell = grid.CellSize;

            // Cerros de fondo con el heightmap: el campo y sus orillas quedan planos.
            if (art.hillsHeightmap)
            {
                var layers = new List<TerrainLayer>();
                for (int i = 0; i < (art.terrainDiffuse?.Length ?? 0); i++)
                    if (art.terrainDiffuse[i])
                        layers.Add(BackgroundHills.MakeLayer(art.terrainDiffuse[i],
                            art.terrainNormal != null && i < art.terrainNormal.Length ? art.terrainNormal[i] : null, i == 2 ? 9f : 14f));
                var area = grid.WorldBounds;
                area.Encapsulate(view.StationPosition + grid.StationOffset(new Vector3(60, 0, cell * 4)));
                // La parte plana del terreno queda un poco debajo de la planicie de pasto (que la tapa); los cerros
                // salen de ella alrededor del campo. Lo más bajo del relieve del campo se muestrea en la cuadrícula.
                float lowest = float.MaxValue;
                for (int i = 0; i <= 16; i++)
                    for (int j = 0; j <= 16; j++)
                        lowest = Mathf.Min(lowest, grid.GroundHeight(Mathf.Lerp(area.min.x, area.max.x, i / 16f), Mathf.Lerp(area.min.z, area.max.z, j / 16f)));
                Hills = BackgroundHills.Build(view.structuresRoot, area, art.hillsHeightmap, art.terrainMaterial, layers.ToArray(),
                    maxHeight: Mathf.Clamp(Mathf.Max(area.size.x, area.size.z) * .28f, 110, 320),
                    sizeMultiplier: 6f, flatMargin: cell * 6, falloff: Mathf.Max(260, cell * 22),
                    groundY: Mathf.Min(0, lowest) - 1.2f);
                if (Hills) objects.Add(Hills.gameObject);
            }

            // Estación de trabajo (ProBuilder + prefabs + primitivas) junto a la bodega.
            var station = StationDressing.Build(view.structuresRoot, view.StationPosition, cell, art.stationKit,
                (x, z) => grid.GroundHeight(x, z), grid.StationYaw);
            if (station) objects.Add(station);

            // Roca escaneada: la principal junto a la bodega y unas copias lejanas en las orillas.
            if (art.rockSplat)
            {
                var b = grid.WorldBounds;
                var featured = view.StationPosition + grid.StationOffset(new Vector3(-cell * 2.4f, 0, cell * 1.2f));
                featured.y = grid.GroundHeight(featured);
                objects.Add(SplatRenderer.Create(view.structuresRoot, art.rockSplat, featured, 35f, 2.2f, 1, art.splatMaterial).gameObject);
                var random = new System.Random(7);
                for (int i = 0; i < 6; i++)
                {
                    float t = (float)random.NextDouble();
                    var p = (i % 4) switch
                    {
                        0 => new Vector3(Mathf.Lerp(b.min.x, b.max.x, t), 0, b.min.z - cell * 1.8f),
                        1 => new Vector3(b.max.x + cell * 1.8f, 0, Mathf.Lerp(b.min.z, b.max.z, t)),
                        2 => new Vector3(b.min.x - cell * 1.8f, 0, Mathf.Lerp(b.min.z, b.max.z, t)),
                        _ => new Vector3(Mathf.Lerp(b.min.x, b.max.x, t), 0, b.max.z + cell * 3.5f),
                    };
                    p.y = grid.GroundHeight(p);
                    float scale = 1.2f + (float)random.NextDouble() * 1.6f;
                    objects.Add(SplatRenderer.Create(view.structuresRoot, art.rockSplat, p, random.Next(0, 360), scale, 3, art.splatMaterial).gameObject);
                }
            }

            // Modo noche (N) y ayuda en pantalla (H), una sola vez por escena.
            // Cuelgan de la raíz de estructuras: se destruyen con el mundo y no ensucian la escena (vista previa).
            var dayNight = new GameObject("Dia_Noche");
            dayNight.transform.SetParent(view.structuresRoot, false);
            DayNight = dayNight.AddComponent<DayNightController>();
            DayNight.nightSkybox = art.nightSkyMaterial;
            objects.Add(dayNight);
            if (Application.isPlaying)
            {
                var help = new GameObject("Ayuda");
                help.transform.SetParent(view.structuresRoot, false);
                help.AddComponent<HelpOverlay>();
                objects.Add(help);
                // Filtros de visualización (V): brillo, contraste, saturación, invertir, daltonismo y tamaño del HUD.
                Filters = AccessibilityFilters.Create(view.structuresRoot, art);
                objects.Add(Filters.gameObject);
            }
            // Postes de luz alrededor del campo (primitivas + luces que se encienden de noche).
            var bounds = grid.WorldBounds;
            var posts = new GameObject("Postes_de_luz");
            posts.transform.SetParent(view.structuresRoot, false);
            objects.Add(posts);
            float step = Mathf.Max(cell * 6, Mathf.Max(bounds.size.x, bounds.size.z) / 6);
            for (float x = bounds.min.x; x <= bounds.max.x + 1; x += step)
            {
                var p = new Vector3(x, 0, bounds.max.z + cell * .9f);
                p.y = grid.GroundHeight(p);
                PrimitiveProps.LampPost(posts.transform, p, 7f);
            }

            // Vehículos: faros, efectos y animaciones de descarga.
            foreach (var pair in view.Agents)
            {
                var agent = pair.Value;
                var local = LocalBodyBounds(agent);
                bool harvester = agent.AgentType == "cosechadora";
                VehicleLights.Attach(agent.transform, local, harvester);
                effects[pair.Key] = VehicleFx.Attach(agent.transform, local, harvester);
                if (harvester) augers[pair.Key] = UnloadAuger.Attach(agent.transform, local, art.paintedMetalMaterial, art.grainStreamMaterial);
                else loads[pair.Key] = CartLoad.Attach(agent.transform, local, art.grainMaterial);
            }
        }

        static Bounds LocalBodyBounds(AgentView agent)
        {
            var root = agent.transform;
            var renderers = agent.Body ? agent.Body.GetComponentsInChildren<Renderer>() : new Renderer[0];
            if (renderers.Length == 0) return new Bounds(Vector3.up * 2, new Vector3(4, 4, 8));
            var inverse = root.worldToLocalMatrix;
            var b = new Bounds(inverse.MultiplyPoint3x4(renderers[0].bounds.center), Vector3.zero);
            foreach (var r in renderers)
            {
                var rb = r.bounds;
                for (int i = 0; i < 8; i++)
                {
                    var corner = rb.center + Vector3.Scale(rb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    b.Encapsulate(inverse.MultiplyPoint3x4(corner));
                }
            }
            return b;
        }

        /// <summary>Estado de cada tick: quién descarga, cuánto grano lleva el carro y quién cosecha.</summary>
        public void Render(PlaybackState state, TraceData trace)
        {
            if (world == null) return;
            var agents = world.Agents;
            foreach (var pair in augers)
            {
                if (!state.Agents.TryGetValue(pair.Key, out var h)) continue;
                // Descarga: la cosechadora transfiere detenida, o un carro la acompaña recibiendo en marcha.
                AgentView receiver = null;
                float best = float.MaxValue;
                foreach (var other in agents)
                {
                    if (other.Value.AgentType == "cosechadora" || !state.Agents.TryGetValue(other.Key, out var c)) continue;
                    bool receiving = c.Status is "RECIBIENDO_EN_MARCHA" or "ESPERANDO_TRANSFERENCIA";
                    if (!receiving) continue;
                    float d = (other.Value.transform.position - agents[pair.Key].transform.position).sqrMagnitude;
                    if (d < best) { best = d; receiver = other.Value; }
                }
                float cell = world.Grid.CellSize;
                bool near = receiver && best < cell * cell * 4.5f;
                bool unloading = h.Status == "TRANSFIRIENDO" || (near && receiver && state.Agents[receiver.AgentId].Status == "RECIBIENDO_EN_MARCHA");
                pair.Value.SetUnloading(unloading, unloading && receiver ? CartHopper(receiver) : (Vector3?)null);
                if (effects.TryGetValue(pair.Key, out var fx)) fx.SetHarvesting(h.Status == "COSECHANDO");
            }
            foreach (var pair in loads)
            {
                if (!state.Agents.TryGetValue(pair.Key, out var c) || !trace.Agents.TryGetValue(pair.Key, out var data)) continue;
                pair.Value.SetFill(data.Capacity > 0 ? Mathf.Clamp01((float)c.Load / data.Capacity) : 0);
                pair.Value.SetDumping(c.Status == "DESCARGANDO");
            }
        }

        /// <summary>Lleva las animaciones a su estado final sin esperar cuadros (capturas en el editor).</summary>
        public void Settle()
        {
            foreach (var a in augers.Values) if (a) a.Settle();
            foreach (var l in loads.Values) if (l) l.Settle();
            if (DayNight) DayNight.SetNight(DayNight.IsNight, instant: true);
        }

        static Vector3 CartHopper(AgentView cart)
        {
            var t = cart.transform;
            var local = LocalBodyBounds(cart);
            // la tolva del remolque: mitad trasera del vehículo, a media altura
            return t.TransformPoint(new Vector3(local.center.x, local.max.y * .9f, Mathf.Lerp(local.min.z, local.center.z, .45f)));
        }

        public void Destroy()
        {
            foreach (var go in objects) if (go) Object.Destroy(go);
            objects.Clear(); augers.Clear(); loads.Clear(); effects.Clear();
            Hills = null; world = null;
        }
    }
}
