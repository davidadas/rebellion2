using System.IO;
using System.Linq;
using NUnit.Framework;
using TMPro;
using UnityEngine.UI;

namespace Rebellion.Tests.ContentEditor.UI
{
    public abstract class ContentEditorAudioViewTestBase : ContentEditorViewTestBase
    {
        protected ContentEditorAudioView Library =>
            view.GetComponentInChildren<ContentEditorAudioView>();

        /// <summary>
        /// Opens a presentation mod with inherited audio.
        /// </summary>
        /// <param name="destination">The temporary project directory.</param>
        /// <returns>The editable mod.</returns>
        protected override ContentPackEditorProject CreateProject(string destination) =>
            CreateMod(Path.Combine(destination, "presentation"), true);

        /// <summary>
        /// Switches the fixture to a mod that can change scheduled combat variants.
        /// </summary>
        protected void OpenGameplayMod()
        {
            project = CreateMod(Path.Combine(folder, "gameplay"), false);
            workspace.RenderProject(project, assets);
        }

        /// <summary>
        /// Creates a mod with the requested control over gameplay data.
        /// </summary>
        /// <param name="destination">The fixture-owned working folder.</param>
        /// <param name="clientOnly">Whether to limit changes to presentation.</param>
        /// <returns>The open mod.</returns>
        private static ContentPackEditorProject CreateMod(string destination, bool clientOnly) =>
            ContentPackEditorStorage.CreateInFolder(
                TestContent.Pack.ContentRootPath,
                TestContent.Pack.Definition.ID,
                destination,
                "voice-test",
                "Voice test",
                "1.0.0",
                asMod: true,
                clientOnly: clientOnly,
                allPacks: clientOnly
            );

        /// <summary>
        /// Selects an audio group through the same dropdown used by the editor.
        /// </summary>
        /// <param name="label">The displayed group name.</param>
        protected void ChooseGroup(string label)
        {
            TMP_Dropdown selector = Library
                .GetComponentsInChildren<TMP_Dropdown>()
                .Single(control => control.name == "Group");
            int index = selector.options.FindIndex(option => option.text == label);
            Assert.That(index, Is.GreaterThanOrEqualTo(0), label);
            selector.value = index;
        }

        /// <summary>
        /// Resolves the screen through the project navigation.
        /// </summary>
        /// <param name="screen">The audio screen key.</param>
        /// <returns>The screen with its applicable theme records.</returns>
        protected ContentEditorTreeNode AudioPage(string screen = "strategy")
        {
            ContentEditorNavigation navigation = new();
            navigation.Render(project.GetCatalogs(), project.Mod.ClientOnly);
            return navigation.Find("audio/" + screen);
        }

        /// <summary>
        /// Collects visible recordings without group headers.
        /// </summary>
        /// <returns>The active pooled controls.</returns>
        protected ContentEditorAudioRowView[] Rows() =>
            view.GetComponentsInChildren<ContentEditorAudioRowView>()
                .Where(row => !row.IsHeading)
                .ToArray();

        /// <summary>
        /// Opens a category through the inspector's tab button.
        /// </summary>
        /// <param name="label">The visible tab caption.</param>
        protected void ShowTab(string label) =>
            view.GetComponentsInChildren<Button>()
                .Single(button =>
                    button.transform.parent.name == "InspectorTabs"
                    && button.GetComponentInChildren<TMP_Text>().text == label
                )
                .onClick.Invoke();
    }
}
