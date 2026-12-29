using NUnit.Framework;
using Rebellion.Game.Combat;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.Gameplay;
using Rebellion.Tactical;
using Rebellion.Tactical.Rendering;
using Rebellion.UI.SceneUI.TacticalCombat;
using UnityEngine;

namespace Rebellion.Tests.Tactical.Rendering
{
    [TestFixture]
    public sealed class TacticalCombatMeshPickerTests
    {
        private GameObject root;
        private Mesh mesh;
        private TacticalCombatMeshPicker picker;

        /// <summary>
        /// Creates one shared triangle mesh and an isolated picker for each scenario.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            root = new GameObject("Picker test");
            mesh = new Mesh
            {
                vertices = new[]
                {
                    new Vector3(-1, -1, 0),
                    new Vector3(1, -1, 0),
                    new Vector3(0, 1, 0),
                },
                triangles = new[] { 0, 1, 2 },
            };
            mesh.RecalculateBounds();
            picker = new TacticalCombatMeshPicker();
        }

        /// <summary>
        /// Releases the test hierarchy and shared mesh.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            picker.Dispose();
            Object.DestroyImmediate(root);
            Object.DestroyImmediate(mesh);
        }

        [Test]
        public void Pick_MorphedSurface_UsesTheDisplayedVertices()
        {
            CombatUnit expected = AddUnit("morph", 5);
            GameObject model = root.transform.GetChild(0).gameObject;
            Object.DestroyImmediate(model.GetComponent<MeshFilter>());
            Object.DestroyImmediate(model.GetComponent<MeshRenderer>());
            mesh.AddBlendShapeFrame(
                "Shift",
                100f,
                new[] { Vector3.right * 3, Vector3.right * 3, Vector3.right * 3 },
                new Vector3[3],
                new Vector3[3]
            );
            var renderer = model.AddComponent<SkinnedMeshRenderer>();
            renderer.sharedMesh = mesh;
            renderer.localBounds = new Bounds(new Vector3(1.5f, 0, 0), new Vector3(5, 2, 1));
            renderer.SetBlendShapeWeight(0, 100);
            picker = new TacticalCombatMeshPicker();
            picker.Register(model, expected);
            float distance = 100;

            CombatUnit selected = picker.Pick(
                new Ray(Vector3.right * 3, Vector3.forward),
                ref distance
            );

            Assert.That(selected, Is.SameAs(expected));
        }

        [Test]
        public void Pick_OverlappingUnits_SelectsNearestVisibleFace()
        {
            AddUnit("far", 10);
            CombatUnit expected = AddUnit("near", 5);
            float distance = 100;

            CombatUnit actual = picker.Pick(new Ray(Vector3.zero, Vector3.forward), ref distance);

            Assert.AreSame(expected, actual);
            Assert.That(distance, Is.EqualTo(5).Within(0.001f));
        }

        [Test]
        public void Pick_OutsideTriangle_ReturnsNoUnit()
        {
            AddUnit("unit", 5);
            float distance = 100;

            CombatUnit actual = picker.Pick(
                new Ray(new Vector3(.9f, .9f, 0), Vector3.forward),
                ref distance
            );

            Assert.IsNull(actual);
        }

        [Test]
        public void Pick_HiddenDetail_IgnoresInactiveGeometry()
        {
            AddUnit("hidden", 3);
            root.transform.GetChild(0).gameObject.SetActive(false);
            CombatUnit expected = AddUnit("visible", 5);
            float distance = 100;

            CombatUnit actual = picker.Pick(new Ray(Vector3.zero, Vector3.forward), ref distance);

            Assert.AreSame(expected, actual);
        }

        [TestCase(0.05f, true)]
        [TestCase(0.95f, false)]
        public void Pick_NativeDetail_TestOnlyTheCameraSelectedMeshes(
            float transitionHeight,
            bool hitsNear
        )
        {
            CombatUnit unit = AddUnit("ship", 5);
            Transform near = root.transform.GetChild(0);
            var far = new GameObject("Far", typeof(MeshFilter), typeof(MeshRenderer));
            far.transform.SetParent(root.transform, false);
            far.transform.localPosition = new Vector3(5, 0, 5);
            far.GetComponent<MeshFilter>().sharedMesh = mesh;
            LODGroup group = root.AddComponent<LODGroup>();
            group.SetLODs(
                new[]
                {
                    new LOD(transitionHeight, new[] { near.GetComponent<MeshRenderer>() }),
                    new LOD(0f, new[] { far.GetComponent<MeshRenderer>() }),
                }
            );
            group.size = 1f;
            group.localReferencePoint = near.localPosition;
            Camera camera = new GameObject("Picker camera", typeof(Camera)).GetComponent<Camera>();
            camera.transform.SetParent(root.transform, false);
            float bias = QualitySettings.lodBias;
            int maximum = QualitySettings.maximumLODLevel;
            try
            {
                QualitySettings.lodBias = 1f;
                QualitySettings.maximumLODLevel = 0;
                picker = new TacticalCombatMeshPicker();
                picker.Register(root, unit);
                float distance = 100f;
                CombatUnit picked = picker.Pick(
                    new Ray(Vector3.zero, Vector3.forward),
                    ref distance,
                    camera
                );

                Assert.That(picked, Is.SameAs(hitsNear ? unit : null));
            }
            finally
            {
                QualitySettings.lodBias = bias;
                QualitySettings.maximumLODLevel = maximum;
            }
        }

        [TestCase(CombatUnitStatus.PreparingHyperspace)]
        [TestCase(CombatUnitStatus.EnteringHyperspace)]
        [TestCase(CombatUnitStatus.AwaitingWithdrawal)]
        [TestCase(CombatUnitStatus.Withdrawn)]
        [TestCase(CombatUnitStatus.Destroyed)]
        public void Pick_VisibleMesh_DisregardsParticipantStatus(CombatUnitStatus status)
        {
            CombatUnit expected = AddUnit("near", 3);
            expected.Status = status;
            AddUnit("far", 5);
            float distance = 100;

            CombatUnit actual = picker.Pick(new Ray(Vector3.zero, Vector3.forward), ref distance);

            Assert.AreSame(expected, actual);
        }

        [Test]
        public void Pick_VisibleMeshWithZeroHull_LeavesEligibilityToSelectionOwner()
        {
            CombatUnit expected = AddUnit("zero hull", 3, 0);
            AddUnit("far", 5);
            float distance = 100;

            CombatUnit actual = picker.Pick(new Ray(Vector3.zero, Vector3.forward), ref distance);

            Assert.AreSame(expected, actual);
        }

        [Test]
        public void Pick_DisabledRenderer_IgnoresDetachedPresentation()
        {
            AddUnit("disabled", 3);
            root.transform.GetChild(0).GetComponent<MeshRenderer>().enabled = false;
            CombatUnit expected = AddUnit("visible", 5);
            float distance = 100;

            CombatUnit actual = picker.Pick(new Ray(Vector3.zero, Vector3.forward), ref distance);

            Assert.AreSame(expected, actual);
        }

        [Test]
        public void Pick_ScaledHierarchy_PreservesWorldRayDistance()
        {
            AddUnit("scaled", 5);
            root.transform.localScale = Vector3.one * 2;
            float distance = 100;

            CombatUnit actual = picker.Pick(new Ray(Vector3.zero, Vector3.forward), ref distance);

            Assert.IsNotNull(actual);
            Assert.That(distance, Is.EqualTo(10).Within(0.001f));
        }

        /// <summary>
        /// Registers one live participant and a triangle at a known camera distance.
        /// </summary>
        /// <param name="id">The participant identifier.</param>
        /// <param name="depth">The triangle's local forward distance.</param>
        /// <param name="currentHull">The unit's current hull pool.</param>
        /// <returns>The associated participant.</returns>
        private CombatUnit AddUnit(string id, float depth, int currentHull = 100)
        {
            CombatUnit unit = TacticalCombatDeployment.CreateUnit(
                new CapitalShip
                {
                    InstanceID = id,
                    MaxHullStrength = 100,
                    CurrentHullStrength = currentHull,
                },
                CombatSide.Attacker,
                root.transform.childCount
            );
            GameObject visual = new GameObject(id, typeof(MeshFilter), typeof(MeshRenderer));
            visual.transform.SetParent(root.transform, false);
            visual.transform.localPosition = new Vector3(0, 0, depth);
            visual.GetComponent<MeshFilter>().sharedMesh = mesh;
            picker.Register(visual, unit);
            return unit;
        }
    }
}
