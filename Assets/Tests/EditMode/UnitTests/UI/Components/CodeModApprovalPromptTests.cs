using System;
using System.IO;
using NUnit.Framework;
using Rebellion.Modding;

namespace Rebellion.Tests.UI.Components
{
    public sealed class CodeModApprovalPromptTests
    {
        [Test]
        public void Format_ManifestWithExtraLines_ShowsOnlyTheModNameAndEnableQuestion()
        {
            var pending = Request("Patrol\n\u202eShips");
            Assert.AreEqual(
                "\u201cPatrol Ships\u201d contains executable code.\nDo you want to enable it?",
                CodeModApprovalPrompt.Format(pending)
            );
        }

        [TestCase(null)]
        [TestCase(" \n\u202e")]
        public void Format_EmptyDisplayName_FallsBackToModId(string name)
        {
            StringAssert.StartsWith(
                "\u201craid\u201d contains executable code.",
                CodeModApprovalPrompt.Format(Request(name))
            );
        }

        [Test]
        public void Format_LongName_TruncatesOnlyTheName()
        {
            Assert.AreEqual(
                $"\u201c{new string('W', 31)}\u2026\u201d contains executable code.\nDo you want to enable it?",
                CodeModApprovalPrompt.Format(Request(new string('W', 400)))
            );
        }

        [Test]
        public void Format_ManifestWithMarkup_DoesNotInsertControlSequences()
        {
            string prompt = CodeModApprovalPrompt.Format(Request("<size=0>Raid\\n\u2028Yes"));
            StringAssert.DoesNotContain("<", prompt);
            StringAssert.DoesNotContain("\\", prompt);
            StringAssert.DoesNotContain("\u2028", prompt);
        }

        /// <summary>
        /// Creates a pending decision without reading the player's profile.
        /// </summary>
        /// <param name="name">The display name supplied by the mod.</param>
        /// <returns>The unapproved release.</returns>
        private static CodeModApproval Request(string name)
        {
            var manifest = ContentModDefinition.Create(
                "raid",
                "1.0.0",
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
