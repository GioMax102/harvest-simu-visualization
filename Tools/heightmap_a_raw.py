#!/usr/bin/env python3
"""Convierte un heightmap PNG de 16 bits en escala de grises a formato RAW uint16 (.r16.bytes) para Unity.

Uso:
    python Tools/heightmap_a_raw.py
    python Tools/heightmap_a_raw.py \
        --entrada "Rolling Hills Height Map 1k/Rolling Hills Height Map 1k/Rolling Hills Height Map.png" \
        --salida "Assets/Art/Terrain/RollingHills.r16.bytes"

Formato de salida:
    - Enteros sin signo de 16 bits en orden little-endian (`<u2`), sin cabecera.
    - Fila 0 = borde superior de la imagen (norte, +Z en Unity).
    - Para 1025 x 1025 píxeles ocupa exactamente 2 101 250 bytes.

Decodificación:
    Decodifica directamente los chunks PNG (IHDR/IDAT/IEND) con `zlib` y aplica los 5 filtros
    de escaneo estándar (None, Sub, Up, Average, Paeth) sin perder precisión de 16 bits.
"""

from __future__ import annotations

import argparse
import os
import struct
import sys
import zlib
from typing import Tuple

import numpy as np

PNG_SIGNATURE = b"\x89PNG\r\n\x1a\n"


def _paeth_predictor(a: int, b: int, c: int) -> int:
    """Predictor Paeth según la especificación PNG (RFC 2083)."""
    p = a + b - c
    pa = abs(p - a)
    pb = abs(p - b)
    pc = abs(p - c)
    if pa <= pb and pa <= pc:
        return a
    if pb <= pc:
        return b
    return c


def _desfiltrar_fila(
    filtro: int,
    fila: bytearray,
    anterior: bytearray,
    bpp: int,
) -> bytearray:
    """Reconstruye una fila PNG filtrada a bytes crudos."""
    n = len(fila)
    out = bytearray(n)

    if filtro == 0:  # None
        out[:] = fila
    elif filtro == 1:  # Sub
        for i in range(n):
            a = out[i - bpp] if i >= bpp else 0
            out[i] = (fila[i] + a) & 0xFF
    elif filtro == 2:  # Up
        for i in range(n):
            out[i] = (fila[i] + anterior[i]) & 0xFF
    elif filtro == 3:  # Average
        for i in range(n):
            a = out[i - bpp] if i >= bpp else 0
            b = anterior[i]
            out[i] = (fila[i] + ((a + b) >> 1)) & 0xFF
    elif filtro == 4:  # Paeth
        for i in range(n):
            a = out[i - bpp] if i >= bpp else 0
            b = anterior[i]
            c = anterior[i - bpp] if i >= bpp else 0
            out[i] = (fila[i] + _paeth_predictor(a, b, c)) & 0xFF
    else:
        raise ValueError(f"Tipo de filtro PNG desconocido: {filtro}")

    return out


def leer_png_gris_16bit(ruta: str) -> Tuple[np.ndarray, int, int]:
    """Lee un PNG de 16 bits en escala de grises (color_type=0, sin entrelazar) preservando los 65536 niveles."""
    with open(ruta, "rb") as f:
        sig = f.read(8)
        if sig != PNG_SIGNATURE:
            raise ValueError(f"El archivo '{ruta}' no es un PNG válido.")

        ancho = alto = bit_depth = color_type = comp = filt = interlace = None
        idat_partes = []

        while True:
            cab = f.read(8)
            if len(cab) < 8:
                raise ValueError("Fin de archivo inesperado leyendo chunks PNG.")
            largo, tipo = struct.unpack(">I4s", cab)
            datos = f.read(largo)
            if len(datos) != largo:
                raise ValueError(f"Chunk {tipo!r} truncado.")
            crc_leido = struct.unpack(">I", f.read(4))[0]
            crc_calc = zlib.crc32(tipo + datos) & 0xFFFFFFFF
            if crc_leido != crc_calc:
                raise ValueError(f"CRC inválido en chunk {tipo!r}.")

            if tipo == b"IHDR":
                ancho, alto, bit_depth, color_type, comp, filt, interlace = struct.unpack(
                    ">IIBBBBB", datos
                )
            elif tipo == b"IDAT":
                idat_partes.append(datos)
            elif tipo == b"IEND":
                break

    if ancho is None or alto is None:
        raise ValueError("El PNG no contiene chunk IHDR.")
    if bit_depth != 16 or color_type != 0:
        raise ValueError(
            f"Se esperaba PNG escala de grises de 16 bits (depth=16, color_type=0); "
            f"se encontró depth={bit_depth}, color_type={color_type}."
        )
    if comp != 0 or filt != 0 or interlace != 0:
        raise ValueError(
            f"Parámetros PNG no soportados: comp={comp}, filt={filt}, interlace={interlace}."
        )

    crudo = zlib.decompress(b"".join(idat_partes))
    bpp = 2  # 1 canal × 16 bits = 2 bytes por píxel
    bytes_por_fila = ancho * bpp
    stride = 1 + bytes_por_fila
    esperado = alto * stride
    if len(crudo) != esperado:
        raise ValueError(
            f"Tamaño descomprimido inesperado: {len(crudo)} bytes (se esperaban {esperado})."
        )

    reconstruido = bytearray(alto * bytes_por_fila)
    anterior = bytearray(bytes_por_fila)

    for y in range(alto):
        inicio = y * stride
        filtro_fila = crudo[inicio]
        fila_filtrada = bytearray(crudo[inicio + 1 : inicio + stride])
        fila_plana = _desfiltrar_fila(filtro_fila, fila_filtrada, anterior, bpp)
        destino = y * bytes_por_fila
        reconstruido[destino : destino + bytes_por_fila] = fila_plana
        anterior = fila_plana

    # Los valores PNG de 16 bits están en big-endian; convertimos a uint16 little-endian para Unity.
    imagen_be = np.frombuffer(reconstruido, dtype=">u2").reshape((alto, ancho))
    imagen_le = imagen_be.astype("<u2", copy=True)
    return imagen_le, ancho, alto


def convertir(entrada: str, salida: str) -> None:
    if not os.path.isfile(entrada):
        raise FileNotFoundError(f"No se encontró el heightmap de entrada: '{entrada}'")

    altura_u16, ancho, alto = leer_png_gris_16bit(entrada)

    carpeta = os.path.dirname(salida)
    if carpeta:
        os.makedirs(carpeta, exist_ok=True)

    with open(salida, "wb") as f:
        altura_u16.tofile(f)

    tamano = os.path.getsize(salida)
    val_min = int(altura_u16.min())
    val_max = int(altura_u16.max())
    val_med = float(altura_u16.mean())
    niveles_unicos = int(np.unique(altura_u16).size)

    print(f"Heightmap leído     : {entrada}")
    print(f"Resolución          : {ancho} x {alto} (16-bit grayscale, sin pérdida)")
    print(f"Niveles únicos      : {niveles_unicos:,} / 65,536")
    print(f"Mínimo              : {val_min} ({val_min / 65535.0:.6f})")
    print(f"Máximo              : {val_max} ({val_max / 65535.0:.6f})")
    print(f"Media               : {val_med:.2f} ({val_med / 65535.0:.6f})")
    print(f"Archivo generado    : {salida} ({tamano:,} bytes, uint16 little-endian, fila 0 = norte)")


def construir_parser() -> argparse.ArgumentParser:
    parser = argparse.ArgumentParser(
        description="Convierte un heightmap PNG 16-bit en escala de grises a .r16.bytes (uint16 LE) para Unity."
    )
    parser.add_argument(
        "--entrada",
        default=os.path.join(
            "Rolling Hills Height Map 1k",
            "Rolling Hills Height Map 1k",
            "Rolling Hills Height Map.png",
        ),
        help="Ruta al PNG de 16 bits de entrada.",
    )
    parser.add_argument(
        "--salida",
        default=os.path.join("Assets", "Art", "Terrain", "RollingHills.r16.bytes"),
        help="Ruta de salida del archivo RAW uint16 little-endian.",
    )
    return parser


if __name__ == "__main__":
    try:
        args = construir_parser().parse_args()
        convertir(args.entrada, args.salida)
    except Exception as exc:
        print(f"Error: {exc}", file=sys.stderr)
        sys.exit(1)
