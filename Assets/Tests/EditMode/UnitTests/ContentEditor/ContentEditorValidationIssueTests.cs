using System;
using System.IO;
using NUnit.Framework;

namespace Rebellion.Tests.ContentEditor
{
    [TestFixture]
    public sealed class ContentEditorValidationIssueTests
    {
        [TestCase(0)]
        [TestCase(1)]
        [TestCase(3)]
        public void FromException_WrappedFieldFailure_RetainsItsDocument(int wrappers)
        {
            var issue = new ContentEditorValidationIssue(
                new InvalidDataException("Invalid setting."),
                "Data/units.xml",
                "General"
            );
            Exception failure = issue.AttachToException();
            for (int index = 0; index < wrappers; index++)
                failure = new InvalidOperationException("Validation failed.", failure);

            Assert.That(ContentEditorValidationIssue.FromException(failure), Is.SameAs(issue));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void FromException_OuterFailureHasNoTarget_KeepsInnerTargetAndSaveRestriction(
            bool blocksSave
        )
        {
            var inner = new ContentEditorValidationIssue(
                new InvalidDataException("Invalid setting."),
                "Data/units.xml"
            );
            var outer = new ContentEditorValidationIssue(
                new InvalidOperationException("Cannot save.", inner.AttachToException()),
                blocksSave: blocksSave
            );

            var found = ContentEditorValidationIssue.FromException(outer.AttachToException());

            Assert.That(found.DocumentAddress, Is.EqualTo("Data/units.xml"));
            Assert.That(found.BlocksSave, Is.EqualTo(blocksSave));
        }

        [Test]
        public void FromException_InnerFailureBlocksSave_PreservesRestrictionAtOuterTarget()
        {
            var inner = new ContentEditorValidationIssue(
                new InvalidDataException("Cannot save."),
                blocksSave: true
            );
            var outer = new ContentEditorValidationIssue(
                new InvalidOperationException("Invalid document.", inner.AttachToException()),
                "Data/units.xml"
            );

            var found = ContentEditorValidationIssue.FromException(outer.AttachToException());

            Assert.That(found.DocumentAddress, Is.EqualTo("Data/units.xml"));
            Assert.That(found.BlocksSave, Is.True);
        }

        [Test]
        public void FromException_NoAttachedIssue_ReturnsNoTarget()
        {
            Assert.That(
                ContentEditorValidationIssue.FromException(new IOException("Unavailable.")),
                Is.Null
            );
            Assert.That(ContentEditorValidationIssue.FromException(null), Is.Null);
        }
    }
}
