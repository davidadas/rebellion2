using System;
using System.Linq;
using System.Xml.Linq;
using NUnit.Framework;
using TMPro;

namespace Rebellion.Tests.ContentEditor.UI
{
    [TestFixture]
    [Category("RequiresMedia")]
    public sealed class ContentEditorPublishingViewTests : ContentEditorViewTestBase
    {
        [Test]
        public void RefreshRelease_ManifestReloaded_KeepsTheEditedReleaseVersion()
        {
            var publishing = OpenPublishingDraft();
            publishing
                .GetComponentsInChildren<TMP_InputField>()
                .Single(input => input.name == "PublishingVersion")
                .text = "3.2.1";
            var manifest = project.Documents.Single(document =>
                document.Address == "Pack/pack.xml"
            );
            var disk = XElement.Load(manifest.TargetPath);
            disk.SetElementValue("Version", "2.0.0");
            disk.Save(manifest.TargetPath);
            ContentPackEditorStorage.ReloadDocument(project, manifest);
            Assert.That(project.Version, Is.EqualTo("2.0.0"));

            publishing.RefreshRelease(project, Array.Empty<InstalledModPackage>());

            Assert.That(publishing.ReadSettings().ReleaseVersion, Is.EqualTo("3.2.1"));
        }

        [Test]
        public void RefreshRelease_ReviewOpen_ShowsTheUpdatedPackSource()
        {
            OpenPublishingTeamPicker();
            var pack = TestContent.Pack.Definition;
            var receipt = new InstalledModPackage
            {
                PackageID = "Team-Base",
                Version = "3.0.0",
                Content = new[]
                {
                    new InstalledModContent
                    {
                        IsPack = true,
                        ID = pack.ID,
                        Version = pack.Version,
                    },
                },
            };

            view.Publishing.RefreshRelease(project, new[] { receipt });

            var requirement = view
                .Publishing.GetComponentsInChildren<TMP_Text>()
                .Single(label => label.name == "GamePack");
            Assert.That(requirement.text, Does.Contain("Team-Base-3.0.0"));
        }
    }
}
