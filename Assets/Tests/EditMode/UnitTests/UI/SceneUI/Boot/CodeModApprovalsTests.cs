using System;
using System.IO;
using NUnit.Framework;
using Rebellion.Modding;
using UnityEngine;

namespace Rebellion.Tests.UI.SceneUI.Boot
{
    public sealed class CodeModApprovalsTests
    {
        private CodeModApprovals _approvals;
        private string _file;
        private string _key;

        /// <summary>
        /// Gives each test its own player preference and temporary DLL.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _key = "code-test-" + Guid.NewGuid().ToString("N");
            _approvals = new CodeModApprovals(_key);
            _file = Path.GetTempFileName();
        }

        /// <summary>
        /// Removes only the test's preferences and file.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            _approvals.ForgetAll();
            PlayerPrefs.DeleteKey(_key + ".other");
            File.Delete(_file);
        }

        [Test]
        public void Remember_ChangedCodeVersionOrIdentity_RequiresFreshChoice()
        {
            var mod = ReadMod();
            Assert.IsFalse(_approvals.IsApproved(mod));
            _approvals.Remember(mod);
            var restarted = new CodeModApprovals(_key);
            Assert.IsTrue(restarted.IsApproved(ReadMod()));
            Assert.IsFalse(restarted.IsApproved(ReadMod(id: "another")));
            Assert.IsFalse(restarted.IsApproved(ReadMod(version: "2.0.0")));
            Assert.IsFalse(restarted.IsApproved(ReadMod(bytes: "changed")));
            restarted.ForgetAll();
            Assert.IsFalse(new CodeModApprovals(_key).IsApproved(mod));
        }

        [Test]
        public void ForgetAll_MultipleRememberedMods_ClearsOnlyExecutableChoices()
        {
            var first = ReadMod();
            var second = ReadMod(id: "another");
            _approvals.Remember(first);
            _approvals.Remember(second);
            PlayerPrefs.SetInt(_key + ".other", 7);
            Assert.IsTrue(_approvals.HasApprovals);
            _approvals.ForgetAll();
            Assert.IsFalse(_approvals.HasApprovals);
            Assert.IsFalse(_approvals.IsApproved(first));
            Assert.IsFalse(_approvals.IsApproved(second));
            Assert.AreEqual(7, PlayerPrefs.GetInt(_key + ".other"));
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
            StringAssert.Contains("Yes \u2014 Run and remember this choice.", prompt);
            StringAssert.Contains("No \u2014 Quit the game.", prompt);
            Assert.AreEqual(5, prompt.Split('\n').Length);
        }

        [TestCase(null)]
        [TestCase(" \n\u202e")]
        public void Prompt_EmptyDisplayName_FallsBackToModId(string name)
        {
            StringAssert.StartsWith(
                "Run \u201craid\u201d?",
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
