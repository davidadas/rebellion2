using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Rebellion.Tests.ContentEditor.UI
{
    [TestFixture]
    [Category("RequiresMedia")]
    public sealed class ContentEditorPackDialogViewTests
    {
        private string folder;
        private ContentPackEditorProject project;
        private ContentEditorPackDialogView view;
        private GameObject canvas;

        /// <summary>
        /// Opens only the creation dialog over a small independent project.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            folder = Path.Combine(
                Path.GetTempPath(),
                "editor-dialog-" + Guid.NewGuid().ToString("N")
            );
            project = ContentEditorTestData.CreateProject(folder, TestContent.Pack);
            canvas = new GameObject("Dialog test", typeof(RectTransform), typeof(Canvas));
            canvas.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
            ((RectTransform)canvas.transform).sizeDelta = new Vector2(1600, 900);
            view = UIComponentTestHelper.InstantiatePrefabComponent<ContentEditorPackDialogView>(
                "Assets/Prefabs/UI/ContentPackEditor/ContentPackEditorRoot.prefab"
            );
            view.transform.SetParent(canvas.transform, false);
            view.Initialize(new[] { TestContent.Pack.Definition }, project.ContentRootPath);
        }

        /// <summary>
        /// Releases the isolated dialog and authored test files.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            UnityEngine.Object.DestroyImmediate(canvas);
            Directory.Delete(folder, true);
        }

        [Test]
        public void Show_LongError_KeepsTheCompleteMessageAboveItsActions()
        {
            StartProject("Campaign");
            ContentEditorPackDialogView dialog =
                view.GetComponentInChildren<ContentEditorPackDialogView>();
            string message = string.Join(
                " ",
                Enumerable.Repeat("Choose another destination for this content pack.", 10)
            );

            dialog.ShowError(message);

            TMP_Text error = dialog
                .GetComponentsInChildren<TMP_Text>()
                .Single(text => text.name == "Error");
            RectInt bounds = UILayout.GetSourceRect(error.rectTransform);
            RectInt confirm = UILayout.GetSourceRect(
                (RectTransform)
                    dialog
                        .GetComponentsInChildren<Button>()
                        .Single(button => button.name == "Confirm")
                        .transform
            );
            Assert.GreaterOrEqual(
                bounds.height,
                error.GetPreferredValues(message, bounds.width, 0).y
            );
            Assert.Greater(confirm.y, bounds.yMax);
        }

        [Test]
        public void Show_SelectingABasePack_UsesTheSelectedSourceWhenCreating()
        {
            view.Initialize(
                new[]
                {
                    new ContentPackDefinition { ID = "first", DisplayName = "First" },
                    new ContentPackDefinition { ID = "second", DisplayName = "Second" },
                },
                project.ContentRootPath
            );
            StartProject("Campaign");
            view.GetComponentsInChildren<TMP_InputField>()
                .Single(input => input.name == "DisplayName")
                .text = "New pack";
            view.GetComponentsInChildren<TMP_InputField>()
                .Single(input => input.name == "PackID")
                .text = "new-pack";
            MenuDropdown selector = view.GetComponentsInChildren<MenuDropdown>()
                .Single(item => item.name == "PackChoice");
            selector.value = 1;
            string chosen = null;
            view.CreateRequested += (source, _, _, _, _, _) => chosen = source.ID;
            view.GetComponentsInChildren<Button>()
                .Single(button => button.name == "Confirm")
                .onClick.Invoke();
            Assert.AreEqual("second", chosen);
            Assert.IsFalse(project.IsDirty);
        }

        [Test]
        public void ShowCompatibility_OlderRelease_KeepsTheExactPinUntilAnotherReleaseIsChosen()
        {
            string root = Path.Combine(folder, "isolated", "Content");
            var installed = TestPackFixture.Install(root);
            var original = installed.Definition;
            string mods = ContentFileResolver.ResolveModsRootPath(root);
            string path = Path.Combine(mods, "pinned");
            using var pinned = ContentPackEditorStorage.CreateInFolder(
                root,
                original.ID,
                path,
                "pinned",
                "Pinned",
                "1.0.0",
                asMod: true,
                basePackVersion: original.Version,
                clientOnly: true
            );
            string manifest = Path.Combine(path, "pack.xml");
            string before = File.ReadAllText(manifest);
            var newer = TestPackFixture.Install(Path.Combine(folder, "newer", "Content"));
            newer.Definition.Version = "2.0.0";
            ContentDefinitionSerializer.Serialize(
                Path.Combine(newer.PackRootPath, "pack.xml"),
                newer.Definition
            );
            Directory.Move(newer.PackRootPath, Path.Combine(root, "Packs", "A-Newer"));
            view.Initialize(
                ContentPackLoader.DiscoverPackReleases(root, includeInstalledReleases: true),
                root
            );
            ContentPackDefinition selected = null;
            view.ShowCompatibility(pinned, (pack, _, _) => selected = pack);
            var choice = view.GetComponentsInChildren<MenuDropdown>()
                .Single(item => item.name == "PackChoice");
            var apply = view.GetComponentsInChildren<Button>()
                .Single(button => button.name == "Confirm");

            apply.onClick.Invoke();
            Assert.That(selected.Version, Is.EqualTo(original.Version));
            using var unchanged = ContentPackEditorStorage.SaveModCompatibility(
                pinned,
                selected,
                true,
                false
            );
            Assert.That(File.ReadAllText(manifest), Is.EqualTo(before));
            choice.value = choice.options.FindIndex(option => option.text.Contains("2.0.0"));
            apply.onClick.Invoke();
            Assert.That(selected.Version, Is.EqualTo("2.0.0"));
            using var changed = ContentPackEditorStorage.SaveModCompatibility(
                unchanged,
                selected,
                true,
                false
            );
            Assert.That(changed.Mod.BasePackVersion, Is.EqualTo("2.0.0"));
        }

        [Test]
        public void Show_WindowsLocation_DisplaysTheLiteralPath()
        {
            StartProject("Campaign");
            TMP_InputField location = view.GetComponentsInChildren<TMP_InputField>()
                .Single(input => input.name == "Location");
            location.text = @"C:\new\rebellion2\Mods";
            Canvas.ForceUpdateCanvases();
            location.textComponent.ForceMeshUpdate();
            Assert.AreEqual(
                location.text,
                location.textComponent.GetParsedText().TrimEnd('\u200B')
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Show_NewUniverse_DefaultsToNoneEvenWithoutInstalledPacks(bool installed)
        {
            if (!installed)
                view.Initialize(Array.Empty<ContentPackDefinition>(), project.ContentRootPath);
            StartProject("Universe");
            var choice = view.GetComponentsInChildren<MenuDropdown>().Single();
            Assert.That(choice.options[choice.value].text, Is.EqualTo("None"));

            view.GetComponentsInChildren<TMP_InputField>()
                .Single(item => item.name == "DisplayName")
                .text = "New universe";
            string destination = null;
            view.CreateRequested += (source, _, _, _, path, _) =>
            {
                Assert.That(source, Is.Null);
                destination = path;
            };
            Click("Confirm");

            Assert.That(
                destination,
                Is.EqualTo(ContentFileResolver.ResolveProjectsRootPath(project.ContentRootPath))
            );
        }

        [TestCase(1, "first")]
        [TestCase(2, "second")]
        [TestCase(0, null)]
        public void Show_UniverseBaseChanged_SubmitsTheSelectedPack(int index, string expected)
        {
            view.Initialize(
                new[]
                {
                    new ContentPackDefinition { ID = "first", DisplayName = "First" },
                    new ContentPackDefinition { ID = "second", DisplayName = "Second" },
                },
                project.ContentRootPath
            );
            StartProject("Universe");
            var choice = view.GetComponentsInChildren<MenuDropdown>().Single();
            choice.value = 1;
            choice.value = index;
            view.GetComponentsInChildren<TMP_InputField>()
                .Single(item => item.name == "DisplayName")
                .text = "New universe";
            string selected = "no request";
            view.CreateRequested += (source, _, _, _, _, _) => selected = source?.ID;

            Click("Confirm");

            Assert.That(selected, Is.EqualTo(expected));
        }

        [TestCase("Campaign")]
        [TestCase("AddOn")]
        public void Show_LeavingIndependentUniverse_KeepsTheRequiredPack(string goal)
        {
            StartProject("Universe");
            Click("Back");
            Click(goal);

            var choice = view.GetComponentsInChildren<MenuDropdown>()
                .Single(item => item.name == "PackChoice");
            Assert.That(
                choice.options[choice.value].text,
                Does.StartWith(TestContent.Pack.Definition.DisplayName)
            );
        }

        [Test]
        public void Show_NewMod_DefaultsToProjects()
        {
            StartProject("AddOn");
            var location = view.GetComponentsInChildren<TMP_InputField>()
                .Single(input => input.name == "Location");
            Assert.That(
                location.text,
                Is.EqualTo(
                    Path.Combine(Directory.GetParent(project.ContentRootPath).FullName, "Projects")
                )
            );
        }

        [Test]
        public void SetLocation_OutsideLibrary_OffersProjectsFolderWithoutChangingSelection()
        {
            StartProject("AddOn");
            view.SetLocation(folder);

            Assert.That(
                view.GetComponentsInChildren<TMP_Text>()
                    .Any(text => text.text.Contains("won't appear in the Library")),
                Is.True
            );
            Assert.That(
                view.GetComponentsInChildren<TMP_InputField>()
                    .Single(field => field.name == "Location")
                    .text,
                Is.EqualTo(folder)
            );
        }

        [Test]
        public void SetLocation_RestoreProjectsFolder_CreatesInDefaultLocationWithDraftIntact()
        {
            StartProject("AddOn");
            view.GetComponentsInChildren<TMP_InputField>()
                .Single(field => field.name == "DisplayName")
                .text = "Fleet balance";
            view.SetLocation(folder);
            string destination = null;
            view.CreateRequested += (_, id, _, _, path, _) => destination = Path.Combine(path, id);

            Click("UseProjects");
            Click("Confirm");

            Assert.That(
                destination,
                Is.EqualTo(
                    Path.Combine(
                        ContentFileResolver.ResolveProjectsRootPath(project.ContentRootPath),
                        "fleet-balance"
                    )
                )
            );
        }

        [TestCase("Projects")]
        [TestCase("Mods")]
        public void Show_TypingLibraryRootAfterCustomLocation_ClearsNotice(string root)
        {
            StartProject("AddOn");
            view.SetLocation(folder);
            var location = view.GetComponentsInChildren<TMP_InputField>()
                .Single(field => field.name == "Location");

            location.text =
                Path.Combine(Directory.GetParent(project.ContentRootPath).FullName, root)
                + Path.DirectorySeparatorChar;

            Assert.That(
                view.GetComponentsInChildren<Button>().Any(button => button.name == "UseProjects"),
                Is.False
            );
        }

        [Test]
        public void SetLocation_SubfolderOfProjects_ShowsNoticeBelowWrappedDestination()
        {
            StartProject("AddOn");
            view.GetComponentsInChildren<TMP_InputField>()
                .Single(field => field.name == "DisplayName")
                .text = "Fleet balance";
            view.SetContentZoom(1.25f);
            view.SetLocation(
                Path.Combine(
                    ContentFileResolver.ResolveProjectsRootPath(project.ContentRootPath),
                    new string('a', 120)
                )
            );

            var notice = UILayout.GetSourceRect(
                view.GetComponentsInChildren<RectTransform>()
                    .Single(item => item.name == "LibraryNotice")
            );
            var labels = view.GetComponentsInChildren<TMP_Text>();
            var destination = UILayout.GetSourceRect(
                labels.Single(item => item.name == "PackFolder").rectTransform
            );
            var help = UILayout.GetSourceRect(
                labels.Single(item => item.name == "Help").rectTransform
            );
            Assert.That(notice.y, Is.GreaterThanOrEqualTo(destination.yMax));
            Assert.That(help.y, Is.GreaterThanOrEqualTo(notice.yMax));
        }

        [TestCase("Campaign")]
        [TestCase("Universe")]
        public void Show_LeavingAddOnWithCustomLocation_HidesLibraryNotice(string choice)
        {
            StartProject("AddOn");
            view.SetLocation(folder);
            Click("Back");
            Click(choice);

            Assert.That(
                view.GetComponentsInChildren<Button>().Any(button => button.name == "UseProjects"),
                Is.False
            );
        }

        [Test]
        public void Show_EnteringAName_GeneratesThePackFolderUnderMods()
        {
            StartProject("Campaign");
            TMP_InputField name = view.GetComponentsInChildren<TMP_InputField>()
                .Single(input => input.name == "DisplayName");
            name.text = "My New Pack!";
            TMP_InputField id = view.GetComponentsInChildren<TMP_InputField>()
                .Single(input => input.name == "PackID");
            TMP_InputField location = view.GetComponentsInChildren<TMP_InputField>()
                .Single(input => input.name == "Location");
            Assert.AreEqual("my-new-pack", id.text);
            Assert.AreEqual(
                Path.Combine(Directory.GetParent(project.ContentRootPath).FullName, "Mods"),
                location.text
            );
            string destination = null;
            view.CreateRequested += (_, _, _, _, folderPath, _) => destination = folderPath;
            view.GetComponentsInChildren<Button>()
                .Single(button => button.name == "Confirm")
                .onClick.Invoke();
            Assert.AreEqual(location.text, destination);
            StringAssert.Contains(
                Path.Combine(location.text, "my-new-pack"),
                view.GetComponentsInChildren<TMP_Text>()
                    .Single(label => label.name == "PackFolder")
                    .text
            );
            id.text = "custom-id";
            name.text = "Different display name";
            Assert.AreEqual("custom-id", id.text);
        }

        [Test]
        public void Show_VisualMod_KeepsPreviewSeparateFromCompatibility()
        {
            view.Initialize(
                new[]
                {
                    new ContentPackDefinition { ID = "first", DisplayName = "First" },
                    new ContentPackDefinition { ID = "second", DisplayName = "Second" },
                },
                project.ContentRootPath
            );
            StartProject("AddOn");
            var selectors = view.GetComponentsInChildren<MenuDropdown>(true);
            var type = selectors.Single(item => item.name == "ModType");
            var scope = selectors.Single(item => item.name == "PackChoice");
            var preview = selectors.Single(item => item.name == "PreviewPack");
            Assert.That(scope.options.Count, Is.EqualTo(2));
            Assert.That(preview.gameObject.activeSelf, Is.False);
            type.value = 1;
            Assert.That(scope.options[scope.value].text, Is.EqualTo("All game packs"));
            Assert.That(preview.gameObject.activeSelf, Is.True);
            Assert.That(
                scope
                    .transform.parent.GetComponentsInChildren<HelpTooltipView>()
                    .Select(help => help.transform.parent.GetComponent<TMP_Text>().text),
                Is.EquivalentTo(new[] { "Mod type", "Compatible with", "Preview using" })
            );
            preview.value = 1;
            view.GetComponentsInChildren<TMP_InputField>()
                .Single(input => input.name == "DisplayName")
                .text = "New UI";
            string chosen = null;
            view.CreateRequested += (source, _, _, _, _, _) => chosen = source.ID;
            view.GetComponentsInChildren<Button>()
                .Single(button => button.name == "Confirm")
                .onClick.Invoke();
            Assert.That(chosen, Is.EqualTo("second"));
            Assert.That(view.AllPacks, Is.True);
            scope.value = 1;
            Assert.That(preview.gameObject.activeSelf, Is.False);
            Assert.That(
                scope.transform.parent.GetComponentsInChildren<HelpTooltipView>(),
                Has.Length.EqualTo(2)
            );
            type.value = 0;
            Assert.That(view.AllPacks, Is.False);
            Assert.That(scope.options[scope.value].text, Is.EqualTo("First"));
            StartProject("Campaign");
            Assert.That(type.gameObject.activeSelf, Is.False);
            Assert.That(scope.options.Count, Is.EqualTo(2));
        }

        [TestCase("Campaign", false)]
        [TestCase("AddOn", true)]
        [TestCase("Universe", false)]
        public void Show_SelectingAGoal_RequestsTheMatchingPackage(string choice, bool expectedMod)
        {
            StartProject(choice);
            view.GetComponentsInChildren<TMP_InputField>()
                .Single(input => input.name == "DisplayName")
                .text = "Fleet balance";
            bool? requestedMod = null;
            view.CreateRequested += (_, _, _, _, _, asMod) => requestedMod = asMod;

            Click("Confirm");

            Assert.That(requestedMod, Is.EqualTo(expectedMod));
        }

        [Test]
        public void Show_SwitchingFromVisualAddOnToCampaign_ExcludesModSettings()
        {
            StartProject("AddOn");
            view.GetComponentsInChildren<MenuDropdown>()
                .Single(item => item.name == "ModType")
                .value = 1;
            Assert.That(view.AllPacks, Is.True);
            Click("Back");
            Click("Campaign");

            Assert.That(view.VisualsOnly, Is.False);
            Assert.That(view.AllPacks, Is.False);
            Assert.That(
                view.GetComponentsInChildren<MenuDropdown>().Single().name,
                Is.EqualTo("PackChoice")
            );
        }

        [Test]
        public void Show_ChangingGoal_KeepsTheDraftAndCustomLocation()
        {
            StartProject("Campaign");
            view.GetComponentsInChildren<TMP_InputField>()
                .Single(input => input.name == "DisplayName")
                .text = "Fleet balance";
            view.SetLocation(folder);
            Click("Back");
            Click("AddOn");
            string destination = null;
            view.CreateRequested += (_, id, _, _, path, _) => destination = Path.Combine(path, id);

            Click("Confirm");

            Assert.That(destination, Is.EqualTo(Path.Combine(folder, "fleet-balance")));
        }

        [Test]
        public void Show_ReturningToVisualAddOn_RetainsItsCompatibilityChoice()
        {
            StartProject("AddOn");
            view.GetComponentsInChildren<MenuDropdown>()
                .Single(item => item.name == "ModType")
                .value = 1;
            Click("Back");
            Click("Universe");
            Click("Back");
            Click("AddOn");

            Assert.That(view.AllPacks, Is.True);
        }

        [Test]
        public void Show_RequiredFieldsEmpty_DisablesCreation()
        {
            StartProject("Campaign");
            Button confirm = view.GetComponentsInChildren<Button>()
                .Single(button => button.name == "Confirm");
            Assert.IsFalse(confirm.interactable);
        }

        /// <summary>
        /// Starts a fresh draft through the authored project chooser.
        /// </summary>
        /// <param name="choice">The goal button name.</param>
        private void StartProject(string choice)
        {
            view.Show();
            Click(choice);
        }

        /// <summary>
        /// Invokes an action visible on the current dialog step.
        /// </summary>
        /// <param name="control">The active button name.</param>
        private void Click(string control) =>
            view.GetComponentsInChildren<Button>()
                .Single(button => button.name == control)
                .onClick.Invoke();
    }
}
