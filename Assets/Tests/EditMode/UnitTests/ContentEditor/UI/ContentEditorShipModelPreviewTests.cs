using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using NUnit.Framework;
using Rebellion.Content;
using Rebellion.Game.ShipComponents;
using Rebellion.Game.Units;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using ShipPosition = System.Numerics.Vector3;

namespace Rebellion.Tests.ContentEditor.UI
{
    [TestFixture]
    public sealed class ContentEditorShipModelPreviewTests
    {
        [Test]
        public void FiringArcs_DraggingOneRegion_PreviewsAndCommitsOnlyThatRegion()
        {
            GameObject panel = new("Firing arcs", typeof(ContentEditorFiringArc));
            try
            {
                var editor = panel.GetComponent<ContentEditorFiringArc>();
                FiringArcSector low = new()
                {
                    MinElevationDegrees = -45,
                    MaxElevationDegrees = -10,
                };
                FiringArcSector high = new()
                {
                    StartDegrees = 348.125f,
                    SweepDegrees = 40.75f,
                    MinElevationDegrees = 10.5f,
                    MaxElevationDegrees = 60,
                };
                FiringArcSector changed = new()
                {
                    StartDegrees = high.StartDegrees,
                    SweepDegrees = high.SweepDegrees,
                    MinElevationDegrees = high.MinElevationDegrees,
                    MaxElevationDegrees = 70,
                };
                IReadOnlyList<FiringArcSector> shown = null;
                IReadOnlyList<FiringArcSector> saved = null;
                editor.Bind(
                    new Hardpoint
                    {
                        FiringArcs = new() { low, high },
                    },
                    true,
                    arcs =>
                    {
                        saved = arcs;
                        return true;
                    },
                    (arcs, _) => shown = arcs
                );
                editor.SelectRegion(1);
                editor.EditFromModel(changed, complete: false);
                Assert.That(shown, Is.EqualTo(new[] { low, changed }));
                Assert.IsNull(saved);
                editor.EditFromModel(changed, complete: true);
                Assert.That(saved, Is.EqualTo(new[] { low, changed }));
                Assert.That(high.MaxElevationDegrees, Is.EqualTo(60));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(panel);
            }
        }

        [Test]
        public void FiringArcs_SelectingStockCoverage_KeepsThePackClean()
        {
            GameObject panel = new("Firing arcs", typeof(ContentEditorFiringArc));
            try
            {
                var editor = panel.GetComponent<ContentEditorFiringArc>();
                int writes = 0;
                editor.Bind(
                    new Hardpoint(),
                    true,
                    _ =>
                    {
                        writes++;
                        return true;
                    },
                    (_, _) => { }
                );
                editor.SelectRegion(0);
                editor.EditFromModel(null, complete: true);
                Assert.Zero(writes);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(panel);
            }
        }

        [Test]
        public async Task PreviewWeapon_WhenCameraIsUnavailable_ReportsTheSetupFailureAsync()
        {
            string folder = Path.Combine(Path.GetTempPath(), "model-preview-" + Guid.NewGuid());
            Directory.CreateDirectory(folder);
            GameObject rig = new("Preview rig");
            try
            {
                WriteTriangle(Path.Combine(folder, "ship.glb"));
                using ContentAssets assets = new(new ContentFileResolver(folder, folder));
                Camera camera = new GameObject(
                    "Preview camera",
                    typeof(Camera)
                ).GetComponent<Camera>();
                camera.transform.SetParent(rig.transform, false);
                GameObject viewport = new("Viewport", typeof(RawImage));
                viewport.transform.SetParent(rig.transform, false);
                var preview = viewport.AddComponent<ContentEditorShipModelPreview>();
                using SerializedObject serialized = new(preview);
                SerializedProperty cameraProperty = serialized.FindProperty("camera");
                cameraProperty.objectReferenceValue = camera;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                await ShowAsync(preview, assets, "Pack/ship");

                cameraProperty.objectReferenceValue = null;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                string error = null;

                await preview.PreviewWeaponAsync(
                    new Superlaser(),
                    0,
                    _ => { },
                    message => error = message
                );

                Assert.That(error, Does.StartWith("Weapon preview could not play."));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rig);
                Directory.Delete(folder, true);
            }
        }

        [Test]
        public async Task Show_BlankSpritePaths_CompletesTheEmptyPreviewAsync()
        {
            GameObject viewport = new("Preview", typeof(RawImage));
            using ContentAssets assets = new(
                new ContentFileResolver(Path.GetTempPath(), Path.GetTempPath())
            );
            try
            {
                var preview = viewport.AddComponent<ContentEditorShipModelPreview>();
                var level = new LevelOfDetail { SpritePaths = new() { " " } };
                var model = new ShipModel { LevelOfDetails = new() { level } };
                int completed = 0;

                preview.Show(
                    assets,
                    model,
                    0,
                    true,
                    () => completed++,
                    message => Assert.Fail(message)
                );
                for (int frame = 0; frame < 8 && completed == 0; frame++)
                    await Task.Yield();

                Assert.That(completed, Is.EqualTo(1));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(viewport);
            }
        }

        [Test]
        public async Task Show_UnchangedInvalidCutoff_ReportsOnceAndReloadsAfterRepairAsync()
        {
            GameObject viewport = new("Preview", typeof(RawImage));
            using ContentAssets assets = new(
                new ContentFileResolver(Path.GetTempPath(), Path.GetTempPath())
            );
            try
            {
                var preview = viewport.AddComponent<ContentEditorShipModelPreview>();
                int errors = 0;
                int ready = 0;
                string cutoff = "NaN";
                void Redraw()
                {
                    XElement xml = XElement.Parse(
                        "<Model><LevelOfDetails><LevelOfDetail><SpritePaths><Path>Pack/hull</Path></SpritePaths></LevelOfDetail>"
                            + $"<LevelOfDetail><MaxScreenHeight>{cutoff}</MaxScreenHeight><SpritePaths><Path>Pack/far</Path></SpritePaths></LevelOfDetail></LevelOfDetails></Model>"
                    );
                    var model = (ShipModel)
                        ContentPackEditorRecord.ReadPreviewValue(
                            xml,
                            typeof(ShipModel),
                            out string error
                        );
                    Assert.That(error, Is.Null);
                    preview.Show(
                        assets,
                        model,
                        1,
                        true,
                        () => ready++,
                        _ =>
                        {
                            if (++errors < 4)
                                Redraw();
                        }
                    );
                }

                Redraw();
                for (int frame = 0; frame < 8; frame++)
                    await Task.Yield();
                Assert.That(errors, Is.EqualTo(1));
                Assert.That(ready, Is.Zero);

                cutoff = "0.15";
                Redraw();
                for (int frame = 0; frame < 8 && ready == 0; frame++)
                    await Task.Yield();
                Assert.That(ready, Is.EqualTo(1));
                Assert.That(errors, Is.EqualTo(1));
                Assert.That(preview.SpriteAddress, Is.EqualTo("Pack/far"));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(viewport);
            }
        }

        [Test]
        public async Task Show_SingleRootModels_TiltKeepsCameraFixedAcrossFileSwitchesAsync()
        {
            string folder = Path.Combine(Path.GetTempPath(), "model-preview-" + Guid.NewGuid());
            Directory.CreateDirectory(folder);
            GameObject rig = new GameObject("Preview rig");
            try
            {
                WriteTriangle(Path.Combine(folder, "first.glb"));
                WriteTriangle(Path.Combine(folder, "second.glb"));
                using ContentAssets assets = new(new ContentFileResolver(folder, folder));
                Camera camera = new GameObject(
                    "Preview camera",
                    typeof(Camera)
                ).GetComponent<Camera>();
                camera.transform.SetParent(rig.transform, false);
                GameObject viewport = new GameObject("Viewport", typeof(RawImage));
                viewport.transform.SetParent(rig.transform, false);
                ContentEditorShipModelPreview preview =
                    viewport.AddComponent<ContentEditorShipModelPreview>();
                using SerializedObject serialized = new(preview);
                serialized.FindProperty("camera").objectReferenceValue = camera;
                serialized.ApplyModifiedPropertiesWithoutUndo();

                await ShowAsync(preview, assets, "Pack/first");
                Vector3 cameraPosition = camera.transform.position;
                Quaternion cameraRotation = camera.transform.rotation;
                float cameraSize = camera.orthographicSize;
                Transform mount = rig.transform.Find("Preview model");
                Quaternion modelRotation = mount.rotation;

                preview.OnDrag(
                    new PointerEventData(null)
                    {
                        button = PointerEventData.InputButton.Left,
                        delta = new Vector2(0, 160),
                    }
                );

                Assert.That(camera.transform.position, Is.EqualTo(cameraPosition));
                Assert.That(camera.transform.rotation, Is.EqualTo(cameraRotation));
                Assert.That(camera.orthographicSize, Is.EqualTo(cameraSize));
                Assert.That(Quaternion.Angle(mount.rotation, modelRotation), Is.GreaterThan(1f));

                preview.OnScroll(new PointerEventData(null) { scrollDelta = Vector2.up * 10f });
                Assert.That(
                    camera.orthographicSize,
                    Is.EqualTo(cameraSize / 1.05f).Within(0.0001f)
                );
                preview.ResetView();
                Assert.That(camera.orthographicSize, Is.EqualTo(cameraSize));
                Assert.That(Quaternion.Angle(mount.rotation, modelRotation), Is.LessThan(0.01f));

                preview.ResizeViewport(600, 900);
                Assert.That(preview.Texture.width, Is.EqualTo(600));
                Assert.That(preview.Texture.height, Is.EqualTo(900));
                Assert.That(camera.aspect, Is.EqualTo(2f / 3f).Within(0.0001f));
                Assert.That(camera.transform.position, Is.EqualTo(cameraPosition));
                Assert.That(camera.transform.rotation, Is.EqualTo(cameraRotation));
                Assert.That(camera.orthographicSize, Is.EqualTo(cameraSize * 1.5f).Within(0.0001f));

                await ShowAsync(preview, assets, "Pack/second");
                Assert.That(preview.Texture.width, Is.EqualTo(600));
                Assert.That(preview.Texture.height, Is.EqualTo(900));
                preview.Clear();
                Assert.That(camera.transform.parent, Is.SameAs(rig.transform));
                await ShowAsync(preview, assets, "Pack/first");
            }
            finally
            {
                if (rig != null)
                    UnityEngine.Object.DestroyImmediate(rig);
                Directory.Delete(folder, true);
            }
        }

        [Test]
        public async Task SetCombatMapMode_HardpointPreview_FramesShipAndMapInOneViewportAsync()
        {
            string folder = Path.Combine(Path.GetTempPath(), "model-range-" + Guid.NewGuid());
            Directory.CreateDirectory(folder);
            GameObject rig = new("Preview rig", typeof(Canvas));
            try
            {
                WriteTriangle(Path.Combine(folder, "ship.glb"));
                using ContentAssets assets = new(new ContentFileResolver(folder, folder));
                Camera camera = new GameObject(
                    "Preview camera",
                    typeof(Camera)
                ).GetComponent<Camera>();
                camera.orthographic = true;
                camera.transform.SetParent(rig.transform, false);
                RawImage image = new GameObject(
                    "Viewport",
                    typeof(RawImage)
                ).GetComponent<RawImage>();
                image.transform.SetParent(rig.transform, false);
                image.rectTransform.sizeDelta = new Vector2(800, 500);
                var rangeReadout = new GameObject(
                    "Range readout",
                    typeof(TextMeshProUGUI)
                ).GetComponent<TextMeshProUGUI>();
                rangeReadout.transform.SetParent(rig.transform, false);
                var preview = image.gameObject.AddComponent<ContentEditorShipModelPreview>();
                using SerializedObject serialized = new(preview);
                serialized.FindProperty("camera").objectReferenceValue = camera;
                serialized.FindProperty("rangeReadout").objectReferenceValue = rangeReadout;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                await ShowAsync(preview, assets, "Pack/ship", 3f);
                float closeUp = camera.orthographicSize;
                Texture renderTarget = camera.targetTexture;
                Transform ship = rig.transform.Find("Preview model");

                var position = new ShipPosition(0.4f, 0, 0);
                Hardpoint mount = new()
                {
                    Position = position,
                    Banks = new()
                    {
                        new WeaponBank { BankID = "main", Range = 60 },
                    },
                };
                preview.ShowComponents(new[] { mount }, 0, null, null);
                FiringArcSector coverageDraft = null;
                FiringArcSector appliedArc = null;
                double editedRange = 0;
                int commits = 0;
                preview.ArcDragged += (coverage, complete) =>
                {
                    coverageDraft = coverage;
                    if (complete)
                    {
                        appliedArc = coverage;
                        commits++;
                    }
                    preview.ShowFiringArcs(new[] { coverage ?? appliedArc }, 0);
                };
                preview.RangeEdited += (range, complete) =>
                {
                    editedRange = range;
                    preview.PreviewWeaponRange(range);
                    if (complete)
                        commits++;
                };
                FiringArcSector initialArc = new()
                {
                    StartDegrees = 315,
                    SweepDegrees = 90,
                    MinElevationDegrees = -25,
                    MaxElevationDegrees = 30,
                };
                appliedArc = initialArc;
                preview.ShowFiringArcs(new[] { initialArc }, 0);

                Canvas.ForceUpdateCanvases();
                var markers = image
                    .transform.Find("Hardpoint markers")
                    .GetComponent<ContentEditorHardpointMarkers>();
                Color32 fireFill = new(93, 220, 229, 46);
                Color32 aim = new(255, 200, 85, 255);
                Color32 green = new(105, 231, 174, 255);
                var pointer = new PointerEventData(null);

                float tallCoverage = SurfaceHeight();
                preview.ShowFiringArcs(
                    new[]
                    {
                        new FiringArcSector
                        {
                            StartDegrees = 315,
                            SweepDegrees = 90,
                            MinElevationDegrees = -5,
                            MaxElevationDegrees = 5,
                        },
                        new FiringArcSector
                        {
                            StartDegrees = 80,
                            SweepDegrees = 20,
                            MinElevationDegrees = -10,
                            MaxElevationDegrees = 10,
                        },
                    },
                    0
                );
                Assert.That(SurfaceHeight(), Is.LessThan(tallCoverage));
                Assert.That(
                    markers.canvasRenderer.GetMesh().colors32,
                    Does.Contain(new Color32(93, 220, 229, 25))
                );

                appliedArc = new FiringArcSector
                {
                    StartDegrees = initialArc.StartDegrees,
                    SweepDegrees = initialArc.SweepDegrees,
                    MinElevationDegrees = -45,
                    MaxElevationDegrees = initialArc.MaxElevationDegrees,
                };
                preview.ShowFiringArcs(new[] { appliedArc }, 0);
                Quaternion startingOrientation = ship.rotation;
                preview.ToggleArcDrawing();
                Assert.IsTrue(preview.DrawingArc);
                var chart = image
                    .transform.Find("Firing arc plot")
                    .GetComponent<ContentEditorFiringArcPlot>();
                Vector2 closeToCenter = chart.PlotBounds.center + Vector2.one * 0.001f;
                Vector2 snapped = chart.ReadAngles(closeToCenter);
                Assert.That(Mathf.Repeat(snapped.x, 360), Is.Zero);
                Assert.That(snapped.y, Is.Zero);
                pointer.position = PlotPoint(0.4f, 0.36f);
                preview.OnPointerDown(pointer);
                preview.OnPointerUp(pointer);
                Assert.That(commits, Is.Zero);
                Assert.IsTrue(preview.DrawingArc);

                preview.OnPointerDown(pointer);
                pointer.position = PlotPoint(0.58f, 0.71f);
                preview.OnDrag(pointer);
                Assert.That(coverageDraft, Is.Not.Null);
                Assert.That(coverageDraft.SweepDegrees, Is.EqualTo(64.8f).Within(0.1f));
                Assert.That(coverageDraft.MinElevationDegrees, Is.EqualTo(-25.2f).Within(0.1f));
                Assert.That(coverageDraft.MaxElevationDegrees, Is.EqualTo(37.8f).Within(0.1f));
                Assert.That(commits, Is.Zero);
                preview.OnPointerUp(pointer);
                Assert.That(commits, Is.EqualTo(1));
                Assert.IsTrue(preview.DrawingArc);
                Assert.IsTrue(preview.CancelArcDrawing());
                Assert.IsFalse(preview.DrawingArc);
                Assert.That(
                    Quaternion.Angle(startingOrientation, ship.rotation),
                    Is.LessThan(0.01f)
                );

                FiringArcSector beforeAim = appliedArc;
                float bearing = beforeAim.StartDegrees + beforeAim.SweepDegrees / 2;
                float pitch = (beforeAim.MinElevationDegrees + beforeAim.MaxElevationDegrees) / 2;
                DragGrip(aim, 18, pitch, pitch + 6, bearing, bearing + 8);
                Assert.That(coverageDraft, Is.Not.Null);
                Assert.That(
                    Mathf.DeltaAngle(beforeAim.StartDegrees, coverageDraft.StartDegrees),
                    Is.EqualTo(8f).Within(0.2f)
                );
                Assert.That(
                    coverageDraft.SweepDegrees,
                    Is.EqualTo(beforeAim.SweepDegrees).Within(0.01f)
                );
                Assert.That(
                    coverageDraft.MinElevationDegrees,
                    Is.EqualTo(beforeAim.MinElevationDegrees + 6f).Within(0.2f)
                );
                Assert.That(commits, Is.EqualTo(1));
                preview.OnPointerUp(pointer);
                Assert.That(commits, Is.EqualTo(2));

                preview.ToggleArcDrawing();
                pointer.position = PlotPoint(0.23f, 0.01f);
                preview.OnPointerDown(pointer);
                pointer.position = PlotPoint(0.42f, 1.04f);
                preview.OnDrag(pointer);
                Assert.That(coverageDraft, Is.Not.Null);
                Assert.That(coverageDraft.MinElevationDegrees, Is.EqualTo(-90f));
                Assert.That(coverageDraft.MaxElevationDegrees, Is.EqualTo(90f));
                Assert.That(coverageDraft.SweepDegrees, Is.InRange(20f, 90f));
                Assert.IsTrue(preview.CancelArcDrawing());
                Assert.That(commits, Is.EqualTo(2));
                Assert.IsFalse(preview.DrawingArc);
                Assert.That(
                    Quaternion.Angle(startingOrientation, ship.rotation),
                    Is.LessThan(0.01f)
                );

                preview.ToggleRangeView();
                Assert.That(preview.FramingCombatMap, Is.True);
                Assert.That(camera.targetTexture, Is.SameAs(renderTarget));
                Assert.That(rig.GetComponentsInChildren<Camera>(), Has.Length.EqualTo(1));
                float mapScale = camera.orthographicSize;
                Assert.That(mapScale, Is.EqualTo(103 * Mathf.Sqrt(0.5f) * 1.12f).Within(0.01f));
                Vector3 center = camera.WorldToViewportPoint(ship.position);
                Assert.That(center.x, Is.EqualTo(0.5f).Within(0.001f));
                Assert.That(center.y, Is.EqualTo(0.5f).Within(0.001f));
                Vector3 front = camera.WorldToViewportPoint(
                    ship.TransformPoint(Vector3.back * 51.5f)
                );
                Vector3 aftEdge = camera.WorldToViewportPoint(
                    ship.TransformPoint(Vector3.forward * 51.5f)
                );
                Assert.That(front.y, Is.InRange(0.6f, 1f));
                Assert.That(aftEdge.y, Is.EqualTo(1 - front.y).Within(0.001f));
                Canvas.ForceUpdateCanvases();
                Mesh battlefield = markers.canvasRenderer.GetMesh();
                var boundaryColor = new Color32(92, 123, 212, 180);
                Vector3[] battlefieldVertices = battlefield.vertices;
                float[] boundaryHeights = battlefield
                    .colors32.Select((color, index) => (color, index))
                    .Where(item => item.color.Equals(boundaryColor))
                    .Select(item => battlefieldVertices[item.index].y)
                    .ToArray();
                Assert.That(boundaryHeights.Min(), Is.LessThan(0));
                Assert.That(boundaryHeights.Max(), Is.GreaterThan(0));

                Quaternion originalView = ship.rotation;
                preview.OnDrag(new PointerEventData(null) { delta = new Vector2(80, 20) });
                Assert.That(Quaternion.Angle(originalView, ship.rotation), Is.GreaterThan(1));
                preview.ShowFiringArcs(
                    new[]
                    {
                        new FiringArcSector { StartDegrees = 135, SweepDegrees = 90 },
                    },
                    0
                );
                Assert.That(camera.orthographicSize, Is.EqualTo(mapScale));
                Assert.That(editedRange, Is.Zero);
                AssertRearCoverage(60, fireFill);
                Vector2 rangeGrip = GripCenter(green, 6);
                Assert.That(Vector2.Distance(rangeGrip, RangePoint(60)), Is.LessThan(0.01f));
                pointer.position = rangeGrip;
                preview.OnPointerDown(pointer);
                pointer.position = RangePoint(42);
                preview.OnDrag(pointer);
                Assert.That(editedRange, Is.EqualTo(42).Within(0.001));
                Assert.That(rangeReadout.text, Is.EqualTo("Range 42  ·  Duel map 103 wide"));
                Assert.That(camera.orthographicSize, Is.EqualTo(mapScale));
                AssertRearCoverage(42, fireFill);
                Assert.That(commits, Is.EqualTo(2));
                preview.OnPointerUp(pointer);
                Assert.That(commits, Is.EqualTo(3));

                pointer.position = GripCenter(green, 6);
                preview.OnPointerDown(pointer);
                pointer.position = RangePoint(35);
                preview.OnDrag(pointer);
                Assert.That(editedRange, Is.EqualTo(35).Within(0.001));
                Assert.IsTrue(preview.CancelHardpointTool());
                Assert.That(editedRange, Is.EqualTo(42).Within(0.001));
                preview.OnPointerUp(pointer);
                Assert.That(commits, Is.EqualTo(3));

                pointer.position = GripCenter(green, 6);
                preview.OnPointerDown(pointer);
                pointer.position = RangePoint(-1);
                preview.OnDrag(pointer);
                Assert.That(editedRange, Is.Zero);
                preview.OnPointerUp(pointer);
                Assert.That(commits, Is.EqualTo(4));

                preview.PreviewWeaponRange(1.034567);
                pointer.position = GripCenter(green, 6);
                preview.OnPointerDown(pointer);
                preview.OnPointerUp(pointer);
                Assert.That(commits, Is.EqualTo(4));

                preview.PreviewWeaponRange(2_000_000);
                Assert.That(
                    Vector2.Distance(GripCenter(green, 6), RangePoint(2_000_000)),
                    Is.LessThan(0.01f)
                );
                Assert.That(commits, Is.EqualTo(4));
                Assert.That(camera.orthographicSize, Is.EqualTo(2_000_000 * 1.12f).Within(1f));
                preview.ShowFiringArcs(
                    new[]
                    {
                        new FiringArcSector
                        {
                            StartDegrees = 135,
                            SweepDegrees = 90,
                            Mode = FiringArcMode.Blocked,
                        },
                    },
                    0
                );
                Canvas.ForceUpdateCanvases();
                Color32 blockedFill = new(229, 102, 119, 46);
                Assert.That(markers.canvasRenderer.GetMesh().colors32, Does.Contain(blockedFill));
                AssertRearCoverage(2_000_000, blockedFill);
                preview.ResetView();
                Assert.That(preview.FramingCombatMap, Is.False);
                Assert.That(rangeReadout.gameObject.activeSelf, Is.False);
                Assert.That(camera.targetTexture, Is.SameAs(renderTarget));
                Assert.That(camera.orthographicSize, Is.EqualTo(closeUp));

                preview.OnDrag(new PointerEventData(null) { delta = new Vector2(80, 35) });
                preview.OnScroll(new PointerEventData(null) { scrollDelta = Vector2.up });
                Quaternion shipPose = ship.rotation;
                float shipZoom = camera.orthographicSize;
                preview.ToggleRangeView();
                Assert.IsTrue(preview.FramingCombatMap);
                preview.OnDrag(new PointerEventData(null) { delta = new Vector2(-70, 30) });
                preview.ToggleRangeView();
                Assert.IsFalse(preview.FramingCombatMap);
                Assert.That(Quaternion.Angle(shipPose, ship.rotation), Is.LessThan(0.01f));
                Assert.That(camera.orthographicSize, Is.EqualTo(shipZoom).Within(0.0001f));
                preview.ResetView();

                appliedArc = initialArc;
                preview.ShowFiringArcs(new[] { initialArc }, 0);
                Color32 elevationGrip = new(194, 151, 255, 255);
                DragGrip(elevationGrip, 6, 30f, 88f);
                Assert.That(coverageDraft.MaxElevationDegrees, Is.EqualTo(90f));
                Assert.That(coverageDraft.MinElevationDegrees, Is.EqualTo(-25f));
                Assert.That(coverageDraft.SweepDegrees, Is.EqualTo(initialArc.SweepDegrees));
                preview.OnPointerUp(pointer);

                DragGrip(elevationGrip, 12, -25f, -88f);
                Assert.That(coverageDraft.MinElevationDegrees, Is.EqualTo(-90f));
                Assert.That(coverageDraft.MaxElevationDegrees, Is.EqualTo(90f));
                Assert.That(coverageDraft.SweepDegrees, Is.EqualTo(initialArc.SweepDegrees));
                preview.OnPointerUp(pointer);

                appliedArc = initialArc;
                preview.ShowFiringArcs(new[] { initialArc }, 0);
                preview.ToggleArcDrawing();
                pointer.position = PlotPoint(0f, 0.5f);
                preview.OnPointerDown(pointer);
                pointer.position = PlotPoint(0.75f, 0.7f);
                preview.OnDrag(pointer);
                Assert.That(coverageDraft.MaxElevationDegrees, Is.Not.EqualTo(30));
                pointer.position = PlotPoint(1.02f, 0.5f);
                preview.OnPointerUp(pointer);
                Assert.That(appliedArc.SweepDegrees, Is.EqualTo(360f));
                Assert.That(appliedArc.MinElevationDegrees, Is.EqualTo(-25f));
                Assert.That(appliedArc.MaxElevationDegrees, Is.EqualTo(30f));

                float preservedBearing = appliedArc.StartDegrees;
                Assert.IsTrue(preview.DrawingArc);
                pointer.position = PlotPoint(0.25f, 0);
                preview.OnPointerDown(pointer);
                pointer.position = PlotPoint(0.25f, 1);
                preview.OnDrag(pointer);
                preview.OnPointerUp(pointer);
                Assert.That(appliedArc.SweepDegrees, Is.EqualTo(360f));
                Assert.That(appliedArc.StartDegrees, Is.EqualTo(preservedBearing));
                Assert.That(appliedArc.MinElevationDegrees, Is.EqualTo(-90f));
                Assert.That(appliedArc.MaxElevationDegrees, Is.EqualTo(90f));

                appliedArc = initialArc;
                preview.ShowFiringArcs(new[] { initialArc }, 0);
                Vector2 topHandle = chart
                    .HandlePosition(ContentEditorHardpointMarkers.ArcHandle.MaxElevation)
                    .Value;
                Vector2 awayFromGrip = topHandle + Vector2.right * (chart.PlotBounds.width * 0.09f);
                Assert.That(
                    chart.PickHandle(awayFromGrip),
                    Is.EqualTo(ContentEditorHardpointMarkers.ArcHandle.MaxElevation)
                );
                pointer.position = ViewportPoint(awayFromGrip);
                preview.OnPointerDown(pointer);
                pointer.position = PlotPoint(0.59f, 1.04f);
                preview.OnDrag(pointer);
                preview.OnPointerUp(pointer);
                Assert.That(appliedArc.StartDegrees, Is.EqualTo(initialArc.StartDegrees));
                Assert.That(appliedArc.SweepDegrees, Is.EqualTo(initialArc.SweepDegrees));
                Assert.That(
                    appliedArc.MinElevationDegrees,
                    Is.EqualTo(initialArc.MinElevationDegrees)
                );
                Assert.That(appliedArc.MaxElevationDegrees, Is.EqualTo(90f));

                appliedArc = initialArc;
                preview.ShowFiringArcs(new[] { initialArc }, 0);
                var limits = chart.GetComponentsInChildren<Button>();
                Button upperLimit = limits.Single(button => button.name.StartsWith("Set upper"));
                Button lowerLimit = limits.Single(button => button.name.StartsWith("Set lower"));
                int beforeLimits = commits;

                Assert.IsTrue(upperLimit.interactable);
                upperLimit.onClick.Invoke();
                Assert.That(appliedArc.MaxElevationDegrees, Is.EqualTo(90f));
                Assert.That(appliedArc.MinElevationDegrees, Is.EqualTo(-25f));
                Assert.IsFalse(upperLimit.interactable);
                Assert.IsTrue(preview.DrawingArc);

                Assert.IsTrue(lowerLimit.interactable);
                lowerLimit.onClick.Invoke();
                Assert.That(appliedArc.MinElevationDegrees, Is.EqualTo(-90f));
                Assert.That(appliedArc.MaxElevationDegrees, Is.EqualTo(90f));
                Assert.That(appliedArc.StartDegrees, Is.EqualTo(initialArc.StartDegrees));
                Assert.That(appliedArc.SweepDegrees, Is.EqualTo(initialArc.SweepDegrees));
                Assert.IsFalse(lowerLimit.interactable);
                Assert.IsTrue(preview.DrawingArc);
                Assert.That(commits, Is.EqualTo(beforeLimits + 2));

                int beforeCentering = commits;
                pointer.position = PlotPoint(0f, 0.66f);
                preview.OnPointerDown(pointer);
                preview.OnPointerUp(pointer);
                Assert.That(commits, Is.EqualTo(beforeCentering));
                Assert.IsTrue(preview.DrawingArc);
                Assert.That(
                    Mathf.Repeat(chart.ReadAngles(chart.PlotBounds.center).x, 360),
                    Is.EqualTo(180f)
                );
                preview.CancelArcDrawing();

                Vector2 PlotPoint(float x, float y)
                {
                    Rect bounds = chart.PlotBounds;
                    return ViewportPoint(
                        bounds.min + Vector2.Scale(bounds.size, new Vector2(x, y))
                    );
                }

                Vector2 ViewportPoint(Vector2 point)
                {
                    Rect rect = image.rectTransform.rect;
                    return RectTransformUtility.WorldToScreenPoint(
                        null,
                        image.rectTransform.TransformPoint(
                            rect.min + Vector2.Scale(rect.size, point)
                        )
                    );
                }

                float SurfaceHeight()
                {
                    Canvas.ForceUpdateCanvases();
                    Mesh mesh = markers.canvasRenderer.GetMesh();
                    Vector3[] vertices = mesh.vertices;
                    float[] surface = mesh
                        .colors32.Select((color, index) => (color, index))
                        .Where(item => item.color.Equals(fireFill))
                        .Select(item => vertices[item.index].y)
                        .ToArray();
                    return surface.Max() - surface.Min();
                }

                Vector2 RangePoint(float range) =>
                    ScreenPoint(
                        camera,
                        image.rectTransform,
                        ship.position + camera.transform.right * range
                    );

                void AssertRearCoverage(float range, Color32 fill)
                {
                    Vector3 rear = camera.WorldToViewportPoint(
                        ship.TransformPoint(Vector3.forward * range)
                    );
                    Assert.That(rear.y, Is.InRange(0.01f, 0.49f));
                    Canvas.ForceUpdateCanvases();
                    Mesh mesh = markers.canvasRenderer.GetMesh();
                    Rect view = markers.rectTransform.rect;
                    Vector2 local = view.min + Vector2.Scale(view.size, rear);
                    Vector3[] points = mesh.vertices;
                    Assert.That(
                        mesh.colors32.Where(
                            (color, index) =>
                                color.Equals(fill) && Vector2.Distance(points[index], local) < 1f
                        ),
                        Is.Not.Empty
                    );
                }

                void DragGrip(
                    Color32 color,
                    int gripVertices,
                    float fromPitch,
                    float toPitch,
                    float fromYaw = 0,
                    float toYaw = 0
                )
                {
                    Vector2 grip = GripCenter(color, gripVertices);
                    Vector3 origin = ship.TransformPoint(
                        ContentModelInstance.ToModelPosition(position) * 3
                    );
                    Vector2 originScreen = ScreenPoint(camera, image.rectTransform, origin);
                    float distance =
                        Vector2.Distance(grip, originScreen)
                        / Vector2.Distance(AnglePoint(origin, fromYaw, fromPitch, 1), originScreen);
                    pointer.position = grip;
                    preview.OnPointerDown(pointer);
                    pointer.position = AnglePoint(origin, toYaw, toPitch, distance);
                    preview.OnDrag(pointer);
                }

                Vector2 GripCenter(Color32 color, int gripVertices)
                {
                    Canvas.ForceUpdateCanvases();
                    Mesh mesh = markers.canvasRenderer.GetMesh();
                    Vector3[] vertices = mesh.vertices;
                    Vector3 center = mesh
                        .colors32.Select((shade, index) => (shade, index))
                        .Where(item => item.shade.Equals(color))
                        .Select(item => vertices[item.index])
                        .TakeLast(gripVertices)
                        .First();
                    return RectTransformUtility.WorldToScreenPoint(
                        null,
                        markers.transform.TransformPoint(center)
                    );
                }

                Vector2 AnglePoint(Vector3 muzzle, float yaw, float pitch, float radius)
                {
                    float angle = pitch * Mathf.Deg2Rad;
                    float bearing = yaw * Mathf.Deg2Rad;
                    Vector3 direction = new(
                        -Mathf.Sin(bearing) * Mathf.Cos(angle),
                        Mathf.Sin(angle),
                        -Mathf.Cos(bearing) * Mathf.Cos(angle)
                    );
                    return ScreenPoint(
                        camera,
                        image.rectTransform,
                        muzzle + ship.TransformDirection(direction) * radius
                    );
                }

                static Vector2 ScreenPoint(Camera projection, RectTransform viewport, Vector3 world)
                {
                    Rect rect = viewport.rect;
                    Vector3 point = projection.WorldToViewportPoint(world);
                    return RectTransformUtility.WorldToScreenPoint(
                        null,
                        viewport.TransformPoint(rect.min + Vector2.Scale(rect.size, point))
                    );
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rig);
                Directory.Delete(folder, true);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task Bounds_DragWidthGrip_UpdatesOnlyWidthOnReleaseAsync(bool component)
        {
            string folder = Path.Combine(Path.GetTempPath(), "model-bounds-" + Guid.NewGuid());
            Directory.CreateDirectory(folder);
            GameObject rig = new("Preview rig", typeof(Canvas));
            try
            {
                WriteTriangle(Path.Combine(folder, "ship.glb"), withAttachment: component);
                using ContentAssets assets = new(new ContentFileResolver(folder, folder));
                Camera camera = new GameObject(
                    "Preview camera",
                    typeof(Camera)
                ).GetComponent<Camera>();
                camera.orthographic = true;
                camera.transform.SetParent(rig.transform, false);
                var image = new GameObject("Viewport", typeof(RawImage)).GetComponent<RawImage>();
                image.transform.SetParent(rig.transform, false);
                image.rectTransform.sizeDelta = new Vector2(800, 500);
                var preview = image.gameObject.AddComponent<ContentEditorShipModelPreview>();
                using SerializedObject serialized = new(preview);
                serialized.FindProperty("camera").objectReferenceValue = camera;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                preview.ResizeViewport(800, 500);
                const float scale = 2f;
                await ShowAsync(preview, assets, "Pack/ship", scale);

                ComponentBounds hull = preview.FitBounds(component: false);
                Assert.That(hull.Size.X, Is.EqualTo(scale).Within(0.0001f));
                Assert.That(hull.Size.Y, Is.EqualTo(scale).Within(0.0001f));
                if (component)
                    preview.ShowComponents(
                        new[]
                        {
                            new ShieldGenerator
                            {
                                Position = hull.Center / scale,
                                ModelNodePath = "MountAnchor",
                            },
                        },
                        0,
                        null,
                        null
                    );
                var box = new ComponentBounds
                {
                    Center = component ? ShipPosition.Zero : hull.Center,
                    Size = new ShipPosition(0.6f, 0.35f, 0.4f),
                };
                var saved = new List<ComponentBounds>();
                preview.ShowBounds(box, component, saved.Add);
                Canvas.ForceUpdateCanvases();
                var overlay = image.GetComponentInChildren<ContentEditorHardpointMarkers>();
                Mesh mesh = overlay.canvasRenderer.GetMesh();
                int red = Array.FindIndex(
                    mesh.colors32,
                    color => color.Equals(new Color32(255, 137, 118, 255))
                );
                Assert.That(red, Is.GreaterThanOrEqualTo(0));
                Vector2 start = RectTransformUtility.WorldToScreenPoint(
                    null,
                    overlay.transform.TransformPoint(mesh.vertices[red])
                );
                var pointer = new PointerEventData(null)
                {
                    button = PointerEventData.InputButton.Left,
                    position = start,
                };
                preview.OnPointerDown(pointer);
                pointer.position += Vector2.right * 24;
                preview.OnDrag(pointer);
                Assert.That(saved, Is.Empty);
                preview.OnPointerUp(pointer);

                ComponentBounds accepted = saved.Single();
                Assert.That(accepted.Size.X, Is.Not.EqualTo(box.Size.X));
                Assert.That(accepted.Size.Y, Is.EqualTo(box.Size.Y));
                Assert.That(accepted.Size.Z, Is.EqualTo(box.Size.Z));
                Assert.That(accepted.Center, Is.EqualTo(box.Center));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rig);
                Directory.Delete(folder, true);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task MoveHardpoint_FromModelPreview_KeepsTheProjectedPointAndCommitsOnReleaseAsync(
            bool attached
        )
        {
            string folder = Path.Combine(Path.GetTempPath(), "model-hardpoints-" + Guid.NewGuid());
            Directory.CreateDirectory(folder);
            GameObject rig = new("Preview rig", typeof(Canvas));
            try
            {
                WriteTriangle(Path.Combine(folder, "ship.glb"), withAttachment: attached);
                using ContentAssets assets = new(new ContentFileResolver(folder, folder));
                Camera camera = new GameObject(
                    "Preview camera",
                    typeof(Camera)
                ).GetComponent<Camera>();
                camera.transform.SetParent(rig.transform, false);
                GameObject image = new("Viewport", typeof(RawImage));
                image.transform.SetParent(rig.transform, false);
                RectTransform rect = (RectTransform)image.transform;
                rect.sizeDelta = new Vector2(800, 500);
                ContentEditorShipModelPreview preview =
                    image.AddComponent<ContentEditorShipModelPreview>();
                using SerializedObject serialized = new(preview);
                serialized.FindProperty("camera").objectReferenceValue = camera;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                preview.ResizeViewport(800, 500);
                const float scale = 3f;
                await ShowAsync(preview, assets, "Pack/ship", scale);
                Assert.That(preview.FramingCombatMap, Is.False);
                float fittedShip = camera.orthographicSize;

                Transform mount = rig.transform.Find("Preview model");
                if (attached)
                {
                    Transform modelNode = mount.GetComponentInChildren<MeshFilter>().transform;
                    Transform attachment = ContentModelInstance.FindNode(modelNode, "MountAnchor");
                    Assert.IsNotNull(attachment);
                    Assert.That(attachment.localPosition, Is.Not.EqualTo(Vector3.zero));
                    Assert.That(attachment.localRotation, Is.Not.EqualTo(Quaternion.identity));
                }
                ShipPosition position = new(0.25f, 0.3f, 0f);
                var changes = new System.Collections.Generic.List<ShipPosition>();
                var placedOnHull = new List<bool>();
                preview.ShowComponents(
                    new[]
                    {
                        new Hardpoint
                        {
                            Position = position,
                            ModelNodePath = attached ? "MountAnchor" : null,
                        },
                    },
                    0,
                    _ => Assert.Fail("Expected a drag"),
                    (_, moved, onHull) =>
                    {
                        changes.Add(moved);
                        placedOnHull.Add(onHull);
                    }
                );
                Vector3 start = camera.WorldToViewportPoint(ToWorld(position));
                var pointer = new PointerEventData(null)
                {
                    button = PointerEventData.InputButton.Left,
                    position = Screen(start),
                };
                preview.OnPointerDown(pointer);
                Vector3 end = start + new Vector3(0.1f, -0.1f, 0f);
                pointer.position = Screen(end);
                preview.OnDrag(pointer);
                Assert.IsEmpty(changes);
                preview.OnPointerUp(pointer);

                Assert.AreEqual(1, changes.Count);
                Vector3 movedPoint = camera.WorldToViewportPoint(ToWorld(changes[0]));
                Assert.That(Vector3.Distance(movedPoint, end), Is.LessThan(0.0001f));

                if (attached)
                {
                    preview.OnScroll(new PointerEventData(null) { scrollDelta = Vector2.down });
                    Assert.That(preview.Zoom, Is.LessThan(1f));
                }
                else
                {
                    preview.ToggleRangeView();
                    Assert.That(preview.FramingCombatMap, Is.True);
                }
                Assert.IsTrue(preview.CanPlaceOnHull);
                preview.BeginHullPlacement();
                Assert.That(preview.PlacingOnHull, Is.True);
                Assert.That(preview.FramingCombatMap, Is.False);
                Assert.That(camera.orthographicSize, Is.EqualTo(fittedShip).Within(0.0001f));

                MeshFilter surface = mount.GetComponentInChildren<MeshFilter>();
                Vector3[] vertices = surface.sharedMesh.vertices;
                int[] triangle = surface.sharedMesh.GetIndices(0);
                Vector3 a = surface.transform.TransformPoint(vertices[triangle[0]]);
                Vector3 b = surface.transform.TransformPoint(vertices[triangle[1]]);
                Vector3 c = surface.transform.TransformPoint(vertices[triangle[2]]);
                if (Vector3.Dot(Vector3.Cross(b - a, c - a), camera.transform.forward) > 0)
                    preview.OnDrag(
                        new PointerEventData(null)
                        {
                            button = PointerEventData.InputButton.Left,
                            delta = new Vector2(720, 0),
                        }
                    );
                Vector3 hull = surface.transform.TransformPoint(
                    (vertices[triangle[0]] + vertices[triangle[1]] + vertices[triangle[2]]) / 3
                );
                var markers = image
                    .transform.Find("Hardpoint markers")
                    .GetComponent<ContentEditorHardpointMarkers>();
                Color32 placementCenter = Color.white;
                pointer.position = Screen(camera.WorldToViewportPoint(hull));
                preview.OnPointerMove(pointer);
                Canvas.ForceUpdateCanvases();
                Assert.That(
                    markers.canvasRenderer.GetMesh().colors32,
                    Does.Contain(placementCenter)
                );
                Assert.That(changes, Has.Count.EqualTo(1));

                pointer.position = Screen(new Vector3(-0.1f, 0.5f, 1f));
                preview.OnPointerMove(pointer);
                preview.OnPointerUp(pointer);
                Canvas.ForceUpdateCanvases();
                Assert.That(
                    markers.canvasRenderer.GetMesh().colors32.Contains(placementCenter),
                    Is.False
                );
                Assert.That(changes, Has.Count.EqualTo(1));

                pointer.position = Screen(camera.WorldToViewportPoint(hull));
                preview.OnPointerDown(pointer);
                preview.OnPointerUp(pointer);
                Assert.AreEqual(2, changes.Count);
                Assert.That(placedOnHull, Is.EqualTo(new[] { false, true }));
                Vector3 placed = ToWorld(changes[1]);
                Assert.That(Vector3.Distance(placed, hull), Is.LessThan(0.0001f));
                Assert.IsFalse(preview.PlacingOnHull);

                preview.ShowComponents(Array.Empty<ShipComponent>(), -1, null, null);
                List<ShipPosition> additions = new();
                Assert.IsTrue(preview.BeginHullPlacement(additions.Add));
                Assert.IsTrue(preview.PlacingNewHardpoint);
                Assert.IsTrue(preview.CancelHullPlacement());
                preview.OnPointerUp(pointer);
                Assert.That(additions, Is.Empty);
                Assert.IsFalse(preview.CanPlaceOnHull);

                Assert.IsTrue(preview.BeginHullPlacement(additions.Add));
                pointer.position = Screen(new Vector3(-0.1f, 0.5f, 1f));
                preview.OnPointerDown(pointer);
                preview.OnPointerUp(pointer);
                Assert.IsTrue(preview.PlacingNewHardpoint);
                Assert.That(additions, Is.Empty);
                pointer.position = Screen(camera.WorldToViewportPoint(hull));
                preview.OnPointerDown(pointer);
                preview.OnPointerUp(pointer);
                Assert.That(additions, Has.Count.EqualTo(1));
                Vector3 added = mount.TransformPoint(
                    ContentModelInstance.ToModelPosition(additions[0]) * scale
                );
                Assert.That(Vector3.Distance(added, hull), Is.LessThan(0.0001f));
                Assert.IsFalse(preview.PlacingNewHardpoint);

                Vector3 ToWorld(ShipPosition point) =>
                    mount.TransformPoint(ContentModelInstance.ToModelPosition(point) * scale);

                Vector2 Screen(Vector3 point) =>
                    RectTransformUtility.WorldToScreenPoint(
                        null,
                        rect.TransformPoint(
                            new Vector3(
                                rect.rect.xMin + rect.rect.width * point.x,
                                rect.rect.yMin + rect.rect.height * point.y
                            )
                        )
                    );
            }
            finally
            {
                if (rig != null)
                    UnityEngine.Object.DestroyImmediate(rig);
                Directory.Delete(folder, true);
            }
        }

        /// <summary>
        /// Waits for the selected file through the same callbacks as the model tab.
        /// </summary>
        /// <param name="preview">The preview under test.</param>
        /// <param name="assets">The fixture's resolved content.</param>
        /// <param name="address">The model to load.</param>
        /// <param name="scale">The optional model scale to preview.</param>
        /// <param name="viewport">The optional viewport dimensions.</param>
        /// <returns>A task that completes once the preview is ready.</returns>
        public static async Task ShowAsync(
            ContentEditorShipModelPreview preview,
            ContentAssets assets,
            string address,
            float? scale = null,
            Vector2Int? viewport = null
        )
        {
            if (viewport is { } size)
                preview.ResizeViewport(size.x, size.y);
            TaskCompletionSource<bool> ready = new();
            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(8));
            using CancellationTokenRegistration registration = timeout.Token.Register(() =>
                ready.TrySetCanceled()
            );
            preview.Show(
                assets,
                new ShipModel { ModelPath = address },
                level: 0,
                useSprites: false,
                () => ready.TrySetResult(true),
                message => ready.TrySetException(new InvalidOperationException(message)),
                scale
            );
            await ready.Task;
            Assert.That(preview.Texture, Is.Not.Null);
        }

        /// <summary>
        /// Writes a single-node GLB whose scene can be instantiated directly under its parent.
        /// </summary>
        /// <param name="path">The destination file.</param>
        /// <param name="withAttachment">Whether the model includes a transformed attachment node.</param>
        private static void WriteTriangle(string path, bool withAttachment = false)
        {
            const int byteLength = 9 * sizeof(float);
            string nodes = withAttachment
                ? @"[{""mesh"":0,""children"":[1]},{""name"":""MountAnchor"",""translation"":[1.25,0.3,0],""rotation"":[0,0.38268343,0,0.92387953]}]"
                : @"[{""mesh"":0}]";
            string document =
                @"{""asset"":{""version"":""2.0""},""scene"":0,""scenes"":[{""nodes"":[0]}],"
                + @"""nodes"":"
                + nodes
                + @",""meshes"":[{""primitives"":[{""attributes"":{""POSITION"":0}}]}],"
                + @"""buffers"":[{""byteLength"":36}],""bufferViews"":[{""buffer"":0,""byteLength"":36}],"
                + @"""accessors"":[{""bufferView"":0,""componentType"":5126,""count"":3,"
                + @"""type"":""VEC3"",""min"":[0,0,0],""max"":[1,1,0]}]}";
            byte[] json = Encoding.UTF8.GetBytes(document.PadRight((document.Length + 3) / 4 * 4));
            using BinaryWriter writer = new(File.Create(path));
            writer.Write(0x46546c67);
            writer.Write(2);
            writer.Write(28 + json.Length + byteLength);
            writer.Write(json.Length);
            writer.Write(0x4e4f534a);
            writer.Write(json);
            writer.Write(byteLength);
            writer.Write(0x004e4942);
            foreach (float coordinate in new float[] { 0, 0, 0, 1, 0, 0, 0, 1, 0 })
                writer.Write(coordinate);
        }
    }
}
