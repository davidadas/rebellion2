using System.Linq;
using NUnit.Framework;

namespace Rebellion.Tests.ContentEditor.UI
{
    [TestFixture]
    public sealed class ContentEditorModCatalogTests
    {
        [TestCase(null, "1.0.10")]
        [TestCase("1.0.9", "1.0.9")]
        [TestCase("2.0.0", null)]
        public void SelectPackRelease_MultipleVersions_SelectsExactOrNewestRelease(
            string requested,
            string expected
        )
        {
            var releases = new[]
            {
                new ContentPackDefinition { ID = "example", Version = "1.0.9" },
                new ContentPackDefinition { ID = "example", Version = "1.0.10" },
                new ContentPackDefinition { ID = "another", Version = "9.0.0" },
            };

            Assert.That(
                ContentEditorModCatalog.SelectPackRelease(releases, "example", requested)?.Version,
                Is.EqualTo(expected)
            );
        }

        [TestCase("1.0.9", true)]
        [TestCase("1.0.10", false)]
        public void HasUpdate_DisplayingOlderActiveRelease_ComparesWithNewestInstallation(
            string newestInstalled,
            bool expected
        )
        {
            var listing = Listing("Remote");
            listing.versions[0].version_number = "1.0.10";
            var active = Installation("Team-Remote", false);
            active.Version = "1.0.9";
            var entry = new ContentEditorModEntry(
                listing,
                active,
                latestInstalledVersion: newestInstalled
            );

            Assert.That(entry.HasUpdate, Is.EqualTo(expected));
            Assert.That(entry.Version, Is.EqualTo("1.0.9"));
        }

        [TestCase(true, "Installed add-on", "old.png")]
        [TestCase(false, "New game pack", "new.png")]
        public void Find_InstalledVersionDiffersFromLatest_ShowsMatchingReleaseMetadata(
            bool library,
            string description,
            string icon
        )
        {
            var listing = Listing("Remote");
            listing.versions = new[]
            {
                new ThunderstorePackageVersion
                {
                    version_number = "2.0.0",
                    description = "New game pack",
                    icon = "new.png",
                },
                new ThunderstorePackageVersion
                {
                    version_number = "1.0.0",
                    description = "Installed add-on",
                    icon = "old.png",
                },
            };
            var installed = Installation(listing.full_name, false);

            var entry = ContentEditorModCatalog
                .Find(
                    new[] { listing },
                    new[] { installed },
                    library,
                    string.Empty,
                    new ContentEditorModFilterOptions(),
                    ContentEditorModSort.Name
                )
                .Single();

            Assert.That((entry.Description, entry.IconUrl), Is.EqualTo((description, icon)));
        }

        [Test]
        public void Find_InstalledReleaseMissingFromCatalog_UsesReceiptDescription()
        {
            var listing = Listing("Remote");
            var installed = Installation(listing.full_name, false);
            installed.Version = "0.9.0";
            installed.Description = "Earlier release";

            var entry = ContentEditorModCatalog
                .Find(
                    new[] { listing },
                    new[] { installed },
                    true,
                    string.Empty,
                    new ContentEditorModFilterOptions(),
                    ContentEditorModSort.Name
                )
                .Single();

            Assert.That(entry.Description, Is.EqualTo(installed.Description));
        }

        [Test]
        public void Find_NewerWorkingCopy_PreservesUpdateForInstalledRelease()
        {
            var listing = Listing("Remote");
            listing.versions[0].version_number = "1.1.0";
            var installed = Installation(listing.full_name, false);
            var project = Installation("local", true);
            project.Version = "2.0.0";
            project.InstalledPackageID = installed.PackageID;
            project.Content = new[] { new InstalledModContent { ProjectRoot = "example" } };

            var entries = ContentEditorModCatalog.Find(
                new[] { listing },
                new[] { project, installed },
                true,
                string.Empty,
                new ContentEditorModFilterOptions(),
                ContentEditorModSort.Name
            );

            Assert.That(entries.Single().HasUpdate, Is.True);
        }

        [Test]
        public void Find_PackAcronym_ReturnsTheFullPackageName()
        {
            ThunderstorePackage listing = Listing("Fate_of_the_Galaxy");

            var results = ContentEditorModCatalog.Find(
                new[] { listing },
                new InstalledModPackage[0],
                false,
                "fotg",
                new ContentEditorModFilterOptions(),
                ContentEditorModSort.Relevance
            );

            Assert.That(results.Single().Listing, Is.SameAs(listing));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Find_MultipleInstalledReleases_ShowsOnePackageWithLatestInstallation(
            bool installedOnly
        )
        {
            InstalledModPackage first = Installation("Team-Remote", false);
            InstalledModPackage latest = Installation("Team-Remote", false);
            first.Version = "1.0.9";
            latest.Version = "1.0.10";

            var result = ContentEditorModCatalog.Find(
                new[] { Listing("Remote") },
                new[] { first, latest },
                installedOnly,
                "",
                new ContentEditorModFilterOptions(),
                ContentEditorModSort.Name
            );

            Assert.That(result.Count, Is.EqualTo(1));
            Assert.That(result.Single().Installation, Is.SameAs(latest));
        }

        [Test]
        public void Find_LocalFilter_IncludesInstallationsWithoutPublicListings()
        {
            InstalledModPackage local = Installation("local-pack", true);
            var result = ContentEditorModCatalog.Find(
                new[] { Listing("Remote") },
                new[] { local, Installation("Team-Removed", false) },
                false,
                "",
                new ContentEditorModFilterOptions { Installation = ContentEditorModFilter.Local },
                ContentEditorModSort.Name
            );

            Assert.That(result.Select(entry => entry.ID), Is.EqualTo(new[] { local.PackageID }));
            Assert.That(result.Single().Installation, Is.SameAs(local));
        }

        [Test]
        public void Find_AllFilter_MergesUnlistedInstallationsWithoutDuplicatingPublicListings()
        {
            InstalledModPackage remote = Installation("Team-Remote", false);
            var result = ContentEditorModCatalog.Find(
                new[] { Listing("Remote") },
                new[]
                {
                    remote,
                    Installation("local-pack", true),
                    Installation("Team-Removed", false),
                },
                false,
                "",
                new ContentEditorModFilterOptions(),
                ContentEditorModSort.Name
            );

            CollectionAssert.AreEquivalent(
                new[] { "Team-Remote", "local-pack", "Team-Removed" },
                result.Select(entry => entry.ID)
            );
            Assert.That(
                result.Single(entry => entry.ID == remote.PackageID).Installation,
                Is.SameAs(remote)
            );
        }

        [TestCase(true, 2)]
        [TestCase(false, 1)]
        public void Find_InstallationFilter_FiltersPublicAndLocalEntries(bool installed, int count)
        {
            var result = ContentEditorModCatalog.Find(
                new[] { Listing("Installed"), Listing("Available") },
                new[] { Installation("Team-Installed", false), Installation("local-pack", true) },
                false,
                "",
                new ContentEditorModFilterOptions
                {
                    Installation = installed
                        ? ContentEditorModFilter.Installed
                        : ContentEditorModFilter.NotInstalled,
                },
                ContentEditorModSort.Name
            );

            Assert.That(result.Count, Is.EqualTo(count));
            Assert.That(result.All(entry => entry.IsInstalled == installed), Is.True);
        }

        [Test]
        public void Find_SearchForLocalName_ReturnsMatchingUnlistedInstallation()
        {
            var result = ContentEditorModCatalog.Find(
                new[] { Listing("Remote") },
                new[] { Installation("local-pack", true) },
                false,
                "local",
                new ContentEditorModFilterOptions(),
                ContentEditorModSort.Name
            );

            Assert.That(result.Select(entry => entry.ID), Is.EqualTo(new[] { "local-pack" }));
        }

        /// <summary>
        /// Creates a public listing with valid display and version metadata.
        /// </summary>
        /// <param name="name">The package name.</param>
        /// <returns>The public listing.</returns>
        private static ThunderstorePackage Listing(string name) =>
            new()
            {
                name = name,
                full_name = "Team-" + name,
                owner = "Team",
                versions = new[]
                {
                    new ThunderstorePackageVersion
                    {
                        version_number = "1.0.0",
                        description = "Public package",
                    },
                },
            };

        /// <summary>
        /// Creates an installed package independently of public catalog membership.
        /// </summary>
        /// <param name="id">The installed identity.</param>
        /// <param name="local">Whether the package was installed without a public listing.</param>
        /// <returns>The installation record.</returns>
        private static InstalledModPackage Installation(string id, bool local) =>
            new()
            {
                PackageID = id,
                Name = id,
                Author = "Team",
                Version = "1.0.0",
                Local = local,
            };
    }
}
