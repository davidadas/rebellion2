using System;
using System.IO;
using NUnit.Framework;
using Rebellion.Modding;

namespace Rebellion.Tests.UI.Components
{
    public sealed class CodeModApprovalPromptTests
    {
        [Test]
        public void Format_ManifestWithExtraLines_KeepsTrustQuestionAndReleaseOnTwoLines()
        {
            var pending = Request("Patrol\n\u202eShips");
            Assert.AreEqual(
                "Trust \u201cPatrol Ships\u201d to run code?\n"
                    + $"Version 1.0.0 \u00b7 SHA-256 {pending.Mod.Digest[..12]}",
                CodeModApprovalPrompt.Format(pending)
            );
        }

        [TestCase(null)]
        [TestCase(" \n\u202e")]
        public void Format_EmptyDisplayName_FallsBackToModId(string name)
        {
            StringAssert.StartsWith(
                "Trust \u201craid\u201d to run code?",
                CodeModApprovalPrompt.Format(Request(name))
            );
        }

        [Test]
        public void Format_LongManifestValues_KeepsTrustQuestionAndFingerprintVisible()
        {
            var pending = Request(new string('W', 400), version: new string('9', 80) + "\nYes");
            string[] lines = CodeModApprovalPrompt.Format(pending).Split('\n');
            Assert.AreEqual(2, lines.Length);
            StringAssert.Contains(new string('W', 31) + "\u2026", lines[0]);
            StringAssert.EndsWith("to run code?", lines[0]);
            StringAssert.Contains(new string('9', 15) + "\u2026", lines[1]);
            StringAssert.EndsWith(pending.Mod.Digest[..12], lines[1]);
        }

        [Test]
        public void Format_ManifestWithMarkup_DoesNotInsertControlSequences()
        {
            string prompt = CodeModApprovalPrompt.Format(Request("<size=0>Raid\\n", "1\u2028Yes"));
            StringAssert.DoesNotContain("<", prompt);
            StringAssert.DoesNotContain("\\", prompt);
            StringAssert.DoesNotContain("\u2028", prompt);
        }

        /// <summary>
        /// Creates a pending decision without reading the player's profile.
        /// </summary>
        /// <param name="name">The display name supplied by the mod.</param>
        /// <param name="version">The release version shown in the prompt.</param>
        /// <returns>The unapproved release.</returns>
        private static CodeModApproval Request(string name, string version = "1.0.0")
        {
            var manifest = ContentModDefinition.Create(
                "raid",
                version,
                name,
                new ContentPackDefinition { ID = "base", Version = "1.0.0" }
            );
            var profile = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            var approvals = new CodeModApprovals(profile);
            return approvals.Pending(
                new[] { new CodeMod(manifest, typeof(CodeMod).Assembly.Location) }
            );
        }
    }
}
