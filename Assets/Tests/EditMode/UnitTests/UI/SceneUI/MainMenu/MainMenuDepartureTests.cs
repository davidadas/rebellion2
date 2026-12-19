using System.Linq;
using NUnit.Framework;
using Rebellion.Game;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Rebellion.Tests.UI.SceneUI.MainMenu
{
    [TestFixture]
    [Category("RequiresMedia")]
    public class MainMenuDepartureTests
    {
        private const string _prefabPath = "Assets/Prefabs/UI/MainMenu/MainMenuRoot.prefab";
        private GameObject _root;
        private MainMenuView _view;
        private MainMenuDeparture _departure;
        private Camera _camera;
        private RectTransform _viewport;
        private RawImage _planet;

        /// <summary>
        /// Sizes the prefab's detached canvas so its responsive layout has a reference frame.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _root = PrefabUtility.LoadPrefabContents(_prefabPath);
            _view = _root.GetComponentInChildren<MainMenuView>(true);
            _departure = _root.GetComponentInChildren<MainMenuDeparture>(true);
            _camera = _root.transform.Find("PlanetRig/Camera").GetComponent<Camera>();
            _viewport = (RectTransform)_root.transform.Find("UI/Canvas/Viewport");
            RectTransform canvas = (RectTransform)_viewport.parent;
            canvas.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
            canvas.localScale = Vector3.one;
            canvas.sizeDelta = new Vector2(
                MainMenuLayout.ReferenceWidth,
                MainMenuLayout.ReferenceHeight
            );
            LayoutRebuilder.ForceRebuildLayoutImmediate(canvas);
            _planet = _viewport.Find("SpaceBackdrop/Planet").GetComponent<RawImage>();
        }

        /// <summary>
        /// Releases the flight materials and the isolated menu.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            _departure.Restore();
            PrefabUtility.UnloadPrefabContents(_root);
        }

        [TestCase("FNEMP1", -1f)]
        [TestCase("FNALL1", 1f)]
        public void Advance_FactionButton_BanksAndTravelsTowardSelectedSide(string id, float side)
        {
            Transform eye = _camera.transform;
            Vector3 origin = eye.position;
            Vector3 right = eye.right;
            _departure.Begin(_view.GetFactionButton(id));
            _departure.Advance(0.8f);

            Assert.Greater(side * Vector3.Dot(eye.position - origin, right), 0f);
            Assert.Greater(side * Vector3.Dot(eye.forward, right), 0f);
            Assert.Greater(side * Vector3.Dot(eye.up, right), 0f);
        }

        [Test]
        public void Advance_SwappedFactions_TurnsTowardButtonInsteadOfFactionDefault()
        {
            _view.RenderFactions(
                new[] { "FNALL1", "FNEMP1" },
                new FactionThemeLibrary(TestContent.Data.FactionThemes)
            );
            Vector3 right = _camera.transform.right;
            _departure.Begin(_view.GetFactionButton("FNALL1"));
            _departure.Advance(1f);

            Assert.Less(Vector3.Dot(_camera.transform.forward, right), 0f);
        }

        [TestCase("FNEMP1")]
        [TestCase("FNALL1")]
        public void Advance_BeforeJump_PlanetIsOutsideTheCameraFrustum(string id)
        {
            Renderer planet = _root
                .transform.Find("PlanetRig/Pivot/Pelagos")
                .GetComponent<Renderer>();
            _departure.Begin(_view.GetFactionButton(id));
            _departure.Advance(2f);

            Assert.IsTrue(_planet.enabled);
            Plane[] planes = GeometryUtility.CalculateFrustumPlanes(_camera);
            Assert.IsTrue(
                planes.Any(plane =>
                    plane.GetDistanceToPoint(planet.bounds.center) < -planet.bounds.extents.x
                )
            );
        }

        [TestCase(2.1f)]
        [TestCase(2.3f)]
        public void Advance_TurnEnds_SignalsJumpOnce(float elapsed)
        {
            int jumps = 0;
            _departure.JumpStarted += () => jumps++;
            _departure.Begin(_view.GetFactionButton("FNALL1"));
            _departure.Advance(2f);
            Assert.AreEqual(0, jumps);

            _departure.Advance(elapsed - 2f);
            Assert.AreEqual(1, jumps);
            _departure.Advance(0f);
            _departure.Advance(1f);
            Assert.AreEqual(1, jumps);
        }

        [Test]
        public void Restore_InterruptedTurn_OnlySignalsJumpOnNextFlight()
        {
            int jumps = 0;
            _departure.JumpStarted += () => jumps++;
            _departure.Begin(_view.GetFactionButton("FNALL1"));
            _departure.Advance(2f);
            _departure.Restore();
            _departure.Advance(1f);
            Assert.AreEqual(0, jumps);

            _departure.Begin(_view.GetFactionButton("FNEMP1"));
            _departure.Advance(2.1f);
            Assert.AreEqual(1, jumps);
        }

        [Test]
        public void Advance_ImageOverride_SlidesOutOfTheWindow()
        {
            _planet.texture = Texture2D.whiteTexture;
            Vector2 position = _planet.rectTransform.anchoredPosition;
            _departure.Begin(_view.GetFactionButton("FNEMP1"));
            _departure.Advance(1f);

            Assert.Greater(_planet.rectTransform.anchoredPosition.x, position.x);
            Assert.Less(_planet.rectTransform.anchoredPosition.y, position.y);
            _departure.Advance(1.2f);
            Assert.IsFalse(_planet.enabled);
        }

        [Test]
        public void Advance_EndOfJump_FadesTheWholeScreenBeforeLoading()
        {
            RawImage fade = _viewport.parent.Find("DepartureFade").GetComponent<RawImage>();
            Assert.IsFalse(fade.raycastTarget);
            Assert.Greater(fade.transform.GetSiblingIndex(), _viewport.GetSiblingIndex());
            Assert.AreEqual(
                ((RectTransform)_viewport.parent).rect.size,
                fade.rectTransform.rect.size
            );

            _departure.Begin(_view.GetFactionButton("FNEMP1"));
            Assert.IsFalse(_departure.Advance(3.4f));
            Assert.AreEqual(0f, fade.color.a, 0.001f);
            Assert.IsFalse(_departure.Advance(0.6f));
            Assert.AreEqual(0.5f, fade.color.a, 0.001f);
            Assert.IsTrue(_departure.Advance(0.6f));
            Assert.AreEqual(Color.black, fade.color);
            Assert.IsFalse(_departure.Advance(2f));
            Assert.AreEqual(Color.black, fade.color);
        }

        [Test]
        public void Advance_SecondClickDuringTurn_HandsOffOnlyOnceAfterTheJump()
        {
            _departure.Begin(_view.GetFactionButton("FNEMP1"));
            Assert.IsFalse(_departure.Advance(1.5f));
            _departure.Begin(_view.GetFactionButton("FNALL1"));
            Assert.IsFalse(_departure.Advance(1.5f));
            Assert.IsTrue(_departure.Advance(2f));
            Assert.IsFalse(_departure.Advance(5f));
        }

        [Test]
        public void Restore_InterruptedLaunch_RestoresControlsCameraAndMaterials()
        {
            CanvasGroup input = _viewport.GetComponent<CanvasGroup>();
            RawImage sky = _viewport.Find("SpaceBackdrop/Starfield").GetComponent<RawImage>();
            Image cockpit = _viewport.Find("Cockpit").GetComponent<Image>();
            Material initialSky = sky.material;
            Material initialCockpit = cockpit.material;
            Vector3 position = _camera.transform.position;
            Quaternion orientation = _camera.transform.rotation;

            _departure.Begin(_view.GetFactionButton("FNALL1"));
            _departure.Advance(5f);
            Assert.IsFalse(input.interactable || input.blocksRaycasts);
            Assert.AreNotSame(initialSky, sky.material);
            _departure.Restore();

            Assert.IsFalse(_departure.IsActive);
            Assert.IsTrue(input.interactable && input.blocksRaycasts);
            Assert.IsTrue(_planet.enabled);
            Assert.AreEqual(position, _camera.transform.position);
            Assert.Less(Quaternion.Angle(orientation, _camera.transform.rotation), 0.01f);
            Assert.AreSame(initialSky, sky.material);
            Assert.AreSame(initialCockpit, cockpit.material);
            Assert.AreEqual(
                Color.clear,
                _viewport.parent.Find("DepartureFade").GetComponent<RawImage>().color
            );
        }
    }
}
