using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using System.Xml.Schema;
using NUnit.Framework;
using Rebellion.SceneGraph;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace Rebellion.Tests.ContentEditor.UI
{
    public abstract class ContentEditorViewTestBase
    {
        protected ContentPackEditorProject project;
        protected ContentAssets assets;
        protected ContentPackEditorView view;
        protected ContentPackEditorWorkspaceController workspace;
        protected string folder;

        /// <summary>
        /// Releases the textures and sprites loaded by this fixture.
        /// </summary>
        [OneTimeTearDown]
        public void ReleaseFixtureAssets()
        {
            assets?.Dispose();
        }

        /// <summary>
        /// Opens a fixture-owned pack copy in the generated workspace.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            string contentRoot = TestContent.Pack.ContentRootPath;
            ContentPackDefinition source = TestContent.Pack.Definition;
            folder = Path.Combine(
                Path.GetTempPath(),
                "content-editor-ui-" + Guid.NewGuid().ToString("N")
            );
            project = CreateProject(folder);
            assets ??= new ContentAssets(TestContent.Pack.FileResolver);
            view = UIComponentTestHelper.InstantiatePrefabComponent<ContentPackEditorView>(
                "Assets/Prefabs/UI/ContentPackEditor/ContentPackEditorRoot.prefab"
            );
            Canvas canvas = view.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            ((RectTransform)view.transform).sizeDelta = new Vector2(1600, 900);
            Canvas.ForceUpdateCanvases();
            workspace = new ContentPackEditorWorkspaceController(view);
            view.ApplySettings(new ContentEditorSettings { AdvancedEditing = true });
            view.Initialize(new[] { source }, contentRoot);
            workspace.RenderProject(project, assets);
        }

        /// <summary>
        /// Releases the workspace and removes the fixture-owned copy.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            workspace?.Dispose();
            if (view != null)
                UnityEngine.Object.DestroyImmediate(view.gameObject);
            if (Directory.Exists(folder))
                Directory.Delete(folder, true);
        }

        /// <summary>
        /// Supplies the small editable inputs for ordinary view checks.
        /// </summary>
        /// <param name="destination">The fixture-owned working directory.</param>
        /// <returns>The independent working project.</returns>
        protected virtual ContentPackEditorProject CreateProject(string destination)
        {
            return ContentEditorTestData.CreateProject(destination, TestContent.Pack);
        }

        /// <summary>
        /// Opens a complete listing that can advance through all publishing steps.
        /// </summary>
        /// <returns>The visible dialog.</returns>
        protected ContentEditorPublishingView OpenPublishingDraft()
        {
            var publishing = view.Publishing;
            string path = Path.Combine(folder, "icon.png");
            var icon = new Texture2D(256, 256);
            try
            {
                File.WriteAllBytes(path, icon.EncodeToPNG());
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(icon);
            }
            publishing.Show(
                project,
                new ContentEditorPublishingSettings
                {
                    TeamName = "Original",
                    PackageName = "Example",
                    Description = "A mod",
                    Readme = "# Example",
                    IconPath = path,
                }
            );
            publishing.SetIcon(path, File.ReadAllBytes(path));
            return publishing;
        }

        /// <summary>
        /// Advances a connected publishing draft to the team selection step.
        /// </summary>
        /// <returns>The team dropdown on the review page.</returns>
        protected TMP_Dropdown OpenPublishingTeamPicker()
        {
            var publishing = OpenPublishingDraft();
            publishing.RenderConnection(new[] { "Original", "Second" });
            publishing.CloseRequested += publishing.Hide;
            publishing
                .GetComponentsInChildren<Button>()
                .Single(button => button.name == "ReviewStep")
                .onClick.Invoke();
            return publishing
                .GetComponentsInChildren<TMP_Dropdown>()
                .Single(item => item.name == "PublishingTeam");
        }

        /// <summary>
        /// Opens Browse with a project still loaded in the background.
        /// </summary>
        /// <returns>The package search field.</returns>
        protected TMP_InputField OpenBrowseSearch()
        {
            view.SetWorkspaceNavigation(ContentEditorPage.Browse);
            view.ModManager.Show();
            view.ModManager.RenderRows(Array.Empty<ContentEditorModEntry>(), false, 0, true);
            return ManagerControl<TMP_InputField>("SearchPackages");
        }

        /// <summary>
        /// Finds a named control in the authored package manager.
        /// </summary>
        /// <typeparam name="T">The expected control type.</typeparam>
        /// <param name="name">The authored object name.</param>
        /// <param name="includeInactive">Whether to include hidden controls.</param>
        /// <returns>The one matching control.</returns>
        protected T ManagerControl<T>(string name, bool includeInactive = false)
            where T : Component =>
            view
                .ModManager.GetComponentsInChildren<T>(includeInactive)
                .Single(control => control.name == name);

        /// <summary>
        /// Presents installed releases on the library page or in its details panel.
        /// </summary>
        /// <param name="details">Whether to open package details.</param>
        /// <param name="versions">Releases in display order.</param>
        protected void RenderLibraryChoices(bool details, params string[] versions)
        {
            var manager = view.ModManager;
            if (!manager.IsOpen)
            {
                manager.Show();
                manager.RenderRows(Array.Empty<ContentEditorModEntry>(), true, 0, true);
                if (details)
                    manager.SelectPackage("fleet");
            }
            var packs = versions
                .Select(version => new ContentPackDefinition
                {
                    ID = "fleet",
                    DisplayName = "Fleet",
                    Version = version,
                })
                .ToArray();
            manager.RenderActivePacks(packs, "fleet");
            if (!details)
                return;
            manager.RenderDetails(
                new ContentEditorModEntry(null, null, includedPack: packs[0]),
                "Installed",
                "",
                "",
                "",
                versions.ToList(),
                0,
                "",
                false,
                "Set as default",
                true,
                false,
                false
            );
        }

        /// <summary>
        /// Delivers a test image drop with the given object under the pointer.
        /// </summary>
        /// <param name="target">The object returned by the test raycaster.</param>
        /// <param name="import">The callback for an image field import.</param>
        /// <returns>Whether the view handled the drop.</returns>
        protected bool DropImageOn(GameObject target, Action<ContentPackEditorField, string> import)
        {
            EventSystem previous = EventSystem.current;
            var events = new GameObject("Artwork drop events", typeof(EditModeEventSystem));
            try
            {
                events.AddComponent<ArtworkDropRaycaster>().Target = target;
                EventSystem.current = events.GetComponent<EventSystem>();
                return view.TryImportDroppedImage(Vector2.zero, new[] { "dropped.png" }, import);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(events);
                if (previous != null)
                    EventSystem.current = previous;
            }
        }

        /// <summary>
        /// Adds a unit directly through the visible category menu.
        /// </summary>
        /// <param name="roster">A catalog identifying the unit category.</param>
        protected void ChooseUnitCategory(ContentPackEditorCatalog roster)
        {
            view.GetComponentsInChildren<Button>()
                .Single(button => button.name == "AddUnit")
                .onClick.Invoke();
            ContextMenuCommandView category = view.GetComponentsInChildren<ContextMenuCommandView>()
                .Single(command =>
                    command
                        .GetComponentsInChildren<TMP_Text>()
                        .Any(label => label.text == roster.ItemName)
                );
            PointerEventData click = new PointerEventData(EventSystem.current)
            {
                button = PointerEventData.InputButton.Left,
            };
            category.OnPointerClick(click);
        }

        /// <summary>
        /// Selects a named entry through its visible tree row.
        /// </summary>
        /// <param name="record">The entry to select.</param>
        protected void SelectRecord(ContentPackEditorRecord record)
        {
            TMP_InputField search = view.GetComponentsInChildren<TMP_InputField>(true)
                .Single(input => input.name == "Search");
            search.SetTextWithoutNotify(record.ID);
            search.onValueChanged.Invoke(record.ID);
            ContentEditorRecordRowView row =
                view.GetComponentsInChildren<ContentEditorRecordRowView>()
                    .Single(item =>
                        item.Node?.Record?.Element == record.Element
                        && (record.Kind != "GameConfig" || item.Node.Key.Contains("#rules/"))
                    );
            row.OnPointerDown(
                new PointerEventData(EventSystem.current)
                {
                    button = PointerEventData.InputButton.Left,
                }
            );
        }

        /// <summary>
        /// Selects one logical page through its visible navigation row.
        /// </summary>
        /// <param name="node">The page to select.</param>
        protected void SelectPage(ContentEditorTreeNode node)
        {
            TMP_InputField search = view.GetComponentsInChildren<TMP_InputField>(true)
                .Single(input => input.name == "Search");
            search.SetTextWithoutNotify(node.Caption);
            search.onValueChanged.Invoke(node.Caption);
            ContentEditorRecordRowView[] matches =
                view.GetComponentsInChildren<ContentEditorRecordRowView>()
                    .Where(item => item.Node?.Key == node.Key)
                    .ToArray();
            Assert.AreEqual(1, matches.Length, node.Key);
            ContentEditorRecordRowView row = matches.Single();
            row.OnPointerDown(
                new PointerEventData(EventSystem.current)
                {
                    button = PointerEventData.InputButton.Left,
                }
            );
        }

        /// <summary>
        /// Finds the visible diplomacy control in the dedicated officer form.
        /// </summary>
        /// <returns>The shared text input.</returns>
        protected TMP_InputField SkillInput()
        {
            return view.GetComponentsInChildren<ContentEditorFieldView>()
                .Single(field => field.name == "DiplomacyField")
                .GetComponentInChildren<TMP_InputField>(true);
        }

        /// <summary>
        /// Opens shared detection rules through their visible navigation row.
        /// </summary>
        /// <returns>The current editable probability grid.</returns>
        protected ContentEditorNumericGrid SelectSharedMissionRules()
        {
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            navigation.SetExpanded(true);
            ContentEditorTreeNode page = navigation
                .GetRows(string.Empty)
                .Single(node => node.Caption == "Shared mission rules");
            SelectPage(page);
            return new ContentEditorNumericGrid(page.Fields);
        }

        /// <summary>
        /// Finds a visible shared input by its probability-table coordinates.
        /// </summary>
        /// <param name="score">The row threshold.</param>
        /// <param name="column">The probability column.</param>
        /// <returns>The editable input.</returns>
        protected TMP_InputField ProbabilityInput(int score, int column) =>
            view.GetComponentsInChildren<ContentEditorFieldView>()
                .Single(field => field.name == "Probability" + column + "Score" + score + "Field")
                .GetComponentInChildren<TMP_InputField>();

        /// <summary>
        /// Reads the authored value directly from the project's current rules document.
        /// </summary>
        /// <param name="score">The success-table threshold.</param>
        /// <returns>The serialized value, or empty when no entry exists.</returns>
        protected string ProbabilityValue(int score) =>
            project
                .GetCatalogs()
                .Single(catalog => catalog.Name == "Rules")
                .Records.Single()
                .Element.Element("ProbabilityTables")
                .Element("Mission")
                .Element("Foil")
                .Elements("Entry")
                .SingleOrDefault(entry =>
                    entry.Element("Key").Value == score.ToString(CultureInfo.InvariantCulture)
                )
                ?.Element("Value")
                ?.Value
            ?? string.Empty;

        [ExecuteAlways]
        protected sealed class EditModeEventSystem : EventSystem { }

        [ExecuteAlways]
        private sealed class ArtworkDropRaycaster : BaseRaycaster
        {
            internal GameObject Target { get; set; }
            public override Camera eventCamera => null;
            public override int sortOrderPriority => int.MaxValue;

            /// <summary>
            /// Reports the fixture's target as the pointer hit.
            /// </summary>
            /// <param name="pointer">The drop's pointer event.</param>
            /// <param name="hits">The results consumed by the editor view.</param>
            public override void Raycast(PointerEventData pointer, List<RaycastResult> hits) =>
                hits.Add(new RaycastResult { gameObject = Target, module = this });
        }
    }
}
