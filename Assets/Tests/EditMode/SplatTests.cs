using System;
using System.IO;
using HarvestSim.Visualization;
using NUnit.Framework;
using UnityEngine;

namespace HarvestSim.Tests
{
    /// <summary>Pruebas EditMode para el lector binario HSPL (SplatAsset).</summary>
    public sealed class SplatTests
    {
        static byte[] BuildSyntheticHspl(
            string magic,
            uint version,
            Vector3 boundsMin,
            Vector3 boundsMax,
            (Vector3 pos, float radius, Color32 color)[] splats)
        {
            using var ms = new MemoryStream();
            using var writer = new BinaryWriter(ms);

            for (int i = 0; i < 4; i++)
                writer.Write((byte)magic[i]);

            writer.Write(version);
            writer.Write((uint)splats.Length);

            writer.Write(boundsMin.x);
            writer.Write(boundsMin.y);
            writer.Write(boundsMin.z);
            writer.Write(boundsMax.x);
            writer.Write(boundsMax.y);
            writer.Write(boundsMax.z);

            foreach (var s in splats)
            {
                writer.Write(s.pos.x);
                writer.Write(s.pos.y);
                writer.Write(s.pos.z);
                writer.Write(s.radius);
                writer.Write(s.color.r);
                writer.Write(s.color.g);
                writer.Write(s.color.b);
                writer.Write(s.color.a);
            }

            return ms.ToArray();
        }

        [Test]
        public void LoadsThreeSyntheticSplatsAccurately()
        {
            var splats = new[]
            {
                (new Vector3(-0.5f, 0.0f, 0.25f), 0.015f, new Color32(120, 110, 100, 240)),
                (new Vector3(0.0f, 0.8f, -0.1f), 0.028f, new Color32(180, 175, 165, 200)),
                (new Vector3(0.6f, 1.6f, 0.4f), 0.042f, new Color32(90, 85, 80, 150)),
            };
            var min = new Vector3(-0.5f, 0.0f, -0.1f);
            var max = new Vector3(0.6f, 1.6f, 0.4f);

            byte[] bytes = BuildSyntheticHspl("HSPL", 1u, min, max, splats);
            Assert.That(bytes.Length, Is.EqualTo(SplatAsset.HeaderSize + 3 * SplatAsset.RecordSize));

            SplatAsset asset = SplatAsset.Load(bytes);

            Assert.That(asset.Version, Is.EqualTo(1u));
            Assert.That(asset.Count, Is.EqualTo(3));
            Assert.That(Vector3.Distance(asset.Bounds.min, min), Is.LessThan(1e-4f));
            Assert.That(Vector3.Distance(asset.Bounds.max, max), Is.LessThan(1e-4f));

            for (int i = 0; i < splats.Length; i++)
            {
                Assert.That(Vector3.Distance(asset.Positions[i], splats[i].Item1), Is.LessThan(1e-4f));
                Assert.That(asset.Radii[i], Is.EqualTo(splats[i].Item2).Within(1e-6f));
                Assert.That(asset.Colors[i], Is.EqualTo(splats[i].Item3));
            }
        }

        [Test]
        public void RejectsInvalidMagicVersionAndTruncatedBuffers()
        {
            var splats = new[]
            {
                (Vector3.zero, 0.02f, new Color32(255, 255, 255, 255)),
            };

            byte[] badMagic = BuildSyntheticHspl("NOPE", 1u, Vector3.zero, Vector3.one, splats);
            Assert.Throws<InvalidDataException>(() => SplatAsset.Load(badMagic));

            byte[] badVersion = BuildSyntheticHspl("HSPL", 2u, Vector3.zero, Vector3.one, splats);
            Assert.Throws<InvalidDataException>(() => SplatAsset.Load(badVersion));

            byte[] valid = BuildSyntheticHspl("HSPL", 1u, Vector3.zero, Vector3.one, splats);
            byte[] truncated = new byte[valid.Length - 4];
            Buffer.BlockCopy(valid, 0, truncated, 0, truncated.Length);
            Assert.Throws<InvalidDataException>(() => SplatAsset.Load(truncated));

            Assert.Throws<ArgumentNullException>(() => SplatAsset.Load((byte[])null));
        }
    }
}
