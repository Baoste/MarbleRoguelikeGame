using MarblesECS.PhysX;
using MarblesECS.Presentation;
using NUnit.Framework;
using UnityEngine;

namespace MarblesECS.Tests
{
    public sealed class BloodStainProjectionTests
    {
        private static readonly BoardLayoutProjection Area = new BoardLayoutProjection(8, 6, 9);

        [Test]
        public void ClipsBothSlopingEdgesAndTheEndsWithoutProjectingOutsideMotionOntoRails()
        {
            var a = new Vector3(2, .1f, -5);
            var b = new Vector3(2, .1f, 5);
            Assert.That(BloodStainSystem.ClipSweep(Area, .1f, ref a, ref b), Is.True);
            Assert.That(a.z, Is.EqualTo(-3.375f).Within(.00001f));
            Assert.That(b.z, Is.EqualTo(3.375f).Within(.00001f));

            a = new Vector3(5, .1f, 0);
            b = new Vector3(-6, .1f, 0);
            Assert.That(BloodStainSystem.ClipSweep(Area, .1f, ref a, ref b), Is.True);
            Assert.That(a.x, Is.EqualTo(4).Within(.00001f));
            Assert.That(b.x, Is.EqualTo(-4).Within(.00001f));

            a = new Vector3(1, .1f, 4);
            b = new Vector3(3, .1f, 4);
            Assert.That(BloodStainSystem.ClipSweep(Area, .1f, ref a, ref b), Is.False);
        }

        [Test]
        public void AirborneAndInvalidMotionIsIgnoredAndOnlyTheContactPartOfLandingIsUsed()
        {
            var a = new Vector3(1, .6f, 0);
            var b = new Vector3(0, .4f, 0);
            Assert.That(BloodStainSystem.ClipSweep(Area, .1f, ref a, ref b), Is.False);
            b.y = .1f;
            Assert.That(BloodStainSystem.ClipSweep(Area, .1f, ref a, ref b), Is.True);
            Assert.That(a.x, Is.InRange(.01f, .2f));
            a = new Vector3(1, -.01f, 0);
            b.y = -.1f;
            Assert.That(BloodStainSystem.ClipSweep(Area, .1f, ref a, ref b), Is.False);
            b.y = float.NaN;
            Assert.That(BloodStainSystem.ClipSweep(Area, .1f, ref a, ref b), Is.False);
        }
    }
}
