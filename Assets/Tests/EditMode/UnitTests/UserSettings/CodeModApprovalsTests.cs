using System;
using System.IO;
using NUnit.Framework;
using Rebellion.Modding;

namespace Rebellion.Tests.UserSettings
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
        }

        [Test]
        public void HasApprovals_ProfileInUse_ShowsResetWithoutOpeningFile()
        {
            _approvals.Remember(ReadMod());
            using var locked = File.Open(
                Path.Combine(_profile, "approved-gameplay-code.txt"),
                FileMode.Open,
                FileAccess.ReadWrite,
                FileShare.None
            );
            Assert.IsTrue(_approvals.HasApprovals);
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
        public void Pending_DisabledAndReenabledMod_RemembersOnlyApprovedCode()
        {
            var first = ReadMod();
            var second = ReadMod(id: "another");
            _approvals.Remember(first);
            Assert.IsNull(_approvals.Pending(Array.Empty<CodeMod>()));
            var restarted = new CodeModApprovals(_profile);
            Assert.IsNull(restarted.Pending(new[] { first }));
            Assert.AreSame(second, restarted.Pending(new[] { first, second }).Mod);
        }

        [Test]
        public void ReadSnapshot_ApprovalChanges_KeepsOneDecisionForTheWholeSelection()
        {
            var mod = ReadMod();
            var before = _approvals.ReadSnapshot();
            _approvals.Remember(mod);
            var after = _approvals.ReadSnapshot();
            _approvals.ForgetAll();

            Assert.IsFalse(before(mod));
            Assert.IsTrue(after(mod));
            Assert.IsNotNull(_approvals.Pending(new[] { mod }));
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
        /// <param name="bytes">The fixture DLL contents.</param>
        /// <returns>The inspected mod.</returns>
        private CodeMod ReadMod(
            string id = "raid",
            string version = "1.0.0",
            string bytes = "original"
        )
        {
            File.WriteAllText(_file, bytes);
            return new CodeMod(
                ContentModDefinition.Create(
                    id,
                    version,
                    "Raid",
                    new ContentPackDefinition { ID = "base", Version = "1.0.0" }
                ),
                _file
            );
        }
    }
}
