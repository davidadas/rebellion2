using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using Rebellion.Content;
using Rebellion.Game;
using Rebellion.Game.Combat;
using Rebellion.Game.Encyclopedia;
using Rebellion.Game.Results;
using Rebellion.Game.ShipComponents;
using Rebellion.Game.Units;
using Rebellion.Gameplay;
using Rebellion.Multiplayer;
using Rebellion.Multiplayer.Tactical;
using Rebellion.SceneGraph;
using Rebellion.Tactical;
using Rebellion.Tactical.Rendering;
using Rebellion.Tactical.Synchronization;
using Rebellion.Tests.Multiplayer.Tactical;
using Rebellion.Tests.UI.Input;
using Rebellion.UI;
using Rebellion.UI.SceneUI.TacticalCombat;
using Rebellion.Util.Random;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Array = global::System.Array;
using GraphicsDeviceType = global::UnityEngine.Rendering.GraphicsDeviceType;
using Object = global::UnityEngine.Object;
using TacticalCombatPlanner = global::Rebellion.AI.Tactical.TacticalCombatPlanner;
using TextMeshProUGUI = global::TMPro.TextMeshProUGUI;
using Vector3N = System.Numerics.Vector3;

namespace Rebellion.Tests.Tactical.Rendering
{
    [TestFixture]
    [Category("Graphics")]
    [Category("RequiresMedia")]
    public sealed class TacticalCombatRendererTests
    {
        private const string _planetImagePath =
            "Pack/Shared/Planets/tactical-background-white-clouded";

        private TacticalCombatController controller;
        private TacticalCombatView view;
        private ContentPack _pack;
        private FactionThemeLibrary _themes;
        private SpaceCombatTheme _presentation => _themes.GetTheme(null).SpaceCombat;
        private ContentAssets assets;
        private ContentModelCache models;
        private readonly Dictionary<
            TacticalCombatSession,
            TacticalCombatReplicaPlayback
        > playbacks = new();
        private float _audioVolume;
        private bool _audioVolumeCaptured;

        /// <summary>
        /// Opens the shipped catalog once. Each case creates its own battle and asset cache.
        /// </summary>
        [OneTimeSetUp]
        public void LoadPack()
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
                Assert.Ignore("Tactical render targets require a graphics device.");
            _pack = ContentPackLoader.OpenActive();
            _themes = new FactionThemeLibrary(_pack.GameData.FactionThemes);
        }

        /// <summary>
        /// Suppresses tactical audio while the test exercises the real render target.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _audioVolume = AudioListener.volume;
            _audioVolumeCaptured = true;
            AudioListener.volume = 0;
        }

        /// <summary>
        /// Releases owned instances before their cached meshes and textures.
        /// </summary>
        /// <returns>The cleanup sequence.</returns>
        [UnityTearDown]
        public IEnumerator TearDown()
        {
            controller?.Dispose();
            foreach (TacticalCombatReplicaPlayback playback in playbacks.Values)
                playback.Dispose();
            playbacks.Clear();
            if (controller == null && view != null)
                Object.Destroy(view.gameObject);
            yield return null;
            models?.Dispose();
            assets?.Dispose();
            controller = null;
            view = null;
            models = null;
            assets = null;
            if (_audioVolumeCaptured)
                AudioListener.volume = _audioVolume;
            _audioVolumeCaptured = false;
        }

        [Test]
        public void FindMissingParticipantArtwork_MixedModelsAndSprites_IdentifiesMissingArtwork()
        {
            assets = new ContentAssets(_pack.FileResolver);
            models = new ContentModelCache(assets);
            CapitalShip attacker = (CapitalShip)
                _pack.GameData.CapitalShips.Single(ship => ship.TypeID == "CSEM006").CreateCopy();
            CapitalShip defender = (CapitalShip)
                _pack.GameData.CapitalShips.Single(ship => ship.TypeID == "CSAL009").CreateCopy();
            Starfighter fighter = (Starfighter)
                _pack
                    .GameData.Starfighters.First(unit =>
                        unit.Model?.LevelOfDetails?.FirstOrDefault()?.SpritePaths?.Count > 0
                    )
                    .CreateCopy();
            fighter.Model.ModelPath = null;
            CapitalShip station = _pack.GameData.CapitalShips.Single(ship =>
                ship.CanDestroyPlanets
            );
            BaseSceneNode[] participants = { attacker, defender, fighter, station };

            Assert.IsNull(
                TacticalCombatRenderer.FindMissingParticipantArtwork(participants, models, assets)
            );

            string fighterSprite = fighter.Model.LevelOfDetails[0].SpritePaths[0];
            fighter.Model.LevelOfDetails[0].SpritePaths[0] = "Pack/missing-fighter-sprite";
            Assert.That(
                TacticalCombatRenderer.FindMissingParticipantArtwork(participants, models, assets),
                Is.EqualTo(((BaseSceneNode)fighter, "Pack/missing-fighter-sprite"))
            );
            fighter.Model.LevelOfDetails[0].SpritePaths[0] = fighterSprite;
            defender.Model.ModelPath = "Pack/missing-combat-model";
            Assert.That(
                TacticalCombatRenderer.FindMissingParticipantArtwork(participants, models, assets),
                Is.EqualTo(((BaseSceneNode)defender, "Pack/missing-combat-model"))
            );

            defender.Model.ModelPath = "unscoped-combat-model";
            Assert.That(
                TacticalCombatRenderer.FindMissingParticipantArtwork(participants, models, assets),
                Is.EqualTo(((BaseSceneNode)defender, "unscoped-combat-model"))
            );

            defender.Model.ModelPath = " ";
            Assert.That(
                TacticalCombatRenderer
                    .FindMissingParticipantArtwork(participants, models, assets)
                    ?.Participant,
                Is.SameAs(defender)
            );

            defender.Model = null;
            Assert.That(
                TacticalCombatRenderer
                    .FindMissingParticipantArtwork(participants, models, assets)
                    ?.Participant,
                Is.SameAs(defender)
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void FindMissingParticipantArtwork_HybridFighter_RequiresOnlySelectedSprites(
            bool modelHasAllLevels
        )
        {
            string root = Path.Combine(Path.GetTempPath(), $"combat-artwork-{Guid.NewGuid():N}");
            Directory.CreateDirectory(root);
            string file = Path.Combine(root, "fighter.glb");
            try
            {
                string scenes = modelHasAllLevels
                    ? "{\"name\":\"Near\"},{\"name\":\"Middle\"},{\"name\":\"Far\"}"
                    : "{\"name\":\"Near\"}";
                string description = $"{{\"asset\":{{\"version\":\"2.0\"}},\"scenes\":[{scenes}]}}";
                byte[] json = Encoding.UTF8.GetBytes(
                    description.PadRight((description.Length + 3) & ~3)
                );
                using (BinaryWriter writer = new(File.Create(file)))
                {
                    writer.Write(0x46546c67);
                    writer.Write(2);
                    writer.Write(20 + json.Length);
                    writer.Write(json.Length);
                    writer.Write(0x4e4f534a);
                    writer.Write(json);
                }

                using ContentAssets fixtureAssets = new(new ContentFileResolver(root, root));
                using ContentModelCache fixtureModels = new(fixtureAssets);
                Starfighter fighter = new()
                {
                    Model = new ShipModel
                    {
                        ModelPath = "Pack/fighter",
                        LevelOfDetails = new()
                        {
                            new() { Scene = "Near" },
                            new()
                            {
                                Scene = "Middle",
                                MaxScreenHeight = 0.2f,
                                SpritePaths = new() { "Pack/missing-sprite" },
                            },
                        },
                    },
                };

                var missing = TacticalCombatRenderer.FindMissingParticipantArtwork(
                    new[] { fighter },
                    fixtureModels,
                    fixtureAssets
                );

                if (modelHasAllLevels)
                    Assert.That(missing, Is.Null);
                else
                    Assert.That(
                        missing,
                        Is.EqualTo(((BaseSceneNode)fighter, "Pack/missing-sprite"))
                    );
            }
            finally
            {
                File.Delete(file);
                Directory.Delete(root);
            }
        }

        [UnityTest]
        public IEnumerator PreloadParticipantArtwork_BadModel_IdentifiesShipAfterFileCheck(
            [Values(false, true)] bool removeAfterCheck
        )
        {
            string root = Path.Combine(Path.GetTempPath(), $"combat-artwork-{Guid.NewGuid():N}");
            Directory.CreateDirectory(root);
            string file = Path.Combine(root, "ship.glb");
            try
            {
                File.WriteAllBytes(file, Array.Empty<byte>());
                using ContentAssets fixtureAssets = new(new ContentFileResolver(root, root));
                using ContentModelCache fixtureModels = new(fixtureAssets);
                CapitalShip ship = new() { Model = new ShipModel { ModelPath = "Pack/ship" } };

                Assert.IsNull(
                    TacticalCombatRenderer.FindMissingParticipantArtwork(
                        new[] { ship },
                        fixtureModels,
                        fixtureAssets
                    )
                );
                if (removeAfterCheck)
                    File.Delete(file);
                Task preload = TacticalCombatRenderer.PreloadParticipantArtworkAsync(
                    new[] { ship },
                    fixtureModels,
                    fixtureAssets,
                    CancellationToken.None
                );
                yield return new WaitUntil(() => preload.IsCompleted);

                Assert.That(preload.IsFaulted, Is.True);
                var failure =
                    preload.Exception.GetBaseException()
                    as TacticalCombatRenderer.ParticipantArtworkLoadException;
                Assert.That(failure, Is.Not.Null);
                Assert.That(failure.Participant, Is.SameAs(ship));
                Assert.That(failure.Message, Does.Contain("Pack/ship"));
            }
            finally
            {
                File.Delete(file);
                Directory.Delete(root);
            }
        }

        [UnityTest]
        public IEnumerator ViewportScroll_AssignedToNextShip_OnlyZoomsWithZoomBinding()
        {
            InputTestFixture input = new();
            input.Setup();
            QueuedMouseTestEventSystem events = null;
            try
            {
                InputSystem.settings.shortcutKeysConsumeInput = true;
                Mouse mouse = InputSystem.AddDevice<Mouse>();
                Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
                TacticalCombatSession encounter = CreateEncounter(_pack.GameData);
                yield return PrepareController(encounter);
                encounter.IsPaused = true;
                Canvas.ForceUpdateCanvases();
                controller.Advance(0);
                events = CreateQueuedMouseEventSystem(5);
                Camera camera = view.Renderer.Camera;
                Vector3 anchor = GetBattlePlanePoint(camera, encounter.BattleDepth);
                Vector2 cursor = camera.WorldToViewportPoint(anchor);
                PointerEventData pointer = RaycastViewport(events, cursor);
                InputManager manager = view.GetComponent<InputManager>();
                InputAction next = manager.Asset.FindAction("Tactical/NextShip", true);
                int inspections = 0;
                SelectInspectionButton(encounter).onClick.AddListener(() => inspections++);
                float before = camera.fieldOfView;
                var legacy = events.GetComponent<QueuedMouseTestInput>();
                legacy.Position = pointer.position;
                void ScrollUp(bool releaseControl = false, float amount = 1f)
                {
                    legacy.Scroll = Vector2.up * amount;
                    InputSystem.QueueStateEvent(
                        mouse,
                        new MouseState { position = pointer.position, scroll = Vector2.up * amount }
                    );
                    if (releaseControl)
                        InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                    InputSystem.Update();
                    events.ProcessFrame();
                    controller.Advance(0.5f);
                    legacy.Scroll = Vector2.zero;
                    SampleMouse(events, mouse, pointer.position, 0);
                }

                next.ApplyBindingOverride(0, "<Mouse>/scroll/up");
                manager.LoadBindingOverrides(manager.SaveBindingOverrides());
                ScrollUp(amount: 0.75f);
                controller.SetApplicationMenuOpen(true);
                controller.SetApplicationMenuOpen(false);
                ScrollUp(amount: 0.25f);
                Assert.Zero(inspections, "A partial step must not carry through the menu.");
                for (int n = 0; n < 3; n++)
                    ScrollUp(amount: 0.25f);
                Assert.AreEqual(1, inspections);
                Assert.AreEqual(before, camera.fieldOfView);

                manager.LoadBindingOverrides(string.Empty);
                int chord = next.bindings.IndexOf(binding => binding.name == "SecondaryChord");
                next.ApplyBindingOverride(chord + 2, "<Keyboard>/ctrl");
                next.ApplyBindingOverride(chord + 1, "<Mouse>/scroll/up");
                SendKeys(keyboard, Key.LeftCtrl);
                ScrollUp();
                Assert.AreEqual(2, inspections);
                Assert.AreEqual(before, camera.fieldOfView);

                ScrollUp(releaseControl: true);
                Assert.AreEqual(3, inspections);
                Assert.AreEqual(before, camera.fieldOfView);
                for (int n = 0; n < 4; n++)
                {
                    SendKeys(keyboard, Key.LeftCtrl);
                    ScrollUp(releaseControl: true, amount: 0.25f);
                    Assert.AreEqual(before, camera.fieldOfView);
                }
                Assert.AreEqual(4, inspections);
                Assert.AreEqual(before, camera.fieldOfView);

                // A half step for inspection and one full step for zoom arrive together.
                SendKeys(keyboard, Key.LeftCtrl);
                InputSystem.QueueStateEvent(
                    mouse,
                    new MouseState { position = pointer.position, scroll = Vector2.up * 0.5f }
                );
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                InputSystem.QueueStateEvent(
                    mouse,
                    new MouseState { position = pointer.position, scroll = Vector2.up }
                );
                InputSystem.Update();
                legacy.Scroll = Vector2.up * 1.5f;
                events.ProcessFrame();
                controller.Advance(0.5f);

                Assert.AreEqual(4, inspections);
                float ratio =
                    Mathf.Tan(camera.fieldOfView * Mathf.Deg2Rad * 0.5f)
                    / Mathf.Tan(before * Mathf.Deg2Rad * 0.5f);
                Assert.That(ratio, Is.EqualTo(0.965f).Within(0.0001f));
                AssertViewportPosition(camera, anchor, cursor);
            }
            finally
            {
                DestroyQueuedMouseEventSystem(events);
                input.TearDown();
            }
        }

        [UnityTest]
        public IEnumerator ViewportScroll_UnassignedGesture_CannotStartZoomAfterLateModifier()
        {
            InputTestFixture input = new();
            input.Setup();
            QueuedMouseTestEventSystem events = null;
            try
            {
                InputSystem.settings.shortcutKeysConsumeInput = true;
                Mouse mouse = InputSystem.AddDevice<Mouse>();
                Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
                TacticalCombatSession encounter = CreateEncounter(_pack.GameData);
                yield return PrepareController(encounter);
                encounter.IsPaused = true;
                Canvas.ForceUpdateCanvases();
                controller.Advance(0);
                events = CreateQueuedMouseEventSystem(5);
                Camera camera = view.Renderer.Camera;
                Vector3 anchor = GetBattlePlanePoint(camera, encounter.BattleDepth);
                Vector2 cursor = camera.WorldToViewportPoint(anchor);
                PointerEventData pointer = RaycastViewport(events, cursor);
                InputManager manager = view.GetComponent<InputManager>();
                InputAction zoom = manager.Asset.FindAction("Tactical/ZoomIn", true);
                var legacy = events.GetComponent<QueuedMouseTestInput>();
                legacy.Position = pointer.position;
                InputManager.DisableAliases(zoom, "Secondary");
                int chord = zoom.bindings.IndexOf(binding => binding.name == "SecondaryChord");
                zoom.ApplyBindingOverride(
                    zoom.bindings.IndexOf(binding => binding.name == "Secondary"),
                    string.Empty
                );
                zoom.ApplyBindingOverride(chord + 2, "<Keyboard>/ctrl");
                zoom.ApplyBindingOverride(chord + 1, "<Mouse>/scroll/up");
                manager.LoadBindingOverrides(manager.SaveBindingOverrides());
                float before = camera.fieldOfView;
                InputSystem.QueueStateEvent(
                    mouse,
                    new MouseState { position = pointer.position, scroll = Vector2.up }
                );
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.LeftCtrl));
                InputSystem.Update();
                legacy.Scroll = Vector2.up;
                events.ProcessFrame();
                controller.Advance(.5f);
                Assert.AreEqual(before, camera.fieldOfView);
                InputSystem.QueueStateEvent(
                    mouse,
                    new MouseState { position = pointer.position, scroll = Vector2.up }
                );
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                InputSystem.Update();
                events.ProcessFrame();
                controller.Advance(.5f);
                Assert.Less(camera.fieldOfView, before);
            }
            finally
            {
                DestroyQueuedMouseEventSystem(events);
                input.TearDown();
            }
        }

        [UnityTest]
        public IEnumerator ViewportScroll_EasesFractionalZoomAtTheCursorWhilePaused()
        {
            InputTestFixture input = new();
            input.Setup();
            QueuedMouseTestEventSystem events = null;
            try
            {
                Mouse mouse = InputSystem.AddDevice<Mouse>();
                TacticalCombatSession encounter = CreateEncounter(_pack.GameData);
                UserInputSettings settings = new();
                yield return PrepareController(encounter, inputSettings: settings);
                encounter.IsPaused = true;
                Canvas.ForceUpdateCanvases();
                controller.Advance(0);
                events = CreateQueuedMouseEventSystem(5);

                Camera camera = view.Renderer.Camera;
                Vector3 anchor = GetBattlePlanePoint(camera, encounter.BattleDepth);
                Vector2 cursor = camera.WorldToViewportPoint(anchor);
                Assert.IsFalse(view.Renderer.TryPick(cursor, out _, out _));
                float before = camera.fieldOfView;
                PointerEventData pointer = RaycastViewport(events, cursor);
                QueuedMouseTestInput legacyInput = events.GetComponent<QueuedMouseTestInput>();
                legacyInput.Scroll = new Vector2(0, 0.5f);
                SampleMouse(events, mouse, pointer.position, 0);
                legacyInput.Scroll = Vector2.zero;

                Assert.AreEqual(before, camera.fieldOfView);
                for (int frame = 0; frame < 6; frame++)
                {
                    float previous = camera.fieldOfView;
                    SampleMouse(events, mouse, pointer.position, 0);
                    controller.Advance(1f / 60);
                    Assert.Less(camera.fieldOfView, previous);
                    AssertViewportPosition(camera, anchor, cursor);
                }

                float inProgress = camera.fieldOfView;
                controller.Advance(0.5f);
                float narrowed = camera.fieldOfView;
                Assert.Less(narrowed, inProgress);
                float ratio =
                    Mathf.Tan(narrowed * Mathf.Deg2Rad * 0.5f)
                    / Mathf.Tan(before * Mathf.Deg2Rad * 0.5f);
                Assert.That(ratio, Is.EqualTo(Mathf.Sqrt(0.965f)).Within(0.0001f));
                AssertViewportPosition(camera, anchor, cursor);
                Assert.IsTrue(encounter.IsPaused);

                SampleMouse(events, mouse, pointer.position, 0);
                controller.Advance(0.5f);
                Assert.AreEqual(narrowed, camera.fieldOfView);

                pointer.scrollDelta = new Vector2(0, -0.5f);
                view.OnScroll(pointer);
                controller.Advance(0.5f);
                Assert.That(camera.fieldOfView, Is.EqualTo(before).Within(0.001f));
                AssertViewportPosition(camera, anchor, cursor);

                settings.TacticalZoomSpeed = 2;
                settings.TacticalInvertZoom = true;
                view.OnScroll(pointer);
                controller.Advance(0.5f);
                ratio =
                    Mathf.Tan(camera.fieldOfView * Mathf.Deg2Rad * 0.5f)
                    / Mathf.Tan(before * Mathf.Deg2Rad * 0.5f);
                Assert.That(ratio, Is.EqualTo(0.965f).Within(0.0001f));
                pointer.scrollDelta = new Vector2(0, 0.5f);
                view.OnScroll(pointer);
                controller.Advance(0.5f);
                Assert.That(camera.fieldOfView, Is.EqualTo(before).Within(0.001f));
                settings.TacticalZoomSpeed = 1;
                settings.TacticalInvertZoom = false;
                pointer.scrollDelta = new Vector2(0, -0.5f);

                float widened = camera.fieldOfView;
                view.OnScroll(pointer);
                controller.SetApplicationMenuOpen(true);
                view.OnScroll(pointer);
                controller.Advance(0.5f);
                Assert.AreEqual(widened, camera.fieldOfView);
                controller.SetApplicationMenuOpen(false);

                pointer.pointerCurrentRaycast = new RaycastResult { gameObject = view.gameObject };
                view.OnScroll(pointer);
                controller.Advance(0.5f);
                Assert.AreEqual(widened, camera.fieldOfView);

                pointer = RaycastViewport(events, cursor);
                pointer.scrollDelta = new Vector2(0, 8);
                view.OnScroll(pointer);
                controller.Advance(1f / 60);
                ratio =
                    Mathf.Tan(camera.fieldOfView * Mathf.Deg2Rad * 0.5f)
                    / Mathf.Tan(widened * Mathf.Deg2Rad * 0.5f);
                Assert.That(ratio, Is.EqualTo(Mathf.Exp(-1.2f / 60)).Within(0.0001f));
                AssertViewportPosition(camera, anchor, cursor);

                for (int frame = 0; frame < 8; frame++)
                {
                    view.OnScroll(pointer);
                    controller.Advance(1f / 60);
                }
                float released = camera.fieldOfView;
                controller.Advance(0.5f);
                float settled = camera.fieldOfView;
                ratio =
                    Mathf.Tan(settled * Mathf.Deg2Rad * 0.5f)
                    / Mathf.Tan(released * Mathf.Deg2Rad * 0.5f);
                Assert.That(ratio, Is.InRange(0.92f, 1f));
                controller.Advance(1f);
                Assert.AreEqual(settled, camera.fieldOfView);
                AssertViewportPosition(camera, anchor, cursor);

                view.OnScroll(pointer);
                controller.Advance(1f / 60);
                float beforeReversal = camera.fieldOfView;
                pointer.scrollDelta = new Vector2(0, -0.5f);
                view.OnScroll(pointer);
                controller.Advance(1f / 60);
                Assert.Greater(camera.fieldOfView, beforeReversal);
            }
            finally
            {
                DestroyQueuedMouseEventSystem(events);
                input.TearDown();
            }
        }

        [UnityTest]
        public IEnumerator ViewportMiddleDrag_WithBoundShortcut_PansOnlyWithoutTheModifier(
            [Values(false, true)] bool zoom
        )
        {
            InputTestFixture input = new();
            input.Setup();
            QueuedMouseTestEventSystem events = null;
            try
            {
                InputSystem.settings.shortcutKeysConsumeInput = true;
                Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
                Mouse mouse = InputSystem.AddDevice<Mouse>();
                TacticalCombatSession encounter = CreateEncounter(_pack.GameData);
                yield return PrepareController(encounter);
                encounter.IsPaused = true;
                Canvas.ForceUpdateCanvases();
                controller.Advance(0);
                events = CreateQueuedMouseEventSystem(5);

                var control = zoom
                    ? TacticalCombatControl.CameraZoomIn
                    : TacticalCombatControl.SaveCamera;
                InputAction shortcut = view.GetComponent<InputManager>()
                    .Asset.FindAction(zoom ? "Tactical/ZoomIn" : "Tactical/SaveCamera", true);
                int chord = shortcut.bindings.IndexOf(binding => binding.name == "SecondaryChord");
                shortcut.ApplyBindingOverride(chord + 1, "<Mouse>/middleButton");
                shortcut.ApplyBindingOverride(chord + 2, "<Keyboard>/ctrl");
                int presses = 0;
                view.GetComponentsInChildren<TacticalCombatHudButton>(true)
                    .Single(button => button.name == control.ToString())
                    .onClick.AddListener(() => presses++);

                Camera camera = view.Renderer.Camera;
                Vector3 initial = camera.transform.position;
                Vector2 cursor = camera.WorldToViewportPoint(
                    GetBattlePlanePoint(camera, encounter.BattleDepth)
                );
                Vector2 start = RaycastViewport(events, cursor).position;
                Vector2 end = ViewportScreenPoint(cursor + new Vector2(0.14f, -0.08f));

                SendKeys(keyboard, Key.LeftCtrl);
                Drag();
                Assert.AreEqual(1, presses);
                Assert.AreEqual(initial, camera.transform.position);
                SendKeys(keyboard);
                Drag();
                Assert.AreEqual(1, presses);
                Assert.AreNotEqual(initial, camera.transform.position);

                void Drag()
                {
                    const ushort middle = 1 << (int)MouseButton.Middle;
                    SampleMouse(events, mouse, start, 0);
                    SampleMouse(events, mouse, start, middle);
                    SampleMouse(events, mouse, end, middle);
                    SampleMouse(events, mouse, end, 0);
                }
            }
            finally
            {
                DestroyQueuedMouseEventSystem(events);
                input.TearDown();
            }
        }

        [UnityTest]
        public IEnumerator ViewportMiddleDrag_PansWithoutChangingTheAngleOrZoom()
        {
            TacticalCombatSession encounter = CreateEncounter(_pack.GameData);
            yield return PrepareController(encounter);
            encounter.IsPaused = true;
            Canvas.ForceUpdateCanvases();
            controller.Advance(0);

            GameObject events = new("Test event system", typeof(EventSystem));
            try
            {
                Camera camera = view.Renderer.Camera;
                Vector3 anchor = GetBattlePlanePoint(camera, encounter.BattleDepth);
                Vector2 cursor = camera.WorldToViewportPoint(anchor);
                Vector2 destination = cursor + new Vector2(0.14f, -0.08f);
                PointerEventData pointer = RaycastViewport(
                    events.GetComponent<EventSystem>(),
                    cursor
                );
                GameObject target = pointer.pointerPressRaycast.gameObject;
                pointer.button = PointerEventData.InputButton.Middle;
                pointer.position = ViewportScreenPoint(destination);
                pointer.delta = pointer.position - ViewportScreenPoint(cursor);
                float fieldOfView = camera.fieldOfView;
                Quaternion rotation = camera.transform.rotation;
                ExecuteEvents.ExecuteHierarchy(target, pointer, ExecuteEvents.dragHandler);

                Assert.AreEqual(fieldOfView, camera.fieldOfView);
                Assert.AreEqual(rotation, camera.transform.rotation);
                AssertViewportPosition(camera, anchor, destination);
            }
            finally
            {
                Object.Destroy(events);
            }
        }

        [UnityTest]
        public IEnumerator PanAway_KeepsVisiblePlanetInsideTheCameraRange()
        {
            InputTestFixture input = new();
            input.Setup();
            try
            {
                Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
                TacticalCombatSession encounter = CreateEncounter(_pack.GameData);
                encounter.IsPaused = true;
                yield return PrepareController(encounter, new PresentationDriver(encounter));
                controller.Advance(0);

                TacticalCombatRenderer renderer = view.Renderer;
                Camera camera = renderer.Camera;
                MeshRenderer planet = renderer
                    .GetComponentsInChildren<MeshRenderer>()
                    .Single(item => item.name == "Planet");
                for (int index = 0; index < 20; index++)
                    renderer.ApplyCameraCommand(TacticalCombatCameraCommand.RotateRight);
                for (int index = 0; index < 5; index++)
                    renderer.ApplyCameraCommand(TacticalCombatCameraCommand.TiltDown);
                Vector3 position = planet.transform.localPosition;
                renderer.Focus(new Vector3N(position.x, position.y, position.z));
                controller.Advance(0);

                float originalFarPlane = camera.farClipPlane;
                Assert.IsTrue(
                    GeometryUtility.TestPlanesAABB(
                        GeometryUtility.CalculateFrustumPlanes(camera),
                        planet.bounds
                    )
                );

                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.S));
                InputSystem.Update();
                for (int frame = 0; frame < 36; frame++)
                    controller.Advance(1f / 6);

                Vector3 projection = camera.WorldToViewportPoint(planet.transform.position);
                Assert.That(projection.x, Is.InRange(0.1f, 0.9f));
                Assert.That(projection.y, Is.InRange(0.1f, 0.9f));
                Assert.Greater(projection.z, originalFarPlane);
                Assert.That(
                    GeometryUtility.TestPlanesAABB(
                        GeometryUtility.CalculateFrustumPlanes(camera),
                        planet.bounds
                    ),
                    Is.True,
                    $"Planet depth {projection.z:F1}, camera range {camera.farClipPlane:F1}."
                );
            }
            finally
            {
                input.TearDown();
            }
        }

        [UnityTest]
        public IEnumerator RightButton_DragOrbitsAndClickPicksOnRelease()
        {
            InputTestFixture input = new();
            input.Setup();
            QueuedMouseTestEventSystem events = null;
            try
            {
                Mouse mouse = InputSystem.AddDevice<Mouse>();
                TacticalCombatSession encounter = CreateEncounter(_pack.GameData);
                encounter.IsPaused = true;
                CombatUnit target = encounter.GetUnit("ALCS008");
                target.Unit.TypeID = "custom-ship";
                ((CapitalShip)target.Unit).Model = null;
                target.HullDimensions = new Vector3N(2, 3, 4);
                target.Position = Vector3N.Zero;
                UserInputSettings settings = new();
                yield return PrepareController(
                    encounter,
                    new PresentationDriver(encounter),
                    inputSettings: settings
                );
                Canvas.ForceUpdateCanvases();
                controller.Advance(0);
                events = CreateQueuedMouseEventSystem(5);

                Vector2 point = view.Renderer.Project(target.Position);
                Assert.IsTrue(
                    view.Renderer.TryPickNeighborhood(point, true, out CombatUnit picked, out _)
                );
                Assert.AreSame(target, picked);
                Vector2 start = RaycastViewport(events, point).position;
                Vector2 end = ViewportScreenPoint(point + new Vector2(0.15f, 0.1f));
                Camera camera = view.Renderer.Camera;
                Vector3 originalAngles = camera.transform.eulerAngles;

                const ushort rightButton = 2;
                SampleMouse(events, mouse, start, rightButton);
                encounter.Selection.ProcessPendingCommands();
                Assert.AreEqual(TacticalCombatSelectionKind.Empty, encounter.Selection.Kind);

                SampleMouse(events, mouse, end, rightButton);
                Vector3 rotatedAngles = camera.transform.eulerAngles;
                Assert.Greater(Mathf.DeltaAngle(originalAngles.y, rotatedAngles.y), 1);
                Assert.Less(Mathf.DeltaAngle(originalAngles.x, rotatedAngles.x), -1);
                SampleMouse(events, mouse, start, rightButton);
                Assert.Greater(
                    Mathf.DeltaAngle(rotatedAngles.x, camera.transform.eulerAngles.x),
                    1
                );
                SampleMouse(events, mouse, start, 0);
                encounter.Selection.ProcessPendingCommands();
                Assert.AreEqual(TacticalCombatSelectionKind.Empty, encounter.Selection.Kind);

                settings.TacticalInvertOrbitX = true;
                settings.TacticalInvertOrbitY = true;
                Vector3 beforeInvertedDrag = camera.transform.eulerAngles;
                SampleMouse(events, mouse, start, rightButton);
                SampleMouse(events, mouse, end, rightButton);
                Vector3 invertedAngles = camera.transform.eulerAngles;
                Assert.Less(Mathf.DeltaAngle(beforeInvertedDrag.y, invertedAngles.y), -1);
                Assert.Greater(Mathf.DeltaAngle(beforeInvertedDrag.x, invertedAngles.x), 1);
                SampleMouse(events, mouse, start, rightButton);
                SampleMouse(events, mouse, start, 0);

                SampleMouse(events, mouse, start, rightButton);
                SampleMouse(events, mouse, end, 0);
                encounter.Selection.ProcessPendingCommands();
                Assert.AreEqual(TacticalCombatSelectionKind.Empty, encounter.Selection.Kind);

                Quaternion beforeClick = camera.transform.rotation;
                SampleMouse(events, mouse, start, rightButton);
                encounter.Selection.ProcessPendingCommands();
                Assert.AreEqual(TacticalCombatSelectionKind.Empty, encounter.Selection.Kind);
                SampleMouse(events, mouse, start + Vector2.right, 0);
                encounter.Selection.ProcessPendingCommands();
                Assert.AreSame(target, encounter.Selection.PrimaryUnit);
                Assert.AreEqual(beforeClick, camera.transform.rotation);
            }
            finally
            {
                DestroyQueuedMouseEventSystem(events);
                input.TearDown();
            }
        }

        [UnityTest]
        public IEnumerator LeftButton_BoxSelectsCapitalShipsAndHudOrdersReachEverySelectedShip()
        {
            InputTestFixture input = new();
            input.Setup();
            QueuedMouseTestEventSystem events = null;
            try
            {
                Mouse mouse = InputSystem.AddDevice<Mouse>();
                TacticalCombatSession encounter = CreateEncounter(
                    _pack.GameData,
                    allCapitalsPlayer: true
                );
                encounter.IsPaused = true;
                CombatUnit first = encounter.GetUnit("ALCS008");
                CombatUnit second = encounter.GetUnit("CSEM006");
                CombatUnit outside = encounter.GetUnit("CSAL009");
                TacticalCombatGroup firstFormation = encounter.GetRequestedGroup(first);
                TacticalCombatGroup secondFormation = encounter.GetRequestedGroup(second);
                foreach (CombatUnit unit in encounter.Units.Where(unit => !unit.IsFighter))
                {
                    unit.Unit.TypeID = "custom-ship";
                    ((CapitalShip)unit.Unit).Model = null;
                }

                yield return PrepareController(encounter, new PresentationDriver(encounter));
                Canvas.ForceUpdateCanvases();
                controller.Advance(0);
                Camera camera = view.Renderer.Camera;
                float depth = view.Renderer.Project(Vector3N.Zero).z;
                PlaceAt(first, 0.43f, 0.43f, depth);
                PlaceAt(second, 0.56f, 0.57f, depth);
                PlaceAt(encounter.GetUnit("fighter"), 0.51f, 0.48f, depth);
                PlaceAt(outside, 0.81f, 0.48f, depth);
                PlaceAt(encounter.GetUnit("CSEM015"), 0.48f, 0.53f, -depth);
                controller.Advance(0);
                events = CreateQueuedMouseEventSystem(5);

                Vector2 start = RaycastViewport(events, new Vector2(0.34f, 0.32f)).position;
                Vector2 end = RaycastViewport(events, new Vector2(0.66f, 0.68f)).position;

                SampleMouse(events, mouse, start, 1);
                SampleMouse(events, mouse, end, 1);
                encounter.Selection.ProcessPendingCommands();
                Assert.IsEmpty(encounter.Selection.Members);
                GameObject box = view.Viewport.Find("Selection Box").gameObject;
                Assert.IsTrue(box.activeSelf);
                events.SetFocus(false);
                events.ProcessFrame();
                Assert.IsFalse(box.activeSelf);
                encounter.Selection.ProcessPendingCommands();
                Assert.IsEmpty(encounter.Selection.Members);
                SampleMouse(events, mouse, end, 0);
                events.SetFocus(true);
                events.ProcessFrame();

                SampleMouse(events, mouse, end, 1);
                SampleMouse(events, mouse, (start + end) * 0.5f, 1);
                SampleMouse(events, mouse, start, 0);
                Assert.IsFalse(box.activeSelf);
                encounter.Selection.ProcessPendingCommands();
                controller.Advance(0);
                CollectionAssert.AreEqual(new[] { first, second }, encounter.Selection.Members);
                Assert.AreSame(first, encounter.Selection.PrimaryUnit);
                foreach (
                    (CombatUnit ship, Color color) in new[]
                    {
                        (first, Color.yellow),
                        (second, Color.red),
                    }
                )
                {
                    Transform root = view
                        .Renderer.GetComponentsInChildren<Transform>(true)
                        .Single(item => item.name == ship.InstanceID);
                    GameObject outline = root.Find("Selection box").gameObject;
                    Assert.IsTrue(outline.activeInHierarchy);
                    Assert.AreEqual(
                        color,
                        outline.GetComponent<MeshRenderer>().sharedMaterial.color
                    );
                }

                yield return null;
                Click(TacticalCombatControl.OpenOrders);
                yield return null;
                Click(TacticalCombatControl.AttackCapitalShips);
                Click(TacticalCombatControl.ConfirmPanel);
                encounter.Selection.ProcessPendingCommands();

                Assert.AreSame(firstFormation, encounter.GetRequestedGroup(first));
                Assert.AreSame(secondFormation, encounter.GetRequestedGroup(second));
                Assert.AreEqual(TacticalCombatOrder.AttackCapitalShips, firstFormation.Order);
                Assert.AreEqual(TacticalCombatOrder.AttackCapitalShips, secondFormation.Order);

                yield return null;
                Click(TacticalCombatControl.OpenTactics);
                yield return null;
                Click(TacticalCombatControl.Stop);
                Click(TacticalCombatControl.ConfirmPanel);

                Assert.AreEqual(TacticalCombatOrder.Stop, firstFormation.Order);
                Assert.AreEqual(TacticalCombatOrder.Stop, secondFormation.Order);
                Assert.AreEqual(
                    TacticalCombatOrder.None,
                    encounter.GetRequestedGroup(outside).Order
                );

                void Click(TacticalCombatControl control)
                {
                    Canvas.ForceUpdateCanvases();
                    TacticalCombatHudButton button =
                        view.GetComponentsInChildren<TacticalCombatHudButton>()
                            .Single(item => item.name == control.ToString());
                    Assert.IsTrue(button.interactable, control.ToString());
                    ClickHudButton(button, events);
                }

                void PlaceAt(CombatUnit unit, float x, float y, float distance)
                {
                    Vector3 point = camera.ViewportToWorldPoint(new Vector3(x, y, distance));
                    point = view.Renderer.transform.InverseTransformPoint(point);
                    unit.Position = new Vector3N(point.x, point.y, point.z);
                }
            }
            finally
            {
                DestroyQueuedMouseEventSystem(events);
                input.TearDown();
            }
        }

        [UnityTest]
        public IEnumerator PrepareAsync_CustomCapitalWithoutArtwork_UsesOwnedGeometryForContact()
        {
            TacticalCombatSession encounter = CreateEncounter(_pack.GameData);
            CombatUnit unit = encounter.GetUnit("ALCS008");
            unit.Unit.TypeID = "custom-ship";
            ((CapitalShip)unit.Unit).Model = null;
            unit.HullDimensions = new Vector3N(2, 3, 4);

            yield return PrepareRenderer(encounter);

            Transform contact = view
                .Renderer.GetComponentsInChildren<Transform>(true)
                .Single(item => item.name == "Ship contact");
            Assert.AreEqual(unit.InstanceID, contact.parent.name);
            Assert.AreEqual(new Vector3(2, 3, 4), contact.localScale);
            Assert.IsTrue(contact.gameObject.activeInHierarchy);
        }

        [UnityTest]
        public IEnumerator PrepareAsync_AuthoredRoster_InstantiatesCapitalModelsFightersAndStation()
        {
            assets = new ContentAssets(_pack.FileResolver);
            models = new ContentModelCache(assets);
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/Prefabs/UI/StrategyView/TacticalCombat.prefab"
            );
            Assert.IsNotNull(prefab);
            view = Object.Instantiate(prefab).GetComponent<TacticalCombatView>();
            TacticalCombatSession encounter = CreateEncounter(_pack.GameData);
            controller = new TacticalCombatController(
                encounter,
                view,
                _ => { },
                CancellationToken.None
            );
            Task preparation = controller.PrepareAsync(
                models,
                assets,
                _themes.GetTheme,
                _planetImagePath
            );
            while (!preparation.IsCompleted)
                yield return null;
            preparation.GetAwaiter().GetResult();
            yield return null;

            Assert.AreEqual(5, encounter.Units.Count);
            Assert.GreaterOrEqual(
                view.Renderer.GetComponentsInChildren<MeshRenderer>(true).Length,
                8
            );
            Assert.AreEqual(
                new Vector3(200, -7, -5),
                view.Renderer.GetComponentsInChildren<Transform>(true)
                    .Single(item => item.name == "Planet")
                    .localPosition
            );
            Assert.AreEqual(
                new Vector3(-200, 9, -16),
                view.Renderer.GetComponentsInChildren<Transform>(true)
                    .Single(item => item.name == "CSEM015")
                    .localPosition
            );
            MeshRenderer planet = view
                .Renderer.GetComponentsInChildren<MeshRenderer>(true)
                .Single(item => item.name == "Planet");
            Assert.AreSame(assets.GetTexture(_planetImagePath), planet.sharedMaterial.mainTexture);
            foreach (
                CombatUnit unit in encounter.Units.Where(item =>
                    !item.IsFighter && !item.IsBattleStation
                )
            )
            {
                Transform model = view
                    .Renderer.GetComponentsInChildren<Transform>(true)
                    .Single(item => item.name == unit.InstanceID);
                Assert.AreEqual(
                    1,
                    model.GetComponentsInChildren<MeshRenderer>().Length,
                    "Each deployed capital ship must have one visible detail level."
                );
                Mesh[] meshes = Enumerable
                    .Range(0, ((CapitalShip)unit.Unit).Model.LevelOfDetails.Count)
                    .Select(level =>
                        model
                            .Find($"Detail {level}")
                            ?.GetComponentInChildren<MeshFilter>(true)
                            ?.sharedMesh
                    )
                    .ToArray();
                Assert.That(meshes, Is.All.Not.Null, $"Missing model scene for {unit.TypeID}.");
                Assert.That(
                    meshes.Distinct().Count(),
                    Is.EqualTo(3),
                    $"Detail levels reused a mesh for {unit.TypeID}."
                );
                Vector3 heading = new(unit.Heading.X, unit.Heading.Y, unit.Heading.Z);
                Assert.That(Vector3.Dot(model.forward, heading), Is.EqualTo(-1).Within(0.0001f));
            }
            CombatUnit pickable = encounter.Units.First(unit =>
                !unit.IsFighter && !unit.IsBattleStation && unit.Side == encounter.PlayerSide
            );
            Transform pickRoot = view
                .Renderer.GetComponentsInChildren<Transform>(true)
                .Single(item => item.name == pickable.InstanceID);
            MeshFilter pickMesh = pickRoot.GetComponentsInChildren<MeshFilter>().Single();
            Vector3[] pickVertices = pickMesh.sharedMesh.vertices;
            int[] pickTriangles = pickMesh.sharedMesh.triangles;
            Vector3 localFaceCenter =
                (
                    pickVertices[pickTriangles[0]]
                    + pickVertices[pickTriangles[1]]
                    + pickVertices[pickTriangles[2]]
                ) / 3;
            Vector3 facePoint = view.Renderer.Camera.WorldToViewportPoint(
                pickMesh.transform.TransformPoint(localFaceCenter)
            );
            Assert.IsTrue(view.Renderer.TryPick(facePoint, out CombatUnit picked, out _));
            Assert.AreSame(pickable, picked);
            Assert.IsNull(view.Renderer.Target);
            Assert.IsNull(view.Renderer.Camera.targetTexture);
            foreach (
                MeshRenderer renderer in view.Renderer.GetComponentsInChildren<MeshRenderer>(true)
            )
            foreach (Material material in renderer.sharedMaterials)
                Assert.AreNotEqual("Hidden/InternalErrorShader", material.shader.name);
        }

        [UnityTest]
        public IEnumerator PrepareAsync_SharedDriver_DelegatesEntryAndLeavesClockOwnershipWithDriver()
        {
            TacticalCombatSession encounter = CreateEncounter(_pack.GameData);
            PresentationDriver driver = new(encounter);

            yield return PrepareController(encounter, driver);

            Assert.AreEqual(1, driver.PreparationCount);
            Assert.IsInstanceOf<TacticalCombatArrival>(driver.Entry);
            Assert.IsFalse(encounter.IsArriving);
            Assert.DoesNotThrow(() => encounter.ConfigureClockedAdvance(() => 0));
            int before = encounter.SystemTime;
            controller.Advance(.25f);
            CollectionAssert.AreEqual(new[] { .25f }, driver.Intervals);
            Assert.AreEqual(before, encounter.SystemTime);
            controller.Dispose();
            controller.Dispose();
            Assert.AreEqual(1, driver.DisposeCount);
        }

        [UnityTest]
        public IEnumerator PrepareAsync_ReplicaWithMissingOptionalArtwork_StillReportsReady(
            [Values(false, true)] bool modelEffect
        )
        {
            const string planetImage = "Pack/missing-battle-planet";
            const string effectPath = "Pack/missing-destruction-effect";
            TacticalCombatSession guest = CreateEncounter(_pack.GameData);
            guest.ConfigureSynchronizedReplica();
            CapitalShip ship = (CapitalShip)guest.GetUnit("ALCS008").Unit;
            ship.Model.DestructionEffect = modelEffect
                ? new CombatEffect { ModelPath = effectPath }
                : new CombatEffect { FramePaths = new() { effectPath } };
            PresentationDriver driver = new(guest);

            yield return PrepareController(guest, driver, planetImagePath: planetImage);

            Assert.That(driver.PreparationCount, Is.EqualTo(1));
            Assert.That(driver.DisposeCount, Is.Zero);
            Assert.That(
                view.Renderer.GetComponentsInChildren<Transform>(true)
                    .Any(child => child.name == "Planet"),
                Is.False
            );
        }

        [UnityTest]
        public IEnumerator PrepareAsync_MorphOnlyCapital_PresentsSelectableHull(
            [Values(false, true)] bool replica
        )
        {
            string root = Path.Combine(Path.GetTempPath(), $"morph-capital-{Guid.NewGuid():N}");
            Directory.CreateDirectory(root);
            try
            {
                Rebellion.Tests.Content.ContentModelCacheTests.WriteTriangle(root, morph: true);
                var resolver = new ContentFileResolver(
                    _pack.FileResolver.ContentRootPath,
                    root,
                    fallbackPackRootPaths: _pack.FileResolver.PackRootPaths
                );
                TacticalCombatSession encounter = CreateEncounter(_pack.GameData);
                if (replica)
                    encounter.ConfigureSynchronizedReplica();
                CombatUnit unit = encounter.GetUnit("ALCS008");
                var ship = (CapitalShip)unit.Unit;
                ship.Model = new ShipModel { ModelPath = "Pack/triangle" };
                ship.Components.Hardpoints.Clear();
                PresentationDriver driver = new(encounter);
                yield return PrepareController(encounter, driver, resolver: resolver);

                Assert.That(driver.PreparationCount, Is.EqualTo(1));
                Transform rootTransform = view
                    .Renderer.GetComponentsInChildren<Transform>(true)
                    .Single(item => item.name == unit.InstanceID);
                SkinnedMeshRenderer hull =
                    rootTransform.GetComponentInChildren<SkinnedMeshRenderer>();
                Assert.That(hull, Is.Not.Null);
                Camera camera = view.Renderer.Camera;
                camera.transform.SetPositionAndRotation(
                    hull.transform.position - hull.transform.forward * 5f,
                    hull.transform.rotation
                );
                Assert.That(
                    view.Renderer.TryPickNeighborhood(
                        new Vector2(.5f, .5f),
                        false,
                        out CombatUnit hit,
                        out _
                    ),
                    Is.True
                );
                Assert.That(hit, Is.SameAs(unit));
            }
            finally
            {
                Directory.Delete(root, true);
            }
        }

        [UnityTest]
        public IEnumerator Begin_MorphOnlyShips_BothPeersAdvanceAfterGuestRendererPrepares()
        {
            string root = Path.Combine(Path.GetTempPath(), $"morph-battle-{Guid.NewGuid():N}");
            Directory.CreateDirectory(root);
            try
            {
                Rebellion.Tests.Content.ContentModelCacheTests.WriteTriangle(root, morph: true);
                var resolver = new ContentFileResolver(
                    _pack.FileResolver.ContentRootPath,
                    root,
                    fallbackPackRootPaths: _pack.FileResolver.PackRootPaths
                );
                using var peers = new MultiplayerTacticalDriverTests.PeerPair("FNEMP1")
                {
                    UseGuestRenderer = true,
                };
                foreach (var simulation in peers.Simulations)
                foreach (var node in simulation.Game.NodesByInstanceID.Values)
                {
                    if (node is CapitalShip ship)
                        ship.Model = new ShipModel { ModelPath = "Pack/triangle" };
                    else if (node is Starfighter fighter)
                        fighter.Model = new ShipModel { ModelPath = "Pack/triangle" };
                }
                peers.StartDay();
                peers.Begin(MultiplayerRole.Guest);
                yield return PrepareController(
                    peers.GuestDriver.Session,
                    peers.GuestDriver,
                    resolver: resolver
                );
                int guestStart = peers.GuestDriver.Session.SystemTime;
                int hostStart = peers.HostDriver.Session.SystemTime;
                for (int frame = 0; frame < 100 && peers.GuestDriver.Session.IsArriving; frame++)
                    peers.Step(0.05f);
                Assert.IsFalse(peers.GuestDriver.Session.IsArriving);
                Assert.IsTrue(peers.GuestDriver.Session.IsPaused);
                PressControl(TacticalCombatControl.Pause);
                for (int frame = 0; frame < 1200; frame++)
                {
                    peers.Step(0.05f);
                    if (peers.GuestDriver.Session.SystemTime > guestStart)
                        break;
                }
                Assert.That(peers.Host.Failure, Is.Null);
                Assert.That(peers.Guest.Failure, Is.Null);
                Assert.That(peers.HostDriver.Session.SystemTime, Is.GreaterThan(hostStart));
                Assert.That(peers.GuestDriver.Session.SystemTime, Is.GreaterThan(guestStart));
            }
            finally
            {
                Directory.Delete(root, true);
            }
        }

        [UnityTest]
        public IEnumerator Advance_SharedCompletion_WaitsForAgreementAndCompletesOnce()
        {
            TacticalCombatSession encounter = CreateEncounter(_pack.GameData);
            PresentationDriver driver = new(encounter);
            int completions = 0;
            yield return PrepareController(encounter, driver, _ => completions++);
            Assert.IsTrue(encounter.RequestImmediateResult());
            encounter.Advance(0);
            Assert.IsTrue(encounter.IsComplete);

            controller.Advance(0);

            Assert.AreEqual(0, completions);
            driver.CompletionReady = true;
            controller.Advance(0);
            controller.Advance(0);
            Assert.AreEqual(1, completions);
        }

        [UnityTest]
        public IEnumerator Bindings_ReplicaView_KeepsCameraLocalAndSelectsAuthenticatedFaction()
        {
            InputTestFixture input = new();
            input.Setup();
            try
            {
                Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
                TacticalCombatSession host = CreateEncounter(_pack.GameData);
                TacticalCombatSession guest = CreateEncounter(
                    _pack.GameData,
                    playerSide: CombatSide.Defender
                );
                host.ConfigureSynchronizedAuthority();
                guest.ConfigureSynchronizedReplica();
                List<TacticalCombatCommand> commands = new();
                guest.SynchronizedCommandRequested += commands.Add;
                PresentationDriver driver = new(guest);
                yield return PrepareController(guest, driver);
                string framePath = _themes
                    .GetTheme(null)
                    .SpaceCombat.Hud.Concat(_themes.GetTheme("FNEMP1").SpaceCombat.Hud)
                    .Last(image => image.Key == "frame")
                    .Path;
                RawImage frame = view.GetComponentsInChildren<RawImage>(true)
                    .Single(image => image.name == "Frame");
                Assert.AreSame(assets.GetTexture(framePath), frame.texture);
                controller.Advance(0);
                float field = view.Renderer.Camera.fieldOfView;
                float unzoomedHorizontalScale = view.Renderer.Camera.projectionMatrix.m00;

                SendKeys(keyboard, Key.PageUp);
                SendKeys(keyboard);

                Assert.AreEqual(field, view.Renderer.Camera.fieldOfView);
                controller.Advance(1f / 60);
                Assert.Less(view.Renderer.Camera.fieldOfView, field);
                float zoomedHorizontalScale = view.Renderer.Camera.projectionMatrix.m00;
                Assert.Greater(zoomedHorizontalScale, unzoomedHorizontalScale);
                Assert.IsEmpty(commands);
                InputAction group = view.GetComponent<InputManager>()
                    .Asset.FindAction("Tactical/SelectTaskForce1", true);
                group.ApplyBindingOverride(0, "<Keyboard>/j");
                SendKeys(keyboard, Key.Digit1);
                SendKeys(keyboard);
                Assert.IsEmpty(commands);
                Assert.IsFalse(
                    view.HandleKeyboardEvent(
                        new Event { type = EventType.KeyDown, keyCode = KeyCode.Alpha1 }
                    )
                );
                SendKeys(keyboard, Key.J);
                SendKeys(keyboard);
                Assert.AreEqual(1, commands.Count);
                Assert.AreEqual(TacticalCombatCommandKind.ObjectCategory, commands[0].Kind);
                Assert.AreEqual(TacticalCombatSelectionKind.Empty, guest.Selection.Kind);
                Assert.IsTrue(host.ApplySynchronizedCommand(CombatSide.Defender, commands[0]));

                ApplyCapturedProjection(guest, host.CaptureSnapshot(1));
                controller.Advance(0);

                Assert.AreEqual(TacticalCombatSelectionKind.ObjectGroup, guest.Selection.Kind);
                Assert.AreEqual(CombatSide.Defender, guest.Selection.Group.Side);
                Assert.AreEqual(CombatSide.Defender, guest.Selection.PrimaryUnit.Side);
                Assert.AreEqual(3, guest.SystemTime);
                Assert.That(
                    view.Renderer.Camera.projectionMatrix.m00,
                    Is.EqualTo(zoomedHorizontalScale).Within(0.0001f)
                );
                Assert.AreEqual(1, commands.Count);
                host.Selection.Dispose();
                host.Audio.Dispose();
            }
            finally
            {
                input.TearDown();
            }
        }

        [UnityTest]
        public IEnumerator RenderUnits_ReplicaMotion_AlignsModelPickingAndWeaponEndpointsToDelayedPose()
        {
            TacticalCombatSession host = CreateEncounter(_pack.GameData);
            TacticalCombatSession guest = CreateEncounter(_pack.GameData);
            host.ConfigureSynchronizedAuthority();
            guest.ConfigureSynchronizedReplica();
            try
            {
                CombatUnit target = host.GetUnit("ALCS008");
                Vector3N start = target.Position;
                TacticalCombatSnapshot first = host.CaptureSnapshot(1);
                first.TimestampMilliseconds = 0;
                target.Position += Vector3N.UnitX * 4;
                target.Heading = Vector3N.Normalize(Vector3N.UnitZ + Vector3N.UnitX);
                TacticalCombatSnapshot second = host.CaptureSnapshot(2);
                second.TimestampMilliseconds = 100;
                ApplyCapturedProjection(guest, first);
                ApplyCapturedProjection(guest, second);
                yield return PrepareRenderer(guest);
                GetReplicaPlayback(guest).Advance(50);

                view.Renderer.RenderUnits();

                CombatUnit rendered = guest.GetUnit(target.InstanceID);
                Transform root = view
                    .Renderer.GetComponentsInChildren<Transform>(true)
                    .Single(item => item.name == target.InstanceID);
                Vector3N expected = start + Vector3N.UnitX * 2;
                Assert.AreEqual(
                    new Vector3(expected.X, expected.Y, expected.Z),
                    root.localPosition
                );
                Assert.AreEqual(target.Position, rendered.Position);
                Assert.AreNotEqual(
                    new Vector3(rendered.Position.X, rendered.Position.Y, rendered.Position.Z),
                    root.localPosition
                );
                Assert.IsTrue(
                    GetReplicaPlayback(guest)
                        .TryGetPose(target.InstanceID, out _, out Vector3N heading)
                );
                Assert.That(
                    Vector3.Dot(root.forward, new Vector3(-heading.X, -heading.Y, -heading.Z)),
                    Is.EqualTo(1).Within(.0001f)
                );

                MeshFilter mesh = root.GetComponentsInChildren<MeshFilter>().Single();
                Vector3[] vertices = mesh.sharedMesh.vertices;
                int[] triangles = mesh.sharedMesh.triangles;
                Vector3 face =
                    (vertices[triangles[0]] + vertices[triangles[1]] + vertices[triangles[2]]) / 3;
                Vector3 point = view.Renderer.Camera.WorldToViewportPoint(
                    mesh.transform.TransformPoint(face)
                );
                Assert.IsTrue(view.Renderer.TryPick(point, out CombatUnit picked, out _));
                Assert.AreSame(rendered, picked);

                CombatUnit source = guest.GetUnit("CSEM006");
                view.Renderer.ShowShot(
                    new TacticalCombatShot(source, rendered, HardpointWeaponType.LaserCannon, 50),
                    1
                );
                view.Renderer.AdvanceEffects(.5f);
                Transform[] objects = view.Renderer.GetComponentsInChildren<Transform>(true);
                Transform sourceRoot = objects.Single(item => item.name == source.InstanceID);
                Transform beam = objects.Single(item => item.name == "Weapon beam");
                Assert.That(
                    Vector3.Distance(
                        (sourceRoot.localPosition + root.localPosition) * .5f,
                        beam.localPosition
                    ),
                    Is.LessThan(.0001f)
                );
            }
            finally
            {
                host.Selection.Dispose();
                host.Audio.Dispose();
            }
        }

        [UnityTest]
        public IEnumerator RenderUnits_ReplicaDeparture_UsesInterpolatedTimerWithoutChangingRawDeparture()
        {
            TacticalCombatSession host = CreateEncounter(_pack.GameData);
            TacticalCombatSession guest = CreateEncounter(_pack.GameData);
            host.ConfigureSynchronizedAuthority();
            guest.ConfigureSynchronizedReplica();
            try
            {
                CombatUnit departing = host.GetUnit("ALCS008");
                departing.Status = CombatUnitStatus.EnteringHyperspace;
                departing.HyperspaceMilliseconds = 1000;
                TacticalCombatSnapshot first = host.CaptureSnapshot(1);
                first.TimestampMilliseconds = 0;
                departing.HyperspaceMilliseconds = 1200;
                TacticalCombatSnapshot second = host.CaptureSnapshot(2);
                second.TimestampMilliseconds = 100;
                ApplyCapturedProjection(guest, first);
                ApplyCapturedProjection(guest, second);
                yield return PrepareRenderer(guest);
                GetReplicaPlayback(guest).Advance(50);

                view.Renderer.RenderUnits();

                CombatUnit unit = guest.GetUnit(departing.InstanceID);
                TacticalCombatDeparturePose expected = TacticalCombatDeparturePose.Evaluate(
                    unit.Index,
                    TacticalCombatRenderer.GetHyperspaceStagger(unit),
                    unit.Position,
                    guest.GetSide(unit.Side).Forward,
                    1100
                );
                Transform root = view
                    .Renderer.GetComponentsInChildren<Transform>(true)
                    .Single(item => item.name == unit.InstanceID);
                Assert.AreEqual(
                    new Vector3(expected.Position.X, expected.Position.Y, expected.Position.Z),
                    root.localPosition
                );
                Assert.AreEqual(1200, unit.HyperspaceMilliseconds);
                Assert.AreEqual(departing.Position, unit.Position);
            }
            finally
            {
                host.Selection.Dispose();
                host.Audio.Dispose();
            }
        }

        [UnityTest]
        public IEnumerator RenderUnits_ReplicaDestruction_RetainsModelsUntilDelayedDeathThenExplosionOwnsVisibility()
        {
            TacticalCombatSession host = CreateEncounter(_pack.GameData);
            TacticalCombatSession guest = CreateEncounter(_pack.GameData);
            host.ConfigureSynchronizedAuthority();
            guest.ConfigureSynchronizedReplica();
            Action<CombatUnit> destruction = null;
            try
            {
                TacticalCombatSnapshot first = host.CaptureSnapshot(1);
                first.TimestampMilliseconds = 0;
                TacticalCombatSnapshot death = host.CaptureSnapshot(2);
                death.TimestampMilliseconds = 100;
                foreach (
                    TacticalCombatUnitSnapshot state in death.Units.Where(unit =>
                        unit.UnitID is "ALCS008" or "fighter"
                    )
                )
                {
                    state.Status = CombatUnitStatus.Destroyed;
                    state.Hull = 0;
                }
                TacticalCombatUnitSnapshot departure = death.Units.Single(unit =>
                    unit.UnitID == "CSEM006"
                );
                departure.Status = CombatUnitStatus.EnteringHyperspace;
                departure.HyperspaceMilliseconds = 1200;
                GetReplicaPlayback(guest);
                guest.ApplySnapshot(first);
                guest.ApplySnapshot(death);
                yield return PrepareRenderer(guest);
                destruction = view.Renderer.ShowDestruction;
                guest.DestructionEffectRequested += destruction;
                Transform[] objects = view.Renderer.GetComponentsInChildren<Transform>(true);
                Transform capital = objects.Single(item => item.name == "ALCS008");
                Transform fighter = objects.Single(item => item.name == "fighter");
                Transform departing = objects.Single(item => item.name == "CSEM006");
                Assert.IsFalse(guest.GetUnit("ALCS008").IsAlive);
                Assert.IsFalse(guest.GetUnit("fighter").IsAlive);

                GetReplicaPlayback(guest).Advance(99);
                view.Renderer.RenderUnits();

                Assert.IsTrue(capital.gameObject.activeSelf);
                Assert.IsTrue(fighter.gameObject.activeSelf);
                Vector3N canonical = guest.GetUnit("CSEM006").Position;
                Assert.AreEqual(
                    new Vector3(canonical.X, canonical.Y, canonical.Z),
                    departing.localPosition
                );
                Assert.IsFalse(
                    view.Renderer.GetComponentsInChildren<MeshRenderer>(true)
                        .Any(item => item.name == "Impact" && item.enabled)
                );

                GetReplicaPlayback(guest).Advance(1);
                guest.ApplySynchronizedEvents(
                    new[]
                    {
                        new TacticalCombatEvent
                        {
                            Kind = TacticalCombatEventKind.Destruction,
                            TargetID = "ALCS008",
                        },
                    }
                );
                view.Renderer.RenderUnits();

                Assert.IsTrue(
                    capital.gameObject.activeSelf,
                    "The destruction sequence retains its capital model after the death edge."
                );
                Assert.IsFalse(fighter.gameObject.activeSelf);
                CombatUnit leaving = guest.GetUnit("CSEM006");
                TacticalCombatDeparturePose expectedDeparture =
                    TacticalCombatDeparturePose.Evaluate(
                        leaving.Index,
                        TacticalCombatRenderer.GetHyperspaceStagger(leaving),
                        leaving.Position,
                        guest.GetSide(leaving.Side).Forward,
                        1200
                    );
                Assert.AreEqual(
                    new Vector3(
                        expectedDeparture.Position.X,
                        expectedDeparture.Position.Y,
                        expectedDeparture.Position.Z
                    ),
                    departing.localPosition
                );
                Assert.IsTrue(
                    view.Renderer.GetComponentsInChildren<MeshRenderer>(true)
                        .Any(item => item.name == "Impact" && item.enabled)
                );
                for (int frame = 0; frame < 12; frame++)
                    view.Renderer.AdvanceEffects(0);
                view.Renderer.RenderUnits();
                Assert.IsFalse(capital.gameObject.activeSelf);
                GetReplicaPlayback(guest).Advance(100);
                view.Renderer.RenderUnits();
                Assert.IsFalse(
                    capital.gameObject.activeSelf,
                    "An older alive snapshot cannot revive the detached model."
                );
            }
            finally
            {
                if (destruction != null)
                    guest.DestructionEffectRequested -= destruction;
                host.Selection.Dispose();
                host.Audio.Dispose();
                guest.Selection.Dispose();
                guest.Audio.Dispose();
            }
        }

        [UnityTest]
        public IEnumerator SetTransform_ArrivalFrame_RetainsPoseWithoutChangingSimulation()
        {
            TacticalCombatSession encounter = CreateEncounter(_pack.GameData);
            yield return PrepareRenderer(encounter);
            CombatUnit unit = encounter.Units.First(item =>
                !item.IsFighter && !item.IsBattleStation
            );
            Vector3N position = unit.Position;
            Vector3N heading = unit.Heading;
            Transform root = view
                .Renderer.GetComponentsInChildren<Transform>(true)
                .Single(item => item.name == unit.InstanceID);
            ITacticalCombatArrivalPresentation presentation = view.Renderer;
            presentation.SetArrivalActive(true);
            presentation.ResetArrival(unit.Index);
            presentation.SetTransform(
                unit.Index,
                new System.Numerics.Vector4(14, 7, -350, -1),
                new System.Numerics.Vector4(1, 0, 0, -1)
            );
            presentation.Refresh(unit.Index);

            view.Renderer.RenderUnits();

            Assert.AreEqual(new Vector3(14, 7, -350), root.localPosition);
            Assert.That(Vector3.Dot(root.forward, Vector3.left), Is.EqualTo(1).Within(0.0001f));
            Assert.AreEqual(position, unit.Position);
            Assert.AreEqual(heading, unit.Heading);
        }

        [UnityTest]
        public IEnumerator SetArrivalActive_CompletedArrival_ReleasesTransformsToSimulation()
        {
            TacticalCombatSession encounter = CreateEncounter(_pack.GameData);
            yield return PrepareRenderer(encounter);
            CombatUnit unit = encounter.Units.First(item =>
                !item.IsFighter && !item.IsBattleStation
            );
            Transform root = view
                .Renderer.GetComponentsInChildren<Transform>(true)
                .Single(item => item.name == unit.InstanceID);
            List<bool> strobes = new();
            view.Renderer.ArrivalPresentationChanged += strobes.Add;
            ITacticalCombatArrivalPresentation presentation = view.Renderer;
            presentation.SetArrivalActive(true);
            presentation.ResetArrival(unit.Index);
            presentation.SetTransform(
                unit.Index,
                new System.Numerics.Vector4(14, 7, -350, -1),
                new System.Numerics.Vector4(1, 0, 0, -1)
            );

            presentation.SetArrivalActive(false);
            unit.Position = new Vector3N(9, 2, 18);
            view.Renderer.RenderUnits();

            CollectionAssert.AreEqual(new[] { true, false }, strobes);
            Assert.IsFalse(view.Renderer.IsPresentingArrival);
            Assert.AreEqual(new Vector3(9, 2, 18), root.localPosition);
            Assert.That(
                Vector3.Dot(
                    root.forward,
                    new Vector3(-unit.Heading.X, -unit.Heading.Y, -unit.Heading.Z)
                ),
                Is.EqualTo(1).Within(0.0001f)
            );
        }

        [UnityTest]
        public IEnumerator Reset_HiddenCapital_RestoresBaseModelBeforeRefresh()
        {
            TacticalCombatSession encounter = CreateEncounter(_pack.GameData);
            yield return PrepareRenderer(encounter);
            CombatUnit unit = encounter.Units.First(item =>
                !item.IsFighter && !item.IsBattleStation
            );
            Transform root = view
                .Renderer.GetComponentsInChildren<Transform>(true)
                .Single(item => item.name == unit.InstanceID);
            root.gameObject.SetActive(false);

            view.Renderer.ResetArrival(unit.Index);

            Assert.IsTrue(root.gameObject.activeSelf);
            Assert.AreEqual(1, root.GetComponentsInChildren<MeshRenderer>().Length);
        }

        [UnityTest]
        public IEnumerator PrepareAsync_PlanetDisabled_SkipsImageAndItsRandomDraws()
        {
            TacticalCombatSession encounter = CreateEncounter(_pack.GameData);
            TacticalCombatSceneryRandom expectedRandom = new(
                new LinearCongruentialRandomProvider(42),
                () => 1
            );
            Vector3N expectedStation = expectedRandom.NextPosition(100, -2, 0.2f);

            yield return PrepareRenderer(encounter, new UserVideoSettings { ShowPlanet = false });

            Transform[] objects = view.Renderer.GetComponentsInChildren<Transform>(true);
            Assert.IsFalse(objects.Any(item => item.name == "Planet"));
            Assert.AreEqual(
                new Vector3(expectedStation.X, expectedStation.Y, expectedStation.Z),
                objects.Single(item => item.name == "CSEM015").localPosition
            );
        }

        [UnityTest]
        public IEnumerator ShowImpact_PyrotechnicsDisabled_DoesNotCreateImpactOrRetainDestroyedModel()
        {
            TacticalCombatSession encounter = CreateEncounter(_pack.GameData);
            yield return PrepareRenderer(encounter, new UserVideoSettings { ShowPyro = false });
            CombatUnit unit = encounter.Units.First(item =>
                !item.IsFighter && !item.IsBattleStation
            );
            int childCount = view.Renderer.GetComponentsInChildren<Transform>(true).Length;

            view.Renderer.ShowImpact(
                unit,
                HardpointWeaponType.Turbolaser,
                TacticalCombatImpactKind.Shield,
                encounter
                    .InstalledWeapons.Select(weapon => weapon.Projectile?.ShieldImpactEffect)
                    .First(effect => effect != null)
            );
            view.Renderer.ShowDestruction(unit);
            unit.Status = CombatUnitStatus.Destroyed;
            view.Renderer.RenderUnits();

            Transform[] objects = view.Renderer.GetComponentsInChildren<Transform>(true);
            Assert.AreEqual(childCount, objects.Length);
            Assert.IsFalse(
                objects.Single(item => item.name == unit.InstanceID).gameObject.activeSelf
            );
        }

        [UnityTest]
        public IEnumerator RenderUnits_FourthFighterLevel_DisplaysItsAuthoredSprite()
        {
            TacticalCombatSession encounter = CreateEncounter(_pack.GameData);
            CombatUnit fighter = encounter.Units.Single(unit => unit.IsFighter);
            ShipModel artwork = ((Starfighter)fighter.Unit).Model;
            // Reuse a distinct installed image so selecting the last level is observable.
            string sprite = artwork.LevelOfDetails[0].SpritePaths[0];
            artwork.LevelOfDetails.Add(
                new LevelOfDetail
                {
                    MaxScreenHeight = artwork.LevelOfDetails[2].MaxScreenHeight / 2,
                    SpritePaths = new() { sprite },
                }
            );
            yield return PrepareRenderer(encounter);
            var root = view
                .Renderer.GetComponentsInChildren<Transform>(true)
                .Single(item => item.name == fighter.InstanceID);
            Camera camera = view.Renderer.Camera;
            Vector3 distant = root.parent.InverseTransformPoint(
                camera.transform.position + camera.transform.forward * 10000
            );
            fighter.Position = new Vector3N(distant.x, distant.y, distant.z);
            view.Renderer.RenderUnits();
            Assert.AreSame(
                assets.GetTexture(sprite),
                root.GetComponentInChildren<MeshRenderer>().sharedMaterial.mainTexture
            );
            Vector3 close = root.parent.InverseTransformPoint(
                camera.transform.position + camera.transform.forward
            );
            fighter.Position = new Vector3N(close.x, close.y, close.z);
            view.Renderer.RenderUnits();
            if (string.IsNullOrEmpty(artwork.ModelPath))
                Assert.AreSame(
                    assets.GetTexture(
                        artwork.LevelOfDetails[0].SpritePaths[
                            encounter.GetRequestedGroup(fighter).FighterCategory
                        ]
                    ),
                    root.GetComponentInChildren<MeshRenderer>().sharedMaterial.mainTexture
                );
            else
                Assert.IsTrue(root.Find("Detail 0").gameObject.activeSelf);
        }

        [UnityTest]
        public IEnumerator PrepareAsync_ReducedDetail_NeverDisplaysNearFighterSprite()
        {
            TacticalCombatSession encounter = CreateEncounter(_pack.GameData);
            CombatUnit fighter = encounter.Units.Single(item => item.IsFighter);
            ((Starfighter)fighter.Unit).Model.ModelPath = null;
            yield return PrepareRenderer(encounter, new UserVideoSettings { HighDetail = false });
            Transform root = view
                .Renderer.GetComponentsInChildren<Transform>(true)
                .Single(item => item.name == fighter.InstanceID);
            fighter.Position = new Vector3N(
                view.Renderer.Camera.transform.localPosition.x,
                view.Renderer.Camera.transform.localPosition.y,
                view.Renderer.Camera.transform.localPosition.z
            );

            view.Renderer.RenderUnits();

            Assert.AreSame(
                assets.GetTexture(
                    ((Starfighter)fighter.Unit).Model.LevelOfDetails[1].SpritePaths[
                        encounter.GetRequestedGroup(fighter).FighterCategory
                    ]
                ),
                root.GetComponentInChildren<MeshRenderer>().sharedMaterial.mainTexture
            );
        }

        [UnityTest]
        public IEnumerator Advance_CapturedArrival_HoldsBattleClockAndReleasesPresentation()
        {
            TacticalCombatSession encounter = CreateEncounter(_pack.GameData);
            assets = new ContentAssets(_pack.FileResolver);
            models = new ContentModelCache(assets);
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/Prefabs/UI/StrategyView/TacticalCombat.prefab"
            );
            view = Object.Instantiate(prefab).GetComponent<TacticalCombatView>();
            controller = new TacticalCombatController(
                encounter,
                view,
                _ => { },
                CancellationToken.None
            );
            Task preparation = controller.PrepareAsync(
                models,
                assets,
                _themes.GetTheme,
                _planetImagePath
            );
            while (!preparation.IsCompleted)
                yield return null;
            preparation.GetAwaiter().GetResult();
            CombatUnit unit = encounter.Units.First(item =>
                item.Side == encounter.PlayerSide && !item.IsFighter
            );
            Vector3N originalPosition = unit.Position;
            Transform root = view
                .Renderer.GetComponentsInChildren<Transform>(true)
                .Single(item => item.name == unit.InstanceID);

            controller.Advance(0.5f);
            controller.Advance(0.5f);

            Assert.IsTrue(encounter.IsArriving);
            Assert.IsTrue(view.Renderer.IsPresentingArrival);
            Assert.IsFalse(encounter.IsDirectControlEnabled);
            Assert.AreEqual(3, encounter.SystemTime);
            Assert.AreEqual(originalPosition, unit.Position);
            Assert.AreNotEqual(
                new Vector3(unit.Position.X, unit.Position.Y, unit.Position.Z),
                root.localPosition
            );
            Image pause = view.transform.Find("Canvas/Frame/Pause").GetComponent<Image>();
            Assert.IsFalse(pause.GetComponent<TacticalCombatHudButton>().interactable);
            Assert.AreSame(
                assets.GetSprite(
                    _themes
                        .GetTheme(null)
                        .SpaceCombat.Hud.Single(item => item.Key == "pause-down")
                        .Path
                ),
                pause.sprite
            );

            for (int frame = 0; frame < 7; frame++)
                controller.Advance(0.5f);

            Assert.IsFalse(encounter.IsArriving);
            Assert.IsFalse(view.Renderer.IsPresentingArrival);
            Assert.IsTrue(encounter.IsPaused);
            Assert.IsTrue(encounter.IsDirectControlEnabled);
            Assert.AreEqual(
                new Vector3(unit.Position.X, unit.Position.Y, unit.Position.Z),
                root.localPosition
            );

            PressControl(TacticalCombatControl.Pause);

            Assert.IsFalse(encounter.IsPaused);
        }

        [UnityTest]
        public IEnumerator PrepareAsync_HolocubeDisabled_RetainsEncounterOptionSnapshot()
        {
            TacticalCombatSession encounter = CreateEncounter(_pack.GameData);
            UserVideoSettings settings = new() { ShowHolocube = false };
            yield return PrepareRenderer(encounter, settings);
            Transform cube = view
                .Renderer.GetComponentsInChildren<Transform>(true)
                .Single(item => item.name == "Holocube");

            settings.ShowHolocube = true;
            view.Renderer.RenderUnits();

            MeshRenderer[] boundaries = cube.GetComponentsInChildren<MeshRenderer>(true);
            Assert.AreEqual(2, boundaries.Length);
            Assert.IsTrue(boundaries.All(renderer => !renderer.enabled));
        }

        [UnityTest]
        public IEnumerator ShowSuperlaser_UsesTheAuthoredMuzzleAndFiringEffect()
        {
            TacticalCombatSession encounter = CreateEncounter(_pack.GameData);
            CombatUnit source = encounter.BattleStation.Unit;
            var ship = (CapitalShip)source.Unit;
            Superlaser settings = ship.Superlaser = new Superlaser
            {
                MuzzleOffset = new(0, 0.22f, -0.18f),
                FiringEffect = new CombatEffect
                {
                    FramePaths = new() { ship.Model.BillboardImagePath },
                    DurationSeconds = 1,
                },
                Beam = new BeamEffect { ColorHex = "#00FF00", Width = 0.025f },
            };
            yield return PrepareRenderer(encounter);
            CombatUnit target = encounter.Units.First(unit =>
                unit.Side != source.Side && !unit.IsFighter
            );
            view.Renderer.RenderUnits();
            view.Renderer.ShowSuperlaser(source, target);
            view.Renderer.AdvanceEffects(0.5f);

            Transform[] objects = view.Renderer.GetComponentsInChildren<Transform>();
            Transform billboard = objects
                .Single(item => item.name == source.InstanceID)
                .Find("Billboard");
            Transform beam = objects.Single(item => item.name == "Weapon beam");
            Vector3 muzzle =
                billboard.position + new Vector3(0, 0.22f, -0.18f) * billboard.localScale.x;
            Assert.That(Vector3.Distance(beam.position, muzzle), Is.LessThan(0.001f));
            view.Renderer.Camera.transform.rotation = Quaternion.Euler(20, 45, 0);
            view.Renderer.RenderUnits();
            view.Renderer.AdvanceEffects(0.1f);
            Assert.That(Vector3.Distance(beam.position, muzzle), Is.LessThan(0.001f));

            Transform flash = objects.Single(item => item.name == "Muzzle flash");
            Assert.That(flash.IsChildOf(beam), Is.True);
            Assert.That(
                flash.GetComponent<MeshRenderer>().sharedMaterial.mainTexture,
                Is.SameAs(assets.GetTexture(ship.Model.BillboardImagePath))
            );
            Assert.That(beam.GetChild(0).localScale.x, Is.EqualTo(settings.Beam.Width));
            Assert.That(
                beam.GetChild(0).GetComponent<MeshRenderer>().sharedMaterial.color,
                Is.EqualTo(Color.green)
            );
        }

        [UnityTest]
        public IEnumerator ShowSuperlaser_NoAuthoredSettings_UsesTheStandardBeamAtTheStationCenter()
        {
            TacticalCombatSession encounter = CreateEncounter(_pack.GameData);
            CombatUnit station = encounter.BattleStation.Unit;
            ((CapitalShip)station.Unit).Superlaser = null;
            CombatUnit target = encounter.Units.First(unit =>
                unit.Side != station.Side && !unit.IsFighter
            );
            yield return PrepareRenderer(encounter);
            view.Renderer.RenderUnits();

            view.Renderer.ShowSuperlaser(station, target);
            view.Renderer.AdvanceEffects(0.5f);

            Transform[] objects = view.Renderer.GetComponentsInChildren<Transform>();
            Transform billboard = objects
                .Single(item => item.name == station.InstanceID)
                .Find("Billboard");
            Transform beam = objects.Single(item => item.name == "Weapon beam");
            Assert.That(Vector3.Distance(beam.position, billboard.position), Is.LessThan(0.001f));
            Assert.That(
                beam.GetChild(0).GetComponent<MeshRenderer>().sharedMaterial.color,
                Is.EqualTo(Color.white)
            );
        }

        [UnityTest]
        public IEnumerator Focus_StationFrame_AimsAtBattleOriginWithoutMovingItsBillboard()
        {
            TacticalCombatSession encounter = CreateEncounter(_pack.GameData);
            yield return PrepareRenderer(encounter);
            CombatUnit station = encounter.Units.Single(item => item.IsBattleStation);
            Transform root = view
                .Renderer.GetComponentsInChildren<Transform>(true)
                .Single(item => item.name == station.InstanceID);
            Vector3 billboardPosition = root.position;
            Vector3 cameraPosition = view.Renderer.Camera.transform.position;

            view.Renderer.Focus(station);

            Vector3 direction = (root.parent.position - cameraPosition).normalized;
            Assert.That(
                Vector3.Dot(direction, view.Renderer.Camera.transform.forward),
                Is.EqualTo(1).Within(0.0001f)
            );
            Assert.AreEqual(cameraPosition, view.Renderer.Camera.transform.position);
            Assert.AreEqual(billboardPosition, root.position);
        }

        [UnityTest]
        public IEnumerator ShowShot_InstalledWeapon_StartsAtItsRotatedAndScaledMuzzle()
        {
            TacticalCombatSession encounter = CreateEncounter(_pack.GameData);
            yield return PrepareRenderer(encounter);
            CombatUnit source = encounter.GetUnit("CSEM006");
            CombatUnit target = encounter.GetUnit("ALCS008");
            source.Heading = Vector3N.UnitX;
            Hardpoint mount = source.GetHardpointsFacing(TacticalWeaponArc.Forward)[0];
            mount.Position = new Vector3N(1, 2, 4);

            view.Renderer.ShowShot(
                new TacticalCombatShot(
                    source,
                    target,
                    mount.Banks[0].WeaponType,
                    1,
                    TacticalWeaponArc.Forward,
                    0
                ),
                0
            );

            float scale = ((CapitalShip)source.Unit).Model.Scale;
            Transform[] objects = view.Renderer.GetComponentsInChildren<Transform>(true);
            Transform root = objects.Single(item => item.name == source.InstanceID);
            Transform beam = objects.Single(item => item.name == "Weapon beam");
            Vector3 expected = root.localPosition + new Vector3(4, 2, -1) * scale;
            Assert.That(Vector3.Distance(expected, beam.localPosition), Is.LessThan(.0001f));
        }

        [UnityTest]
        public IEnumerator ShowShot_StationTarget_UsesLogicalFrameWithoutMovingBackgroundBillboard()
        {
            TacticalCombatSession encounter = CreateEncounter(_pack.GameData);
            yield return PrepareRenderer(encounter);
            CombatUnit station = encounter.Units.Single(item => item.IsBattleStation);
            CombatUnit source = encounter.Units.First(item =>
                !item.IsBattleStation && !item.IsFighter
            );
            Transform stationRoot = view
                .Renderer.GetComponentsInChildren<Transform>(true)
                .Single(item => item.name == station.InstanceID);
            Transform sourceRoot = view
                .Renderer.GetComponentsInChildren<Transform>(true)
                .Single(item => item.name == source.InstanceID);
            Vector3 billboardPosition = stationRoot.localPosition;
            Assert.That(billboardPosition.sqrMagnitude, Is.GreaterThan(1));

            view.Renderer.ShowShot(
                new TacticalCombatShot(source, station, HardpointWeaponType.LaserCannon, 1),
                0
            );
            view.Renderer.AdvanceEffects(.5f);

            Transform beam = view
                .Renderer.GetComponentsInChildren<Transform>(true)
                .Single(item => item.name == "Weapon beam");
            Assert.That(
                Vector3.Distance(sourceRoot.localPosition * .5f, beam.localPosition),
                Is.LessThan(.0001f)
            );
            Assert.AreEqual(billboardPosition, stationRoot.localPosition);
        }

        [UnityTest]
        public IEnumerator Focus_ArrivalTransform_AimsAtLiveRenderPoseWithoutMovingSimulation()
        {
            TacticalCombatSession encounter = CreateEncounter(_pack.GameData);
            yield return PrepareRenderer(encounter);
            CombatUnit unit = encounter.Units.First(item =>
                !item.IsFighter && !item.IsBattleStation
            );
            Vector3N before = unit.Position;
            view.Renderer.SetArrivalActive(true);
            view.Renderer.ResetArrival(unit.Index);
            view.Renderer.SetTransform(
                unit.Index,
                new System.Numerics.Vector4(14, 7, -350, -1),
                new System.Numerics.Vector4(unit.Heading, -1)
            );

            view.Renderer.Focus(unit);

            Transform root = view
                .Renderer.GetComponentsInChildren<Transform>(true)
                .Single(item => item.name == unit.InstanceID);
            Vector3 direction = (
                root.position - view.Renderer.Camera.transform.position
            ).normalized;
            Assert.That(
                Vector3.Dot(direction, view.Renderer.Camera.transform.forward),
                Is.EqualTo(1).Within(0.0001f)
            );
            Assert.AreEqual(before, unit.Position);
        }

        [UnityTest]
        public IEnumerator RenderUnits_SelectedCategoryMember_HighlightsVisibleRequestedWing()
        {
            TacticalCombatSession encounter = CreateEncounter(
                _pack.GameData,
                allCapitalsPlayer: true
            );
            CombatUnit primary = encounter.GetUnit("ALCS008");
            CombatUnit wing = encounter.GetUnit("CSAL009");
            TacticalCombatGroup group = encounter.GetRequestedGroup(primary);
            encounter.AddGroupMember(group, wing);
            encounter.SetObjectGroup(encounter.PlayerSide, 0, group);
            yield return PrepareRenderer(encounter);

            encounter.Selection.QueueObject(primary);
            encounter.Selection.ProcessPendingCommands();
            view.Renderer.RenderUnits();

            Transform wingRoot = view
                .Renderer.GetComponentsInChildren<Transform>(true)
                .Single(item => item.name == wing.InstanceID);
            GameObject box = wingRoot.Find("Selection box").gameObject;
            Assert.IsTrue(box.activeSelf);
            Assert.AreEqual(Color.red, box.GetComponent<MeshRenderer>().sharedMaterial.color);

            wing.Status = CombatUnitStatus.EnteringHyperspace;
            view.Renderer.RenderUnits();

            Assert.IsFalse(box.activeSelf);
        }

        [UnityTest]
        public IEnumerator RenderUnits_BoxSelectedFormations_HighlightTheirDesignatedEnemy()
        {
            TacticalCombatSession encounter = CreateEncounter(
                _pack.GameData,
                playerSide: CombatSide.Defender
            );
            CombatUnit first = encounter.GetUnit("CSEM006");
            CombatUnit second = encounter.GetUnit("CSAL009");
            CombatUnit enemy = encounter.GetUnit("ALCS008");
            yield return PrepareRenderer(encounter);
            GameObject outline = view
                .Renderer.GetComponentsInChildren<Transform>(true)
                .Single(item => item.name == enemy.InstanceID)
                .Find("Selection box")
                .gameObject;

            encounter.Selection.QueueCapitalShipSelection(new[] { first, second });
            encounter.Selection.QueueObject(enemy);
            encounter.Selection.ProcessPendingCommands();
            view.Renderer.RenderUnits();

            Assert.AreSame(enemy, encounter.GetRequestedGroup(first).RequestedTargets.Single());
            Assert.AreSame(enemy, encounter.GetRequestedGroup(second).RequestedTargets.Single());
            Assert.IsTrue(outline.activeInHierarchy);
            Assert.AreEqual(Color.white, outline.GetComponent<MeshRenderer>().sharedMaterial.color);

            encounter.Selection.QueueClear();
            encounter.Selection.ProcessPendingCommands();
            view.Renderer.RenderUnits();

            Assert.IsFalse(outline.activeSelf);
        }

        [UnityTest]
        public IEnumerator ShowCategory_CapitalFrame_UsesCachedMiddleBoundsAndLivePresentationPose()
        {
            TacticalCombatSession encounter = CreateEncounter(_pack.GameData);
            yield return PrepareRenderer(encounter);
            CombatUnit unit = encounter.GetObjectGroup(encounter.PlayerSide, 0).PrimaryMember;
            Transform root = view
                .Renderer.GetComponentsInChildren<Transform>(true)
                .Single(item => item.name == unit.InstanceID);
            Vector3 bounds = root.Find("Selection box")
                .GetComponent<MeshFilter>()
                .sharedMesh.bounds.size;
            float span = Mathf.Max(bounds.x, bounds.y);

            Assert.IsTrue(view.Renderer.ShowCategory(0));

            Assert.That(
                Vector3.Distance(
                    root.TransformPoint(new Vector3(-span, span, span + span)),
                    view.Renderer.Camera.transform.position
                ),
                Is.LessThan(0.003f)
            );
            Assert.That(
                Vector3.Dot(view.Renderer.Camera.transform.forward, -root.forward),
                Is.EqualTo(1).Within(0.0001f)
            );
            Assert.AreEqual(0.1f, view.Renderer.Camera.nearClipPlane);
            Assert.AreEqual(TacticalCombatSelectionKind.Empty, encounter.Selection.Kind);
            unit.Position = new Vector3N(18, 4, -12);
            unit.Heading = Vector3N.UnitX;

            view.Renderer.RenderUnits();

            Assert.That(
                Vector3.Distance(
                    root.TransformPoint(new Vector3(-span, span, span + span)),
                    view.Renderer.Camera.transform.position
                ),
                Is.LessThan(0.003f)
            );
        }

        [UnityTest]
        public IEnumerator ShowImpact_CategoryCloseUp_SuppressesPrimaryWithoutSuppressingOrdinaryFocus()
        {
            TacticalCombatSession encounter = CreateEncounter(_pack.GameData);
            yield return PrepareRenderer(encounter);
            CombatUnit unit = encounter.GetObjectGroup(encounter.PlayerSide, 0).PrimaryMember;
            view.Renderer.Focus(unit);
            view.Renderer.ShowImpact(
                unit,
                HardpointWeaponType.LaserCannon,
                TacticalCombatImpactKind.Shield,
                encounter
                    .InstalledWeapons.Select(weapon => weapon.Projectile?.ShieldImpactEffect)
                    .First(effect => effect != null)
            );
            view.Renderer.AdvanceEffects(0);
            MeshRenderer impact = view
                .Renderer.GetComponentsInChildren<MeshRenderer>(true)
                .Single(item => item.name == "Impact");
            Assert.IsTrue(impact.enabled);

            Assert.IsTrue(view.Renderer.ShowCategory(0));
            view.Renderer.AdvanceEffects(0);

            Assert.IsFalse(impact.enabled);
            view.Renderer.ShowImpact(
                unit,
                HardpointWeaponType.LaserCannon,
                TacticalCombatImpactKind.Shield,
                encounter
                    .InstalledWeapons.Select(weapon => weapon.Projectile?.ShieldImpactEffect)
                    .First(effect => effect != null)
            );
            Assert.IsFalse(impact.enabled);
            view.Renderer.Focus(unit);
            view.Renderer.ShowImpact(
                unit,
                HardpointWeaponType.LaserCannon,
                TacticalCombatImpactKind.Hull,
                encounter
                    .InstalledWeapons.Select(weapon => weapon.Projectile?.HullImpactEffect)
                    .First(effect => effect != null)
            );
            view.Renderer.AdvanceEffects(0);
            Assert.IsTrue(impact.enabled);
        }

        [UnityTest]
        public IEnumerator ShowImpact_InspectedPrimaryChangesBeforeCameraRefresh_ResolvesLiveCategoryOwner()
        {
            TacticalCombatSession encounter = CreateEncounter(
                _pack.GameData,
                allCapitalsPlayer: true
            );
            yield return PrepareRenderer(encounter);
            CombatUnit previous = encounter.GetObjectGroup(encounter.PlayerSide, 0).PrimaryMember;
            CombatUnit current = encounter.GetObjectGroup(encounter.PlayerSide, 1).PrimaryMember;
            Assert.IsTrue(view.Renderer.ShowCategory(0));
            Vector3 cameraPosition = view.Renderer.Camera.transform.position;
            view.Renderer.ShowImpact(
                previous,
                HardpointWeaponType.LaserCannon,
                TacticalCombatImpactKind.Shield,
                encounter
                    .InstalledWeapons.Select(weapon => weapon.Projectile?.ShieldImpactEffect)
                    .First(effect => effect != null)
            );
            encounter.Selection.QueueObjectCategory(1);
            encounter.Selection.ProcessPendingCommands();
            Assert.AreSame(current, encounter.Selection.PrimaryUnit);

            view.Renderer.ShowImpact(
                current,
                HardpointWeaponType.LaserCannon,
                TacticalCombatImpactKind.Shield,
                encounter
                    .InstalledWeapons.Select(weapon => weapon.Projectile?.ShieldImpactEffect)
                    .First(effect => effect != null)
            );

            Assert.IsFalse(
                view.Renderer.GetComponentsInChildren<MeshRenderer>(true)
                    .Any(item => item.name == "Impact" && item.enabled)
            );
            view.Renderer.ShowDestruction(previous);
            Assert.AreEqual(
                1,
                view.Renderer.GetComponentsInChildren<MeshRenderer>(true)
                    .Count(item => item.name == "Impact" && item.enabled)
            );
            Assert.AreEqual(cameraPosition, view.Renderer.Camera.transform.position);
        }

        [UnityTest]
        public IEnumerator ShowCategory_AppliedRouteAndTarget_PrefersAppliedPointOverRequestedChanges()
        {
            TacticalCombatSession encounter = CreateEncounter(_pack.GameData);
            yield return PrepareRenderer(encounter);
            TacticalCombatGroup group = encounter.GetObjectGroup(encounter.PlayerSide, 0);
            group.SetTarget(
                encounter.Units.First(item =>
                    item.Side != encounter.PlayerSide && !item.IsBattleStation
                )
            );
            Vector3N point = encounter.Navigation.Waypoints[0];
            group.SetWaypoint(point);
            encounter.SetWaypoint(group, encounter.Navigation.Waypoints[1]);

            Assert.IsTrue(view.Renderer.ShowCategory(0));

            Transform root = view
                .Renderer.GetComponentsInChildren<Transform>(true)
                .Single(item => item.name == group.PrimaryMember.InstanceID);
            Vector3 destination = root.parent.TransformPoint(
                new Vector3(point.X, point.Y, point.Z)
            );
            Vector3 direction = (destination - view.Renderer.Camera.transform.position).normalized;
            Assert.That(
                Vector3.Dot(view.Renderer.Camera.transform.forward, direction),
                Is.EqualTo(1).Within(0.0001f)
            );
            Assert.AreEqual(point, group.PrimaryWaypoint);
        }

        [UnityTest]
        public IEnumerator ShowCategory_MembershipTransferPending_UsesAppliedLeader()
        {
            TacticalCombatSession encounter = CreateEncounter(
                _pack.GameData,
                allCapitalsPlayer: true
            );
            yield return PrepareRenderer(encounter);
            TacticalCombatGroup group = encounter.GetObjectGroup(encounter.PlayerSide, 0);
            CombatUnit applied = group.PrimaryMember;
            CombatUnit requested = encounter.GetObjectGroup(encounter.PlayerSide, 1).PrimaryMember;
            encounter.AddGroupMember(group, requested);
            encounter.RemoveGroupMember(group, applied);

            Assert.IsTrue(view.Renderer.ShowCategory(0));

            Assert.AreSame(applied, group.PrimaryMember);
            Assert.AreSame(requested, group.RequestedLeader);
            AssertCategoryOffset(applied);
        }

        [UnityTest]
        public IEnumerator ShowCategory_OtherObjectCategoryInspected_UsesGlobalInspectedObject()
        {
            TacticalCombatSession encounter = CreateEncounter(
                _pack.GameData,
                allCapitalsPlayer: true
            );
            yield return PrepareRenderer(encounter);
            encounter.Selection.QueueObjectCategory(0);
            encounter.Selection.ProcessPendingCommands();
            CombatUnit inspected = encounter.Selection.PrimaryUnit;

            Assert.IsTrue(view.Renderer.ShowCategory(1));

            Assert.AreSame(
                encounter.GetObjectGroup(encounter.PlayerSide, 0).PrimaryMember,
                inspected
            );
            Assert.AreNotSame(
                encounter.GetObjectGroup(encounter.PlayerSide, 1).PrimaryMember,
                inspected
            );
            AssertCategoryOffset(inspected);
        }

        [UnityTest]
        public IEnumerator ShowCategory_CategoryCleared_ResumesPrimaryViewWithoutChangingSelection()
        {
            TacticalCombatSession encounter = CreateEncounter(_pack.GameData);
            yield return PrepareRenderer(encounter);
            view.Renderer.ApplyCameraCommand(TacticalCombatCameraCommand.ZoomIn);
            Vector3 position = view.Renderer.Camera.transform.position;
            Quaternion rotation = view.Renderer.Camera.transform.rotation;
            float fieldOfView = view.Renderer.Camera.fieldOfView;
            Assert.IsFalse(view.Renderer.ShowCategory(7));
            Assert.IsTrue(view.Renderer.ShowCategory(0));

            encounter.SetObjectGroup(encounter.PlayerSide, 0, null);
            view.Renderer.RenderUnits();

            Assert.AreEqual(position, view.Renderer.Camera.transform.position);
            Assert.That(
                Quaternion.Angle(rotation, view.Renderer.Camera.transform.rotation),
                Is.LessThan(0.0001f)
            );
            Assert.AreEqual(fieldOfView, view.Renderer.Camera.fieldOfView);
            Assert.AreEqual(1, view.Renderer.Camera.nearClipPlane);
            Assert.AreEqual(TacticalCombatSelectionKind.Empty, encounter.Selection.Kind);
        }

        [UnityTest]
        public IEnumerator ShowCategory_FighterWithoutModelBounds_UsesExactPresentationOrigin()
        {
            TacticalCombatSession encounter = CreateEncounter(_pack.GameData, fighterCategory: 0);
            yield return PrepareRenderer(encounter);
            CombatUnit fighter = encounter.Units.Single(item => item.IsFighter);
            Transform root = view
                .Renderer.GetComponentsInChildren<Transform>(true)
                .Single(item => item.name == fighter.InstanceID);

            Assert.IsTrue(view.Renderer.ShowCategory(8));

            Assert.AreEqual(root.position, view.Renderer.Camera.transform.position);
            Assert.That(
                Vector3.Dot(view.Renderer.Camera.transform.forward, -root.forward),
                Is.EqualTo(1).Within(0.0001f)
            );
            Assert.AreEqual(0.1f, view.Renderer.Camera.nearClipPlane);
        }

        [UnityTest]
        public IEnumerator SetInspection_CapitalPreview_FitsDisplayArtworkAboveAssignment()
        {
            TacticalCombatSession encounter = CreateEncounter(_pack.GameData);
            yield return PrepareController(encounter);
            CombatUnit unit = encounter.Units.First(item =>
                !item.IsFighter && !item.IsBattleStation
            );
            view.SetPanel(TacticalCombatHudPanel.SingleObject);
            TacticalCombatInspection inspection = new(encounter);
            TacticalCombatInspectionData details = inspection.ReadUnit(unit);
            view.SetInspection(unit, details);

            Transform panel = view.transform.Find("Canvas/Frame/Right panel");
            RawImage preview = panel.Find("Object preview").GetComponent<RawImage>();
            AssertPortrait(
                preview,
                ((CapitalShip)unit.Unit).DisplayImagePath,
                TacticalCombatHudLayout.ObjectPreview
            );
            Assert.LessOrEqual(
                UILayout.GetSourceRect(preview.rectTransform).yMax,
                UILayout.GetSourceRect((RectTransform)panel.Find("Assignment")).yMin
            );
            Assert.AreEqual(
                new RectInt(26, 52, 97, 9),
                UILayout.GetSourceRect((RectTransform)panel.Find("Assignment"))
            );

            RectTransform hullFill = (RectTransform)panel.Find("Hull/Value");
            Assert.That(hullFill.rect.width, Is.EqualTo(37).Within(0.01f));
            unit.ApplyHullLoss(unit.MaximumHull / 2f);
            view.SetInspection(unit, inspection.ReadUnit(unit));
            Assert.That(hullFill.rect.width, Is.EqualTo(19).Within(0.01f));
            unit.ApplyHullLoss(unit.Hull);
            view.SetInspection(unit, inspection.ReadUnit(unit));
            Assert.That(hullFill.rect.width, Is.Zero);

            view.SetSelection("<b>Watch</b>");
            TextMeshProUGUI name = panel.Find("Name").GetComponent<TextMeshProUGUI>();
            Canvas.ForceUpdateCanvases();
            name.ForceMeshUpdate();
            Assert.Greater(name.textInfo.characterCount, 0);
            Assert.AreEqual('<', name.textInfo.characterInfo[0].character);

            view.SetPanel(TacticalCombatHudPanel.FighterGroup);
            Assert.IsFalse(preview.gameObject.activeInHierarchy);
        }

        [UnityTest]
        public IEnumerator SetFighterInspection_Squadron_FitsDisplayArtworkAboveCounts()
        {
            TacticalCombatSession encounter = CreateEncounter(_pack.GameData, fighterCategory: 0);
            yield return PrepareController(encounter);
            TacticalCombatGroup group = encounter.GetFighterGroup(encounter.PlayerSide, 0);
            Starfighter fighter = (Starfighter)group.RequestedMembers.Single().Unit;
            TacticalCombatInspection inspection = new(encounter);
            view.SetPanel(TacticalCombatHudPanel.FighterGroup);
            view.SetFighterInspection(inspection.ReadFighters(group, 0));

            Transform panel = view.transform.Find("Canvas/Frame/Right panel");
            RawImage preview = panel.Find("Fighter preview").GetComponent<RawImage>();
            AssertPortrait(
                preview,
                fighter.DisplayImagePath,
                TacticalCombatHudLayout.FighterPreview
            );
            Assert.LessOrEqual(
                UILayout.GetSourceRect(preview.rectTransform).yMax,
                UILayout.GetSourceRect((RectTransform)panel.Find("Fighter counts")).yMin
            );
        }

        [UnityTest]
        public IEnumerator SetInspection_FactionPortrait_KeepsAspectRatioWithinOriginalSlot()
        {
            TacticalCombatSession encounter = CreateEncounter(_pack.GameData);
            yield return PrepareController(encounter);
            CombatUnit unit = encounter.GetUnit("ALCS008");
            TacticalCombatInspectionData details = new TacticalCombatInspection(encounter).ReadUnit(
                unit
            );
            CapitalShip alternate = (CapitalShip)encounter.GetUnit("CSEM015").Unit;
            view.PrepareArtwork(
                _themes.GetTheme(null),
                new FactionTheme
                {
                    SpaceCombat = new()
                    {
                        Hud = new()
                        {
                            new()
                            {
                                Key = "unit-preview-" + details.PreviewTypeID,
                                Path = alternate.DisplayImagePath,
                            },
                        },
                    },
                },
                assets
            );
            view.SetPanel(TacticalCombatHudPanel.SingleObject);
            view.SetInspection(unit, details);
            RawImage preview = view
                .transform.Find("Canvas/Frame/Right panel/Object preview")
                .GetComponent<RawImage>();
            AssertPortrait(
                preview,
                alternate.DisplayImagePath,
                TacticalCombatHudLayout.ObjectPreview
            );
        }

        [UnityTest]
        public IEnumerator SetPanel_WithdrawalConfirmation_RendersCompleteText()
        {
            yield return PrepareController(CreateEncounter(_pack.GameData));
            view.SetPanel(TacticalCombatHudPanel.WithdrawalConfirmation);
            Transform panel = view.transform.Find("Canvas/Frame/WithdrawalConfirmation");
            Canvas.ForceUpdateCanvases();

            foreach (string name in new[] { "Withdrawal title", "Withdrawal question" })
            {
                TextMeshProUGUI label = panel.Find(name).GetComponent<TextMeshProUGUI>();
                label.ForceMeshUpdate();
                Assert.AreEqual(label.text.Length, label.textInfo.characterCount, name);
                Assert.IsFalse(label.isTextTruncated, name);
            }
        }

        [UnityTest]
        public IEnumerator Advance_InspectingTransport_ScrollsToLastPassengerUntilShipChanges()
        {
            var encounter = CreateEncounter(_pack.GameData, allCapitalsPlayer: true);
            yield return InspectTransport(encounter);
            var transport = encounter.Selection.PrimaryUnit;
            var row = view.GetComponentInChildren<ScrollRect>();
            var portraits = row.content.GetComponentsInChildren<RawImage>();
            Assert.AreEqual(5, portraits.Length);
            AssertPortrait(
                portraits[0],
                _pack.GameData.Regiments[0].DisplayImagePath,
                new RectInt(0, 0, 32, 32)
            );
            Assert.IsTrue(row.horizontalScrollbar.gameObject.activeInHierarchy);

            GameObject viewport = row.viewport.gameObject;
            PointerEventData wheel = new(null) { scrollDelta = Vector2.down };
            ExecuteEvents.ExecuteHierarchy(viewport, wheel, ExecuteEvents.scrollHandler);
            Assert.AreEqual(-32, row.content.anchoredPosition.x, 0.01f);
            wheel.scrollDelta = Vector2.up;
            ExecuteEvents.ExecuteHierarchy(viewport, wheel, ExecuteEvents.scrollHandler);
            Assert.AreEqual(0, row.content.anchoredPosition.x, 0.01f);

            row.horizontalScrollbar.value = 1;
            controller.Advance(0.2f);
            yield return null;
            Assert.AreEqual(-38, row.content.anchoredPosition.x, 0.01f);
            encounter.Selection.QueueDisplayMode(true);
            controller.Advance(0.2f);
            Assert.AreNotEqual(transport.InstanceID, encounter.Selection.PrimaryUnit.InstanceID);
            yield return null;
            Assert.AreEqual(Vector2.zero, row.content.anchoredPosition);
            Assert.IsEmpty(row.content.GetComponentsInChildren<RawImage>());
            Assert.IsFalse(row.horizontalScrollbar.gameObject.activeInHierarchy);
        }

        [UnityTest]
        public IEnumerator PrepareArtwork_ThemeWithoutPassengerButtons_KeepsFullWidthScrollbar()
        {
            var encounter = CreateEncounter(_pack.GameData, allCapitalsPlayer: true);
            yield return InspectTransport(encounter);
            var neutral = new FactionTheme
            {
                SpaceCombat = new()
                {
                    Hud = _themes
                        .GetTheme(null)
                        .SpaceCombat.Hud.Where(image =>
                            !image.Key.StartsWith("personnel-", StringComparison.Ordinal)
                        )
                        .ToList(),
                },
            };
            view.PrepareArtwork(neutral, new FactionTheme(), assets);
            controller.Advance(0.2f);
            yield return null;
            var row = view.GetComponentInChildren<ScrollRect>();
            Assert.IsNotNull(row);
            var bar = row.horizontalScrollbar;
            Assert.IsFalse(bar.transform.Find("Left").GetComponent<Image>().enabled);
            Assert.IsFalse(bar.transform.Find("Right").GetComponent<Image>().enabled);
            Assert.AreEqual(
                ((RectTransform)bar.transform).rect.width,
                ((RectTransform)bar.handleRect.parent).rect.width
            );
            bar.value = 1;
            Assert.AreEqual(-38, row.content.anchoredPosition.x, 0.01f);
        }

        [UnityTest]
        public IEnumerator PointerClick_PassengerScrollbar_ScrollsByArrowTrackAndGrip()
        {
            var encounter = CreateEncounter(_pack.GameData, allCapitalsPlayer: true);
            yield return InspectTransport(encounter);
            var row = view.GetComponentInChildren<ScrollRect>();
            var bar = row.horizontalScrollbar;
            var left = bar.transform.Find("Left").GetComponent<Image>();
            var right = bar.transform.Find("Right").GetComponent<Image>();
            Assert.AreEqual(new Vector4(5, 0, 5, 0), bar.image.sprite.border);
            Assert.AreEqual(8, bar.handleRect.rect.height);
            InputTestFixture input = new();
            input.Setup();
            QueuedMouseTestEventSystem events = null;
            try
            {
                Mouse mouse = InputSystem.AddDevice<Mouse>();
                events = CreateQueuedMouseEventSystem(1);
                Vector2 next = ScreenPoint(right.rectTransform);
                SampleMouse(events, mouse, next, 0);
                SampleMouse(events, mouse, next, 1);
                Assert.AreNotSame(right.sprite, right.overrideSprite);
                SampleMouse(events, mouse, next, 0);
                Assert.AreSame(right.sprite, right.overrideSprite);
                Assert.AreEqual(-32, row.content.anchoredPosition.x, 0.01f);

                Vector2 previous = ScreenPoint(left.rectTransform);
                SampleMouse(events, mouse, previous, 1);
                SampleMouse(events, mouse, previous, 0);
                Assert.AreEqual(0, row.content.anchoredPosition.x, 0.01f);

                Vector2 track = ScreenPoint((RectTransform)bar.handleRect.parent, 0.95f);
                SampleMouse(events, mouse, track, 1);
                SampleMouse(events, mouse, track, 0);
                Assert.AreEqual(-38, row.content.anchoredPosition.x, 0.01f);

                Vector2 grip = ScreenPoint(bar.handleRect);
                SampleMouse(events, mouse, grip, 1);
                SampleMouse(events, mouse, previous, 1);
                SampleMouse(events, mouse, previous, 0);
                Assert.AreEqual(0, row.content.anchoredPosition.x, 0.01f);
            }
            finally
            {
                DestroyQueuedMouseEventSystem(events);
                input.TearDown();
            }
        }

        [UnityTest]
        public IEnumerator PointerClick_InspectionArrows_CyclesShipsFromLowerEnd()
        {
            TacticalCombatSession encounter = CreateEncounter(
                _pack.GameData,
                allCapitalsPlayer: true
            );
            encounter.IsPaused = true;
            yield return PrepareController(encounter);
            TacticalCombatHudButton next = SelectInspectionButton(encounter);
            CombatUnit[] capitals = encounter
                .Units.Where(unit =>
                    unit.Side == encounter.PlayerSide && !unit.IsFighter && !unit.IsBattleStation
                )
                .OrderBy(unit => unit.Index)
                .ToArray();
            Assert.AreEqual(TacticalCombatSelectionKind.SingleObject, encounter.Selection.Kind);
            Assert.AreSame(capitals[0], encounter.Selection.PrimaryUnit);
            TacticalCombatHudButton previous =
                view.GetComponentsInChildren<TacticalCombatHudButton>()
                    .Single(button => button.name == nameof(TacticalCombatControl.PreviousObject));

            GameObject events = new("Inspection arrow events", typeof(EventSystem));
            try
            {
                yield return null;
                Canvas.ForceUpdateCanvases();
                EventSystem eventSystem = events.GetComponent<EventSystem>();
                ClickHudButton(next, eventSystem, 0.1f);
                controller.Advance(0);
                Assert.AreSame(capitals[1], encounter.Selection.PrimaryUnit);

                ClickHudButton(previous, eventSystem, 0.1f);
                controller.Advance(0);
                Assert.AreSame(capitals[0], encounter.Selection.PrimaryUnit);
            }
            finally
            {
                Object.Destroy(events);
            }
        }

        [UnityTest]
        public IEnumerator Advance_HeldOrbitKeys_RotateAndTiltEveryFrame()
        {
            InputTestFixture input = new();
            input.Setup();
            try
            {
                Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
                TacticalCombatSession encounter = CreateEncounter(_pack.GameData);
                encounter.IsPaused = true;
                yield return PrepareController(encounter);
                Transform camera = view.Renderer.Camera.transform;
                foreach (
                    (Key key, int axis, int sign) in new[]
                    {
                        (Key.Q, 1, -1),
                        (Key.E, 1, 1),
                        (Key.Numpad8, 0, 1),
                        (Key.Numpad2, 0, -1),
                    }
                )
                {
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState(key));
                    InputSystem.Update();
                    for (int frame = 0; frame < 4; frame++)
                    {
                        float angle = camera.eulerAngles[axis];
                        controller.Advance(1f / 60);
                        Assert.That(
                            Mathf.DeltaAngle(angle, camera.eulerAngles[axis]),
                            Is.EqualTo(sign * 25f / 60).Within(0.001f)
                        );
                    }

                    InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                    InputSystem.Update();
                    Quaternion released = camera.rotation;
                    controller.Advance(1f / 60);
                    Assert.AreEqual(released, camera.rotation);
                }
            }
            finally
            {
                input.TearDown();
            }
        }

        [UnityTest]
        public IEnumerator Advance_HeldOrbitKeys_RespondImmediatelyToBothShiftKeys()
        {
            InputTestFixture input = new();
            input.Setup();
            try
            {
                Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
                TacticalCombatSession encounter = CreateEncounter(_pack.GameData);
                encounter.IsPaused = true;
                UserInputSettings settings = new();
                yield return PrepareController(encounter, inputSettings: settings);
                Transform camera = view.Renderer.Camera.transform;

                foreach ((Key turn, int sign) in new[] { (Key.Q, -1), (Key.E, 1) })
                {
                    CheckYaw(sign, turn);
                    CheckYaw(sign * 2, turn, Key.LeftShift);
                    CheckYaw(sign, turn);
                    CheckYaw(sign * 2, turn, Key.RightShift);
                    CheckYaw(0, Key.RightShift);
                }

                settings.TacticalOrbitSpeed = 1.5f;
                settings.TacticalPanBoost = 3f;
                InputAction boost = view.GetComponent<InputManager>()
                    .Asset.FindAction("Tactical/PanBoost", true);
                boost.ApplyBindingOverride(0, "<Keyboard>/leftAlt");
                CheckYaw(1.5f, Key.E, Key.LeftShift);
                CheckYaw(4.5f, Key.E, Key.LeftAlt);

                void CheckYaw(float multiplier, params Key[] keys)
                {
                    SendKeys(keyboard, keys);
                    float before = camera.eulerAngles.y;
                    controller.Advance(1f / 60);
                    Assert.That(
                        Mathf.DeltaAngle(before, camera.eulerAngles.y),
                        Is.EqualTo(multiplier * 25f / 60).Within(0.001f),
                        string.Join(" + ", keys)
                    );
                }
            }
            finally
            {
                input.TearDown();
            }
        }

        [UnityTest]
        public IEnumerator Advance_TabBoundToOrbit_IgnoresAltTabAndRespectsReboundBoost()
        {
            InputTestFixture input = new();
            input.Setup();
            try
            {
                Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
                TacticalCombatSession encounter = CreateEncounter(_pack.GameData);
                encounter.IsPaused = true;
                yield return PrepareController(encounter);
                controller.Advance(0);

                var manager = view.GetComponent<InputManager>();
                var orbit = manager.Asset.FindAction("Tactical/OrbitLeft", true);
                var boost = manager.Asset.FindAction("Tactical/PanBoost", true);
                int primary = orbit.bindings.IndexOf(binding => binding.name == "Primary");
                orbit.ApplyBindingOverride(primary, "<Keyboard>/tab");
                manager.LoadBindingOverrides(manager.SaveBindingOverrides());

                Transform camera = view.Renderer.Camera.transform;
                Quaternion initial = camera.rotation;
                SendKeys(keyboard, Key.LeftAlt, Key.Tab);
                controller.Advance(1f / 30);
                Assert.AreEqual(initial, camera.rotation);
                SendKeys(keyboard, Key.Tab);
                controller.Advance(1f / 30);
                Assert.AreEqual(initial, camera.rotation);

                SendKeys(keyboard);
                SendKeys(keyboard, Key.Tab);
                controller.Advance(1f / 30);
                float normal = Quaternion.Angle(initial, camera.rotation);
                Assert.Greater(normal, 0f);
                SendKeys(keyboard);

                int chord = orbit.bindings.IndexOf(binding => binding.name == "SecondaryChord");
                orbit.ApplyBindingOverride(chord + 1, "<Keyboard>/k");
                orbit.ApplyBindingOverride(chord + 2, "<Keyboard>/alt");
                Quaternion before = camera.rotation;
                SendKeys(keyboard, Key.RightAlt, Key.LeftShift, Key.K);
                controller.Advance(1f / 30);
                Assert.Greater(Quaternion.Angle(before, camera.rotation), normal);
                SendKeys(keyboard);

                orbit.ApplyBindingOverride(primary, "<Keyboard>/q");
                boost.ApplyBindingOverride(
                    boost.bindings.IndexOf(binding => binding.name == "Primary"),
                    "<Keyboard>/leftAlt"
                );
                before = camera.rotation;
                SendKeys(keyboard, Key.LeftAlt, Key.Q);
                controller.Advance(1f / 30);
                Assert.Greater(Quaternion.Angle(before, camera.rotation), normal);
            }
            finally
            {
                input.TearDown();
            }
        }

        [UnityTest]
        public IEnumerator Advance_ModifierAfterHeldKey_KeepsPanDirection()
        {
            InputTestFixture input = new();
            input.Setup();
            try
            {
                InputSystem.settings.shortcutKeysConsumeInput = true;
                Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
                TacticalCombatSession encounter = CreateEncounter(_pack.GameData);
                encounter.IsPaused = true;
                yield return PrepareController(encounter);
                controller.Advance(0);
                var manager = view.GetComponent<InputManager>();
                var backward = manager.Asset.FindAction("Tactical/PanBackward", true);
                int chord = backward.bindings.IndexOf(b => b.name == "PrimaryChord");
                backward.ApplyBindingOverride(0, "");
                backward.ApplyBindingOverride(chord + 1, "<Keyboard>/w");
                backward.ApplyBindingOverride(chord + 2, "<Keyboard>/shift");
                manager.LoadBindingOverrides(manager.SaveBindingOverrides());
                Transform camera = view.Renderer.Camera.transform;
                var axis = Vector3.ProjectOnPlane(camera.forward, Vector3.up).normalized;
                float Step(params Key[] keys)
                {
                    input.currentTime += 0.02;
                    SendKeys(keyboard, keys);
                    var pos = camera.position;
                    controller.Advance(1f / 60);
                    float d = Vector3.Dot(camera.position - pos, axis);
                    return d;
                }
                Assert.Less(Step(Key.LeftShift, Key.W), 0);
                Step();
                Assert.Greater(Step(Key.W), 0);
                Assert.Greater(Step(Key.W, Key.LeftShift), 0);
            }
            finally
            {
                input.TearDown();
            }
        }

        [UnityTest]
        public IEnumerator Advance_HeldArrowsAndWasd_PanAcrossTheBattlePlane()
        {
            InputTestFixture input = new();
            input.Setup();
            try
            {
                Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
                TacticalCombatSession encounter = CreateEncounter(_pack.GameData);
                encounter.IsPaused = true;
                yield return PrepareController(encounter);
                controller.Advance(0);
                Transform camera = view.Renderer.Camera.transform;
                Quaternion rotation = camera.rotation;
                float height = camera.position.y;
                Vector3 forward = Vector3.ProjectOnPlane(camera.forward, Vector3.up).normalized;

                foreach (
                    (Key key, Vector3 direction) in new[]
                    {
                        (Key.RightArrow, camera.right),
                        (Key.LeftArrow, -camera.right),
                        (Key.UpArrow, forward),
                        (Key.DownArrow, -forward),
                        (Key.D, camera.right),
                        (Key.A, -camera.right),
                        (Key.W, forward),
                        (Key.S, -forward),
                    }
                )
                {
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState(key));
                    InputSystem.Update();
                    Vector3 panStart = camera.position;
                    for (int frame = 0; frame < 2; frame++)
                    {
                        Vector3 before = camera.position;
                        controller.Advance(1f / 60);
                        Assert.Greater(Vector3.Dot(camera.position - before, direction), 0);
                        Assert.AreEqual(rotation, camera.rotation);
                        Assert.AreEqual(height, camera.position.y);
                    }

                    float normalStep = Vector3.Dot(camera.position - panStart, direction) / 2;
                    foreach (Key shift in new[] { Key.LeftShift, Key.RightShift })
                    {
                        InputSystem.QueueStateEvent(keyboard, new KeyboardState(key, shift));
                        InputSystem.Update();
                        Vector3 before = camera.position;
                        controller.Advance(1f / 60);
                        Assert.That(
                            Vector3.Dot(camera.position - before, direction),
                            Is.EqualTo(normalStep * 2).Within(0.004f)
                        );
                        Assert.AreEqual(height, camera.position.y);
                    }

                    InputSystem.QueueStateEvent(keyboard, new KeyboardState(key));
                    InputSystem.Update();
                    Vector3 shiftReleased = camera.position;
                    controller.Advance(1f / 60);
                    Assert.That(
                        Vector3.Dot(camera.position - shiftReleased, direction),
                        Is.EqualTo(normalStep).Within(0.004f)
                    );

                    InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.LeftShift));
                    InputSystem.Update();
                    Vector3 released = camera.position;
                    controller.Advance(1f / 60);
                    Assert.AreEqual(released, camera.position);
                }

                InputAction panForward = view.GetComponent<InputManager>()
                    .Asset.FindAction("Tactical/PanForward", true);
                panForward.ApplyBindingOverride(0, "<Keyboard>/t");
                Vector3 originalPosition = camera.position;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.W));
                InputSystem.Update();
                controller.Advance(1f / 60);
                Assert.AreEqual(originalPosition, camera.position);

                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.T));
                InputSystem.Update();
                controller.Advance(1f / 60);
                Assert.Greater(Vector3.Dot(camera.position - originalPosition, forward), 0);
            }
            finally
            {
                input.TearDown();
            }
        }

        [UnityTest]
        public IEnumerator HandleKeyboardEvent_EscapeAndShiftEscape_RequestsMenuOncePerPress()
        {
            yield return PrepareController(CreateEncounter(_pack.GameData));
            int requests = 0;
            controller.MenuControlRequested += control =>
            {
                Assert.AreEqual(TacticalCombatControl.OpenOptions, control);
                requests++;
            };
            foreach (
                EventModifiers modifiers in new[] { EventModifiers.None, EventModifiers.Shift }
            )
            {
                int before = requests;
                for (int repeat = 0; repeat < 3; repeat++)
                    Assert.IsTrue(
                        view.HandleKeyboardEvent(
                            new Event
                            {
                                type = EventType.KeyDown,
                                keyCode = KeyCode.Escape,
                                modifiers = modifiers,
                            }
                        )
                    );
                Assert.AreEqual(before + 1, requests);
                Assert.IsTrue(
                    view.HandleKeyboardEvent(
                        new Event
                        {
                            type = EventType.KeyUp,
                            keyCode = KeyCode.Escape,
                            modifiers = modifiers,
                        }
                    )
                );
            }
        }

        [UnityTest]
        public IEnumerator HandleKeyboardEvent_EscapeHeldAcrossMenuClose_WaitsForRelease()
        {
            InputTestFixture input = new();
            input.Setup();
            try
            {
                Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
                yield return PrepareController(CreateEncounter(_pack.GameData));
                int requests = 0;
                controller.MenuControlRequested += _ => requests++;
                controller.SetApplicationMenuOpen(true);
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Escape));
                InputSystem.Update();
                controller.SetApplicationMenuOpen(false);

                Assert.IsTrue(
                    view.HandleKeyboardEvent(
                        new Event { type = EventType.KeyDown, keyCode = KeyCode.Escape }
                    )
                );
                Assert.Zero(requests);

                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                InputSystem.Update();
                Assert.IsTrue(
                    view.HandleKeyboardEvent(
                        new Event { type = EventType.KeyUp, keyCode = KeyCode.Escape }
                    )
                );
                Assert.IsTrue(
                    view.HandleKeyboardEvent(
                        new Event { type = EventType.KeyDown, keyCode = KeyCode.Escape }
                    )
                );
                Assert.AreEqual(1, requests);
            }
            finally
            {
                input.TearDown();
            }
        }

        [UnityTest]
        public IEnumerator ZoomKeyReleasedDuringScroll_RestoresButtonWithoutRepeatingCommand()
        {
            InputTestFixture input = new();
            input.Setup();
            try
            {
                Mouse mouse = InputSystem.AddDevice<Mouse>();
                Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
                yield return PrepareController(CreateEncounter(_pack.GameData));
                controller.Advance(0);
                TacticalCombatHudButton button =
                    view.GetComponentsInChildren<TacticalCombatHudButton>(true)
                        .Single(item => item.name == TacticalCombatControl.CameraZoomIn.ToString());
                Image icon = (Image)button.targetGraphic;
                Sprite released = icon.overrideSprite;
                int clicks = 0;
                button.onClick.AddListener(() => clicks++);

                SendKeys(keyboard, Key.Equals);
                Assert.AreNotSame(released, icon.overrideSprite);
                InputSystem.QueueStateEvent(mouse, new MouseState { scroll = Vector2.up });
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                InputSystem.Update();
                InputSystem.Update();
                controller.Advance(1f / 60);

                Assert.AreSame(released, icon.overrideSprite);
                Assert.AreEqual(1, clicks);
            }
            finally
            {
                input.TearDown();
            }
        }

        [UnityTest]
        public IEnumerator SetApplicationMenuOpen_HeldCameraKeys_WaitForANewPress()
        {
            InputTestFixture input = new();
            input.Setup();
            try
            {
                Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
                yield return PrepareController(CreateEncounter(_pack.GameData));
                var buttons = view.GetComponentsInChildren<TacticalCombatHudButton>(true);
                foreach (
                    var (key, control) in new[]
                    {
                        (Key.Enter, TacticalCombatControl.FocusCamera),
                        (Key.PageUp, TacticalCombatControl.CameraZoomIn),
                        (Key.Minus, TacticalCombatControl.CameraZoomOut),
                        (Key.Home, TacticalCombatControl.SaveCamera),
                        (Key.End, TacticalCombatControl.RestoreCamera),
                    }
                )
                {
                    int clicks = 0;
                    buttons
                        .Single(button => button.name == control.ToString())
                        .onClick.AddListener(() => clicks++);
                    controller.SetApplicationMenuOpen(true);
                    SendKeys(keyboard, key);
                    controller.SetApplicationMenuOpen(false);
                    InputSystem.Update();
                    SendKeys(keyboard);
                    Assert.AreEqual(0, clicks, key.ToString());

                    SendKeys(keyboard, key);
                    SendKeys(keyboard);
                    Assert.AreEqual(1, clicks, key.ToString());
                }
            }
            finally
            {
                input.TearDown();
            }
        }

        [UnityTest]
        public IEnumerator ReboundZoom_RespectsMenuOwnershipAndStopsAfterRelease()
        {
            InputTestFixture input = new();
            input.Setup();
            try
            {
                Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
                TacticalCombatSession encounter = CreateEncounter(_pack.GameData);
                yield return PrepareController(encounter);
                for (int frame = 0; frame < 9; frame++)
                    controller.Advance(0.5f);
                float before = view.Renderer.Camera.fieldOfView;
                bool pausedBefore = encounter.IsPaused;

                InputAction zoomIn = view.GetComponent<InputManager>()
                    .Asset.FindAction("Tactical/ZoomIn", true);
                int primary = zoomIn.bindings.IndexOf(binding => binding.name == "Primary");
                zoomIn.ApplyBindingOverride(primary, "<Keyboard>/t");

                controller.SetApplicationMenuOpen(true);
                SendKeys(keyboard, Key.T);
                SendKeys(keyboard);
                Assert.IsFalse(
                    view.HandleKeyboardEvent(
                        new Event { type = EventType.KeyDown, keyCode = KeyCode.F1 }
                    )
                );
                controller.Advance(1f / 60);
                Assert.AreEqual(before, view.Renderer.Camera.fieldOfView);
                Assert.AreEqual(pausedBefore, encounter.IsPaused);
                controller.SetApplicationMenuOpen(false);

                SendKeys(keyboard, Key.Equals);
                SendKeys(keyboard);
                controller.Advance(1f / 60);
                Assert.AreEqual(before, view.Renderer.Camera.fieldOfView);

                SendKeys(keyboard, Key.T);
                controller.Advance(1f / 60);
                Assert.Less(view.Renderer.Camera.fieldOfView, before);
                SendKeys(keyboard);

                for (int frame = 0; frame < 60; frame++)
                    controller.Advance(1f / 60);
                float settled = view.Renderer.Camera.fieldOfView;
                controller.Advance(0.5f);
                Assert.AreEqual(settled, view.Renderer.Camera.fieldOfView, 0.0001f);
            }
            finally
            {
                input.TearDown();
            }
        }

        [UnityTest]
        public IEnumerator RenderUnits_DepartingParticipant_UsesTemporaryPoseWithoutMovingSimulation()
        {
            TacticalCombatSession encounter = CreateWithdrawalEncounter(_pack.GameData);
            CombatUnit unit = encounter.GetUnit("departing");
            yield return PrepareRenderer(encounter);
            Assert.IsTrue(encounter.BeginWithdrawal(encounter.PlayerSide));
            for (
                int frame = 0;
                frame < 1000 && unit.Status != CombatUnitStatus.EnteringHyperspace;
                frame++
            )
                encounter.Advance(100);
            Assert.AreEqual(CombatUnitStatus.EnteringHyperspace, unit.Status);
            Assert.Less(unit.HyperspaceMilliseconds, 4000);
            Vector3N position = unit.Position;
            TacticalCombatDeparturePose expected = TacticalCombatDeparturePose.Evaluate(
                unit.Index,
                TacticalCombatRenderer.GetHyperspaceStagger(unit),
                position,
                encounter.GetSide(unit.Side).Forward,
                unit.HyperspaceMilliseconds
            );

            view.Renderer.RenderUnits();

            Transform root = view
                .Renderer.GetComponentsInChildren<Transform>(true)
                .Single(item => item.name == unit.InstanceID);
            Assert.AreEqual(
                new Vector3(expected.Position.X, expected.Position.Y, expected.Position.Z),
                root.localPosition
            );
            Assert.AreEqual(position, unit.Position);
            Assert.AreNotEqual(new Vector3(position.X, position.Y, position.Z), root.localPosition);
        }

        [UnityTest]
        public IEnumerator ShowShotAndImpact_DepartingTarget_FollowsPresentationWithoutMovingSimulation()
        {
            TacticalCombatSession encounter = CreateEncounter(_pack.GameData);
            yield return PrepareRenderer(encounter);
            CombatUnit source = encounter.GetUnit("CSEM006");
            CombatUnit target = encounter.GetUnit("ALCS008");
            Vector3N canonical = target.Position;
            target.Status = CombatUnitStatus.EnteringHyperspace;
            target.HyperspaceMilliseconds = 1500;

            view.Renderer.ShowShot(
                new TacticalCombatShot(source, target, HardpointWeaponType.LaserCannon, 50),
                1
            );
            view.Renderer.ShowImpact(
                target,
                HardpointWeaponType.LaserCannon,
                TacticalCombatImpactKind.Shield,
                encounter
                    .InstalledWeapons.Select(weapon => weapon.Projectile?.ShieldImpactEffect)
                    .First(effect => effect != null)
            );
            view.Renderer.AdvanceEffects(.5f);

            Transform[] objects = view.Renderer.GetComponentsInChildren<Transform>(true);
            Transform sourceRoot = objects.Single(item => item.name == source.InstanceID);
            Transform targetRoot = objects.Single(item => item.name == target.InstanceID);
            Transform beam = objects.Single(item => item.name == "Weapon beam");
            Assert.AreNotEqual(
                new Vector3(canonical.X, canonical.Y, canonical.Z),
                targetRoot.localPosition
            );
            Assert.AreEqual(
                (sourceRoot.localPosition + targetRoot.localPosition) * .5f,
                beam.localPosition
            );
            Vector3 cameraPosition = targetRoot.parent.InverseTransformPoint(
                view.Renderer.Camera.transform.position
            );
            Vector3 towardCamera = (cameraPosition - targetRoot.localPosition).normalized;
            Vector3 expectedImpact = targetRoot.parent.TransformPoint(
                targetRoot.localPosition + towardCamera
            );
            Assert.Less(
                Vector3.Distance(
                    expectedImpact,
                    objects.Single(item => item.name == "Impact").position
                ),
                .0001f
            );
            Assert.AreEqual(canonical, target.Position);
        }

        [UnityTest]
        public IEnumerator HandleKeyboardEvent_CategoryRepeats_PostsEveryPressAndIgnoresRelease()
        {
            TacticalCombatSession encounter = CreateEncounter(_pack.GameData);
            yield return PrepareController(encounter, nativeInput: true);
            for (int frame = 0; frame < 9; frame++)
                controller.Advance(0.5f);
            TacticalCombatGroup group = encounter.GetGroup(
                encounter.Units.First(unit => unit.Side == encounter.PlayerSide && !unit.IsFighter)
            );
            encounter.SetObjectGroup(encounter.PlayerSide, 0, group);
            TacticalCombatHudButton button = view.GetComponentsInChildren<TacticalCombatHudButton>(
                    true
                )
                .Single(item => item.name == nameof(TacticalCombatControl.ObjectGroup1));
            int presses = 0;
            button.onClick.AddListener(() => presses++);
            view.SetControlEnabled(TacticalCombatControl.ObjectGroup1, false);

            for (int index = 0; index < 3; index++)
                Assert.IsTrue(
                    view.HandleKeyboardEvent(
                        new Event { type = EventType.KeyDown, keyCode = KeyCode.Alpha1 }
                    )
                );
            Sprite pressed = ((Image)button.targetGraphic).overrideSprite;
            Assert.IsTrue(
                view.HandleKeyboardEvent(
                    new Event { type = EventType.KeyUp, keyCode = KeyCode.Alpha1 }
                )
            );

            Assert.AreEqual(3, presses);
            Assert.AreSame(pressed, ((Image)button.targetGraphic).overrideSprite);
            controller.Advance(0);
            Assert.AreEqual(TacticalCombatSelectionKind.ObjectGroup, encounter.Selection.Kind);
            Assert.AreSame(group, encounter.Selection.Group);
        }

        [UnityTest]
        public IEnumerator Bindings_Arrival_PreservesCameraWithoutAdmittingDirectCommands()
        {
            InputTestFixture input = new();
            input.Setup();
            try
            {
                Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
                TacticalCombatSession encounter = CreateEncounter(_pack.GameData);
                yield return PrepareController(encounter);
                controller.Advance(0);
                Assert.IsTrue(encounter.IsArriving);
                float before = view.Renderer.Camera.fieldOfView;

                SendKeys(keyboard, Key.PageUp);
                SendKeys(keyboard);
                SendKeys(keyboard, Key.Space);
                SendKeys(keyboard);
                SendKeys(keyboard, Key.Digit1);
                SendKeys(keyboard);
                controller.Advance(1f / 60);

                Assert.Less(view.Renderer.Camera.fieldOfView, before);
                Assert.AreEqual(TacticalCombatSelectionKind.Empty, encounter.Selection.Kind);
                Assert.IsFalse(encounter.IsDirectControlEnabled);
            }
            finally
            {
                input.TearDown();
            }
        }

        [UnityTest]
        public IEnumerator HandleKeyboardEvent_HeldTab_TraversesOnceUntilReleased()
        {
            TacticalCombatSession encounter = CreateEncounter(_pack.GameData);
            yield return PrepareController(encounter, nativeInput: true);
            for (int frame = 0; frame < 9; frame++)
                controller.Advance(0.5f);
            CombatUnit unit = encounter.Units.First(item =>
                item.Side == encounter.PlayerSide && !item.IsFighter
            );
            encounter.Selection.QueueObject(unit, false);
            controller.Advance(0);
            TacticalCombatHudButton button = view.GetComponentsInChildren<TacticalCombatHudButton>(
                    true
                )
                .Single(item =>
                    item.name == nameof(TacticalCombatControl.NextObject)
                    && item.gameObject.activeInHierarchy
                );
            Sprite before = ((Image)button.targetGraphic).overrideSprite;
            int presses = 0;
            button.onClick.AddListener(() => presses++);

            for (int index = 0; index < 3; index++)
            {
                Assert.IsTrue(
                    view.HandleKeyboardEvent(
                        new Event { type = EventType.KeyDown, keyCode = KeyCode.Tab }
                    )
                );
                Assert.AreSame(before, ((Image)button.targetGraphic).overrideSprite);
            }
            Assert.AreEqual(1, presses);
            Assert.IsTrue(
                view.HandleKeyboardEvent(
                    new Event { type = EventType.KeyUp, keyCode = KeyCode.Tab }
                )
            );

            Assert.IsTrue(
                view.HandleKeyboardEvent(
                    new Event { type = EventType.KeyDown, keyCode = KeyCode.Tab }
                )
            );
            Assert.AreEqual(2, presses);
        }

        [UnityTest]
        public IEnumerator HandleTacticalShortcut_AltTab_IgnoresPlainTabButAllowsExplicitAltChord()
        {
            InputTestFixture input = new();
            input.Setup();
            try
            {
                InputSystem.settings.shortcutKeysConsumeInput = true;
                Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
                TacticalCombatSession encounter = CreateEncounter(_pack.GameData);
                yield return PrepareController(encounter);
                TacticalCombatHudButton button = SelectInspectionButton(encounter);
                int presses = 0;
                button.onClick.AddListener(() => presses++);
                SendKeys(keyboard, Key.LeftAlt);
                SendKeys(keyboard, Key.LeftAlt, Key.Tab);
                SendKeys(keyboard);
                Assert.AreEqual(0, presses);
                SendKeys(keyboard, Key.Tab);
                SendKeys(keyboard);
                Assert.AreEqual(1, presses);

                InputAction next = view.GetComponent<InputManager>()
                    .Asset.FindAction("Tactical/NextShip", true);
                int chord = next.bindings.IndexOf(binding => binding.name == "SecondaryChord");
                next.ApplyBindingOverride(chord + 1, "<Keyboard>/k");
                next.ApplyBindingOverride(chord + 2, "<Keyboard>/alt");
                SendKeys(keyboard, Key.RightAlt);
                SendKeys(keyboard, Key.RightAlt, Key.K);
                SendKeys(keyboard);
                Assert.AreEqual(2, presses);
            }
            finally
            {
                input.TearDown();
            }
        }

        [UnityTest]
        public IEnumerator HandleTacticalShortcut_ShiftAndTabInOneEvent_InspectsOnlyPreviousShip()
        {
            InputTestFixture input = new();
            input.Setup();
            try
            {
                InputSystem.settings.shortcutKeysConsumeInput = true;
                Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
                TacticalCombatSession encounter = CreateEncounter(_pack.GameData);
                yield return PrepareController(encounter);
                var next = SelectInspectionButton(encounter);
                var previous = view.GetComponentsInChildren<TacticalCombatHudButton>()
                    .Single(button => button.name == nameof(TacticalCombatControl.PreviousObject));
                int forward = 0;
                int back = 0;
                next.onClick.AddListener(() => forward++);
                previous.onClick.AddListener(() => back++);

                input.currentTime += 1;
                SendKeys(keyboard, Key.LeftShift, Key.Tab);
                SendKeys(keyboard);
                Assert.AreEqual((1, 0), (back, forward));
                input.currentTime += 0.01;
                SendKeys(keyboard, Key.Tab);
                input.currentTime += 0.01;
                SendKeys(keyboard, Key.Tab, Key.LeftShift);
                SendKeys(keyboard);
                Assert.AreEqual((1, 1), (back, forward));
            }
            finally
            {
                input.TearDown();
            }
        }

        [UnityTest]
        public IEnumerator HandleKeyboardEvent_TabHeldAcrossApplicationMenu_WaitsForRelease()
        {
            InputTestFixture input = new();
            input.Setup();
            try
            {
                Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
                TacticalCombatSession encounter = CreateEncounter(_pack.GameData);
                yield return PrepareController(encounter);
                TacticalCombatHudButton button = SelectInspectionButton(encounter);
                int presses = 0;
                button.onClick.AddListener(() => presses++);
                controller.SetApplicationMenuOpen(true);
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Tab));
                InputSystem.Update();
                controller.SetApplicationMenuOpen(false);

                SendKeys(keyboard, Key.Tab);
                Assert.AreEqual(0, presses);

                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                InputSystem.Update();
                SendKeys(keyboard);
                SendKeys(keyboard, Key.Tab);
                Assert.AreEqual(1, presses);
            }
            finally
            {
                input.TearDown();
            }
        }

        [UnityTest]
        public IEnumerator HandleKeyboardEvent_TabReleasedDuringApplicationMenu_AdmitsNextPress()
        {
            InputTestFixture input = new();
            input.Setup();
            try
            {
                Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
                TacticalCombatSession encounter = CreateEncounter(_pack.GameData);
                yield return PrepareController(encounter);
                TacticalCombatHudButton button = SelectInspectionButton(encounter);
                int presses = 0;
                button.onClick.AddListener(() => presses++);
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Tab));
                InputSystem.Update();
                SendKeys(keyboard, Key.Tab);
                Assert.AreEqual(1, presses);
                controller.SetApplicationMenuOpen(true);
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                InputSystem.Update();
                controller.SetApplicationMenuOpen(false);

                SendKeys(keyboard, Key.Tab);
                Assert.AreEqual(2, presses);
            }
            finally
            {
                input.TearDown();
            }
        }

        [UnityTest]
        public IEnumerator HoldCameraButtons_ContinuesAfterMovingThePointer_StopsOnRelease()
        {
            InputTestFixture input = new();
            input.Setup();
            QueuedMouseTestEventSystem events = null;
            try
            {
                Mouse mouse = InputSystem.AddDevice<Mouse>();
                TacticalCombatSession encounter = CreateEncounter(_pack.GameData);
                encounter.IsPaused = true;
                yield return PrepareController(encounter);
                Canvas.ForceUpdateCanvases();
                controller.Advance(0);
                events = CreateQueuedMouseEventSystem(1);

                Camera camera = view.Renderer.Camera;

                TacticalCombatHudButton[] buttons =
                    view.GetComponentsInChildren<TacticalCombatHudButton>(true);
                foreach (
                    (TacticalCombatControl control, Func<float> metric, int direction) in new[]
                    {
                        (
                            TacticalCombatControl.CameraZoomIn,
                            (Func<float>)(() => camera.fieldOfView),
                            -1
                        ),
                        (
                            TacticalCombatControl.CameraRotateRight,
                            (Func<float>)(() => camera.transform.eulerAngles.y),
                            1
                        ),
                    }
                )
                {
                    TacticalCombatHudButton button = buttons.Single(item =>
                        item.name == control.ToString()
                    );
                    RectTransform rect = (RectTransform)button.transform;
                    Vector2 start = RectTransformUtility.WorldToScreenPoint(
                        null,
                        rect.TransformPoint(rect.rect.center)
                    );
                    Vector2 moved = start + Vector2.right * 3;
                    int clicks = 0;
                    button.onClick.AddListener(() => clicks++);
                    SampleMouse(events, mouse, start, 0);
                    SampleMouse(events, mouse, start, 1);
                    float initial = metric();
                    controller.Advance(1f / 60);
                    Assert.Greater((metric() - initial) * direction, 0, control.ToString());

                    button.ClearKeyboardArtwork();
                    SampleMouse(events, mouse, moved, 1);
                    float previous = metric();
                    controller.Advance(1f / 60);
                    Assert.Greater((metric() - previous) * direction, 0, control.ToString());
                    SampleMouse(events, mouse, start, 1);
                    SampleMouse(events, mouse, start, 0);
                    Assert.AreEqual(0, clicks);

                    float settled = metric();
                    controller.Advance(1f / 60);
                    Assert.AreEqual(settled, metric());
                    controller.Advance(0.5f);
                    Assert.AreEqual(settled, metric());
                    if (control == TacticalCombatControl.CameraZoomIn)
                    {
                        float ratio =
                            Mathf.Tan(settled * Mathf.Deg2Rad / 2)
                            / Mathf.Tan(initial * Mathf.Deg2Rad / 2);
                        Assert.That(ratio, Is.EqualTo(Mathf.Pow(0.965f, 1f / 3)).Within(0.0001f));
                    }
                }
            }
            finally
            {
                DestroyQueuedMouseEventSystem(events);
                input.TearDown();
            }
        }

        [UnityTest]
        public IEnumerator PointerClick_ChangingEmpireObjectGroups_UpdatesSelectionAndInspection()
        {
            TacticalCombatSession encounter = CreateEncounter(
                _pack.GameData,
                playerSide: CombatSide.Defender
            );
            encounter.IsPaused = true;
            yield return PrepareController(encounter);
            for (int frame = 0; frame < 9; frame++)
                controller.Advance(0.5f);
            Assert.IsFalse(encounter.IsArriving);
            TacticalCombatGroup[] groups = encounter
                .Units.Where(unit => unit.Side == encounter.PlayerSide && !unit.IsFighter)
                .Select(encounter.GetGroup)
                .Where(group => group != null)
                .Take(2)
                .ToArray();
            Assert.AreEqual(2, groups.Length);
            for (int slot = 0; slot < groups.Length; slot++)
                encounter.SetObjectGroup(encounter.PlayerSide, slot, groups[slot]);
            controller.Advance(0);
            GameObject events = new("Group selection events", typeof(EventSystem));
            try
            {
                Canvas.ForceUpdateCanvases();
                foreach (bool paused in new[] { true, false })
                {
                    encounter.IsPaused = paused;
                    foreach (int slot in new[] { 0, 1, 0, 1 })
                    {
                        TacticalCombatControl control = TacticalCombatControl.ObjectGroup1 + slot;
                        TacticalCombatHudButton button =
                            view.GetComponentsInChildren<TacticalCombatHudButton>(true)
                                .Single(item => item.name == control.ToString());

                        ClickHudButton(button, events.GetComponent<EventSystem>());
                        controller.Advance(0);

                        Assert.AreEqual(
                            TacticalCombatSelectionKind.ObjectGroup,
                            encounter.Selection.Kind
                        );
                        Assert.AreEqual(slot, encounter.Selection.Category);
                        Assert.AreSame(groups[slot], encounter.Selection.Group);
                        string name = groups[slot].RequestedMembers[0].DisplayName;
                        Assert.IsTrue(
                            view.GetComponentsInChildren<TextMeshProUGUI>(true)
                                .Any(label =>
                                    label.gameObject.activeInHierarchy && label.text == name
                                )
                        );
                    }
                }
            }
            finally
            {
                Object.Destroy(events);
            }
        }

        [UnityTest]
        public IEnumerator PointerClick_EmptyEmpireObjectSlot_PreservesOccupiedGroup() =>
            VerifyEmptyEmpireSlot(false);

        [UnityTest]
        public IEnumerator HandleKeyboardEvent_EmptyEmpireObjectSlot_PreservesOccupiedGroup() =>
            VerifyEmptyEmpireSlot(true);

        [UnityTest]
        public IEnumerator PointerClick_EmptyEmpireSlot_AssignsSelectedCapital()
        {
            TacticalCombatSession encounter = CreateEncounter(
                _pack.GameData,
                playerSide: CombatSide.Defender
            );
            yield return PrepareEmpireGroupSelection(encounter);
            CombatUnit unit = encounter.GetUnit("CSEM006");
            encounter.SetObjectGroup(encounter.PlayerSide, 7, null);
            encounter.Selection.QueueObject(unit);
            controller.Advance(0);
            Assert.AreEqual(TacticalCombatSelectionKind.SingleObject, encounter.Selection.Kind);
            GameObject events = new("Single assignment events", typeof(EventSystem));
            try
            {
                Canvas.ForceUpdateCanvases();
                TacticalCombatHudButton button =
                    view.GetComponentsInChildren<TacticalCombatHudButton>(true)
                        .Single(item => item.name == nameof(TacticalCombatControl.ObjectGroup8));

                ClickHudButton(button, events.GetComponent<EventSystem>());
                controller.Advance(0);

                Assert.AreEqual(TacticalCombatSelectionKind.ObjectGroup, encounter.Selection.Kind);
                Assert.AreEqual(7, encounter.Selection.Category);
                CollectionAssert.AreEqual(
                    new[] { unit },
                    encounter.Selection.Group.RequestedMembers
                );
            }
            finally
            {
                Object.Destroy(events);
            }
        }

        [UnityTest]
        public IEnumerator PointerClick_MultipleEmpireSelection_AdmitsAssignmentBeforeAuthorityReturns()
        {
            TacticalCombatSession encounter = CreateEncounter(
                _pack.GameData,
                playerSide: CombatSide.Defender
            );
            yield return PrepareEmpireGroupSelection(encounter);
            CombatUnit first = encounter.GetUnit("CSEM006");
            CombatUnit second = encounter.GetUnit("CSAL009");
            encounter.SetObjectGroup(encounter.PlayerSide, 7, null);
            encounter.Selection.QueueObject(first);
            encounter.Selection.QueueObject(second, true);
            controller.Advance(0);
            Assert.AreEqual(TacticalCombatSelectionKind.MultipleObjects, encounter.Selection.Kind);
            encounter.SetAutomated(encounter.PlayerSide, true);
            controller.Advance(0);
            GameObject events = new("Multiple assignment events", typeof(EventSystem));
            try
            {
                Canvas.ForceUpdateCanvases();
                TacticalCombatHudButton button =
                    view.GetComponentsInChildren<TacticalCombatHudButton>(true)
                        .Single(item => item.name == nameof(TacticalCombatControl.ObjectGroup8));

                ClickHudButton(button, events.GetComponent<EventSystem>());
                encounter.SetAutomated(encounter.PlayerSide, false);
                controller.Advance(0);

                Assert.AreEqual(TacticalCombatSelectionKind.ObjectGroup, encounter.Selection.Kind);
                Assert.AreEqual(7, encounter.Selection.Category);
                CollectionAssert.AreEqual(
                    new[] { first, second },
                    encounter.Selection.Group.RequestedMembers
                );
            }
            finally
            {
                Object.Destroy(events);
            }
        }

        [UnityTest]
        public IEnumerator PrepareAsync_TractorMembership_ShowsLockWithZeroRestraint()
        {
            TacticalCombatSession encounter = CreateEncounter(_pack.GameData, gravityWell: false);
            yield return PrepareRenderer(encounter);
            CombatUnit unit = encounter.GetUnit("ALCS008");
            Assert.AreEqual(0, unit.TractorRestraint);

            encounter.SetTractorSources(unit, true);

            MeshRenderer loop = view
                .Renderer.GetComponentsInChildren<MeshRenderer>(true)
                .Single(renderer => renderer.name == "Lock");
            Assert.IsTrue(loop.enabled);
            TacticalCombatEffectDefinition definition = _presentation.Effects.Single(effect =>
                effect.EffectID == nameof(TacticalCombatEffectKind.TractorRestraint)
            );
            Assert.AreSame(
                assets.GetTexture(definition.FramePaths[0]),
                loop.sharedMaterial.mainTexture
            );
            encounter.SetTractorSources(unit, false);
            Assert.IsFalse(loop.enabled);
        }

        [UnityTest]
        public IEnumerator PrepareAsync_GravityGenerator_IgnoresTractorAndShowsMovementLoop()
        {
            TacticalCombatSession encounter = CreateEncounter(_pack.GameData, gravityWell: true);
            yield return PrepareRenderer(encounter);
            CombatUnit unit = encounter.GetUnit("ALCS008");
            int gravityRequests = 0;
            encounter.GravityWellPresentationRequested += source =>
            {
                if (ReferenceEquals(source, unit))
                    gravityRequests++;
            };

            encounter.SetTractorSources(unit, true);
            Assert.IsFalse(
                view.Renderer.GetComponentsInChildren<Transform>(true)
                    .Any(item => item.name == "Lock")
            );
            for (int frame = 0; frame < 120; frame++)
                encounter.Advance(50);

            Assert.Greater(gravityRequests, 0);
            MeshRenderer[] loops = view
                .Renderer.GetComponentsInChildren<MeshRenderer>(true)
                .Where(renderer => renderer.name == "Lock")
                .ToArray();
            Assert.IsNotEmpty(loops);
            TacticalCombatEffectDefinition definition = _presentation.Effects.Single(effect =>
                effect.EffectID == nameof(TacticalCombatEffectKind.GravityLock)
            );
            Assert.IsTrue(
                loops.All(renderer =>
                    renderer.enabled
                    && ReferenceEquals(
                        assets.GetTexture(definition.FramePaths[0]),
                        renderer.sharedMaterial.mainTexture
                    )
                )
            );
        }

        [UnityTest]
        public IEnumerator PrepareAsync_PyrotechnicsDisabled_DoesNotCreateLockBillboards()
        {
            TacticalCombatSession encounter = CreateEncounter(_pack.GameData, gravityWell: true);
            yield return PrepareRenderer(encounter, new UserVideoSettings { ShowPyro = false });
            CombatUnit unit = encounter.GetUnit("ALCS008");
            int gravityRequests = 0;
            encounter.GravityWellPresentationRequested += source =>
            {
                if (ReferenceEquals(source, unit))
                    gravityRequests++;
            };
            encounter.SetTractorSources(unit, true);

            for (int frame = 0; frame < 120; frame++)
                encounter.Advance(50);

            Assert.Greater(gravityRequests, 0);
            Assert.IsFalse(
                view.Renderer.GetComponentsInChildren<Transform>(true)
                    .Any(item => item.name == "Lock")
            );
        }

        [UnityTest]
        public IEnumerator ConfirmPanel_UnchangedGroupEditors_PreservesMissionAndTarget()
        {
            TacticalCombatSession encounter = CreateEncounter(_pack.GameData);
            yield return PrepareEmpireGroupSelection(encounter);
            TacticalCombatGroup group = encounter.Groups.First(item =>
                item.Side == encounter.PlayerSide && !item.IsFighterGroup
            );
            CombatUnit target = encounter.Units.First(item =>
                item.Side != encounter.PlayerSide && !item.IsFighter && !item.IsBattleStation
            );
            encounter.SetObjectGroup(encounter.PlayerSide, 0, group);
            encounter.SetOrder(group, TacticalCombatOrder.AttackFighters);
            encounter.SetTarget(group, target);
            encounter.Selection.QueueObjectCategory(0);
            controller.Advance(0);
            Assert.AreSame(group, encounter.Selection.Group);

            foreach (
                TacticalCombatControl editor in new[]
                {
                    TacticalCombatControl.OpenOrders,
                    TacticalCombatControl.OpenTactics,
                }
            )
            {
                PressControl(editor);
                PressControl(TacticalCombatControl.ConfirmPanel);
                controller.Advance(0);

                Assert.AreEqual(TacticalCombatOrder.AttackFighters, group.Order);
                Assert.AreSame(target, group.RequestedTargets.Single());
                Assert.AreSame(group, encounter.Selection.Group);
            }
        }

        [UnityTest]
        public IEnumerator ConfirmPanel_AttackModeOnly_PreservesMissionAndTarget()
        {
            TacticalCombatSession encounter = CreateEncounter(_pack.GameData);
            yield return PrepareEmpireGroupSelection(encounter);
            TacticalCombatGroup group = encounter.Groups.First(item =>
                item.Side == encounter.PlayerSide && !item.IsFighterGroup
            );
            CombatUnit target = encounter.Units.First(item =>
                item.Side != encounter.PlayerSide && !item.IsFighter && !item.IsBattleStation
            );
            encounter.SetObjectGroup(encounter.PlayerSide, 0, group);
            encounter.SetOrder(group, TacticalCombatOrder.AttackFighters);
            encounter.SetTarget(group, target);
            encounter.Selection.QueueObjectCategory(0);
            controller.Advance(0);
            bool closeAttack = group.CloseAttack;

            PressControl(TacticalCombatControl.OpenTactics);
            PressControl(TacticalCombatControl.CloseAttack);
            PressControl(TacticalCombatControl.ConfirmPanel);
            controller.Advance(0);

            Assert.AreEqual(!closeAttack, group.CloseAttack);
            Assert.AreEqual(TacticalCombatOrder.AttackFighters, group.Order);
            Assert.AreSame(target, group.RequestedTargets.Single());
        }

        [UnityTest]
        public IEnumerator HandleControl_ImmediateResultWhilePaused_QueuesOneCompletion()
        {
            TacticalCombatSession encounter = CreateEncounter(_pack.GameData);
            yield return PrepareEmpireGroupSelection(encounter);
            int completed = 0;
            encounter.Completed += () => completed++;

            PressControl(TacticalCombatControl.OpenMenu);
            PressControl(TacticalCombatControl.ResolveImmediately);
            Assert.IsFalse(encounter.IsComplete);
            controller.Advance(0);

            Assert.IsTrue(encounter.IsComplete);
            Assert.IsTrue(encounter.ImmediateResultRequested);
            Assert.AreEqual(1, completed);
        }

        /// <summary>
        /// Verifies the displayed artwork, visible texture region, and placement in the panel.
        /// </summary>
        /// <param name="preview">The active portrait.</param>
        /// <param name="path">The expected artwork address.</param>
        /// <param name="slot">The available space in the panel.</param>
        private void AssertPortrait(RawImage preview, string path, RectInt slot)
        {
            Texture2D texture = assets.GetSmoothTexture(path);
            Assert.IsNotNull(texture, path);
            Assert.AreSame(texture, preview.texture);
            Assert.IsTrue(preview.isActiveAndEnabled);
            RectInt crop = assets.GetTextureContentBounds(texture);
            Assert.AreEqual(
                new Rect(
                    crop.x / (float)texture.width,
                    crop.y / (float)texture.height,
                    crop.width / (float)texture.width,
                    crop.height / (float)texture.height
                ),
                preview.uvRect
            );
            RectInt bounds = UILayout.GetSourceRect(preview.rectTransform);
            Assert.GreaterOrEqual(bounds.xMin, slot.xMin);
            Assert.GreaterOrEqual(bounds.yMin, slot.yMin);
            Assert.LessOrEqual(bounds.xMax, slot.xMax);
            Assert.LessOrEqual(bounds.yMax, slot.yMax);
            Assert.IsTrue(bounds.width == slot.width || bounds.height == slot.height);
            Assert.That(bounds.center.x, Is.EqualTo(slot.center.x).Within(0.5f));
            Assert.That(bounds.center.y, Is.EqualTo(slot.center.y).Within(0.5f));
            float scale = Mathf.Min(
                slot.width / (float)crop.width,
                slot.height / (float)crop.height
            );
            Assert.That(bounds.width, Is.EqualTo(crop.width * scale).Within(0.5f));
            Assert.That(bounds.height, Is.EqualTo(crop.height * scale).Within(0.5f));
        }

        /// <summary>
        /// Activates one currently presented HUD control through its click event.
        /// </summary>
        /// <param name="control">The visible semantic control to press.</param>
        private void PressControl(TacticalCombatControl control)
        {
            TacticalCombatHudButton button = view.GetComponentsInChildren<TacticalCombatHudButton>(
                    true
                )
                .Single(item =>
                    item.name == control.ToString() && item.gameObject.activeInHierarchy
                );
            Assert.IsTrue(button.interactable);
            button.onClick.Invoke();
        }

        /// <summary>
        /// Opens the passenger row for a transport carrying five regiments.
        /// </summary>
        /// <param name="encounter">The battle containing the transport.</param>
        /// <returns>The frames required to prepare and lay out the inspection panel.</returns>
        private IEnumerator InspectTransport(TacticalCombatSession encounter)
        {
            var (game, planet, _, _, _) = MissionSceneBuilder.Build();
            var fleet = EntityFactory.CreateFleet("fleet", planet.OwnerInstanceID);
            game.AttachNode(fleet, planet);
            encounter.IsPaused = true;
            var transport = new CapitalShip
            {
                InstanceID = "ALCS008",
                OwnerInstanceID = fleet.OwnerInstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
                RegimentCapacity = 5,
            };
            game.AttachNode(transport, fleet);
            foreach (Regiment definition in _pack.GameData.Regiments.Take(5))
            {
                var troop = (Regiment)definition.CreateCopy();
                troop.InstanceID = definition.TypeID;
                troop.OwnerInstanceID = fleet.OwnerInstanceID;
                troop.ManufacturingStatus = ManufacturingStatus.Complete;
                game.AttachNode(troop, transport);
            }
            yield return PrepareController(encounter, game: game);
            SelectInspectionButton(encounter);
            yield return null;
            Canvas.ForceUpdateCanvases();
        }

        /// <summary>
        /// Locates a point along the horizontal centerline of a HUD control.
        /// </summary>
        /// <param name="rect">The control to target.</param>
        /// <param name="fraction">The horizontal fraction from the left edge.</param>
        /// <returns>The pointer position in screen pixels.</returns>
        private static Vector2 ScreenPoint(RectTransform rect, float fraction = 0.5f)
        {
            Vector2 point = new(
                Mathf.Lerp(rect.rect.xMin, rect.rect.xMax, fraction),
                rect.rect.center.y
            );
            return RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(point));
        }

        /// <summary>
        /// Selects a controllable capital and returns its active forward inspection control.
        /// </summary>
        /// <param name="encounter">The prepared encounter to inspect.</param>
        /// <returns>The active forward inspection control.</returns>
        private TacticalCombatHudButton SelectInspectionButton(TacticalCombatSession encounter)
        {
            for (int frame = 0; frame < 9; frame++)
                controller.Advance(0.5f);
            CombatUnit unit = encounter.Units.First(item =>
                item.Side == encounter.PlayerSide && !item.IsFighter
            );
            encounter.Selection.QueueObject(unit, false);
            controller.Advance(0);
            return view.GetComponentsInChildren<TacticalCombatHudButton>(true)
                .Single(item =>
                    item.name == nameof(TacticalCombatControl.NextObject)
                    && item.gameObject.activeInHierarchy
                );
        }

        /// <summary>
        /// Prepares the Empire controls while keeping deterministic input checks paused.
        /// </summary>
        /// <param name="encounter">The encounter whose controls are being tested.</param>
        /// <returns>The presentation preparation sequence.</returns>
        private IEnumerator PrepareEmpireGroupSelection(TacticalCombatSession encounter)
        {
            encounter.IsPaused = true;
            yield return PrepareController(encounter);
            for (int frame = 0; frame < 9; frame++)
                controller.Advance(0.5f);
            Assert.IsFalse(encounter.IsArriving);
        }

        /// <summary>
        /// Checks empty-slot rejection through the presented Empire controls.
        /// </summary>
        /// <param name="keyboard">Whether to activate the slot with a native key instead of a mouse click.</param>
        /// <returns>The preparation, input, and verification sequence.</returns>
        private IEnumerator VerifyEmptyEmpireSlot(bool keyboard)
        {
            TacticalCombatSession encounter = CreateEncounter(
                _pack.GameData,
                playerSide: CombatSide.Defender
            );
            encounter.IsPaused = true;
            yield return PrepareController(encounter, nativeInput: true);
            for (int frame = 0; frame < 9; frame++)
                controller.Advance(0.5f);
            TacticalCombatGroup group = encounter.GetGroup(encounter.GetUnit("CSEM006"));
            encounter.SetObjectGroup(encounter.PlayerSide, 0, group);
            encounter.SetObjectGroup(encounter.PlayerSide, 1, null);
            controller.Advance(0);
            Assert.IsNull(encounter.GetObjectGroup(encounter.PlayerSide, 1));
            GameObject events = new("Empty group selection events", typeof(EventSystem));
            try
            {
                Canvas.ForceUpdateCanvases();
                TacticalCombatHudButton occupied =
                    view.GetComponentsInChildren<TacticalCombatHudButton>(true)
                        .Single(item => item.name == nameof(TacticalCombatControl.ObjectGroup1));
                TacticalCombatHudButton empty =
                    view.GetComponentsInChildren<TacticalCombatHudButton>(true)
                        .Single(item => item.name == nameof(TacticalCombatControl.ObjectGroup2));
                ClickHudButton(occupied, events.GetComponent<EventSystem>());
                controller.Advance(0);
                Assert.AreSame(group, encounter.Selection.Group);

                if (keyboard)
                    Assert.IsTrue(
                        view.HandleKeyboardEvent(
                            new Event { type = EventType.KeyDown, keyCode = KeyCode.Alpha2 }
                        )
                    );
                else
                    ClickHudButton(empty, events.GetComponent<EventSystem>());
                controller.Advance(0);

                Assert.AreEqual(TacticalCombatSelectionKind.ObjectGroup, encounter.Selection.Kind);
                Assert.AreEqual(0, encounter.Selection.Category);
                Assert.AreSame(group, encounter.Selection.Group);
                Assert.IsNull(encounter.GetObjectGroup(encounter.PlayerSide, 1));
            }
            finally
            {
                Object.Destroy(events);
            }
        }

        /// <summary>
        /// Sets up the queued mouse module for deterministic viewport input.
        /// </summary>
        /// <param name="dragThreshold">Drag threshold in screen pixels.</param>
        /// <returns>The event system for the test scene.</returns>
        private static QueuedMouseTestEventSystem CreateQueuedMouseEventSystem(int dragThreshold)
        {
            GameObject root = new(
                "Battle mouse events",
                typeof(QueuedMouseTestEventSystem),
                typeof(QueuedMouseTestInput),
                typeof(QueuedMouseInputModule)
            );
            QueuedMouseTestEventSystem events = root.GetComponent<QueuedMouseTestEventSystem>();
            root.GetComponent<QueuedMouseInputModule>().inputOverride =
                root.GetComponent<QueuedMouseTestInput>();
            EventSystem.current = events;
            events.pixelDragThreshold = dragThreshold;
            events.SetFocus(true);
            events.ProcessFrame();
            events.ProcessFrame();
            return events;
        }

        /// <summary>
        /// Submits a mouse state and advances input processing.
        /// </summary>
        /// <param name="events">Test event system.</param>
        /// <param name="mouse">Mouse receiving the state.</param>
        /// <param name="position">Screen position of the sample.</param>
        /// <param name="buttons">Buttons pressed for this sample.</param>
        private static void SampleMouse(
            QueuedMouseTestEventSystem events,
            Mouse mouse,
            Vector2 position,
            ushort buttons
        )
        {
            QueuedMouseTestInput legacyInput = events.GetComponent<QueuedMouseTestInput>();
            bool primaryHeld = (buttons & 1) != 0;
            bool primaryWasHeld = mouse.leftButton.isPressed;
            legacyInput.Position = position;
            legacyInput.Down = !primaryWasHeld && primaryHeld;
            legacyInput.Up = primaryWasHeld && !primaryHeld;
            InputSystem.QueueStateEvent(
                mouse,
                new MouseState { position = position, buttons = buttons }
            );
            InputSystem.Update();
            events.ProcessFrame();
        }

        /// <summary>
        /// Disposes the event system created by the input fixture.
        /// </summary>
        /// <param name="events">Event system to destroy.</param>
        private static void DestroyQueuedMouseEventSystem(QueuedMouseTestEventSystem events)
        {
            if (events == null)
                return;
            events.gameObject.SetActive(false);
            Object.Destroy(events.gameObject);
        }

        /// <summary>
        /// Finds the UI object hit at the given position in the test viewport.
        /// </summary>
        /// <param name="events">Test event system.</param>
        /// <param name="normalisedPoint">Normalized viewport point.</param>
        /// <returns>The object selected by the UI raycast.</returns>
        private PointerEventData RaycastViewport(EventSystem events, Vector2 normalisedPoint)
        {
            PointerEventData pointer = new(events)
            {
                position = ViewportScreenPoint(normalisedPoint),
            };
            List<RaycastResult> hits = new();
            events.RaycastAll(pointer, hits);
            Assert.IsNotEmpty(hits);
            Assert.AreSame(view.Viewport.gameObject, hits[0].gameObject);
            pointer.pointerCurrentRaycast = pointer.pointerPressRaycast = hits[0];
            return pointer;
        }

        /// <summary>
        /// Converts a normalized fixture position into a screen point.
        /// </summary>
        /// <param name="normalizedPoint">Normalized position within the test viewport.</param>
        /// <returns>The corresponding screen point.</returns>
        private Vector2 ViewportScreenPoint(Vector2 normalizedPoint)
        {
            RectTransform rect = view.Viewport;
            Vector2 point = rect.rect.min + Vector2.Scale(rect.rect.size, normalizedPoint);
            return RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(point));
        }

        /// <summary>
        /// Finds the point on the battle plane beneath the test pointer.
        /// </summary>
        /// <param name="camera">Camera viewing the battle.</param>
        /// <param name="battleDepth">Depth of the reference plane.</param>
        /// <returns>The test point at the selected depth.</returns>
        private static Vector3 GetBattlePlanePoint(Camera camera, float battleDepth) =>
            camera.transform.TransformPoint(new Vector3(-0.12f, 0.11f, 1) * (battleDepth * 1.7f));

        /// <summary>
        /// Checks where a world point projects in the test viewport.
        /// </summary>
        /// <param name="camera">Camera viewing the battle.</param>
        /// <param name="worldPoint">World point to check.</param>
        /// <param name="expected">Expected normalized viewport position.</param>
        private static void AssertViewportPosition(
            Camera camera,
            Vector3 worldPoint,
            Vector2 expected
        )
        {
            Vector3 actual = camera.WorldToViewportPoint(worldPoint);
            Assert.That(actual.x, Is.EqualTo(expected.x).Within(0.001f));
            Assert.That(actual.y, Is.EqualTo(expected.y).Within(0.001f));
        }

        /// <summary>
        /// Sends a completed mouse click through the visible control's raycast and pointer handlers.
        /// </summary>
        /// <param name="button">The visible HUD button.</param>
        /// <param name="events">The event system resolving the visible pointer target.</param>
        /// <param name="height">The point's vertical fraction from the button's bottom edge.</param>
        private static void ClickHudButton(
            TacticalCombatHudButton button,
            EventSystem events,
            float height = 0.5f
        )
        {
            RectTransform rect = (RectTransform)button.transform;
            Vector2 point = new(
                rect.rect.center.x,
                Mathf.Lerp(rect.rect.yMin, rect.rect.yMax, height)
            );
            PointerEventData pointer = new(events)
            {
                button = PointerEventData.InputButton.Left,
                position = RectTransformUtility.WorldToScreenPoint(
                    null,
                    rect.TransformPoint(point)
                ),
            };
            List<RaycastResult> hits = new();
            events.RaycastAll(pointer, hits);
            Assert.IsNotEmpty(
                hits,
                $"HUD click on {button.name} at {pointer.position} in {Screen.width}x{Screen.height}."
            );
            pointer.pointerPressRaycast = hits[0];
            GameObject pressed = ExecuteEvents.ExecuteHierarchy(
                hits[0].gameObject,
                pointer,
                ExecuteEvents.pointerDownHandler
            );
            Assert.AreSame(button.gameObject, pressed);
            pointer.pointerPress = pressed;
            ExecuteEvents.Execute(pressed, pointer, ExecuteEvents.pointerUpHandler);
            ExecuteEvents.Execute(pressed, pointer, ExecuteEvents.pointerClickHandler);
        }

        /// <summary>
        /// Checks the camera against a presented unit's independently observable middle-model boundary.
        /// </summary>
        /// <param name="unit">The expected camera primary.</param>
        private void AssertCategoryOffset(CombatUnit unit)
        {
            Transform root = view
                .Renderer.GetComponentsInChildren<Transform>(true)
                .Single(item => item.name == unit.InstanceID);
            Vector3 bounds = root.Find("Selection box")
                .GetComponent<MeshFilter>()
                .sharedMesh.bounds.size;
            float span = Mathf.Max(bounds.x, bounds.y);
            Assert.That(
                Vector3.Distance(
                    root.TransformPoint(new Vector3(-span, span, span + span)),
                    view.Renderer.Camera.transform.position
                ),
                Is.LessThan(0.003f)
            );
        }

        /// <summary>
        /// Sends one keyboard state through the input actions.
        /// </summary>
        /// <param name="keyboard">The test input device.</param>
        /// <param name="keys">The held keys.</param>
        private static void SendKeys(Keyboard keyboard, params Key[] keys)
        {
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(keys));
            InputSystem.Update();
        }

        /// <summary>
        /// Prepares the battle presentation controller.
        /// </summary>
        /// <param name="encounter">The encounter to present.</param>
        /// <param name="driver">The shared playback owner when present.</param>
        /// <param name="complete">The callback for battle completion.</param>
        /// <param name="inputSettings">The settings used by the camera.</param>
        /// <param name="planetImagePath">The encounter's optional planet image.</param>
        /// <param name="resolver">An optional resolver with test artwork overrides.</param>
        /// <param name="nativeInput">Whether to exercise the fallback for hosts without an action map.</param>
        /// <param name="game">The campaign supplying personnel portraits.</param>
        /// <returns>The asynchronous preparation sequence.</returns>
        private IEnumerator PrepareController(
            TacticalCombatSession encounter,
            ITacticalCombatPresentationDriver driver = null,
            Action<TacticalCombatSession> complete = null,
            UserInputSettings inputSettings = null,
            string planetImagePath = _planetImagePath,
            ContentFileResolver resolver = null,
            bool nativeInput = false,
            GameRoot game = null
        )
        {
            assets = new ContentAssets(resolver ?? _pack.FileResolver);
            models = new ContentModelCache(assets);
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/Prefabs/UI/StrategyView/TacticalCombat.prefab"
            );
            view = Object.Instantiate(prefab).GetComponent<TacticalCombatView>();
            controller = new TacticalCombatController(
                encounter,
                view,
                complete ?? (_ => { }),
                CancellationToken.None,
                driver: driver,
                inputManager: nativeInput ? null : view.gameObject.AddComponent<InputManager>(),
                inputSettings: inputSettings,
                uiContext: game == null
                    ? null
                    : new UIContext(
                        game,
                        _themes,
                        new EncyclopediaCatalog(Array.Empty<EncyclopediaEntry>()),
                        assets.GetTexture,
                        assets.GetTextureContentBounds,
                        assets.GetSmoothTexture
                    )
            );
            Task preparation = controller.PrepareAsync(
                models,
                assets,
                _themes.GetTheme,
                planetImagePath
            );
            while (!preparation.IsCompleted)
                yield return null;
            preparation.GetAwaiter().GetResult();
        }

        /// <summary>
        /// Records presentation ownership without advancing the encounter's simulation.
        /// </summary>
        private sealed class PresentationDriver : ITacticalCombatPresentationDriver
        {
            public TacticalCombatSession Session { get; }
            public TacticalCombatReplicaPlayback ReplicaPlayback { get; }
            ITacticalCombatPresentationTimeline ITacticalCombatPresentationDriver.ReplicaPlayback =>
                ReplicaPlayback;
            public bool IsAuthoritative => false;
            public bool CompletionReady { get; set; }
            public SpaceCombatResult CommittedResult => null;
            public int PreparationCount { get; private set; }
            public int DisposeCount { get; private set; }
            public ITacticalCombatEntry Entry { get; private set; }
            public List<float> Intervals { get; } = new();

            /// <summary>
            /// Binds the encounter whose presentation calls are recorded.
            /// </summary>
            /// <param name="session">The controller's encounter.</param>
            public PresentationDriver(TacticalCombatSession session)
            {
                Session = session;
                if (session.IsReplica)
                    ReplicaPlayback = new TacticalCombatReplicaPlayback(session);
            }

            /// <summary>
            /// Records the loaded arrival presentation supplied by the controller.
            /// </summary>
            /// <param name="entry">The local sequence controlling the arrival gate.</param>
            public void Prepare(ITacticalCombatEntry entry)
            {
                Entry = entry;
                PreparationCount++;
            }

            /// <summary>
            /// Records an unscaled presentation interval without ticking combat.
            /// </summary>
            /// <param name="elapsedSeconds">The interval delegated by the controller.</param>
            public void Advance(float elapsedSeconds) => Intervals.Add(elapsedSeconds);

            /// <summary>
            /// Accepts a movie acknowledgement without releasing simulation state.
            /// </summary>
            /// <param name="request">The movie ownership token supplied by the view.</param>
            public void AcknowledgeMovie(TacticalCombatMovieRequest request) { }

            /// <summary>
            /// Counts releases of the controller-owned driver.
            /// </summary>
            public void Dispose()
            {
                DisposeCount++;
                ReplicaPlayback?.Dispose();
            }
        }

        /// <summary>
        /// Applies a captured projection through the same separated state and reliable-effect boundaries as live playback.
        /// </summary>
        /// <param name="session">The passive encounter receiving the projection.</param>
        /// <param name="frame">The captured state and its separately delivered effects.</param>
        private void ApplyCapturedProjection(
            TacticalCombatSession session,
            TacticalCombatSnapshot frame
        )
        {
            GetReplicaPlayback(session);
            TacticalCombatEvent[] effects = frame.Effects;
            frame.Effects = Array.Empty<TacticalCombatEvent>();
            session.ApplySnapshot(frame);
            session.ApplySynchronizedEvents(effects);
        }

        /// <summary>
        /// Prepares a renderer directly so its presentation contract can be exercised independently of session ticking.
        /// </summary>
        /// <param name="encounter">The encounter to present.</param>
        /// <param name="videoSettings">The explicitly configured presentation options, or null for their authored defaults.</param>
        /// <returns>The asynchronous preparation sequence.</returns>
        private IEnumerator PrepareRenderer(
            TacticalCombatSession encounter,
            UserVideoSettings videoSettings = null
        )
        {
            assets = new ContentAssets(_pack.FileResolver);
            models = new ContentModelCache(assets);
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/Prefabs/UI/StrategyView/TacticalCombat.prefab"
            );
            view = Object.Instantiate(prefab).GetComponent<TacticalCombatView>();
            Task preparation = view.Renderer.PrepareAsync(
                encounter,
                models,
                assets,
                CancellationToken.None,
                videoSettings,
                GetReplicaPlayback(encounter),
                _presentation,
                _planetImagePath
            );
            while (!preparation.IsCompleted)
                yield return null;
            preparation.GetAwaiter().GetResult();
        }

        /// <summary>
        /// Retains one playback owner for each passive encounter used by the rendering fixture.
        /// </summary>
        /// <param name="session">The encounter whose validated projections are observed.</param>
        /// <returns>The fixture-owned timeline, or null for an authoritative encounter.</returns>
        private TacticalCombatReplicaPlayback GetReplicaPlayback(TacticalCombatSession session)
        {
            if (!session.IsReplica)
                return null;
            if (!playbacks.TryGetValue(session, out TacticalCombatReplicaPlayback playback))
            {
                playback = new TacticalCombatReplicaPlayback(session);
                playbacks.Add(session, playback);
            }
            return playback;
        }

        /// <summary>
        /// Creates two unarmed content-backed capitals at their separated deployment boundaries.
        /// </summary>
        /// <param name="catalog">The selected pack's typed data.</param>
        /// <returns>The encounter with a mobile departing participant and a surviving opponent.</returns>
        private static TacticalCombatSession CreateWithdrawalEncounter(GameDataCatalog catalog)
        {
            List<CombatUnit> units = new();
            foreach (CombatSide side in new[] { CombatSide.Attacker, CombatSide.Defender })
            {
                CapitalShip ship = (CapitalShip)
                    catalog.CapitalShips.Single(item => item.TypeID == "ALCS008").CreateCopy();
                ship.InstanceID = side == CombatSide.Attacker ? "departing" : "opponent";
                ship.CurrentHullStrength = ship.MaxHullStrength;
                ship.ManufacturingStatus = ManufacturingStatus.Complete;
                ship.Hyperdrive = 1;
                ship.HasGravityWell = false;
                ship.Components.Hardpoints.Clear();
                CombatUnit unit = CombatUnit.Create(ship);
                TacticalCombatDeployment.InitializeUnit(unit, side, units.Count + 1);
                unit.Position = CreateSide(side).Forward * -50;
                unit.Heading = CreateSide(side).Forward;
                unit.DesiredHeading = CreateSide(side).Forward;
                units.Add(unit);
            }
            LinearCongruentialRandomProvider random = new(42);
            return new TacticalCombatSession(
                units,
                units.ConvertAll(unit => new TacticalCombatGroup(
                    unit.Index + 100,
                    new[] { unit },
                    CreateSide(unit.Side).Forward
                )),
                CreateSide(CombatSide.Attacker),
                CreateSide(CombatSide.Defender),
                CombatSide.Attacker,
                100,
                random,
                TacticalCombatPlanner.Attach,
                catalog.CombatAudioThemes,
                new TacticalCombatSceneryRandom(random, () => 1)
            );
        }

        /// <summary>
        /// Creates a representative content-backed roster without starting a campaign.
        /// </summary>
        /// <param name="catalog">The selected pack's typed data.</param>
        /// <param name="fighterCategory">The fighter group's authored category, or four for an uncategorized group.</param>
        /// <param name="allCapitalsPlayer">Whether all capitals belong to the player for multiple-category ownership tests.</param>
        /// <param name="playerSide">The side whose faction artwork and controls are presented.</param>
        /// <param name="gravityWell">The generator flag override, or null to keep each roster entry's configured value.</param>
        /// <returns>The isolated encounter.</returns>
        private static TacticalCombatSession CreateEncounter(
            GameDataCatalog catalog,
            int fighterCategory = 4,
            bool allCapitalsPlayer = false,
            CombatSide playerSide = CombatSide.Attacker,
            bool? gravityWell = null
        )
        {
            List<CombatUnit> units = new();
            foreach (string type in new[] { "ALCS008", "CSEM006", "CSEM015", "CSAL009" })
            {
                CapitalShip ship = (CapitalShip)
                    catalog.CapitalShips.Single(item => item.TypeID == type).CreateCopy();
                ship.InstanceID = type;
                ship.CurrentHullStrength = ship.MaxHullStrength;
                ship.ManufacturingStatus = ManufacturingStatus.Complete;
                if (gravityWell.HasValue)
                    ship.HasGravityWell = gravityWell.Value;
                CombatSide side =
                    type == "ALCS008" || allCapitalsPlayer
                        ? CombatSide.Attacker
                        : CombatSide.Defender;
                ship.OwnerInstanceID = side == CombatSide.Attacker ? "FNALL1" : "FNEMP1";
                CombatUnit unit = CombatUnit.Create(ship);
                TacticalCombatDeployment.InitializeUnit(unit, side, units.Count + 1);
                unit.Position = new Vector3N(
                    type == "ALCS008" ? -12 : 12,
                    0,
                    type == "ALCS008" ? -20 : 20
                );
                unit.Heading = side == CombatSide.Attacker ? Vector3N.UnitZ : -Vector3N.UnitZ;
                units.Add(unit);
            }
            Starfighter fighter = (Starfighter)
                catalog.Starfighters.Single(item => item.TypeID == "SFAL01").CreateCopy();
            fighter.InstanceID = "fighter";
            fighter.OwnerInstanceID = "FNALL1";
            fighter.CurrentSquadronSize = fighter.MaxSquadronSize;
            CombatUnit fighterUnit = CombatUnit.Create(fighter);
            TacticalCombatDeployment.InitializeUnit(
                fighterUnit,
                CombatSide.Attacker,
                units.Count + 1
            );
            fighterUnit.Position = new Vector3N(0, 0, -15);
            units.Add(fighterUnit);
            List<TacticalCombatGroup> groups = units
                .Where(unit => !unit.IsBattleStation)
                .Select(unit => new TacticalCombatGroup(
                    unit.Index + 100,
                    new[] { unit },
                    unit.Side == CombatSide.Attacker ? Vector3N.UnitZ : -Vector3N.UnitZ
                ))
                .ToList();
            foreach (TacticalCombatGroup group in groups)
                if (group.IsFighterGroup)
                    group.FighterCategory = fighterCategory;
            LinearCongruentialRandomProvider random = new(42);
            return new TacticalCombatSession(
                units,
                groups,
                CreateSide(CombatSide.Attacker),
                CreateSide(CombatSide.Defender),
                playerSide,
                100,
                random,
                TacticalCombatPlanner.Attach,
                catalog.CombatAudioThemes,
                new TacticalCombatSceneryRandom(random, () => 1)
            );
        }

        /// <summary>
        /// Captures a player-controlled side for presentation-only verification.
        /// </summary>
        /// <param name="side">The encounter side.</param>
        /// <returns>The captured command state.</returns>
        private static TacticalCombatSide CreateSide(CombatSide side) =>
            new(
                side,
                (int)side,
                side == CombatSide.Attacker ? Vector3N.UnitZ : -Vector3N.UnitZ,
                true,
                0,
                0,
                null,
                null,
                0,
                0,
                false
            );
    }
}
