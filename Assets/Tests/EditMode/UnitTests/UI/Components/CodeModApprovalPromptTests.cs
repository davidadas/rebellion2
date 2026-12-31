using System;
using System.IO;
using NUnit.Framework;
using Rebellion.Modding;

namespace Rebellion.Tests.UI.Components
{
    public sealed class CodeModApprovalPromptTests
    {
        private string _profile;
        private CodeModApprovals _approvals;

        /// <summary>
        /// Isolates each approval sequence from the player's decisions.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _profile = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_profile);
            _approvals = new CodeModApprovals(_profile);
        }

        /// <summary>
        /// Removes the test's saved decisions.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            Directory.Delete(_profile, true);
        }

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

        [TestCase("Patrol", "Patrol")]
        [TestCase("Patrol\nShips", "Patrol Ships")]
        [TestCase(
            "Campaign overhaul expanded test edition - library",
            "Campaign overhaul expanded test edition - gameplay"
        )]
        public void Format_MatchingVisibleNames_IdentifiesEachReleaseAcrossApprovals(
            string dependency,
            string parent
        )
        {
            var mods = new[] { Mod("patrol-dependency", dependency), Mod("patrol", parent) };
            var first = _approvals.Pending(mods);
            StringAssert.EndsWith(
                "Enable \u201cpatrol-dependency\u201d?",
                CodeModApprovalPrompt.Format(first)
            );
            first.Approve();

            var next = _approvals.Pending(mods);
            StringAssert.EndsWith("Enable \u201cpatrol\u201d?", CodeModApprovalPrompt.Format(next));
        }

        [Test]
        public void Format_MatchingTruncatedIds_DistinguishesBothChoices()
        {
            string prefix = new string('a', 40);
            var mods = new[] { Mod(prefix + "a", "Patrol"), Mod(prefix + "b", "Patrol") };
            string first = CodeModApprovalPrompt.Format(_approvals.Pending(mods));
            _approvals.Remember(mods[0]);
            string second = CodeModApprovalPrompt.Format(_approvals.Pending(mods));
            Assert.AreNotEqual(first, second);
        }

        /// <summary>
        /// Creates a pending decision without reading the player's profile.
        /// </summary>
        /// <param name="name">The display name supplied by the mod.</param>
        /// <returns>The unapproved release.</returns>
        private CodeModApproval Request(string name)
        {
            return _approvals.Pending(new[] { Mod("raid", name) });
        }

        /// <summary>
        /// Creates an inspected release with a test name and identifier.
        /// </summary>
        /// <param name="id">The stable mod ID.</param>
        /// <param name="name">The display name supplied by the author.</param>
        /// <returns>A code mod backed by an existing managed assembly.</returns>
        private static CodeMod Mod(string id, string name)
        {
            var manifest = ContentModDefinition.Create(
                id,
                "1.0.0",
                name,
                new ContentPackDefinition { ID = "base", Version = "1.0.0" }
            );
            return new CodeMod(manifest, typeof(CodeMod).Assembly.Location);
        }
    }
}
