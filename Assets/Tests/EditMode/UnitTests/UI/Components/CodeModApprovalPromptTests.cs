using System;
using System.IO;
using NUnit.Framework;
using Rebellion.Modding;

namespace Rebellion.Tests.UI.Components
{
    public sealed class CodeModApprovalPromptTests
    {
        [Test]
        public void Format_ManifestWithExtraLines_ShowsIdentityAndBothActions()
        {
            var pending = Request("Patrol\n\u202eShips");
            string prompt = CodeModApprovalPrompt.Format(pending, showChoices: true);
            StringAssert.Contains("Patrol Ships", prompt);
            StringAssert.Contains("1.0.0", prompt);
            StringAssert.Contains(pending.Mod.Digest[..12], prompt);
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
        public void Format_EmptyDisplayName_FallsBackToModId(string name)
        {
            StringAssert.StartsWith(
                "Enable \u201craid\u201d?",
                CodeModApprovalPrompt.Format(Request(name), showChoices: true)
            );
        }

        [Test]
        public void Format_LongManifestValues_KeepWarningAndActionsVisible()
        {
            var pending = Request(new string('W', 400), version: new string('9', 80) + "\nYes");
            string[] lines = CodeModApprovalPrompt.Format(pending, showChoices: true).Split('\n');
            Assert.AreEqual(5, lines.Length);
            StringAssert.Contains(new string('W', 31) + "\u2026", lines[0]);
            StringAssert.Contains(new string('9', 15) + "\u2026", lines[1]);
            StringAssert.EndsWith(pending.Mod.Digest[..12], lines[1]);
        }

        [Test]
        public void Format_EditorPrompt_ShowsSameWarningWithoutGameButtonInstructions()
        {
            var pending = Request("Raid");
            string game = CodeModApprovalPrompt.Format(pending, showChoices: true);
            string editor = CodeModApprovalPrompt.Format(pending, showChoices: false);

            Assert.AreEqual(3, editor.Split('\n').Length);
            StringAssert.StartsWith(editor + "\nYes", game);
            StringAssert.Contains(pending.Mod.Digest[..12], editor);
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
