using System;
using System.IO;
using UnityEngine;

namespace HarvestSim.Visualization
{
    /// <summary>
    /// Lector puro del formato binario HSPL (.splat.bytes) generado por Tools/splat_a_unity.py.
    /// Cabecera (36 bytes): magia "HSPL" (4 B), version uint32 (4 B), n uint32 (4 B), bounds min/max float32[6] (24 B).
    /// Cuerpo (20 bytes/splat): float32 x, y, z, radio + uint8 r, g, b, a.
    /// </summary>
    public sealed class SplatAsset
    {
        public const int HeaderSize = 36;
        public const int RecordSize = 20;
        public const uint SupportedVersion = 1;

        public uint Version { get; }
        public int Count { get; }
        public Vector3[] Positions { get; }
        public float[] Radii { get; }
        public Color32[] Colors { get; }
        public Bounds Bounds { get; }

        SplatAsset(uint version, Vector3[] positions, float[] radii, Color32[] colors, Bounds bounds)
        {
            Version = version;
            Count = positions.Length;
            Positions = positions;
            Radii = radii;
            Colors = colors;
            Bounds = bounds;
        }

        /// <summary>Carga un conjunto de Gaussian splats desde un TextAsset de Unity.</summary>
        public static SplatAsset Load(TextAsset textAsset)
        {
            if (textAsset == null)
                throw new ArgumentNullException(nameof(textAsset), "El TextAsset de splats es nulo.");
            return Load(textAsset.bytes);
        }

        /// <summary>
        /// Lee solo la cabecera: número de splats y caja que los contiene, sin decodificar el cuerpo. Sirve para
        /// medir el objeto (colocar rocas sin que salgan de su celda) antes de armar ninguna malla.
        /// </summary>
        public static (int count, Bounds bounds) ReadHeader(byte[] bytes)
        {
            if (bytes == null) throw new ArgumentNullException(nameof(bytes), "El arreglo de bytes HSPL es nulo.");
            if (bytes.Length < HeaderSize || bytes[0] != (byte)'H' || bytes[1] != (byte)'S' || bytes[2] != (byte)'P' || bytes[3] != (byte)'L')
                throw new InvalidDataException("Cabecera HSPL inválida.");
            if (BitConverter.ToUInt32(bytes, 4) != SupportedVersion)
                throw new InvalidDataException($"Versión HSPL no soportada: {BitConverter.ToUInt32(bytes, 4)}.");
            int count = (int)BitConverter.ToUInt32(bytes, 8);
            var min = new Vector3(BitConverter.ToSingle(bytes, 12), BitConverter.ToSingle(bytes, 16), BitConverter.ToSingle(bytes, 20));
            var max = new Vector3(BitConverter.ToSingle(bytes, 24), BitConverter.ToSingle(bytes, 28), BitConverter.ToSingle(bytes, 32));
            var bounds = new Bounds();
            bounds.SetMinMax(min, max);
            return (count, bounds);
        }

        /// <summary>Deserializa el arreglo binario HSPL validando magia, versión y tamaño.</summary>
        public static SplatAsset Load(byte[] bytes)
        {
            if (bytes == null)
                throw new ArgumentNullException(nameof(bytes), "El arreglo de bytes HSPL es nulo.");

            if (bytes.Length < HeaderSize)
                throw new InvalidDataException(
                    $"Archivo HSPL incompleto: se esperaban al menos {HeaderSize} bytes y se recibieron {bytes.Length}.");

            if (bytes[0] != (byte)'H' || bytes[1] != (byte)'S' || bytes[2] != (byte)'P' || bytes[3] != (byte)'L')
                throw new InvalidDataException(
                    $"Magia HSPL inválida: se esperaba 'HSPL' y se encontró 0x{bytes[0]:X2}{bytes[1]:X2}{bytes[2]:X2}{bytes[3]:X2}.");

            using var stream = new MemoryStream(bytes, writable: false);
            using var reader = new BinaryReader(stream);

            stream.Position = 4;
            uint version = reader.ReadUInt32();
            if (version != SupportedVersion)
                throw new InvalidDataException(
                    $"Versión HSPL no soportada: {version} (se esperaba {SupportedVersion}).");

            uint countU32 = reader.ReadUInt32();
            long expectedLength = HeaderSize + (long)countU32 * RecordSize;
            if (bytes.Length != expectedLength)
                throw new InvalidDataException(
                    $"Tamaño HSPL inconsistente: para {countU32} splats se esperaban {expectedLength} bytes, pero el archivo tiene {bytes.Length}.");

            var min = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            var max = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            var bounds = new Bounds();
            bounds.SetMinMax(min, max);

            int count = (int)countU32;
            var positions = new Vector3[count];
            var radii = new float[count];
            var colors = new Color32[count];

            for (int i = 0; i < count; i++)
            {
                float x = reader.ReadSingle();
                float y = reader.ReadSingle();
                float z = reader.ReadSingle();
                float radius = reader.ReadSingle();
                byte r = reader.ReadByte();
                byte g = reader.ReadByte();
                byte b = reader.ReadByte();
                byte a = reader.ReadByte();

                positions[i] = new Vector3(x, y, z);
                radii[i] = radius;
                colors[i] = new Color32(r, g, b, a);
            }

            return new SplatAsset(version, positions, radii, colors, bounds);
        }
    }
}
