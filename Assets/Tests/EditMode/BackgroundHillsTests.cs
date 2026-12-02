using HarvestSim.Visualization;
using NUnit.Framework;
using UnityEngine;

namespace HarvestSim.Tests
{
    /// <summary>Pruebas EditMode para la máscara de aplanado de <see cref="BackgroundHills"/>.</summary>
    public sealed class BackgroundHillsTests
    {
        static readonly Rect FieldRect = Rect.MinMaxRect(-120f, -80f, 120f, 80f);
        const float FlatMargin = 60f;
        const float Falloff = 220f;

        [Test]
        public void MaskIsZeroInsideFieldAndFlatMargin()
        {
            // Centro, esquinas y borde del campo.
            Assert.That(BackgroundHills.Mask(Vector2.zero, FieldRect, FlatMargin, Falloff), Is.EqualTo(0f));
            Assert.That(BackgroundHills.Mask(new Vector2(-120f, -80f), FieldRect, FlatMargin, Falloff), Is.EqualTo(0f));
            Assert.That(BackgroundHills.Mask(new Vector2(120f, 80f), FieldRect, FlatMargin, Falloff), Is.EqualTo(0f));

            // Puntos dentro del margen plano (incluyendo el límite exacto del margen).
            Assert.That(BackgroundHills.Mask(new Vector2(150f, 0f), FieldRect, FlatMargin, Falloff), Is.EqualTo(0f));
            Assert.That(BackgroundHills.Mask(new Vector2(180f, 0f), FieldRect, FlatMargin, Falloff), Is.EqualTo(0f));
            Assert.That(BackgroundHills.Mask(new Vector2(0f, -140f), FieldRect, FlatMargin, Falloff), Is.EqualTo(0f));
            Assert.That(BackgroundHills.Mask(new Vector2(-180f, 140f), FieldRect, FlatMargin, Falloff), Is.EqualTo(0f));
        }

        [Test]
        public void MaskIsOneFarFromField()
        {
            float farX = FieldRect.xMax + FlatMargin + Falloff;
            float farZ = FieldRect.yMax + FlatMargin + Falloff;

            Assert.That(BackgroundHills.Mask(new Vector2(farX, 0f), FieldRect, FlatMargin, Falloff), Is.EqualTo(1f).Within(1e-6f));
            Assert.That(BackgroundHills.Mask(new Vector2(farX + 500f, 0f), FieldRect, FlatMargin, Falloff), Is.EqualTo(1f).Within(1e-6f));
            Assert.That(BackgroundHills.Mask(new Vector2(0f, -(FieldRect.yMax + FlatMargin + Falloff + 300f)), FieldRect, FlatMargin, Falloff), Is.EqualTo(1f).Within(1e-6f));
            Assert.That(BackgroundHills.Mask(new Vector2(farX, farZ), FieldRect, FlatMargin, Falloff), Is.EqualTo(1f).Within(1e-6f));
        }

        [Test]
        public void MaskIsStrictlyMonotonicAcrossFalloffBand()
        {
            const int samples = 32;
            float startX = FieldRect.xMax + FlatMargin;

            // Banda cardinal hacia +X.
            float prev = BackgroundHills.Mask(new Vector2(startX, 0f), FieldRect, FlatMargin, Falloff);
            Assert.That(prev, Is.EqualTo(0f));

            for (int i = 1; i <= samples; i++)
            {
                float frac = (float)i / samples;
                float x = startX + frac * Falloff;
                float curr = BackgroundHills.Mask(new Vector2(x, 0f), FieldRect, FlatMargin, Falloff);

                Assert.That(curr, Is.GreaterThan(prev), $"Debe crecer estrictamente en paso {i} (x={x}).");
                Assert.That(curr, Is.InRange(0f, 1f));
                prev = curr;
            }
            Assert.That(prev, Is.EqualTo(1f).Within(1e-6f));

            // Banda diagonal desde la esquina exterior del margen.
            Vector2 corner = new Vector2(FieldRect.xMax + FlatMargin, FieldRect.yMax + FlatMargin);
            Vector2 diagDir = new Vector2(1f, 1f).normalized;
            float prevDiag = BackgroundHills.Mask(corner, FieldRect, FlatMargin, Falloff);
            Assert.That(prevDiag, Is.EqualTo(0f));

            for (int i = 1; i <= samples; i++)
            {
                float frac = (float)i / samples;
                Vector2 p = corner + diagDir * (frac * Falloff);
                float currDiag = BackgroundHills.Mask(p, FieldRect, FlatMargin, Falloff);

                Assert.That(currDiag, Is.GreaterThan(prevDiag), $"Debe crecer estrictamente en diagonal paso {i}.");
                prevDiag = currDiag;
            }
            Assert.That(prevDiag, Is.EqualTo(1f).Within(1e-6f));

            // En el punto medio de la banda (t=0.5), h(0.5) = 3(0.25) - 2(0.125) = 0.5.
            float mid = BackgroundHills.Mask(new Vector2(startX + Falloff * 0.5f, 0f), FieldRect, FlatMargin, Falloff);
            Assert.That(mid, Is.EqualTo(0.5f).Within(1e-6f));
        }

        [Test]
        public void MaskHandlesZeroFalloffCleanly()
        {
            Assert.That(BackgroundHills.Mask(new Vector2(FieldRect.xMax + FlatMargin, 0f), FieldRect, FlatMargin, 0f), Is.EqualTo(0f));
            Assert.That(BackgroundHills.Mask(new Vector2(FieldRect.xMax + FlatMargin + 0.1f, 0f), FieldRect, FlatMargin, 0f), Is.EqualTo(1f));
        }
    }
}
