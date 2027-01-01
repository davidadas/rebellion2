using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using Rebellion.Modding;

namespace Rebellion.Tests.App
{
    public sealed class CodeModStartupTests
    {
        private CodeModApprovals _approvals;
        private CodeModStartup _startup;
        private string _profile;

        /// <summary>
        /// Keeps the source approvals and any test launch profiles in a temporary directory.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _profile = Path.Combine(
                Path.GetTempPath(),
                "code-startup-" + Guid.NewGuid().ToString("N")
            );
            Directory.CreateDirectory(_profile);
            _approvals = new CodeModApprovals(_profile);
            _startup = new CodeModStartup(_approvals);
        }

        /// <summary>
        /// Removes the fixture's profiles and temporary content.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            Directory.Delete(_profile, true);
        }

        [Test]
        public void FilterSelection_ChangedCode_RemovesItsDependentsAndKeepsUnrelatedMods()
        {
            ContentPack pack = TestPackFixture.Install(Path.Combine(_profile, "Content"));
            string dll = AddMod(pack, "raid");
            AddMod(pack, "dependent", "raid");
            AddMod(pack, "independent");
            TestPackFixture.WriteAssembly(dll, "first");
            ContentPack before = ContentPackLoader.OpenActive(pack.ContentRootPath);
            Assert.AreEqual(3, before.FileResolver.Mods.Count);
            _approvals.Pending(before.CodeMods).Approve();
            Assert.AreSame(before, _startup.FilterSelection(before));
            TestPackFixture.WriteAssembly(dll, "replacement");
            ContentPack after = _startup.FilterSelection(
                ContentPackLoader.OpenActive(pack.ContentRootPath)
            );
            CollectionAssert.AreEqual(
                new[] { "independent" },
                after.FileResolver.Mods.Select(mod => mod.ID)
            );
            Assert.IsEmpty(after.CodeMods);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void FilterSelection_UnapprovedCode_KeepsUnrelatedProjectSource(bool installedCopy)
        {
            ContentPack pack = TestPackFixture.Install(Path.Combine(_profile, "Content"));
            TestPackFixture.WriteAssembly(AddMod(pack, "raid"), "unapproved");
            AddMod(pack, "independent");
            string installed = Path.Combine(
                ContentFileResolver.ResolveModsRootPath(pack.ContentRootPath),
                "independent"
            );
            string projects = ContentFileResolver.ResolveProjectsRootPath(pack.ContentRootPath);
            Directory.CreateDirectory(projects);
            Directory.Move(installed, Path.Combine(projects, "draft"));
            if (installedCopy)
                AddMod(pack, "independent");
            var chosen = ContentPackLoader.OpenDefaultScenario(
                pack.ContentRootPath,
                pack.Definition.ID,
                Array.Empty<string>(),
                new[] { "raid", "independent" },
                appliedModVersions: new[] { "1.0.0", "1.0.0" },
                modProjectFolders: new[] { "", "draft" }
            );

            var filtered = _startup.FilterSelection(chosen);

            Assert.That(filtered.FileResolver.Mods.Single().ProjectFolder, Is.EqualTo("draft"));
            Assert.IsEmpty(filtered.CodeMods);
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task FilterSelection_InstalledAssemblyMissing_RejectsOnlyIncompleteModAsync(
            bool removeDirectory
        )
        {
            string content = Path.Combine(_profile, "Content");
            var pack = TestPackFixture.Install(content);
            string dll = AddMod(pack, "raid");
            TestPackFixture.WriteAssembly(dll, "approved");
            string source = Path.Combine(_profile, "source");
            Directory.Move(Directory.GetParent(Path.GetDirectoryName(dll)).FullName, source);
            string archive = Path.Combine(_profile, "raid.zip");
            ZipFile.CreateFromDirectory(source, archive);
            var store = new ModPackageStore(content, new ThunderstoreClient());
            await store.InstallLocalAsync(
                archive,
                Array.Empty<string>(),
                null,
                CancellationToken.None
            );
            AddMod(pack, "independent");
            var installed = ContentPackLoader.OpenActive(content);
            _approvals.Remember(installed.CodeMods.Single());
            Assert.AreSame(installed, _startup.FilterSelection(installed));
            int index = installed.FileResolver.Mods.ToList().FindIndex(mod => mod.ID == "raid");
            string folder = installed.FileResolver.GetAssemblyDirectory(index);
            File.Delete(Path.Combine(folder, "Mod.dll"));
            if (removeDirectory)
                Directory.Delete(folder);

            var incomplete = ContentPackLoader.OpenActive(content);
            var filtered = _startup.FilterSelection(incomplete);

            Assert.AreEqual("independent", filtered.FileResolver.Mods.Single().ID);
            var failure = Assert.Throws<InvalidDataException>(() =>
                CodeMod.Read(incomplete.FileResolver)
            );
            StringAssert.Contains("raid", failure.Message);
            StringAssert.Contains("missing", failure.Message);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void FilterSelection_ChangedAssemblyName_PreservesApprovedMod(bool changedFirst)
        {
            var pack = TestPackFixture.Install(Path.Combine(_profile, "Content"));
            string changed = AddMod(pack, changedFirst ? "alpha" : "zulu");
            string approved = AddMod(pack, "patrol");
            File.Copy(typeof(CodeModStartupTests).Assembly.Location, changed);
            TestPackFixture.WriteAssembly(approved, "approved");
            var initial = ContentPackLoader.OpenActive(pack.ContentRootPath);
            foreach (var mod in initial.CodeMods)
                _approvals.Remember(mod);
            Assert.AreEqual(changedFirst, initial.CodeMods[0].Manifest.ID != "patrol");

            File.Copy(approved, changed, true);
            var filtered = _startup.FilterSelection(
                ContentPackLoader.OpenActive(pack.ContentRootPath)
            );

            Assert.AreEqual("patrol", filtered.FileResolver.Mods.Single().ID);
            Assert.IsNull(_approvals.Pending(filtered.CodeMods));
        }

        [Test]
        public void FilterSelection_ChangedDependency_DoesNotReserveDependentAssemblyName()
        {
            var pack = TestPackFixture.Install(Path.Combine(_profile, "Content"));
            string first = AddMod(pack, "alpha");
            string dependent = AddMod(pack, "beta", "alpha");
            string independent = AddMod(pack, "patrol");
            File.Copy(typeof(CodeModStartupTests).Assembly.Location, first);
            TestPackFixture.WriteAssembly(dependent, "approved");
            TestPackFixture.WriteAssembly(independent, "approved");
            var candidate = ContentPackLoader.OpenActive(pack.ContentRootPath);
            foreach (var mod in candidate.FileResolver.Mods.Where(mod => mod.ID != "alpha"))
                _approvals.Remember(new CodeMod(mod, mod.ID == "beta" ? dependent : independent));

            var filtered = _startup.FilterSelection(candidate);

            Assert.AreEqual("patrol", filtered.FileResolver.Mods.Single().ID);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void FilterSelection_UnusableCode_PreservesSelectedScenario(bool duplicateDll)
        {
            ContentPack pack = TestPackFixture.Install(Path.Combine(_profile, "Content"));
            string dll = AddMod(pack, "raid");
            TestPackFixture.WriteAssembly(dll, "new");
            if (duplicateDll)
                File.WriteAllText(Path.Combine(Path.GetDirectoryName(dll), "Old.dll"), "old");
            string file = Path.Combine(pack.PackRootPath, "pack.xml");
            string scenario = Path.Combine(
                pack.PackRootPath,
                "Scenarios",
                "Standard",
                "scenario.xml"
            );
            File.WriteAllText(
                Path.Combine(Path.GetDirectoryName(scenario), "second.xml"),
                File.ReadAllText(scenario).Replace("<ID>standard</ID>", "<ID>second</ID>")
            );
            File.WriteAllText(
                file,
                File.ReadAllText(file)
                    .Replace(
                        "</ScenarioPaths>",
                        "<Path>Scenarios/Standard/second.xml</Path></ScenarioPaths>"
                    )
            );
            var chosen = ContentPackLoader.OpenActive(
                pack.ContentRootPath,
                pack.Definition.ID,
                "second",
                null
            );

            var filtered = _startup.FilterSelection(chosen);

            Assert.IsEmpty(filtered.CodeMods);
            Assert.AreEqual("second", filtered.Scenario.ID);
        }

        [Test]
        public void PrepareProfile_DataModSharesDependencyName_IdentifiesTheCodeMod()
        {
            var pack = TestPackFixture.Install(Path.Combine(_profile, "Content"));
            TestPackFixture.WriteAssembly(AddMod(pack, "raid", name: "Recon"), "code");
            AddMod(pack, "ships", requires: "raid", name: "Recon");
            var selected = ContentPackLoader.OpenActive(pack.ContentRootPath);

            var pending = _startup.PrepareProfile(selected, Path.Combine(_profile, "Test"));

            Assert.AreEqual("raid", pending.Mod.Manifest.ID);
            StringAssert.EndsWith(
                "Enable \u201craid\u201d?",
                CodeModApprovalPrompt.Format(pending)
            );
        }

        [Test]
        public void PrepareProfile_ApprovedSnapshot_TransfersOnlyMatchingCode()
        {
            var pack = TestPackFixture.WithCodeMod(
                TestPackFixture.Install(Path.Combine(_profile, "Content"))
            );
            string profile = Path.Combine(_profile, "Test");
            var pending = _startup.PrepareProfile(pack, profile);
            Assert.IsNotNull(pending);
            Assert.IsFalse(Directory.Exists(profile));
            pending.Approve();

            string replacementPath = Path.Combine(_profile, "replacement.dll");
            TestPackFixture.WriteAssembly(replacementPath, "changed");
            var replacement = new CodeMod(pack.CodeMods.Single().Manifest, replacementPath);
            _approvals.Remember(replacement);
            Assert.IsNull(_startup.PrepareProfile(pack, profile));

            var isolated = new CodeModApprovals(profile);
            Assert.IsNull(isolated.Pending(pack.CodeMods));
            Assert.IsNotNull(isolated.Pending(new[] { replacement }));
        }

        [TestCase("dependency", "raid")]
        [TestCase("raid", "dependency")]
        public void PrepareProfile_PartiallyApprovedSelection_CopiesNothingUntilAllAreApproved(
            string approvedID,
            string pendingID
        )
        {
            var pack = TestPackFixture.Install(Path.Combine(_profile, "Content"));
            TestPackFixture.WriteAssembly(AddMod(pack, "dependency"), "dependency");
            File.Copy(
                typeof(CodeModStartupTests).Assembly.Location,
                AddMod(pack, "raid", "dependency")
            );
            var candidate = ContentPackLoader.OpenActive(pack.ContentRootPath);
            _approvals.Remember(candidate.CodeMods.Single(mod => mod.Manifest.ID == approvedID));
            string profile = Path.Combine(_profile, "Test");

            var pending = _startup.PrepareProfile(candidate, profile);

            Assert.AreEqual(pendingID, pending.Mod.Manifest.ID);
            Assert.IsFalse(Directory.Exists(profile));
            pending.Approve();
            Assert.IsNull(_startup.PrepareProfile(candidate, profile));
            Assert.IsNull(new CodeModApprovals(profile).Pending(candidate.CodeMods));
        }

        /// <summary>
        /// Installs one gameplay manifest and returns its DLL destination.
        /// </summary>
        /// <param name="pack">The base pack.</param>
        /// <param name="id">The mod identity.</param>
        /// <param name="requires">An optional required gameplay mod.</param>
        /// <param name="name">The display name, defaulting to the ID.</param>
        /// <returns>The mod's assembly path.</returns>
        private static string AddMod(
            ContentPack pack,
            string id,
            string requires = null,
            string name = null
        )
        {
            string folder = Path.Combine(
                ContentFileResolver.ResolveModsRootPath(pack.ContentRootPath),
                id
            );
            Directory.CreateDirectory(Path.Combine(folder, "Assemblies"));
            string requirement =
                requires == null ? "" : $"<Requires><Mod><ID>{requires}</ID></Mod></Requires>";
            File.WriteAllText(
                Path.Combine(folder, "mod.xml"),
                $"<ContentModDefinition><ID>{id}</ID><DisplayName>{name ?? id}</DisplayName><Version>1.0.0</Version><BasePackID>{pack.Definition.ID}</BasePackID><BasePackVersion>{pack.Definition.Version}</BasePackVersion>{requirement}</ContentModDefinition>"
            );
            return Path.Combine(folder, "Assemblies", "Mod.dll");
        }
    }
}
