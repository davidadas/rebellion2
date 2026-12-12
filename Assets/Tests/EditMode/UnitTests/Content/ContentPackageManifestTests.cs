using System;
using System.Linq;
using NUnit.Framework;

namespace Rebellion.Tests.Content
{
    [TestFixture]
    public sealed class ContentPackageManifestTests
    {
        [TestCase("2.0", "10.0", "11.0-preview")]
        [TestCase("2.0", "11.0-preview", "10.0")]
        [TestCase("10.0", "2.0", "11.0-preview")]
        [TestCase("10.0", "11.0-preview", "2.0")]
        [TestCase("11.0-preview", "2.0", "10.0")]
        [TestCase("11.0-preview", "10.0", "2.0")]
        public void VersionComparer_MixedReleaseOrder_SelectsTheSameNewestRelease(
            string first,
            string second,
            string third
        )
        {
            Assert.That(
                new[] { first, second, third }.OrderByDescending(
                    value => value,
                    ContentPackageManifest.VersionComparer
                ),
                Is.EqualTo(new[] { "10.0", "2.0", "11.0-preview" })
            );
        }

        [Test]
        public void VersionComparer_SupportedVersions_PreservesTransitivityAndAntisymmetry()
        {
            string[] versions =
            {
                null,
                "",
                "preview",
                "11.0-preview",
                "2.0",
                "10.0",
                "01.0",
                "1.0",
                "1.0.0",
            };
            var comparer = ContentPackageManifest.VersionComparer;
            foreach (string first in versions)
            foreach (string second in versions)
            {
                Assert.That(
                    Math.Sign(comparer.Compare(first, second)),
                    Is.EqualTo(-Math.Sign(comparer.Compare(second, first)))
                );
                foreach (string third in versions)
                    if (
                        comparer.Compare(first, second) <= 0
                        && comparer.Compare(second, third) <= 0
                    )
                        Assert.That(comparer.Compare(first, third), Is.LessThanOrEqualTo(0));
            }
        }
    }
}
