using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Rebellion.Modding;

namespace Rebellion.Tests.Managers
{
    public sealed class CodeModApprovalsTests
    {
        private CodeModApprovals _approvals;
        private string _file;
        private string _profile;

        /// <summary>
        /// Gives each test its own player preference and temporary DLL.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _profile = Path.Combine(
                Path.GetTempPath(),
                "code-test-" + Guid.NewGuid().ToString("N")
            );
            Directory.CreateDirectory(_profile);
            _approvals = new CodeModApprovals(_profile);
            _file = Path.Combine(_profile, "test.dll");
        }

        /// <summary>
        /// Removes only the test's preferences and file.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            Directory.Delete(_profile, true);
        }

        [Test]
        public void Remember_ChangedCodeVersionOrIdentity_RequiresFreshChoice()
        {
            var mod = ReadMod();
            Assert.IsNotNull(_approvals.Pending(new[] { mod }));
            _approvals.Remember(mod);
            var restarted = new CodeModApprovals(_profile);
            Assert.IsNull(restarted.Pending(new[] { ReadMod() }));
            Assert.IsNotNull(restarted.Pending(new[] { ReadMod(id: "another") }));
            Assert.IsNotNull(restarted.Pending(new[] { ReadMod(version: "2.0.0") }));
            Assert.IsNotNull(restarted.Pending(new[] { ReadMod(bytes: "changed") }));
            restarted.ForgetAll();
            Assert.IsNotNull(new CodeModApprovals(_profile).Pending(new[] { mod }));
        }

        [Test]
        public void ForgetAll_MultipleRememberedMods_ClearsOnlyExecutableChoices()
        {
            var first = ReadMod();
            var second = ReadMod(id: "another");
            _approvals.Remember(first);
            _approvals.Remember(second);
            string other = Path.Combine(_profile, "user-settings.json");
            File.WriteAllText(other, "preserved");
            Assert.IsTrue(_approvals.HasApprovals);
            _approvals.ForgetAll();
            Assert.IsFalse(_approvals.HasApprovals);
            Assert.IsNotNull(_approvals.Pending(new[] { first }));
            Assert.IsNotNull(_approvals.Pending(new[] { second }));
            Assert.AreEqual("preserved", File.ReadAllText(other));
        }

        [Test]
        public void Prompt_ManifestWithExtraLines_ShowsIdentityAndBothActions()
        {
            var mod = ReadMod(name: "Patrol\n\u202eShips");
            string prompt = CodeModApprovals.Prompt(mod);
            StringAssert.Contains("Patrol Ships", prompt);
            StringAssert.Contains("1.0.0", prompt);
            StringAssert.Contains(mod.Digest[..12], prompt);
            StringAssert.Contains(
                "This mod includes executable code. Only run it if you trust the source.",
                prompt
            );
            StringAssert.Contains("Yes \u2014 Enable and remember this choice.", prompt);
            StringAssert.Contains("No \u2014 Leave disabled.", prompt);
            Assert.AreEqual(5, prompt.Split('\n').Length);
        }

        [TestCase(null)]
        [TestCase(" \n\u202e")]
        public void Prompt_EmptyDisplayName_FallsBackToModId(string name)
        {
            StringAssert.StartsWith(
                "Enable \u201craid\u201d?",
                CodeModApprovals.Prompt(ReadMod(name: name))
            );
        }

        [Test]
        public void Prompt_LongManifestValues_KeepWarningAndActionsVisible()
        {
            var mod = ReadMod(name: new string('W', 400), version: new string('9', 80) + "\nYes");
            string[] lines = CodeModApprovals.Prompt(mod).Split('\n');
            Assert.AreEqual(5, lines.Length);
            StringAssert.Contains(new string('W', 31) + "\u2026", lines[0]);
            StringAssert.Contains(new string('9', 15) + "\u2026", lines[1]);
            StringAssert.EndsWith(mod.Digest[..12], lines[1]);
        }

        [Test]
        public void FilterStartup_ChangedCode_RemovesItsDependentsAndKeepsUnrelatedMods()
        {
            ContentPack pack = TestPackFixture.Install(Path.Combine(_profile, "Content"));
            string root = ContentFileResolver.ResolveModsRootPath(pack.ContentRootPath);
            foreach (string id in new[] { "raid", "dependent", "independent" })
            {
                string folder = Path.Combine(root, id);
                Directory.CreateDirectory(folder);
                string requirement =
                    id == "dependent" ? "<Requires><Mod><ID>raid</ID></Mod></Requires>" : "";
                File.WriteAllText(
                    Path.Combine(folder, "mod.xml"),
                    $"<ContentModDefinition><ID>{id}</ID><DisplayName>{id}</DisplayName><Version>1.0.0</Version><BasePackID>{pack.Definition.ID}</BasePackID><BasePackVersion>{pack.Definition.Version}</BasePackVersion>{requirement}</ContentModDefinition>"
                );
            }
            string dll = Path.Combine(root, "raid", "Assemblies", "Mod.dll");
            Directory.CreateDirectory(Path.GetDirectoryName(dll));
            TestPackFixture.WriteAssembly(dll, "first");
            ContentPack before = ContentPackLoader.OpenActive(pack.ContentRootPath);
            Assert.AreEqual(3, before.FileResolver.Mods.Count);
            _approvals.Pending(before.CodeMods).Approve();
            Assert.AreSame(before, _approvals.FilterStartup(before));
            TestPackFixture.WriteAssembly(dll, "replacement");
            ContentPack after = _approvals.FilterStartup(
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
        public void FilterStartup_UnusableCode_PreservesSelectedScenario(bool duplicateDll)
        {
            ContentPack pack = TestPackFixture.Install(Path.Combine(_profile, "Content"));
            string root = ContentFileResolver.ResolveModsRootPath(pack.ContentRootPath);
            string folder = Path.Combine(root, "raid");
            string assemblies = Directory
                .CreateDirectory(Path.Combine(folder, "Assemblies"))
                .FullName;
            File.WriteAllText(
                Path.Combine(folder, "mod.xml"),
                $"<ContentModDefinition><ID>raid</ID><DisplayName>Raid</DisplayName><Version>1.0.0</Version><BasePackID>{pack.Definition.ID}</BasePackID><BasePackVersion>{pack.Definition.Version}</BasePackVersion></ContentModDefinition>"
            );
            TestPackFixture.WriteAssembly(Path.Combine(assemblies, "Mod.dll"), "new");
            if (duplicateDll)
                File.WriteAllText(Path.Combine(assemblies, "Old.dll"), "old");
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

            var filtered = _approvals.FilterStartup(chosen);

            Assert.IsEmpty(filtered.CodeMods);
            Assert.AreEqual("second", filtered.Scenario.ID);
        }

        [Test]
        public void Pending_FileChangesDuringPrompt_OnlyApprovesTheDisplayedBytes()
        {
            var first = ReadMod(bytes: "first");
            var prompt = _approvals.Pending(new[] { first });
            var changed = ReadMod(bytes: "changed");
            prompt.Approve();
            Assert.IsNull(_approvals.Pending(new[] { first }));
            Assert.IsNotNull(_approvals.Pending(new[] { changed }));
        }

        /// <summary>
        /// Reads the supplied mod identity and test bytes as a startup candidate.
        /// </summary>
        /// <param name="id">The manifest identifier.</param>
        /// <param name="version">The release version.</param>
        /// <param name="name">The display name.</param>
        /// <param name="bytes">The fixture DLL contents.</param>
        /// <returns>The inspected mod.</returns>
        private CodeMod ReadMod(
            string id = "raid",
            string version = "1.0.0",
            string name = "Raid",
            string bytes = "original"
        )
        {
            File.WriteAllText(_file, bytes);
            return new CodeMod(
                ContentModDefinition.Create(
                    id,
                    version,
                    name,
                    new ContentPackDefinition { ID = "base", Version = "1.0.0" }
                ),
                _file
            );
        }
    }
}
