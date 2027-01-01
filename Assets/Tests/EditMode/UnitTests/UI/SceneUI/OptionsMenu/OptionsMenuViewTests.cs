using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Rebellion.Modding;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Rebellion.Tests.UI.SceneUI.OptionsMenu
{
    [TestFixture]
    [Category("RequiresMedia")]
    public sealed class OptionsMenuViewTests
    {
        private const string _prefabPath = "Assets/Prefabs/UI/OptionsMenu/OptionsMenu.prefab";

        private GameObject _root;
        private OptionsMenuView _view;
        private OptionsSaveListView _saveListView;

        /// <summary>
        /// Creates the generated Options menu view for each test.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _root = UIComponentTestHelper.InstantiatePrefab(_prefabPath);
            _view = _root.GetComponent<OptionsMenuView>();
            _saveListView = _root.GetComponentInChildren<OptionsSaveListView>(true);
            UIComponentTestHelper.InvokeLifecycle(_saveListView, "Awake");
            UIComponentTestHelper.InvokeLifecycle(_view, "Awake");
        }

        /// <summary>
        /// Destroys the generated Options menu instance after each test.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            UnityEngine.Object.DestroyImmediate(_root);
        }

        [Test]
        public void Artwork_GeneratedPrefab_UsesContentPipelineBindings()
        {
            string[] expectedBoundAddresses =
            {
                "Application/OptionsMenu/UI/ui_settingsmenu_badge_background",
                "Application/OptionsMenu/UI/ui_settingsmenu_frame_overlay",
                "Application/OptionsMenu/UI/ui_settingsmenu_panel_background",
                "Application/OptionsMenu/UI/ui_settingsmenu_row_background",
                "Application/OptionsMenu/UI/ui_settingsmenu_toggle_icon",
            };
            ContentSpriteBinding[] bindings = _root
                .GetComponentsInChildren<ContentSpriteBinding>(true)
                .Where(binding =>
                    binding.Address.StartsWith(
                        "Application/OptionsMenu/UI/ui_settingsmenu_",
                        StringComparison.Ordinal
                    )
                )
                .ToArray();

            CollectionAssert.IsSubsetOf(
                expectedBoundAddresses,
                bindings.Select(binding => binding.Address).Distinct().ToArray()
            );
            foreach (ContentSpriteBinding binding in bindings)
            {
                Image image = binding.GetComponent<Image>();
                Assert.IsNotNull(image.sprite, binding.Address);
                Assert.AreEqual(binding.Border, image.sprite.border, binding.Address);
            }

            Assert.AreEqual(
                "Application/OptionsMenu/UI/ui_settingsmenu_row_background",
                GetField<string>("_rowIdleSpriteAddress")
            );
            Assert.AreEqual(
                "Application/OptionsMenu/UI/ui_settingsmenu_row_selected_background",
                GetField<string>("_rowActiveSpriteAddress")
            );
            foreach (
                OptionsToggleRowView row in _root.GetComponentsInChildren<OptionsToggleRowView>(
                    true
                )
            )
            {
                Assert.AreEqual(
                    "Application/OptionsMenu/UI/ui_settingsmenu_toggle_icon",
                    typeof(OptionsToggleRowView)
                        .GetField(
                            "_offSpriteAddress",
                            BindingFlags.Instance | BindingFlags.NonPublic
                        )
                        .GetValue(row)
                );
                Assert.AreEqual(
                    "Application/OptionsMenu/UI/ui_settingsmenu_toggle_selected_icon",
                    typeof(OptionsToggleRowView)
                        .GetField(
                            "_onSpriteAddress",
                            BindingFlags.Instance | BindingFlags.NonPublic
                        )
                        .GetValue(row)
                );
            }

            Assert.IsTrue(
                _root
                    .GetComponentsInChildren<ContentTextureBinding>(true)
                    .Any(binding =>
                        binding.Address == "Application/OptionsMenu/UI/ui_settingsmenu_slider_knob"
                    )
            );
        }

        [Test]
        public void TryCancelLegalDocuments_OpenReader_ClosesReaderWithoutClosingOptions()
        {
            Button legal = GetField<Button>("_legalDocumentsButton");
            LegalDocumentsView reader = _root.GetComponentInChildren<LegalDocumentsView>(true);
            legal.onClick.Invoke();

            Assert.IsTrue(reader.IsVisible);
            Assert.IsTrue(_view.TryCancelLegalDocuments());
            Assert.IsFalse(reader.IsVisible);
        }

        /// <summary>
        /// Keeps the Graphics form and themed scrollbar inside the panel in either menu host.
        /// </summary>
        /// <param name="showModsTab">Whether the host exposes content management.</param>
        [TestCase(true)]
        [TestCase(false)]
        public void Render_GraphicsPage_InsetsScrollbarAndFitsSelectors(bool showModsTab)
        {
            _view.Render(CreateRenderDataForTab(OptionsMenuTab.Graphics, showModsTab: showModsTab));
            ScrollAreaView area = GetField<ScrollAreaView>("_graphicsScrollArea");
            Scrollbar scrollbar = area.GetComponentInChildren<Scrollbar>();
            RectTransform page = area.transform.parent as RectTransform;
            RectInt barBounds = UILayout.GetSourceRect(scrollbar.transform as RectTransform);

            Assert.AreEqual(16, barBounds.y);
            Assert.AreEqual(20, page.rect.width - barBounds.xMax);
            Assert.LessOrEqual(barBounds.yMax, area.ViewportHeight);
            Assert.IsEmpty(scrollbar.GetComponentsInChildren<RawImage>(true));
            foreach (
                RectTransform badge in area
                    .ContentRoot.Cast<RectTransform>()
                    .Where(child => child.name.EndsWith("Badge", StringComparison.Ordinal))
            )
                Assert.LessOrEqual(UILayout.GetSourceRect(badge).xMax, area.ViewportWidth);
        }

        [Test]
        public void Render_GraphicsPage_OmitsUnsupportedRayTracing()
        {
            _view.Render(CreateRenderDataForTab(OptionsMenuTab.Graphics));
            ScrollAreaView area = GetField<ScrollAreaView>("_graphicsScrollArea");
            Assert.IsNull(area.ContentRoot.Find("RayTracingHeader"));
            Assert.IsFalse(
                area.ContentRoot.GetComponentsInChildren<TextMeshProUGUI>(true)
                    .Any(text =>
                        text.text.IndexOf("Ray-Traced", StringComparison.OrdinalIgnoreCase) >= 0
                    )
            );
            Assert.AreEqual(
                Enum.GetValues(typeof(UserGraphicsSetting)).Length,
                GetField<TextMeshProUGUI[]>("_graphicsValueFields").Length
            );
        }

        /// <summary>
        /// Preserves Graphics scrolling through value refreshes and resets it when returning.
        /// </summary>
        [Test]
        public void Render_GraphicsPage_ResetsScrollOnlyWhenEntering()
        {
            OptionsMenuRenderData graphics = CreateRenderDataForTab(OptionsMenuTab.Graphics);
            _view.Render(graphics);
            ScrollAreaView area = GetField<ScrollAreaView>("_graphicsScrollArea");
            area.VerticalNormalizedPosition = 0.5f;

            _view.Render(graphics);
            Assert.AreEqual(0.5f, area.VerticalNormalizedPosition, 0.001f);

            _view.Render(CreateRenderDataForTab(OptionsMenuTab.Audio));
            _view.Render(graphics);
            Assert.AreEqual(1f, area.VerticalNormalizedPosition, 0.001f);
        }

        [Test]
        public void SaveLoadPage_Default_UsesAuthoredSaveListSubview()
        {
            Assert.IsNotNull(_saveListView);
            Assert.AreSame(_saveListView, GetField<OptionsSaveListView>("_saveListView"));
            Assert.AreEqual("SaveLoadPage", _saveListView.name);
        }

        [Test]
        public void FooterNavigation_GeneratedPrefab_UsesConsistentActionSpacing()
        {
            RectTransform footerNavigation = _root
                .GetComponentsInChildren<RectTransform>(true)
                .Single(transform => transform.name == "FooterNavigation");
            RectTransform[] actions = footerNavigation
                .Cast<RectTransform>()
                .OrderByDescending(transform => transform.anchoredPosition.y)
                .ToArray();
            RectTransform[] tabs = GetField<Button[]>("_tabButtons")
                .Select(button => button.GetComponent<RectTransform>())
                .OrderByDescending(transform => transform.anchoredPosition.y)
                .ToArray();
            float tabGap = GetVerticalGap(tabs[0], tabs[1]);

            Assert.AreEqual(3, actions.Length);
            Assert.AreEqual(tabGap, GetVerticalGap(actions[0], actions[1]));
            Assert.AreEqual(tabGap, GetVerticalGap(actions[1], actions[2]));
        }

        [Test]
        public void FooterNavigation_GeneratedPrefab_MatchesTabRowConstruction()
        {
            Button tab = GetField<Button[]>("_tabButtons")[0];
            Button[] footerActions =
            {
                GetField<Button>("_backToGameButton"),
                GetField<Button>("_mainMenuButton"),
                GetField<Button>("_quitButton"),
            };
            Type[] tabComponentTypes = tab.GetComponents<Component>()
                .Select(component => component.GetType())
                .ToArray();

            foreach (Button action in footerActions)
            {
                CollectionAssert.AreEqual(
                    tabComponentTypes,
                    action
                        .GetComponents<Component>()
                        .Where(component => !(component is LayoutElement))
                        .Select(component => component.GetType())
                        .ToArray()
                );
                Assert.AreEqual(
                    "Application/OptionsMenu/UI/ui_settingsmenu_row_background",
                    action.GetComponent<ContentSpriteBinding>().Address
                );
                Assert.AreEqual(tab.targetGraphic.name, action.targetGraphic.name);
            }
        }

        [Test]
        public void FooterNavigation_MainMenuLabel_MatchesTabTypography()
        {
            TextMeshProUGUI label = GetField<Button>("_mainMenuButton")
                .GetComponentInChildren<TextMeshProUGUI>();
            TextMeshProUGUI tabLabel = GetField<Button[]>("_tabButtons")[0]
                .GetComponentInChildren<TextMeshProUGUI>();

            Assert.AreEqual(tabLabel.fontSize, label.fontSize);
            Assert.LessOrEqual(
                label
                    .GetPreferredValues(label.text, float.PositiveInfinity, float.PositiveInfinity)
                    .x,
                label.rectTransform.rect.width
            );
        }

        [Test]
        public void Awake_ContentNotInitialized_DoesNotThrow()
        {
            GameObject root = UIComponentTestHelper.InstantiatePrefab(_prefabPath);
            try
            {
                OptionsMenuView view = root.GetComponent<OptionsMenuView>();
                OptionsSaveListView saveListView = root.GetComponentInChildren<OptionsSaveListView>(
                    true
                );
                SetField(view, "_rowIdleSprite", null);
                SetField(view, "_rowActiveSprite", null);
                SetField(saveListView, "_rowIdleSprite", null);
                SetField(saveListView, "_rowActiveSprite", null);

                Assert.DoesNotThrow(() =>
                    UIComponentTestHelper.InvokeLifecycle(saveListView, "Awake")
                );
                Assert.DoesNotThrow(() => UIComponentTestHelper.InvokeLifecycle(view, "Awake"));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void SaveLoadPage_Entered_ScrollsToTopOnce()
        {
            OptionsSaveSlot[] slots = Enumerable
                .Range(0, 12)
                .Select(index => new OptionsSaveSlot(
                    $"Save {index}",
                    "Today",
                    null,
                    false,
                    $"save_{index}"
                ))
                .ToArray();
            ScrollRect scrollRect = _saveListView.GetComponentInChildren<ScrollRect>(true);

            _view.Render(CreateRenderData(slots));

            Assert.AreEqual(1f, scrollRect.verticalNormalizedPosition, 0.01f);

            scrollRect.verticalNormalizedPosition = 0.5f;
            _view.Render(CreateRenderData(slots));

            Assert.AreEqual(0.5f, scrollRect.verticalNormalizedPosition, 0.01f);

            _view.Render(CreateRenderDataForTab(OptionsMenuTab.Graphics, slots));
            scrollRect.verticalNormalizedPosition = 0.5f;
            _view.Render(CreateRenderData(slots));

            Assert.AreEqual(1f, scrollRect.verticalNormalizedPosition, 0.01f);
        }

        [Test]
        public void SaveLoadPage_UnsettledGame_DisablesSaveButton()
        {
            OptionsMenuRenderData data = new OptionsMenuRenderData(
                0,
                0,
                OptionsMenuTab.SaveLoad,
                string.Empty,
                string.Empty,
                new Dictionary<UserTacticalOption, bool>(),
                Array.Empty<float>(),
                Array.Empty<OptionsBindingRow>(),
                new[] { new OptionsSaveSlot("Save", "Today", null, false, "save") },
                0,
                true,
                false,
                -1,
                false
            );

            _view.Render(data);

            Button saveButton = (Button)
                typeof(OptionsSaveListView)
                    .GetField("_saveButton", BindingFlags.Instance | BindingFlags.NonPublic)
                    .GetValue(_saveListView);
            Assert.IsFalse(saveButton.interactable);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void Render_LoadingPermission_ControlsExistingSaveActions(bool canLoad)
        {
            OptionsMenuRenderData data = new(
                0,
                0,
                OptionsMenuTab.SaveLoad,
                string.Empty,
                string.Empty,
                new Dictionary<UserTacticalOption, bool>(),
                Array.Empty<float>(),
                Array.Empty<OptionsBindingRow>(),
                new[] { new OptionsSaveSlot("Save", "Today", null, false, "save") },
                0,
                true,
                false,
                -1,
                false,
                canLoad: canLoad
            );

            _view.Render(data);

            Button[] buttons = _root.GetComponentsInChildren<Button>(true);
            Assert.AreEqual(
                canLoad,
                buttons.Single(button => button.name == "LoadIcon").interactable
            );
            Assert.AreEqual(
                canLoad,
                buttons.Single(button => button.name == "SlotRow0").interactable
            );
            Assert.AreEqual(
                canLoad,
                buttons.Single(button => button.name == "SlotDelete0").interactable
            );
        }

        [Test]
        public void GameplayPage_AnalyticsSection_UsesSpecificHeading()
        {
            TMP_Text header = _root
                .GetComponentsInChildren<TMP_Text>(true)
                .Single(text => text.name == "AnalyticsHeader");

            Assert.AreEqual("ANALYTICS", header.text);
        }

        [Test]
        public void GameplayPage_AutosaveFields_RenderAndRaiseEnteredValues()
        {
            string interval = null;
            string retained = null;
            _view.AutosaveIntervalChanged += value => interval = value;
            _view.AutosavesToKeepChanged += value => retained = value;
            OptionsMenuRenderData data = new OptionsMenuRenderData(
                0,
                0,
                OptionsMenuTab.Gameplay,
                string.Empty,
                string.Empty,
                new Dictionary<UserTacticalOption, bool>(),
                Array.Empty<float>(),
                Array.Empty<OptionsBindingRow>(),
                Array.Empty<OptionsSaveSlot>(),
                -1,
                true,
                true,
                -1,
                false,
                gameplayStates: new Dictionary<UserGameplayOption, bool>
                {
                    [UserGameplayOption.AutosaveEnabled] = true,
                },
                autosaveIntervalTicks: 250,
                autosavesToKeep: 7
            );

            _view.Render(data);
            TMP_InputField intervalField = GetField<TMP_InputField>("_autosaveIntervalInputField");
            TMP_InputField retainedField = GetField<TMP_InputField>("_autosavesToKeepInputField");
            intervalField.onEndEdit.Invoke("300");
            retainedField.onEndEdit.Invoke("8");

            Assert.AreEqual(TMP_InputField.ContentType.IntegerNumber, intervalField.contentType);
            Assert.AreEqual("250", intervalField.text);
            Assert.AreEqual("7", retainedField.text);
            Assert.AreEqual("300", interval);
            Assert.AreEqual("8", retained);
            RectTransform badge = _root
                .GetComponentsInChildren<RectTransform>(true)
                .Single(rect => rect.name == "AutosaveIntervalBadge");
            Assert.AreEqual(56f, badge.sizeDelta.x);
            RectTransform inputRect = (RectTransform)intervalField.transform;
            Assert.AreEqual(badge.anchoredPosition.y, inputRect.anchoredPosition.y);
            Assert.AreEqual(18f, inputRect.sizeDelta.y);
            Assert.AreNotSame(inputRect, intervalField.textViewport);
            Assert.AreEqual(Vector2.zero, intervalField.textViewport.anchorMin);
            Assert.AreEqual(Vector2.one, intervalField.textViewport.anchorMax);
            Assert.AreEqual(new Vector2(0f, 1f), intervalField.textViewport.offsetMin);
            Assert.AreEqual(new Vector2(0f, -1f), intervalField.textViewport.offsetMax);
            Assert.AreEqual(16f, intervalField.textViewport.rect.height);
            Assert.AreEqual(TextAlignmentOptions.Center, intervalField.textComponent.alignment);
            Assert.AreEqual(Vector2.zero, intervalField.textComponent.rectTransform.anchorMin);
            Assert.AreEqual(Vector2.one, intervalField.textComponent.rectTransform.anchorMax);
            Assert.AreEqual(Vector2.zero, intervalField.textComponent.rectTransform.offsetMin);
            Assert.AreEqual(Vector2.zero, intervalField.textComponent.rectTransform.offsetMax);
            Assert.IsTrue(intervalField.interactable);
            Assert.IsTrue(retainedField.interactable);
        }

        [Test]
        public void GameplayPage_AutosaveDisabled_DisablesNumericFields()
        {
            OptionsMenuRenderData data = new OptionsMenuRenderData(
                0,
                0,
                OptionsMenuTab.Gameplay,
                string.Empty,
                string.Empty,
                new Dictionary<UserTacticalOption, bool>(),
                Array.Empty<float>(),
                Array.Empty<OptionsBindingRow>(),
                Array.Empty<OptionsSaveSlot>(),
                -1,
                true,
                true,
                -1,
                false,
                new Dictionary<UserGameplayOption, bool>
                {
                    [UserGameplayOption.AutosaveEnabled] = false,
                }
            );

            _view.Render(data);

            TMP_InputField intervalField = GetField<TMP_InputField>("_autosaveIntervalInputField");
            TMP_InputField retainedField = GetField<TMP_InputField>("_autosavesToKeepInputField");
            Assert.IsFalse(intervalField.interactable);
            Assert.IsFalse(retainedField.interactable);
            Assert.AreEqual(0.6f, GetField<Image>("_autosaveIntervalBadgeImage").color.r, 0.001f);
        }

        [Test]
        public void GeneratedLabels_Default_UseGalaxyViewAndShortNavigationCaptions()
        {
            TextMeshProUGUI[] fields = _root.GetComponentsInChildren<TextMeshProUGUI>(true);
            string[] labels = fields.Select(field => field.text).ToArray();

            CollectionAssert.Contains(labels, "GALAXY VIEW");
            CollectionAssert.Contains(labels, "Single Click to Open");
            CollectionAssert.Contains(labels, "Show Idle Bar");
            CollectionAssert.Contains(labels, "Keep Idle Bar Open");
            CollectionAssert.Contains(labels, "Idle Bar Location");
            CollectionAssert.Contains(labels, "RESUME GAME");
            CollectionAssert.Contains(labels, "MAIN MENU");

            Assert.IsFalse(fields.Any(field => field.text == "IDLE BAR"));
        }

        [Test]
        public void GameplayPage_RunInBackground_AppearsInGlobalSectionAndForwardsClicks()
        {
            UserGameplayOption? requested = null;
            _view.GameplayToggleRequested += option => requested = option;
            _view.Render(
                CreateRenderDataForTab(
                    OptionsMenuTab.Gameplay,
                    gameplayStates: new Dictionary<UserGameplayOption, bool>
                    {
                        [UserGameplayOption.RunInBackground] = true,
                    }
                )
            );

            ScrollAreaView area = GetField<ScrollAreaView>("_gameplayScrollArea");
            Transform header = area.ContentRoot.Find("GlobalHeader");
            OptionsToggleRowView row = area
                .ContentRoot.Find("GameplayRunInBackground")
                .GetComponent<OptionsToggleRowView>();
            RectInt headerBounds = UILayout.GetSourceRect((RectTransform)header, area.ContentRoot);
            RectInt rowBounds = UILayout.GetSourceRect(
                (RectTransform)row.transform,
                area.ContentRoot
            );
            RectInt nextHeaderBounds = UILayout.GetSourceRect(
                (RectTransform)area.ContentRoot.Find("SavingHeader"),
                area.ContentRoot
            );

            Assert.AreEqual("GLOBAL", header.GetComponentInChildren<TextMeshProUGUI>().text);
            Assert.LessOrEqual(headerBounds.yMax, rowBounds.y);
            Assert.LessOrEqual(rowBounds.yMax, nextHeaderBounds.y);
            Assert.AreEqual("ON", row.GetComponentsInChildren<TextMeshProUGUI>()[1].text);
            row.GetComponentInChildren<Button>().onClick.Invoke();
            Assert.AreEqual(UserGameplayOption.RunInBackground, requested);
        }

        [Test]
        public void Render_UserInterfaceTab_ShowsOnlyUserInterfacePage()
        {
            _view.Render(CreateRenderDataForTab(OptionsMenuTab.UserInterface));

            Assert.IsTrue(GetField<GameObject>("_userInterfacePage").activeSelf);
            Assert.IsFalse(GetField<GameObject>("_gameplayPage").activeSelf);
            Assert.AreEqual("UI", GetField<TextMeshProUGUI>("_pageTitleTextField").text);
        }

        [Test]
        public void UserInterfacePage_IdleBarLocationDropdown_RendersAndRaisesSelection()
        {
            IdleBarLocation? requested = null;
            _view.IdleBarLocationRequested += location => requested = location;
            _view.Render(
                CreateRenderDataForTab(
                    OptionsMenuTab.UserInterface,
                    idleBarLocation: IdleBarLocation.BottomRight
                )
            );
            TMP_Dropdown dropdown = GetField<TMP_Dropdown>("_idleBarLocationDropdown");

            Assert.AreEqual(4, dropdown.options.Count);
            Assert.AreEqual("Bottom Right", dropdown.captionText.text);

            dropdown.value = (int)IdleBarLocation.BottomLeft;

            Assert.AreEqual(IdleBarLocation.BottomLeft, requested);
        }

        [Test]
        public void GameplayPage_GameLaunchSpeedDropdown_RendersAndRaisesSelection()
        {
            GameLaunchSpeed? requested = null;
            _view.GameLaunchSpeedRequested += speed => requested = speed;
            _view.Render(
                CreateRenderDataForTab(
                    OptionsMenuTab.Gameplay,
                    gameLaunchSpeed: GameLaunchSpeed.VerySlow
                )
            );
            TMP_Dropdown dropdown = GetField<TMP_Dropdown>("_gameLaunchSpeedDropdown");

            Assert.AreEqual(6, dropdown.options.Count);
            Assert.AreEqual("None", dropdown.options[0].text);
            Assert.AreEqual("Very slow", dropdown.captionText.text);

            dropdown.value = (int)GameLaunchSpeed.Fast;

            Assert.AreEqual(GameLaunchSpeed.Fast, requested);
        }

        [Test]
        public void GameplayPage_DropdownItem_SelectedStateUsesActiveRowArtwork()
        {
            TMP_Dropdown dropdown = GetField<TMP_Dropdown>("_gameLaunchSpeedDropdown");
            Toggle item = dropdown.template.GetComponentInChildren<Toggle>(true);

            Assert.AreEqual(Selectable.Transition.SpriteSwap, item.transition);
            Assert.AreEqual(
                "ui_settingsmenu_row_selected_background",
                item.spriteState.selectedSprite.name
            );
        }

        [Test]
        public void GameplayPage_DropdownControl_HighlightIsBrighterThanNormal()
        {
            TMP_Dropdown dropdown = GetField<TMP_Dropdown>("_gameLaunchSpeedDropdown");

            Assert.AreEqual(Selectable.Transition.ColorTint, dropdown.transition);
            Assert.Greater(
                dropdown.colors.highlightedColor.grayscale,
                dropdown.colors.normalColor.grayscale
            );
        }

        [Test]
        public void GameplayPage_DropdownPopup_DisablesDraggingWhenAllOptionsFit()
        {
            TMP_Dropdown dropdown = GetField<TMP_Dropdown>("_gameLaunchSpeedDropdown");
            ScrollRect scrollRect = dropdown.template.GetComponent<ScrollRect>();

            Assert.IsFalse(scrollRect.horizontal);
            Assert.IsFalse(scrollRect.vertical);
            Assert.IsFalse(scrollRect.inertia);
        }

        [Test]
        public void UserInterfacePage_IdleBarLocationDropdown_UsesCompactThemedPresentation()
        {
            TMP_Dropdown dropdown = GetField<TMP_Dropdown>("_idleBarLocationDropdown");
            RectInt dropdownRect = UILayout.GetSourceRect(dropdown.transform as RectTransform);
            TextMeshProUGUI arrow = dropdown
                .GetComponentsInChildren<TextMeshProUGUI>(true)
                .Single(field => field.name == "Arrow");
            RawImage checkmark = dropdown
                .GetComponentsInChildren<RawImage>(true)
                .Single(field => field.name == "Item Checkmark");

            Assert.AreEqual(new RectInt(229, 44, 120, 18), dropdownRect);
            Assert.AreEqual("V", arrow.text);
            Assert.AreEqual(
                new RectInt(5, 3, 10, 10),
                UILayout.GetSourceRect(checkmark.rectTransform)
            );
            Assert.AreEqual(
                "Pack/Shared/Strategy/UI/ContextMenus/context-menu-check-mark",
                checkmark.GetComponent<ContentTextureBinding>().Address
            );
        }

        [TestCase(OptionsMenuTab.Gameplay, "GameplayPage")]
        [TestCase(OptionsMenuTab.Graphics, "GraphicsPage")]
        [TestCase(OptionsMenuTab.Audio, "AudioPage")]
        [TestCase(OptionsMenuTab.UserInterface, "UserInterfacePage")]
        [TestCase(OptionsMenuTab.Controls, "ControlsPage")]
        [TestCase(OptionsMenuTab.Mods, "ModsPage")]
        public void Render_SettingsPage_KeepsContentAndActionsFixed(OptionsMenuTab tab, string name)
        {
            _view.Render(CreateRenderDataForTab(tab));

            RectTransform footer = (RectTransform)
                GetField<GameObject>("_settingsActions").transform;
            RectTransform pane = (RectTransform)footer.parent;
            RectTransform apply = (RectTransform)GetField<Button>("_applyButton").transform;
            RectTransform defaults = (RectTransform)GetField<Button>("_defaultsButton").transform;
            RectInt applyBounds = UILayout.GetSourceRect(apply, pane);
            RectInt defaultsBounds = UILayout.GetSourceRect(defaults, pane);
            RectTransform content = (RectTransform)pane.Find("SettingsContent");
            RectTransform currentPage = (RectTransform)content.Find(name);
            RectInt contentBounds = UILayout.GetSourceRect(content, pane);
            RectTransform status = GetField<TextMeshProUGUI>(
                "_settingsStatusTextField"
            ).rectTransform;
            RectInt statusBounds = UILayout.GetSourceRect(status, pane);
            Assert.AreEqual(339, applyBounds.y);
            Assert.AreEqual(307, contentBounds.yMax);
            Assert.AreEqual(4, statusBounds.y - contentBounds.yMax);
            Assert.AreEqual(4, applyBounds.y - statusBounds.yMax);
            Assert.IsNull(footer.Find("SettingsDivider"));

            _view.Render(CreateRenderDataForTab(tab, statusMessage: "Settings applied."));

            Assert.AreEqual(contentBounds, UILayout.GetSourceRect(content, pane));
            Assert.AreEqual(statusBounds, UILayout.GetSourceRect(status, pane));
            Assert.AreEqual(applyBounds, UILayout.GetSourceRect(apply, pane));
            Assert.AreEqual(defaultsBounds, UILayout.GetSourceRect(defaults, pane));
            Assert.AreEqual(content.rect.size, currentPage.rect.size);
            foreach (ScrollAreaView scroll in currentPage.GetComponentsInChildren<ScrollAreaView>())
                Assert.AreEqual(
                    contentBounds.yMax,
                    UILayout.GetSourceRect(scroll.ViewportRoot, pane).yMax
                );
            foreach (RectTransform child in currentPage)
                if (child.gameObject.activeSelf)
                    Assert.LessOrEqual(
                        UILayout.GetSourceRect(child, pane).yMax,
                        contentBounds.yMax
                    );

            _view.Render(CreateRenderDataForTab(tab));

            Assert.AreEqual(contentBounds, UILayout.GetSourceRect(content, pane));
            Assert.AreEqual(statusBounds, UILayout.GetSourceRect(status, pane));
            Assert.AreEqual(applyBounds, UILayout.GetSourceRect(apply, pane));
            Assert.AreEqual(defaultsBounds, UILayout.GetSourceRect(defaults, pane));
        }

        [Test]
        public void Render_ControlsStatusMessage_FitsFixedFooterAndKeepsViewport()
        {
            OptionsBindingRow[] bindings = Enumerable
                .Range(0, 24)
                .Select(index => new OptionsBindingRow("Strategy", $"Action {index}", "A"))
                .ToArray();
            _view.Render(CreateRenderDataForTab(OptionsMenuTab.Controls, bindings: bindings));
            ScrollAreaView scroll = _view.Controls.GetComponentInChildren<ScrollAreaView>();
            RectInt viewportBounds = UILayout.GetSourceRect(scroll.ViewportRoot, _view.transform);
            scroll.VerticalNormalizedPosition = 0.5f;
            float offset = scroll.ContentRoot.anchoredPosition.y;

            _view.Render(
                CreateRenderDataForTab(
                    OptionsMenuTab.Controls,
                    bindings: bindings,
                    statusMessage: "Couldn't change this shortcut. Your previous bindings were restored.\nTry again.",
                    statusIsError: true
                )
            );
            TextMeshProUGUI status = GetField<TextMeshProUGUI>("_settingsStatusTextField");
            float width = status.rectTransform.rect.width;
            float singleLineHeight = status
                .GetPreferredValues("Settings applied.", width, Mathf.Infinity)
                .y;
            float messageHeight = status.GetPreferredValues(status.text, width, Mathf.Infinity).y;
            Vector3[] viewportCorners = new Vector3[4];
            Vector3[] statusCorners = new Vector3[4];
            scroll.ViewportRoot.GetWorldCorners(viewportCorners);
            status.rectTransform.GetWorldCorners(statusCorners);

            Assert.Greater(messageHeight, singleLineHeight);
            Assert.GreaterOrEqual(status.rectTransform.rect.height, messageHeight);
            Assert.GreaterOrEqual(viewportCorners[0].y, statusCorners[1].y);
            Assert.AreEqual(
                viewportBounds,
                UILayout.GetSourceRect(scroll.ViewportRoot, _view.transform)
            );
            Assert.AreEqual(offset, scroll.ContentRoot.anchoredPosition.y, 0.01f);
        }

        [Test]
        public void ControlsPage_Entered_ScrollsToTopOnce()
        {
            OptionsBindingRow[] bindings = Enumerable
                .Range(0, 24)
                .Select(index => new OptionsBindingRow("Strategy", $"Action {index}", "A"))
                .ToArray();
            ScrollRect scrollRect = _view
                .Controls.GetComponentInChildren<ScrollAreaView>(true)
                .GetComponentInChildren<ScrollRect>(true);

            _view.Render(CreateRenderDataForTab(OptionsMenuTab.Controls, bindings: bindings));

            Assert.AreEqual(1f, scrollRect.verticalNormalizedPosition, 0.01f);

            scrollRect.verticalNormalizedPosition = 0.5f;
            _view.Render(CreateRenderDataForTab(OptionsMenuTab.Controls, bindings: bindings));

            Assert.AreEqual(0.5f, scrollRect.verticalNormalizedPosition, 0.01f);

            _view.Render(CreateRenderDataForTab(OptionsMenuTab.Graphics));
            scrollRect.verticalNormalizedPosition = 0.5f;
            _view.Render(CreateRenderDataForTab(OptionsMenuTab.Controls, bindings: bindings));

            Assert.AreEqual(1f, scrollRect.verticalNormalizedPosition, 0.01f);
        }

        [Test]
        public void Render_LongModifiedBindings_ConstrainsTextToBadge()
        {
            OptionsBindingRow[] bindings =
            {
                new OptionsBindingRow("Strategy", "Zoom", "CTRL+WHEEL DOWN", "CTRL+WHEEL UP"),
            };

            _view.Render(CreateRenderDataForTab(OptionsMenuTab.Controls, bindings: bindings));
            Canvas.ForceUpdateCanvases();

            TextMeshProUGUI primary = _root
                .GetComponentsInChildren<TextMeshProUGUI>(true)
                .Single(field => field.name == "BindingPrimaryKey0");
            TextMeshProUGUI secondary = _root
                .GetComponentsInChildren<TextMeshProUGUI>(true)
                .Single(field => field.name == "BindingSecondaryKey0");

            AssertRenderedTextWithinRect(primary);
            AssertRenderedTextWithinRect(secondary);
            Assert.IsFalse(primary.isTextTruncated, primary.text);
            Assert.IsFalse(secondary.isTextTruncated, secondary.text);
        }

        [Test]
        public void Render_TruncatedModifiedBinding_HoverShowsFullText()
        {
            const string binding = "CTRL+VERY LONG KEY NAME";
            OptionsBindingRow[] bindings = { new OptionsBindingRow("Strategy", "Zoom", binding) };

            _view.Render(CreateRenderDataForTab(OptionsMenuTab.Controls, bindings: bindings));

            TextMeshProUGUI key = _root
                .GetComponentsInChildren<TextMeshProUGUI>(true)
                .Single(field => field.name == "BindingPrimaryKey0");
            OverflowTextTooltip tooltip = key.GetComponent<OverflowTextTooltip>();
            OverflowTextTooltipTrigger trigger = _root
                .GetComponentsInChildren<OverflowTextTooltipTrigger>(true)
                .Single(candidate => candidate.name == "BindingPrimaryBadge0");

            Assert.IsNotNull(tooltip);
            trigger.OnPointerEnter(new PointerEventData(null));
            tooltip.AdvanceHover(float.PositiveInfinity);

            Transform tooltipRoot = key.transform.parent.Find("BindingPrimaryKey0Tooltip");
            Assert.IsNotNull(tooltipRoot);
            Assert.AreEqual(
                "Ctrl+Very Long Key Name",
                tooltipRoot.Find("Text").GetComponent<TextMeshProUGUI>().text
            );
        }

        [Test]
        public void ControlsPage_General_LocksOnlyThePrimaryCancelShortcut()
        {
            OptionsBindingRow[] bindings =
            {
                new("Global", "Cancel", "ESC", "UNBOUND", primaryEditable: false),
                new("Global", "Open Game Menu", "SHIFT+ESC", "UNBOUND"),
            };

            _view.Render(CreateRenderDataForTab(OptionsMenuTab.Controls, bindings: bindings));
            FindControlsButton("GeneralControlsTab").onClick.Invoke();

            Assert.IsFalse(FindControlsButton("BindingPrimaryBadge0").interactable);
            Assert.IsTrue(FindControlsButton("BindingSecondaryBadge0").interactable);
            Assert.IsTrue(FindControlsButton("BindingPrimaryBadge1").interactable);
            Assert.IsTrue(FindControlsButton("BindingSecondaryBadge1").interactable);
        }

        [Test]
        public void ControlsPage_InteractiveButtons_UseOptionsFeedbackStates()
        {
            OptionsBindingRow[] bindings =
            {
                new OptionsBindingRow("Strategy", "Show Troopers", "T"),
            };
            _view.Render(CreateRenderDataForTab(OptionsMenuTab.Controls, bindings: bindings));

            string[] buttonNames =
            {
                "BindingPrimaryBadge0",
                "BindingSecondaryBadge0",
                "BindingRestore0",
            };
            foreach (string buttonName in buttonNames)
            {
                Button button = _root
                    .GetComponentsInChildren<Button>(true)
                    .Single(candidate => candidate.name == buttonName);
                Assert.AreEqual(Selectable.Transition.ColorTint, button.transition, buttonName);
                Assert.AreNotEqual(
                    button.colors.normalColor,
                    button.colors.highlightedColor,
                    buttonName
                );
                Assert.AreNotEqual(
                    button.colors.normalColor,
                    button.colors.pressedColor,
                    buttonName
                );
                Assert.Greater(
                    button.colors.highlightedColor.grayscale,
                    button.colors.normalColor.grayscale,
                    buttonName
                );
            }
        }

        [Test]
        public void ControlsPage_RestoreButton_ClickRaisesBindingRowRequest()
        {
            int restoredRow = -1;
            _view.Controls.BindingRestoreRequested += row => restoredRow = row;
            OptionsBindingRow[] bindings =
            {
                new OptionsBindingRow("Strategy", "Show Troopers", "T", customized: true),
            };
            _view.Render(CreateRenderDataForTab(OptionsMenuTab.Controls, bindings: bindings));

            _root
                .GetComponentsInChildren<Button>()
                .Single(button => button.name == "BindingRestore0")
                .onClick.Invoke();

            Assert.AreEqual(0, restoredRow);
        }

        [Test]
        public void ControlsPage_RestoreTemplate_UsesContentBoundResetIcon()
        {
            Button template = FindControlsButton("Restore");
            RawImage icon = template.GetComponentInChildren<RawImage>(true);

            Assert.IsNotNull(icon);
            Assert.AreEqual(
                "Application/OptionsMenu/UI/ui_settingsmenu_restore_default_icon",
                icon.GetComponent<ContentTextureBinding>().Address
            );
            Assert.AreEqual(new RectInt(4, 3, 11, 11), UILayout.GetSourceRect(icon.rectTransform));
            Assert.IsEmpty(template.GetComponentsInChildren<TextMeshProUGUI>(true));
        }

        [Test]
        public void Tabs_UserInterfaceAndUtilityPages_RouteSelections()
        {
            CollectionAssert.AreEqual(
                new[] { "GAMEPLAY", "GRAPHICS", "UI", "AUDIO", "CONTROLS", "MODS", "SAVE / LOAD" },
                GetField<TextMeshProUGUI[]>("_tabLabelFields").Select(label => label.text).ToArray()
            );

            OptionsMenuTab selectedTab = OptionsMenuTab.Gameplay;
            _view.TabSelected += tab => selectedTab = tab;
            Button[] tabButtons = GetField<Button[]>("_tabButtons");

            tabButtons[1].onClick.Invoke();
            Assert.AreEqual(OptionsMenuTab.Graphics, selectedTab);
            tabButtons[2].onClick.Invoke();
            Assert.AreEqual(OptionsMenuTab.UserInterface, selectedTab);
            tabButtons[4].onClick.Invoke();
            Assert.AreEqual(OptionsMenuTab.Controls, selectedTab);
            tabButtons[5].onClick.Invoke();
            Assert.AreEqual(OptionsMenuTab.Mods, selectedTab);
            tabButtons[6].onClick.Invoke();
            Assert.AreEqual(OptionsMenuTab.SaveLoad, selectedTab);
        }

        [Test]
        public void Render_ModsTabHidden_CompactsSaveLoadIntoAvailableNavigationSlot()
        {
            Button[] tabButtons = GetField<Button[]>("_tabButtons");
            RectInt modsSlot = UILayout.GetSourceRect(
                tabButtons[(int)OptionsMenuTab.Mods].transform as RectTransform
            );
            RectInt saveLoadSlot = UILayout.GetSourceRect(
                tabButtons[(int)OptionsMenuTab.SaveLoad].transform as RectTransform
            );

            _view.Render(CreateRenderDataForTab(OptionsMenuTab.Gameplay, showModsTab: false));

            Assert.IsFalse(tabButtons[(int)OptionsMenuTab.Mods].gameObject.activeSelf);
            Assert.AreEqual(
                modsSlot.position,
                UILayout
                    .GetSourceRect(
                        tabButtons[(int)OptionsMenuTab.SaveLoad].transform as RectTransform
                    )
                    .position
            );

            _view.Render(CreateRenderDataForTab(OptionsMenuTab.Gameplay, showModsTab: true));

            Assert.IsTrue(tabButtons[(int)OptionsMenuTab.Mods].gameObject.activeSelf);
            Assert.AreEqual(
                saveLoadSlot.position,
                UILayout
                    .GetSourceRect(
                        tabButtons[(int)OptionsMenuTab.SaveLoad].transform as RectTransform
                    )
                    .position
            );
        }

        [Test]
        public void ModsPage_AvailableMods_RendersEnablementAndIdentity()
        {
            OptionsMenuRenderData data = CreateRenderDataForTab(
                OptionsMenuTab.Mods,
                mods: new[]
                {
                    new OptionsModRow("first", "1.0.0", "First Mod"),
                    new OptionsModRow("second", "2.0.0", "Second Mod", false, true),
                },
                contentPackLabel: "Classic Galactic Civil War"
            );

            _view.Render(data);

            Assert.IsFalse(GetField<TextMeshProUGUI>("_modsStatusTextField").gameObject.activeSelf);
            Assert.AreEqual(
                "Classic Galactic Civil War",
                GetField<TextMeshProUGUI>("_contentPackValueField").text
            );
            TextMeshProUGUI contentPackValue = GetField<TextMeshProUGUI>("_contentPackValueField");
            Assert.AreEqual(TextOverflowModes.Ellipsis, contentPackValue.overflowMode);
            Assert.IsFalse(contentPackValue.raycastTarget);
            Assert.IsNotNull(contentPackValue.GetComponent<OverflowTextTooltip>());
            Assert.IsNotNull(
                GetField<Button>("_contentPackPrevButton")
                    .GetComponent<OverflowTextTooltipTrigger>()
            );
            Assert.IsNotNull(
                GetField<Button>("_contentPackNextButton")
                    .GetComponent<OverflowTextTooltipTrigger>()
            );
            int packDelta = 0;
            _view.ContentPackStepRequested += delta => packDelta = delta;
            GetField<Button>("_contentPackNextButton").onClick.Invoke();
            Assert.AreEqual(1, packDelta);
            List<OptionsToggleRowView> rows = GetField<List<OptionsToggleRowView>>("_modRows");
            Assert.IsTrue(rows[0].gameObject.activeSelf);
            Assert.IsTrue(rows[1].gameObject.activeSelf);
            Assert.AreEqual(
                "First Mod",
                GetPrivateField<TextMeshProUGUI>(rows[0], "_labelTextField").text
            );
            Assert.AreEqual(
                "OFF",
                GetPrivateField<TextMeshProUGUI>(rows[1], "_stateTextField").text
            );
            int requestedMod = -1;
            _view.ModToggleRequested += index => requestedMod = index;
            GetPrivateField<Button>(rows[1], "_button").onClick.Invoke();
            Assert.AreEqual(1, requestedMod);
            Assert.IsTrue(GetField<GameObject>("_settingsActions").activeSelf);
            Assert.IsTrue(GetField<Button>("_applyButton").gameObject.activeSelf);
            Assert.IsTrue(GetField<Button>("_defaultsButton").gameObject.activeSelf);
        }

        [Test]
        public void Render_PendingMod_ShowsStatusInFooter()
        {
            _view.Render(
                CreateRenderDataForTab(
                    OptionsMenuTab.Mods,
                    statusMessage: "Pending Apply",
                    mods: new[]
                    {
                        new OptionsModRow("loaded", "1.0.0", "Already applied", loadOrder: 1),
                        new OptionsModRow(
                            "pending",
                            "1.0.0",
                            "New installation",
                            loaded: false,
                            loadOrder: 2
                        ),
                    }
                )
            );

            TextMeshProUGUI status = GetField<TextMeshProUGUI>("_settingsStatusTextField");
            Assert.That(status.gameObject.activeSelf, Is.True);
            Assert.That(status.text, Is.EqualTo("Pending Apply"));
            SortableRowView row = _view
                .GetComponentsInChildren<SortableRowView>()
                .Single(card => card.ItemID == "pending");
            Assert.That(row.Details.gameObject.activeSelf, Is.False);
        }

        [Test]
        public void ModsPage_ClickingAnOrderedMod_LeavesTheListWithoutMoveCommands()
        {
            _view.Render(
                CreateRenderDataForTab(
                    OptionsMenuTab.Mods,
                    mods: new[]
                    {
                        new OptionsModRow("second", "1.0.0", "Second Mod", loadOrder: 2),
                        new OptionsModRow("first", "1.0.0", "First Mod", loadOrder: 1),
                    }
                )
            );

            Button[] buttons = _view.GetComponentsInChildren<Button>();
            _view
                .GetComponentsInChildren<SortableRowView>()
                .Single(card => card.ItemID == "first")
                .OnPointerClick(
                    new PointerEventData(null) { button = PointerEventData.InputButton.Left }
                );

            Assert.That(_view.GetComponentsInChildren<Button>(), Is.EqualTo(buttons));
        }

        [Test]
        public void ModsPage_ReorderGrip_IsInsideTheBar()
        {
            _view.Render(
                CreateRenderDataForTab(
                    OptionsMenuTab.Mods,
                    mods: new[]
                    {
                        new OptionsModRow(
                            "first",
                            "1.0.0",
                            "A very long mod name with a description",
                            loadOrder: 1
                        ),
                        new OptionsModRow("second", "1.0.0", "Second Mod", loadOrder: 2),
                    }
                )
            );

            SortableRowView card = _view
                .GetComponentsInChildren<SortableRowView>()
                .Single(item => item.ItemID == "first");
            RectInt gripBounds = UILayout.GetSourceRect((RectTransform)card.Grip.transform);
            RectInt cardBounds = UILayout.GetSourceRect(card.Rect);
            Assert.That(gripBounds.xMin, Is.GreaterThan(0));
            Assert.That(gripBounds.xMax, Is.LessThan(cardBounds.width));
        }

        [Test]
        public void ModsPage_ModName_IsLeftAlignedBesideTheGrip()
        {
            _view.Render(
                CreateRenderDataForTab(
                    OptionsMenuTab.Mods,
                    mods: new[] { new OptionsModRow("first", "1.0", "First Mod", loadOrder: 1) }
                )
            );

            SortableRowView card = _view.GetComponentsInChildren<SortableRowView>().Single();
            RectInt text = UILayout.GetSourceRect(card.Title.rectTransform);
            RectInt grip = UILayout.GetSourceRect(card.Grip.rectTransform);

            Assert.That(text.x, Is.GreaterThan(grip.xMax));
            Assert.That(
                card.Title.horizontalAlignment,
                Is.EqualTo(HorizontalAlignmentOptions.Left)
            );
        }

        [Test]
        public void ModsPage_DragAcrossSeveralRows_RequestsTheFinalLoadPosition()
        {
            string movedID = null;
            int destination = 0;
            _view.ModMoveRequested += (id, order) => (movedID, destination) = (id, order);
            _view.Render(
                CreateRenderDataForTab(
                    OptionsMenuTab.Mods,
                    mods: Enumerable
                        .Range(1, 4)
                        .Select(index => new OptionsModRow(
                            $"mod-{index}",
                            "1.0",
                            $"Mod {index}",
                            loadOrder: index
                        ))
                        .ToArray()
                )
            );
            SortableRowView card = _view
                .GetComponentsInChildren<SortableRowView>()
                .Single(item => item.ItemID == "mod-1");
            var grip = (RectTransform)card.Grip.transform;
            RectTransform viewport = GetField<ScrollAreaView>("_modsScrollArea").ViewportRoot;
            var pointer = new PointerEventData(null)
            {
                button = PointerEventData.InputButton.Left,
                position = RectTransformUtility.WorldToScreenPoint(
                    null,
                    grip.TransformPoint(grip.rect.center)
                ),
            };
            card.OnBeginDrag(pointer);
            pointer.position = RectTransformUtility.WorldToScreenPoint(
                null,
                viewport.TransformPoint(new Vector2(viewport.rect.center.x, viewport.rect.yMin + 4))
            );
            card.OnDrag(pointer);
            card.OnEndDrag(pointer);

            Assert.That((movedID, destination), Is.EqualTo(("mod-1", 4)));
        }

        [Test]
        public void ModsPage_OrderedMod_ShowsItsNameWithoutAPositionPrefix()
        {
            _view.Render(
                CreateRenderDataForTab(
                    OptionsMenuTab.Mods,
                    mods: new[] { new OptionsModRow("first", "1.0", "First Mod", loadOrder: 1) }
                )
            );

            SortableRowView card = _view.GetComponentsInChildren<SortableRowView>().Single();
            Assert.That(card.Title.text, Is.EqualTo("First Mod"));
        }

        [Test]
        public void ModsPage_CardPickup_MovesTheEntireCardWithThePointer()
        {
            _view.Render(
                CreateRenderDataForTab(
                    OptionsMenuTab.Mods,
                    mods: new[]
                    {
                        new OptionsModRow("first", "1.0", "First Mod", loadOrder: 1),
                        new OptionsModRow("second", "1.0", "Second Mod", loadOrder: 2),
                    }
                )
            );
            SortableRowView card = _view
                .GetComponentsInChildren<SortableRowView>()
                .Single(item => item.ItemID == "first");
            Transform originalParent = card.transform.parent;
            var pointer = new PointerEventData(null)
            {
                button = PointerEventData.InputButton.Left,
                position = RectTransformUtility.WorldToScreenPoint(
                    null,
                    card.Rect.TransformPoint(card.Rect.rect.center)
                ),
                pointerPressRaycast = new RaycastResult { gameObject = card.gameObject },
            };
            pointer.pressPosition = pointer.position;
            Image background = card.GetComponent<Image>();
            Sprite idle = background.sprite;

            card.OnPointerDown(pointer);
            Assert.That(background.sprite, Is.Not.EqualTo(idle));
            card.OnBeginDrag(pointer);
            Vector2 originalPosition = card.Rect.anchoredPosition;
            pointer.position += new Vector2(12f, -30f);
            card.OnDrag(pointer);

            Assert.That(card.transform.parent, Is.Not.SameAs(originalParent));
            Assert.That(card.Rect.anchoredPosition.y, Is.LessThan(originalPosition.y));
            card.OnEndDrag(pointer);
            Assert.That(card.transform.parent, Is.SameAs(originalParent));
        }

        [Test]
        public void ModsPage_EnableSwitchDrag_LeavesTheCardInTheList()
        {
            _view.Render(
                CreateRenderDataForTab(
                    OptionsMenuTab.Mods,
                    mods: new[]
                    {
                        new OptionsModRow("first", "1.0", "First Mod", loadOrder: 1),
                        new OptionsModRow("second", "1.0", "Second Mod", loadOrder: 2),
                    }
                )
            );
            SortableRowView card = _view
                .GetComponentsInChildren<SortableRowView>()
                .Single(item => item.ItemID == "first");
            Transform originalParent = card.transform.parent;
            var pointer = new PointerEventData(null)
            {
                button = PointerEventData.InputButton.Left,
                pointerPressRaycast = new RaycastResult
                {
                    gameObject = card
                        .Trailing.GetComponentInChildren<OptionsToggleRowView>()
                        .transform.Find("ToggleImage")
                        .gameObject,
                },
            };

            card.OnBeginDrag(pointer);

            Assert.That(card.transform.parent, Is.SameAs(originalParent));
        }

        [Test]
        public void ModsPage_InvalidMod_RendersDisabledErrorRow()
        {
            _view.Render(
                CreateRenderDataForTab(
                    OptionsMenuTab.Mods,
                    mods: new[]
                    {
                        new OptionsModRow(
                            "broken",
                            string.Empty,
                            "Broken Mod",
                            false,
                            false,
                            "Missing BasePackVersion."
                        ),
                    }
                )
            );

            Assert.AreEqual("1 ERROR", GetField<TextMeshProUGUI>("_modsStatusTextField").text);
            OptionsToggleRowView row = GetField<List<OptionsToggleRowView>>("_modRows").Single();
            Assert.AreEqual(
                "Broken Mod",
                GetPrivateField<TextMeshProUGUI>(row, "_labelTextField").text
            );
            Assert.AreEqual("ERROR", GetPrivateField<TextMeshProUGUI>(row, "_stateTextField").text);
            Assert.IsFalse(GetPrivateField<Button>(row, "_button").interactable);
            SortableRowView card = _view.GetComponentsInChildren<SortableRowView>().Single();
            Assert.That(card.Details.gameObject.activeSelf, Is.False);
            Assert.That(card.Trailing.GetComponentInChildren<HelpTooltipView>(), Is.Not.Null);
        }

        [Test]
        public void Render_StatusMessage_ShowsFooterFeedbackWhileKeepingTheHeading()
        {
            _view.Render(
                CreateRenderDataForTab(OptionsMenuTab.Gameplay, statusMessage: "Settings applied.")
            );

            TextMeshProUGUI status = GetField<TextMeshProUGUI>("_settingsStatusTextField");
            TextMeshProUGUI heading = GetField<TextMeshProUGUI>("_pageTitleTextField");
            Assert.AreEqual("Settings applied.", status.text);
            Assert.AreEqual(HorizontalAlignmentOptions.Center, status.horizontalAlignment);
            Assert.IsTrue(status.gameObject.activeSelf);
            Assert.IsTrue(heading.gameObject.activeSelf);
            Assert.AreEqual("GAMEPLAY", heading.text);

            _view.Render(CreateRenderDataForTab(OptionsMenuTab.Gameplay));

            Assert.IsFalse(status.gameObject.activeSelf);
            Assert.IsTrue(heading.gameObject.activeSelf);
            Assert.AreEqual("GAMEPLAY", heading.text);
        }

        [Test]
        public void HandleApplyClicked_ListenerDestroysView_DoesNotAccessDestroyedControls()
        {
            Button applyButton = GetField<Button>("_applyButton");
            _view.ApplyRequested += () => UnityEngine.Object.DestroyImmediate(_root);

            Assert.DoesNotThrow(() => applyButton.onClick.Invoke());

            Assert.IsFalse(_root);
        }

        [TestCase("_contentPackPrevButton")]
        [TestCase("_contentPackNextButton")]
        public void Render_PackSelectorArrowHover_DoesNotRevealOverflow(string arrowField)
        {
            _view.Render(
                CreateRenderDataForTab(OptionsMenuTab.Mods, contentPackLabel: new string('W', 64))
            );
            TextMeshProUGUI value = GetField<TextMeshProUGUI>("_contentPackValueField");
            OverflowTextTooltip tooltip = value.GetComponent<OverflowTextTooltip>();
            Button arrow = GetField<Button>(arrowField);
            RectTransform glyph = (RectTransform)arrow.transform.Find("Glyph");
            PointerEventData pointer = new PointerEventData(null)
            {
                position = RectTransformUtility.WorldToScreenPoint(
                    null,
                    glyph.TransformPoint(glyph.rect.center)
                ),
            };

            arrow.GetComponent<OverflowTextTooltipTrigger>().OnPointerEnter(pointer);
            tooltip.AdvanceHover(float.PositiveInfinity);

            Assert.IsNull(value.transform.parent.Find("ContentPackValueTooltip"));
        }

        /// <summary>
        /// Keeps the pack label between the resolved arrow bounds, including edge anchors.
        /// </summary>
        [Test]
        public void Render_LongContentPackName_KeepsTextWithinWideSelector()
        {
            _view.Render(
                CreateRenderDataForTab(
                    OptionsMenuTab.Mods,
                    contentPackLabel: "25th Anniversary (by Metasharp) with an unusually long name"
                )
            );
            TextMeshProUGUI value = GetField<TextMeshProUGUI>("_contentPackValueField");
            RectInt valueRect = UILayout.GetSourceRect(value.rectTransform);
            TextMeshProUGUI previousGlyph = GetField<Button>("_contentPackPrevButton")
                .GetComponentInChildren<TextMeshProUGUI>();
            TextMeshProUGUI nextGlyph = GetField<Button>("_contentPackNextButton")
                .GetComponentInChildren<TextMeshProUGUI>();
            Transform parent = value.transform.parent;
            Bounds valueBounds = RectTransformUtility.CalculateRelativeRectTransformBounds(
                parent,
                value.rectTransform
            );
            Bounds previousBounds = RectTransformUtility.CalculateRelativeRectTransformBounds(
                parent,
                previousGlyph.rectTransform
            );
            Bounds nextBounds = RectTransformUtility.CalculateRelativeRectTransformBounds(
                parent,
                nextGlyph.rectTransform
            );

            Assert.GreaterOrEqual(valueRect.width, 270);
            Assert.GreaterOrEqual(valueBounds.min.x, previousBounds.max.x);
            Assert.LessOrEqual(valueBounds.max.x, nextBounds.min.x);
            Assert.AreEqual(TextOverflowModes.Ellipsis, value.overflowMode);
            Assert.AreEqual(TextWrappingModes.NoWrap, value.textWrappingMode);
            Assert.IsFalse(value.raycastTarget);
        }

        [Test]
        public void Render_ContentPackNames_KeepFixedVerticalAlignment()
        {
            TextMeshProUGUI value = GetField<TextMeshProUGUI>("_contentPackValueField");

            _view.Render(
                CreateRenderDataForTab(
                    OptionsMenuTab.Mods,
                    contentPackLabel: "Classic Galactic Civil War"
                )
            );
            value.ForceMeshUpdate();
            float classicBaseline = value.textInfo.characterInfo[0].baseLine;

            _view.Render(
                CreateRenderDataForTab(
                    OptionsMenuTab.Mods,
                    contentPackLabel: "25th Anniversary (by Metasharp)"
                )
            );
            value.ForceMeshUpdate();

            Assert.AreEqual(TextAlignmentOptions.Capline, value.alignment);
            Assert.AreEqual(classicBaseline, value.textInfo.characterInfo[0].baseLine, 0.001f);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ShowCodeApproval_LongModName_FitsTheAuthoredDialog(bool duplicate)
        {
            _root.AddComponent<Canvas>();
            _view.InitializeContent(TestContent.Assets);
            _view.Render(CreateRenderDataForTab(OptionsMenuTab.Mods));
            var dialog = GetField<ConfirmationDialogView>("_confirmDialog");
            var text = dialog.MessageAreaTransform.GetComponent<TextMeshProUGUI>();
            float originalSize = text.fontSize;
            string name = new string('W', 40);
            var selection = Enumerable
                .Range(1, duplicate ? 2 : 1)
                .Select(index =>
                    ContentModDefinition.Create(
                        name + index,
                        "1.0.0",
                        name,
                        TestContent.Pack.Definition
                    )
                )
                .ToArray();
            var mod = new CodeMod(selection.Last(), typeof(ContentPack).Assembly.Location);
            var approval = new CodeModApproval(CodeModApprovals.Player, mod, selection);
            _view.ShowCodeApproval(
                CodeModApprovalPrompt.Format(approval),
                TestContent.Pack.ContentRootPath
            );
            Canvas.ForceUpdateCanvases();
            text.ForceMeshUpdate();
            Assert.Greater(text.textInfo.characterCount, 0);
            Assert.IsFalse(text.isTextOverflowing);
            Assert.IsFalse(text.isTextTruncated);
            Assert.LessOrEqual(text.textBounds.size.y, text.rectTransform.rect.height);
            Assert.LessOrEqual(text.textBounds.size.x, text.rectTransform.rect.width);
            Assert.IsFalse(text.richText);
            _view.HideConfirm();
            Assert.AreEqual(originalSize, text.fontSize);
        }

        [Test]
        public void ModsPage_FiveEnabledMods_FitsWithoutScrolling()
        {
            _view.Render(
                CreateRenderDataForTab(
                    OptionsMenuTab.Mods,
                    mods: Enumerable
                        .Range(1, 5)
                        .Select(index => new OptionsModRow(
                            $"mod-{index}",
                            "1.0",
                            $"Mod {index}",
                            loadOrder: index
                        ))
                        .ToArray()
                )
            );

            ScrollAreaView list = GetField<ScrollAreaView>("_modsScrollArea");
            Assert.That(list.ContentRoot.rect.height, Is.EqualTo(list.ViewportHeight));
        }

        [Test]
        public void ModsPage_ManyMods_RendersEveryMod()
        {
            OptionsModRow[] mods = Enumerable
                .Range(1, 12)
                .Select(index => new OptionsModRow($"mod-{index}", "1.0.0", $"Mod {index}"))
                .ToArray();

            _view.Render(CreateRenderDataForTab(OptionsMenuTab.Mods, mods: mods));

            List<OptionsToggleRowView> rows = GetField<List<OptionsToggleRowView>>("_modRows");
            Assert.AreEqual(12, rows.Count);
            Assert.IsTrue(rows[11].gameObject.activeSelf);
            Assert.AreEqual(
                "Mod 12",
                GetPrivateField<TextMeshProUGUI>(rows[11], "_labelTextField").text
            );
        }

        [TestCase(OptionsMenuTab.Controls, "RESET TAB")]
        [TestCase(OptionsMenuTab.Gameplay, "APPLY DEFAULTS")]
        [TestCase(OptionsMenuTab.Graphics, "APPLY DEFAULTS")]
        [TestCase(OptionsMenuTab.UserInterface, "APPLY DEFAULTS")]
        [TestCase(OptionsMenuTab.Audio, "APPLY DEFAULTS")]
        public void Render_SettingsPage_DescribesResetScope(OptionsMenuTab tab, string expected)
        {
            _view.Render(CreateRenderDataForTab(tab));

            Assert.AreEqual(
                expected,
                GetField<Button>("_defaultsButton").GetComponentInChildren<TextMeshProUGUI>().text
            );
        }

        [Test]
        public void DisplaySteppers_Click_RaiseSemanticRequests()
        {
            int resolutionDelta = 0;
            int fullScreenDelta = 0;
            _view.ResolutionStepRequested += delta => resolutionDelta = delta;
            _view.FullScreenStepRequested += delta => fullScreenDelta = delta;

            GetField<Button>("_resolutionNextButton").onClick.Invoke();
            GetField<Button>("_fullScreenPrevButton").onClick.Invoke();

            Assert.AreEqual(1, resolutionDelta);
            Assert.AreEqual(-1, fullScreenDelta);
        }

        /// <summary>
        /// Covers the whole selector badge with adjacent previous and next hit areas.
        /// </summary>
        /// <param name="previousField">The serialized previous button reference.</param>
        /// <param name="nextField">The serialized next button reference.</param>
        /// <param name="badgeName">The selector's badge object name.</param>
        [TestCase("_resolutionPrevButton", "_resolutionNextButton", "ResolutionBadge")]
        [TestCase("_fullScreenPrevButton", "_fullScreenNextButton", "DisplayBadge")]
        public void DisplaySteppers_Awake_ExpandAcrossCompleteValueBadge(
            string previousField,
            string nextField,
            string badgeName
        )
        {
            RectTransform previous = GetField<Button>(previousField).transform as RectTransform;
            RectTransform next = GetField<Button>(nextField).transform as RectTransform;
            RectInt previousBounds = UILayout.GetSourceRect(previous);
            RectInt nextBounds = UILayout.GetSourceRect(next);
            RectInt badgeBounds = UILayout.GetSourceRect(
                previous.parent.Find(badgeName) as RectTransform
            );

            Assert.AreEqual(badgeBounds.x, previousBounds.x);
            Assert.AreEqual(previousBounds.xMax, nextBounds.x);
            Assert.AreEqual(badgeBounds.xMax, nextBounds.xMax);
            Assert.AreEqual(badgeBounds.height, previousBounds.height);
            Assert.AreEqual(badgeBounds.height, nextBounds.height);
        }

        [Test]
        public void SaveList_OverlongStoredName_TruncatesWithoutRewritingDomainData()
        {
            string storedName = new string('N', SaveGameManager.MaxDisplayNameLength + 10);
            OptionsSaveSlot savedGame = new OptionsSaveSlot(
                storedName,
                "Today",
                null,
                false,
                "test_save"
            );

            _view.Render(CreateRenderData(savedGame));

            TextMeshProUGUI renderedName = _root
                .GetComponentsInChildren<TextMeshProUGUI>(true)
                .Single(text => text.name == "SlotName0");
            Assert.AreEqual(storedName, renderedName.text);
            Assert.AreEqual(TextWrappingModes.NoWrap, renderedName.textWrappingMode);
            Assert.AreEqual(TextOverflowModes.Truncate, renderedName.overflowMode);
            float renderedLineHeight =
                renderedName.font.faceInfo.lineHeight
                * renderedName.fontSize
                / renderedName.font.faceInfo.pointSize;
            Assert.GreaterOrEqual(renderedName.rectTransform.rect.height, renderedLineHeight);
        }

        [Test]
        public void SaveList_GameDetails_RendersOrderedMetadata()
        {
            OptionsSaveSlot savedGame = new OptionsSaveSlot(
                "Test Save",
                "Today",
                null,
                false,
                "test_save",
                "Hard",
                42
            );

            _view.Render(CreateRenderData(savedGame));

            TextMeshProUGUI metadata = _root
                .GetComponentsInChildren<TextMeshProUGUI>(true)
                .Single(text => text.name == "SlotMetadata0");
            Assert.AreEqual("Hard • Turn 42", metadata.text);
            Assert.AreEqual(FontStyles.Bold, metadata.fontStyle);
        }

        [Test]
        public void SaveList_MissingGameDetails_RendersNoMetadata()
        {
            OptionsSaveSlot savedGame = new OptionsSaveSlot(
                "Legacy Save",
                "Today",
                null,
                false,
                "legacy_save"
            );

            _view.Render(CreateRenderData(savedGame));

            TextMeshProUGUI metadata = _root
                .GetComponentsInChildren<TextMeshProUGUI>(true)
                .Single(text => text.name == "SlotMetadata0");
            Assert.IsEmpty(metadata.text);
        }

        [Test]
        public void SaveList_Date_RightAlignsTimestamp()
        {
            OptionsSaveSlot savedGame = new OptionsSaveSlot(
                "Test Save",
                "Today",
                null,
                false,
                "test_save",
                "Hard",
                42
            );

            _view.Render(CreateRenderData(savedGame));

            TextMeshProUGUI date = _root
                .GetComponentsInChildren<TextMeshProUGUI>(true)
                .Single(text => text.name == "SlotDate0");
            Assert.AreEqual(TextAlignmentOptions.TopRight, date.alignment);
        }

        [Test]
        public void SaveList_LongName_LabelEndsBeforeDeleteControl()
        {
            OptionsSaveSlot savedGame = new OptionsSaveSlot(
                new string('N', SaveGameManager.MaxDisplayNameLength),
                "Today",
                null,
                false,
                "test_save"
            );

            _view.Render(CreateRenderData(savedGame));

            RectInt nameRect = UILayout.GetSourceRect(
                _root
                    .GetComponentsInChildren<TextMeshProUGUI>(true)
                    .Single(text => text.name == "SlotName0")
                    .rectTransform
            );
            RectInt deleteRect = UILayout.GetSourceRect(
                (RectTransform)
                    _root
                        .GetComponentsInChildren<Button>(true)
                        .Single(button => button.name == "SlotDelete0")
                        .transform
            );
            Assert.Less(nameRect.xMax, deleteRect.xMin);
        }

        [Test]
        public void Render_UnrelatedRefresh_PreservesSaveEditorSelection()
        {
            EventSystem previous = EventSystem.current;
            GameObject events = new GameObject(
                "Options selection test",
                typeof(EditModeEventSystem)
            );
            EditModeEventSystem eventSystem = events.GetComponent<EditModeEventSystem>();
            try
            {
                eventSystem.Activate();
                EventSystem.current = eventSystem;
                OptionsMenuRenderData data = CreateRenderData(
                    new OptionsSaveSlot("Create New Save", string.Empty, null, true, null)
                );
                _view.Render(data);
                _root
                    .GetComponentsInChildren<Button>(true)
                    .Single(button => button.name == "SlotRow0")
                    .onClick.Invoke();
                TMP_InputField field = _saveListView.GetComponentInChildren<TMP_InputField>(true);
                field.text = "Campaign draft";
                eventSystem.SetSelectedGameObject(field.gameObject);

                _view.Render(data);

                Assert.AreSame(field.gameObject, eventSystem.currentSelectedGameObject);
                Assert.AreEqual("Campaign draft", field.text);
            }
            finally
            {
                eventSystem.Deactivate();
                UnityEngine.Object.DestroyImmediate(events);
                if (previous != null)
                    EventSystem.current = previous;
            }
        }

        [Test]
        public void SaveList_Renaming_HidesStaticNameUntilEditingCloses()
        {
            OptionsSaveSlot savedGame = new OptionsSaveSlot(
                "Test Save",
                "Today",
                null,
                false,
                "test_save"
            );
            OptionsMenuRenderData data = CreateRenderData(savedGame);
            _view.Render(data);
            TextMeshProUGUI renderedName = _root
                .GetComponentsInChildren<TextMeshProUGUI>(true)
                .Single(text => text.name == "SlotName0");

            Button rowButton = _root
                .GetComponentsInChildren<Image>(true)
                .Single(image => image.name == "SlotRow0")
                .GetComponent<Button>();
            rowButton.onClick.Invoke();
            rowButton.onClick.Invoke();
            _view.Render(data);

            Assert.IsFalse(renderedName.gameObject.activeSelf);

            _saveListView.CancelRename();

            Assert.IsTrue(renderedName.gameObject.activeSelf);
        }

        [Test]
        public void SaveList_AfterRowCountGrows_ReactivatesFactionIcon()
        {
            Texture2D factionIcon = new Texture2D(16, 16);
            try
            {
                OptionsSaveSlot createNew = new OptionsSaveSlot(
                    "Create New Save",
                    string.Empty,
                    null,
                    true,
                    null
                );
                OptionsSaveSlot savedGame = new OptionsSaveSlot(
                    "Test Save",
                    "Today",
                    factionIcon,
                    false,
                    "test_save"
                );

                _view.Render(CreateRenderData(createNew, savedGame));
                _view.Render(CreateRenderData(createNew));
                _view.Render(CreateRenderData(createNew, savedGame));

                RawImage renderedIcon = _root
                    .GetComponentsInChildren<RawImage>(true)
                    .Single(image => image.name == "SlotIcon1");
                Assert.IsTrue(renderedIcon.gameObject.activeSelf);
                Assert.IsTrue(renderedIcon.enabled);
                Assert.AreSame(factionIcon, renderedIcon.texture);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(factionIcon);
            }
        }

        [Test]
        public void Render_MainMenuHost_ShowsMainMenuAndQuitActions()
        {
            OptionsMenuRenderData data = new OptionsMenuRenderData(
                0,
                0,
                OptionsMenuTab.Graphics,
                string.Empty,
                string.Empty,
                new Dictionary<UserTacticalOption, bool>(),
                Array.Empty<float>(),
                Array.Empty<OptionsBindingRow>(),
                Array.Empty<OptionsSaveSlot>(),
                -1,
                false,
                false,
                -1,
                false
            );

            _view.Render(data);

            Button backToGame = GetField<Button>("_backToGameButton");
            Button mainMenu = GetField<Button>("_mainMenuButton");
            Button quit = GetField<Button>("_quitButton");
            Assert.IsFalse(backToGame.gameObject.activeSelf);
            Assert.IsTrue(mainMenu.gameObject.activeSelf);
            Assert.IsTrue(quit.gameObject.activeSelf);
        }

        [Test]
        public void Controls_SearchText_LeavesRoomForClearAndReusesTheRightResetButton()
        {
            OptionsBindingRow[] bindings =
            {
                new("Strategy", "Pause", "Space"),
                new("Strategy", "Messages", "J", customized: true),
            };
            _view.Render(CreateRenderDataForTab(OptionsMenuTab.Controls, bindings: bindings));
            var search = _view.Controls.GetComponentInChildren<TMP_InputField>(true);
            var clear = FindControlsButton("ClearSearch");
            var restore = FindControlsButton("BindingRestore0");
            Assert.IsFalse(clear.gameObject.activeSelf);
            Assert.IsFalse(restore.gameObject.activeSelf);
            search.text = "messages";
            Canvas.ForceUpdateCanvases();
            Assert.IsTrue(restore.gameObject.activeInHierarchy);
            Assert.IsTrue(clear.gameObject.activeInHierarchy);
            var viewportCorners = new Vector3[4];
            search.textViewport.GetWorldCorners(viewportCorners);
            var clearCorners = new Vector3[4];
            ((RectTransform)clear.transform).GetWorldCorners(clearCorners);
            Assert.LessOrEqual(viewportCorners[2].x, clearCorners[0].x);
            clear.onClick.Invoke();
            Assert.IsEmpty(search.text);
            Assert.IsFalse(restore.gameObject.activeSelf);
        }

        [Test]
        public void Controls_SearchAcrossTabs_RebindsOriginalRowAndClearsOnTabChange()
        {
            OptionsBindingRow[] bindings =
            {
                new("Global", "Quick Save", "F4", section: null),
                new("Strategy", "Pause", "Space"),
                new("Tactical", "Follow Gold Group", "F12"),
            };
            int requested = -1;
            _view.Controls.RebindRequested += (index, _) => requested = index;
            _view.Render(CreateRenderDataForTab(OptionsMenuTab.Controls, bindings: bindings));
            var search = _view.Controls.GetComponentInChildren<TMP_InputField>(true);
            search.text = "gold";
            FindControlsButton("BindingPrimaryBadge0").onClick.Invoke();
            Assert.AreEqual(2, requested);
            search.text = "f4";
            FindControlsButton("BindingPrimaryBadge0").onClick.Invoke();
            Assert.AreEqual(0, requested);
            search.text = "no match";
            Assert.IsTrue(
                _view
                    .Controls.GetComponentsInChildren<TextMeshProUGUI>()
                    .Any(field => field.name == "NoShortcuts")
            );
            FindControlsButton("StrategyControlsTab").onClick.Invoke();
            Assert.IsEmpty(search.text);
            FindControlsButton("BindingPrimaryBadge0").onClick.Invoke();
            Assert.AreEqual(1, requested);
        }

        [Test]
        public void Controls_SwitchScopes_ReusesRowsForTheSelectedBindingMap()
        {
            int requestedRow = -1;
            _view.Controls.RebindRequested += (row, _) => requestedRow = row;
            OptionsMenuRenderData data = new OptionsMenuRenderData(
                0,
                0,
                OptionsMenuTab.Controls,
                string.Empty,
                string.Empty,
                new Dictionary<UserTacticalOption, bool>(),
                Array.Empty<float>(),
                new[]
                {
                    new OptionsBindingRow("Global", "Quick Save", "F4"),
                    new OptionsBindingRow("Strategy", "Show Troopers", "N"),
                    new OptionsBindingRow("Tactical", "Zoom In", "="),
                },
                Array.Empty<OptionsSaveSlot>(),
                -1,
                true,
                true,
                -1,
                false
            );

            _view.Render(data);
            Button badge = FindControlsButton("BindingPrimaryBadge0");
            badge.onClick.Invoke();
            Assert.AreEqual(1, requestedRow);

            FindControlsButton("SpaceCombatControlsTab").onClick.Invoke();
            badge.onClick.Invoke();
            Assert.AreEqual(2, requestedRow);
            FindControlsButton("GeneralControlsTab").onClick.Invoke();
            badge.onClick.Invoke();
            Assert.AreEqual(0, requestedRow);

            int restoreRow = -1;
            _view.Controls.BindingRestoreRequested += row => restoreRow = row;
            FindControlsButton("BindingRestore0").onClick.Invoke();
            Assert.AreEqual(0, restoreRow);
        }

        [Test]
        public void Controls_OpenedInBattle_KeepsCameraAndBindingsInOneScrollArea()
        {
            OptionsBindingRow[] bindings = Enumerable
                .Range(0, 14)
                .Select(index => new OptionsBindingRow("Tactical", $"Action {index}", "A"))
                .ToArray();
            _view.Render(
                CreateRenderDataForTab(
                    OptionsMenuTab.Controls,
                    bindings: bindings,
                    inTacticalCombat: true
                )
            );
            ScrollAreaView scroll = _view.Controls.GetComponentInChildren<ScrollAreaView>(true);
            RectTransform camera = (RectTransform)scroll.ContentRoot.Find("CameraSettings");
            Assert.IsTrue(camera.gameObject.activeInHierarchy);
            Assert.IsTrue(FindControlsButton("BindingPrimaryBadge0").gameObject.activeInHierarchy);
            Assert.AreEqual("Tactical", _view.Controls.ActiveMap);
            Assert.IsTrue(
                FindControlsButton("SpaceCombatControlsTab")
                    .transform.Find("Underline")
                    .gameObject.activeInHierarchy
            );

            CameraInversionSetting? requested = null;
            _view.Controls.CameraInversionRequested += setting => requested = setting;
            camera.Find("CameraInversion1").GetComponentInChildren<Button>().onClick.Invoke();
            Assert.AreEqual(CameraInversionSetting.OrbitY, requested);

            var header = (RectTransform)scroll.ContentRoot.Find("KeyBindingsHeader");
            Assert.AreEqual(camera.rect.height, -header.anchoredPosition.y, 0.01f);
            scroll.AlignContentTop(camera.rect.height);
            Assert.AreEqual(camera.rect.height, scroll.ContentRoot.anchoredPosition.y, 0.01f);
            Assert.IsTrue(camera.gameObject.activeInHierarchy);

            var search = _view.Controls.GetComponentInChildren<TMP_InputField>(true);
            search.text = "Action";
            Assert.IsFalse(camera.gameObject.activeInHierarchy);
            Assert.AreEqual(0f, header.anchoredPosition.y, 0.01f);
            search.text = string.Empty;
            Assert.IsTrue(camera.gameObject.activeInHierarchy);
            Assert.AreEqual(camera.rect.height, -header.anchoredPosition.y, 0.01f);
        }

        /// <summary>
        /// Finds an authored or rendered Controls button.
        /// </summary>
        /// <param name="name">The button object's name.</param>
        /// <returns>The matching button.</returns>
        private Button FindControlsButton(string name) =>
            _view
                .Controls.GetComponentsInChildren<Button>(true)
                .Single(button => button.name == name);

        private sealed class EditModeEventSystem : EventSystem
        {
            /// <summary>
            /// Registers this test event system while outside the player loop.
            /// </summary>
            public void Activate() => base.OnEnable();

            /// <summary>
            /// Releases this test event system before destroying its owner.
            /// </summary>
            public void Deactivate() => base.OnDisable();
        }

        /// <summary>
        /// Verifies every visible glyph remains inside its text field.
        /// </summary>
        /// <param name="field">The rendered text field.</param>
        private static void AssertRenderedTextWithinRect(TextMeshProUGUI field)
        {
            Assert.IsTrue(field.enableAutoSizing, field.name);
            Assert.AreEqual(TextWrappingModes.NoWrap, field.textWrappingMode, field.name);
            Assert.AreEqual(TextOverflowModes.Truncate, field.overflowMode, field.name);

            field.ForceMeshUpdate();
            Assert.IsFalse(field.isTextOverflowing, field.name);
            Assert.That(field.fontSize, Is.InRange(8f, 10f), field.name);
            Rect bounds = field.rectTransform.rect;
            foreach (TMP_CharacterInfo character in field.textInfo.characterInfo)
            {
                if (!character.isVisible)
                    continue;

                Assert.GreaterOrEqual(character.bottomLeft.x, bounds.xMin, field.name);
                Assert.LessOrEqual(character.topRight.x, bounds.xMax, field.name);
            }
        }

        /// <summary>
        /// Reads a private authored reference from the view under test.
        /// </summary>
        /// <param name="fieldName">The field name.</param>
        /// <typeparam name="T">The t type.</typeparam>
        /// <returns>The requested field.</returns>
        private T GetField<T>(string fieldName)
        {
            return (T)
                typeof(OptionsMenuView)
                    .GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic)
                    .GetValue(_view);
        }

        /// <summary>
        /// Gets private field.
        /// </summary>
        /// <param name="target">The target.</param>
        /// <param name="fieldName">The field name.</param>
        /// <typeparam name="T">The t type.</typeparam>
        /// <returns>The requested private field.</returns>
        private static T GetPrivateField<T>(object target, string fieldName)
        {
            return (T)
                target
                    .GetType()
                    .GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic)
                    .GetValue(target);
        }

        /// <summary>
        /// Calculates the vertical space separating two top-anchored rows.
        /// </summary>
        /// <param name="upper">The upper row.</param>
        /// <param name="lower">The lower row.</param>
        /// <returns>The vertical gap between the rows.</returns>
        private static float GetVerticalGap(RectTransform upper, RectTransform lower)
        {
            return upper.anchoredPosition.y - lower.anchoredPosition.y - upper.rect.height;
        }

        /// <summary>
        /// Sets field.
        /// </summary>
        /// <param name="target">The target.</param>
        /// <param name="fieldName">The field name.</param>
        /// <param name="value">The value.</param>
        private static void SetField(object target, string fieldName, object value)
        {
            target
                .GetType()
                .GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(target, value);
        }

        /// <summary>
        /// Creates minimal render state for save-list presentation tests.
        /// </summary>
        /// <param name="saveSlots">The save slots.</param>
        /// <returns>The created render data.</returns>
        private static OptionsMenuRenderData CreateRenderData(params OptionsSaveSlot[] saveSlots)
        {
            return CreateRenderDataForTab(OptionsMenuTab.SaveLoad, saveSlots);
        }

        /// <summary>
        /// Creates minimal render state for a selected Options menu page.
        /// </summary>
        /// <param name="activeTab">The active tab.</param>
        /// <param name="saveSlots">The save slots.</param>
        /// <param name="bindings">The bindings.</param>
        /// <param name="mods">The mods.</param>
        /// <param name="contentPackLabel">The content pack label.</param>
        /// <param name="showModsTab">Whether the Mods tab is visible.</param>
        /// <param name="idleBarLocation">The selected idle-bar corner.</param>
        /// <param name="gameLaunchSpeed">The selected galaxy-view launch speed.</param>
        /// <param name="statusMessage">The settings action result.</param>
        /// <param name="statusIsError">Whether the result represents an error.</param>
        /// <param name="inTacticalCombat">Whether a battle owns the Options window.</param>
        /// <param name="gameplayStates">Gameplay option values to render.</param>
        /// <returns>The created render data for tab.</returns>
        private static OptionsMenuRenderData CreateRenderDataForTab(
            OptionsMenuTab activeTab,
            OptionsSaveSlot[] saveSlots = null,
            OptionsBindingRow[] bindings = null,
            OptionsModRow[] mods = null,
            string contentPackLabel = "",
            bool showModsTab = true,
            IdleBarLocation idleBarLocation = IdleBarLocation.TopRight,
            GameLaunchSpeed gameLaunchSpeed = GameLaunchSpeed.Unchanged,
            string statusMessage = "",
            bool statusIsError = false,
            bool inTacticalCombat = false,
            Dictionary<UserGameplayOption, bool> gameplayStates = null
        )
        {
            return new OptionsMenuRenderData(
                0,
                0,
                activeTab,
                string.Empty,
                string.Empty,
                new Dictionary<UserTacticalOption, bool>(),
                Array.Empty<float>(),
                bindings ?? Array.Empty<OptionsBindingRow>(),
                saveSlots ?? Array.Empty<OptionsSaveSlot>(),
                -1,
                true,
                true,
                -1,
                false,
                gameplayStates: gameplayStates,
                idleBarLocation: idleBarLocation,
                gameLaunchSpeed: gameLaunchSpeed,
                mods: mods,
                contentPackLabel: contentPackLabel,
                showModsTab: showModsTab,
                statusMessage: statusMessage,
                statusIsError: statusIsError,
                inTacticalCombat: inTacticalCombat
            );
        }
    }
}
