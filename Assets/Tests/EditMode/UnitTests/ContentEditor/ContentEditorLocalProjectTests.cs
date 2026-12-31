using System.IO;
using NUnit.Framework;

namespace Rebellion.Tests.ContentEditor
{
    [TestFixture]
    public sealed class ContentEditorLocalProjectTests : ContentPackEditorTestBase
    {
        [Test]
        public void Read_UnpublishedDraft_DoesNotClaimTeamListing()
        {
            using var project = CreateLoadableProject();
            ContentEditorPublishingStorage.Save(
                project,
                new ContentEditorPublishingSettings { TeamName = "Team", PackageName = "Example" }
            );

            Assert.That(ContentEditorLocalProject.Read(project.ProjectRootPath).PackageID, Is.Null);
        }

        [TestCase(false, null)]
        [TestCase(true, "Team-Example")]
        public void Read_LegacyDraft_RequiresMatchingReceipt(bool matches, string expected)
        {
            using var project = CreateLoadableProject();
            ContentEditorPublishingStorage.Save(
                project,
                new ContentEditorPublishingSettings { TeamName = "Team", PackageName = "Example" }
            );
            var receipt = new InstalledModPackage
            {
                PackageID = "Team-Example",
                Content = new[]
                {
                    new InstalledModContent
                    {
                        ID = matches ? project.ID : "unrelated",
                        IsPack = true,
                    },
                },
            };

            Assert.That(
                ContentEditorLocalProject
                    .Read(project.ProjectRootPath, new[] { receipt })
                    .PackageID,
                Is.EqualTo(expected)
            );
        }

        [Test]
        public void Read_DraftRenamedAfterPublishing_KeepsReleaseAssociation()
        {
            using var project = CreateLoadableProject();
            var settings = new ContentEditorPublishingSettings
            {
                TeamName = "Team",
                PackageName = "Release",
            };
            ContentEditorPublishingStorage.RecordRelease(project, settings);
            settings.PackageName = "Draft";
            ContentEditorPublishingStorage.Save(project, settings);

            Assert.That(
                ContentEditorLocalProject.Read(project.ProjectRootPath).PackageID,
                Is.EqualTo("Team-Release")
            );
        }

        [TestCase(null)]
        [TestCase("<broken")]
        [TestCase(
            "<ContentPack xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\" xsi:nil=\"true\" />"
        )]
        public void Read_UnavailableManifest_RetainsProjectWithError(string xml)
        {
            using ContentPackEditorProject project = CreateLoadableProject();
            string manifest = Path.Combine(project.PackRootPath, "pack.xml");
            if (xml == null)
                File.Delete(manifest);
            else
                File.WriteAllText(manifest, xml);

            ContentEditorLocalProject local = ContentEditorLocalProject.Read(project.PackRootPath);

            Assert.That(local.Folder, Is.EqualTo(project.PackRootPath));
            Assert.That(local.Name, Is.EqualTo(Path.GetFileName(project.PackRootPath)));
            Assert.That(
                local.Error,
                Is.EqualTo(
                    xml == null ? "Project folder is unavailable" : "Couldn’t read this project"
                )
            );
            Assert.That(local.Version, Is.Empty);
            Assert.That(local.PackageID, Is.Null);
        }
    }
}
