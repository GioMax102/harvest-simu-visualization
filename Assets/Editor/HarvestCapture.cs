using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarvestSim.Visualization;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace HarvestSim.Editor
{
    /// <summary>
    /// Capturas PNG de la vista realista sin abrir el editor (modo batch), para revisar cambios visuales.
    /// Uso: Unity -batchmode -projectPath ... -executeMethod HarvestSim.Editor.HarvestCapture.CaptureFromCommandLine
    ///      -captureDir RUTA [-captureTrace Assets/...json] [-captureTick N] [-captureFraction 0..1] -quit
    /// </summary>
    public static class HarvestCapture
    {
        static string catalogPath;

        public static void CaptureFromCommandLine()
        {
            var args = Environment.GetCommandLineArgs();
            string Arg(string name, string fallback)
            {
                int i = Array.IndexOf(args, name);
                return i >= 0 && i + 1 < args.Length ? args[i + 1] : fallback;
            }
            string dir = Arg("-captureDir", "Temp/Capturas");
            string trace = Arg("-captureTrace", "Assets/Data/Traces/entrega2/escenario_f__subasta__seed0.json");
            int tick = int.Parse(Arg("-captureTick", "120"));
            float fraction = float.Parse(Arg("-captureFraction", ".5"), System.Globalization.CultureInfo.InvariantCulture);
            int width = int.Parse(Arg("-captureWidth", "1600")), height = int.Parse(Arg("-captureHeight", "900"));
            HarvestArtBuilder.Build();
            catalogPath = Arg("-captureCatalog", null);  // respuesta guardada de GET /api/escenarios (títulos del selector)
            if (Array.IndexOf(args, "-captureHud") >= 0) CaptureHud(dir, trace, tick, width, height);
            else if (Array.IndexOf(args, "-captureCourse") >= 0) CaptureCourse(dir, trace, tick, width, height);
            else Capture(dir, trace, tick, fraction, width, height);
        }

        public static List<string> Capture(string dir, string tracePath, int tick, float fraction, int width, int height)
        {
            Directory.CreateDirectory(dir);
            var scene = EditorSceneManager.OpenScene(HarvestSceneBuilder.ScenePath);
            HarvestScenePreview.Clear();
            var controller = UnityEngine.Object.FindFirstObjectByType<PlaybackController>();
            var world = controller.worldView;
            var data = TraceLoader.Parse(File.ReadAllText(tracePath));
            var current = new TracePlayback(data); current.Seek(tick);
            var next = new TracePlayback(data); next.Seek(tick + 1);
            world.Build(data);
            world.Render(current.State);
            if (fraction > 0 && next.State.Tick > current.State.Tick) world.Interpolate(current.State, next.State, fraction);

            foreach (var agent in world.Agents.Values)
            {
                var body = agent.Body ? agent.Body.GetComponent<Renderer>() : null;
                Debug.Log($"Vehículo {agent.AgentId}: body={(body ? body.bounds.ToString() : "sin Body")} activo={(body ? body.enabled && body.gameObject.activeInHierarchy : false)} pos={agent.transform.position}");
            }
            var camera = world.mapCamera;
            camera.rect = new Rect(0, 0, 1, 1);
            camera.aspect = width / (float)height;
            var rig = world.Rig;
            var files = new List<string>();
            string name = Path.GetFileNameWithoutExtension(tracePath);

            rig.ResetView(CameraMode.Orbit);
            WarmUp(camera, width, height);
            files.Add(Shot(camera, world, width, height, Path.Combine(dir, $"{name}_t{tick}_panorama.png")));

            var harvester = world.Agents.Values.FirstOrDefault(a => a.AgentType == "cosechadora");
            if (harvester)
            {
                var forward = harvester.transform.forward;
                float yaw = Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg + 35;
                rig.SetOrbit(harvester.transform.position, yaw, 24, world.Grid.CellSize * 3.2f);
                files.Add(Shot(camera, world, width, height, Path.Combine(dir, $"{name}_t{tick}_cosechadora.png")));
                rig.SetOrbit(harvester.transform.position + Vector3.up * 2, yaw + 150, 14, world.Grid.CellSize * 2.2f);
                files.Add(Shot(camera, world, width, height, Path.Combine(dir, $"{name}_t{tick}_ras.png")));
            }
            var warehouse = world.Grid.CellToWorld(world.Grid.Warehouse.x, world.Grid.Warehouse.y);
            rig.SetOrbit(warehouse + new Vector3(-6, 4, 10), 135, 22, world.Grid.CellSize * 5);
            files.Add(Shot(camera, world, width, height, Path.Combine(dir, $"{name}_t{tick}_bodega.png")));

            rig.ResetView(CameraMode.Top);
            files.Add(Shot(camera, world, width, height, Path.Combine(dir, $"{name}_t{tick}_cenital.png")));

            world.Clear();
            EditorSceneManager.OpenScene(scene.path);
            foreach (var file in files) Debug.Log("Captura: " + file);
            return files;
        }

        /// <summary>
        /// Tomas del curso de gráficas (requisitos): cerros con heightmap, estación de ProBuilder, roca escaneada,
        /// descarga con el sinfín, cámara de cabina, dron y modo noche. Busca un tick con una transferencia cerca de
        /// <paramref name="tick"/> para que se vea el chorro de grano.
        /// </summary>
        public static List<string> CaptureCourse(string dir, string tracePath, int tick, int width, int height)
        {
            Directory.CreateDirectory(dir);
            var scene = EditorSceneManager.OpenScene(HarvestSceneBuilder.ScenePath);
            HarvestScenePreview.Clear();
            var controller = UnityEngine.Object.FindFirstObjectByType<PlaybackController>();
            var world = controller.worldView;
            var data = TraceLoader.Parse(File.ReadAllText(tracePath));
            WorldView.EditorCaptures = true;
            var playback = new TracePlayback(data);
            // un tick con transferencia (estacionaria o en marcha) a partir del pedido
            int chosen = tick;
            for (int t = tick; t < Math.Min(data.TotalTicks, tick + 4000); t++)
            {
                playback.Seek(t);
                if (playback.State.Agents.Values.Any(a => a.Status is "TRANSFIRIENDO" or "RECIBIENDO_EN_MARCHA")) { chosen = t; break; }
            }
            playback.Seek(chosen);
            world.Build(data);
            world.Render(playback.State);
            world.Extras?.Settle();
            var camera = world.mapCamera;
            camera.rect = new Rect(0, 0, 1, 1);
            camera.aspect = width / (float)height;
            var rig = world.Rig; var director = world.Director;
            var files = new List<string>();
            string name = Path.GetFileNameWithoutExtension(tracePath) + $"_t{chosen}";
            void Pose(Vector3 position, Vector3 look)
            {
                rig.enabled = false; camera.orthographic = false;
                camera.transform.SetPositionAndRotation(position, Quaternion.LookRotation(look - position, Vector3.up));
            }
            var area = world.Grid.WorldBounds;
            float cell = world.Grid.CellSize;
            rig.ResetView(CameraMode.Orbit);
            WarmUp(camera, width, height, 4);
            // 1) panorámica alta: el campo plano y los cerros de fondo
            Pose(area.center + new Vector3(-area.size.x * .9f, Mathf.Max(area.size.x, area.size.z) * .45f, -area.size.z * 1.1f), area.center);
            camera.farClipPlane = 8000;
            files.Add(Shot(camera, world, width, height, Path.Combine(dir, $"{name}_curso_cerros.png")));
            // 2) estación de trabajo
            var station = world.StationPosition;
            Pose(station + new Vector3(cell * 4.5f, cell * 2.2f, -cell * 1.5f), station + new Vector3(cell * 1.2f, 2, cell * 1.6f));
            files.Add(Shot(camera, world, width, height, Path.Combine(dir, $"{name}_curso_estacion.png")));
            // 3) roca escaneada
            var rock = station + new Vector3(-cell * 2.4f, 0, cell * 1.2f);
            rock.y = world.Grid.GroundHeight(rock);
            Pose(rock + new Vector3(4.5f, 2.6f, -5.5f), rock + Vector3.up * 1.6f);
            files.Add(Shot(camera, world, width, height, Path.Combine(dir, $"{name}_curso_roca.png")));
            // 4) descarga: la cosechadora que transfiere, vista desde un costado
            var harvester = world.Agents.Values.FirstOrDefault(a => a.AgentType == "cosechadora" &&
                (playback.State.Agents[a.AgentId].Status == "TRANSFIRIENDO" ||
                 playback.State.Agents.Values.Any(c => c.Status == "RECIBIENDO_EN_MARCHA")))
                ?? world.Agents.Values.FirstOrDefault(a => a.AgentType == "cosechadora");
            if (harvester)
            {
                var h = harvester.transform;
                Pose(h.position - h.right * cell * 1.6f - h.forward * cell * 1.2f + Vector3.up * cell * .9f, h.position + Vector3.up * 2.5f - h.right * cell * .4f);
                files.Add(Shot(camera, world, width, height, Path.Combine(dir, $"{name}_curso_descarga.png")));
                // 5) cabina y dron, con las poses del director de cámaras
                if (director)
                {
                    director.PoseFor(ShotMode.PrimeraPersona, harvester, out var p1, out var r1, out var fov1);
                    camera.transform.SetPositionAndRotation(p1, r1); camera.fieldOfView = fov1; camera.nearClipPlane = .1f;
                    files.Add(Shot(camera, world, width, height, Path.Combine(dir, $"{name}_curso_cabina.png")));
                    director.PoseFor(ShotMode.Dron, harvester, out var p2, out var r2, out var fov2);
                    camera.transform.SetPositionAndRotation(p2, r2); camera.fieldOfView = fov2; camera.nearClipPlane = .3f;
                    files.Add(Shot(camera, world, width, height, Path.Combine(dir, $"{name}_curso_dron.png")));
                    camera.fieldOfView = 50;
                }
            }
            // 6) noche: misma panorámica media, con faros y postes
            var dayNight = world.Extras?.DayNight;
            if (dayNight)
            {
                dayNight.SetNight(true, instant: true);
                foreach (var nl in UnityEngine.Object.FindObjectsByType<NightLight>(FindObjectsSortMode.None)) nl.Apply(1);
                Pose(station + new Vector3(cell * 6, cell * 2.5f, -cell * 5), station + new Vector3(0, 0, -cell * 3));
                WarmUp(camera, width, height, 2);
                files.Add(Shot(camera, world, width, height, Path.Combine(dir, $"{name}_curso_noche.png")));
                if (harvester)
                {
                    var h = harvester.transform;
                    Pose(h.position - h.forward * cell * 3 + Vector3.up * cell * 1.4f + h.right * cell, h.position + h.forward * cell * 2);
                    files.Add(Shot(camera, world, width, height, Path.Combine(dir, $"{name}_curso_noche_cosechadora.png")));
                }
                dayNight.SetNight(false, instant: true);
            }
            world.Clear();
            EditorSceneManager.OpenScene(scene.path);
            foreach (var file in files) Debug.Log("Captura: " + file);
            return files;
        }

        /// <summary>Captura con el HUD: carga el trace por el controlador real y dibuja el canvas sobre la cámara.</summary>
        public static List<string> CaptureHud(string dir, string tracePath, int tick, int width, int height)
        {
            Directory.CreateDirectory(dir);
            var scene = EditorSceneManager.OpenScene(HarvestSceneBuilder.ScenePath);
            HarvestScenePreview.Clear();
            var controller = UnityEngine.Object.FindFirstObjectByType<PlaybackController>();
            var world = controller.worldView;
            var hud = controller.hud;
            var camera = world.mapCamera;
            camera.rect = new Rect(0, 0, 1, 1);
            var target = RenderTexture.GetTemporary(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            camera.targetTexture = target;
            camera.aspect = width / (float)height;
            hud.Bind(controller);
            if (!string.IsNullOrEmpty(catalogPath) && File.Exists(catalogPath))
                hud.SetScenarios(ScenarioCatalog.Parse(Newtonsoft.Json.Linq.JToken.Parse(File.ReadAllText(catalogPath))));
            controller.LoadTraceJson(File.ReadAllText(tracePath), Path.GetFileNameWithoutExtension(tracePath));
            controller.SeekTo(tick);
            hud.SetServerState(ServerState.Online);
            var canvas = hud.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = camera;
            canvas.planeDistance = 1;
            Canvas.ForceUpdateCanvases();
            world.Rig.overlayInsets = hud.CameraInsets();
            world.Rig.ResetView(CameraMode.Orbit);
            controller.SeekTo(tick);
            canvas.planeDistance = camera.nearClipPlane * 1.5f;
            Canvas.ForceUpdateCanvases();
            camera.targetTexture = null;
            RenderTexture.ReleaseTemporary(target);
            var files = new List<string>();
            string name = Path.GetFileNameWithoutExtension(tracePath);
            WarmUp(camera, width, height);
            files.Add(Shot(camera, world, width, height, Path.Combine(dir, $"{name}_t{tick}_hud.png")));
            if (hud.fieldPanel)
            {
                // F8: el panel «Campo nuevo» abierto, con el resultado real de 200 ha con plazo de 2 días (harvest_sim
                // docs/decisiones.md, 2026-12-01) como ejemplo de lo que muestra al terminar una recomendación.
                var panel = hud.fieldPanel;
                panel.SetOpen(true);
                panel.SetLimits(new FieldLimits());
                panel.lengthInput.SetTextWithoutNotify("1414"); panel.widthInput.SetTextWithoutNotify("1414");
                panel.deadlineInput.SetTextWithoutNotify("2");
                panel.SetFleet(4, 3);
                panel.RefreshSummary();
                panel.ShowStatus(FieldRequests.StatusText(new RecommendationStatus
                {
                    Id = "r1", State = "terminada", Recommended = (4, 3), Profit = 3659196, Hours = 12.4, Tie = true,
                    Discarded = "2+3 (21.3 h), 2+2 (23 h)"
                }));
                panel.SetBusy(false, true, true);
                Canvas.ForceUpdateCanvases();
                files.Add(Shot(camera, world, width, height, Path.Combine(dir, $"{name}_t{tick}_hud_campo.png")));
                panel.SetOpen(false);
                Canvas.ForceUpdateCanvases();
            }
            var harvester = world.Agents.Values.FirstOrDefault(a => a.AgentType == "cosechadora");
            if (harvester)
            {
                world.FollowAgent(harvester.AgentId);
                world.Rig.Snap();
                controller.SeekTo(tick);
                canvas.planeDistance = camera.nearClipPlane * 1.5f;
                Canvas.ForceUpdateCanvases();
                files.Add(Shot(camera, world, width, height, Path.Combine(dir, $"{name}_t{tick}_hud_seguir.png")));
            }
            controller.LoadTrace(null);
            EditorSceneManager.OpenScene(scene.path);
            foreach (var file in files) Debug.Log("Captura: " + file);
            return files;
        }

        /// <summary>
        /// En modo batch el primer render de la escena sale con el terreno, el pasto y el maíz en negro (la
        /// panorámica, que era la primera toma); las tomas siguientes salen bien. Se hacen unos renders que se
        /// descartan para que URP termine de preparar materiales y texturas antes de la primera captura.
        /// </summary>
        static void WarmUp(Camera camera, int width, int height, int frames = 3)
        {
            var target = RenderTexture.GetTemporary(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var previous = camera.targetTexture;
            camera.targetTexture = target;
            for (int i = 0; i < frames; i++) camera.Render();
            camera.targetTexture = previous;
            RenderTexture.ReleaseTemporary(target);
        }

        static string Shot(Camera camera, WorldView world, int width, int height, string path)
        {
            foreach (var agent in world.Agents.Values) agent.FaceCamera();
            var target = RenderTexture.GetTemporary(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var previous = camera.targetTexture;
            camera.targetTexture = target;
            camera.Render();
            var active = RenderTexture.active;
            RenderTexture.active = target;
            var image = new Texture2D(width, height, TextureFormat.RGB24, false);
            image.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            image.Apply();
            RenderTexture.active = active;
            camera.targetTexture = previous;
            RenderTexture.ReleaseTemporary(target);
            File.WriteAllBytes(path, image.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(image);
            return path;
        }
    }
}
