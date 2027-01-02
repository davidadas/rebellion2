using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Rebellion.Game.Messages;

namespace Rebellion.Tests.UI.SceneUI.StrategyView.Messages
{
    [TestFixture]
    public sealed class LocalizedReportTests
    {
        [Test]
        public void LocalizedBody_DeliveredReport_UsesReaderLanguageWithoutChangingTheReport()
        {
            string root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            string folder = Directory.CreateDirectory(Path.Combine(root, "Localization")).FullName;
            try
            {
                File.Copy(
                    Path.Combine(
                        UnityEngine.Application.dataPath,
                        "..",
                        "Tools",
                        "Modding",
                        "Localization",
                        "pl.xml"
                    ),
                    Path.Combine(folder, "pl.xml")
                );
                GameText.Load(root, "test", "pl");
                var definition = new MessageDefinition
                {
                    MessageType = MessageType.Fleet,
                    Subject = "Fleet arrives at {system}",
                    Body = "{fleet} has arrived at {system}.",
                };
                var delivery = new Rebellion.Gameplay.MessageTemplateBuilder().Build(
                    definition,
                    null,
                    new Dictionary<string, string> { { "system", "X" }, { "fleet", "Y" } }
                );
                var copy = delivery.Message.CreateCopy();
                Assert.AreEqual("Do uk\u0142adu X przybywa Y.", copy.LocalizedBody());
                Assert.AreEqual("Y has arrived at X.", copy.Body);
                GameText.Select("en");
                Assert.AreEqual(copy.Body, copy.LocalizedBody());
            }
            finally
            {
                GameText.Clear();
                Directory.Delete(root, true);
            }
        }

        [Test]
        public void Render_ChangedValues_UsesOnlyTheDeliveredValues()
        {
            var values = new Dictionary<string, string> { { "place", "A" }, { "name", "B" } };
            var report = new ReportText("{name} at {place}", values);
            values["place"] = "C";
            Assert.AreEqual(
                "A - B",
                report.Render(source => source == "{name} at {place}" ? "{place} - {name}" : source)
            );
            Assert.AreEqual("B at A", report.Text);
        }

        [TestCase("{hidden}")]
        [TestCase("{visible} {hidden}")]
        [TestCase("no values")]
        public void Render_ChangedTokens_ReturnsTheOriginalReport(string template)
        {
            var values = new Dictionary<string, string> { { "visible", "A" }, { "hidden", "B" } };
            var report = new ReportText("Found {visible}", values);
            Assert.AreEqual(
                "Found A",
                report.Render(source => source == "Found {visible}" ? template : source)
            );
        }

        [Test]
        public void Render_ConditionalSections_TranslatesEachInOrder()
        {
            ReportText text = ReportText.Join(
                new[] { new ReportText("First."), new ReportText(" Second.") }
            );
            Assert.AreEqual(
                "First. Two.",
                text.Render(source => source == " Second." ? " Two." : source)
            );
        }

        [Test]
        public void Render_EmbeddedSentence_TranslatesTheSelectedOutcome()
        {
            var status = new ReportText(
                "Returning to {place}",
                new Dictionary<string, string> { { "place", "X" } }
            );
            var report = new ReportText(
                "Done. {status}",
                new Dictionary<string, string> { { "status", status.Text } },
                new Dictionary<string, ReportText> { { "status", status } }
            );
            Assert.AreEqual(
                "Done. Destination X",
                report.Render(source =>
                    source == "Returning to {place}" ? "Destination {place}" : source
                )
            );
        }
    }
}
