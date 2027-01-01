using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using NUnit.Framework;
using Rebellion.Game;

namespace Rebellion.Tests.Content
{
    [TestFixture]
    public sealed class ContentFileResolverTests
    {
        private string _root;
        private string _contentRoot;
        private string _packRoot;

        /// <summary>
        /// Creates isolated base-content and pack directories for each test.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(
                Path.GetTempPath(),
                "rebellion2-content-resolver",
                Guid.NewGuid().ToString("N")
            );
            _contentRoot = Path.Combine(_root, "Content");
            _packRoot = Path.Combine(_contentRoot, "Packs", "Base");
            Directory.CreateDirectory(_packRoot);
        }

        /// <summary>
        /// Removes the isolated content directory after each test.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_root))
                Directory.Delete(_root, true);
        }

        [TestCase("1.0.0", true)]
        [TestCase("2.0.0", false)]
        public void Discover_PinnedDevelopmentDependency_RequiresAuthoredVersion(
            string required,
            bool compatible
        )
        {
            WriteMod("project", "example", "");
            Directory.Move(Path.Combine(_root, "Mods"), Path.Combine(_root, "Projects"));
            WriteMod(
                "dependent",
                "dependent",
                $"<Requires><Mod><ID>example</ID><Version>{required}</Version></Mod></Requires>"
            );

            var resolver = ContentFileResolver.Discover(
                _contentRoot,
                _packRoot,
                "base-pack",
                "1.0.0",
                appliedModIDs: new[] { "example", "dependent" },
                appliedModVersions: new[] { "1.0.0", "1.0.0" },
                modProjectFolders: new[] { "project", "" }
            );

            Assert.That(resolver.Mods.Any(mod => mod.ID == "dependent"), Is.EqualTo(compatible));
        }

        [TestCase(null, "Mods")]
        [TestCase("project", "Projects")]
        public void Discover_SavedCopy_ResolvesOnlyItsOwnFiles(string folder, string location)
        {
            WriteMod("project", "example", "");
            Directory.Move(Path.Combine(_root, "Mods"), Path.Combine(_root, "Projects"));
            WriteMod("release", "example", "");
            WriteFile(
                Path.Combine(_root, "Projects", "project"),
                "Content/Pack/value.txt",
                "Projects"
            );
            WriteFile(Path.Combine(_root, "Mods", "release"), "Content/Pack/value.txt", "Mods");
            var saved = new GameMetadata
            {
                ModIDs = new[] { "example" },
                ModVersions = new[] { "1.0.0" },
                ModProjectFolders = folder == null ? Array.Empty<string>() : new[] { folder },
            };

            var resolver = ContentFileResolver.Discover(
                _contentRoot,
                _packRoot,
                "base-pack",
                "1.0.0",
                saved: saved
            );

            Assert.That(
                resolver.ResolveFileLayers("Pack/value.txt").Select(File.ReadAllText),
                Is.EqualTo(new[] { location })
            );
        }

        [Test]
        public void Discover_SavedProjectVersionChanged_RejectsNewVersion()
        {
            WriteMod("project", "example", "");
            Directory.Move(Path.Combine(_root, "Mods"), Path.Combine(_root, "Projects"));
            var saved = new GameMetadata
            {
                ModIDs = new[] { "example" },
                ModVersions = new[] { "0.9.0" },
                ModProjectFolders = new[] { "project" },
            };
            Assert.Throws<ContentModNotFoundException>(() =>
                ContentFileResolver.Discover(
                    _contentRoot,
                    _packRoot,
                    "base-pack",
                    "1.0.0",
                    saved: saved
                )
            );
        }

        [Test]
        public void Discover_TwoProjectsWithMatchingIDAndVersion_LoadsChosenFolder()
        {
            WriteMod("first", "example", "");
            WriteMod("second", "example", "");
            Directory.Move(Path.Combine(_root, "Mods"), Path.Combine(_root, "Projects"));
            var resolver = ContentFileResolver.Discover(
                _contentRoot,
                _packRoot,
                "base-pack",
                "1.0.0",
                appliedModIDs: new[] { "example" },
                appliedModVersions: new[] { "1.0.0" },
                modProjectFolders: new[] { "second" }
            );
            Assert.That(resolver.Mods.Single().ProjectFolder, Is.EqualTo("second"));
        }

        [Test]
        public void Discover_UnselectedDevelopmentCopy_LeavesProjectDisabled()
        {
            WriteMod("project", "example", "");
            Directory.Move(Path.Combine(_root, "Mods"), Path.Combine(_root, "Projects"));

            var resolver = ContentFileResolver.Discover(
                _contentRoot,
                _packRoot,
                "base-pack",
                "1.0.0"
            );

            Assert.That(resolver.Mods, Is.Empty);
        }

        [Test]
        public void Discover_MissingDevelopmentCopy_RejectsInstalledSubstitution()
        {
            WriteMod("release", "example", "");
            var error = Assert.Throws<ContentModNotFoundException>(() =>
                ContentFileResolver.Discover(
                    _contentRoot,
                    _packRoot,
                    "base-pack",
                    "1.0.0",
                    appliedModIDs: new[] { "example" },
                    appliedModVersions: new[] { "1.0.0" },
                    modProjectFolders: new[] { "missing" }
                )
            );
            Assert.That(error.Message, Does.Contain("Projects/missing"));
        }

        [Test]
        public void Discover_AppliedSubset_AlignsVersionsWithPreferredOrder()
        {
            WriteMod("first", "unselected", "");
            WriteMod("second", "selected", "");
            string path = Path.Combine(_root, "Mods", "second", "mod.xml");
            File.WriteAllText(
                path,
                File.ReadAllText(path)
                    .Replace("<Version>1.0.0</Version>", "<Version>2.0.0</Version>")
            );
            var resolver = ContentFileResolver.Discover(
                _contentRoot,
                _packRoot,
                "base-pack",
                "1.0.0",
                preferredModOrder: new[] { "unselected", "selected" },
                preferredModVersions: new[] { "1.0.0", "2.0.0" },
                appliedModIDs: new[] { "selected" }
            );
            Assert.That(resolver.Mods.Single().ID, Is.EqualTo("selected"));
            Assert.That(resolver.Mods.Single().Version, Is.EqualTo("2.0.0"));
            Assert.That(resolver.ModIssues, Is.Empty);
        }

        [TestCase("1.0.0", false)]
        [TestCase("1.0.0", true)]
        [TestCase("2.0.0", false)]
        [TestCase("2.0.0", true)]
        [TestCase(null, false)]
        public void Discover_UnselectedReleaseHasDuplicates_LoadsChosenRelease(
            string preferred,
            bool exact
        )
        {
            string selected = preferred ?? "2.0.0";
            string duplicate = selected == "1.0.0" ? "2.0.0" : "1.0.0";
            foreach (string folder in new[] { "selected", "duplicate-a", "duplicate-b" })
            {
                WriteMod(folder, "example", "");
                string path = Path.Combine(_root, "Mods", folder, "mod.xml");
                File.WriteAllText(
                    path,
                    File.ReadAllText(path)
                        .Replace(
                            "<Version>1.0.0</Version>",
                            "<Version>"
                                + (folder == "selected" ? selected : duplicate)
                                + "</Version>"
                        )
                );
            }
            var resolver = ContentFileResolver.Discover(
                _contentRoot,
                _packRoot,
                "base-pack",
                "1.0.0",
                preferredModOrder: new[] { "example" },
                appliedModIDs: exact ? new[] { "example" } : null,
                appliedModVersions: exact ? new[] { selected } : null,
                preferredModVersions: new[] { preferred }
            );
            Assert.That(resolver.Mods.Single().Version, Is.EqualTo(selected));
            Assert.That(resolver.ModIssues, Is.Empty);
        }

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        [TestCase(true, true)]
        public void Discover_MissingRememberedRelease_ReportsInventoryWithoutSelectingAnotherVersion(
            bool alternate,
            bool disabled
        )
        {
            WriteMod("available", "available", "");
            if (alternate)
                WriteMod("different-version", "missing", "");
            var resolver = ContentFileResolver.Discover(
                _contentRoot,
                _packRoot,
                "base-pack",
                "1.0.0",
                disabledModIDs: disabled ? new[] { "missing" } : Array.Empty<string>(),
                preferredModOrder: new[] { "missing", "available" },
                preferredModVersions: new[] { "2.0.0", "1.0.0" },
                reportedMissingModIDs: new[] { "missing", "available" }
            );
            Assert.That(
                resolver.AvailableMods.Select(mod => mod.ID),
                Is.EqualTo(new[] { "available" })
            );
            Assert.That(resolver.Mods.Select(mod => mod.ID), Is.EqualTo(new[] { "available" }));
            var issue = resolver.ModIssues.Single();
            Assert.That(issue.ID, Is.EqualTo("missing"));
            Assert.That(issue.RequiredVersion, Is.EqualTo("2.0.0"));
            Assert.That(issue.BlocksSelection, Is.EqualTo(!disabled));
        }

        [Test]
        public void Discover_UnversionedRememberedModMissing_ReportsASelectableInventoryIssue()
        {
            var resolver = ContentFileResolver.Discover(
                _contentRoot,
                _packRoot,
                "base-pack",
                "1.0.0",
                preferredModOrder: new[] { "missing", "priority-only" },
                reportedMissingModIDs: new[] { "missing" }
            );
            Assert.That(resolver.ModIssues.Single().IsMissing, Is.True);
            Assert.That(resolver.Mods, Is.Empty);
        }

        [Test]
        public void CreateInheritedResolver_DerivedPack_UsesOnlyItsResolvedParentLayers()
        {
            string parent = Path.Combine(_root, "old-parent");
            string ancestor = Path.Combine(_root, "ancestor");
            WriteFile(_packRoot, "Data/value.xml", "child override");
            WriteFile(parent, "Data/value.xml", "old parent");
            WriteFile(ancestor, "Data/ancestor.xml", "ancestor");
            var original = new ContentFileResolver(
                _contentRoot,
                _packRoot,
                fallbackPackRootPaths: new[] { parent, ancestor }
            );

            var inherited = original.CreateInheritedResolver();

            Assert.That(inherited.PackRootPaths, Is.EqualTo(new[] { parent, ancestor }));
            Assert.That(
                File.ReadAllText(inherited.ResolveFile("Pack/Data/value.xml")),
                Is.EqualTo("old parent")
            );
            Assert.That(
                File.ReadAllText(inherited.ResolveFile("Pack/Data/ancestor.xml")),
                Is.EqualTo("ancestor")
            );
        }

        [Test]
        public void CreateInheritedResolver_NoParent_RejectsTheInvalidRequest()
        {
            var resolver = new ContentFileResolver(_contentRoot, _packRoot);

            Assert.That(() => resolver.CreateInheritedResolver(), Throws.InvalidOperationException);
        }

        [TestCase("<IncompatibleWith><ModID>working</ModID></IncompatibleWith>")]
        [TestCase("<LoadAfter><ModID>working</ModID></LoadAfter>")]
        public void Discover_NewestRequirementCannotLoad_UsesAnOlderCompatibleRelease(string rules)
        {
            WriteMod("old", "dependency", "");
            WriteMod("new", "dependency", rules);
            WriteMod("working", "working", "<Requires><Mod><ID>dependency</ID></Mod></Requires>");
            string path = Path.Combine(_root, "Mods", "new", "mod.xml");
            File.WriteAllText(
                path,
                File.ReadAllText(path)
                    .Replace("<Version>1.0.0</Version>", "<Version>2.0.0</Version>")
            );

            var resolver = ContentFileResolver.Discover(
                _contentRoot,
                _packRoot,
                "base-pack",
                "1.0.0",
                workingModRoot: Path.Combine(_root, "Mods", "working")
            );

            Assert.That(
                resolver.Mods.Select(mod => (mod.ID, mod.Version)),
                Is.EqualTo(new[] { ("dependency", "1.0.0"), ("working", "1.0.0") })
            );
            Assert.That(resolver.ModIssues, Is.Empty);
        }

        [Test]
        public void Discover_NewestTransitiveRequirementConflicts_RemovesRejectedBranchAndUsesOlderRelease()
        {
            WriteMod("old", "dependency", "");
            WriteMod("new", "dependency", "<Requires><Mod><ID>extra</ID></Mod></Requires>");
            WriteMod(
                "extra",
                "extra",
                "<IncompatibleWith><ModID>working</ModID></IncompatibleWith>"
            );
            WriteMod("working", "working", "<Requires><Mod><ID>dependency</ID></Mod></Requires>");
            string path = Path.Combine(_root, "Mods", "new", "mod.xml");
            File.WriteAllText(
                path,
                File.ReadAllText(path)
                    .Replace("<Version>1.0.0</Version>", "<Version>2.0.0</Version>")
            );

            var resolver = ContentFileResolver.Discover(
                _contentRoot,
                _packRoot,
                "base-pack",
                "1.0.0",
                workingModRoot: Path.Combine(_root, "Mods", "working")
            );

            Assert.That(
                resolver.Mods.Select(mod => mod.ID),
                Is.EqualTo(new[] { "dependency", "working" })
            );
            Assert.That(resolver.Mods[0].Version, Is.EqualTo("1.0.0"));
        }

        [Test]
        public void Discover_NoCompatibleRequirement_ReportsTheConflict()
        {
            WriteMod(
                "dependency",
                "dependency",
                "<IncompatibleWith><ModID>working</ModID></IncompatibleWith>"
            );
            WriteMod("working", "working", "<Requires><Mod><ID>dependency</ID></Mod></Requires>");

            Assert.That(
                () =>
                    ContentFileResolver.Discover(
                        _contentRoot,
                        _packRoot,
                        "base-pack",
                        "1.0.0",
                        workingModRoot: Path.Combine(_root, "Mods", "working")
                    ),
                Throws.InvalidOperationException.With.Message.Contains("Cannot load with")
            );
        }

        [Test]
        public void Discover_WorkingRequirementsConflictWithNewestRelease_UsesCompatibleOlderRelease()
        {
            WriteMod("old", "dependency", "");
            WriteMod("new", "dependency", "<Requires><Mod><ID>unavailable</ID></Mod></Requires>");
            WriteMod("working", "working", "<Requires><Mod><ID>dependency</ID></Mod></Requires>");
            string manifest = Path.Combine(_root, "Mods", "new", "mod.xml");
            File.WriteAllText(
                manifest,
                File.ReadAllText(manifest)
                    .Replace("<Version>1.0.0</Version>", "<Version>2.0.0</Version>")
            );

            ContentFileResolver resolver = ContentFileResolver.Discover(
                _contentRoot,
                _packRoot,
                "base-pack",
                "1.0.0",
                workingModRoot: Path.Combine(_root, "Mods", "working")
            );

            Assert.That(
                resolver.Mods.Select(mod => mod.ID),
                Is.EqualTo(new[] { "dependency", "working" })
            );
            Assert.That(resolver.Mods.First().Version, Is.EqualTo("1.0.0"));
        }

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        [TestCase(true, true)]
        public void Discover_WorkingProjectPinsOtherRelease_UsesRequiredInstallation(
            bool transitive,
            bool retained
        )
        {
            WriteNewerHelperDraft();
            WriteMod("installed", "helper", "");
            if (retained)
            {
                string archive = Path.Combine(_root, "Mods", ".versions");
                Directory.CreateDirectory(archive);
                Directory.Move(
                    Path.Combine(_root, "Mods", "installed"),
                    Path.Combine(archive, "old")
                );
            }
            const string pin = "<Mod><ID>helper</ID><Version>1.0.0</Version></Mod>";
            if (transitive)
                WriteMod("other", "other", "<Requires>" + pin + "</Requires>");
            string required = transitive
                ? "<Mod><ID>helper</ID></Mod><Mod><ID>other</ID></Mod>"
                : pin;
            WriteMod("working", "working", "<Requires>" + required + "</Requires>");

            var resolver = ContentFileResolver.Discover(
                _contentRoot,
                _packRoot,
                "base-pack",
                "1.0.0",
                workingModRoot: Path.Combine(_root, "Mods", "working"),
                workingProjects: new Dictionary<string, string> { { "helper", "draft" } }
            );

            var helper = resolver.Mods.Single(mod => mod.ID == "helper");
            Assert.That(helper.Version, Is.EqualTo("1.0.0"));
            Assert.That(helper.ProjectFolder, Is.Null);
        }

        [Test]
        public void Discover_WorkingProjectPinsUniqueRelease_IgnoresDuplicatesAtAnotherVersion()
        {
            WriteMod("duplicate-a", "helper", "");
            WriteMod("duplicate-b", "helper", "");
            WriteMod("selected", "helper", "");
            string path = Path.Combine(_root, "Mods", "selected", "mod.xml");
            var manifest = XElement.Load(path);
            manifest.SetElementValue("Version", "2.0.0");
            manifest.Save(path);
            WriteMod(
                "working",
                "working",
                "<Requires><Mod><ID>helper</ID><Version>2.0.0</Version></Mod></Requires>"
            );

            var resolver = ContentFileResolver.Discover(
                _contentRoot,
                _packRoot,
                "base-pack",
                "1.0.0",
                workingModRoot: Path.Combine(_root, "Mods", "working")
            );

            Assert.That(
                resolver.Mods.Single(mod => mod.ID == "helper").Version,
                Is.EqualTo("2.0.0")
            );
        }

        [Test]
        public void Discover_WorkingProjectPinsDuplicateInstallation_RejectsAmbiguousRelease()
        {
            WriteNewerHelperDraft();
            WriteMod("first", "helper", "");
            WriteMod("second", "helper", "");
            WriteMod(
                "working",
                "working",
                "<Requires><Mod><ID>helper</ID><Version>1.0.0</Version></Mod></Requires>"
            );
            var error = Assert.Throws<InvalidOperationException>(() =>
                ContentFileResolver.Discover(
                    _contentRoot,
                    _packRoot,
                    "base-pack",
                    "1.0.0",
                    workingModRoot: Path.Combine(_root, "Mods", "working"),
                    workingProjects: new Dictionary<string, string> { { "helper", "draft" } }
                )
            );
            Assert.That(
                error.Message,
                Does.Contain("Multiple folders").And.Contain("helper").And.Contain("1.0.0")
            );
        }

        [TestCase(false, false, false)]
        [TestCase(true, false, false)]
        [TestCase(true, true, false)]
        [TestCase(true, false, true)]
        [TestCase(true, true, true)]
        public void Discover_WorkingModRequiresOlderRelease_UsesItsExactRequirement(
            bool retained,
            bool managed,
            bool archivedProject
        )
        {
            WriteMod("old", "dependency", "");
            WriteMod("new", "dependency", "");
            WriteMod(
                "working",
                "working",
                "<Requires><Mod><ID>dependency</ID><Version>1.0.0</Version></Mod></Requires>"
            );
            string manifest = Path.Combine(_root, "Mods", "new", "mod.xml");
            File.WriteAllText(
                manifest,
                File.ReadAllText(manifest)
                    .Replace("<Version>1.0.0</Version>", "<Version>2.0.0</Version>")
            );

            if (retained)
            {
                string archive = managed
                    ? Path.Combine(_root, ".mod-manager", "retained")
                    : Path.Combine(_root, "Mods", ".versions");
                Directory.CreateDirectory(archive);
                Directory.Move(Path.Combine(_root, "Mods", "old"), Path.Combine(archive, "old"));
                if (archivedProject)
                {
                    string projectCopy = Path.Combine(archive, "project-copy");
                    Directory.CreateDirectory(projectCopy);
                    File.Copy(
                        Path.Combine(_root, "Mods", "working", "mod.xml"),
                        Path.Combine(projectCopy, "mod.xml")
                    );
                }
            }

            ContentFileResolver resolver = ContentFileResolver.Discover(
                _contentRoot,
                _packRoot,
                "base-pack",
                "1.0.0",
                workingModRoot: Path.Combine(_root, "Mods", "working")
            );

            Assert.That(
                resolver.Mods.Select(mod => mod.ID),
                Is.EqualTo(new[] { "dependency", "working" })
            );
            Assert.That(resolver.Mods.First().Version, Is.EqualTo("1.0.0"));
        }

        [TestCase(null, "2.0.0")]
        [TestCase("1.0.0", "1.0.0")]
        public void Discover_MultipleInstalledReleases_UsesSelectedOrNewestRelease(
            string preferred,
            string expected
        )
        {
            WriteMod("old", "example", "");
            WriteMod("new", "example", "");
            string manifest = Path.Combine(_root, "Mods", "new", "mod.xml");
            File.WriteAllText(
                manifest,
                File.ReadAllText(manifest)
                    .Replace("<Version>1.0.0</Version>", "<Version>2.0.0</Version>")
            );

            ContentFileResolver resolver = ContentFileResolver.Discover(
                _contentRoot,
                _packRoot,
                "base-pack",
                "1.0.0",
                preferredModOrder: new[] { "example" },
                preferredModVersions: new[] { preferred }
            );

            Assert.That(resolver.Mods.Single().Version, Is.EqualTo(expected));
            Assert.That(resolver.ModIssues, Is.Empty);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void Discover_UnselectedModHasUnavailablePin_IgnoresThePin(bool disabled)
        {
            WriteMod("new", "example", "");
            string manifest = Path.Combine(_root, "Mods", "new", "mod.xml");
            File.WriteAllText(
                manifest,
                File.ReadAllText(manifest)
                    .Replace("<Version>1.0.0</Version>", "<Version>2.0.0</Version>")
            );

            var resolver = ContentFileResolver.Discover(
                _contentRoot,
                _packRoot,
                "base-pack",
                "1.0.0",
                disabledModIDs: disabled ? new[] { "example" } : Array.Empty<string>(),
                preferredModOrder: new[] { "example" },
                preferredModVersions: new[] { "1.0.0" },
                appliedModIDs: disabled ? null : Array.Empty<string>()
            );

            Assert.That(resolver.Mods, Is.Empty);
            Assert.That(resolver.AvailableMods.Single().Version, Is.EqualTo("2.0.0"));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Discover_EnabledModHasUnavailablePin_ReportsTheMissingRelease(bool absent)
        {
            if (!absent)
                WriteMod("new", "example", "");

            Assert.That(
                () =>
                    ContentFileResolver.Discover(
                        _contentRoot,
                        _packRoot,
                        "base-pack",
                        "1.0.0",
                        preferredModOrder: new[] { "example" },
                        preferredModVersions: new[] { "2.0.0" }
                    ),
                Throws
                    .TypeOf<ContentModNotFoundException>()
                    .With.Message.Contains("version '2.0.0' is not installed")
            );
        }

        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void Discover_PreferredReleaseRetained_LoadsOnlySelectedArchivedMods(
            bool managed,
            bool hasUpdate
        )
        {
            WriteMod("old", "example", "");
            WriteMod("unselected", "unselected", "");
            WriteFile(
                Path.Combine(_root, "Mods", "old", "Content"),
                "Pack/Data/ships.xml",
                "old release"
            );
            string archive = managed
                ? Path.Combine(_root, ".mod-manager", "retained")
                : Path.Combine(_root, "Mods", ".versions");
            Directory.CreateDirectory(archive);
            foreach (string folder in new[] { "old", "unselected" })
                Directory.Move(Path.Combine(_root, "Mods", folder), Path.Combine(archive, folder));
            if (hasUpdate)
            {
                WriteMod("new", "example", "");
                string manifest = Path.Combine(_root, "Mods", "new", "mod.xml");
                File.WriteAllText(
                    manifest,
                    File.ReadAllText(manifest)
                        .Replace("<Version>1.0.0</Version>", "<Version>2.0.0</Version>")
                );
            }

            var resolver = ContentFileResolver.Discover(
                _contentRoot,
                _packRoot,
                "base-pack",
                "1.0.0",
                preferredModOrder: new[] { "example" },
                preferredModVersions: new[] { "1.0.0" }
            );

            Assert.That(
                resolver.Mods.Select(mod => (mod.ID, mod.Version)),
                Is.EqualTo(new[] { ("example", "1.0.0") })
            );
            Assert.That(
                resolver.AvailableMods.Select(mod => mod.ID),
                Is.EqualTo(new[] { "example" })
            );
            Assert.That(
                File.ReadAllText(resolver.ResolveFile("Pack/Data/ships.xml")),
                Is.EqualTo("old release")
            );
        }

        [Test]
        public void Discover_RequiredOlderReleaseInstalled_LoadsCompatibleSelection()
        {
            WriteMod("old", "example", "");
            WriteMod("new", "example", "");
            WriteMod(
                "dependent",
                "dependent",
                "<Requires><Mod><ID>example</ID><Version>1.0.0</Version></Mod></Requires>"
            );
            string manifest = Path.Combine(_root, "Mods", "new", "mod.xml");
            File.WriteAllText(
                manifest,
                File.ReadAllText(manifest)
                    .Replace("<Version>1.0.0</Version>", "<Version>2.0.0</Version>")
            );

            ContentFileResolver resolver = ContentFileResolver.Discover(
                _contentRoot,
                _packRoot,
                "base-pack",
                "1.0.0",
                appliedModIDs: new[] { "example", "dependent" },
                appliedModVersions: new[] { "1.0.0", "1.0.0" }
            );

            Assert.That(
                resolver.Mods.Select(mod => mod.ID),
                Is.EqualTo(new[] { "example", "dependent" })
            );
            Assert.That(resolver.ModIssues, Is.Empty);
        }

        [Test]
        public void ResolveFile_ModDoesNotContainAddress_FallsBackToBasePack()
        {
            string baseFile = WriteFile(_packRoot, "Data/ships.xml", "base");
            string modContent = Path.Combine(_root, "Mods", "Example", "Content");
            Directory.CreateDirectory(modContent);
            ContentFileResolver resolver = new ContentFileResolver(
                _contentRoot,
                _packRoot,
                new[] { modContent }
            );

            Assert.AreEqual(baseFile, resolver.ResolveFile("Pack/Data/ships.xml"));
        }

        [Test]
        public void ResolveFile_MultipleModsContainAddress_LastModWins()
        {
            WriteFile(_packRoot, "Data/ships.xml", "base");
            string firstMod = Path.Combine(_root, "Mods", "First", "Content");
            string secondMod = Path.Combine(_root, "Mods", "Second", "Content");
            WriteFile(firstMod, "Pack/Data/ships.xml", "first");
            string winningFile = WriteFile(secondMod, "Pack/Data/ships.xml", "second");
            ContentFileResolver resolver = new ContentFileResolver(
                _contentRoot,
                _packRoot,
                new[] { firstMod, secondMod }
            );

            Assert.AreEqual(winningFile, resolver.ResolveFile("Pack/Data/ships.xml"));
        }

        [Test]
        public void ResolveFile_DerivedPackDoesNotContainAddress_FallsBackToInheritedPack()
        {
            string inheritedPackRoot = Path.Combine(_contentRoot, "Packs", "Inherited");
            string inheritedFile = WriteFile(inheritedPackRoot, "Data/ships.xml", "inherited");
            ContentFileResolver resolver = new ContentFileResolver(
                _contentRoot,
                _packRoot,
                fallbackPackRootPaths: new[] { inheritedPackRoot }
            );

            Assert.AreEqual(inheritedFile, resolver.ResolveFile("Pack/Data/ships.xml"));
        }

        [Test]
        public void ResolveFile_DerivedAndInheritedPacksContainAddress_DerivedPackWins()
        {
            string inheritedPackRoot = Path.Combine(_contentRoot, "Packs", "Inherited");
            WriteFile(inheritedPackRoot, "Data/ships.xml", "inherited");
            string derivedFile = WriteFile(_packRoot, "Data/ships.xml", "derived");
            ContentFileResolver resolver = new ContentFileResolver(
                _contentRoot,
                _packRoot,
                fallbackPackRootPaths: new[] { inheritedPackRoot }
            );

            Assert.AreEqual(derivedFile, resolver.ResolveFile("Pack/Data/ships.xml"));
        }

        [Test]
        public void ResolveFile_ModUsesDifferentExtension_ModStillWins()
        {
            WriteFile(_packRoot, "UI/portrait.png", "base");
            string modContent = Path.Combine(_root, "Mods", "Example", "Content");
            string modFile = WriteFile(modContent, "Pack/UI/portrait.jpg", "mod");
            ContentFileResolver resolver = new ContentFileResolver(
                _contentRoot,
                _packRoot,
                new[] { modContent }
            );

            Assert.AreEqual(
                modFile,
                resolver.ResolveFile("Pack/UI/portrait", ".png", ".jpg", ".jpeg")
            );
        }

        [Test]
        public void EnumerateFileAddresses_OverlappingFiles_LayersAndRemovesDuplicates()
        {
            WriteFile(_packRoot, "UI/base.png", "base");
            WriteFile(_packRoot, "UI/replaced.png", "base");
            string modContent = Path.Combine(_root, "Mods", "Example", "Content");
            WriteFile(modContent, "Pack/UI/replaced.png", "mod");
            WriteFile(modContent, "Pack/UI/added.png", "mod");
            ContentFileResolver resolver = new ContentFileResolver(
                _contentRoot,
                _packRoot,
                new[] { modContent }
            );

            string[] addresses = resolver.EnumerateFileAddresses("Pack/UI").ToArray();

            CollectionAssert.AreEqual(
                new[] { "Pack/UI/added.png", "Pack/UI/base.png", "Pack/UI/replaced.png" },
                addresses
            );
        }

        [Test]
        public void EnumerateFileAddresses_DerivedAndInheritedPacks_ReturnsLayeredUnion()
        {
            string inheritedPackRoot = Path.Combine(_contentRoot, "Packs", "Inherited");
            WriteFile(inheritedPackRoot, "UI/inherited.png", "inherited");
            WriteFile(inheritedPackRoot, "UI/replaced.png", "inherited");
            WriteFile(_packRoot, "UI/replaced.png", "derived");
            WriteFile(_packRoot, "UI/derived.png", "derived");
            ContentFileResolver resolver = new ContentFileResolver(
                _contentRoot,
                _packRoot,
                fallbackPackRootPaths: new[] { inheritedPackRoot }
            );

            string[] addresses = resolver.EnumerateFileAddresses("Pack/UI").ToArray();

            CollectionAssert.AreEqual(
                new[] { "Pack/UI/derived.png", "Pack/UI/inherited.png", "Pack/UI/replaced.png" },
                addresses
            );
        }

        [Test]
        public void EnumerateFileAddresses_PackRoot_ReturnsAllPackFiles()
        {
            WriteFile(_packRoot, "pack.xml", "pack");
            WriteFile(_packRoot, "Data/ships.xml", "ships");
            ContentFileResolver resolver = new ContentFileResolver(_contentRoot, _packRoot);

            string[] addresses = resolver.EnumerateFileAddresses("Pack/").ToArray();

            CollectionAssert.AreEqual(new[] { "Pack/Data/ships.xml", "Pack/pack.xml" }, addresses);
        }

        [Test]
        public void Discover_DuplicateID_BlocksBothCopiesAndReportsTheirFolders()
        {
            WriteMod("first-copy", "duplicate", "");
            WriteMod("second-copy", "duplicate", "");
            WriteMod("unrelated", "unrelated", "");

            ContentFileResolver resolver = ContentFileResolver.Discover(
                _contentRoot,
                _packRoot,
                "base-pack",
                "1.0.0"
            );

            Assert.That(resolver.Mods.Single().ID, Is.EqualTo("unrelated"));
            Assert.That(resolver.AvailableMods.Single().ID, Is.EqualTo("unrelated"));
            Assert.That(
                resolver.ModIssues.Single().Message,
                Does.Contain("first-copy (1.0.0)").And.Contain("second-copy (1.0.0)")
            );
        }

        [Test]
        public void ReadValidatedMod_ClientOnlyOmitted_RemainsShared()
        {
            WriteMod("shared", "shared", "");

            Assert.That(
                ContentFileResolver
                    .ReadValidatedMod(Path.Combine(_root, "Mods", "shared"))
                    .ClientOnly,
                Is.False
            );
        }

        [Test]
        public void ReadValidatedMod_ClientOnlyRoundTrip_PreservesDeclaration()
        {
            WriteMod("local", "local", "<ClientOnly>true</ClientOnly>");
            ContentModDefinition definition = ContentFileResolver.ReadValidatedMod(
                Path.Combine(_root, "Mods", "local")
            );

            ContentModDefinition restored = SerializationHelper.Deserialize<ContentModDefinition>(
                SerializationHelper.Serialize(definition)
            );

            Assert.That(restored.ClientOnly, Is.True);
        }

        [Test]
        public void Discover_UniversalPresentation_CanLoadOnUnrelatedPackReleases()
        {
            string folder = Path.Combine(_root, "Mods", "interface");
            WriteFile(
                folder,
                "pack.xml",
                "<ContentPackage Type='Mod'><ID>interface</ID><DisplayName>Interface</DisplayName>"
                    + "<Version>1.0.0</Version><ClientOnly>true</ClientOnly></ContentPackage>"
            );
            var icon = WriteFile(folder, "Content/Pack/icon.png", "custom");
            WriteFile(
                folder,
                "Content/Pack/Factions/Other/theme.xml",
                "<FactionThemes Inherit='true'/>"
            );
            foreach (var (id, version) in new[] { ("first", "1.0.0"), ("second", "2.1.0") })
            {
                var resolver = ContentFileResolver.Discover(_contentRoot, _packRoot, id, version);
                resolver.ValidateClientOnlyContent(Array.Empty<string>());
                Assert.That(resolver.ResolveFile("Pack/icon.png"), Is.EqualTo(icon));
                Assert.That(resolver.GameplayMods, Is.Empty);
            }
        }

        [TestCase("")]
        [TestCase("<ClientOnly>true</ClientOnly><BasePackID>only</BasePackID>")]
        [TestCase("<ClientOnly>true</ClientOnly><BasePackVersion>1.0.0</BasePackVersion>")]
        public void ReadValidatedMod_MissingOrPartialGameplayRequirement_IsRejected(string scope)
        {
            string folder = Path.Combine(_root, "Mods", "invalid");
            WriteFile(
                folder,
                "mod.xml",
                "<ContentModDefinition><ID>invalid</ID><DisplayName>Invalid</DisplayName>"
                    + "<Version>1.0.0</Version>"
                    + scope
                    + "</ContentModDefinition>"
            );
            Assert.Throws<InvalidDataException>(() => ContentFileResolver.ReadValidatedMod(folder));
        }

        [Test]
        public void ReadValidatedMod_ClientOnlyExtendsPack_RejectsManifest()
        {
            WriteMod(
                "local",
                "local",
                "<ClientOnly>true</ClientOnly><ExtendsPack>true</ExtendsPack>"
            );

            Assert.Throws<InvalidDataException>(() =>
                ContentFileResolver.ReadValidatedMod(Path.Combine(_root, "Mods", "local"))
            );
        }

        [Test]
        public void ForGameplay_ClientOnlyLayer_ExcludesLocalFiles()
        {
            WriteMod("shared", "shared", "");
            WriteMod("local", "local", "<ClientOnly>true</ClientOnly>");
            string shared = WriteFile(
                Path.Combine(_root, "Mods", "shared", "Content"),
                "Pack/image.png",
                "shared"
            );
            string local = WriteFile(
                Path.Combine(_root, "Mods", "local", "Content"),
                "Pack/image.png",
                "local"
            );
            ContentFileResolver resolver = ContentFileResolver.Discover(
                _contentRoot,
                _packRoot,
                "base-pack",
                "1.0.0"
            );

            Assert.That(resolver.ResolveFile("Pack/image.png"), Is.EqualTo(local));
            Assert.That(resolver.ForGameplay().ResolveFile("Pack/image.png"), Is.EqualTo(shared));
        }

        [Test]
        public void Discover_ClientOrderRules_PreserveSharedPriority()
        {
            WriteMod("first", "first", "");
            WriteMod("second", "second", "");
            WriteMod(
                "local",
                "local",
                "<ClientOnly>true</ClientOnly><LoadAfter><ModID>second</ModID></LoadAfter><LoadBefore><ModID>first</ModID></LoadBefore>"
            );
            ContentFileResolver resolver = ContentFileResolver.Discover(
                _contentRoot,
                _packRoot,
                "base-pack",
                "1.0.0",
                preferredModOrder: new[] { "first", "second", "local" }
            );

            Assert.That(
                resolver.GameplayMods.Select(mod => mod.ID),
                Is.EqualTo(new[] { "first", "second" })
            );
        }

        [Test]
        public void Discover_SharedRequiresClientOnly_BlocksSharedMod()
        {
            WriteMod("shared", "shared", "<Requires><Mod><ID>local</ID></Mod></Requires>");
            WriteMod("local", "local", "<ClientOnly>true</ClientOnly>");
            ContentFileResolver resolver = ContentFileResolver.Discover(
                _contentRoot,
                _packRoot,
                "base-pack",
                "1.0.0"
            );

            Assert.That(resolver.GameplayMods, Is.Empty);
            Assert.That(
                resolver.ModIssues.Any(issue => issue.ID == "shared" && issue.BlocksSelection),
                Is.True
            );
        }

        [Test]
        public void Discover_ClientOrderingCrossesSharedDependency_PreservesSharedMods()
        {
            WriteMod("first", "first", "<LoadBefore><ModID>second</ModID></LoadBefore>");
            WriteMod("second", "second", "");
            WriteMod(
                "local",
                "local",
                "<ClientOnly>true</ClientOnly><LoadAfter><ModID>second</ModID></LoadAfter><LoadBefore><ModID>first</ModID></LoadBefore>"
            );

            ContentFileResolver resolver = ContentFileResolver.Discover(
                _contentRoot,
                _packRoot,
                "base-pack",
                "1.0.0"
            );

            Assert.That(
                resolver.Mods.Select(mod => mod.ID),
                Is.EqualTo(new[] { "first", "second", "local" })
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Discover_ClientConflictsWithShared_PreservesSharedMod(bool applied)
        {
            WriteMod("shared", "shared", "");
            WriteMod(
                "local",
                "local",
                "<ClientOnly>true</ClientOnly><IncompatibleWith><ModID>shared</ModID></IncompatibleWith>"
            );

            ContentFileResolver resolver = ContentFileResolver.Discover(
                _contentRoot,
                _packRoot,
                "base-pack",
                "1.0.0",
                appliedModIDs: applied ? new[] { "shared", "local" } : null,
                appliedModVersions: applied ? new[] { "1.0.0", "1.0.0" } : null
            );

            Assert.That(resolver.Mods.Select(mod => mod.ID), Is.EqualTo(new[] { "shared" }));
            Assert.That(resolver.ModIssues.Single().ID, Is.EqualTo("local"));
        }

        [Test]
        public void Discover_ClientOnlyRequiresShared_LoadsBoth()
        {
            WriteMod("shared", "shared", "");
            WriteMod(
                "local",
                "local",
                "<ClientOnly>true</ClientOnly><Requires><Mod><ID>shared</ID></Mod></Requires>"
            );
            ContentFileResolver resolver = ContentFileResolver.Discover(
                _contentRoot,
                _packRoot,
                "base-pack",
                "1.0.0"
            );

            Assert.That(
                resolver.Mods.Select(mod => mod.ID),
                Is.EqualTo(new[] { "shared", "local" })
            );
        }

        [Test]
        public void GetMoveRestriction_ClientCrossesSharedLayer_RejectsMove()
        {
            WriteMod("shared", "shared", "");
            WriteMod("local", "local", "<ClientOnly>true</ClientOnly>");
            ContentFileResolver resolver = ContentFileResolver.Discover(
                _contentRoot,
                _packRoot,
                "base-pack",
                "1.0.0"
            );

            Assert.That(ContentModLoadOrder.GetMoveRestriction(resolver.Mods, 1, 0), Is.Not.Empty);
        }

        [Test]
        public void Discover_NewModHasEarlierID_AppendsWithoutChangingAppliedOrder()
        {
            WriteMod("01-alpha", "alpha", "");
            WriteMod("02-bravo", "bravo", "");
            WriteMod("03-charlie", "charlie", "");

            ContentFileResolver resolver = ContentFileResolver.Discover(
                _contentRoot,
                _packRoot,
                "base-pack",
                "1.0.0",
                preferredModOrder: new[] { "charlie", "bravo" }
            );

            Assert.That(
                resolver.Mods.Select(mod => mod.ID),
                Is.EqualTo(new[] { "charlie", "bravo", "alpha" })
            );
        }

        [Test]
        public void Discover_FirstUseOfPack_BreaksTiesByID()
        {
            WriteMod("01-charlie", "charlie", "");
            WriteMod("02-alpha", "alpha", "");

            ContentFileResolver resolver = ContentFileResolver.Discover(
                _contentRoot,
                _packRoot,
                "base-pack",
                "1.0.0",
                preferredModOrder: Array.Empty<string>()
            );

            Assert.That(
                resolver.Mods.Select(mod => mod.ID),
                Is.EqualTo(new[] { "alpha", "charlie" })
            );
        }

        [Test]
        public void Discover_NewPrerequisite_LoadsBeforeDependentWithoutMovingUnrelatedModAhead()
        {
            WriteMod("appended", "new-dependency", "<LoadBefore><ModID>first</ModID></LoadBefore>");
            WriteMod("first", "first", "");
            WriteMod("second", "second", "");

            ContentFileResolver resolver = ContentFileResolver.Discover(
                _contentRoot,
                _packRoot,
                "base-pack",
                "1.0.0",
                preferredModOrder: new[] { "first", "second" }
            );

            Assert.That(
                resolver.Mods.Select(mod => mod.ID),
                Is.EqualTo(new[] { "new-dependency", "first", "second" })
            );
        }

        [Test]
        public void Discover_NewOrderingRulesMoveAppliedModsTogether_PreservesTheirRelativeOrder()
        {
            WriteMod("first", "first", "");
            WriteMod("second", "second", "");
            WriteMod("third", "third", "");
            WriteMod(
                "alpha",
                "alpha",
                "<LoadAfter><ModID>third</ModID></LoadAfter><LoadBefore><ModID>first</ModID></LoadBefore>"
            );
            WriteMod(
                "bravo",
                "bravo",
                "<LoadAfter><ModID>second</ModID></LoadAfter><LoadBefore><ModID>first</ModID></LoadBefore>"
            );

            ContentFileResolver resolver = ContentFileResolver.Discover(
                _contentRoot,
                _packRoot,
                "base-pack",
                "1.0.0",
                preferredModOrder: new[] { "first", "second", "third" }
            );

            Assert.That(
                resolver
                    .Mods.Select(mod => mod.ID)
                    .Where(id => id is "first" or "second" or "third"),
                Is.EqualTo(new[] { "second", "third", "first" })
            );
        }

        [Test]
        public void GetMoveRestriction_MovedPastANonAdjacentDependent_ReportsTheDependency()
        {
            WriteMod("first", "first", "");
            WriteMod("second", "second", "");
            WriteMod("third", "third", "<Requires><Mod><ID>first</ID></Mod></Requires>");
            ContentFileResolver resolver = ContentFileResolver.Discover(
                _contentRoot,
                _packRoot,
                "base-pack",
                "1.0.0"
            );

            Assert.That(
                ContentModLoadOrder.GetMoveRestriction(resolver.Mods, 0, 2),
                Is.EqualTo("third requires first.")
            );
        }

        [Test]
        public void Discover_AppliedSelection_KeepsNewCompatibleModsPending()
        {
            WriteMod("applied", "applied", "");
            WriteMod("new", "new", "");

            ContentFileResolver resolver = ContentFileResolver.Discover(
                _contentRoot,
                _packRoot,
                "base-pack",
                "1.0.0",
                preferredModOrder: new[] { "applied" },
                appliedModIDs: new[] { "applied" }
            );

            Assert.That(resolver.Mods.Select(mod => mod.ID), Is.EqualTo(new[] { "applied" }));
            Assert.That(resolver.AvailableMods.Select(mod => mod.ID), Does.Contain("new"));
        }

        [Test]
        public void Discover_AppliedVersionWithAnInstalledUpdate_UsesTheRetainedRelease()
        {
            WriteMod("version-one", "example", "");
            string mods = Path.Combine(_root, "Mods");
            string retained = Path.Combine(mods, ".versions");
            Directory.CreateDirectory(retained);
            Directory.Move(
                Path.Combine(mods, "version-one"),
                Path.Combine(retained, "version-one")
            );
            WriteMod("version-two", "example", "");
            string manifest = Path.Combine(mods, "version-two", "mod.xml");
            File.WriteAllText(
                manifest,
                File.ReadAllText(manifest)
                    .Replace("<Version>1.0.0</Version>", "<Version>2.0.0</Version>")
            );

            ContentFileResolver resolver = ContentFileResolver.Discover(
                _contentRoot,
                _packRoot,
                "base-pack",
                "1.0.0",
                appliedModIDs: new[] { "example" },
                appliedModVersions: new[] { "1.0.0" }
            );

            Assert.That(resolver.Mods.Single().Version, Is.EqualTo("1.0.0"));
            Assert.That(resolver.AvailableMods.Single().Version, Is.EqualTo("2.0.0"));
        }

        [Test]
        public void DescribeModOverrides_OrderedSparseSettings_ReportsWinningValue()
        {
            const string address = "Pack/Data/ships.xml";
            WriteFile(_packRoot, "Data/ships.xml", "<Ships><Cost>5</Cost></Ships>");
            WriteMod("alpha", "alpha", "");
            WriteFile(
                Path.Combine(_root, "Mods", "alpha", "Content"),
                address,
                "<Ships Inherit='true'><Cost>20</Cost></Ships>"
            );
            WriteMod("bravo", "bravo", "");
            WriteFile(
                Path.Combine(_root, "Mods", "bravo", "Content"),
                address,
                "<Ships Inherit='true'><Cost>25</Cost></Ships>"
            );

            ContentFileResolver resolver = ContentFileResolver.Discover(
                _contentRoot,
                _packRoot,
                "base-pack",
                "1.0.0",
                preferredModOrder: new[] { "bravo", "alpha" }
            );

            Assert.That(
                resolver.DescribeModOverrides()["bravo"].Single(),
                Does.Contain("alpha").And.Contain("Cost to 20")
            );
        }

        [Test]
        public void Discover_MalformedArtworkAliasMap_KeepsOtherModsAvailable()
        {
            WriteMod("invalid", "invalid", "");
            WriteMod("valid", "valid", "");
            WriteFile(
                Path.Combine(_root, "Mods", "invalid", "Content"),
                "Pack/" + ContentArtworkAliases.FileName,
                "<InvalidArtworkAliases/>"
            );

            ContentFileResolver resolver = ContentFileResolver.Discover(
                _contentRoot,
                _packRoot,
                "base-pack",
                "1.0.0"
            );

            Assert.That(
                resolver.AvailableMods.Select(mod => mod.ID),
                Is.EqualTo(new[] { "valid" })
            );
            Assert.That(resolver.ModIssues.Single().Message, Does.Contain("invalid root"));
        }

        [Test]
        public void DescribeModOverrides_ArtworkAliases_ReportsOnlyChangedTargets()
        {
            WriteMod("alpha", "alpha", "");
            WriteMod("bravo", "bravo", "");
            string address = "Pack/" + ContentArtworkAliases.FileName;
            WriteFile(
                Path.Combine(_root, "Mods", "alpha", "Content"),
                address,
                "<ArtworkAliases><Image From='Pack/shared' To='Pack/first'/>"
                    + "<Image From='Pack/alpha' To='Pack/second'/></ArtworkAliases>"
            );
            WriteFile(
                Path.Combine(_root, "Mods", "bravo", "Content"),
                address,
                "<ArtworkAliases><Image From='Pack/shared' To='Pack/third'/>"
                    + "<Image From='Pack/bravo' To='Pack/fourth'/></ArtworkAliases>"
            );

            ContentFileResolver resolver = ContentFileResolver.Discover(
                _contentRoot,
                _packRoot,
                "base-pack",
                "1.0.0"
            );

            Assert.That(
                resolver.DescribeModOverrides()["alpha"],
                Is.EqualTo(new[] { "bravo overrides Pack/shared." })
            );
        }

        [Test]
        public void Discover_RequiredModWouldLoadLater_LoadsRequirementFirst()
        {
            WriteMod(
                "01-patch",
                "patch",
                "<Requires><Mod><ID>base-mod</ID><Version>1.0.0</Version></Mod></Requires>"
            );
            WriteMod("02-base", "base-mod", "");

            ContentFileResolver resolver = ContentFileResolver.Discover(
                _contentRoot,
                _packRoot,
                "base-pack",
                "1.0.0"
            );

            CollectionAssert.AreEqual(
                new[] { "base-mod", "patch" },
                resolver.Mods.Select(mod => mod.ID)
            );
        }

        [Test]
        public void Discover_MissingRequirement_KeepsModAvailableWithReason()
        {
            WriteMod("patch", "patch", "<Requires><Mod><ID>base-mod</ID></Mod></Requires>");

            ContentFileResolver resolver = ContentFileResolver.Discover(
                _contentRoot,
                _packRoot,
                "base-pack",
                "1.0.0"
            );

            Assert.That(resolver.AvailableMods.Single().ID, Is.EqualTo("patch"));
            Assert.That(resolver.Mods, Is.Empty);
            Assert.That(resolver.ModIssues.Single().Message, Does.Contain("base-mod"));
        }

        [Test]
        public void Discover_ModOrderCycle_LeavesAnUnrelatedModActive()
        {
            WriteMod("first", "first", "<LoadAfter><ModID>second</ModID></LoadAfter>");
            WriteMod("second", "second", "<LoadAfter><ModID>first</ModID></LoadAfter>");
            WriteMod("unrelated", "unrelated", "");

            ContentFileResolver resolver = ContentFileResolver.Discover(
                _contentRoot,
                _packRoot,
                "base-pack",
                "1.0.0"
            );

            Assert.That(resolver.Mods.Single().ID, Is.EqualTo("unrelated"));
            Assert.That(
                resolver.ModIssues.Select(issue => issue.ID),
                Is.EquivalentTo(new[] { "first", "second" })
            );
        }

        [Test]
        public void Discover_IncompatibleMods_BecomeLoadableWhenOneIsDisabled()
        {
            WriteMod(
                "first",
                "first",
                "<IncompatibleWith><ModID>second</ModID></IncompatibleWith>"
            );
            WriteMod("second", "second", "");

            ContentFileResolver both = ContentFileResolver.Discover(
                _contentRoot,
                _packRoot,
                "base-pack",
                "1.0.0"
            );
            ContentFileResolver one = ContentFileResolver.Discover(
                _contentRoot,
                _packRoot,
                "base-pack",
                "1.0.0",
                new[] { "second" }
            );

            Assert.That(both.Mods, Is.Empty);
            Assert.That(one.Mods.Single().ID, Is.EqualTo("first"));
        }

        [Test]
        public void Discover_CompatibleMod_LoadsDefinitionAndContent()
        {
            WriteFile(_packRoot, "Data/ships.xml", "base");
            string modRoot = Path.Combine(_root, "Mods", "ShipRebalance");
            WriteFile(
                modRoot,
                "mod.xml",
                "<ContentModDefinition><ID>ship-rebalance</ID><Version>1.0.0</Version>"
                    + "<DisplayName>Ship Rebalance</DisplayName><BasePackID>base-pack</BasePackID>"
                    + "<BasePackVersion>1.0.0</BasePackVersion>"
                    + "</ContentModDefinition>"
            );
            string modFile = WriteFile(modRoot, "Content/Pack/Data/ships.xml", "mod");

            ContentFileResolver resolver = ContentFileResolver.Discover(
                _contentRoot,
                _packRoot,
                "base-pack",
                "1.0.0"
            );

            Assert.AreEqual(1, resolver.Mods.Count);
            Assert.AreEqual("ship-rebalance", resolver.Mods[0].ID);
            Assert.AreEqual(modFile, resolver.ResolveFile("Pack/Data/ships.xml"));
        }

        [Test]
        public void Discover_DisabledCompatibleMod_ListsButDoesNotLoadMod()
        {
            WriteFile(_packRoot, "Data/ships.xml", "base");
            string modRoot = Path.Combine(_root, "Mods", "ShipRebalance");
            WriteFile(
                modRoot,
                "mod.xml",
                "<ContentModDefinition><ID>ship-rebalance</ID><Version>1.0.0</Version>"
                    + "<DisplayName>Ship Rebalance</DisplayName><BasePackID>base-pack</BasePackID>"
                    + "<BasePackVersion>1.0.0</BasePackVersion>"
                    + "</ContentModDefinition>"
            );
            WriteFile(modRoot, "Content/Pack/Data/ships.xml", "mod");

            ContentFileResolver resolver = ContentFileResolver.Discover(
                _contentRoot,
                _packRoot,
                "base-pack",
                "1.0.0",
                new[] { "ship-rebalance" }
            );

            Assert.IsEmpty(resolver.Mods);
            Assert.AreEqual("ship-rebalance", resolver.AvailableMods.Single().ID);
            Assert.AreEqual("base", File.ReadAllText(resolver.ResolveFile("Pack/Data/ships.xml")));
        }

        [Test]
        public void Discover_ModForDifferentPackVersion_IgnoresDefinition()
        {
            string modRoot = Path.Combine(_root, "Mods", "ShipRebalance");
            WriteFile(
                modRoot,
                "mod.xml",
                "<ContentModDefinition><ID>ship-rebalance</ID><Version>1.0.0</Version>"
                    + "<DisplayName>Ship Rebalance</DisplayName><BasePackID>base-pack</BasePackID>"
                    + "<BasePackVersion>2.0.0</BasePackVersion>"
                    + "</ContentModDefinition>"
            );

            ContentFileResolver resolver = ContentFileResolver.Discover(
                _contentRoot,
                _packRoot,
                "base-pack",
                "1.0.0"
            );

            Assert.IsEmpty(resolver.AvailableMods);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Discover_ContentPackFolder_DoesNotReportModIssues(bool malformed)
        {
            string packRoot = Path.Combine(_root, "Mods", "UserPack");
            WriteFile(
                packRoot,
                "pack.xml",
                malformed
                    ? "<ContentPack>"
                    : "<ContentPack><ID>user-pack</ID><Version>1.0.0</Version>"
                        + "<BasePackID>base-pack</BasePackID></ContentPack>"
            );

            ContentFileResolver resolver = ContentFileResolver.Discover(
                _contentRoot,
                _packRoot,
                "base-pack",
                "1.0.0"
            );

            Assert.IsEmpty(resolver.Mods);
            Assert.IsEmpty(resolver.AvailableMods);
            Assert.IsEmpty(resolver.ModIssues);
        }

        [Test]
        public void Discover_InvalidDefinitions_SkipsThemAndLoadsValidMod()
        {
            Directory.CreateDirectory(Path.Combine(_root, "Mods", "MissingDefinition"));
            string incompleteModRoot = Path.Combine(_root, "Mods", "Incomplete");
            WriteFile(
                incompleteModRoot,
                "mod.xml",
                "<ContentModDefinition><ID>incomplete</ID><Version>1.0.0</Version>"
                    + "<DisplayName>Incomplete</DisplayName><BasePackID>base-pack</BasePackID>"
                    + "</ContentModDefinition>"
            );
            string malformedModRoot = Path.Combine(_root, "Mods", "Malformed");
            WriteFile(malformedModRoot, "mod.xml", "<ContentModDefinition><ID>malformed</ID>");
            WriteFile(malformedModRoot, "pack.xml", "<ContentPack/>");
            string validModRoot = Path.Combine(_root, "Mods", "Valid");
            WriteFile(validModRoot, "pack.xml", "<ContentPack/>");
            WriteFile(
                validModRoot,
                "mod.xml",
                "<ContentModDefinition><ID>valid</ID><Version>1.0.0</Version>"
                    + "<DisplayName>Valid</DisplayName><BasePackID>base-pack</BasePackID>"
                    + "<BasePackVersion>1.0.0</BasePackVersion>"
                    + "</ContentModDefinition>"
            );
            string validFile = WriteFile(validModRoot, "Content/Pack/Data/ships.xml", "valid");

            ContentFileResolver resolver = ContentFileResolver.Discover(
                _contentRoot,
                _packRoot,
                "base-pack",
                "1.0.0"
            );

            CollectionAssert.AreEqual(new[] { "valid" }, resolver.Mods.Select(mod => mod.ID));
            CollectionAssert.AreEqual(
                new[] { "valid" },
                resolver.AvailableMods.Select(mod => mod.ID)
            );
            Assert.AreEqual(3, resolver.ModIssues.Count);
            ContentModIssue incomplete = resolver.ModIssues.Single(issue =>
                issue.ID == "incomplete"
            );
            Assert.AreEqual("Incomplete", incomplete.DisplayName);
            StringAssert.Contains("BasePackVersion", incomplete.Message);
            ContentModIssue malformed = resolver.ModIssues.Single(issue => issue.ID == "Malformed");
            Assert.AreEqual("Malformed", malformed.DisplayName);
            Assert.IsNotEmpty(malformed.Message);
            ContentModIssue missing = resolver.ModIssues.Single(issue =>
                issue.ID == "MissingDefinition"
            );
            StringAssert.Contains("mod.xml", missing.Message);
            Assert.AreEqual(validFile, resolver.ResolveFile("Pack/Data/ships.xml"));
        }

        [Test]
        public void ResolveFile_AddressCrossesScope_ThrowsArgumentException()
        {
            ContentFileResolver resolver = new ContentFileResolver(_contentRoot, _packRoot);

            Assert.Throws<ArgumentException>(() =>
                resolver.ResolveFile("Application/../Pack/Data/ships.xml")
            );
        }

        [Test]
        public void ResolveFile_AddressLeavesPackRoot_ThrowsArgumentException()
        {
            ContentFileResolver resolver = new ContentFileResolver(_contentRoot, _packRoot);

            Assert.Throws<ArgumentException>(() => resolver.ResolveFile("Pack/../../outside.xml"));
        }

        [Test]
        public void ResolveFile_BackslashAddress_UsesPlatformPathHandling()
        {
            string baseFile = WriteFile(_packRoot, "Data/ships.xml", "base");
            ContentFileResolver resolver = new ContentFileResolver(_contentRoot, _packRoot);

            Assert.AreEqual(baseFile, resolver.ResolveFile(@"Pack\Data\ships.xml"));
        }

        [Test]
        public void Discover_UnrelatedIncompleteMod_IgnoresDefinition()
        {
            string modRoot = Path.Combine(_root, "Mods", "Unrelated");
            WriteFile(
                modRoot,
                "mod.xml",
                "<ContentModDefinition><BasePackID>other-pack</BasePackID>"
                    + "</ContentModDefinition>"
            );

            ContentFileResolver resolver = ContentFileResolver.Discover(
                _contentRoot,
                _packRoot,
                "base-pack",
                "1.0.0"
            );

            Assert.IsEmpty(resolver.Mods);
        }

        [TestCase("voice.wav", true)]
        [TestCase("voice.ogg", true)]
        [TestCase("voice.mp3", true)]
        [TestCase("portrait.png", false)]
        public void DirectoryExists_PackApplicationFolder_OnlyRecognizesRecordings(
            string file,
            bool expected
        )
        {
            WriteFile(_packRoot, "Application/Voices/" + file, "content");
            var resolver = new ContentFileResolver(_contentRoot, _packRoot);

            Assert.That(resolver.DirectoryExists("Application/Voices"), Is.EqualTo(expected));
        }

        [Test]
        public void EnumerateFileAddresses_ApplicationFolder_CombinesOnlyPlayablePackOverrides()
        {
            WriteFile(_contentRoot, "Application/Voices/card.png", "installed");
            WriteFile(_packRoot, "Application/Voices/hidden.png", "unavailable");
            WriteFile(_packRoot, "Application/Voices/shared.wav", "base");
            string derived = Path.Combine(_root, "Derived");
            WriteFile(derived, "Application/Voices/shared.wav", "override");
            WriteFile(derived, "Application/Voices/Other/new.ogg", "derived");
            var resolver = new ContentFileResolver(
                _contentRoot,
                derived,
                fallbackPackRootPaths: new[] { _packRoot }
            );

            CollectionAssert.AreEquivalent(
                new[]
                {
                    "Application/Voices/card.png",
                    "Application/Voices/shared.wav",
                    "Application/Voices/Other/new.ogg",
                },
                resolver.EnumerateFileAddresses("Application/Voices")
            );
        }

        [Test]
        public void ResolveFile_ApplicationSoundInDerivedPack_PrefersItsRecording()
        {
            const string address = ApplicationSounds.ChatReceived;
            WriteFile(_contentRoot, address + ".wav", "application");
            WriteFile(_packRoot, address + ".wav", "base");
            string derived = Path.Combine(_root, "Derived");
            string expected = WriteFile(derived, address + ".wav", "derived");
            var resolver = new ContentFileResolver(
                _contentRoot,
                derived,
                fallbackPackRootPaths: new[] { _packRoot }
            );

            Assert.That(
                resolver.ResolveFile(address, ".wav", ".ogg", ".mp3"),
                Is.EqualTo(expected)
            );
        }

        [Test]
        public void ResolveFileAfterChange_AddedOverride_PredictsTheSelectedLayerWithoutWriting()
        {
            const string address = ApplicationSounds.Select;
            string current = WriteFile(_contentRoot, address + ".wav", "installed");
            string proposed = Path.Combine(_packRoot, address + ".ogg");
            var resolver = new ContentFileResolver(_contentRoot, _packRoot);

            string next = resolver.ResolveFileAfterChange(
                address,
                proposed,
                true,
                new[] { ".wav", ".ogg" }
            );

            Assert.That(next, Is.EqualTo(Path.GetFullPath(proposed)));
            Assert.That(resolver.ResolveFile(address, ".wav", ".ogg"), Is.EqualTo(current));
        }

        [Test]
        public void ResolveFileAfterChange_RemovedPreferredFormat_UsesNextFileInSameLayer()
        {
            const string address = ApplicationSounds.Select;
            string current = WriteFile(_packRoot, address + ".wav", "wave");
            string alternate = WriteFile(_packRoot, address + ".ogg", "ogg");
            var resolver = new ContentFileResolver(_contentRoot, _packRoot);

            string next = resolver.ResolveFileAfterChange(
                address,
                current,
                false,
                new[] { ".wav", ".ogg" }
            );

            Assert.That(next, Is.EqualTo(alternate));
            Assert.That(File.Exists(current), Is.True);
        }

        [Test]
        public void ResolveFileLayers_SharedRecording_ReturnsApplicationPackAndModInOrder()
        {
            const string address = ApplicationSounds.Select + ".wav";
            string mod = Path.Combine(_root, "Mod", "Content");
            string application = WriteFile(_contentRoot, address, "application");
            string pack = WriteFile(_packRoot, address, "pack");
            string replacement = WriteFile(mod, address, "mod");
            var resolver = new ContentFileResolver(_contentRoot, _packRoot, new[] { mod });

            CollectionAssert.AreEqual(
                new[] { application, pack, replacement },
                resolver.ResolveFileLayers(address)
            );
        }

        [Test]
        public void ResolveFileLayers_MixedAudioFormats_ReturnsThePreferredRecordingInEachLayer()
        {
            const string address = ApplicationSounds.Select;
            string mod = Path.Combine(_root, "Mod", "Content");
            string application = WriteFile(_contentRoot, address + ".wav", "application");
            string pack = WriteFile(_packRoot, address + ".ogg", "pack");
            WriteFile(_packRoot, address + ".mp3", "second format");
            string replacement = WriteFile(mod, address + ".mp3", "mod");
            var resolver = new ContentFileResolver(_contentRoot, _packRoot, new[] { mod });

            CollectionAssert.AreEqual(
                new[] { application, pack, replacement },
                resolver.ResolveFileLayers(address, ".wav", ".ogg", ".mp3")
            );
        }

        [Test]
        public void ResolveFile_ApplicationImageInPack_KeepsTheInstalledImage()
        {
            const string address = "Application/Icons/button";
            string original = WriteFile(_contentRoot, address + ".png", "application");
            WriteFile(_packRoot, address + ".png", "pack");
            var resolver = new ContentFileResolver(_contentRoot, _packRoot);

            Assert.That(resolver.ResolveFile(address, ".png"), Is.EqualTo(original));
        }

        /// <summary>
        /// Installs a draft at a different version from the exact release required by the working mod.
        /// </summary>
        private void WriteNewerHelperDraft()
        {
            WriteMod("draft", "helper", "");
            Directory.Move(Path.Combine(_root, "Mods"), Path.Combine(_root, "Projects"));
            string path = Path.Combine(_root, "Projects", "draft", "mod.xml");
            var manifest = XElement.Load(path);
            manifest.SetElementValue("Version", "2.0.0");
            manifest.Save(path);
        }

        /// <summary>
        /// Installs a compatible mod with the supplied relationship metadata.
        /// </summary>
        /// <param name="folder">The installation folder.</param>
        /// <param name="id">The mod identity.</param>
        /// <param name="relationships">The authored dependency and ordering XML.</param>
        private void WriteMod(string folder, string id, string relationships)
        {
            WriteFile(
                Path.Combine(_root, "Mods", folder),
                "mod.xml",
                $"<ContentModDefinition><ID>{id}</ID><DisplayName>{id}</DisplayName><Version>1.0.0</Version>"
                    + $"<BasePackID>base-pack</BasePackID><BasePackVersion>1.0.0</BasePackVersion>{relationships}</ContentModDefinition>"
            );
        }

        /// <summary>
        /// Writes one test file beneath an isolated content root.
        /// </summary>
        /// <param name="basePath">The absolute base directory.</param>
        /// <param name="relativePath">The relative file path.</param>
        /// <param name="contents">The file contents.</param>
        /// <returns>The absolute written file path.</returns>
        private static string WriteFile(string basePath, string relativePath, string contents)
        {
            string normalizedRelativePath = relativePath
                .Replace('/', Path.DirectorySeparatorChar)
                .Replace('\\', Path.DirectorySeparatorChar);
            string path = Path.Combine(basePath, normalizedRelativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, contents);
            return path;
        }
    }
}
