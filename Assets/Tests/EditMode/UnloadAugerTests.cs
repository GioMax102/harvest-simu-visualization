using HarvestSim.Visualization;
using NUnit.Framework;
using UnityEngine;

namespace HarvestSim.Tests
{
    /// <summary>El sinfín de descarga sale del lado del carro y, si el carro cambia de lado, se pliega y cambia.</summary>
    public sealed class UnloadAugerTests
    {
        GameObject vehicle;

        [TearDown]
        public void TearDown()
        {
            if (vehicle) Object.DestroyImmediate(vehicle);
        }

        UnloadAuger Build()
        {
            vehicle = new GameObject("cosechadora_prueba");
            var bounds = new Bounds(new Vector3(0f, 1.9f, 0f), new Vector3(4.2f, 3.8f, 9f));
            return UnloadAuger.Attach(vehicle.transform, bounds, null, null);
        }

        static float Side(UnloadAuger auger) => auger.transform.Find("Sinfin_Descarga").localScale.x;

        [Test]
        public void SpoutFollowsTheCartWhenItChangesSides()
        {
            var auger = Build();

            auger.SetUnloading(true, vehicle.transform.TransformPoint(new Vector3(6f, 0f, 0f)));
            auger.Settle();
            Assert.That(Side(auger), Is.EqualTo(-1f), "carro a la derecha: el armado se refleja");
            Assert.That(auger.Unfold01, Is.GreaterThan(.99f));

            // El carro pasa a la izquierda con el tubo desplegado: se pliega, cambia de lado y vuelve a desplegarse.
            auger.SetUnloading(true, vehicle.transform.TransformPoint(new Vector3(-6f, 0f, 0f)));
            Assert.That(Side(auger), Is.EqualTo(-1f), "no salta de lado mientras está desplegado");
            auger.Settle();
            Assert.That(Side(auger), Is.EqualTo(1f));
            Assert.That(auger.Unfold01, Is.GreaterThan(.99f));
        }

        [Test]
        public void SpoutAimsAtACartBehindTheCombine()
        {
            var auger = Build();
            var target = vehicle.transform.TransformPoint(new Vector3(-5f, 0f, -8f));
            auger.SetUnloading(true, target);
            auger.Settle();
            Vector3 toSpout = auger.Spout.position - vehicle.transform.position;
            Vector3 toCart = target - vehicle.transform.position;
            toSpout.y = toCart.y = 0f;
            Assert.That(Vector3.Angle(toSpout, toCart), Is.LessThan(35f), "el tubo gira hacia el carro de atrás");
        }

        [Test]
        public void CartStraightBehindSwingsTheSpoutBackNotForward()
        {
            var auger = Build();
            var target = vehicle.transform.TransformPoint(new Vector3(0f, 2.5f, -14.7f));
            auger.SetUnloading(true, target);
            auger.Settle();
            Vector3 toSpout = auger.Spout.position - vehicle.transform.position;
            Assert.That(Vector3.Dot(toSpout, vehicle.transform.forward), Is.LessThan(0f), "con el carro detrás, la boquilla queda hacia atrás");
        }

        [Test]
        public void CartRightBehindDoesNotFlipTheSpout()
        {
            var auger = Build();
            auger.SetUnloading(true, vehicle.transform.TransformPoint(new Vector3(-6f, 0f, 0f)));
            auger.Settle();
            auger.SetUnloading(true, vehicle.transform.TransformPoint(new Vector3(.3f, 0f, -9f)));
            auger.Settle();
            Assert.That(Side(auger), Is.EqualTo(1f));
            Assert.That(auger.Unfold01, Is.GreaterThan(.99f));
        }
    }
}
