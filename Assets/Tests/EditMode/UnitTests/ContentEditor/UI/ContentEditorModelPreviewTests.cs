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
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using ShipPosition = System.Numerics.Vector3;

namespace Rebellion.Tests.ContentEditor.UI
{
    [TestFixture]
    public sealed class ContentEditorModelPreviewTests
    {
        [Test]
        public void FiringArcs_DraggingAnElevationEdge_PreservesTheOtherBand()
        {
            GameObject chart = new(
                "Firing arc chart",
                typeof(RectTransform),
                typeof(ContentEditorFiringArc)
            );
            try
            {
                RectTransform plot = (RectTransform)chart.transform;
                plot.sizeDelta = new Vector2(360, 180);
                var editor = chart.GetComponent<ContentEditorFiringArc>();
                FiringArcSector low = new()
                {
                    StartDegrees = 348.125f,
                    SweepDegrees = 40.75f,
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
                List<FiringArcSector> saved = null;
                editor.Bind(
                    new Hardpoint
                    {
                        FiringArc = new() { low, high },
                    },
                    true,
                    arcs => saved = new List<FiringArcSector>(arcs),
                    _ => { }
                );
                Vector2 edge = RectTransformUtility.WorldToScreenPoint(
                    null,
                    plot.TransformPoint(new Vector3(0, 59, 0))
                );
                PointerEventData pointer = new(null) { position = edge };
                editor.OnPointerDown(pointer);
                pointer.position = edge + 10 * Vector2.up;
                pointer.dragging = true;
                editor.OnDrag(pointer);
                Assert.IsNull(saved);
                editor.OnPointerUp(pointer);

                Assert.That(saved, Has.Count.EqualTo(2));
                Assert.That(saved[0], Is.SameAs(low));
                Assert.That(saved[1].StartDegrees, Is.EqualTo(348.125f));
                Assert.That(saved[1].SweepDegrees, Is.EqualTo(40.75f));
                Assert.That(saved[1].MinElevationDegrees, Is.EqualTo(10.5f));
                Assert.That(saved[1].MaxElevationDegrees, Is.EqualTo(70f));
                Assert.That(high.MaxElevationDegrees, Is.EqualTo(60f));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(chart);
            }
        }

        [Test]
        public void FiringArcs_ClickingStockCoverage_DoesNotWriteAnOverride()
        {
            GameObject chart = new(
                "Firing arc chart",
                typeof(RectTransform),
                typeof(ContentEditorFiringArc)
            );
            try
            {
                RectTransform plot = (RectTransform)chart.transform;
                plot.sizeDelta = new Vector2(360, 180);
                var editor = chart.GetComponent<ContentEditorFiringArc>();
                editor.Bind(
                    new Hardpoint(),
                    true,
                    _ => Assert.Fail("Click should only select."),
                    _ => { }
                );
                PointerEventData pointer = new(null)
                {
                    position = RectTransformUtility.WorldToScreenPoint(null, plot.position),
                };
                editor.OnPointerDown(pointer);
                editor.OnPointerUp(pointer);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(chart);
            }
        }

        [Test]
        public async Task Show_SingleRootModels_TiltKeepsCameraFixedAcrossFileSwitches()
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
                ContentEditorModelPreview preview =
                    viewport.AddComponent<ContentEditorModelPreview>();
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
        public async Task HardpointPreview_FramesShipAndCombatMapInOneViewport()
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
                var preview = image.gameObject.AddComponent<ContentEditorModelPreview>();
                using SerializedObject serialized = new(preview);
                serialized.FindProperty("camera").objectReferenceValue = camera;
                serialized.FindProperty("rangeReadout").objectReferenceValue = rangeReadout;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                await ShowAsync(preview, assets, "Pack/ship", 3f);
                float closeUp = camera.orthographicSize;
                Texture renderTarget = camera.targetTexture;
                Transform ship = rig.transform.Find("Preview model");

                var position = new ShipPosition(0.4f, 0, 0);
                Hardpoint mount = ContentEditorContentSections.ReadHardpoint(
                    new XElement(
                        "Hardpoint",
                        new XElement("Position", new XAttribute("X", position.X)),
                        new XElement("Weapon", new XElement("Range", 60))
                    )
                );
                preview.ShowComponents(new[] { mount }, 0, null, null);
                FiringArcSector coverageDraft = null;
                double editedRange = 0;
                int commits = 0;
                preview.ArcDragged += (coverage, complete) =>
                {
                    coverageDraft = coverage;
                    preview.ShowFiringArc(coverage);
                    if (complete)
                        commits++;
                };
                preview.RangeEdited += (range, complete) =>
                {
                    editedRange = range;
                    preview.PreviewWeaponRange(range);
                    if (complete)
                        commits++;
                };
                preview.ShowFiringArc(
                    new FiringArcSector
                    {
                        StartDegrees = 315,
                        SweepDegrees = 90,
                        MinElevationDegrees = -25,
                        MaxElevationDegrees = 30,
                    }
                );

                Canvas.ForceUpdateCanvases();
                var markers = image
                    .transform.Find("Hardpoint markers")
                    .GetComponent<ContentEditorHardpointMarkers>();
                Mesh angleMesh = markers.canvasRenderer.GetMesh();
                Color32 fireFill = new(93, 220, 229, 88);
                Assert.That(angleMesh.colors32, Does.Contain(fireFill));
                Color32 purple = new(194, 151, 255, 255);
                Color32 blue = new(74, 217, 245, 255);
                Color32 green = new(105, 231, 174, 255);
                var pointer = new PointerEventData(null);
                DragGrip(purple, 6, 30, 45);
                Assert.That(coverageDraft, Is.Not.Null);
                Assert.That(coverageDraft.MaxElevationDegrees, Is.EqualTo(45).Within(1));
                Assert.That(coverageDraft.MinElevationDegrees, Is.EqualTo(-25));
                Assert.That(commits, Is.Zero);
                preview.OnPointerUp(pointer);
                Assert.That(commits, Is.EqualTo(1));

                preview.FitCombatMap();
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

                DragGrip(purple, 6, 45, 65);
                Assert.That(coverageDraft.MaxElevationDegrees, Is.EqualTo(65).Within(1));
                Assert.That(coverageDraft.MinElevationDegrees, Is.EqualTo(-25));
                Assert.That(commits, Is.EqualTo(1));
                preview.OnPointerUp(pointer);
                Assert.That(commits, Is.EqualTo(2));

                float bearingPitch = (-25 + coverageDraft.MaxElevationDegrees) / 2;
                DragGrip(blue, 18, bearingPitch, bearingPitch, 45, 25);
                Assert.That(coverageDraft.SweepDegrees, Is.EqualTo(70).Within(1));
                Assert.That(coverageDraft.StartDegrees, Is.EqualTo(315));
                Assert.That(commits, Is.EqualTo(2));
                preview.OnPointerUp(pointer);
                Assert.That(commits, Is.EqualTo(3));

                Quaternion originalView = ship.rotation;
                preview.OnDrag(new PointerEventData(null) { delta = new Vector2(80, 20) });
                Assert.That(Quaternion.Angle(originalView, ship.rotation), Is.GreaterThan(1));
                preview.ShowFiringArc(
                    new FiringArcSector { StartDegrees = 135, SweepDegrees = 90 }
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
                Assert.That(rangeReadout.text, Is.EqualTo("Range 42"));
                Assert.That(camera.orthographicSize, Is.EqualTo(mapScale));
                AssertRearCoverage(42, fireFill);
                Assert.That(commits, Is.EqualTo(3));
                preview.OnPointerUp(pointer);
                Assert.That(commits, Is.EqualTo(4));

                pointer.position = GripCenter(green, 6);
                preview.OnPointerDown(pointer);
                pointer.position = RangePoint(-1);
                preview.OnDrag(pointer);
                Assert.That(editedRange, Is.Zero);
                preview.OnPointerUp(pointer);
                Assert.That(commits, Is.EqualTo(5));

                preview.PreviewWeaponRange(1.034567);
                pointer.position = GripCenter(green, 6);
                preview.OnPointerDown(pointer);
                preview.OnPointerUp(pointer);
                Assert.That(commits, Is.EqualTo(5));

                preview.PreviewWeaponRange(2_000_000);
                Assert.That(
                    Vector2.Distance(GripCenter(green, 6), RangePoint(2_000_000)),
                    Is.LessThan(0.01f)
                );
                Assert.That(commits, Is.EqualTo(5));
                Assert.That(camera.orthographicSize, Is.EqualTo(2_000_000 * 1.12f).Within(1f));
                preview.ShowFiringArc(
                    new FiringArcSector
                    {
                        StartDegrees = 135,
                        SweepDegrees = 90,
                        Mode = FiringArcMode.Blocked,
                    }
                );
                Canvas.ForceUpdateCanvases();
                Color32 blockedFill = new(229, 102, 119, 88);
                Assert.That(markers.canvasRenderer.GetMesh().colors32, Does.Contain(blockedFill));
                AssertRearCoverage(2_000_000, blockedFill);
                preview.ResetView();
                Assert.That(preview.FramingCombatMap, Is.False);
                Assert.That(rangeReadout.gameObject.activeSelf, Is.False);
                Assert.That(camera.targetTexture, Is.SameAs(renderTarget));
                Assert.That(camera.orthographicSize, Is.EqualTo(closeUp));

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
                    Vector3 muzzle = ship.TransformPoint(
                        TacticalCombatUnitDefinition.ToModelPosition(position) * 3
                    );
                    Vector2 muzzleScreen = ScreenPoint(camera, image.rectTransform, muzzle);
                    float distance =
                        Vector2.Distance(grip, muzzleScreen)
                        / Vector2.Distance(AnglePoint(muzzle, fromYaw, fromPitch, 1), muzzleScreen);
                    pointer.position = grip;
                    preview.OnPointerDown(pointer);
                    pointer.position = AnglePoint(muzzle, toYaw, toPitch, distance);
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
        public async Task MoveHardpoint_FromModelPreview_KeepsTheProjectedPointAndCommitsOnRelease(
            bool attached
        )
        {
            string folder = Path.Combine(Path.GetTempPath(), "model-hardpoints-" + Guid.NewGuid());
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
                camera.transform.SetParent(rig.transform, false);
                GameObject image = new("Viewport", typeof(RawImage));
                image.transform.SetParent(rig.transform, false);
                RectTransform rect = (RectTransform)image.transform;
                rect.sizeDelta = new Vector2(800, 500);
                ContentEditorModelPreview preview = image.AddComponent<ContentEditorModelPreview>();
                using SerializedObject serialized = new(preview);
                serialized.FindProperty("camera").objectReferenceValue = camera;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                preview.ResizeViewport(800, 500);
                const float scale = 3f;
                await ShowAsync(preview, assets, "Pack/ship", scale);
                Assert.That(preview.FramingCombatMap, Is.False);
                float fittedShip = camera.orthographicSize;

                Transform mount = rig.transform.Find("Preview model");
                ShipPosition position = new(0.25f, 0.3f, 0f);
                var changes = new System.Collections.Generic.List<ShipPosition>();
                preview.ShowComponents(
                    new[]
                    {
                        new Hardpoint
                        {
                            Position = position,
                            ModelNodePath = attached ? "." : null,
                        },
                    },
                    0,
                    _ => Assert.Fail("Expected a drag"),
                    (_, moved) => changes.Add(moved)
                );
                Transform modelNode = mount.GetComponentInChildren<MeshFilter>().transform;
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
                    preview.FitCombatMap();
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
                Vector3 placed = ToWorld(changes[1]);
                Assert.That(Vector3.Distance(placed, hull), Is.LessThan(0.0001f));
                Assert.IsFalse(preview.PlacingOnHull);

                Vector3 ToWorld(ShipPosition point)
                {
                    Vector3 offset = TacticalCombatUnitDefinition.ToModelPosition(point);
                    return attached
                        ? modelNode.TransformPoint(offset)
                        : mount.TransformPoint(offset * scale);
                }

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
        /// <returns>A task that completes once the preview is ready.</returns>
        private static async Task ShowAsync(
            ContentEditorModelPreview preview,
            ContentAssets assets,
            string address,
            float? scale = null
        )
        {
            TaskCompletionSource<bool> ready = new();
            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(8));
            using CancellationTokenRegistration registration = timeout.Token.Register(() =>
                ready.TrySetCanceled()
            );
            preview.Show(
                assets,
                address,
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
        private static void WriteTriangle(string path)
        {
            const int byteLength = 9 * sizeof(float);
            string document =
                @"{""asset"":{""version"":""2.0""},""scene"":0,""scenes"":[{""nodes"":[0]}],"
                + @"""nodes"":[{""mesh"":0}],""meshes"":[{""primitives"":[{""attributes"":{""POSITION"":0}}]}],"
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
