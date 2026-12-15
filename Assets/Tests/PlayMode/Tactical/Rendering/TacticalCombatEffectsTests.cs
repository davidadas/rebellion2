using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using Rebellion.Content;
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
        private string _effectFolder;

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
            if (_effectFolder != null)
            {
                Directory.Delete(_effectFolder, true);
                _effectFolder = null;
            }
        }

        [TestCase(true, 0.25f, 4)]
        [TestCase(false, 0.25f, 4)]
        [TestCase(true, 0f, 4)]
        [TestCase(false, 0f, 1)]
        public void ShowVolley_TimedAndBatteryBanks_MatchCombatTimingAndMuzzleOrder(
            bool timed,
            float interval,
            int shotCount
        )
        {
            WeaponBank bank = new()
            {
                WeaponType = HardpointWeaponType.LaserCannon,
                FireIntervalSeconds = interval,
                RandomCooldownSeconds = timed ? new CooldownRange { Min = 1 } : null,
                FiringSequence = new()
                {
                    new()
                    {
                        Muzzles = new() { "Bottom", "Top" },
                    },
                    new()
                    {
                        Muzzles = new() { "Bottom", "Top" },
                    },
                },
            };
            Assert.That(bank.UsesTimedFire, Is.EqualTo(timed));
            Transform top = new GameObject("Top").transform;
            top.SetParent(_root.transform, false);
            top.localPosition = Vector3.up;
            Transform bottom = new GameObject("Bottom").transform;
            bottom.SetParent(_root.transform, false);
            bottom.localPosition = Vector3.down;
            Hardpoint mount = new()
            {
                Muzzles = new() { "Top", "Missing", "Bottom" },
            };
            Transform[] muzzles = TacticalCombatEffects.ResolveMuzzles(mount, _root.transform);
            Assert.That(muzzles, Is.EqualTo(new[] { top, bottom }));

            List<Vector3> positions = new();
            _effects.ShowVolley(
                bank,
                shot =>
                {
                    Vector3 position = muzzles[shot % muzzles.Length].position;
                    positions.Add(position);
                    return position;
                },
                Vector3.forward * 5,
                0
            );
            Assert.That(positions, Is.EqualTo(new[] { Vector3.up }));
            Assert.That(_root.GetComponentsInChildren<MeshRenderer>(), Has.Length.EqualTo(1));

            float spacing = interval > 0 ? interval : 0.001f;
            float elapsed = 0;
            for (int shot = 1; shot < shotCount; shot++)
            {
                float before = (shot - 0.25f) * spacing;
                _effects.Advance(before - elapsed);
                Assert.That(positions, Has.Count.EqualTo(shot));

                elapsed = (shot + 0.25f) * spacing;
                _effects.Advance(elapsed - before);
                Assert.That(positions, Has.Count.EqualTo(shot + 1));
                Assert.That(positions[shot], Is.EqualTo(muzzles[shot % muzzles.Length].position));
            }

            _effects.Advance(0.5f);
            Assert.That(positions, Has.Count.EqualTo(shotCount));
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
            ShowBeam(origin, shot.Target);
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
            ShowBeam(origin, shot.Target);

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
        public void Advance_MovingSuperlaserTarget_ReachesTheCurrentPositionOnImpact()
        {
            TacticalCombatShot shot = CreateShot(HardpointWeaponType.Turbolaser);
            Vector3 origin = new(5, 0, 0);
            _positions[shot.Target] = new Vector3(5, 0, 10);
            ShowBeam(origin, shot.Target);
            _effects.Advance(.25f);
            Transform beam = _root.transform.GetChild(0);
            Assert.That(beam.GetChild(0).localScale.z, Is.EqualTo(2.5f).Within(.0001f));
            _positions[shot.Target] = new Vector3(25, 0, 0);

            _effects.Advance(.25f);

            Assert.That(beam.GetChild(0).localScale.z, Is.EqualTo(10).Within(.0001f));
            Assert.That(Vector3.Dot(beam.forward, Vector3.right), Is.EqualTo(1).Within(.0001f));
            Assert.AreEqual(origin, beam.localPosition);
            Assert.AreEqual(new Vector3N(10, 0, 0), shot.Target.Position);
            _effects.Advance(.5f);
            Assert.That(beam.GetChild(0).localScale.z, Is.EqualTo(20).Within(.0001f));
        }

        [Test]
        public void Advance_ZeroTimeSuperlaserFrame_MeasuresExtentOnFirstGrowthFrame()
        {
            TacticalCombatShot shot = CreateShot(HardpointWeaponType.Turbolaser);
            _positions[shot.Target] = new Vector3(0, 0, 10);
            ShowBeam(Vector3.zero, shot.Target);
            _effects.Advance(0);
            _positions[shot.Target] = new Vector3(0, 0, 20);

            _effects.Advance(.25f);

            Transform beam = _root.transform.GetChild(0);
            Assert.That(beam.GetChild(0).localScale.z, Is.EqualTo(5).Within(.0001f));
        }

        /// <summary>
        /// Displays the configured beam independently of the muzzle asset.
        /// </summary>
        /// <param name="origin">The firing point.</param>
        /// <param name="target">The live target.</param>
        private void ShowBeam(Vector3 origin, CombatUnit target) =>
            _effects.ShowBeam(
                () => origin,
                target,
                new BeamEffect { ColorHex = "#34AA78", Width = 0.08f },
                TacticalCombatSession.SuperlaserTravelSeconds,
                camera: null,
                muzzleScale: 1
            );

        [UnityTest]
        public IEnumerator ShowBeam_SpriteFiringEffect_FollowsTheMuzzleAndPlaysItsFrames()
        {
            string folder = CreateEffectFolder();
            using ContentAssets assets = new(new ContentFileResolver(folder, folder));
            using ContentModelCache models = new(assets);
            var texture = new Texture2D(1, 1);
            texture.SetPixel(0, 0, Color.white);
            texture.Apply();
            File.WriteAllBytes(Path.Combine(folder, "flash-1.png"), texture.EncodeToPNG());
            texture.SetPixel(0, 0, Color.green);
            texture.Apply();
            File.WriteAllBytes(Path.Combine(folder, "flash-2.png"), texture.EncodeToPNG());
            Object.Destroy(texture);
            var preparing = _effects.PrepareFiringEffectAsync(
                new CombatEffect
                {
                    FramePaths = new() { "Pack/flash-1", "Pack/flash-2" },
                    DurationSeconds = 0.4f,
                },
                assets,
                models,
                default
            );
            while (!preparing.IsCompleted)
                yield return null;
            preparing.GetAwaiter().GetResult();
            var camera = new GameObject("Effect camera", typeof(Camera)).GetComponent<Camera>();
            camera.transform.SetParent(_root.transform, false);
            camera.enabled = false;
            camera.transform.rotation = Quaternion.Euler(10, 20, 0);
            CombatUnit target = CreateShot(HardpointWeaponType.Turbolaser).Target;
            Vector3 muzzlePosition = new(1, 2, 3);
            _effects.ShowBeam(() => muzzlePosition, target, null, 1, camera, 1);
            MeshRenderer flash = _root
                .GetComponentsInChildren<MeshRenderer>()
                .Single(renderer => renderer.name == "Muzzle flash");
            Assert.That(
                flash.sharedMaterial.mainTexture,
                Is.SameAs(assets.GetTexture("Pack/flash-1"))
            );

            muzzlePosition += Vector3.up;
            _effects.Advance(0.3f);
            Assert.That(flash.transform.position, Is.EqualTo(muzzlePosition));
            Assert.That(
                Mathf.Abs(Quaternion.Dot(flash.transform.rotation, camera.transform.rotation)),
                Is.EqualTo(1).Within(0.00001f)
            );
            Assert.That(
                flash.sharedMaterial.mainTexture,
                Is.SameAs(assets.GetTexture("Pack/flash-2"))
            );
            _effects.Advance(0.2f);
            yield return null;
            Assert.IsTrue(flash == null);
            Assert.That(_root.GetComponentsInChildren<MeshRenderer>(), Has.Length.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator ShowBeam_ModelFiringEffect_PlaysTheEmbeddedClipAndExpiresIndependently()
        {
            string folder = CreateEffectFolder();
            using ContentAssets assets = new(new ContentFileResolver(folder, folder));
            using ContentModelCache models = new(assets);
            WriteAnimatedMuzzle(Path.Combine(folder, "muzzle.glb"));
            var preparing = _effects.PrepareFiringEffectAsync(
                new CombatEffect { ModelPath = "Pack/muzzle", DurationSeconds = 0.5f },
                assets,
                models,
                default
            );
            while (!preparing.IsCompleted)
                yield return null;
            preparing.GetAwaiter().GetResult();

            CombatUnit target = CreateShot(HardpointWeaponType.Turbolaser).Target;
            _effects.ShowBeam(() => Vector3.up, target, null, 0.25f, null, 1);
            var player = _root.GetComponentInChildren<Animation>();
            Assert.That(player, Is.Not.Null);
            Assert.That(player.IsPlaying("Muzzle"), Is.True);
            _effects.Advance(0.3f);
            Assert.That(_root.GetComponentInChildren<MeshRenderer>().enabled, Is.False);
            Assert.That(player.gameObject.activeInHierarchy, Is.True);
            _effects.Advance(0.25f);
            yield return null;
            Assert.IsTrue(player == null);
        }

        /// <summary>
        /// Creates an isolated pack for the authored muzzle effect.
        /// </summary>
        /// <returns>The temporary pack directory.</returns>
        private string CreateEffectFolder()
        {
            _effectFolder = Path.Combine(
                Path.GetTempPath(),
                "muzzle-effect-" + System.Guid.NewGuid()
            );
            Directory.CreateDirectory(_effectFolder);
            return _effectFolder;
        }

        /// <summary>
        /// Writes a GLB with one animated transform and no external resources.
        /// </summary>
        /// <param name="path">The standalone model file.</param>
        private static void WriteAnimatedMuzzle(string path)
        {
            const string description =
                "{\"asset\":{\"version\":\"2.0\"},\"scene\":0,\"scenes\":[{\"nodes\":[0]}],"
                + "\"nodes\":[{\"name\":\"muzzle-origin\"}],\"buffers\":[{\"byteLength\":32}],"
                + "\"bufferViews\":[{\"buffer\":0,\"byteLength\":8},{\"buffer\":0,\"byteOffset\":8,\"byteLength\":24}],"
                + "\"accessors\":[{\"bufferView\":0,\"componentType\":5126,\"count\":2,\"type\":\"SCALAR\",\"min\":[0],\"max\":[1]},"
                + "{\"bufferView\":1,\"componentType\":5126,\"count\":2,\"type\":\"VEC3\"}],"
                + "\"animations\":[{\"name\":\"Muzzle\",\"samplers\":[{\"input\":0,\"output\":1}],"
                + "\"channels\":[{\"sampler\":0,\"target\":{\"node\":0,\"path\":\"translation\"}}]}]}";
            byte[] json = Encoding.UTF8.GetBytes(
                description.PadRight((description.Length + 3) & ~3)
            );
            using BinaryWriter writer = new(File.Create(path));
            writer.Write(0x46546c67);
            writer.Write(2);
            writer.Write(28 + json.Length + 32);
            writer.Write(json.Length);
            writer.Write(0x4e4f534a);
            writer.Write(json);
            writer.Write(32);
            writer.Write(0x004e4942);
            foreach (float value in new[] { 0f, 1f, 0f, 0f, 0f, 0f, 0f, 1f })
                writer.Write(value);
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
