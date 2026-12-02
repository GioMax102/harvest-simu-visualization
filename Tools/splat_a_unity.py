#!/usr/bin/env python3
"""Convierte un archivo PLY de 3D Gaussian Splatting al formato binario compacto HSPL para Unity.

Uso:
    python Tools/splat_a_unity.py
    python Tools/splat_a_unity.py --entrada "3D Gaussian splatter of a rock.ply" \
        --salida "Assets/Art/Scanned/Roca.splat.bytes" --max 180000 --altura 1.6

Convención de coordenadas:
    Los archivos PLY de 3D Gaussian Splatting entrenados con COLMAP/OpenCV usan un sistema
    mano derecha con Y hacia abajo y Z hacia adelante. Unity usa un sistema mano izquierda
    con Y hacia arriba y Z hacia adelante. Al invertir Y y Z (y = -y, z = -z) se obtiene
    una rotación de 180° alrededor de X que orienta el objeto con Y hacia arriba manteniendo
    la quiralidad del escaneo (se puede ajustar con --flip-y / --no-flip-y).
"""

from __future__ import annotations

import argparse
import os
import struct
import sys
from typing import List, Tuple

import numpy as np

# Coeficiente armónico esférico de orden 0 (SH DC): 1 / (2 * sqrt(pi))
SH_C0 = 0.28209479177387814

# Mapa de tipos PLY a códigos de tipo NumPy (sin prefijo de endianness).
PLY_TYPE_MAP = {
    "char": "i1",
    "int8": "i1",
    "uchar": "u1",
    "uint8": "u1",
    "short": "i2",
    "int16": "i2",
    "ushort": "u2",
    "uint16": "u2",
    "int": "i4",
    "int32": "i4",
    "uint": "u4",
    "uint32": "u4",
    "float": "f4",
    "float32": "f4",
    "double": "f8",
    "float64": "f8",
}


def leer_cabecera_ply(ruta: str) -> Tuple[int, np.dtype, int]:
    """Lee de forma genérica la cabecera de un PLY binario y devuelve (num_vertices, dtype, offset)."""
    formato = None
    num_vertices = None
    en_vertex = False
    propiedades: List[Tuple[str, str]] = []

    with open(ruta, "rb") as f:
        primera = f.readline().decode("ascii", errors="strict").strip()
        if primera != "ply":
            raise ValueError(f"El archivo '{ruta}' no comienza con 'ply'.")

        while True:
            linea_raw = f.readline()
            if not linea_raw:
                raise ValueError("Fin de archivo inesperado antes de 'end_header'.")
            linea = linea_raw.decode("ascii", errors="strict").strip()
            if not linea or linea.startswith("comment"):
                continue
            if linea == "end_header":
                offset_datos = f.tell()
                break

            partes = linea.split()
            clave = partes[0]

            if clave == "format":
                formato = partes[1]
            elif clave == "element":
                en_vertex = partes[1] == "vertex"
                if en_vertex:
                    num_vertices = int(partes[2])
            elif clave == "property" and en_vertex:
                if partes[1] == "list":
                    raise ValueError("No se soportan propiedades 'list' en elementos vertex.")
                tipo_ply, nombre = partes[1], partes[2]
                if tipo_ply not in PLY_TYPE_MAP:
                    raise ValueError(f"Tipo PLY no soportado: '{tipo_ply}'.")
                propiedades.append((nombre, PLY_TYPE_MAP[tipo_ply]))

    if formato == "binary_little_endian":
        endian = "<"
    elif formato == "binary_big_endian":
        endian = ">"
    else:
        raise ValueError(f"Formato PLY no soportado (se esperaba binario): '{formato}'.")

    if num_vertices is None or not propiedades:
        raise ValueError("Cabecera PLY sin elemento 'vertex' o sin propiedades.")

    dtype = np.dtype([(nombre, endian + codigo) for nombre, codigo in propiedades])
    return num_vertices, dtype, offset_datos


def cargar_vertices_ply(ruta: str) -> np.ndarray:
    """Carga el bloque binario de vértices del PLY en un arreglo estructurado de NumPy."""
    num_vertices, dtype, offset = leer_cabecera_ply(ruta)
    with open(ruta, "rb") as f:
        f.seek(offset)
        datos = np.fromfile(f, dtype=dtype, count=num_vertices)
    if len(datos) != num_vertices:
        raise IOError(
            f"Lectura incompleta: se esperaban {num_vertices} vértices y se leyeron {len(datos)}."
        )
    return datos


def sigmoid(x: np.ndarray) -> np.ndarray:
    """Función sigmoide numéricamente estable."""
    x_clip = np.clip(x, -60.0, 60.0)
    return 1.0 / (1.0 + np.exp(-x_clip))


def alinear_pca_arriba(posiciones: np.ndarray) -> np.ndarray:
    """Rota la nube para alinear el eje de menor varianza (PCA) con +Y manteniendo det=+1."""
    centro = np.median(posiciones, axis=0)
    centradas = posiciones - centro
    cov = np.cov(centradas, rowvar=False)
    valores, vectores = np.linalg.eigh(cov)
    # eigh devuelve autovalores ascendentes: índice 0 = menor varianza (normal al plano de apoyo).
    eje_y = vectores[:, 0]
    eje_z = vectores[:, 1]
    eje_x = vectores[:, 2]

    # Conserva el hemisferio vertical actual para no voltear la roca de cabeza.
    if eje_y[1] < 0.0:
        eje_y = -eje_y

    # Garantiza rotación propia (determinante +1).
    rot = np.column_stack((eje_x, eje_y, eje_z))
    if np.linalg.det(rot) < 0.0:
        eje_x = -eje_x
        rot = np.column_stack((eje_x, eje_y, eje_z))

    return centradas @ rot + centro


def escribir_hspl(
    ruta_salida: str,
    posiciones: np.ndarray,
    radios: np.ndarray,
    colores_rgba: np.ndarray,
) -> Tuple[np.ndarray, np.ndarray, int]:
    """Escribe el archivo binario HSPL v1 (cabecera 36 B + 20 B por splat)."""
    n = int(len(posiciones))
    bmin = posiciones.min(axis=0).astype(np.float32)
    bmax = posiciones.max(axis=0).astype(np.float32)

    registro = np.dtype(
        [
            ("x", "<f4"),
            ("y", "<f4"),
            ("z", "<f4"),
            ("radio", "<f4"),
            ("r", "u1"),
            ("g", "u1"),
            ("b", "u1"),
            ("a", "u1"),
        ]
    )
    buffer = np.empty(n, dtype=registro)
    buffer["x"] = posiciones[:, 0].astype(np.float32)
    buffer["y"] = posiciones[:, 1].astype(np.float32)
    buffer["z"] = posiciones[:, 2].astype(np.float32)
    buffer["radio"] = radios.astype(np.float32)
    buffer["r"] = colores_rgba[:, 0]
    buffer["g"] = colores_rgba[:, 1]
    buffer["b"] = colores_rgba[:, 2]
    buffer["a"] = colores_rgba[:, 3]

    carpeta = os.path.dirname(ruta_salida)
    if carpeta:
        os.makedirs(carpeta, exist_ok=True)

    cabecera = struct.pack(
        "<4sII6f",
        b"HSPL",
        1,
        n,
        float(bmin[0]),
        float(bmin[1]),
        float(bmin[2]),
        float(bmax[0]),
        float(bmax[1]),
        float(bmax[2]),
    )
    with open(ruta_salida, "wb") as f:
        f.write(cabecera)
        buffer.tofile(f)

    tamano = os.path.getsize(ruta_salida)
    return bmin, bmax, tamano


def convertir(args: argparse.Namespace) -> None:
    print(f"Leyendo PLY: {args.entrada}")
    datos = cargar_vertices_ply(args.entrada)
    n_original = len(datos)

    campos = set(datos.dtype.names or ())
    requeridos = {"x", "y", "z", "f_dc_0", "f_dc_1", "f_dc_2", "opacity", "scale_0", "scale_1", "scale_2"}
    faltantes = requeridos - campos
    if faltantes:
        raise ValueError(f"Al PLY le faltan propiedades requeridas: {sorted(faltantes)}")

    # 1. Posiciones, colores DC, opacidad sigmoide y radios (máximo y media de las 3 escalas).
    pos = np.column_stack((datos["x"], datos["y"], datos["z"])).astype(np.float64)
    f_dc = np.column_stack((datos["f_dc_0"], datos["f_dc_1"], datos["f_dc_2"])).astype(np.float64)
    rgb = np.clip(0.5 + SH_C0 * f_dc, 0.0, 1.0)
    opacidad = sigmoid(datos["opacity"].astype(np.float64))

    escalas = np.column_stack((datos["scale_0"], datos["scale_1"], datos["scale_2"])).astype(np.float64)
    escalas_clip = np.clip(escalas, -20.0, 10.0)
    radios_ejes = np.exp(escalas_clip)
    radio_max = np.max(radios_ejes, axis=1)
    radio_media = np.mean(radios_ejes, axis=1)

    radio = radio_media if args.usar_radio_medio else radio_max

    # Descarta valores no finitos por seguridad.
    finitos = (
        np.all(np.isfinite(pos), axis=1)
        & np.all(np.isfinite(rgb), axis=1)
        & np.isfinite(opacidad)
        & np.isfinite(radio)
        & (radio > 0.0)
    )

    # 2. Limpieza de floaters: opacidad mínima y distancia al núcleo.
    mascara_opacidad = finitos & (opacidad >= args.min_opacidad)
    pos_op = pos[mascara_opacidad]
    if len(pos_op) == 0:
        raise ValueError("Ningún splat superó el filtro de opacidad.")

    mediana = np.median(pos_op, axis=0)
    distancias = np.linalg.norm(pos - mediana, axis=1)
    dist_op = distancias[mascara_opacidad]
    dist_mediana = float(np.median(dist_op))
    dist_p97 = float(np.percentile(dist_op, 97.0))
    umbral_dist = min(dist_p97, 3.0 * dist_mediana)

    mascara = mascara_opacidad & (distancias <= umbral_dist)
    pos = pos[mascara]
    rgb = rgb[mascara]
    opacidad = opacidad[mascara]
    radio = radio[mascara]
    radio_media_filtrada = radio_media[mascara]
    n_limpios = len(pos)

    if n_limpios == 0:
        raise ValueError("No quedaron splats tras la limpieza de floaters.")

    # Recorte de radios exagerados (> percentil 99.5).
    p995_radio = float(np.percentile(radio, 99.5))
    radio = np.minimum(radio, p995_radio)
    radio_media_filtrada = np.minimum(radio_media_filtrada, float(np.percentile(radio_media_filtrada, 99.5)))

    # 3. Submuestreo por importancia (opacidad * radio^2) hasta --max splats.
    if n_limpios > args.max:
        importancia = opacidad * (radio ** 2)
        importancia = np.maximum(importancia, 1e-12)
        prob = importancia / np.sum(importancia)
        rng = np.random.default_rng(args.seed)
        indices = rng.choice(n_limpios, size=args.max, replace=False, p=prob)
        pos = pos[indices]
        rgb = rgb[indices]
        opacidad = opacidad[indices]
        radio = radio[indices]
        radio_media_filtrada = radio_media_filtrada[indices]

    # 4. Conversión de orientación COLMAP/OpenCV -> Unity (Y arriba).
    # Por defecto invierte Y y Z (rotación 180° alrededor de X).
    if args.flip_y:
        pos[:, 1] = -pos[:, 1]
        pos[:, 2] = -pos[:, 2]

    # Alineación opcional del plano de apoyo mediante PCA.
    if args.pca_up:
        pos = alinear_pca_arriba(pos)

    # 5. Centrado en XZ, apoyo en y=0 (percentil 1) y escalado a --altura metros.
    cx = 0.5 * (float(pos[:, 0].min()) + float(pos[:, 0].max()))
    cz = 0.5 * (float(pos[:, 2].min()) + float(pos[:, 2].max()))
    pos[:, 0] -= cx
    pos[:, 2] -= cz

    y_base = float(np.percentile(pos[:, 1], 1.0))
    pos[:, 1] -= y_base

    y_techo = float(np.percentile(pos[:, 1], 99.5))
    altura_actual = max(y_techo, 1e-5)
    escala = args.altura / altura_actual
    pos *= escala
    radio *= escala
    radio_media_filtrada *= escala

    # Empaquetado RGBA a uint8.
    rgba = np.empty((len(pos), 4), dtype=np.uint8)
    rgba[:, :3] = np.clip(np.round(rgb * 255.0), 0, 255).astype(np.uint8)
    rgba[:, 3] = np.clip(np.round(opacidad * 255.0), 0, 255).astype(np.uint8)

    bmin, bmax, tamano_bytes = escribir_hspl(args.salida, pos, radio, rgba)

    print("Conversión completada:")
    print(f"  Splats originales   : {n_original:,}")
    print(f"  Tras limpiar floaters: {n_limpios:,} (umbral dist={umbral_dist:.4f}, p97={dist_p97:.4f}, 3*med={3*dist_mediana:.4f})")
    print(f"  Splats finales      : {len(pos):,}")
    print(f"  Radio guardado (med): {float(np.median(radio)):.5f} m (max={float(radio.max()):.5f} m)")
    print(f"  Radio media 3 ejes  : {float(np.median(radio_media_filtrada)):.5f} m")
    print(f"  Bounds min (m)      : ({bmin[0]:.3f}, {bmin[1]:.3f}, {bmin[2]:.3f})")
    print(f"  Bounds max (m)      : ({bmax[0]:.3f}, {bmax[1]:.3f}, {bmax[2]:.3f})")
    print(f"  Dimensiones (m)     : {bmax[0]-bmin[0]:.3f} x {bmax[1]-bmin[1]:.3f} x {bmax[2]-bmin[2]:.3f}")
    print(f"  Archivo generado    : {args.salida} ({tamano_bytes:,} bytes / {tamano_bytes / (1024 * 1024):.2f} MB)")


def construir_parser() -> argparse.ArgumentParser:
    parser = argparse.ArgumentParser(
        description="Convierte un PLY de 3D Gaussian Splatting a formato binario HSPL para Unity."
    )
    parser.add_argument(
        "--entrada",
        default="3D Gaussian splatter of a rock.ply",
        help="Ruta del archivo PLY de entrada.",
    )
    parser.add_argument(
        "--salida",
        default=os.path.join("Assets", "Art", "Scanned", "Roca.splat.bytes"),
        help="Ruta del archivo binario .splat.bytes de salida.",
    )
    parser.add_argument(
        "--max",
        type=int,
        default=180000,
        help="Número máximo de splats tras submuestreo por importancia (por defecto: 180000).",
    )
    parser.add_argument(
        "--altura",
        type=float,
        default=1.6,
        help="Altura objetivo en metros en el eje Y (por defecto: 1.6).",
    )
    parser.add_argument(
        "--min-opacidad",
        type=float,
        default=0.08,
        help="Opacidad mínima tras sigmoide para conservar un splat (por defecto: 0.08).",
    )
    parser.add_argument(
        "--flip-y",
        action=argparse.BooleanOptionalAction,
        default=True,
        help="Invierte Y y Z de COLMAP/OpenCV a Unity (por defecto: activado).",
    )
    parser.add_argument(
        "--pca-up",
        action="store_true",
        default=False,
        help="Alinea el eje de menor varianza (PCA) con +Y (por defecto: desactivado).",
    )
    parser.add_argument(
        "--usar-radio-medio",
        action="store_true",
        default=False,
        help="Guarda la media de los 3 radios en lugar del máximo exp(max(scale_0..2)).",
    )
    parser.add_argument(
        "--seed",
        type=int,
        default=42,
        help="Semilla aleatoria para submuestreo reproducible (por defecto: 42).",
    )
    return parser


if __name__ == "__main__":
    try:
        convertir(construir_parser().parse_args())
    except Exception as exc:
        print(f"Error: {exc}", file=sys.stderr)
        sys.exit(1)
