using NUnit.Framework;
using Rebellion.Game.Combat;
using Rebellion.Game.Units;
using Rebellion.Tactical.Rendering;
using Rebellion.UI.SceneUI.TacticalCombat;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using FontStyles = global::TMPro.FontStyles;
using TextMeshProUGUI = global::TMPro.TextMeshProUGUI;
using TextOverflowModes = global::TMPro.TextOverflowModes;

namespace Rebellion.Tests.UI.SceneUI.TacticalCombat
{
    [TestFixture]
    [Category("RequiresMedia")]
    public sealed class TacticalCombatViewTests
    {
        private GameObject _prefab;

        /// <summary>
        /// Opens the authored combat view without constructing a battle or resolving private content.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _prefab = PrefabUtility.LoadPrefabContents(
                "Assets/Prefabs/UI/StrategyView/TacticalCombat.prefab"
            );
        }

        /// <summary>
        /// Releases the isolated prefab contents after each authored-layout assertion.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            if (_prefab != null)
                PrefabUtility.UnloadPrefabContents(_prefab);
        }

        [Test]
        public void AuthoredPrefab_WideOrTallDisplay_PreservesCompleteCenteredReferenceSurface()
        {
            CanvasScaler scaler = _prefab.GetComponentInChildren<CanvasScaler>(true);
            RectTransform frame = _prefab.transform.Find("Canvas/Frame") as RectTransform;

            Assert.AreEqual(CanvasScaler.ScaleMode.ScaleWithScreenSize, scaler.uiScaleMode);
            Assert.AreEqual(CanvasScaler.ScreenMatchMode.Expand, scaler.screenMatchMode);
            Assert.AreEqual(new Vector2(640, 480), scaler.referenceResolution);
            Assert.IsNotNull(frame);
            Assert.AreEqual(new Vector2(0.5f, 0.5f), frame.anchorMin);
            Assert.AreEqual(frame.anchorMin, frame.anchorMax);
            Assert.AreEqual(frame.anchorMin, frame.pivot);
            Assert.AreEqual(Vector2.zero, frame.anchoredPosition);
            Assert.AreEqual(scaler.referenceResolution, frame.sizeDelta);
            Assert.IsNull(frame.GetComponent<AspectRatioFitter>());
        }

        [Test]
        public void SetStatus_AfterLoading_ShowsAndClearsTheMovieWaitOverlay()
        {
            var view = _prefab.GetComponent<TacticalCombatView>();
            var status = _prefab
                .transform.Find("Canvas/Frame/Viewport/Loading")
                .GetComponent<TextMeshProUGUI>();
            view.SetStatus(string.Empty);
            Assert.IsFalse(status.gameObject.activeSelf);

            view.SetStatus("Waiting for the other player");
            Assert.IsTrue(status.gameObject.activeSelf);
            Assert.AreEqual("Waiting for the other player", status.text);
            Assert.IsFalse(status.raycastTarget);

            view.SetStatus(string.Empty);
            Assert.IsFalse(status.gameObject.activeSelf);
        }

        [Test]
        public void AuthoredPrefab_ViewportAndRightPanel_KeepTheirReferencePixelExtents()
        {
            RectTransform frame = _prefab.transform.Find("Canvas/Frame") as RectTransform;
            RectTransform viewport = frame.Find("Viewport") as RectTransform;
            RectTransform panel = frame.Find("Right panel") as RectTransform;

            Assert.AreEqual(new Vector2(439, 437), viewport.sizeDelta);
            Assert.AreEqual(new Vector2(17, -30), viewport.anchoredPosition);
            Assert.AreEqual(new Vector2(149, 236), panel.sizeDelta);
            Assert.AreEqual(new Vector2(482, -28), panel.anchoredPosition);
            Assert.LessOrEqual(panel.anchoredPosition.x + panel.sizeDelta.x, frame.sizeDelta.x);
            Assert.LessOrEqual(
                -viewport.anchoredPosition.y + viewport.sizeDelta.y,
                frame.sizeDelta.y
            );
        }

        [Test]
        public void AuthoredPrefab_InspectionDetails_OwnsFiveSystemRegionsAndClippedStatusRows()
        {
            Transform panel = _prefab.transform.Find("Canvas/Frame/Right panel");
            RectTransform preview = (RectTransform)panel.Find("Object preview");
            Assert.AreEqual(new RectInt(26, 20, 96, 32), UILayout.GetSourceRect(preview));
            RectTransform fighter = (RectTransform)panel.Find("Fighter preview");
            Assert.AreEqual(new RectInt(23, 59, 102, 87), UILayout.GetSourceRect(fighter));
            foreach (string gauge in new[] { "Hull", "Shields" })
            {
                Transform track = panel.Find(gauge);
                Assert.AreEqual(Color.red, track.GetComponent<Image>().color);
                Assert.AreEqual(Color.blue, track.Find("Value").GetComponent<Image>().color);
            }
            string[] rows = { "Name", "Assignment", "Orders", "Tactics", "Fighter counts" };
            foreach (string row in rows)
            {
                TextMeshProUGUI label = panel.Find(row).GetComponent<TextMeshProUGUI>();
                Assert.AreEqual(12, label.fontSize);
                Assert.AreEqual(FontStyles.Normal, label.fontStyle);
                Assert.IsTrue(label.enableAutoSizing);
                Assert.AreEqual(TextOverflowModes.Truncate, label.overflowMode);
            }
            for (int index = 0; index < 5; index++)
            {
                RectTransform icon = panel.Find("System " + index) as RectTransform;
                Assert.AreEqual(new Vector2(10 + index * 27, -103), icon.anchoredPosition);
                Assert.AreEqual(new Vector2(22, 15), icon.sizeDelta);
                Assert.IsNotNull(icon.GetComponent<HoverTooltipRegion>());
            }
        }

        [TestCase("SingleObject")]
        [TestCase("ObjectGroup")]
        public void AuthoredPrefab_InspectionArrows_UseFullSizeArtwork(string context)
        {
            Transform panel = _prefab.transform.Find("Canvas/Frame/" + context);
            RectTransform previous = (RectTransform)panel.Find("PreviousObject");
            RectTransform next = (RectTransform)panel.Find("NextObject");

            Assert.AreEqual(new RectInt(7, 10, 11, 53), UILayout.GetSourceRect(previous));
            Assert.AreEqual(new RectInt(132, 10, 11, 53), UILayout.GetSourceRect(next));
            Assert.IsNull(previous.GetComponentInChildren<TextMeshProUGUI>(true));
            Assert.IsNull(next.GetComponentInChildren<TextMeshProUGUI>(true));
        }

        [TestCase(KeyCode.PageUp)]
        [TestCase(KeyCode.Space)]
        [TestCase(KeyCode.Alpha1)]
        [TestCase(KeyCode.Alpha8)]
        [TestCase(KeyCode.Tab)]
        [TestCase(KeyCode.Escape)]
        public void HandleKeyboardEvent_RepeatedNativePresses_PreservesEveryPressAndTheRelease(
            KeyCode nativeKey
        )
        {
            TacticalCombatView view = _prefab.GetComponent<TacticalCombatView>();
            int presses = 0;
            int releases = 0;
            view.KeyboardRequested += (key, pressed) =>
            {
                Assert.AreEqual(nativeKey, key);
                if (pressed)
                    presses++;
                else
                    releases++;
                return true;
            };
            for (int index = 0; index < 3; index++)
            {
                Event key = new() { type = EventType.KeyDown, keyCode = nativeKey };
                Assert.IsTrue(view.HandleKeyboardEvent(key));
                Assert.AreEqual(EventType.Used, key.type);
            }

            Assert.IsTrue(
                view.HandleKeyboardEvent(new Event { type = EventType.KeyUp, keyCode = nativeKey })
            );

            Assert.AreEqual(3, presses);
            Assert.AreEqual(1, releases);
        }

        [Test]
        public void HandleKeyboardEvent_ControllerDeclinesOwnership_LeavesNativeEventUnconsumed()
        {
            TacticalCombatView view = _prefab.GetComponent<TacticalCombatView>();
            view.KeyboardRequested += (_, _) => false;
            Event key = new() { type = EventType.KeyDown, keyCode = KeyCode.F1 };

            Assert.IsFalse(view.HandleKeyboardEvent(key));

            Assert.AreEqual(EventType.KeyDown, key.type);
        }

        [Test]
        public void HandleKeyboardEvent_OtherBattleKey_LeavesItsExistingInputOwnerUntouched()
        {
            TacticalCombatView view = _prefab.GetComponent<TacticalCombatView>();
            int calls = 0;
            view.KeyboardRequested += (_, _) =>
            {
                calls++;
                return true;
            };
            Event key = new() { type = EventType.KeyDown, keyCode = KeyCode.H };

            Assert.IsFalse(view.HandleKeyboardEvent(key));

            Assert.AreEqual(0, calls);
            Assert.AreEqual(EventType.KeyDown, key.type);
        }

        [TestCase(KeyCode.PageUp)]
        [TestCase(KeyCode.Space)]
        [TestCase(KeyCode.Alpha1)]
        [TestCase(KeyCode.Tab)]
        public void HandleKeyboardEvent_SystemKey_LeavesEventUnconsumed(KeyCode nativeKey)
        {
            TacticalCombatView view = _prefab.GetComponent<TacticalCombatView>();
            int calls = 0;
            view.KeyboardRequested += (_, _) =>
            {
                calls++;
                return true;
            };
            Event key = new()
            {
                type = EventType.KeyDown,
                keyCode = nativeKey,
                modifiers = EventModifiers.Alt,
            };

            Assert.IsFalse(view.HandleKeyboardEvent(key));

            Assert.AreEqual(0, calls);
            Assert.AreEqual(EventType.KeyDown, key.type);
        }

        [TestCase(TacticalCombatHudPanel.SingleObject)]
        [TestCase(TacticalCombatHudPanel.ObjectGroup)]
        public void SetInspection_LoadedShip_ShowsScrollablePortraitsBelowSystems(
            TacticalCombatHudPanel panel
        )
        {
            var view = _prefab.GetComponent<TacticalCombatView>();
            var ship = CombatUnit.Create(new CapitalShip());
            var data = WithPersonnel(
                Texture2D.whiteTexture,
                Texture2D.blackTexture,
                Texture2D.grayTexture,
                Texture2D.whiteTexture,
                Texture2D.blackTexture
            );
            view.SetPanel(panel);
            view.SetInspection(ship, data);

            ScrollRect row = _prefab
                .transform.Find("Canvas/Frame/Right panel/Personnel")
                .GetComponent<ScrollRect>();
            Assert.IsTrue(row.gameObject.activeSelf);
            Assert.AreEqual(
                new RectInt(13, 126, 124, 45),
                UILayout.GetSourceRect((RectTransform)row.transform)
            );
            Assert.IsNotNull(row.viewport.GetComponent<RectMask2D>());
            Assert.AreEqual(new RectInt(2, 0, 122, 32), UILayout.GetSourceRect(row.viewport));
            Assert.AreSame(
                row.gameObject,
                ExecuteEvents.GetEventHandler<IScrollHandler>(row.viewport.gameObject)
            );
            Assert.AreEqual(160, row.content.rect.width);
            var bar = row.horizontalScrollbar;
            Assert.AreEqual(
                new RectInt(0, 33, 124, 12),
                UILayout.GetSourceRect((RectTransform)bar.transform)
            );
            Assert.AreEqual(
                new RectInt(20, 2, 84, 9),
                UILayout.GetSourceRect((RectTransform)bar.handleRect.parent)
            );
            Assert.AreEqual(
                new RectInt(0, 2, 20, 8),
                UILayout.GetSourceRect((RectTransform)bar.transform.Find("Left"))
            );
            Assert.AreEqual(
                new RectInt(104, 2, 20, 8),
                UILayout.GetSourceRect((RectTransform)bar.transform.Find("Right"))
            );
            RawImage[] icons = row.content.GetComponentsInChildren<RawImage>();
            Assert.AreEqual(data.Personnel.Count, icons.Length);
            for (int index = 0; index < icons.Length; index++)
            {
                Assert.AreSame(data.Personnel[index], icons[index].texture);
                Assert.AreEqual(
                    new RectInt(32 * index, 0, 32, 32),
                    UILayout.GetSourceRect(icons[index].rectTransform)
                );
            }

            view.SetPanel(TacticalCombatHudPanel.FighterGroup);
            Assert.IsFalse(row.gameObject.activeSelf);
        }

        [Test]
        public void TacticalCombatView_ViewportScroll_RoutesToCombatView()
        {
            TacticalCombatView view = _prefab.GetComponent<TacticalCombatView>();
            Assert.AreSame(
                _prefab,
                ExecuteEvents.GetEventHandler<IScrollHandler>(view.Viewport.gameObject)
            );
        }

        /// <summary>
        /// Builds a ship inspection with controlled portrait textures.
        /// </summary>
        /// <param name="personnel">The portraits in display order.</param>
        /// <returns>The ship inspection update.</returns>
        private static TacticalCombatInspectionData WithPersonnel(params Texture2D[] personnel) =>
            new("Ship", "", "", "", null, null, 0, 0, 0, 0, 0, personnel);
    }
}
