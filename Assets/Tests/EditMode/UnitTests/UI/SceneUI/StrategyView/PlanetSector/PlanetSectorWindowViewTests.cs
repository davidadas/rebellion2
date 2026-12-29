using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Rebellion.Tests.UI.SceneUI.StrategyView.PlanetSector
{
    [TestFixture]
    [Category("RequiresMedia")]
    public class PlanetSectorWindowViewTests
    {
        private const string _prefabPath =
            "Assets/Prefabs/UI/StrategyView/PlanetSectorWindow.prefab";

        private Texture2D _fleetTexture;
        private Texture2D _headquartersTexture;
        private Texture2D _planetTexture;
        private Texture2D _pressedTexture;
        private GameObject _rootObject;
        private PlanetSectorWindowView _view;

        /// <summary>
        /// Sets up.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _rootObject = UIComponentTestHelper.InstantiatePrefab(_prefabPath);
            _view = _rootObject.GetComponent<PlanetSectorWindowView>();
            _planetTexture = new Texture2D(100, 80);
            _fleetTexture = new Texture2D(24, 24);
            _headquartersTexture = new Texture2D(37, 37);
            _pressedTexture = new Texture2D(24, 24);
            UIComponentTestHelper.InvokeLifecycle(_view, "Awake");
            Canvas.ForceUpdateCanvases();
        }

        /// <summary>
        /// Executes tear down.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            UnityEngine.Object.DestroyImmediate(_pressedTexture);
            UnityEngine.Object.DestroyImmediate(_headquartersTexture);
            UnityEngine.Object.DestroyImmediate(_fleetTexture);
            UnityEngine.Object.DestroyImmediate(_planetTexture);
            UnityEngine.Object.DestroyImmediate(_rootObject);
        }

        [Test]
        public void Render_NullData_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() => _view.Render(null));
        }

        [Test]
        public void Render_IncomingTransit_ClipsAtInteriorUntilIconEntersSector()
        {
            Vector2Int origin = new(150, 100);
            Vector2Int offset = new(28, 15);
            PlanetSectorPlanetRenderData planet = CreatePlanet(0, offset, "Coruscant");
            void RenderAt(int x)
            {
                MapTransitRenderData transit = new(
                    origin + new Vector2Int(x, offset.y),
                    origin + offset,
                    Color.green,
                    _fleetTexture,
                    default
                );
                _view.Render(
                    new PlanetSectorWindowRenderData(
                        "Sesswenna",
                        new[] { planet },
                        transits: new[] { transit },
                        sectorOrigin: origin
                    )
                );
            }
            RenderAt(-100);
            Transform root = GetField<RectTransform>("planetsRoot");
            Transform icons = root.Find("TransitIcons");
            Assert.AreEqual(0, icons.childCount);
            RectTransform line = (RectTransform)root.Find("TransitLines").GetChild(0);
            Assert.AreEqual(0.5f, line.sizeDelta.y);
            Assert.AreEqual(new Color(0.8f, 0.8f, 0.8f, 0.65f), line.GetComponent<Image>().color);
            RectInt image = GetPlanetViews()[0].GetRenderedPlanetImageSourceRect();
            Assert.AreEqual(_view.GetPlanetAreaSourceRect().xMin, line.anchoredPosition.x, 0.001f);
            Assert.AreEqual(
                image.x + image.width / 2,
                line.anchoredPosition.x + line.sizeDelta.x,
                0.001f
            );
            Assert.AreEqual(image.y + image.height / 2, -line.anchoredPosition.y, 0.001f);
            RenderAt(12);
            RectInt icon = GetSourceRect(icons.GetChild(0));
            Assert.AreEqual(
                ProjectPlanetPosition(new Vector2Int(12, offset.y)) + image.size / 2,
                icon.position + icon.size / 2
            );
        }

        [Test]
        public void Render_TravelingTogether_GroupsMatchingUnitsWithoutHidingOtherRoutes()
        {
            Vector2Int origin = new(150, 100);
            MapTransitRenderData shared = new(
                origin + new Vector2Int(12, 15),
                origin + new Vector2Int(28, 15),
                Color.green,
                _fleetTexture,
                default,
                type: MapTransitType.Fleet,
                ownerInstanceID: "alliance"
            );
            MapTransitRenderData otherRoute = new(
                shared.Position,
                origin + new Vector2Int(60, 15),
                shared.Color,
                shared.Icon,
                shared.IconBounds,
                type: shared.Type,
                ownerInstanceID: shared.OwnerInstanceID
            );
            _view.Render(
                new PlanetSectorWindowRenderData(
                    "Sesswenna",
                    null,
                    transits: new[] { shared, shared, otherRoute },
                    sectorOrigin: origin
                )
            );

            Transform root = GetField<RectTransform>("planetsRoot");
            Assert.AreEqual(2, root.Find("TransitIcons").childCount);
            Assert.AreEqual(2, root.Find("TransitLines").childCount);
        }

        [Test]
        public void Render_OffscreenEndpoints_ClipsCrossingRouteAndSkipsUnrelatedRoute()
        {
            MapTransitRenderData crossing = new(
                new Vector2Int(20, 90),
                new Vector2Int(20, -50),
                Color.green,
                _fleetTexture,
                default
            );
            MapTransitRenderData outside = new(
                new Vector2Int(-20, 90),
                new Vector2Int(-20, -50),
                Color.red,
                _fleetTexture,
                default
            );
            _view.Render(
                new PlanetSectorWindowRenderData(
                    "Sesswenna",
                    null,
                    transits: new[] { crossing, outside }
                )
            );
            Transform root = GetField<RectTransform>("planetsRoot");
            Assert.AreEqual(0, root.Find("TransitIcons").childCount);
            Transform lines = root.Find("TransitLines");
            Assert.AreEqual(1, lines.childCount);
            RectTransform line = (RectTransform)lines.GetChild(0);
            Rect area = _view.GetPlanetAreaSourceRect();
            Assert.AreEqual(area.yMax, -line.anchoredPosition.y, 0.001f);
            Assert.AreEqual(area.height, line.sizeDelta.x, 0.001f);
            Assert.AreEqual(90f, line.localEulerAngles.z, 0.001f);
        }

        [Test]
        public void Render_PlanetsCreatedAfterTheWindowIsThemed_UseTheEditedPlanetImageSize()
        {
            var layer = new InterfaceLayer
            {
                ID = "PlanetSectorPlanet/PlanetImage",
                Width = 23,
                Height = 17,
            };
            InterfaceLayerBinding.Apply(_rootObject, new[] { layer });
            _view.Render(
                new PlanetSectorWindowRenderData(
                    "Sesswenna",
                    new[]
                    {
                        CreatePlanet(0, Vector2Int.zero, "Coruscant"),
                        CreatePlanet(1, new Vector2Int(100, 80), "Corellia"),
                    }
                )
            );
            Canvas.ForceUpdateCanvases();
            var planets = GetPlanetViews();
            Assert.That(planets, Has.Count.EqualTo(2));
            foreach (var planet in planets)
                Assert.That(
                    GetPlanetField<RawImage>(planet, "planetImage").rectTransform.rect.size,
                    Is.EqualTo(new Vector2(23, 17))
                );
        }

        [Test]
        public void Render_MultiplePlanets_AppliesTitleProjectionAndStableViewNames()
        {
            PlanetSectorPlanetRenderData first = CreatePlanet(0, new Vector2Int(0, 0), "Coruscant");
            PlanetSectorPlanetRenderData second = CreatePlanet(
                1,
                new Vector2Int(100, 80),
                "Corellia"
            );

            _view.Render(new PlanetSectorWindowRenderData("Sesswenna", new[] { first, second }));

            Assert.AreEqual("Sesswenna", GetField<TextMeshProUGUI>("sectorNameTextField").text);
            List<PlanetSectorPlanetView> planets = GetPlanetViews();
            Assert.AreEqual(2, planets.Count);
            Assert.AreEqual("Planet0", planets[0].name);
            Assert.AreEqual("Planet1", planets[1].name);
            Assert.IsTrue(planets[0].gameObject.activeSelf);
            Assert.IsTrue(planets[1].gameObject.activeSelf);
            Assert.AreEqual(
                ProjectPlanetPosition(first.GalaxyOffset),
                GetPlanetImagePosition(planets[0])
            );
            Assert.AreEqual(
                ProjectPlanetPosition(second.GalaxyOffset),
                GetPlanetImagePosition(planets[1])
            );
            Assert.IsTrue(_view.gameObject.activeSelf);
        }

        [Test]
        public void Render_ShorterSnapshot_ReusesAndHidesSurplusPlanetViews()
        {
            _view.Render(
                new PlanetSectorWindowRenderData(
                    "Sesswenna",
                    new[]
                    {
                        CreatePlanet(0, Vector2Int.zero, "Coruscant"),
                        CreatePlanet(1, new Vector2Int(100, 80), "Corellia"),
                    }
                )
            );
            List<PlanetSectorPlanetView> original = new List<PlanetSectorPlanetView>(
                GetPlanetViews()
            );

            _view.Render(
                new PlanetSectorWindowRenderData(
                    "Sesswenna",
                    new[] { CreatePlanet(0, Vector2Int.zero, "Coruscant") }
                )
            );

            List<PlanetSectorPlanetView> planets = GetPlanetViews();
            Assert.AreEqual(2, planets.Count);
            Assert.AreSame(original[0], planets[0]);
            Assert.AreSame(original[1], planets[1]);
            Assert.IsTrue(planets[0].gameObject.activeSelf);
            Assert.IsFalse(planets[1].gameObject.activeSelf);
        }

        [Test]
        public void TryCreateElement_RenderedFleetRaycast_ReturnsSemanticElement()
        {
            _view.Render(
                new PlanetSectorWindowRenderData(
                    "Sesswenna",
                    new[] { CreatePlanet(0, Vector2Int.zero, "Coruscant") }
                )
            );
            PlanetSectorPlanetView planet = GetPlanetViews()[0];
            RawImage fleetImage = GetPlanetField<RawImage>(planet, "fleetImage");
            PointerEventData eventData = CreatePointerEvent(
                fleetImage.gameObject,
                PointerEventData.InputButton.Left,
                1
            );

            bool found = _view.TryCreateElement(eventData, out PlanetSectorWindowElement element);

            Assert.IsTrue(found);
            Assert.AreEqual(0, element.PlanetIndex);
            Assert.AreEqual(PlanetIcon.Fleet, element.Icon);
            Assert.IsFalse(element.PlanetImage);
        }

        [Test]
        public void TryGetFleetDragPreview_RenderedFleet_ReturnsPressedTextureAndIconGeometry()
        {
            _view.Render(
                new PlanetSectorWindowRenderData(
                    "Sesswenna",
                    new[] { CreatePlanet(0, Vector2Int.zero, "Coruscant") }
                )
            );
            PlanetSectorPlanetView planet = GetPlanetViews()[0];
            RectInt iconBounds = GetSourceRect(
                GetPlanetField<RawImage>(planet, "fleetImage").transform
            );

            bool found = _view.TryGetFleetDragPreview(
                new PlanetSectorWindowElement(0, PlanetIcon.Fleet, false),
                100,
                50,
                120,
                80,
                out DragPreview preview
            );

            Assert.IsTrue(found);
            Assert.AreSame(_pressedTexture, preview.Texture);
            Assert.AreEqual(iconBounds.width, preview.Width);
            Assert.AreEqual(iconBounds.height, preview.Height);
        }

        [Test]
        public void TryGetFleetDragPreview_NonFleetOrMissingPlanet_ReturnsFalse()
        {
            _view.Render(
                new PlanetSectorWindowRenderData(
                    "Sesswenna",
                    new[] { CreatePlanet(0, Vector2Int.zero, "Coruscant") }
                )
            );

            bool planetFound = _view.TryGetFleetDragPreview(
                new PlanetSectorWindowElement(0, PlanetIcon.None, true),
                0,
                0,
                0,
                0,
                out DragPreview planetPreview
            );
            bool missingFound = _view.TryGetFleetDragPreview(
                new PlanetSectorWindowElement(10, PlanetIcon.Fleet, false),
                0,
                0,
                0,
                0,
                out DragPreview missingPreview
            );

            Assert.IsFalse(planetFound);
            Assert.IsNull(planetPreview);
            Assert.IsFalse(missingFound);
            Assert.IsNull(missingPreview);
        }

        [Test]
        public void TryGetHeadquartersDragPreview_RenderedHeadquarters_ReturnsOverlayGeometry()
        {
            _view.Render(
                new PlanetSectorWindowRenderData(
                    "Sesswenna",
                    new[] { CreatePlanet(0, Vector2Int.zero, "Coruscant", _headquartersTexture) }
                )
            );
            PlanetSectorPlanetView planet = GetPlanetViews()[0];
            RectInt imageBounds = GetSourceRect(
                GetPlanetField<RawImage>(planet, "headquartersImage").transform
            );

            bool found = _view.TryGetHeadquartersDragPreview(
                new PlanetSectorWindowElement(0, PlanetIcon.None, true),
                100,
                50,
                120,
                80,
                out DragPreview preview
            );

            Assert.IsTrue(found);
            Assert.AreSame(_headquartersTexture, preview.Texture);
            Assert.AreEqual(imageBounds.width, preview.Width);
            Assert.AreEqual(imageBounds.height, preview.Height);
        }

        [Test]
        public void PlanetInteraction_RenderedChild_ForwardsAllSemanticEvents()
        {
            _view.Render(
                new PlanetSectorWindowRenderData(
                    "Sesswenna",
                    new[] { CreatePlanet(0, Vector2Int.zero, "Coruscant") }
                )
            );
            PlanetSectorPlanetView planet = GetPlanetViews()[0];
            RawImage fleetImage = GetPlanetField<RawImage>(planet, "fleetImage");
            PointerEventData eventData = CreatePointerEvent(
                fleetImage.gameObject,
                PointerEventData.InputButton.Left,
                1
            );
            int hoveredCount = 0;
            int hoverClearedCount = 0;
            int pressedCount = 0;
            int clickedCount = 0;
            int releasedCount = 0;
            _view.Hovered += (_, _, _) => hoveredCount++;
            _view.HoverCleared += _ => hoverClearedCount++;
            _view.Pressed += (_, _, _) => pressedCount++;
            _view.Clicked += (_, _, _) => clickedCount++;
            _view.Released += (_, _, _) => releasedCount++;

            planet.OnPointerEnter(eventData);
            planet.OnPointerDown(eventData);
            planet.OnPointerClick(eventData);
            planet.OnPointerExit(eventData);

            Assert.AreEqual(1, hoveredCount);
            Assert.AreEqual(1, hoverClearedCount);
            Assert.AreEqual(1, pressedCount);
            Assert.AreEqual(1, clickedCount);
            Assert.AreEqual(1, releasedCount);
        }

        [TestCase("energyBarBackgroundImage", "Energy Consumption 2/4")]
        [TestCase("rawBarBackgroundImage", "Raw Materials 2/4")]
        [TestCase("supportBarBackgroundImage", "Popular Support 50/100")]
        public void PlanetStatusBar_Hover_ShowsCreamTooltip(
            string barImageField,
            string expectedText
        )
        {
            _view.Render(
                new PlanetSectorWindowRenderData(
                    "Sesswenna",
                    new[] { CreatePlanet(0, Vector2Int.zero, "Coruscant") }
                )
            );
            PlanetSectorPlanetView planet = GetPlanetViews()[0];
            Image barImage = GetPlanetField<Image>(planet, barImageField);
            PointerEventData eventData = CreatePointerEvent(
                barImage.gameObject,
                PointerEventData.InputButton.Left,
                1
            );

            float hoverStartTime = Time.unscaledTime;
            planet.OnPointerEnter(eventData);

            _view.AdvanceStatusBarHover(hoverStartTime + HoverTooltip.HoverDelaySeconds - 0.01f);

            Assert.IsNull(_view.transform.Find("StatusBarHoverLabel"));

            _view.AdvanceStatusBarHover(float.PositiveInfinity);

            RectTransform labelRoot = _view.transform.Find("StatusBarHoverLabel") as RectTransform;
            Image labelBackground = labelRoot.Find("Background").GetComponent<Image>();
            TextMeshProUGUI labelText = labelRoot.Find("Text").GetComponent<TextMeshProUGUI>();
            Assert.IsTrue(labelRoot.gameObject.activeSelf);
            Assert.AreEqual(expectedText, labelText.text);
            Assert.AreEqual(Color.black, labelRoot.GetComponent<Image>().color);
            Assert.AreEqual(new Color32(255, 255, 225, 255), (Color32)labelBackground.color);
            Assert.AreSame(_view.transform, labelRoot.parent);
            Assert.AreEqual(_view.transform.childCount - 1, labelRoot.GetSiblingIndex());

            planet.OnPointerExit(eventData);

            Assert.IsFalse(labelRoot.gameObject.activeSelf);
        }

        [Test]
        public void PlanetStatusBar_HoverExitBeforeDelay_DoesNotShowTooltip()
        {
            _view.Render(
                new PlanetSectorWindowRenderData(
                    "Sesswenna",
                    new[] { CreatePlanet(0, Vector2Int.zero, "Coruscant") }
                )
            );
            PlanetSectorPlanetView planet = GetPlanetViews()[0];
            Image barImage = GetPlanetField<Image>(planet, "energyBarBackgroundImage");
            PointerEventData eventData = CreatePointerEvent(
                barImage.gameObject,
                PointerEventData.InputButton.Left,
                1
            );

            planet.OnPointerEnter(eventData);
            planet.OnPointerExit(eventData);
            _view.AdvanceStatusBarHover(float.PositiveInfinity);

            Assert.IsNull(_view.transform.Find("StatusBarHoverLabel"));
        }

        [Test]
        public void OnDestroy_RenderedChildren_UnbindsEventsAndRaisesDestroyedEvent()
        {
            _view.Render(
                new PlanetSectorWindowRenderData(
                    "Sesswenna",
                    new[] { CreatePlanet(0, Vector2Int.zero, "Coruscant") }
                )
            );
            PlanetSectorPlanetView planet = GetPlanetViews()[0];
            RawImage fleetImage = GetPlanetField<RawImage>(planet, "fleetImage");
            PointerEventData eventData = CreatePointerEvent(
                fleetImage.gameObject,
                PointerEventData.InputButton.Left,
                2
            );
            PlanetSectorWindowView destroyedView = null;
            int clickedCount = 0;
            _view.Destroyed += view => destroyedView = view;
            _view.Clicked += (_, _, _) => clickedCount++;

            UIComponentTestHelper.InvokeLifecycle(_view, "OnDestroy");
            planet.OnPointerClick(eventData);

            Assert.AreSame(_view, destroyedView);
            Assert.AreEqual(0, clickedCount);
        }

        /// <summary>
        /// Creates planet.
        /// </summary>
        /// <param name="index">The index.</param>
        /// <param name="offset">The offset.</param>
        /// <param name="name">The name.</param>
        /// <param name="headquartersTexture">The optional headquarters overlay texture.</param>
        /// <returns>The created planet.</returns>
        private PlanetSectorPlanetRenderData CreatePlanet(
            int index,
            Vector2Int offset,
            string name,
            Texture2D headquartersTexture = null
        )
        {
            PlanetSectorBarRenderData energy = new PlanetSectorBarRenderData(
                true,
                4,
                2,
                0f,
                Color.green,
                Color.red,
                Color.black,
                "Energy Consumption 2/4"
            );
            PlanetSectorBarRenderData rawMaterials = new PlanetSectorBarRenderData(
                true,
                4,
                2,
                0f,
                Color.green,
                Color.red,
                Color.black,
                "Raw Materials 2/4"
            );
            PlanetSectorBarRenderData continuous = new PlanetSectorBarRenderData(
                true,
                0,
                0,
                0.5f,
                Color.green,
                Color.clear,
                Color.black,
                "Popular Support 50/100"
            );
            return new PlanetSectorPlanetRenderData(
                index,
                offset,
                _planetTexture,
                null,
                null,
                null,
                null,
                null,
                _fleetTexture,
                _pressedTexture,
                null,
                null,
                headquartersTexture,
                name,
                Color.yellow,
                PlanetIcon.None,
                PlanetIcon.None,
                energy,
                rawMaterials,
                continuous
            );
        }

        /// <summary>
        /// Projects planet position.
        /// </summary>
        /// <param name="offset">The offset.</param>
        /// <returns>The result of project planet position.</returns>
        private Vector2Int ProjectPlanetPosition(Vector2Int offset)
        {
            RectInt windowBounds = GetSourceRect(_view.transform);
            float sourceRange = GetField<float>("galaxyProjectionSourceRange");
            float projectionWidth = GetField<float>("galaxyProjectionWidth");
            float projectionHeight = GetField<float>("galaxyProjectionHeight");
            float coordinateRange = GetField<float>("sectorCoordinateRange");
            float scaleX = GetField<float>("sectorCoordinateScaleX");
            float scaleY = GetField<float>("sectorCoordinateScaleY");
            int offsetY = GetField<int>("planetPositionOffsetY");
            float localX =
                projectionWidth == 0f ? offset.x : offset.x * sourceRange / projectionWidth;
            float localY =
                projectionHeight == 0f ? offset.y : offset.y * sourceRange / projectionHeight;
            return new Vector2Int(
                Mathf.FloorToInt(localX / coordinateRange * scaleX * windowBounds.width),
                Mathf.FloorToInt(localY / coordinateRange * scaleY * windowBounds.height) + offsetY
            );
        }

        /// <summary>
        /// Gets planet image position.
        /// </summary>
        /// <param name="planet">The planet.</param>
        /// <returns>The requested planet image position.</returns>
        private static Vector2Int GetPlanetImagePosition(PlanetSectorPlanetView planet)
        {
            RectInt bounds = planet.GetRenderedPlanetImageSourceRect();
            return new Vector2Int(bounds.x, bounds.y);
        }

        /// <summary>
        /// Gets planet views.
        /// </summary>
        /// <returns>The requested planet views.</returns>
        private List<PlanetSectorPlanetView> GetPlanetViews()
        {
            return GetField<List<PlanetSectorPlanetView>>("planetViews");
        }

        /// <summary>
        /// Gets field.
        /// </summary>
        /// <param name="fieldName">The field name.</param>
        /// <typeparam name="T">The t type.</typeparam>
        /// <returns>The requested field.</returns>
        private T GetField<T>(string fieldName)
        {
            return (T)
                typeof(PlanetSectorWindowView)
                    .GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic)
                    .GetValue(_view);
        }

        /// <summary>
        /// Gets planet field.
        /// </summary>
        /// <param name="view">The view.</param>
        /// <param name="fieldName">The field name.</param>
        /// <typeparam name="T">The t type.</typeparam>
        /// <returns>The requested planet field.</returns>
        private static T GetPlanetField<T>(PlanetSectorPlanetView view, string fieldName)
        {
            return (T)
                typeof(PlanetSectorPlanetView)
                    .GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic)
                    .GetValue(view);
        }

        /// <summary>
        /// Gets source rect.
        /// </summary>
        /// <param name="transform">The transform.</param>
        /// <returns>The requested source rect.</returns>
        private static RectInt GetSourceRect(Transform transform)
        {
            return UILayout.GetSourceRect(transform as RectTransform);
        }

        /// <summary>
        /// Creates pointer event.
        /// </summary>
        /// <param name="target">The target.</param>
        /// <param name="button">The button.</param>
        /// <param name="clickCount">The click count.</param>
        /// <returns>The created pointer event.</returns>
        private static PointerEventData CreatePointerEvent(
            GameObject target,
            PointerEventData.InputButton button,
            int clickCount
        )
        {
            return new PointerEventData(null)
            {
                button = button,
                clickCount = clickCount,
                position = new Vector2(-10000f, -10000f),
                pointerCurrentRaycast = new RaycastResult { gameObject = target },
                pointerPressRaycast = new RaycastResult { gameObject = target },
            };
        }
    }
}
