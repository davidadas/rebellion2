using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using TMPro;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Rebellion.Tests.ContentEditor.UI
{
    [TestFixture]
    [Category("RequiresMedia")]
    public sealed class ContentEditorProjectsViewTests : ContentEditorViewTestBase
    {
        [Test]
        public void RenderPublished_ReleaseWithoutLocalCopy_RequestsImport()
        {
            view.ShowProjects();
            view.Projects.SetCurrentProject(null);
            var package = Listing();
            ThunderstorePackage requested = null;
            view.Projects.ImportRequested += item => requested = item;

            view.Projects.RenderPublished(new[] { package }, true);
            Press(Rows().Single(), "Import");

            Assert.That(requested, Is.SameAs(package));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void RenderPublished_ResultsArriveWhilePressingEdit_OpensTheSameProject(
            bool refreshing
        )
        {
            view.ShowProjects();
            if (refreshing)
                view.Projects.RenderPublished(new[] { Listing() }, true);
            string opened = null;
            view.Projects.OpenRequested += path => opened = path;
            view.Projects.ImportRequested += _ => Assert.Fail("An edit must not import a package.");
            var button = Rows()
                .SelectMany(row => row.GetComponentsInChildren<Button>())
                .Single(item => item.GetComponentInChildren<TMP_Text>().text == "Edit");
            var press = new PointerEventData(EventSystem.current);
            button.OnPointerDown(press);

            var release = Listing();
            release.Latest.version_number = "2.0.0";
            view.Projects.RenderPublished(new[] { release }, true);
            Assert.That(button != null, Is.True);
            button.OnPointerUp(press);
            button.OnPointerClick(press);

            Assert.That(opened, Is.EqualTo(project.ProjectRootPath));
        }

        [Test]
        public void RenderPublished_ReleaseReplacedDuringClick_DoesNotImportTheReplacement()
        {
            view.ShowProjects();
            view.Projects.SetCurrentProject(null);
            view.Projects.RenderPublished(new[] { Listing() }, true);
            ThunderstorePackage requested = null;
            view.Projects.ImportRequested += item => requested = item;
            var button = Rows()
                .Single()
                .GetComponentsInChildren<Button>()
                .Single(item => item.name == "OpenProject");
            var press = new PointerEventData(EventSystem.current);
            button.OnPointerDown(press);
            var replacement = Listing();
            replacement.Latest.version_number = "2.0.0";

            view.Projects.RenderPublished(new[] { replacement }, true);
            if (button != null)
            {
                button.OnPointerUp(press);
                button.OnPointerClick(press);
            }

            Assert.That(requested, Is.Null);
        }

        [Test]
        public void RenderLocal_UnreadableManifest_OffersTheContainingFolder()
        {
            view.ShowProjects();
            view.Projects.SetCurrentProject(null);
            var path = Path.Combine(folder, "broken");
            Directory.CreateDirectory(path);
            File.WriteAllText(Path.Combine(path, ContentPackageManifest.FileName), "<broken");
            string requested = null;
            view.Projects.ShowFolderRequested += value => requested = value;

            view.Projects.RenderLocal(new[] { ContentEditorLocalProject.Read(path) });

            var row = Rows().Single();
            Assert.That(Labels(row).Any(label => label.Contains(path)), Is.True);
            Press(row, "Show folder");
            Assert.That(requested, Is.EqualTo(path));
        }

        [Test]
        public void RenderLocal_ImportedRelease_ReusesOneRowForEditing()
        {
            view.ShowProjects();
            view.Projects.SetCurrentProject(null);
            view.Projects.RenderPublished(new[] { Listing() }, true);
            string opened = null;
            view.Projects.OpenRequested += path => opened = path;
            view.Projects.RenderLocal(new[] { Link(project) });
            Press(Rows().Single(), "Edit");

            Assert.That(opened, Is.EqualTo(project.ProjectRootPath));
        }

        [Test]
        public void RenderPublished_Disconnected_ShowsLocalCopyWithoutClaimingLiveStatus()
        {
            view.ShowProjects();
            view.Projects.SetCurrentProject(null);
            view.Projects.RenderLocal(new[] { Link(project) });
            view.Projects.RenderPublished(Array.Empty<ThunderstorePackage>(), false);

            Assert.That(Labels(Rows().Single()), Does.Contain("Local copy"));
        }

        [Test]
        public void RenderLocal_TwoMissingFoldersWithSameName_ShowsDistinctPaths()
        {
            view.ShowProjects();
            view.Projects.SetCurrentProject(null);
            var missing = new[] { "first", "second" }
                .Select(parent =>
                    ContentEditorLocalProject.Read(Path.Combine(folder, parent, "missing"))
                )
                .ToArray();

            view.Projects.RenderLocal(missing);

            foreach (string parent in new[] { "first", "second" })
                Assert.That(
                    Rows()
                        .SelectMany(Labels)
                        .Any(label => label.Contains(Path.Combine(parent, "missing"))),
                    Is.True
                );
        }

        [Test]
        public void RenderPublished_TwoLinkedCopies_EachActionTargetsItsOwnFolder()
        {
            using var second = CreateProject(Path.Combine(folder, "second"));
            view.ShowProjects();
            view.Projects.SetCurrentProject(null);
            view.Projects.RenderLocal(new[] { Link(project), Link(second) });
            view.Projects.RenderPublished(new[] { Listing() }, true);
            string opened = null;
            view.Projects.OpenRequested += path => opened = path;

            var row = Rows()
                .Single(item =>
                    Labels(item).Any(label => label.StartsWith("second", StringComparison.Ordinal))
                );
            Press(row, "Edit");

            Assert.That(opened, Is.EqualTo(second.ProjectRootPath));
        }

        /// <summary>
        /// Records a release for a fixture working folder.
        /// </summary>
        /// <param name="value">The local project.</param>
        /// <returns>Metadata for the linked folder.</returns>
        private static ContentEditorLocalProject Link(ContentPackEditorProject value)
        {
            ContentEditorPublishingStorage.RecordRelease(
                value,
                new ContentEditorPublishingSettings { TeamName = "Team", PackageName = "Example" }
            );
            return ContentEditorLocalProject.FromProject(value);
        }

        /// <summary>
        /// Creates the release associated with the fixture.
        /// </summary>
        /// <returns>The team listing.</returns>
        private static ThunderstorePackage Listing() =>
            new ThunderstorePackage
            {
                owner = "Team",
                name = "Example",
                full_name = "Team-Example",
                versions = new[] { new ThunderstorePackageVersion { version_number = "1.0.0" } },
            };

        /// <summary>
        /// Collects visible project rows.
        /// </summary>
        /// <returns>The active rows.</returns>
        private ContentEditorProjectRowView[] Rows() =>
            view.Projects.GetComponentsInChildren<ContentEditorProjectRowView>();

        /// <summary>
        /// Reads the text visible on a row.
        /// </summary>
        /// <param name="row">The displayed project.</param>
        /// <returns>The visible labels.</returns>
        private static string[] Labels(ContentEditorProjectRowView row) =>
            row.GetComponentsInChildren<TMP_Text>().Select(label => label.text).ToArray();

        /// <summary>
        /// Selects an action on one row.
        /// </summary>
        /// <param name="row">The displayed project.</param>
        /// <param name="caption">The requested action.</param>
        private static void Press(ContentEditorProjectRowView row, string caption) =>
            row.GetComponentsInChildren<Button>()
                .Single(button =>
                    button.IsInteractable()
                    && button.GetComponentInChildren<TMP_Text>().text == caption
                )
                .onClick.Invoke();
    }
}
