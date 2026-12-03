using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace HarvestSim.Visualization
{
    /// <summary>Las cámaras de la vista. El número es la tecla que la activa.</summary>
    public enum ShotMode { Libre = 1, Orbital = 2, Cenital = 3, Seguir = 4, Dron = 5, PrimeraPersona = 6, Tour = 7 }

    /// <summary>
    /// Director de cámaras (requisitos «uso de cámaras / cambio de cámaras» y «movimiento de la cámara»).
    ///
    /// Una sola cámara principal recorre siete tomas y pasa de una a otra con una <b>transición suave</b>: durante
    /// <see cref="blendSeconds"/> la pose sale de la toma anterior y llega a la nueva con la curva de Hermite
    /// h(t) = 3t² − 2t³ (posición con Lerp, rotación con Slerp y campo de visión). Las tomas:
    /// <list type="bullet">
    /// <item>1 Libre: vuelo con WASD, Q/E baja y sube, Shift rápido, clic derecho mira, rueda cambia la velocidad.</item>
    /// <item>2 Orbital y 3 Cenital: las de <see cref="CameraRig"/> (órbita amortiguada y vista ortográfica).</item>
    /// <item>4 Seguir: cámara de persecución con resorte amortiguado detrás del vehículo (clic derecho la gira).</item>
    /// <item>5 Dron: vuela alrededor del vehículo sobre una curva paramétrica (radio y altura oscilan con senos).</item>
    /// <item>6 Primera persona: desde la cabina del vehículo (clic derecho mira alrededor).</item>
    /// <item>7 Tour: secuencia cinematográfica automática (sobrevuelo Catmull-Rom del campo, persecución, dron,
    /// cabina y la bodega), cada toma de <see cref="tourShotSeconds"/> s.</item>
    /// </list>
    /// Además hay una segunda cámara real, el <see cref="Minimap"/> (ortográfica, a una RenderTexture), con M.
    /// Nada de esto toca el estado de la simulación.
    /// </summary>
    [DefaultExecutionOrder(200)]
    [RequireComponent(typeof(Camera))]
    public sealed class CameraDirector : MonoBehaviour
    {
        public float blendSeconds = .9f;
        public float freeSpeed = 40f, lookSpeed = .18f;
        public float followDistance = 2.6f, followHeight = 1.1f;   // en celdas
        public float droneRadius = 3.2f, droneHeight = 2.2f;         // en celdas
        public float tourShotSeconds = 9f;

        public ShotMode Mode { get; private set; } = ShotMode.Orbital;
        public AgentView Target { get; private set; }
        public CameraRig Rig { get; private set; }
        public Camera Camera { get; private set; }
        public Minimap Minimap { get; private set; }
        /// <summary>La toma del tour que se está viendo (solo en <see cref="ShotMode.Tour"/>).</summary>
        public string TourShotName { get; private set; } = "";
        public event Action<ShotMode, AgentView> Changed;

        WorldView world;
        ShotBanner banner;
        // transición
        Vector3 fromPosition; Quaternion fromRotation; float fromFov; float blend = 1; bool blending;
        // tomas propias
        Vector3 freePosition; float freeYaw, freePitch = 25;
        float followYawOffset, lookYaw, lookPitch;
        Vector3 chasePosition; bool chaseReady;
        float droneTime;
        float tourClock; int tourIndex = -1; ShotMode tourShot; AgentView tourTarget;
        float baseFov = 50;
        AgentView hiddenLabel;

        static float Hermite(float t) { t = Mathf.Clamp01(t); return t * t * (3 - 2 * t); }

        public void Initialize(WorldView view, CameraRig rig)
        {
            world = view; Rig = rig; Camera = GetComponent<Camera>();
            baseFov = Camera.fieldOfView;
            if (!Minimap)
            {
                var go = new GameObject("Camara_Minimapa");
                go.transform.SetParent(transform.parent, false);
                Minimap = go.AddComponent<Minimap>();
            }
            Minimap.Initialize(view);
            if (!banner && Application.isPlaying) banner = ShotBanner.Create(transform.parent);
            Changed -= Announce; Changed += Announce;
            ApplyRigMode();
        }

        void Announce(ShotMode mode, AgentView target)
        {
            if (!banner) return;
            string who = NeedsTarget(mode) && target ? " — " + target.AgentId : "";
            string extra = mode == ShotMode.Tour ? " — " + TourShotName : who;
            banner.Show($"Cámara {(int)mode} · {Title(mode)}{extra}");
        }

        float Cell => world && world.Grid != null ? world.Grid.CellSize : 12f;
        Bounds Area => world && world.Grid != null ? world.Grid.WorldBounds : new Bounds(Vector3.zero, Vector3.one * 100);

        // ------------------------------------------------------------------ API

        public void SetMode(ShotMode mode, AgentView target = null, bool instant = false)
        {
            if (target) Target = target;
            if (NeedsTarget(mode) && !Target) Target = FirstAgent(preferHarvester: true);
            if (NeedsTarget(mode) && !Target) mode = ShotMode.Orbital;
            bool orthoSwitch = (mode == ShotMode.Cenital) != (Mode == ShotMode.Cenital);
            if (!instant && !orthoSwitch && Application.isPlaying) BeginBlend();
            if (mode == ShotMode.Libre && Mode != ShotMode.Libre) SeedFreeFromCamera();
            if (mode == ShotMode.Tour) { tourIndex = -1; tourClock = tourShotSeconds; }
            if (mode == ShotMode.Seguir) { chaseReady = false; followYawOffset = 0; }
            lookYaw = lookPitch = 0;
            Mode = mode;
            ApplyRigMode();
            Changed?.Invoke(Mode, Target);
        }

        public void Follow(AgentView view) => SetMode(ShotMode.Seguir, view);

        /// <summary>La pose de una toma para un vehículo, sin mover la cámara (capturas en batch y pruebas).</summary>
        public void PoseFor(ShotMode mode, AgentView target, out Vector3 position, out Quaternion rotation, out float fov)
        {
            fov = baseFov;
            switch (mode)
            {
                case ShotMode.PrimeraPersona: CabinShot(target, 0, false, out position, out rotation); fov = 68; break;
                case ShotMode.Dron: droneTime = 2.5f; DroneShot(target, 0, out position, out rotation); fov = baseFov * .85f; break;
                default: chaseReady = false; ChaseShot(target, 0, false, out position, out rotation); break;
            }
        }

        public void NextMode() => SetMode((ShotMode)((int)Mode % 7 + 1));

        public void NextTarget()
        {
            var list = AgentsInOrder();
            if (list.Count == 0) return;
            int i = Target ? list.IndexOf(Target) : -1;
            var next = list[(i + 1) % list.Count];
            if (!NeedsTarget(Mode)) SetMode(ShotMode.Seguir, next);
            else { BeginBlend(); Target = next; chaseReady = false; Changed?.Invoke(Mode, Target); }
        }

        public void FrameField()
        {
            if (Mode != ShotMode.Orbital && Mode != ShotMode.Cenital) SetMode(ShotMode.Orbital);
            Rig.Frame();
        }

        static bool NeedsTarget(ShotMode m) => m is ShotMode.Seguir or ShotMode.Dron or ShotMode.PrimeraPersona;

        // ------------------------------------------------------------------ ciclo

        void ApplyRigMode()
        {
            if (!Rig) return;
            bool rigDriven = Mode is ShotMode.Orbital or ShotMode.Cenital;
            Rig.enabled = rigDriven;
            if (Mode == ShotMode.Orbital && Rig.Mode != CameraMode.Orbit) Rig.SetMode(CameraMode.Orbit);
            if (Mode == ShotMode.Cenital && Rig.Mode != CameraMode.Top) Rig.SetMode(CameraMode.Top);
            if (!rigDriven) Camera.orthographic = false;
            if (Mode is ShotMode.Orbital or ShotMode.Cenital) Rig.Frame(snap: false);
        }

        void BeginBlend()
        {
            fromPosition = transform.position; fromRotation = transform.rotation; fromFov = Camera.fieldOfView;
            blend = 0; blending = true;
        }

        void Update()
        {
            if (!Application.isPlaying || !world || world.Grid == null) return;
            var keyboard = Keyboard.current;
            if (keyboard == null || UiFocus.Typing) return;
            if (keyboard.digit1Key.wasPressedThisFrame) SetMode(ShotMode.Libre);
            else if (keyboard.digit2Key.wasPressedThisFrame) SetMode(ShotMode.Orbital);
            else if (keyboard.digit3Key.wasPressedThisFrame) SetMode(ShotMode.Cenital);
            else if (keyboard.digit4Key.wasPressedThisFrame) SetMode(ShotMode.Seguir);
            else if (keyboard.digit5Key.wasPressedThisFrame) SetMode(ShotMode.Dron);
            else if (keyboard.digit6Key.wasPressedThisFrame) SetMode(ShotMode.PrimeraPersona);
            else if (keyboard.digit7Key.wasPressedThisFrame) SetMode(ShotMode.Tour);
            else if (keyboard.cKey.wasPressedThisFrame) NextMode();
            else if (keyboard.tabKey.wasPressedThisFrame) NextTarget();
            else if (keyboard.mKey.wasPressedThisFrame && Minimap) Minimap.Toggle();
            if (keyboard.fKey.wasPressedThisFrame && Mode is not (ShotMode.Orbital or ShotMode.Cenital)) FrameField();
        }

        void LateUpdate()
        {
            if (!Application.isPlaying || !world || world.Grid == null) return;
            float dt = Time.unscaledDeltaTime;
            if (NeedsTarget(Mode) && !Target) SetMode(ShotMode.Orbital, instant: true);

            Vector3 position; Quaternion rotation; float fov = baseFov;
            switch (Mode)
            {
                case ShotMode.Libre: FreeShot(dt, out position, out rotation); break;
                case ShotMode.Seguir: ChaseShot(Target, dt, true, out position, out rotation); break;
                case ShotMode.Dron: DroneShot(Target, dt, out position, out rotation); fov = baseFov * .85f; break;
                case ShotMode.PrimeraPersona: CabinShot(Target, dt, true, out position, out rotation); fov = 68; break;
                case ShotMode.Tour: TourShot(dt, out position, out rotation, ref fov); break;
                default: position = transform.position; rotation = transform.rotation; fov = Camera.fieldOfView; break;
            }
            UpdateLabelVisibility();

            if (blending)
            {
                blend += dt / Mathf.Max(.05f, blendSeconds);
                float h = Hermite(blend);
                position = Vector3.Lerp(fromPosition, position, h);
                rotation = Quaternion.Slerp(fromRotation, rotation, h);
                if (!Camera.orthographic) fov = Mathf.Lerp(fromFov, fov, h);
                if (blend >= 1) blending = false;
            }
            transform.SetPositionAndRotation(position, rotation);
            if (!Camera.orthographic) Camera.fieldOfView = fov;
            if (Mode is not (ShotMode.Orbital or ShotMode.Cenital))
            {
                Camera.nearClipPlane = Mode == ShotMode.PrimeraPersona ? .1f : .3f;
                Camera.farClipPlane = 4000;
            }
        }

        void UpdateLabelVisibility()
        {
            var hide = Mode == ShotMode.PrimeraPersona || (Mode == ShotMode.Tour && tourShot == ShotMode.PrimeraPersona)
                ? (Mode == ShotMode.Tour ? tourTarget : Target) : null;
            if (hiddenLabel == hide) return;
            if (hiddenLabel && hiddenLabel.Label) hiddenLabel.Label.enabled = true;
            hiddenLabel = hide;
            if (hiddenLabel && hiddenLabel.Label) hiddenLabel.Label.enabled = false;
        }

        // ------------------------------------------------------------------ tomas

        void SeedFreeFromCamera()
        {
            freePosition = transform.position;
            var e = transform.rotation.eulerAngles;
            freeYaw = e.y; freePitch = e.x > 180 ? e.x - 360 : e.x;
        }

        void FreeShot(float dt, out Vector3 position, out Quaternion rotation)
        {
            var mouse = Mouse.current; var keyboard = Keyboard.current;
            bool overView = mouse != null && !UiFocus.PointerOverUi;
            if (mouse != null && overView)
            {
                if (mouse.rightButton.isPressed)
                {
                    var d = mouse.delta.ReadValue();
                    freeYaw += d.x * lookSpeed; freePitch = Mathf.Clamp(freePitch - d.y * lookSpeed, -85, 85);
                }
                float scroll = mouse.scroll.ReadValue().y;
                if (scroll != 0) freeSpeed = Mathf.Clamp(freeSpeed * (scroll > 0 ? 1.15f : 1 / 1.15f), 4, 600);
            }
            rotation = Quaternion.Euler(freePitch, freeYaw, 0);
            if (keyboard != null)
            {
                var move = Vector3.zero;
                if (keyboard.wKey.isPressed || keyboard.upArrowKey.isPressed) move += Vector3.forward;
                if (keyboard.sKey.isPressed || keyboard.downArrowKey.isPressed) move += Vector3.back;
                if (keyboard.dKey.isPressed || keyboard.rightArrowKey.isPressed) move += Vector3.right;
                if (keyboard.aKey.isPressed || keyboard.leftArrowKey.isPressed) move += Vector3.left;
                var vertical = (keyboard.eKey.isPressed ? 1 : 0) - (keyboard.qKey.isPressed ? 1 : 0);
                float speed = freeSpeed * (keyboard.shiftKey.isPressed ? 3.5f : 1);
                freePosition += (rotation * move + Vector3.up * vertical) * speed * dt;
            }
            var area = Area; area.Expand(new Vector3(area.size.x * 3, 0, area.size.z * 3));
            var clamped = area.ClosestPoint(new Vector3(freePosition.x, area.center.y, freePosition.z));
            float floor = world.Grid.GroundHeight(clamped) + 1.6f;
            freePosition = new Vector3(clamped.x, Mathf.Clamp(freePosition.y, floor, 1500), clamped.z);
            position = freePosition;
        }

        void MouseOrbit(ref float yaw, ref float pitch, float minPitch, float maxPitch, bool recenter, float dt)
        {
            var mouse = Mouse.current;
            if (mouse != null && mouse.rightButton.isPressed && !UiFocus.PointerOverUi)
            {
                var d = mouse.delta.ReadValue();
                yaw += d.x * lookSpeed; pitch = Mathf.Clamp(pitch - d.y * lookSpeed, minPitch, maxPitch);
            }
            else if (recenter)
            {
                float k = 1 - Mathf.Exp(-1.5f * dt);
                yaw = Mathf.LerpAngle(yaw, 0, k); pitch = Mathf.Lerp(pitch, 0, k);
            }
        }

        void ChaseShot(AgentView target, float dt, bool interactive, out Vector3 position, out Quaternion rotation)
        {
            var t = target.transform;
            if (interactive) MouseOrbit(ref followYawOffset, ref lookPitch, -20, 50, false, dt);
            var heading = Quaternion.Euler(0, t.eulerAngles.y + followYawOffset, 0);
            var desired = t.position - heading * Vector3.forward * followDistance * Cell
                          + Vector3.up * (followHeight * Cell + lookPitch * .05f * Cell);
            desired.y = Mathf.Max(desired.y, world.Grid.GroundHeight(desired) + 2f);
            // resorte crítico amortiguado: la cámara alcanza al vehículo sin saltos cuando gira
            float k = 1 - Mathf.Exp(-4f * dt);
            chasePosition = chaseReady ? Vector3.Lerp(chasePosition, desired, k) : desired;
            chaseReady = true;
            position = chasePosition;
            var look = t.position + heading * Vector3.forward * Cell * .6f + Vector3.up * Cell * .25f;
            rotation = Quaternion.LookRotation(look - position, Vector3.up);
        }

        /// <summary>
        /// Curva paramétrica del dron alrededor del objetivo: θ(t) = ωt, r(t) = R(1 + 0.22 sin(0.37t)),
        /// y(t) = H(1 + 0.25 sin(0.23t + 1)). La cámara mira siempre al vehículo, un poco por delante de él.
        /// </summary>
        public static Vector3 DronePath(Vector3 center, float time, float radius, float height)
        {
            float theta = time * .22f;
            float r = radius * (1 + .22f * Mathf.Sin(time * .37f));
            float y = height * (1 + .25f * Mathf.Sin(time * .23f + 1));
            return center + new Vector3(Mathf.Cos(theta) * r, y, Mathf.Sin(theta) * r);
        }

        void DroneShot(AgentView target, float dt, out Vector3 position, out Quaternion rotation)
        {
            droneTime += dt;
            var t = target.transform;
            position = DronePath(t.position, droneTime, droneRadius * Cell, droneHeight * Cell);
            position.y = Mathf.Max(position.y, world.Grid.GroundHeight(position) + 3f);
            var look = t.position + t.forward * Cell * .4f + Vector3.up * Cell * .15f;
            rotation = Quaternion.LookRotation(look - position, Vector3.up);
        }

        void CabinShot(AgentView target, float dt, bool interactive, out Vector3 position, out Quaternion rotation)
        {
            var t = target.transform;
            var size = target.Body ? BodySize(target) : new Vector3(Cell * .5f, Cell * .35f, Cell * .8f);
            bool harvester = target.AgentType == "cosechadora";
            // cabina: cosechadora alta y al frente; tractor del carro en la parte delantera
            var local = harvester ? new Vector3(-size.x * .08f, size.y * 1.0f, size.z * .26f) : new Vector3(0, size.y * .82f, size.z * .33f);
            position = t.TransformPoint(local);
            if (interactive) MouseOrbit(ref lookYaw, ref lookPitch, -35, 35, true, dt);
            rotation = t.rotation * Quaternion.Euler(8 + lookPitch, lookYaw, 0);
        }

        static Vector3 BodySize(AgentView target)
        {
            var renderers = target.Body.GetComponentsInChildren<Renderer>();
            if (renderers.Length == 0) return Vector3.one;
            var b = renderers[0].bounds;
            foreach (var r in renderers) b.Encapsulate(r.bounds);
            // tamaño en el marco del vehículo (aprox.: el vehículo gira solo en Y)
            var yaw = Quaternion.Inverse(Quaternion.Euler(0, target.transform.eulerAngles.y, 0));
            var s = yaw * b.size;
            return new Vector3(Mathf.Abs(s.x), Mathf.Abs(s.y), Mathf.Abs(s.z));
        }

        /// <summary>Catmull-Rom uniforme entre p1 y p2 (p0 y p3 son los vecinos).</summary>
        public static Vector3 CatmullRom(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
        {
            float t2 = t * t, t3 = t2 * t;
            return .5f * (2 * p1 + (-p0 + p2) * t + (2 * p0 - 5 * p1 + 4 * p2 - p3) * t2 + (-p0 + 3 * p1 - 3 * p2 + p3) * t3);
        }

        void TourShot(float dt, out Vector3 position, out Quaternion rotation, ref float fov)
        {
            tourClock += dt;
            if (tourClock >= tourShotSeconds || tourIndex < 0)
            {
                tourClock = 0; tourIndex++;
                var harvesters = AgentsInOrder().FindAll(a => a.AgentType == "cosechadora");
                var carts = AgentsInOrder().FindAll(a => a.AgentType != "cosechadora");
                switch (tourIndex % 6)
                {
                    case 0: tourShot = ShotMode.Cenital; TourShotName = "Sobrevuelo del campo"; tourTarget = null; break;
                    case 1: tourShot = ShotMode.Seguir; TourShotName = "Persecución"; tourTarget = Pick(harvesters, tourIndex); break;
                    case 2: tourShot = ShotMode.Dron; TourShotName = "Dron sobre el carro"; tourTarget = Pick(carts, tourIndex); break;
                    case 3: tourShot = ShotMode.PrimeraPersona; TourShotName = "Desde la cabina"; tourTarget = Pick(harvesters, tourIndex + 1); break;
                    case 4: tourShot = ShotMode.Libre; TourShotName = "La bodega"; tourTarget = null; break;
                    default: tourShot = ShotMode.Dron; TourShotName = "Dron sobre la cosechadora"; tourTarget = Pick(harvesters, tourIndex + 2); break;
                }
                if (tourIndex > 0) BeginBlend();
                chaseReady = false;
                Changed?.Invoke(Mode, tourTarget);
            }
            float u = tourClock / tourShotSeconds;
            if ((tourShot is ShotMode.Seguir or ShotMode.Dron or ShotMode.PrimeraPersona) && !tourTarget)
                tourShot = ShotMode.Cenital;
            switch (tourShot)
            {
                case ShotMode.Seguir: ChaseShot(tourTarget, dt, false, out position, out rotation); fov = baseFov * .9f; break;
                case ShotMode.Dron: DroneShot(tourTarget, dt, out position, out rotation); break;
                case ShotMode.PrimeraPersona: CabinShot(tourTarget, dt, false, out position, out rotation); fov = 68; break;
                case ShotMode.Libre: StationFlyby(u, out position, out rotation); break;
                default: FieldFlyover(u, out position, out rotation); break;
            }
        }

        static AgentView Pick(List<AgentView> list, int i) => list.Count == 0 ? null : list[Mathf.Abs(i) % list.Count];

        /// <summary>Sobrevuelo del campo: una curva Catmull-Rom cerrada por cuatro puntos altos en las esquinas.</summary>
        void FieldFlyover(float u, out Vector3 position, out Quaternion rotation)
        {
            var a = Area; float h = Mathf.Max(a.size.x, a.size.z) * .45f;
            var pts = new[]
            {
                new Vector3(a.min.x - a.size.x * .15f, h, a.min.z - a.size.z * .1f),
                new Vector3(a.center.x, h * 1.15f, a.min.z - a.size.z * .35f),
                new Vector3(a.max.x + a.size.x * .15f, h * .9f, a.min.z - a.size.z * .05f),
                new Vector3(a.max.x + a.size.x * .25f, h, a.center.z),
            };
            float s = Hermite(u) * 2; int i = Mathf.Min(1, (int)s);
            position = CatmullRom(pts[Mathf.Max(0, i - 1)], pts[i], pts[i + 1], pts[Mathf.Min(3, i + 2)], s - i);
            rotation = Quaternion.LookRotation(a.center - position, Vector3.up);
        }

        void StationFlyby(float u, out Vector3 position, out Quaternion rotation)
        {
            var station = world.StationPosition;
            float angle = Mathf.Lerp(-70, 70, Hermite(u)) * Mathf.Deg2Rad;
            float r = Cell * 5.5f;
            position = station + world.Grid.StationOffset(new Vector3(Mathf.Sin(angle) * r, Cell * 1.6f, Mathf.Cos(angle) * r + Cell * 3));
            rotation = Quaternion.LookRotation(station + Vector3.up * Cell * .8f - position, Vector3.up);
        }

        // ------------------------------------------------------------------ agentes

        List<AgentView> AgentsInOrder()
        {
            var list = new List<AgentView>();
            if (world != null) foreach (var v in world.Agents.Values) if (v) list.Add(v);
            list.Sort((x, y) => string.CompareOrdinal(x.AgentId, y.AgentId));
            return list;
        }

        AgentView FirstAgent(bool preferHarvester)
        {
            var list = AgentsInOrder();
            if (preferHarvester) { var h = list.Find(a => a.AgentType == "cosechadora"); if (h) return h; }
            return list.Count > 0 ? list[0] : null;
        }

        /// <summary>Nombre corto para el HUD.</summary>
        public static string Title(ShotMode mode) => mode switch
        {
            ShotMode.Libre => "Libre", ShotMode.Orbital => "Orbital", ShotMode.Cenital => "Cenital",
            ShotMode.Seguir => "Seguir", ShotMode.Dron => "Dron", ShotMode.PrimeraPersona => "Cabina",
            _ => "Tour",
        };
    }
}
