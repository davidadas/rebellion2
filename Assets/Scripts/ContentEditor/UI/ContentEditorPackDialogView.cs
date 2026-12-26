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

    private enum ProjectGoal
    {
        Choosing,
        Campaign,
        AddOn,
        Universe,
    }

    [SerializeField]
    private RectTransform panel;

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
    private RectTransform libraryNotice;

    [SerializeField]
    private Button useProjectsButton;

    [SerializeField]
    private TextMeshProUGUI helpText;

    [SerializeField]
    private TextMeshProUGUI heading;

    [SerializeField]
    private RectTransform choices;

    [SerializeField]
    private Button campaignButton;

    [SerializeField]
    private Button addOnButton;

    [SerializeField]
    private Button universeButton;

    [SerializeField]
    private Button backButton;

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
    private ContentPackDefinition universeBase;
    private string packLocation;
    private string projectsLocation;
    private string automaticPackID = string.Empty;
    private float contentZoom = 1;
    private bool bound;
    private bool allPacksDraft;
    private ProjectGoal goal;
    private Action<ContentPackDefinition, bool, bool> applyCompatibility;

    private bool CreateAsMod => goal == ProjectGoal.AddOn;
    internal bool VisualsOnly => CreateAsMod && modType.value == 1;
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
            panel == null
            || newIDInput == null
            || newNameInput == null
            || newVersionInput == null
            || newFolderInput == null
            || newFolderPathText == null
            || libraryNotice == null
            || useProjectsButton == null
            || helpText == null
            || heading == null
            || choices == null
            || campaignButton == null
            || addOnButton == null
            || universeButton == null
            || backButton == null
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
        campaignButton.onClick.AddListener(ChooseCampaign);
        addOnButton.onClick.AddListener(ChooseAddOn);
        universeButton.onClick.AddListener(ChooseUniverse);
        backButton.onClick.AddListener(ShowChoices);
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
        useProjectsButton.onClick.AddListener(UseProjectsFolder);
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
        campaignButton.onClick.RemoveListener(ChooseCampaign);
        addOnButton.onClick.RemoveListener(ChooseAddOn);
        universeButton.onClick.RemoveListener(ChooseUniverse);
        backButton.onClick.RemoveListener(ShowChoices);
        newNameInput.onValueChanged.RemoveListener(UpdatePackName);
        newIDInput.onValueChanged.RemoveListener(HandleRequiredFieldChanged);
        newVersionInput.onValueChanged.RemoveListener(HandleRequiredFieldChanged);
        newFolderInput.onValueChanged.RemoveListener(HandleRequiredFieldChanged);
        modType.onValueChanged.RemoveListener(SelectModType);
        previewPack.onValueChanged.RemoveListener(SelectPreview);
        packChoiceDropdown.onValueChanged.RemoveListener(SelectBasePack);
        folderBrowseButton.onClick.RemoveListener(RequestBrowse);
        useProjectsButton.onClick.RemoveListener(UseProjectsFolder);
        dialogConfirmButton.onClick.RemoveListener(Submit);
        dialogCancelButton.onClick.RemoveListener(Hide);
    }

    /// <summary>
    /// Configures the installed inheritance choices and initial working directory.
    /// </summary>
    /// <param name="definitions">The installed pack choices.</param>
    /// <param name="contentRoot">The installed Content directory.</param>
    public void Initialize(IReadOnlyList<ContentPackDefinition> definitions, string contentRoot)
    {
        BindControls();
        packs.Clear();
        if (definitions != null)
            packs.AddRange(definitions);
        chosenPack =
            packs.Count == 0 ? null : ContentEditorModCatalog.SelectPackRelease(packs, packs[0].ID);
        packLocation = ContentFileResolver.ResolveModsRootPath(contentRoot);
        projectsLocation = ContentFileResolver.ResolveProjectsRootPath(contentRoot);
    }

    /// <summary>
    /// Starts a new draft and asks what the author wants to create.
    /// </summary>
    public void Show()
    {
        BindControls();
        applyCompatibility = null;
        goal = ProjectGoal.Choosing;
        allPacksDraft = false;
        universeBase = null;
        modType.SetValueWithoutNotify(0);
        automaticPackID = string.Empty;
        newNameInput.SetTextWithoutNotify(string.Empty);
        newIDInput.SetTextWithoutNotify(string.Empty);
        newFolderInput.SetTextWithoutNotify(packLocation);
        newVersionInput.SetTextWithoutNotify("1.0.0");
        ShowChoices();
        gameObject.SetActive(true);
        transform.SetAsLastSibling();
    }

    /// <summary>
    /// Returns to the project choices without discarding the author's draft.
    /// </summary>
    private void ShowChoices()
    {
        if (CreateAsMod)
            allPacksDraft = AllPacks;
        goal = ProjectGoal.Choosing;
        heading.text = "New project";
        errorNotice.Show(string.Empty);
        LayoutContent();
    }

    /// <summary>
    /// Keeps campaign-specific rules in a separately selectable game pack.
    /// </summary>
    private void ChooseCampaign() =>
        Choose(ProjectGoal.Campaign, "New campaign or challenge", "Create campaign", "my-campaign");

    /// <summary>
    /// Enables mod compatibility settings for an add-on.
    /// </summary>
    private void ChooseAddOn() =>
        Choose(ProjectGoal.AddOn, "New add-on", "Create add-on", "my-add-on");

    /// <summary>
    /// Starts an independent setting with optional inheritance from an installed pack.
    /// </summary>
    private void ChooseUniverse() =>
        Choose(ProjectGoal.Universe, "New game universe", "Create universe", "my-universe");

    /// <summary>
    /// Applies the selected goal while keeping any custom destination and draft fields.
    /// </summary>
    /// <param name="selection">The author's goal.</param>
    /// <param name="title">The form heading.</param>
    /// <param name="action">The creation button caption.</param>
    /// <param name="example">An example project ID.</param>
    private void Choose(ProjectGoal selection, string title, string action, string example)
    {
        goal = selection;
        heading.text = title;
        ((TMP_Text)newIDInput.placeholder).text = example;
        dialogConfirmButton.GetComponentInChildren<TMP_Text>(true).text = action;
        UpdateDefaultLocation();
        RefreshPackOptions(VisualsOnly && allPacksDraft);
    }

    /// <summary>
    /// Keeps incomplete universes out of the installed game pack list and preserves custom paths.
    /// </summary>
    private void UpdateDefaultLocation()
    {
        if (newFolderInput.text == packLocation || newFolderInput.text == projectsLocation)
            newFolderInput.SetTextWithoutNotify(
                CreateAsMod || (goal == ProjectGoal.Universe && universeBase == null)
                    ? projectsLocation
                    : packLocation
            );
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
        goal = ProjectGoal.AddOn;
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
        if (goal == ProjectGoal.Universe)
        {
            names.Insert(0, "None");
            selected = packs.IndexOf(universeBase) + 1;
        }
        else if (VisualsOnly)
        {
            names.Insert(0, "All game packs");
            selected = allPacks ? 0 : selected + 1;
        }
        packChoiceDropdown.ClearOptions();
        packChoiceDropdown.AddOptions(names);
        packChoiceDropdown.SetValueWithoutNotify(selected);
        packChoiceDropdown.RefreshShownValue();
        UpdateCreateAvailability();
        SetCaptionHelp(
            baseLabel,
            goal == ProjectGoal.Universe
                    ? "Choose None to start from scratch, or select a game pack to inherit its content."
                : !CreateAsMod
                    ? "Choose the pack that supplies the content you leave unchanged. Your edits are saved separately."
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
    /// Remembers the editor zoom across dialog steps and updates an open panel in place.
    /// </summary>
    /// <param name="zoom">The requested workbench scale.</param>
    internal void SetContentZoom(float zoom)
    {
        contentZoom = zoom;
        if (IsOpen)
            OnRectTransformDimensionsChange();
    }

    /// <summary>
    /// Refits the centered panel while leaving its full-window input blocker unscaled.
    /// </summary>
    private void OnRectTransformDimensionsChange()
    {
        if (panel != null)
            UILayout.FitPanel(panel, preferredScale: contentZoom);
    }

    /// <summary>
    /// Keeps complete destination paths and wrapped errors above the dialog's action row.
    /// </summary>
    private void LayoutContent()
    {
        int width = Mathf.RoundToInt(panel.rect.width - 56);
        bool choosing = goal == ProjectGoal.Choosing;
        bool creating = !choosing && applyCompatibility == null;
        choices.gameObject.SetActive(choosing);
        compatibility.gameObject.SetActive(!choosing);
        helpText.gameObject.SetActive(!choosing);
        backButton.gameObject.SetActive(creating);
        dialogConfirmButton.gameObject.SetActive(!choosing);
        identity.gameObject.SetActive(creating);
        location.gameObject.SetActive(creating);
        newFolderPathText.gameObject.SetActive(creating);
        libraryNotice.gameObject.SetActive(creating && CreateAsMod && IsOutsideLibrary());
        int errorTop = choosing
            ? UILayout.GetSourceRect(choices).yMax + 8
            : LayoutForm(width, creating);
        float errorHeight = string.IsNullOrEmpty(dialogError.text)
            ? 0
            : Mathf.Max(48, dialogError.GetPreferredValues(dialogError.text, width, 0).y);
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
            choosing ? 502 : 322,
            buttonTop,
            110,
            36
        );
        UILayout.SetSourceRect((RectTransform)backButton.transform, 28, buttonTop, 110, 36);
        panel.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, buttonTop + 64);
        UILayout.FitPanel(panel, preferredScale: contentZoom);
    }

    /// <summary>
    /// Positions the details for a new project or an existing mod's compatibility settings.
    /// </summary>
    /// <param name="width">The available width inside the panel.</param>
    /// <param name="creating">Whether to include project identity and destination.</param>
    /// <returns>The first available position below the form.</returns>
    private int LayoutForm(int width, bool creating)
    {
        typeLabel.gameObject.SetActive(CreateAsMod);
        modType.gameObject.SetActive(CreateAsMod);
        previewLabel.gameObject.SetActive(AllPacks);
        previewPack.gameObject.SetActive(AllPacks);
        baseLabel.text =
            goal == ProjectGoal.Universe ? "Base game pack (optional)"
            : CreateAsMod ? "Compatible with"
            : "Game pack to build on *";
        int top = creating ? 226 : 78;
        int left = CreateAsMod ? 232 : 0;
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
            goal == ProjectGoal.Campaign
                ? "Your campaign builds on this pack without changing it. Players install both packs and select your campaign under Game pack in Custom Game."
            : goal == ProjectGoal.Universe && universeBase == null
                ? "Start from scratch with empty catalogs. Add factions, planets and campaign rules before playing."
            : goal == ProjectGoal.Universe
                ? "Your changes go in a separate pack. The selected pack supplies everything else, so players need both installed."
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
        UILayout.SetSourceRect(
            newFolderPathText.rectTransform,
            28,
            top,
            Mathf.RoundToInt(width),
            Mathf.CeilToInt(pathHeight)
        );
        int helpTop = Mathf.CeilToInt(top + pathHeight + 8);
        if (libraryNotice.gameObject.activeSelf)
        {
            UILayout.SetSourceRect(libraryNotice, 28, helpTop, width, 34);
            helpTop += 42;
        }
        UILayout.SetSourceRect(
            helpText.rectTransform,
            28,
            helpTop,
            Mathf.RoundToInt(width),
            Mathf.CeilToInt(helpHeight)
        );
        return Mathf.CeilToInt(helpTop + helpHeight + 6);
    }

    /// <summary>
    /// Checks the parent folder against the two roots whose direct children appear in the Library.
    /// </summary>
    /// <returns>Whether the proposed add-on will be outside both discovery roots.</returns>
    private bool IsOutsideLibrary()
    {
        string folder = newFolderInput.text;
        if (string.IsNullOrWhiteSpace(folder))
            return false;
        try
        {
            return Path.GetRelativePath(projectsLocation, folder) != "."
                && Path.GetRelativePath(packLocation, folder) != ".";
        }
        catch (Exception error)
            when (error is ArgumentException or NotSupportedException or PathTooLongException)
        {
            // Leave incomplete paths to the creation flow's existing validation.
            return false;
        }
    }

    /// <summary>
    /// Restores the default add-on location while preserving the current draft.
    /// </summary>
    private void UseProjectsFolder() => SetLocation(projectsLocation);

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
        if (goal == ProjectGoal.Universe)
        {
            universeBase = index == 0 ? null : packs[index - 1];
            UpdateDefaultLocation();
            UpdateCreateAvailability();
        }
        else if (AllPacks)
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
            (goal == ProjectGoal.Universe || chosenPack != null)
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
        if (goal == ProjectGoal.Choosing || !dialogConfirmButton.interactable)
            return;
        errorNotice.Show(string.Empty);
        if (applyCompatibility != null)
        {
            applyCompatibility(chosenPack, VisualsOnly, AllPacks);
            return;
        }
        CreateRequested?.Invoke(
            goal == ProjectGoal.Universe ? universeBase : chosenPack,
            newIDInput.text,
            newNameInput.text,
            newVersionInput.text,
            newFolderInput.text,
            CreateAsMod
        );
    }
}
