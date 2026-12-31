using System;
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Rebellion.Tests.ContentEditor.UI
{
    [TestFixture]
    [Category("RequiresMedia")]
    public sealed class ContentEditorPackRecoveryViewTests : ContentEditorViewTestBase
    {
        [Test]
        public void Show_ScrollableList_KeepsArchiveButtonsInsideViewportWidth()
        {
            var review = view.ModManager.PackRecovery;
            var sources = Enumerable
                .Range(0, 12)
                .Select(index => new ContentEditorPackRecoveryView.Source
                {
                    Required = new ContentPackDependency { ID = $"Pack{index}", Version = "1.0.0" },
                })
                .ToArray();
            review.Show(sources, Array.Empty<ThunderstorePackage>(), null, null);
            Click("Install");
            Canvas.ForceUpdateCanvases();

            var viewport = review
                .GetComponentInChildren<ScrollAreaLayout>()
                .ScrollArea.ViewportRoot;
            var archive = review.GetComponentsInChildren<Button>().First(b => b.name == "Archive");
            var bounds = RectTransformUtility.CalculateRelativeRectTransformBounds(
                viewport,
                archive.transform
            );
            Assert.That(bounds.max.x, Is.LessThanOrEqualTo(viewport.rect.xMax));
        }

        [Test]
        public void Show_ExactDistributionRequirements_ChoosesOnlyTheRequestedReleases()
        {
            var review = view.ModManager.PackRecovery;
            ContentEditorPackRecoveryView.Source[] approved = null;
            var releases = new[] { Package("First"), Package("Second"), Package("First", "Other") };
            review.Show(
                new[] { "Fixture-First-1.0.0", "Fixture-Second-1.0.0" }
                    .Select(reference => new ContentEditorPackRecoveryView.Source
                    {
                        PackageReference = reference,
                    })
                    .ToArray(),
                releases,
                null,
                chosen => approved = chosen
            );

            Click("Install");

            Assert.That(
                approved.Select(source => source.Package.full_name),
                Is.EqualTo(new[] { "Fixture-First", "Fixture-Second" })
            );
        }

        [Test]
        public void Show_UnavailablePackage_OffersOnlyZipSelection()
        {
            var review = view.ModManager.PackRecovery;
            var source = new ContentEditorPackRecoveryView.Source
            {
                PackageReference = "Team-Fleet-1.0.0",
            };
            review.Show(
                new[] { source },
                new[] { Package("Other") },
                () => Task.FromResult("Fleet.zip"),
                null
            );
            Click("Install");

            Assert.That(review.GetComponentsInChildren<TMP_Dropdown>(), Is.Empty);
            Click("Archive");
            Assert.That(
                review.GetComponentsInChildren<TMP_Text>().Select(text => text.text),
                Does.Contain("Fleet.zip").And.Contain("Change ZIP…")
            );
        }

        [TestCase(true)]
        [TestCase(false)]
        public void Show_RejectedSourceReplaced_ClearsVerificationWarning(bool useArchive)
        {
            var review = view.ModManager.PackRecovery;
            var source = Source("Fleet");
            source.Reject();
            review.Show(
                new[] { source },
                new[] { Package("Fleet") },
                () => Task.FromResult("Fleet.zip"),
                null
            );
            var message = review
                .GetComponentsInChildren<TMP_Text>()
                .Single(text => text.name == "Version");
            Assert.That(message.text, Does.Contain("failed verification"));

            if (useArchive)
                Click("Archive");
            else
                review.GetComponentInChildren<TMP_Dropdown>().value = 1;

            Assert.That(message.text, Does.Not.Contain("failed verification"));
        }

        [Test]
        public void Show_TwoUnresolvedPacks_OffersOnlyAmbiguousAndMissingSources()
        {
            var catalog = Enumerable
                .Range(0, 48)
                .Select(i => Package($"Pack{i}"))
                .Append(Package("Pack48"))
                .Append(Package("Pack48", "Other"))
                .ToArray();
            var draft = Enumerable.Range(0, 50).Select(i => Source($"Pack{i}")).ToArray();
            var review = view.ModManager.PackRecovery;
            review.Show(draft, catalog, null, null);

            Click("Install");

            var visible = review
                .GetComponentsInChildren<TMP_Text>()
                .Where(label => label.name == "Pack")
                .Select(label => label.text);
            Assert.That(visible, Is.EqualTo(new[] { "Pack48  1.0.0", "Pack49  1.0.0" }));
        }

        [Test]
        public void Show_AmbiguousSource_ListsMatchingReleasesFirst()
        {
            var review = view.ModManager.PackRecovery;
            review.Show(
                new[] { Source("Fleet") },
                new[] { Package("Another"), Package("Fleet"), Package("Fleet", "Other") },
                null,
                null
            );
            Click("Attention");

            var choices = review.GetComponentInChildren<TMP_Dropdown>().options;
            Assert.That(
                choices.Skip(1).Take(2).Select(option => option.text),
                Is.EqualTo(new[] { "Fixture-Fleet  1.0.0", "Other-Fleet  1.0.0" })
            );
        }

        [Test]
        public void Show_RecordedDistributionVersion_PrefersItOverNameMatch()
        {
            var source = Source("Fleet");
            source.Package = Package("Expansion", "Team", "7.0.0");
            source.Release = source.Package.Latest;
            var review = view.ModManager.PackRecovery;
            ContentEditorPackRecoveryView.Source[] approved = null;
            review.Show(
                new[] { source },
                new[] { Package("Fleet"), source.Package },
                null,
                chosen => approved = chosen
            );

            Click("Install");

            Assert.That(approved.Single().Release.version_number, Is.EqualTo("7.0.0"));
        }

        [Test]
        public void Show_SomePacksReady_DisplaysTheReviewedSubsetAndInstallActionImmediately()
        {
            var review = view.ModManager.PackRecovery;
            ContentEditorPackRecoveryView.Source[] approved = null;
            review.Show(
                new[] { Source("Known"), Source("Local"), Source("Missing") },
                new[] { Package("Known") },
                null,
                selected => approved = selected
            );

            Assert.That(approved, Is.Null);
            Assert.That(
                review.GetComponentsInChildren<TMP_Text>().Single(text => text.name == "Pack").text,
                Is.EqualTo("Known  1.0.0")
            );
            Click("Partial");
            Assert.That(approved.Single().Required.ID, Is.EqualTo("Known"));
        }

        [Test]
        public void Show_MissingDistributionDependency_DoesNotOfferPartialInstallation()
        {
            var review = view.ModManager.PackRecovery;
            review.Show(
                new[] { "Fixture-Known-1.0.0", "Fixture-Missing-1.0.0" }
                    .Select(reference => new ContentEditorPackRecoveryView.Source
                    {
                        PackageReference = reference,
                    })
                    .ToArray(),
                new[] { Package("Known") },
                null,
                _ => Assert.Fail("All package dependencies are required.")
            );

            Click("Ready");
            Assert.That(
                review.GetComponentsInChildren<Button>().Any(b => b.name == "Partial"),
                Is.False
            );
        }

        [Test]
        public void Show_PartialSelection_OffersInstallationOnlyWithTheReadyPacksVisible()
        {
            var review = view.ModManager.PackRecovery;
            review.Show(
                new[] { Source("Known"), Source("Unknown"), Source("Missing") },
                new[] { Package("Known"), Package("Other") },
                null,
                _ => Assert.Fail("Review must not start installation.")
            );
            Click("Attention");
            review.GetComponentsInChildren<TMP_Dropdown>().First().value = 2;

            Assert.That(
                review.GetComponentsInChildren<Button>().Any(b => b.name == "Partial"),
                Is.False
            );
            Click("Install");

            var shown = review.GetComponentsInChildren<TMP_Text>().Where(t => t.name == "Pack");
            Assert.That(
                shown.Select(t => t.text),
                Is.EqualTo(new[] { "Known  1.0.0", "Unknown  1.0.0" })
            );
            Assert.That(
                review
                    .GetComponentsInChildren<Button>()
                    .Single(b => b.name == "Partial")
                    .IsInteractable(),
                Is.True
            );
        }

        [Test]
        public void Show_ManualSources_RequiresReviewBeforeInstallingTogether()
        {
            var review = view.ModManager.PackRecovery;
            ContentEditorPackRecoveryView.Source[] approved = null;
            review.Show(
                new[] { Source("Known"), Source("Unknown"), Source("Local") },
                new[] { Package("Known"), Package("Separate") },
                () => Task.FromResult("Local.zip"),
                chosen => approved = chosen
            );
            Click("Attention");
            review.GetComponentsInChildren<TMP_Dropdown>().First().value = 2;
            review
                .GetComponentsInChildren<Button>()
                .Last(button => button.name == "Archive")
                .onClick.Invoke();

            Click("Install");
            Assert.That(approved, Is.Null);
            Click("Install");

            Assert.That(
                approved.Select(s => s.Package?.name ?? s.Archive),
                Is.EqualTo(new[] { "Known", "Separate", "Local.zip" })
            );
        }

        [Test]
        public void Show_ChangingSuggestedRelease_UsesChosenSource()
        {
            var review = view.ModManager.PackRecovery;
            ContentEditorPackRecoveryView.Source[] approved = null;
            review.Show(
                new[] { Source("Outer-Rim") },
                new[] { Package("outer_rim"), Package("Replacement") },
                null,
                chosen => approved = chosen
            );
            Click("Ready");
            Click("Change");
            review.GetComponentInChildren<TMP_Dropdown>().value = 2;
            Click("Install");
            Click("Install");

            Assert.That(approved.Single().Package.name, Is.EqualTo("Replacement"));
        }

        [Test]
        public void TryCancel_ChoosingSource_ReturnsToSummaryWithoutInstalling()
        {
            var review = view.ModManager.PackRecovery;
            review.Show(
                new[] { Source("Unknown") },
                Array.Empty<ThunderstorePackage>(),
                null,
                _ => Assert.Fail()
            );
            Click("Install");

            review.TryCancel();

            Assert.That(
                review.GetComponentsInChildren<Button>().Any(b => b.name == "Attention"),
                Is.True
            );
        }

        /// <summary>
        /// Invokes a visible review action.
        /// </summary>
        /// <param name="name">The authored button name.</param>
        private void Click(string name) =>
            view
                .ModManager.PackRecovery.GetComponentsInChildren<Button>()
                .Single(button => button.name == name && button.IsInteractable())
                .onClick.Invoke();

        /// <summary>
        /// Creates a requirement without a recorded source.
        /// </summary>
        /// <param name="id">The required pack identifier.</param>
        /// <returns>The unassigned requirement.</returns>
        private static ContentEditorPackRecoveryView.Source Source(string id) =>
            new()
            {
                Required = new ContentPackDependency { ID = id, Version = "1.0.0" },
            };

        /// <summary>
        /// Creates one listed release for a source selection.
        /// </summary>
        /// <param name="name">The distribution name.</param>
        /// <param name="owner">The publishing team.</param>
        /// <param name="version">The distribution version.</param>
        /// <returns>The catalog entry.</returns>
        private static ThunderstorePackage Package(
            string name,
            string owner = "Fixture",
            string version = "1.0.0"
        ) =>
            new()
            {
                name = name,
                full_name = owner + "-" + name,
                versions = new[] { new ThunderstorePackageVersion { version_number = version } },
            };
    }
}
