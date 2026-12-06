# harvest-simu-visualization

**Video de demostración**: [Google Drive](https://drive.google.com/file/d/1b9DESyGacNRPg5kOnvr6hCEzpmZS_5Un/view)

Cliente en Unity de los `trace.json` que genera [harvest_sim](https://github.com/JoelMEsc/harvest_sim): reproduce la corrida en 3D. **No decide nada**: no calcula rutas, ganadores de subasta ni física de cosecha; solo dibuja lo que dice el trace. La simulación de Python es la única fuente de verdad.

> **Estado (3 de diciembre de 2026): presentación final.** Todo está en `main`, con la etiqueta `v1.0.1-final` (también en harvest_sim).
> - **Lee los traces 2.1 a 2.5:**
>   - escenarios A–F;
>   - el campo real de El Pueblito (G) con relieve, caminos y formas del KML;
>   - G con hileras, vueltas Dubins y descarga en marcha;
>   - las decisiones del despacho aprendido M1;
>   - G realista (2.5): máquinas reales, reloj en h:mm:ss, cargas en toneladas y movimiento continuo aunque cada máquina tarde k ticks por celda.
> - **Panel «Campo nuevo»** (recomendación de flota de harvest_sim): simula un campo rectangular, pide cuántas cosechadoras y carros rentar (con plazo), muestra el avance y abre el dashboard de costos en el navegador.
> - **Plazo para cosechar en los mapas reales** (El Pueblito y medio círculo): antes de simular se escribe el plazo antes de que el grano se eche a perder («2 semanas», con 8 h de trabajo al día); el servidor elige la flota de mayor ganancia que termina a tiempo, la verifica simulando y se reproduce esa flota.
> - **Panel lateral en pestañas:** Escenario (descripción y plazo para cosechar), Agentes (tarjetas), Campo (avance y resultados del archivo), Eventos y Leyenda; una página a la vez. Si la escena no las tiene: **Harvest Sim > Panel lateral en pestañas**.
> - **Selector de escenarios claro:** títulos en palabras, el recomendado primero, una sección «ESCENARIO» que explica cada uno y estrategias con nombres simples.
> - **Requisitos del curso de Gráficas** (#20, detalle en [`docs/REQUISITOS_GRAFICAS.md`](docs/REQUISITOS_GRAFICAS.md)):
>   - 7 cámaras y minimapa;
>   - modo noche con luces;
>   - cerros con heightmap;
>   - estación de ProBuilder;
>   - roca escaneada con Gaussian splatting;
>   - shaders propios;
>   - descarga animada.
> - **Rocas escaneadas en los obstáculos:** las arboledas usan la roca escaneada, con tamaño, giro, inclinación y proporciones distintos en cada copia.
> - **Filtros de visualización (tecla V):** brillo, contraste, saturación, invertir colores, ayuda para daltonismo y tamaño de la interfaz.
> - **Campo de pivote en medio círculo** (`medio_circulo/`, trace 2.5): un segundo campo real, con la configuración final de harvest_sim (máquinas reales, hileras, velocidad por suelo y descarga en marcha).
> - **La estación de trabajo gira según el campo:** silos, nave, oficina y báscula quedan del lado de la bodega contrario al campo (`FieldGrid.StationYaw`). En El Pueblito y en A–F no cambia nada.
> - **Niebla que no tapa el campo:** la cámara la ajusta a su distancia; empieza más allá de la orilla del campo y solo esfuma el horizonte (`CameraRig`, «Adaptive Fog»).
> - **Pruebas en modo batch:** EditMode 173/173 y PlayMode 19/19 (3 de diciembre). De las de PlayMode, 2 son de punta a punta y solo prueban algo con el servidor encendido.
>
> Para una demostración completa (simulación, servidor, Unity y bot), sigue la sección «Cómo probarlo» del [README de harvest_sim](https://github.com/JoelMEsc/harvest_sim#cómo-probarlo-demostración-paso-a-paso) y su `docs/manual_usuario.md`.
>
> Unity **6000.3.7f1** (URP).

## Ver una corrida

### Con el servidor de harvest_sim (cualquier escenario, estrategia y semilla)

1. En `harvest_sim`, con su entorno activo: `bash scripts/servidor.sh`.
   - Responde en `http://127.0.0.1:8000/api/salud`.
   - Rutas: `/api/escenarios` y `/api/escenarios/{nombre}/trace?seed=&estrategia=`; para el panel «Campo nuevo», `/api/campos/limites`, `POST /api/simulaciones`, `POST /api/recomendaciones`, `/api/recomendaciones/{id}` y `/dashboard/…`; para el plazo para cosechar, `POST /api/flota_por_plazo`.
2. Abre este proyecto con Unity 6000.3.7f1 y la escena `Assets/Scenes/HarvestPlayback.unity`. Pulsa **Play**.
3. Elige el escenario y la estrategia en la barra superior y pulsa **Simular**:
   - **El escenario recomendado,** «El Pueblito · máquinas reales», viene primero y ya elegido. En el mismo grupo está «Campo de pivote (medio círculo) · máquinas reales». Después están las versiones de estudio de El Pueblito («Estudio · …») y los escenarios de prueba de las entregas («Prueba · A…F»).
   - **La sección «ESCENARIO» del panel** explica el que elegiste: qué es, cuánto tarda y si la semilla cambia el resultado. Si no lo cambia, el campo de la semilla aparece desactivado.
   - **Las estrategias** aparecen con su nombre en palabras («Aviso anticipado + desde la bodega (recomendada)»), con la sugerida ya puesta. Al pasar el cursor se ve qué hace y su nombre interno (`anticipada_plus`…). Las aprendidas (Q-learning y SARSA) solo aparecen donde hay tabla entrenada.
   - Los textos vienen del servidor (`harvest_sim/config/catalogo_escenarios.json`). Sin servidor se ven los nombres internos.
4. Si el servidor no responde, el HUD muestra el error y reproduce el trace local de **Initial Trace**.
   - La URL se cambia en **Server Url** del `PlaybackController`, en `SimulationRoot`.
   - Por defecto es `http://127.0.0.1:8000`.

### Campo nuevo y recomendación de flota

Con el servidor encendido, el botón **Campo nuevo** de la barra superior abre un panel:
- **Datos:** largo y ancho en metros (hasta 200 ha), plazo en días (vacío = sin plazo), cosechadoras y carros.
- **Simular:** simula ese campo con esa flota (máquinas reales, trace 2.5) y lo reproduce.
- **Recomendar flota:** el servidor prueba varias flotas y muestra el avance. Al terminar dice la recomendada, su ganancia y las que quedaron fuera del plazo. Un campo de 6 ha tarda segundos; 100 ha, unos 25 min.
- **Reproducir recomendada:** simula la flota recomendada.
- **Dashboard:** abre en el navegador los costos, la ganancia y la comparación de flotas.

### Plazo para cosechar (flota por plazo) en los mapas reales

Con «El Pueblito · máquinas reales» o «Campo de pivote (medio círculo) · máquinas reales» elegido, la sección «ESCENARIO» del panel lateral muestra **Plazo para cosechar**, el tiempo que hay antes de que el grano se eche a perder:
- **Qué se escribe:** `2 semanas`, `14 días` o `14` (sin unidad son días), hasta 30 días. Cada día son 8 h de trabajo, la jornada del escenario: 2 semanas son 112 h. También acepta horas de trabajo (`5 h`, `1:30`). Vacío: la flota del escenario (2+2), como siempre.
- **Simular con plazo:**
  - `POST /api/flota_por_plazo` estima cuánto tarda cada flota (hasta 4 cosechadoras y 3 carros);
  - elige la de mayor ganancia que termina a tiempo, restando la renta y el grano perdido por día de retraso;
  - la verifica simulando y, si la estimación se equivocó, prueba otra (hasta 3 corridas).
  - Luego se pide el trace de esa flota a `POST /api/simulaciones` (ya está en la caché del servidor) y se reproduce.
- **Resultado:** bajo el plazo dice la flota, en cuánto y en qué día terminó, y su ganancia. Si hasta 1+1 cabe en el plazo, lo avisa: en estos dos mapas pasa con cualquier plazo de días, porque 1+1 termina el primer día. Si ninguna alcanza, lo avisa y reproduce la más rápida que probó.
- **Cuánto tarda:** el medio círculo, 10–30 s; El Pueblito, de 40 s a 2 min por corrida.

La lógica (leer el plazo, armar las peticiones y los textos) está en `FleetDeadline.cs` y se prueba en EditMode. Si la escena no tiene el campo: **Harvest Sim > Agregar plazo para cosechar (flota)**. Detalle y calibración: harvest_sim `docs/decisiones.md` (2026-12-03).

El panel «Campo nuevo» valida las medidas antes de pedir nada. Las cuentas y la recomendación las hace harvest_sim (`docs/resultados_finanzas.md`). Si la escena no tiene el panel: **Harvest Sim > Agregar panel Campo nuevo**. Si no tiene el selector con la sección «ESCENARIO»: **Harvest Sim > Actualizar selector de escenarios**.

### Con un trace local (sin servidor)

Sal de Play, selecciona **SimulationRoot** y arrastra un trace de `Assets/Data/Traces/` al campo **Initial Trace** del `PlaybackController`. La escena trae `g_real/escenario_g_real__anticipada_plus__seed0.json`: El Pueblito con máquinas reales. Vuelve a pulsar Play.

### Controles

`H` (o `F1`) muestra todos los controles en pantalla.

| Tecla | Acción |
|---|---|
| `Espacio` | Reproduce o pausa |
| `,` / `.` | Retrocede o avanza un tick |
| `Inicio` / `Fin` | Va a los extremos |
| `1`–`7` | Cámara: libre, orbital, cenital, seguir, dron, primera persona, tour cinematográfico |
| `C` / `Tab` | Siguiente cámara / siguiente vehículo |
| `F` | Encuadra el campo |
| `WASD`, `Q`/`E`, `Shift` | Mueve, baja o sube y acelera (cámara libre); clic derecho mira y la rueda acerca |
| `M` | Minimapa |
| `N` | Modo noche |
| `V` | Filtros de visualización |

- **Velocidad:** se elige en el panel: 1, 4, 8, 16, 32, 64 o 128 ticks/s. Las dos últimas sirven para G realista, que tiene unas 5 veces más ticks.
- **Seguir un vehículo:** clic sobre él o sobre su tarjeta.
- **Movimiento:**
  - se interpola entre ticks y sigue las curvas de las vueltas en los traces 2.4;
  - carga, estado, cosecha y mensajes cambian solo al avanzar un tick.

### Filtros de visualización (accesibilidad)

La tecla `V` abre el panel «Visualización»:

| Control | Rango |
|---|---|
| Brillo | −2 a +2 EV |
| Contraste | −50 a +80 |
| Saturación | −100 (escala de grises) a +50 |
| Invertir colores | sí o no |
| Ayuda para daltonismo | ninguna, protanopía, deuteranopía, tritanopía |
| Tamaño de la interfaz | 100, 125 o 150 % |

- **Atajos:** «Normal» y «Alto contraste».
- **Alcance:** los filtros afectan a toda la escena, incluido el minimapa. Los ajustes se guardan entre sesiones.
- **En neutro no cambia nada:** brillo, contraste y saturación van en un volumen propio encima del de la escena, y se apaga.
- **Invertir y daltonismo:** van en una `FullScreenPassRendererFeature` del renderer de PC, que solo corre si están activos.
- **Si la escena no tiene la feature:** **Harvest Sim > Generar arte** la agrega.

## Abrir el proyecto por primera vez

1. En Unity Hub, activa una licencia de Editor y abre el proyecto con **Unity 6000.3.7f1**. La primera importación tarda: el clon no trae `Library/`.
2. El manifest incluye `com.unity.nuget.newtonsoft-json` **3.2.2**, que Package Manager descarga solo. No copies DLL de Newtonsoft a `Assets`.
3. La escena, los prefabs y los materiales ya están versionados. Si faltan, o para regenerarlos, usa el menú **Harvest Sim** (fuera de Play):
   - **Crear o abrir escena Presentación Final**;
   - **Actualizar escena realista**;
   - **Generar arte**.
4. Si falta la fuente, usa **Window > TextMeshPro > Import TMP Essential Resources**. Si no aparece el menú Harvest Sim, revisa primero los errores de compilación en Console.

## Traces incluidos

`Assets/Data/Traces/` (detalle y comandos para regenerarlos en su [`README.md`](Assets/Data/Traces/README.md)):

| Carpeta | Qué hay | Versión |
|---|---|---|
| raíz | Escenarios A, B y C y el fixture sintético | 2.1 |
| `entrega2/` | D, E y F × 4 estrategias | 2.2 |
| `terreno/` | G (El Pueblito) con `base` y `anticipada_plus`, y el ejemplo 2.3 | 2.3 |
| `mejoras/` | M1: D y G con `anticipada`, `qlearning` y `sarsa` | 2.2 / 2.3 |
| `hileras/` | G con hileras y G con descarga en marcha | 2.4 |
| `g_real/` | G realista (máquinas reales, ticks de 1.44 s, kg) con `base` y `anticipada_plus` | 2.5 |
| `medio_circulo/` | Campo de pivote en medio círculo con la configuración final y `anticipada_plus` | 2.5 |

Los traces se generan con `tools/exportar_traces_unity.py` de harvest_sim. Ese script los valida (checksums incluidos) antes de copiarlos. El cliente comprueba la estructura del checksum, pero no recalcula su SHA-256: un trace nuevo se pasa antes por `tools/validar_trace.py`.

Si en harvest_sim cambia G a propósito (se regenera `tests/test_regresion_g.py`), hay que regenerar también los traces de G de aquí.

## Cómo está hecho

| Carpeta | Qué hace |
|---|---|
| `Assets/Scripts/Data` | `TraceData.cs` (modelos) y `TraceLoader.cs` (lectura y validación de los contratos 2.1–2.5) |
| `Assets/Scripts/Playback` | `TracePlayback.cs` (estado por tick, aplica cambios parciales y retrocede), `PlaybackController.cs` (reloj y comandos), `TraceClient.cs` (servidor HTTP), `FieldRequests.cs` (peticiones del panel «Campo nuevo»), `FleetDeadline.cs` (plazo para cosechar en los mapas reales) |
| `Assets/Scripts/View` | Mundo y agentes: cuadrícula, relieve y orientación de la estación (`Grid`), terreno, formas del KML, estación de trabajo, árboles y rocas de los obstáculos (`Environment`), maíz instanciado (`Crops`), vehículos y rutas por camino (`Agents`), cámaras, minimapa y niebla según la distancia (`Camera`), modo noche y filtros de accesibilidad (`Lighting`), roca escaneada con Gaussian splats (`Scanned`), líneas de la subasta (`Overlay`) y señales del tick (`Events`) |
| `Assets/Scripts/UI` | HUD: tarjetas de agentes, métricas, leyenda, selector de escenario y estrategia, panel «Campo nuevo» (`FieldPanel.cs`), ayuda (`HelpOverlay.cs`) y panel de filtros (`AccessibilityPanel.cs`) |
| `Assets/Shaders` | Shaders propios: splats gaussianos, chorro de grano, maíz con viento, anillo holograma, cielo nocturno y filtro de accesibilidad |
| `Assets/Editor` | Constructores de escena, HUD y arte; capturas en modo batch (`HarvestCapture`) |
| `Assets/Tests` | EditMode (contrato, reconstrucción contra Python, terreno, hileras, M1, descarga en marcha, G realista, medio círculo, HUD, campo nuevo, plazo para cosechar) y PlayMode (escena, controles, leyenda, prefabs, panel «Campo nuevo» y su prueba de punta a punta con el servidor) |
| `docs/cultivo/` | KML del cultivo real de El Pueblito. La forma la convierte harvest_sim (`tools/kml_a_mapa.py`); aquí solo se dibuja |

- Las colecciones de `PlaybackState` pertenecen al reproductor: las vistas las tratan como solo lectura.
- El trace cargado no se modifica.
- La interpolación es solo visual; el estado lógico cambia al avanzar de tick.

## Pruebas y capturas en modo batch

Con el Editor cerrado (si está abierto, copia el proyecto a otra carpeta y corre ahí):

```bash
~/Unity/Hub/Editor/6000.3.7f1/Editor/Unity -batchmode -projectPath . -runTests -testPlatform EditMode -testResults editmode.xml
~/Unity/Hub/Editor/6000.3.7f1/Editor/Unity -batchmode -projectPath . -runTests -testPlatform PlayMode -testResults playmode.xml
~/Unity/Hub/Editor/6000.3.7f1/Editor/Unity -batchmode -projectPath . -quit \
  -executeMethod HarvestSim.Editor.HarvestCapture.CaptureFromCommandLine \
  -captureDir capturas -captureTrace Assets/Data/Traces/terreno/escenario_g__anticipada_plus__seed0.json -captureTick 600 [-captureHud]
```

Otras capturas: `-captureCourse` (requisitos del curso), `-captureRocks` (rocas de los obstáculos) y `-captureFilters` (los 8 filtros sobre la misma toma).

- Los mensajes `Curl error 7 ... port 8000` de PlayMode son esperados: las pruebas cubren el caso sin servidor.
- **Ruido al correr Unity:** aparecen modificados `Assets/Art/Materials/Placa_Agente.mat` (TextMeshPro) y, con PlayMode, el atlas dinámico de `Assets/TextMesh Pro/Resources/Fonts & Materials/LiberationSans SDF - Fallback.asset`. No se suben: revisa el diff y restáuralos con `git restore`.

No hay CI en este repo. Cada PR se verifica con estas pruebas.

## Más

- [PLAN_MVP_UNITY.md](PLAN_MVP_UNITY.md): contrato y etapas originales del cliente.
- Contrato del trace y decisiones: `docs/` de harvest_sim (`especificacion_*.md`, `decisiones.md`).
- Arte de terceros y licencias: [`Assets/Art/CREDITOS.md`](Assets/Art/CREDITOS.md).
