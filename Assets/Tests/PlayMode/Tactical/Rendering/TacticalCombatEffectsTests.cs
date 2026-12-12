using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using Rebellion.Game.Combat;
using Rebellion.Game.Results;
using Rebellion.Game.ShipComponents;
using Rebellion.Game.Units;
using Rebellion.Gameplay;
using Rebellion.Tactical;
using Rebellion.Tactical.Rendering;
using Rebellion.UI.SceneUI.TacticalCombat;
using UnityEngine;
using UnityEngine.TestTools;
using Vector3N = System.Numerics.Vector3;

namespace Rebellion.Tests.Tactical.Rendering
{
    [TestFixture]
    public sealed class TacticalCombatEffectsTests
    {
        private GameObject _root;
        private TacticalCombatEffects _effects;
        private readonly Dictionary<CombatUnit, Vector3> _positions = new();

        /// <summary>
        /// Creates an isolated effects owner using the authored tactical shader.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _root = new GameObject("Effects test");
            _positions.Clear();
            _effects = new TacticalCombatEffects(
                _root.transform,
                Shader.Find("Rebellion/Tactical fighter"),
                100,
                GetPresentationPosition,
                shot => GetPresentationPosition(shot.Source)
            );
        }

        /// <summary>
        /// Releases effect meshes, materials, and their owner after each case.
        /// </summary>
        /// <returns>The deferred destruction sequence.</returns>
        [UnityTearDown]
        public IEnumerator TearDown()
        {
            _effects.Dispose();
            Object.Destroy(_root);
            yield return null;
        }

        [Test]
        public void Advance_Torpedo_RemainsVisibleUntilTwoSecondLifetimeExpires()
        {
            TacticalCombatShot shot = CreateShot(HardpointWeaponType.TorpedoLauncher);
            _effects.ShowShot(shot, 0);
            _effects.Advance(1.5f);
            Assert.AreEqual(1, _root.GetComponentsInChildren<MeshRenderer>().Length);
            _effects.Advance(0.51f);
            Assert.IsEmpty(_root.GetComponentsInChildren<MeshRenderer>());
        }

        [Test]
        public void ShowShot_ExpiredEffect_ReusesItsRendererAndGeometry()
        {
            TacticalCombatShot shot = CreateShot(HardpointWeaponType.LaserCannon);
            _effects.ShowShot(shot, 0);
            MeshRenderer first = _root.GetComponentInChildren<MeshRenderer>();
            _effects.Advance(1.01f);
            _effects.ShowShot(shot, 0);
            Assert.AreSame(first, _root.GetComponentInChildren<MeshRenderer>());
            Assert.AreEqual(1, _root.transform.childCount);
        }

        [TestCase(HardpointWeaponType.LaserCannon, 0, 1, 0, 0)]
        [TestCase(HardpointWeaponType.LaserCannon, 1, 0, 1, 0)]
        [TestCase(HardpointWeaponType.IonCannon, 0, 0, 0, 1)]
        [TestCase(HardpointWeaponType.TorpedoLauncher, 1, 1, 1, 1)]
        public void ShowShot_WeaponAndFaction_UsesSpecifiedBeamColor(
            HardpointWeaponType weapon,
            int faction,
            float red,
            float green,
            float blue
        )
        {
            _effects.ShowShot(CreateShot(weapon), faction);
            Assert.AreEqual(
                new Color(red, green, blue),
                _root.GetComponentInChildren<MeshRenderer>().sharedMaterial.color
            );
        }

        [Test]
        public void Advance_SeparateMountedWeapons_UseTheirOwnBurstIntervalsAndProjectileSettings()
        {
            TacticalWeaponArc arc = TacticalWeaponArc.Forward;
            TacticalCombatShot shot = CreateShot(
                HardpointWeaponType.LaserCannon,
                new Hardpoint
                {
                    Banks = new()
                    {
                        new()
                        {
                            BankID = "laser",
                            WeaponType = HardpointWeaponType.LaserCannon,
                            ShotsPerVolley = 3,
                            FireIntervalSeconds = 0.25f,
                            Projectile = new()
                            {
                                Speed = 8,
                                ColorHex = "#FF00FF",
                                Length = 0.9f,
                                Width = 0.01f,
                                LifetimeSeconds = 1.6f,
                            },
                        },
                    },
                },
                new Hardpoint
                {
                    Banks = new()
                    {
                        new()
                        {
                            BankID = "laser",
                            WeaponType = HardpointWeaponType.LaserCannon,
                            ShotsPerVolley = 2,
                            FireIntervalSeconds = 0.5f,
                        },
                    },
                }
            );
            _positions[shot.Target] = new Vector3(20, 0, 0);
            _effects.ShowShot(new(shot.Source, shot.Target, shot.Weapon, 6, arc, 0), 0);
            _effects.ShowShot(new(shot.Source, shot.Target, shot.Weapon, 4, arc, 1), 0);
            Assert.AreEqual(2, _root.GetComponentsInChildren<MeshRenderer>().Length);
            Transform beam = _root.transform.GetChild(0);
            MeshRenderer renderer = beam.GetComponentInChildren<MeshRenderer>();
            Assert.AreEqual(Color.magenta, renderer.sharedMaterial.color);
            Assert.That(renderer.transform.localScale.z, Is.EqualTo(0.9f));
            Assert.That(renderer.transform.localScale.x, Is.EqualTo(0.01f));
            Assert.AreEqual(
                MeshTopology.Triangles,
                renderer.GetComponent<MeshFilter>().sharedMesh.GetTopology(0)
            );
            Assert.AreEqual(
                MeshTopology.Lines,
                _root
                    .transform.GetChild(1)
                    .GetComponentInChildren<MeshFilter>()
                    .sharedMesh.GetTopology(0)
            );

            _effects.Advance(0.25f);
            Assert.AreEqual(Vector3.right * 2, beam.localPosition);
            Assert.AreEqual(3, _root.GetComponentsInChildren<MeshRenderer>().Length);
            _effects.Advance(0.25f);
            Assert.AreEqual(5, _root.GetComponentsInChildren<MeshRenderer>().Length);
            _effects.Advance(0.6f);
            Assert.IsTrue(beam.gameObject.activeSelf);
            _effects.Advance(0.51f);
            Assert.IsFalse(beam.gameObject.activeSelf);
        }

        [Test]
        public void Advance_IndividuallyTimedWeapon_RendersOnlyTheShotItReceives()
        {
            TacticalCombatShot template = CreateShot(
                HardpointWeaponType.LaserCannon,
                new Hardpoint
                {
                    Banks = new()
                    {
                        new()
                        {
                            BankID = "laser",
                            WeaponType = HardpointWeaponType.LaserCannon,
                            MinCooldownSeconds = 1,
                            ShotsPerVolley = 3,
                            FireIntervalSeconds = 0.25f,
                        },
                    },
                }
            );
            TacticalWeaponArc arc = TacticalWeaponArc.Forward;
            TacticalCombatShot shot = new(
                template.Source,
                template.Target,
                template.Weapon,
                2,
                arc,
                0
            );

            _effects.ShowShot(shot, 0);
            _effects.Advance(0.25f);

            Assert.AreEqual(1, _root.GetComponentsInChildren<MeshRenderer>().Length);
        }

        [Test]
        public void Advance_Superlaser_GrowsFromFixedEmitterTowardTarget()
        {
            TacticalCombatShot shot = CreateShot(HardpointWeaponType.Turbolaser);
            Vector3 origin = new(5, 0, 0);
            _effects.ShowSuperlaser(origin, shot.Target);
            _effects.Advance(0.5f);
            Transform beam = _root.transform.GetChild(0);
            Assert.AreEqual(origin, beam.localPosition);
            Assert.AreEqual(
                Vector3.Distance(origin, new Vector3(10, 0, 0)) * .5f,
                beam.GetChild(0).localScale.z
            );
        }

        [Test]
        public void ShowShot_TemporaryPresentationPose_UsesPresentedSourceAndMovingTarget()
        {
            TacticalCombatShot shot = CreateShot(HardpointWeaponType.LaserCannon);
            Vector3 origin = new(0, 4, 0);
            _positions[shot.Source] = origin;
            _positions[shot.Target] = new Vector3(10, 6, 20);

            _effects.ShowShot(shot, 0);
            Transform beam = _root.transform.GetChild(0);
            Assert.AreEqual(origin, beam.localPosition);
            _effects.Advance(.5f);
            Assert.AreEqual(new Vector3(5, 5, 10), beam.localPosition);
            _positions[shot.Target] = new Vector3(20, 9, 0);
            _effects.Advance(.1f);

            Assert.AreEqual(
                Vector3.LerpUnclamped(origin, _positions[shot.Target], .6f),
                beam.localPosition
            );
            Assert.AreEqual(Vector3N.Zero, shot.Source.Position);
            Assert.AreEqual(new Vector3N(10, 0, 0), shot.Target.Position);
        }

        [Test]
        public void Advance_SuperlaserPresentationPose_TracksRenderedTargetFromFixedEmitter()
        {
            TacticalCombatShot shot = CreateShot(HardpointWeaponType.Turbolaser);
            Vector3 origin = new(-3, 0, 2);
            _positions[shot.Target] = new Vector3(10, 8, 12);
            _effects.ShowSuperlaser(origin, shot.Target);

            _effects.Advance(.5f);

            Transform beam = _root.transform.GetChild(0);
            Assert.AreEqual(origin, beam.localPosition);
            Assert.AreEqual(
                Vector3.Distance(origin, _positions[shot.Target]) * .5f,
                beam.GetChild(0).localScale.z
            );
            Assert.AreEqual(new Vector3N(10, 0, 0), shot.Target.Position);
        }

        [Test]
        public void Advance_MovingSuperlaserTarget_RetainsMeasuredGrowthExtentAndTracksDirection()
        {
            TacticalCombatShot shot = CreateShot(HardpointWeaponType.Turbolaser);
            Vector3 origin = new(5, 0, 0);
            _positions[shot.Target] = new Vector3(5, 0, 10);
            _effects.ShowSuperlaser(origin, shot.Target);
            _effects.Advance(.25f);
            Transform beam = _root.transform.GetChild(0);
            Assert.That(beam.GetChild(0).localScale.z, Is.EqualTo(2.5f).Within(.0001f));
            _positions[shot.Target] = new Vector3(25, 0, 0);

            _effects.Advance(.25f);

            Assert.That(beam.GetChild(0).localScale.z, Is.EqualTo(5).Within(.0001f));
            Assert.That(Vector3.Dot(beam.forward, Vector3.right), Is.EqualTo(1).Within(.0001f));
            Assert.AreEqual(origin, beam.localPosition);
            Assert.AreEqual(new Vector3N(10, 0, 0), shot.Target.Position);
        }

        [Test]
        public void Advance_ZeroTimeSuperlaserFrame_MeasuresExtentOnFirstGrowthFrame()
        {
            TacticalCombatShot shot = CreateShot(HardpointWeaponType.Turbolaser);
            _positions[shot.Target] = new Vector3(0, 0, 10);
            _effects.ShowSuperlaser(Vector3.zero, shot.Target);
            _effects.Advance(0);
            _positions[shot.Target] = new Vector3(0, 0, 20);

            _effects.Advance(.25f);

            Transform beam = _root.transform.GetChild(0);
            Assert.That(beam.GetChild(0).localScale.z, Is.EqualTo(5).Within(.0001f));
        }

        [UnityTest]
        public IEnumerator Dispose_ActiveEffect_ReleasesOwnedMeshMaterialAndObjects()
        {
            _effects.ShowShot(CreateShot(HardpointWeaponType.Turbolaser), 1);
            MeshRenderer renderer = _root.GetComponentInChildren<MeshRenderer>();
            Material material = renderer.sharedMaterial;
            Mesh mesh = renderer.GetComponent<MeshFilter>().sharedMesh;
            _effects.Dispose();
            yield return null;
            Assert.IsTrue(material == null);
            Assert.IsTrue(mesh == null);
            Assert.AreEqual(0, _root.transform.childCount);
        }

        /// <summary>
        /// Creates a discharge between two separate campaign-backed ship captures.
        /// </summary>
        /// <param name="weapon">The effect's weapon category.</param>
        /// <param name="mounts">The weapon mounts installed before deployment.</param>
        /// <returns>A captured shot with a fixed ten-unit span.</returns>
        private static TacticalCombatShot CreateShot(
            HardpointWeaponType weapon,
            params Hardpoint[] mounts
        )
        {
            CapitalShip attacker = new CapitalShip
            {
                InstanceID = "source",
                MaxHullStrength = 100,
                CurrentHullStrength = 100,
            };
            attacker.Components.Hardpoints.AddRange(mounts);
            CombatUnit source = TacticalCombatDeployment.CreateUnit(
                attacker,
                CombatSide.Attacker,
                1
            );
            CombatUnit target = TacticalCombatDeployment.CreateUnit(
                new CapitalShip
                {
                    InstanceID = "target",
                    MaxHullStrength = 100,
                    CurrentHullStrength = 100,
                },
                CombatSide.Defender,
                1000001
            );
            target.Position = new Vector3N(10, 0, 0);
            return new TacticalCombatShot(source, target, weapon, 50);
        }

        /// <summary>
        /// Resolves explicit temporary poses while retaining ordinary fixture positions elsewhere.
        /// </summary>
        /// <param name="unit">The test participant.</param>
        /// <returns>The encounter-local rendering position.</returns>
        private Vector3 GetPresentationPosition(CombatUnit unit) =>
            _positions.TryGetValue(unit, out Vector3 position)
                ? position
                : new Vector3(unit.Position.X, unit.Position.Y, unit.Position.Z);
    }
}
