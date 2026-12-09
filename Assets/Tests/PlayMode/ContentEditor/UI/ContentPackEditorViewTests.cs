using System.Collections;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace Rebellion.Tests.ContentEditor.UI
{
    [TestFixture]
    [Category("RequiresMedia")]
    public sealed class ContentPackEditorViewTests : ContentEditorViewTestBase
    {
        private const string _officerFinder = "Finder window (officers)";

        [UnityTest]
        public IEnumerator RenderProject_VisibleInterfacePage_ShowsARenderedThumbnail()
        {
            RequireGraphics();

            const string themePath = "Shared/Strategy/UI/Neutral/theme.xml";
            ContentPackEditorDocument neutral = project.Documents.Single(document =>
                document.Address == "Pack/" + themePath
            );
            XElement mapFilters = XDocument
                .Load(Path.Combine(TestContent.Pack.PackRootPath, themePath))
                .Descendants(nameof(FactionTheme.GalacticInformationDisplay))
                .Single();
            XDocument document = XDocument.Parse(neutral.Text);
            XElement theme = document.Descendants(nameof(FactionTheme)).Single();
            theme.Element(mapFilters.Name)?.Remove();
            theme.Add(mapFilters);
            project.SetDocumentText(neutral, document.ToString());
            workspace.RenderProject(project, assets);

            TMP_InputField search = GetSidebarSearch();
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs());
            var pages = navigation.Find("interfaces").Children;
            Assert.That(
                pages.Select(page => page.Caption),
                Does.Contain("Finder window (encyclopedia)")
                    .And.Contain("Galactic information display")
                    .And.Contain("Construction window")
            );
            foreach (ContentEditorTreeNode page in pages)
            {
                search.text = page.Caption;
                for (int frame = 0; frame < 4; frame++)
                    yield return null;

                Texture thumbnail = GetThumbnail(page.Caption);
                Assert.That(thumbnail, Is.Not.Null, page.Caption);
                Assert.That(HasVisiblePixels(thumbnail), Is.True, page.Caption);
            }
        }

        [UnityTest]
        public IEnumerator RenderProject_MessageDefinition_ShowsTheDefaultArtworkInItsRow()
        {
            var record = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(item => item.Kind == "MessageDefinition");
            const string address = "Pack/Factions/Alliance/Strategy/Messages/Images/advice";
            XDocument xml = XDocument.Parse(record.Catalog.Document.Text);
            XElement message = xml.Descendants("MessageDefinition").First();
            const string id = "MESSAGE_SIDEBAR_TEST";
            const string caption = "Sidebar message test";
            message.SetElementValue("InstanceID", id);
            message.SetElementValue("DisplayName", caption);
            message.Element("BackgroundImage")?.Remove();
            message.Element("ImagePaths")?.Remove();
            message.Add(new XElement("BackgroundImage", new XAttribute("Path", address)));
            project.SetDocumentText(record.Catalog.Document, xml.ToString());
            workspace.RenderProject(project, assets);
            Texture expected = assets.GetTexture(address);

            GetSidebarSearch().text = id;
            for (int frame = 0; frame < 4; frame++)
                yield return null;

            Assert.That(expected, Is.Not.Null);
            Assert.That(GetThumbnail(caption), Is.SameAs(expected));
        }

        [UnityTest]
        public IEnumerator RenderProject_EventMessage_ShowsTheBackgroundInItsRow()
        {
            ContentPackEditorCatalog events = project
                .GetCatalogs()
                .First(catalog => catalog.CanAddEvent);
            XDocument xml = XDocument.Parse(events.Document.Text);
            const string address = "Pack/Factions/Alliance/Strategy/Messages/Images/advice";
            const string id = "EVENT_SIDEBAR_TEST";
            xml.Root.Add(
                new XElement(
                    "GameEvent",
                    new XElement("InstanceID", id),
                    new XElement(
                        "Actions",
                        new XElement(
                            "SendMessage",
                            new XAttribute("RecipientFactionInstanceID", "FNALL1"),
                            new XElement("BackgroundImage", new XAttribute("Path", address))
                        )
                    )
                )
            );
            project.SetDocumentText(events.Document, xml.ToString());
            workspace.RenderProject(project, assets);
            Texture expected = assets.GetTexture(address);

            GetSidebarSearch().text = id;
            for (int frame = 0; frame < 4; frame++)
                yield return null;

            Assert.That(expected, Is.Not.Null);
            Assert.That(GetThumbnail(id), Is.SameAs(expected));
        }

        [UnityTest]
        public IEnumerator RenderProject_FinderThumbnailWhileTyping_KeepsSearchFocused()
        {
            RequireGraphics();
            GameObject testEvents =
                EventSystem.current == null
                    ? new GameObject("Search events", typeof(EventSystem))
                    : null;
            EventSystem events = EventSystem.current;
            GameObject previousSelection = events.currentSelectedGameObject;
            try
            {
                TMP_InputField search = GetSidebarSearch();
                events.SetSelectedGameObject(search.gameObject);
                search.ActivateInputField();
                yield return null;
                Assert.That(search.isFocused, Is.True);

                search.text = _officerFinder;
                for (int frame = 0; frame < 4; frame++)
                    yield return null;

                Assert.That(GetThumbnail(_officerFinder), Is.Not.Null);
                Assert.That(events.currentSelectedGameObject, Is.SameAs(search.gameObject));
                Assert.That(search.isFocused, Is.True);
            }
            finally
            {
                events.SetSelectedGameObject(previousSelection);
                if (testEvents != null)
                    Object.Destroy(testEvents);
            }
        }

        [UnityTest]
        public IEnumerator RenderProject_EditOutsideInterfaces_RefreshesFinderThumbnail()
        {
            RequireGraphics();
            ContentPackEditorRecord officer = project
                .GetCatalogs()
                .First(catalog => catalog.Name == "Officers")
                .Records.First();
            SelectRecord(officer);
            GetSidebarSearch().text = _officerFinder;
            for (int frame = 0; frame < 4; frame++)
                yield return null;
            Texture original = GetThumbnail(_officerFinder);
            Assert.That(original, Is.Not.Null);

            project.SetField(officer.GetField("DisplayName"), "Updated officer name");
            for (int frame = 0; frame < 4; frame++)
                yield return null;

            Texture updated = GetThumbnail(_officerFinder);
            Assert.That(updated, Is.Not.Null);
            Assert.That(updated, Is.Not.SameAs(original));
        }

        /// <summary>
        /// Skips pixel capture checks when Unity is running without a graphics device.
        /// </summary>
        private static void RequireGraphics()
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
                Assert.Ignore("Sidebar thumbnail capture requires a graphics device.");
        }

        /// <summary>
        /// Locates the workspace's content search input.
        /// </summary>
        /// <returns>The sidebar search control.</returns>
        private TMP_InputField GetSidebarSearch() =>
            view.GetComponentsInChildren<TMP_InputField>(true)
                .Single(input => input.name == "Search");

        /// <summary>
        /// Retrieves the texture painted for a visible interface row.
        /// </summary>
        /// <param name="caption">The displayed interface name.</param>
        /// <returns>The captured texture, once the row has rendered.</returns>
        private Texture GetThumbnail(string caption) =>
            view.GetComponentsInChildren<ContentEditorRecordRowView>()
                .Single(row => row.Node?.Caption == caption)
                .GetComponentsInChildren<RawImage>()
                .Single(image => image.name == "Thumbnail")
                .texture;

        /// <summary>
        /// Confirms the offscreen render contains opaque artwork.
        /// </summary>
        /// <param name="texture">The displayed sidebar thumbnail.</param>
        /// <returns>Whether the capture contains a visibly drawn pixel.</returns>
        private static bool HasVisiblePixels(Texture texture)
        {
            RenderTexture previous = RenderTexture.active;
            RenderTexture target = RenderTexture.GetTemporary(texture.width, texture.height);
            Texture2D copy = new(texture.width, texture.height, TextureFormat.RGBA32, false);
            try
            {
                Graphics.Blit(texture, target);
                RenderTexture.active = target;
                copy.ReadPixels(new Rect(0, 0, copy.width, copy.height), 0, 0);
                return copy.GetPixels32()
                    .Any(pixel => pixel.a > 0 && (pixel.r > 0 || pixel.g > 0 || pixel.b > 0));
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(target);
                Object.Destroy(copy);
            }
        }
    }
}
