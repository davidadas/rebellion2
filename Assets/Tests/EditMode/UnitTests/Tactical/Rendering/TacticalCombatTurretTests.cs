using NUnit.Framework;
using Rebellion.Game.ShipComponents;
using Rebellion.Tactical.Rendering;
using UnityEngine;

namespace Rebellion.Tests.Tactical.Rendering
{
    public sealed class TacticalCombatTurretTests
    {
        private GameObject _root;

        /// <summary>
        /// Creates the test hierarchy for turret motion and muzzle positions.
        /// </summary>
        [SetUp]
        public void SetUp() => _root = new GameObject("Ship");

        /// <summary>
        /// Releases the test model hierarchy.
        /// </summary>
        [TearDown]
        public void TearDown() => Object.DestroyImmediate(_root);

        [Test]
        public void Advance_TrackingATarget_TurnsBothPivotsAndUsesMovingMuzzles()
        {
            Transform yaw = Child(_root.transform, "Mount", Vector3.zero);
            Transform pitch = Child(yaw, "Barrel", Vector3.zero);
            Transform left = Child(pitch, "Left", new Vector3(-1, 0, 2));
            Transform right = Child(pitch, "Right", new Vector3(1, 0, 2));
            var turret = new TacticalCombatTurret(CreateMount(), 1);
            turret.BindModel(0, _root.transform);

            Vector3 target = new(10, 10, 10);
            Vector3 leftRest = left.position;
            turret.Advance(0, target, 1f);
            Assert.That(
                Quaternion.Angle(yaw.localRotation, Quaternion.identity),
                Is.EqualTo(30).Within(0.1f)
            );
            Assert.That(
                Quaternion.Angle(pitch.localRotation, Quaternion.identity),
                Is.EqualTo(20).Within(0.1f)
            );
            turret.Advance(0, target, 2f);
            Assert.That(Vector3.Angle(left.forward, target), Is.LessThan(0.1f));

            Assert.That(turret.TryTakeMuzzle(0, out Vector3 first), Is.True);
            Assert.That(first, Is.EqualTo(left.position));
            Assert.That(Vector3.Distance(first, leftRest), Is.GreaterThan(0.1f));
            Assert.That(turret.TryTakeMuzzle(0, out Vector3 second), Is.True);
            Assert.That(second, Is.EqualTo(right.position));
            Assert.That(turret.TryTakeMuzzle(0, out Vector3 next), Is.True);
            Assert.That(next, Is.EqualTo(left.position));
        }

        [Test]
        public void Advance_TargetLost_RespectsCoverageAndReturnsToRestAfterTheAuthoredWait()
        {
            Transform yaw = Child(_root.transform, "Mount", Vector3.zero);
            Child(yaw, "Barrel", Vector3.zero);
            Hardpoint mount = CreateMount();
            mount.Targeting = new TurretTargeting
            {
                BaseFovDegrees = 60f,
                IdleResetDelaySeconds = 1f,
            };
            var turret = new TacticalCombatTurret(mount, 1);
            turret.BindModel(0, _root.transform);

            turret.Advance(0, Vector3.right * 10f, 3f);
            Assert.That(
                Quaternion.Angle(yaw.localRotation, Quaternion.identity),
                Is.EqualTo(30).Within(0.1f)
            );
            Quaternion tracking = yaw.localRotation;
            turret.Advance(0, null, 0.5f);
            Assert.That(yaw.localRotation, Is.EqualTo(tracking));
            turret.Advance(0, null, 1f);
            Assert.That(
                Quaternion.Angle(yaw.localRotation, Quaternion.identity),
                Is.LessThan(0.1f)
            );
        }

        /// <summary>
        /// Creates the authored turret used by the rendering tests.
        /// </summary>
        /// <returns>The test hardpoint.</returns>
        private static Hardpoint CreateMount() =>
            new()
            {
                ModelNodePath = "Mount",
                YawPivot = new TurretPivot { ModelNodePath = "Mount", SpeedDegreesPerSecond = 30f },
                PitchPivot = new TurretPivot
                {
                    ModelNodePath = "Mount/Barrel",
                    SpeedDegreesPerSecond = 20f,
                },
                Muzzles = new() { "Barrel/Left", "Barrel/Right" },
            };

        /// <summary>
        /// Adds a named node to the test model.
        /// </summary>
        /// <param name="parent">The test node parent.</param>
        /// <param name="name">The authored node name.</param>
        /// <param name="position">The local position.</param>
        /// <returns>The new transform.</returns>
        private static Transform Child(Transform parent, string name, Vector3 position)
        {
            Transform child = new GameObject(name).transform;
            child.SetParent(parent, false);
            child.localPosition = position;
            return child;
        }
    }
}
