# Datos de prueba

Generados/validados el 19 de noviembre de 2026 con harvest_sim, checkout `a899fa0` (`v1-merge`). Sus carpetas `src`, `config` y el fixture coinciden con la referencia local `origin/main` `7902ba9` inspeccionada. No se hizo fetch.

- `trace_ejemplo.json`: copia del fixture sintético `tests/fixtures/trace_ejemplo.json`. 50 estados (ticks 0..49). No es un resultado experimental real.
- `escenario_a.json`: `ejecutar(cargar_config("config/escenario_a.json"))`, serializado con `escribir_trace`. 135 estados.
- `escenario_b.json`: misma generación para B. 194 estados.
- `escenario_c.json`: misma generación para C. 263 estados.

Todos pasaron `validar_trace`, incluidos checksums. `Assets/Tests/EditMode/Fixtures/expected_states.json` contiene la salida de `reconstruir(trace)` por cada tick de estos mismos cuatro archivos. No editar por separado los traces y ese oráculo.

Para regenerar desde la raíz de harvest_sim, con su entorno activo, reemplaza DESTINO por la ruta del proyecto Unity:

```python
import json
import shutil
from pathlib import Path
from harvest_sim.config import cargar_config
from harvest_sim.simulacion import ejecutar
from harvest_sim.datos import escribir_trace, validar_trace, reconstruir

unity = Path("DESTINO")
traces = unity / "Assets/Data/Traces"
shutil.copyfile("tests/fixtures/trace_ejemplo.json", traces / "trace_ejemplo.json")
expected = {}
for name in ["trace_ejemplo", "escenario_a", "escenario_b", "escenario_c"]:
    path = traces / (name + ".json")
    if name != "trace_ejemplo":
        escribir_trace(ejecutar(cargar_config("config/" + name + ".json")), path)
    trace = json.loads(path.read_text())
    assert not validar_trace(trace)
    expected[name] = list(reconstruir(trace))
(unity / "Assets/Tests/EditMode/Fixtures/expected_states.json").write_text(
    json.dumps(expected, ensure_ascii=False) + "\n", encoding="utf-8"
)
```

Actualizar también el commit de origen en este documento y ejecutar las pruebas al regenerar.

## Segunda entrega (`entrega2/`)

Traces reales en formato 2.2 de los escenarios D, E y F con las cuatro estrategias (`base`, `subasta`, `anticipada` y `anticipada_plus`) y seed 0. Se generaron con harvest_sim `development` (después del PR #17) usando:

```bash
python tools/exportar_traces_unity.py DESTINO/Assets/Data/Traces/entrega2 \
  --escenarios escenario_d escenario_e escenario_f \
  --estrategias base subasta anticipada anticipada_plus --seed 0
```

El exportador solo escribe los traces que pasan `validar_trace`. La prueba `RealSecondDeliveryTracesLoadAndPlayToTheEnd` comprueba que Unity carga y reproduce cada uno hasta el final.

## `terreno/`: campo real de El Pueblito, trace 2.3

`escenario_g` (movimiento por celdas) con `base` y `anticipada_plus`, más `ejemplo_23.json` (el fixture sintético de 2.3). Para regenerar:

```bash
python tools/exportar_traces_unity.py ../harvest-simu-visualization/Assets/Data/Traces/terreno \
  --escenarios escenario_g --estrategias base anticipada_plus --seed 0
```

**Regeneración del 30 de noviembre de 2026.** Se regeneraron los traces de `terreno/`, `mejoras/` y `hileras/` con harvest_sim `development` actual, para que coincidan con el código.
- `terreno/escenario_g__anticipada_plus` tenía la ruta de `carro_2` distinta desde el tick 641, con los mismos totales.
- En los demás, los ticks no cambian: solo se agregan llaves de `config.politica` (`movimiento`, `descarga_en_marcha`, `aviso`) y métricas nuevas.
- Desde entonces `tests/test_regresion_g.py` de harvest_sim congela G. Si esa prueba se regenera, hay que regenerar también estos traces.

## `mejoras/`: mejora M1, despacho aprendido (26 de noviembre de 2026)

Escenarios D y G con `anticipada`, `qlearning` y `sarsa`, seed 0. Los de `qlearning` y `sarsa` traen el evento `DECISION_DESPACHO` (estado, valores Q, acción y origen de cada decisión) y `config.aprendizaje` con la tabla que decidió (ruta y sha256). Especificación: `harvest_sim/docs/especificacion_mejoras.md` §M1.

Para regenerarlos desde la raíz de harvest_sim (las tablas están en `config/aprendizaje/`):

```bash
python tools/exportar_traces_unity.py ../harvest-simu-visualization/Assets/Data/Traces/mejoras \
  --escenarios escenario_d escenario_g --estrategias anticipada qlearning sarsa --seed 0
```

## `hileras/`: plan de hileras y rutas, trace 2.4 (26 de noviembre de 2026)

`escenario_g_hileras` es G con `politica.movimiento = "hileras"`. Trae:
- `mundo.cabecera` y `mundo.pasadas`;
- el evento `TRAYECTORIA`, la curva de Dubins de cada vuelta de cabecera, que Unity recorre con una spline de Catmull-Rom.

Especificación: `harvest_sim/docs/especificacion_terreno.md` §14. Para regenerar:

```bash
python tools/exportar_traces_unity.py ../harvest-simu-visualization/Assets/Data/Traces/hileras \
  --escenarios escenario_g_hileras --estrategias base anticipada_plus --seed 0
```

## `g_real/`: G realista, trace 2.5 (regenerados el 1 de diciembre de 2026, después de harvest_sim #64)

`escenario_g_real` (El Pueblito con máquinas reales: John Deere S7 700 y Kinze 1121 con 8R 410) con `base` y `anticipada_plus`, seed 0.

`escenario_g_real__anticipada_plus__seed0.json` es la corrida que se ve al abrir la escena (`PlaybackController.initialTrace`).

El trace 2.5 agrega `mundo.segundos_por_tick` (1.44 s) y `mundo.unidad_grano = "kg"`. Cada máquina cruza una celda en k ticks: cosechadora cosechando 5, carro vacío 2 y cargado 3. Unity interpola el cruce completo (`CellSpans`), muestra el reloj real y las cargas en toneladas.

Plan: `harvest_sim/docs/planes/plan_g_realista.md`. Para regenerar:

```bash
python tools/exportar_traces_unity.py ../harvest-simu-visualization/Assets/Data/Traces/g_real \
  --escenarios escenario_g_real --estrategias base anticipada_plus --seed 0
```


## `medio_circulo/`: campo de pivote en medio círculo, trace 2.5 (3 de diciembre de 2026)

`escenario_medio_circulo` con `anticipada_plus`, seed 0: un campo de pivote en forma de medio círculo (dos lotes, `pivote_oeste` y `pivote_este`, partidos por un camino central; 14.5 ha de lotes, 966 celdas de campo) con la estación de trabajo al norte. Usa la configuración final de G real: máquinas reales, hileras con vueltas de cabecera, velocidad según el suelo y descarga en marcha.

- El mapa sale de `harvest_sim/config/mapas/campo_medio_circulo.kml` con `tools/kml_a_mapa.py`. La bodega y las bases van en la estación de trabajo del KML (polígono dentro de la carpeta «Estacion de trabajo»).
- Resultado: 3134 ticks (1 h 15 min), 62.6 t entregadas (100 %), 0 colisiones, 9 descargas en marcha.
- Lo prueba `Assets/Tests/EditMode/MedioCirculoTests.cs`.

Para regenerar:

```bash
python tools/exportar_traces_unity.py ../harvest-simu-visualization/Assets/Data/Traces/medio_circulo \
  --escenarios escenario_medio_circulo --estrategias anticipada_plus --seed 0
```
