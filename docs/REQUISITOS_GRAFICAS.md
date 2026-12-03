# Requisitos del curso de Gráficas Computacionales: dónde está cada uno

Proyecto: **Harvest Sim 3D** (Unity 6000.3.7f1, URP 17.3). Escena única: `Assets/Scenes/HarvestPlayback.unity`.
Cómo verlos: abre el ejecutable (`Builds/Windows/HarvestSim.exe`) o la escena en Play y pulsa **H**, que muestra los controles.

| # | Requisito | Estado | Dónde está | Cómo verlo |
|---|---|---|---|---|
| 1 | Figuras primitivas | ✅ | `Assets/Scripts/View/Environment/PrimitiveProps.cs`; `AgentView.cs` (anillo del vehículo con `CreatePrimitive(Quad)`) | Postes de luz al norte del campo; pacas, tambos, tarimas, letrero y bebedero en la estación |
| 2 | ProBuilder y Prefabs | ✅ | `Assets/Editor/StationPrefabBuilder.cs` → `Assets/Prefabs/Station/*.prefab`; `Assets/Prefabs/Harvest/Harvester.prefab`, `Cart.prefab` | Estación de trabajo junto a los silos: nave, oficina, báscula, tolva, banda y cobertizo |
| 3 | Heightmaps | ✅ | `Assets/Scripts/View/Environment/BackgroundHills.cs` + `Assets/Art/Terrain/RollingHills.r16.bytes` (de *Rolling Hills Height Map 1k*, con `Tools/heightmap_a_raw.py`); relieve real del campo con el DEM del trace en `GroundBuilder.cs` | Cerros alrededor del campo; el cultivo queda plano |
| 4 | Mallas importadas | ✅ | `Assets/Art/Harvest/Cosechadora.fbx`, `TractorRemolque.fbx` | Las cosechadoras y los carros |
| 5 | Cámaras y cambio de cámaras | ✅ | `Assets/Scripts/View/Camera/CameraDirector.cs` (7 tomas con transición suave) y `Minimap.cs` (segunda cámara a una RenderTexture) | Teclas 1–7, C, Tab; M muestra u oculta el minimapa |
| 6 | Movimiento de la cámara | ✅ | `CameraDirector.cs` (libre WASD/QE/Shift/ratón, persecución con resorte, dron, tour) y `CameraRig.cs` (órbita y cenital) | 1 Libre, 4 Seguir, 5 Dron, 7 Tour |
| 7 | Movimiento fluido con curvas paramétricas | ✅ | `VehicleMotion.cs` (Hermite cúbica y Catmull-Rom sobre las curvas de Dubins), `RoadRoutes.cs` (Chaikin con muestreo por longitud de arco), `CoordinationArcs.cs` (Bézier cuadrática), `CameraDirector.cs` (curva del dron, Catmull-Rom del sobrevuelo, transición de Hermite), `UnloadAuger.cs` (despliegue con Hermite y chorro de grano con Bézier cúbica) | Vehículos en las vueltas y caminos, el dron y el sinfín |
| 8 | Materiales y texturas | ✅ | `Assets/Editor/HarvestArtBuilder.cs` → `Assets/Art/Materials/*.mat`; texturas PBR de Poly Haven en `Assets/Art/Environment/Textures`; texturas procedurales (`ProcTextures.cs`); materiales de la estación (`Assets/Art/Materials/Station/`) | Suelo, maíz, silos, estación, terreno |
| 9 | Iluminación | ✅ | Sol direccional con sombras y cielo HDRI (`HarvestSceneBuilder.cs`); **modo noche** `Assets/Scripts/View/Lighting/DayNightController.cs` + `NightLight.cs` + `VehicleLights.cs` (faros spot, luces de trabajo, calaveras), postes y ventanas emisivas | Tecla **N** |
| 10 | Objeto escaneado en 3D | ✅ | Roca escaneada con Gaussian splatting: `Assets/Art/Scanned/Roca.splat.bytes` (de `3D Gaussian splatter of a rock.ply`, 520 470 splats → 180 000, con `Tools/splat_a_unity.py`), `Assets/Scripts/View/Scanned/SplatAsset.cs`, `SplatRenderer.cs` | La roca grande junto a la bodega y copias en las orillas |
| 11 | Shaders para efectos especiales | ✅ | `Assets/Shaders/`: `GaussianSplat.shader` (splats como billboards gaussianos), `GrainStream.shader` (chorro de grano con ruido animado), `WindSway.shader` (el maíz se mece con el viento), `HoloRing.shader` (anillo tipo holograma de cada vehículo), `NightSky.shader` (cielo nocturno procedural con estrellas y luna) | Maíz en movimiento, anillos, descarga, noche, roca |
| 12 | Comunicación con un nodo de Python por API | ✅ | `Assets/Scripts/Playback/TraceClient.cs` y `FieldRequests.cs` (FastAPI de `harvest_sim`: `/api/salud`, `/api/escenarios`, `/api/escenarios/{n}/trace`, `/api/simulaciones`, `/api/campos/limites`, `/api/recomendaciones`) | Selector de escenario + botón Simular con el servidor encendido (`bash scripts/servidor.sh` en harvest_sim) |
| 13 | Uso de JSON | ✅ | `Assets/Scripts/Data/TraceLoader.cs` (Newtonsoft, valida los contratos 2.1–2.5), `TraceData.cs`; traces en `Assets/Data/Traces/` | Cualquier escenario cargado |
| 14 | Proyecto en ejecutable | ✅ | `Assets/Editor/HarvestBuild.cs` (`Harvest Sim > Construir ejecutable (Windows)` o `-executeMethod HarvestBuild.BuildWindows`) → `Builds/Windows/HarvestSim.exe` | Ejecutar el .exe |

## Detalle por requisito

### 1. Figuras primitivas
`PrimitiveProps` arma props solo con `GameObject.CreatePrimitive` (Cube, Cylinder, Sphere, Capsule, Quad), sin colliders: postes de luz con su foco, pacas y pilas de pacas, letreros con texto 3D, bebedero, bomba de combustible, tarima y tambos. Los usan `WorldExtras.cs` (postes alrededor del campo) y `StationDressing.cs` (estación). El anillo de cada vehículo es un `Quad` primitivo con el shader `HoloRing`.

### 2. ProBuilder y Prefabs
`StationPrefabBuilder` usa la API de ProBuilder 6.0.8 para generar la nave con techo a dos aguas, la oficina con puerta y escalones, la báscula con rampas, la tolva de recepción, la banda transportadora y el cobertizo. Los guarda como prefabs editables en `Assets/Prefabs/Station/`, junto con el `StationKit.asset` que los referencia. `StationDressing` los instancia alrededor de la bodega. Los vehículos también son prefabs: `Harvester.prefab` y `Cart.prefab`.

### 3. Heightmaps
El heightmap *Rolling Hills* (PNG de 16 bits, 1025²) se convierte a RAW de 16 bits sin perder precisión y alimenta un **Unity Terrain** (`TerrainData.SetHeights`). Una máscara con `smoothstep` deja en cero el rectángulo del campo y su margen, así que el cultivo queda plano y los cerros suben solo alrededor, con más altura lejos. Las capas del terreno (pasto seco, pasto y tierra) se reparten en un splatmap según la pendiente y la altura.

### 5 y 6. Cámaras
| Tecla | Toma | Qué hace |
|---|---|---|
| 1 | Libre | Vuelo: WASD, Q/E baja y sube, Shift rápido, clic derecho mira, la rueda cambia la velocidad |
| 2 | Orbital | Órbita amortiguada (clic derecho gira, clic central o WASD desplazan, la rueda acerca al cursor) |
| 3 | Cenital | Ortográfica desde arriba |
| 4 | Seguir | Persecución con resorte detrás del vehículo; clic izquierdo sobre un vehículo o su tarjeta también lo sigue |
| 5 | Dron | Vuela alrededor del vehículo sobre una curva paramétrica |
| 6 | Primera persona | Desde la cabina de la cosechadora o del tractor (clic derecho mira) |
| 7 | Tour | Secuencia cinematográfica automática de 6 tomas |
| C / Tab / F / M | — | Siguiente toma / siguiente vehículo / encuadrar el campo / minimapa |

Entre tomas hay una transición de 0.9 s con la curva de Hermite h(t) = 3t² − 2t³ (posición, rotación con Slerp y campo de visión). El minimapa es una **segunda cámara** ortográfica que dibuja a una `RenderTexture`.

### 7. Curvas paramétricas
- **Hermite cúbica** (`VehicleMotion`): giros de 90° con la derivada para la orientación.
- **Catmull-Rom**: sobre los puntos de las curvas de Dubins de las vueltas de cabecera (trace 2.4) y en el sobrevuelo del tour.
- **Bézier**: cuadrática en los arcos de coordinación entre vehículos (`CoordinationArcs`) y cúbica en el chorro de grano (`GrainStreamMesh`).
- **Chaikin y longitud de arco**: los caminos suaves (`RoadRoutes`).
- **Dron**: θ(t) = ωt, r(t) = R(1 + 0.22 sin 0.37t), y(t) = H(1 + 0.25 sin(0.23t + 1)).

### 9. Iluminación y modo noche
De día hay un sol direccional alineado con el sol del HDRI, sombras suaves en 4 cascadas, ambiente del cielo, niebla y posproceso (bloom, tonemapping y viñeta). La niebla es lineal y la ajusta la cámara (`CameraRig.adaptiveFog`): empieza más allá de la orilla del campo y termina cerca del borde del terreno de fondo, así que nunca tapa el campo aunque la cámara se aleje. Con **N**, `DayNightController` hace una transición de 2.5 s:
- el sol pasa a una luna fría;
- el ambiente y la niebla se oscurecen;
- el cielo cambia al shader `NightSky`;
- se encienden las luces marcadas con `NightLight`: faros y luces de trabajo de los vehículos, postes, ventanas de la nave y la oficina.

### 10. Objeto escaneado
La roca se escaneó con **Gaussian splatting**: un `.ply` con 520 470 gaussianas, con posición, escala, rotación, opacidad y armónicos esféricos. `Tools/splat_a_unity.py`:
- limpia los *floaters* y conserva las 180 000 gaussianas más importantes;
- convierte a coordenadas de Unity y apoya la roca en el suelo a 1.6 m de alto;
- calcula el color del armónico de orden 0 (0.5 + 0.282·f_dc).

`SplatRenderer` arma una malla de quads (4 vértices por splat) y el shader `GaussianSplat` los orienta hacia la cámara y aplica la gaussiana exp(−2r²) con alpha-to-coverage, sin ordenar.

### 11. Shaders
Los cinco están escritos a mano en HLSL para URP y son compatibles con el SRP Batcher. Cada uno explica su técnica en la cabecera del archivo.

### 12 y 13. API de Python y JSON
Python (FastAPI en `harvest_sim`) es la única fuente de verdad: corre la simulación y entrega un trace JSON. Unity lo pide por HTTP, lo valida y lo reproduce. Sin servidor, carga traces locales.

### 14. Ejecutable
Desde el Editor: `Harvest Sim > Construir ejecutable (Windows)`. En batch:

```bash
"C:/Program Files/Unity/Hub/Editor/6000.3.7f1/Editor/Unity.exe" -batchmode -quit -projectPath . -executeMethod HarvestBuild.BuildWindows -logFile build.log
```
