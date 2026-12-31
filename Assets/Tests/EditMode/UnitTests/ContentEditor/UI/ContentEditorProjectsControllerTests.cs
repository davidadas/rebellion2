using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Rebellion.Tests.ContentEditor.UI
{
    [TestFixture]
    [Category("RequiresMedia")]
    public sealed class ContentEditorProjectsControllerTests : ContentPackEditorTestBase
    {
        private ContentPackEditorView view;
        private ContentEditorProjectsController controller;
        private ContentEditorSettingsManager settings;
        private ModPackageStore store;
        private ThunderstorePackage package;
        private string archive;
        private Task<ThunderstorePackage[]> teamPackages;

        /// <summary>
        /// Opens an isolated project list with one published release.
        /// </summary>
        [SetUp]
        public void OpenProjects()
        {
            view = UIComponentTestHelper.InstantiatePrefabComponent<ContentPackEditorView>(
                "Assets/Prefabs/UI/ContentPackEditor/ContentPackEditorRoot.prefab"
            );
            archive = Path.Combine(contentRoot, "release.zip");
            store = new ModPackageStore(contentRoot, new ArchiveClient(archive));
            settings = new ContentEditorSettingsManager(Path.Combine(contentRoot, "settings.json"));
            controller = new ContentEditorProjectsController(
                view.Projects,
                settings,
                store,
                () => null,
                () => new[] { "Team" },
                _ => Assert.Fail("Import must stay on Projects."),
                _ => Assert.Fail(),
                () => Assert.Fail(),
                (_, _) => teamPackages
            );
            package = new ThunderstorePackage
            {
                owner = "Team",
                name = "Example",
                full_name = "Team-Example",
                versions = new[] { new ThunderstorePackageVersion { version_number = "1.0.0" } },
            };
            teamPackages = Task.FromResult(new[] { package });
            view.Projects.RenderPublished(new[] { package }, true);
        }

        /// <summary>
        /// Releases the fixture's editor and project list subscriptions.
        /// </summary>
        [TearDown]
        public void CloseProjects()
        {
            controller?.Dispose();
            if (view != null)
                UnityEngine.Object.DestroyImmediate(view.gameObject);
        }

        [Test]
        public void RefreshAfterPublication_UpdatedListing_ShowsNewVersionOnLinkedProject()
        {
            using var project = CreateLoadableProject();
            settings.RememberProject(project.ProjectRootPath);
            controller.Show();
            ContentEditorPublishingStorage.RecordRelease(
                project,
                new ContentEditorPublishingSettings
                {
                    TeamName = package.owner,
                    PackageName = package.name,
                }
            );
            teamPackages = Task.FromResult(
                new[]
                {
                    new ThunderstorePackage
                    {
                        owner = package.owner,
                        name = package.name,
                        full_name = package.full_name,
                        versions = new[]
                        {
                            new ThunderstorePackageVersion { version_number = "1.0.1" },
                        },
                    },
                }
            );

            controller.RefreshAfterPublication(package.owner, package.name);

            var row = view
                .Projects.GetComponentsInChildren<ContentEditorProjectRowView>(true)
                .Single(item => item.gameObject.activeSelf);
            Assert.That(
                row.GetComponentsInChildren<TMP_Text>(true)
                    .Any(label => label.text.Contains("v1.0.1")),
                Is.True
            );
        }

        [Test]
        public async Task ImportAsync_ExportedMod_PreservesThePublishingDraft()
        {
            using var basis = CreateLoadableProject();
            using var mod = ContentPackEditorStorage.CreateInFolder(
                contentRoot,
                basis.BasePackID,
                Path.Combine(contentRoot, "source"),
                "example-mod",
                "Example mod",
                "1.0.0",
                asMod: true
            );
            var listing = await ExportAsync(mod);

            await controller.ImportAsync(package, null, CancellationToken.None);

            string path = Path.Combine(
                ContentFileResolver.ResolveProjectsRootPath(contentRoot),
                mod.ID
            );
            using var copy = ContentPackEditorStorage.OpenFolder(contentRoot, path);
            var draft = ContentEditorPublishingStorage.Load(copy);
            Assert.That(draft.TeamName, Is.EqualTo(package.owner));
            Assert.That(draft.PackageName, Is.EqualTo(package.name));
            Assert.That(draft.Readme, Is.EqualTo(listing.Readme));
            Assert.That(draft.Changelog, Is.EqualTo(listing.Changelog));
            Assert.That(draft.Dependencies, Is.EqualTo(listing.Dependencies));
            Assert.That(draft.WebsiteUrl, Is.EqualTo(listing.WebsiteUrl));
            Assert.That(
                File.ReadAllBytes(draft.IconPath),
                Is.EqualTo(File.ReadAllBytes(listing.IconPath))
            );
            Assert.That(
                ContentEditorLocalProject.Read(path).PackageID,
                Is.EqualTo(package.full_name)
            );
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task ImportAsync_MatchingLegacyDraft_LinksWithoutReplacingFiles(
            bool inProjects
        )
        {
            using var basis = CreateLoadableProject();
            string folder = Path.Combine(
                inProjects ? ContentFileResolver.ResolveProjectsRootPath(contentRoot) : contentRoot,
                "example-mod"
            );
            using var mod = ContentPackEditorStorage.CreateInFolder(
                contentRoot,
                basis.BasePackID,
                folder,
                "example-mod",
                "Example mod",
                "1.0.0",
                asMod: true
            );
            var listing = await ExportAsync(mod);
            listing.TeamName = package.owner;
            listing.Readme = "Unpublished edits";
            ContentEditorPublishingStorage.Save(mod, listing);
            settings.RememberProject(mod.ProjectRootPath);
            controller.RefreshLocal();

            bool created = await controller.ImportAsync(package, null, CancellationToken.None);

            Assert.That(created, Is.False);
            Assert.That(
                settings.Load().FindRelease(mod.ProjectRootPath)?.PackageID,
                Is.EqualTo(package.full_name)
            );
            Assert.That(
                ContentEditorPublishingStorage.Load(mod).Readme,
                Is.EqualTo("Unpublished edits")
            );
            var labels = view
                .Projects.GetComponentsInChildren<ContentEditorProjectRowView>(true)
                .Where(row => row.gameObject.activeSelf)
                .SelectMany(row => row.GetComponentsInChildren<TMP_Text>(true))
                .Select(label => label.text);
            Assert.That(labels, Does.Not.Contain("Import"));
        }

        [Test]
        public void RefreshLocal_LegacyReleaseUninstalled_RetainsVerifiedRow()
        {
            using var project = CreateLoadableProject();
            ContentEditorPublishingStorage.Save(
                project,
                new ContentEditorPublishingSettings
                {
                    TeamName = package.owner,
                    PackageName = package.name,
                }
            );
            settings.RememberProject(project.ProjectRootPath);
            new ContentInstallationRegistry
            {
                Packages = new[]
                {
                    new InstalledModPackage
                    {
                        PackageID = package.full_name,
                        Version = "1.0.0",
                        Content = new[]
                        {
                            new InstalledModContent
                            {
                                Folder = "installed",
                                ID = project.ID,
                                Version = "1.0.0",
                                IsPack = true,
                            },
                        },
                    },
                },
            }.Write(contentRoot);
            controller.RefreshLocal();
            new ContentInstallationRegistry().Write(contentRoot);

            controller.RefreshLocal();

            Assert.That(
                view.Projects.GetComponentsInChildren<ContentEditorProjectRowView>(true)
                    .Count(row => row.gameObject.activeSelf),
                Is.EqualTo(1)
            );
        }

        [Test]
        public void RefreshLocal_ForgottenMissingProject_LeavesOtherFoldersAlone()
        {
            string unavailable = Path.Combine(contentRoot, "moved");
            string other = Path.Combine(contentRoot, "another");
            settings.RememberProject(other);
            settings.RememberProject(unavailable);
            controller.RefreshLocal();

            Forget("moved");

            Assert.That(settings.Load().ProjectFolders, Is.EqualTo(new[] { other }));
        }

        [Test]
        public void RefreshLocal_ManifestReturnsBeforeForget_KeepsTheProject()
        {
            string path = Path.Combine(contentRoot, "returned");
            settings.RememberProject(path);
            controller.RefreshLocal();
            Directory.CreateDirectory(path);
            File.WriteAllText(Path.Combine(path, ContentPackageManifest.FileName), "<broken");

            Forget("returned");

            Assert.That(settings.Load().ProjectFolders, Does.Contain(path));
        }

        [Test]
        public void RefreshLocal_RecoverableRelease_OffersRestoreInsteadOfImport()
        {
            using var basis = CreateLoadableProject();
            string original = Path.Combine(
                ContentFileResolver.ResolveModsRootPath(contentRoot),
                "Example"
            );
            MoveToRecovery(original, basis.BasePackID, "example-mod");

            controller.RefreshLocal();

            var actions = view
                .Projects.GetComponentsInChildren<ContentEditorProjectRowView>(true)
                .Where(row => row.gameObject.activeSelf)
                .SelectMany(row => row.GetComponentsInChildren<TMP_Text>(true))
                .Select(label => label.text)
                .ToArray();
            Assert.That(actions, Does.Contain("Restore and open"));
            Assert.That(actions, Does.Not.Contain("Import"));
        }

        [Test]
        public async Task ImportAsync_RecoveryNeedsDestination_LeavesRestoreAvailable()
        {
            using var basis = CreateLoadableProject();
            using var mod = ContentPackEditorStorage.CreateInFolder(
                contentRoot,
                basis.BasePackID,
                Path.Combine(contentRoot, "source"),
                "example-mod",
                "Example mod",
                "1.0.0",
                asMod: true
            );
            await ExportAsync(mod);
            string original = Path.Combine(
                ContentFileResolver.ResolveModsRootPath(contentRoot),
                mod.ID
            );
            MoveToRecovery(original, basis.BasePackID, "other-mod");

            await ExpectFailureAsync<IOException>(() =>
                controller.ImportAsync(package, null, CancellationToken.None)
            );

            Assert.That(store.FindProjectBackup(original, out _), Is.Not.Null);
        }

        /// <summary>
        /// Clicks Forget on the named project row.
        /// </summary>
        /// <param name="name">The missing folder name.</param>
        private void Forget(string name)
        {
            var row = view
                .Projects.GetComponentsInChildren<ContentEditorProjectRowView>(true)
                .Single(item =>
                    item.GetComponentsInChildren<TMP_Text>(true).Any(t => t.text == name)
                );
            row.GetComponentsInChildren<Button>(true)
                .Single(button =>
                    button.IsInteractable()
                    && button.GetComponentInChildren<TMP_Text>(true).text == "Forget"
                )
                .onClick.Invoke();
        }

        /// <summary>
        /// Exports the project with its listing and artwork.
        /// </summary>
        /// <param name="mod">The source project.</param>
        /// <returns>The exported listing.</returns>
        private async Task<ContentEditorPublishingSettings> ExportAsync(
            ContentPackEditorProject mod
        )
        {
            var icon = new Texture2D(256, 256, TextureFormat.RGBA32, false);
            string iconPath = Path.Combine(contentRoot, "icon.png");
            try
            {
                File.WriteAllBytes(iconPath, icon.EncodeToPNG());
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(icon);
            }
            var listing = new ContentEditorPublishingSettings
            {
                PackageName = package.name,
                Description = "A mod",
                Readme = "# Example",
                Changelog = "First release",
                Dependencies = "Team-Shared-1.0.0",
                IconPath = iconPath,
                WebsiteUrl = "https://example.com",
            };
            await ThunderstorePackageExporter.WriteArchiveAsync(mod, listing, archive);

            return listing;
        }

        /// <summary>
        /// Moves a remembered project into a single removal transaction.
        /// </summary>
        /// <param name="original">The remembered folder.</param>
        /// <param name="basePackID">The required game pack.</param>
        /// <param name="id">The native project ID.</param>
        private void MoveToRecovery(string original, string basePackID, string id)
        {
            using (
                var mod = ContentPackEditorStorage.CreateInFolder(
                    contentRoot,
                    basePackID,
                    original,
                    id,
                    "Example mod",
                    "1.0.0",
                    asMod: true
                )
            )
                ContentEditorPublishingStorage.RecordRelease(
                    mod,
                    new ContentEditorPublishingSettings
                    {
                        TeamName = package.owner,
                        PackageName = package.name,
                    }
                );
            settings.RememberProject(original);
            string recovery = Path.Combine(
                Path.GetDirectoryName(store.Catalog.CachePath),
                "removed",
                Guid.NewGuid().ToString("N")[..22]
            );
            Directory.CreateDirectory(recovery);
            Directory.Move(original, Path.Combine(recovery, Path.GetFileName(original)));
        }

        private sealed class ArchiveClient : IThunderstoreClient
        {
            private readonly string archive;

            /// <summary>
            /// Serves one exported release from the fixture.
            /// </summary>
            /// <param name="archive">The test archive.</param>
            internal ArchiveClient(string archive) => this.archive = archive;

            /// <summary>
            /// Rejects unexpected catalog requests.
            /// </summary>
            /// <param name="cancellationToken">The unused request token.</param>
            /// <returns>No result is available for this request.</returns>
            public Task<(ThunderstorePackage[] Packages, string Json)> GetCatalogAsync(
                CancellationToken cancellationToken
            ) => throw new NotSupportedException();

            /// <summary>
            /// Rejects unexpected community filter requests.
            /// </summary>
            /// <param name="cancellationToken">The unused request token.</param>
            /// <returns>No result is available for this request.</returns>
            public Task<(
                ThunderstoreCommunityFilters Filters,
                string Json
            )> GetCommunityFiltersAsync(CancellationToken cancellationToken) =>
                throw new NotSupportedException();

            /// <summary>
            /// Copies the exported release into the store's download destination.
            /// </summary>
            /// <param name="version">The requested release.</param>
            /// <param name="destination">The temporary archive path.</param>
            /// <param name="progress">The unused progress sink.</param>
            /// <param name="cancellationToken">The download token.</param>
            /// <returns>The completed copy operation.</returns>
            public Task DownloadAsync(
                ThunderstorePackageVersion version,
                string destination,
                Action<float> progress,
                CancellationToken cancellationToken
            )
            {
                File.Copy(archive, destination);
                return Task.CompletedTask;
            }
        }
    }
}
