using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Presents the identity, inheritance source, and destination of a new content pack.
/// </summary>
public sealed class ContentEditorPackDialogView : MonoBehaviour, ICancelable
{
    internal const string ModProjectLabel = "Mod";

    [SerializeField]
    private TMP_InputField newIDInput;

    [SerializeField]
    private TMP_InputField newNameInput;

    [SerializeField]
    private TMP_InputField newVersionInput;

    [SerializeField]
    private TMP_InputField newFolderInput;

    [SerializeField]
    private TextMeshProUGUI newFolderPathText;

    [SerializeField]
    private TextMeshProUGUI helpText;

    [SerializeField]
    private TextMeshProUGUI heading;

    [SerializeField]
    private TextMeshProUGUI nameLabel;

    [SerializeField]
    private TextMeshProUGUI idLabel;

    [SerializeField]
    private TextMeshProUGUI baseLabel;

    [SerializeField]
    private Button folderBrowseButton;

    [SerializeField]
    private RectTransform identity;

    [SerializeField]
    private RectTransform location;

    [SerializeField]
    private RectTransform compatibility;

    [SerializeField]
    private TMP_Text typeLabel;

    [SerializeField]
    private TMP_Dropdown modType;

    [SerializeField]
    private TMP_Text previewLabel;

    [SerializeField]
    private TMP_Dropdown previewPack;

    [SerializeField]
    private TMP_Dropdown packChoiceDropdown;

    [SerializeField]
    private TextMeshProUGUI dialogError;

    [SerializeField]
    private ActionNoticeView errorNotice;

    [SerializeField]
    private Button dialogConfirmButton;

    [SerializeField]
    private Button dialogCancelButton;

    private readonly List<ContentPackDefinition> packs = new();
    private ContentPackDefinition chosenPack;
    private string defaultLocation;
    private string automaticPackID = string.Empty;
    private bool bound;
    private bool createAsMod;
    private Action<ContentPackDefinition, bool, bool> applyCompatibility;

    internal bool VisualsOnly => createAsMod && modType.value == 1;
    internal bool AllPacks => VisualsOnly && packChoiceDropdown.value == 0;

    public event Action<
        ContentPackDefinition,
        string,
        string,
        string,
        string,
        bool
    > CreateRequested;
    public event Action<string> BrowseRequested;
    public bool IsOpen => gameObject.activeSelf;
    public bool HasOpenChoice =>
        packChoiceDropdown.IsExpanded || modType.IsExpanded || previewPack.IsExpanded;

    /// <summary>
    /// Binds the authored controls when the dialog first becomes active.
    /// </summary>
    private void Awake() => BindControls();

    /// <summary>
    /// Connects each native control once without installing application operations in the view.
    /// </summary>
    private void BindControls()
    {
        if (bound)
            return;
        if (
            newIDInput == null
            || newNameInput == null
            || newVersionInput == null
            || newFolderInput == null
            || newFolderPathText == null
            || helpText == null
            || heading == null
            || nameLabel == null
            || idLabel == null
            || baseLabel == null
            || folderBrowseButton == null
            || identity == null
            || location == null
            || compatibility == null
            || typeLabel == null
            || modType == null
            || previewLabel == null
            || previewPack == null
            || packChoiceDropdown == null
            || dialogError == null
            || dialogConfirmButton == null
            || dialogCancelButton == null
        )
            throw new MissingReferenceException(
                name + " has incomplete new-pack dialog references."
            );
        newNameInput.onValueChanged.AddListener(UpdatePackName);
        newIDInput.onValueChanged.AddListener(HandleRequiredFieldChanged);
        newVersionInput.onValueChanged.AddListener(HandleRequiredFieldChanged);
        newFolderInput.onValueChanged.AddListener(HandleRequiredFieldChanged);
        modType.ClearOptions();
        modType.AddOptions(new List<string> { "Gameplay", "Visuals and audio" });
        SetCaptionHelp(
            typeLabel,
            "Choose Visuals and audio for artwork, layouts and sound. Only you need it installed in multiplayer. For gameplay mods, everyone needs the same version."
        );
        SetCaptionHelp(
            previewLabel,
            "Choose the pack to see in the editor while you work. Your mod still supports all game packs."
        );
        modType.onValueChanged.AddListener(SelectModType);
        previewPack.onValueChanged.AddListener(SelectPreview);
        packChoiceDropdown.onValueChanged.AddListener(SelectBasePack);
        folderBrowseButton.onClick.AddListener(RequestBrowse);
        dialogConfirmButton.onClick.AddListener(Submit);
        dialogCancelButton.onClick.AddListener(Hide);
        bound = true;
    }

    /// <summary>
    /// Releases the listeners owned by this dialog.
    /// </summary>
    private void OnDestroy()
    {
        if (!bound)
            return;
        newNameInput.onValueChanged.RemoveListener(UpdatePackName);
        newIDInput.onValueChanged.RemoveListener(HandleRequiredFieldChanged);
        newVersionInput.onValueChanged.RemoveListener(HandleRequiredFieldChanged);
        newFolderInput.onValueChanged.RemoveListener(HandleRequiredFieldChanged);
        modType.onValueChanged.RemoveListener(SelectModType);
        previewPack.onValueChanged.RemoveListener(SelectPreview);
        packChoiceDropdown.onValueChanged.RemoveListener(SelectBasePack);
        folderBrowseButton.onClick.RemoveListener(RequestBrowse);
        dialogConfirmButton.onClick.RemoveListener(Submit);
        dialogCancelButton.onClick.RemoveListener(Hide);
    }

    /// <summary>
    /// Configures the installed inheritance choices and initial working directory.
    /// </summary>
    /// <param name="definitions">The installed pack choices.</param>
    /// <param name="modsFolder">The default directory for authored packs.</param>
    public void Initialize(IReadOnlyList<ContentPackDefinition> definitions, string modsFolder)
    {
        BindControls();
        packs.Clear();
        if (definitions != null)
            packs.AddRange(definitions);
        chosenPack =
            packs.Count == 0 ? null : ContentEditorModCatalog.SelectPackRelease(packs, packs[0].ID);
        defaultLocation = modsFolder;
    }

    /// <summary>
    /// Opens a fresh creation form while retaining the installed base-pack choices.
    /// </summary>
    /// <param name="asMod">Whether to create a stackable mod.</param>
    public void Show(bool asMod = false)
    {
        BindControls();
        applyCompatibility = null;
        createAsMod = asMod;
        heading.text = asMod ? "New mod" : "New game pack";
        nameLabel.text = asMod ? "Name *" : "Game pack name *";
        idLabel.text = asMod ? "ID *" : "Game pack ID *";
        ((TMP_Text)newIDInput.placeholder).text = asMod ? "my-mod" : "my-game-pack";
        dialogConfirmButton.GetComponentInChildren<TMP_Text>(true).text = asMod
            ? "Create mod"
            : "Create game pack";
        modType.SetValueWithoutNotify(0);
        automaticPackID = string.Empty;
        newNameInput.SetTextWithoutNotify(string.Empty);
        newIDInput.SetTextWithoutNotify(string.Empty);
        newFolderInput.SetTextWithoutNotify(defaultLocation);
        newVersionInput.SetTextWithoutNotify("1.0.0");
        errorNotice.Show(string.Empty);
        RefreshPackOptions(false);
        gameObject.SetActive(true);
    }

    /// <summary>
    /// Uses the creation form's compatibility controls without editing project identity.
    /// </summary>
    /// <param name="project">The mod to configure.</param>
    /// <param name="apply">Receives the chosen preview, mod type and scope.</param>
    internal void ShowCompatibility(
        ContentPackEditorProject project,
        Action<ContentPackDefinition, bool, bool> apply
    )
    {
        BindControls();
        applyCompatibility = apply;
        createAsMod = true;
        chosenPack = ContentEditorModCatalog.SelectPackRelease(
            packs,
            project.Definition.ID,
            project.Definition.Version
        );
        if (chosenPack == null)
        {
            chosenPack = project.Definition;
            packs.Add(chosenPack);
        }
        modType.SetValueWithoutNotify(project.Mod.ClientOnly ? 1 : 0);
        heading.text = "Mod compatibility";
        dialogConfirmButton.GetComponentInChildren<TMP_Text>(true).text = "Apply";
        errorNotice.Show(string.Empty);
        RefreshPackOptions(project.Mod.SupportsAllPacks);
        gameObject.SetActive(true);
    }

    /// <summary>
    /// Rebuilds the pack choices after a type change, keeping the preview independent.
    /// </summary>
    /// <param name="allPacks">Whether to select all packs for a presentation mod.</param>
    private void RefreshPackOptions(bool allPacks)
    {
        var names = packs.ConvertAll(pack =>
            pack.DisplayName
            + (string.IsNullOrEmpty(pack.Version) ? string.Empty : " (" + pack.Version + ")")
        );
        int selected = Math.Max(0, packs.IndexOf(chosenPack));
        previewPack.ClearOptions();
        previewPack.AddOptions(names);
        previewPack.SetValueWithoutNotify(selected);
        previewPack.RefreshShownValue();
        if (VisualsOnly)
            names.Insert(0, "All game packs");
        packChoiceDropdown.ClearOptions();
        packChoiceDropdown.AddOptions(names);
        packChoiceDropdown.SetValueWithoutNotify(allPacks ? 0 : selected + (VisualsOnly ? 1 : 0));
        packChoiceDropdown.RefreshShownValue();
        UpdateCreateAvailability();
        SetCaptionHelp(
            baseLabel,
            !createAsMod ? "Choose the game pack this new pack will inherit from."
                : VisualsOnly
                    ? "Choose one pack and version, or choose All game packs. An Empire HUD skin only appears in packs that use the Empire theme."
                : "Players need this game pack and version to use the mod."
        );
    }

    /// <summary>
    /// Shows field guidance beside the corresponding dropdown label.
    /// </summary>
    /// <param name="caption">The label owning the marker.</param>
    /// <param name="description">The guidance for the current dialog mode.</param>
    private static void SetCaptionHelp(TMP_Text caption, string description)
    {
        HelpTooltipView help = caption.GetComponentInChildren<HelpTooltipView>(true);
        help.Configure(description, captionFont: caption.font);
        help.gameObject.SetActive(true);
    }

    /// <summary>
    /// Hides the form without modifying its open working project.
    /// </summary>
    public void Hide() => gameObject.SetActive(false);

    /// <summary>
    /// Dismisses only this dialog when the application routes a cancel request to it.
    /// </summary>
    /// <returns>Whether the dialog handled the request.</returns>
    public bool TryCancel()
    {
        if (!IsOpen)
            return false;
        Hide();
        return true;
    }

    /// <summary>
    /// Displays an application error without discarding the entered creation values.
    /// </summary>
    /// <param name="message">The validation or file-operation failure.</param>
    /// <param name="correction">The action that corrects this error, when available.</param>
    /// <param name="actionLabel">The accessible correction label.</param>
    public void ShowError(string message, Action correction = null, string actionLabel = null)
    {
        errorNotice.Show(message, actionLabel, correction);
        LayoutContent();
    }

    /// <summary>
    /// Keeps complete destination paths and wrapped errors above the dialog's action row.
    /// </summary>
    private void LayoutContent()
    {
        RectTransform panel = (RectTransform)dialogError.transform.parent;
        int width = Mathf.RoundToInt(panel.rect.width - 56);
        bool creating = applyCompatibility == null;
        identity.gameObject.SetActive(creating);
        location.gameObject.SetActive(creating);
        newFolderPathText.gameObject.SetActive(creating);
        typeLabel.gameObject.SetActive(createAsMod);
        modType.gameObject.SetActive(createAsMod);
        previewLabel.gameObject.SetActive(AllPacks);
        previewPack.gameObject.SetActive(AllPacks);
        baseLabel.text = createAsMod ? "Compatible with" : "Base game pack *";
        int top = creating ? 226 : 78;
        int left = createAsMod ? 232 : 0;
        int height = AllPacks ? 134 : 60;
        UILayout.SetSourceRect(compatibility, 28, top, width, height);
        UILayout.SetSourceRect(baseLabel.rectTransform, left, 0, width - left, 20);
        UILayout.SetSourceRect(
            (RectTransform)packChoiceDropdown.transform,
            left,
            24,
            width - left,
            36
        );
        top += height + 16;
        UILayout.SetSourceRect(location, 28, top, width, 60);
        if (creating)
            top += 68;
        helpText.text =
            !createAsMod
                ? "Players can select this game pack when starting a game. Edits are saved in its own project folder."
            : AllPacks
                ? "The preview pack only supplies examples while you edit. Players can enable this mod separately for each game pack."
            : VisualsOnly
                ? "Changes artwork, interface layouts and audio for this pack. Other players do not need the mod."
            : "Gameplay changes require this game pack and version. All players must use the same mod in multiplayer.";
        float pathHeight = creating
            ? Mathf.Max(
                22,
                newFolderPathText.GetPreferredValues(newFolderPathText.text, width, 0).y
            )
            : 0;
        float helpHeight = Mathf.Max(24, helpText.GetPreferredValues(helpText.text, width, 0).y);
        float errorHeight = string.IsNullOrEmpty(dialogError.text)
            ? 0
            : Mathf.Max(48, dialogError.GetPreferredValues(dialogError.text, width, 0).y);
        UILayout.SetSourceRect(
            newFolderPathText.rectTransform,
            28,
            top,
            Mathf.RoundToInt(width),
            Mathf.CeilToInt(pathHeight)
        );
        int helpTop = Mathf.CeilToInt(top + pathHeight + 8);
        UILayout.SetSourceRect(
            helpText.rectTransform,
            28,
            helpTop,
            Mathf.RoundToInt(width),
            Mathf.CeilToInt(helpHeight)
        );
        int errorTop = Mathf.CeilToInt(helpTop + helpHeight + 6);
        UILayout.SetSourceRect(
            dialogError.rectTransform,
            28,
            errorTop,
            Mathf.RoundToInt(width),
            Mathf.CeilToInt(errorHeight)
        );
        int buttonTop = Mathf.CeilToInt(errorTop + errorHeight + 8);
        UILayout.SetSourceRect(
            (RectTransform)dialogConfirmButton.transform,
            444,
            buttonTop,
            168,
            36
        );
        UILayout.SetSourceRect(
            (RectTransform)dialogCancelButton.transform,
            322,
            buttonTop,
            110,
            36
        );
        panel.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, buttonTop + 64);
    }

    /// <summary>
    /// Displays the parent folder chosen by the application's native file picker.
    /// </summary>
    /// <param name="folder">The selected parent directory.</param>
    public void SetLocation(string folder)
    {
        newFolderInput.SetTextWithoutNotify(folder);
        UpdateCreateAvailability();
    }

    /// <summary>
    /// Updates creation availability after a required value changes.
    /// </summary>
    /// <param name="value">The native control's current value.</param>
    private void HandleRequiredFieldChanged(string value) => UpdateCreateAvailability();

    /// <summary>
    /// Selects the inheritance source without making changes to the current project.
    /// </summary>
    /// <param name="index">The selected installed-pack index.</param>
    private void SelectBasePack(int index)
    {
        if (AllPacks)
            SelectPreview(previewPack.value);
        else
            SelectPreview(index - (VisualsOnly ? 1 : 0));
    }

    /// <summary>
    /// Changes the working pack without modifying which packs a visual mod supports.
    /// </summary>
    /// <param name="index">The selected preview pack.</param>
    private void SelectPreview(int index)
    {
        chosenPack = packs.ElementAtOrDefault(index);
        previewPack.SetValueWithoutNotify(index);
        UpdateCreateAvailability();
    }

    /// <summary>
    /// New presentation mods start out available for all game packs.
    /// </summary>
    /// <param name="index">The selected mod type.</param>
    private void SelectModType(int index) => RefreshPackOptions(VisualsOnly);

    /// <summary>
    /// Requests a native folder picker from the application controller.
    /// </summary>
    private void RequestBrowse() => BrowseRequested?.Invoke(newFolderInput.text);

    /// <summary>
    /// Shows the resulting destination and disables creation until required values are present.
    /// </summary>
    private void UpdateCreateAvailability()
    {
        newFolderPathText.text = string.IsNullOrWhiteSpace(newIDInput.text)
            ? "The project folder is named from its ID."
            : "Creates: "
                + newFolderInput.text.TrimEnd(
                    Path.DirectorySeparatorChar,
                    Path.AltDirectorySeparatorChar
                )
                + Path.DirectorySeparatorChar
                + newIDInput.text;
        dialogConfirmButton.interactable =
            chosenPack != null
            && (
                applyCompatibility != null
                || (
                    !string.IsNullOrWhiteSpace(newIDInput.text)
                    && !string.IsNullOrWhiteSpace(newNameInput.text)
                    && !string.IsNullOrWhiteSpace(newVersionInput.text)
                    && !string.IsNullOrWhiteSpace(newFolderInput.text)
                )
            );
        LayoutContent();
    }

    /// <summary>
    /// Suggests an identifier until the author explicitly edits it.
    /// </summary>
    /// <param name="name">The entered display name.</param>
    private void UpdatePackName(string name)
    {
        string next = Regex.Replace(name.ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
        if (newIDInput.text == automaticPackID)
            newIDInput.SetTextWithoutNotify(next);
        automaticPackID = next;
        UpdateCreateAvailability();
    }

    /// <summary>
    /// Submits entered values while keeping the form available if creation fails.
    /// </summary>
    private void Submit()
    {
        if (!dialogConfirmButton.interactable)
            return;
        errorNotice.Show(string.Empty);
        if (applyCompatibility != null)
        {
            applyCompatibility(chosenPack, VisualsOnly, AllPacks);
            return;
        }
        CreateRequested?.Invoke(
            chosenPack,
            newIDInput.text,
            newNameInput.text,
            newVersionInput.text,
            newFolderInput.text,
            createAsMod
        );
    }
}
