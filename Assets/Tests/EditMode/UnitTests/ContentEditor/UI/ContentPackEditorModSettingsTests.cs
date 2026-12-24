using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using NUnit.Framework;
using TMPro;
using UnityEngine.UI;

namespace Rebellion.Tests.ContentEditor.UI
{
    [TestFixture]
    [Category("RequiresMedia")]
    public sealed class ContentPackEditorModSettingsTests : ContentEditorViewTestBase
    {
        [Test]
        public void RenderProject_VisualMod_ShowsCompatibilityAndOnlyPresentationPages()
        {
            using var visual = ContentPackEditorStorage.SaveModCompatibility(
                project,
                project.Definition,
                true,
                true
            );
            view.ApplySettings(new ContentEditorSettings { AdvancedEditing = false });
            workspace.RenderProject(visual, assets);
            ContentEditorNavigation navigation = new();
            navigation.Render(visual.GetCatalogs(), visualsOnly: true);
            Assert.That(navigation.Find("units"), Is.Null);
            Assert.That(navigation.Find("missions"), Is.Null);
            Assert.That(navigation.Find("factions/add"), Is.Null);
            Assert.That(navigation.Find("category/Pack settings"), Is.Null);
            Assert.That(navigation.Find("category/Mod settings"), Is.Not.Null);
            Assert.That(navigation.Find(ContentEditorMainMenuSettings.PageKey), Is.Not.Null);
            Assert.That(navigation.Find("audio")?.Children, Is.Not.Empty);
            Assert.That(navigation.GetCreationCatalogs(), Is.Empty);
            view.GetComponentsInChildren<Button>()
                .Single(button => button.name == "ModCompatibility")
                .onClick.Invoke();
            var dialog = view.GetComponentInChildren<ContentEditorPackDialogView>();
            Assert.That(dialog.AllPacks, Is.True);
            Assert.That(dialog.GetComponentsInChildren<TMP_InputField>(), Is.Empty);
            Assert.That(
                dialog.GetComponentsInChildren<MenuDropdown>().Select(dropdown => dropdown.name),
                Is.EquivalentTo(new[] { "ModType", "PackChoice", "PreviewPack" })
            );
        }

        [TestCase("Requires")]
        [TestCase("LoadBefore")]
        [TestCase("LoadAfter")]
        public void SelectPage_ModSettings_OpensItsRulePicker(string rule)
        {
            SelectSettings("Mod settings");
            ContentEditorModRule? requested = null;
            view.ModRuleRequested += value => requested = value;

            view.GetComponentsInChildren<Button>()
                .Single(button => button.name == rule)
                .onClick.Invoke();

            Assert.That(requested?.ToString(), Is.EqualTo(rule));
        }

        [Test]
        public void SelectPage_ModPackSettings_ExcludesTheBasePackIdentity()
        {
            SelectSettings("Pack settings");

            string[] fields = view.GetComponentsInChildren<ContentEditorFieldView>()
                .Select(row => row.Field.MemberName)
                .ToArray();
            Assert.That(fields, Does.Contain("DefaultScenarioID"));
            Assert.That(
                fields.Intersect(
                    new[] { "ID", "DisplayName", "Version", "BasePackID", "InheritedPacks" }
                ),
                Is.Empty
            );
        }

        [TestCase("DisplayName", "Updated mod name")]
        [TestCase("Version", "2.0.0")]
        public void Save_ModSettingsEdit_WritesThePackageManifest(string member, string value)
        {
            SelectSettings("Mod settings");
            TMP_InputField input = FindInput(member);
            input.SetTextWithoutNotify(value);
            input.onEndEdit.Invoke(input.text);

            ContentPackEditorStorage.Save(project);

            XElement own = XElement.Load(Path.Combine(folder, "pack.xml"));
            Assert.That(own.Element(member)?.Value, Is.EqualTo(value));
            Assert.That(File.Exists(Path.Combine(project.PackRootPath, "pack.xml")), Is.False);
        }

        [Test]
        public void Undo_ModVersionEdit_RestoresThePackageVersion()
        {
            SelectSettings("Mod settings");
            TMP_InputField input = FindInput("Version");
            input.SetTextWithoutNotify("2.0.0");
            input.onEndEdit.Invoke(input.text);

            Assert.That(project.Undo(), Is.True);
            Assert.That(project.Version, Is.EqualTo("1.0.0"));
            Assert.That(project.Redo(), Is.True);
            Assert.That(project.Version, Is.EqualTo("2.0.0"));
        }

        [Test]
        public void UndoText_RejectedModVersionWithoutTypingHistory_RestoresTheAcceptedVersion()
        {
            SelectSettings("Mod settings");
            TMP_InputField input = FindInput("Version");
            input.SetTextWithoutNotify(string.Empty);
            input.onEndEdit.Invoke(input.text);

            Assert.That(view.UndoText(), Is.True);
            Assert.That(input.text, Is.EqualTo("1.0.0"));
            Assert.That(project.IsDirty, Is.False);
            Assert.That(view.RedoText(), Is.True);
            Assert.That(input.text, Is.Empty);
        }

        [Test]
        public void UndoText_UntrackedCampaignXmlDraft_RestoresTheAuthoredXml()
        {
            ContentPackEditorCatalog catalog = project
                .GetCatalogs()
                .Single(item => item.Document.IsModPackOverlay);
            view.ShowValidationDocument(catalog, null);
            TMP_InputField xml = view.GetComponentsInChildren<TMP_InputField>()
                .Single(input => input.name == "AdvancedXml");
            string accepted = xml.text;
            xml.SetTextWithoutNotify(accepted + "\n<!-- Unsaved draft -->");

            Assert.That(view.UndoText(), Is.True);
            Assert.That(xml.text, Is.EqualTo(accepted));
            Assert.That(project.IsDirty, Is.False);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void RenderValidationIssue_InvalidCampaignIdentity_OpensTheAuthoredOverride(
            bool advanced
        )
        {
            ContentPackEditorDocument manifest = project.Documents.Single(document =>
                document.IsModPackOverlay
            );
            XElement edited = XElement.Parse(manifest.Text);
            edited.SetElementValue("ID", "misplaced-id");
            project.SetDocumentText(manifest, edited.ToString());
            workspace.RenderProject(project, assets);
            view.ApplySettings(new ContentEditorSettings { AdvancedEditing = advanced });
            SelectSettings("Mod settings");
            var exception = Assert.Throws<InvalidDataException>(() =>
                ContentPackEditorStorage.Save(project)
            );
            ContentEditorValidationIssue issue = ContentEditorValidationIssue.FromException(
                exception
            );
            Assert.That(issue.BlocksSave, Is.True);
            view.RenderValidationIssue(issue);

            view.GetComponentsInChildren<Button>()
                .Single(button => button.name == "OpenInvalidField")
                .onClick.Invoke();

            ContentEditorXmlView xml = view.GetComponentInChildren<ContentEditorXmlView>();
            Assert.That(xml.Scope.IsAuthoredDocument, Is.True);
            Assert.That(xml.Text, Is.EqualTo(manifest.AuthoredText));
            Assert.That(XElement.Parse(xml.Text).Element("ID")?.Value, Is.EqualTo("misplaced-id"));
        }

        [Test]
        public async Task WriteSnapshotAsync_UnsavedModVersion_UsesTheEditedPackageManifestAsync()
        {
            SelectSettings("Mod settings");
            TMP_InputField input = FindInput("Version");
            input.SetTextWithoutNotify("2.0.0");
            input.onEndEdit.Invoke(input.text);
            string staging = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(staging);
            try
            {
                await ContentPackEditorExporter.WriteSnapshotAsync(
                    project,
                    staging,
                    CancellationToken.None
                );

                Assert.That(
                    ContentFileResolver.ReadValidatedMod(staging).Version,
                    Is.EqualTo("2.0.0")
                );
                Assert.That(
                    ContentFileResolver.ReadValidatedMod(folder).Version,
                    Is.EqualTo("1.0.0")
                );
            }
            finally
            {
                Directory.Delete(staging, true);
            }
        }

        [Test]
        public void Save_LegacyModManifest_UpdatesItsExistingFile()
        {
            string shared = Path.Combine(folder, "pack.xml");
            string legacy = Path.Combine(folder, "mod.xml");
            XElement source = XElement.Load(shared);
            source.Name = nameof(ContentModDefinition);
            source.Attribute("Type")?.Remove();
            File.Move(shared, legacy);
            source.Save(legacy);
            using var opened = ContentPackEditorStorage.OpenFolder(project.ContentRootPath, folder);
            ContentPackEditorField version = opened
                .GetCatalogs()
                .Single(item => item.Document.IsModManifest)
                .DocumentRecord.GetField("Version");
            opened.SetField(version, "2.0.0");

            ContentPackEditorStorage.Save(opened);

            Assert.That(XElement.Load(legacy).Element("Version")?.Value, Is.EqualTo("2.0.0"));
            Assert.That(File.Exists(shared), Is.False);
        }

        /// <summary>
        /// Creates a mod through the normal editor entry point.
        /// </summary>
        /// <param name="destination">The fixture-owned working directory.</param>
        /// <returns>The mod project.</returns>
        protected override ContentPackEditorProject CreateProject(string destination) =>
            ContentPackEditorStorage.CreateInFolder(
                TestContent.Pack.ContentRootPath,
                TestContent.Pack.Definition.ID,
                destination,
                "mod-settings-test",
                "Mod settings test",
                "1.0.0",
                asMod: true
            );

        /// <summary>
        /// Opens a settings page by its visible category.
        /// </summary>
        /// <param name="caption">The settings page to open.</param>
        private void SelectSettings(string caption)
        {
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            SelectPage(navigation.Find("category/" + caption));
        }

        /// <summary>
        /// Finds the text control for a visible settings field.
        /// </summary>
        /// <param name="member">The field's serialized name.</param>
        /// <returns>The bound text input.</returns>
        private TMP_InputField FindInput(string member) =>
            view.GetComponentsInChildren<ContentEditorFieldView>()
                .Single(row => row.Field.MemberName == member)
                .GetComponentInChildren<TMP_InputField>();
    }
}
