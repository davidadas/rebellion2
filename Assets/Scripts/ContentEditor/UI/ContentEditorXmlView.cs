using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Owns scoped XML drafts, text history and scrolling without applying project changes.
/// </summary>
public sealed class ContentEditorXmlView : MonoBehaviour
{
    internal const float DraftFooterHeight = 50;
    internal const float XmlDiscardWidth = 172;

    [SerializeField]
    private TMP_InputField input;

    [SerializeField]
    private TMP_Dropdown scopeDropdown;

    [SerializeField]
    private Button applyButton;

    [SerializeField]
    private Button discardButton;

    [SerializeField]
    private TextMeshProUGUI eventDraftStatus;

    private IReadOnlyList<ContentEditorXmlScope> scopes = Array.Empty<ContentEditorXmlScope>();
    private bool bound;
    private Func<bool> eventDraftChanged;
    private float headerOffset = 136;
    public event Action ApplyRequested;
    public event Action DiscardRequested;
    public event Action<int> ScopeRequested;
    internal event Action DraftChanged;
    public int ScopeIndex { get; private set; }
    public int ScopeCount => scopes.Count;
    public ContentEditorXmlScope Scope => scopes.ElementAtOrDefault(ScopeIndex);
    public string Text => input.text;
    public bool HasDraft => gameObject.activeSelf && DraftDiffers(input.text);
    public bool HasOpenChoice => scopeDropdown.IsExpanded;
    public TextInputHistory PendingTextHistory =>
        HasDraft ? input.GetComponent<TextInputHistory>() : null;

    /// <summary>
    /// Uses the authored XML as the undo baseline for a draft without typing history.
    /// </summary>
    /// <returns>The history that restored the text, or null when nothing changed.</returns>
    internal TextInputHistory UndoDraft()
    {
        TextInputHistory history = PendingTextHistory;
        return history?.Undo(Scope?.Text ?? string.Empty) == true ? history : null;
    }

    /// <summary>
    /// Connects authored controls before the first draft is displayed.
    /// </summary>
    private void Awake() => BindControls();

    /// <summary>
    /// Verifies references and connects one listener per control.
    /// </summary>
    private void BindControls()
    {
        if (bound)
            return;
        if (
            input == null
            || scopeDropdown == null
            || applyButton == null
            || discardButton == null
            || eventDraftStatus == null
        )
            throw new MissingReferenceException(name + " has incomplete XML editor references.");
        bound = true;
        applyButton.onClick.AddListener(RequestApply);
        discardButton.onClick.AddListener(RequestDiscard);
        scopeDropdown.onValueChanged.AddListener(RequestScope);
        input.onValueChanged.AddListener(HandleDraftChanged);
    }

    /// <summary>
    /// Releases authored control subscriptions.
    /// </summary>
    private void OnDestroy()
    {
        if (!bound)
            return;
        applyButton.onClick.RemoveListener(RequestApply);
        discardButton.onClick.RemoveListener(RequestDiscard);
        scopeDropdown.onValueChanged.RemoveListener(RequestScope);
        input.onValueChanged.RemoveListener(HandleDraftChanged);
    }

    /// <summary>
    /// Replaces the editable scopes after the workspace accepts a selection change.
    /// </summary>
    /// <param name="record">The selected definition.</param>
    /// <param name="fields">The fields represented by a combined inspector page.</param>
    public void Bind(
        ContentPackEditorRecord record,
        IReadOnlyList<ContentPackEditorField> fields
    ) => BindScopes(ContentEditorXmlScope.Create(record, fields));

    /// <summary>
    /// Replaces the editable blocks on the selected inspector page.
    /// </summary>
    /// <param name="blocks">The current authored blocks.</param>
    internal void BindScopes(IReadOnlyList<ContentEditorXmlScope> blocks)
    {
        BindControls();
        eventDraftChanged = null;
        scopes = blocks;
        ScopeIndex = 0;
        scopeDropdown.ClearOptions();
        scopeDropdown.AddOptions(scopes.Select(scope => scope.Caption).ToList());
        scopeDropdown.SetValueWithoutNotify(0);
        ResetDraft();
        Hide();
    }

    /// <summary>
    /// Shows the draft with a toolbar only when several blocks are available.
    /// </summary>
    public void Show()
    {
        eventDraftChanged = null;
        scopeDropdown.gameObject.SetActive(scopes.Count > 1);
        ((RectTransform)input.transform).offsetMax = new Vector2(
            0,
            -(headerOffset + (scopes.Count > 1 ? 42 : 0))
        );
        input.gameObject.SetActive(true);
        gameObject.SetActive(true);
        ShowDraftCommands(eventDraft: false);
        ResetDraft();
    }

    /// <summary>
    /// Keeps the editable block below all rows of the inspector's tab bar.
    /// </summary>
    /// <param name="offset">The bottom of the inspector header.</param>
    public void SetHeaderOffset(float offset)
    {
        headerOffset = offset;
        RectTransform selector = (RectTransform)scopeDropdown.transform;
        selector.offsetMin = new Vector2(0, -offset - 32);
        selector.offsetMax = new Vector2(0, -offset);
        if (gameObject.activeSelf)
            ((RectTransform)input.transform).offsetMax = new Vector2(
                0,
                -(offset + (scopes.Count > 1 ? 42 : 0))
            );
    }

    /// <summary>
    /// Enables draft actions only while an edited block differs from its accepted contents.
    /// </summary>
    /// <param name="text">The current XML draft.</param>
    private void HandleDraftChanged(string text)
    {
        UpdateDraftCommands(text);
        DraftChanged?.Invoke();
    }

    /// <summary>
    /// Refreshes draft commands without publishing a change to the editor surface.
    /// </summary>
    /// <param name="text">The current draft text.</param>
    private void UpdateDraftCommands(string text)
    {
        bool changed = DraftDiffers(text);
        applyButton.interactable = changed;
        discardButton.interactable = changed;
        eventDraftStatus.text = changed ? "Unapplied changes" : string.Empty;
    }

    /// <summary>
    /// Checks for changes to the authored XML or to the loose blocks in the same draft.
    /// </summary>
    /// <param name="text">The proposed XML.</param>
    /// <returns>Whether an edit remains unapplied.</returns>
    private bool DraftDiffers(string text) =>
        text != (Scope?.Text ?? string.Empty) || eventDraftChanged?.Invoke() == true;

    /// <summary>
    /// Replaces the draft text from an external authoring surface, routing through the normal
    /// change path so apply and discard stay in sync.
    /// </summary>
    /// <param name="text">The new XML draft text.</param>
    /// <param name="undoEdit">Restores local canvas state when undoing this replacement.</param>
    /// <param name="redoEdit">Restores local canvas state when redoing this replacement.</param>
    internal void SetDraftText(string text, Action undoEdit = null, Action redoEdit = null) =>
        input.GetComponent<TextInputHistory>().Replace(text, undoEdit, redoEdit);

    /// <summary>
    /// Places the source cursor at a validation error without changing the draft.
    /// </summary>
    /// <param name="line">The one-based line in the draft.</param>
    /// <param name="position">The one-based column on that line.</param>
    internal void FocusLocation(int line, int position)
    {
        string text = input.text;
        int cursor = 0;
        while (line > 1 && cursor < text.Length)
        {
            char character = text[cursor++];
            if (character == '\r' && cursor < text.Length && text[cursor] == '\n')
                cursor++;
            if (character is '\r' or '\n')
                line--;
        }
        while (position > 1 && cursor < text.Length && text[cursor] is not ('\r' or '\n'))
        {
            cursor++;
            position--;
        }
        input.Select();
        input.ActivateInputField();
        input.stringPosition = cursor;
        input.ForceLabelUpdate();
    }

    /// <summary>
    /// Shows draft commands for the event and optionally opens its source without resetting edits.
    /// </summary>
    /// <param name="showSource">Whether to show the editable event source.</param>
    /// <param name="hasLayoutChanges">Whether the event has pending loose block changes.</param>
    internal void ShowEventDraft(bool showSource, Func<bool> hasLayoutChanges)
    {
        eventDraftChanged = hasLayoutChanges;
        scopeDropdown.gameObject.SetActive(false);
        ((RectTransform)input.transform).offsetMax = new Vector2(0, -headerOffset);
        input.gameObject.SetActive(showSource);
        gameObject.SetActive(true);
        ShowDraftCommands(eventDraft: true);
        UpdateDraftCommands(input.text);
    }

    /// <summary>
    /// Labels and displays the shared draft actions for the current editing surface.
    /// </summary>
    /// <param name="eventDraft">Whether the actions apply to the whole event.</param>
    private void ShowDraftCommands(bool eventDraft)
    {
        applyButton.gameObject.SetActive(true);
        discardButton.gameObject.SetActive(true);
        applyButton.GetComponentInChildren<TMP_Text>(true).text = eventDraft
            ? "Apply event"
            : "Apply XML";
        discardButton.GetComponentInChildren<TMP_Text>(true).text = eventDraft
            ? "Discard"
            : "Discard XML edits";
        ((RectTransform)discardButton.transform).SetSizeWithCurrentAnchors(
            RectTransform.Axis.Horizontal,
            eventDraft ? 84 : XmlDiscardWidth
        );
        eventDraftStatus.gameObject.SetActive(eventDraft);
    }

    /// <summary>
    /// Reverts local canvas transfers along with the confirmed XML draft discard.
    /// </summary>
    internal void DiscardChanges()
    {
        input.GetComponent<TextInputHistory>().RevertCompanionEdits();
        ResetDraft();
    }

    /// <summary>
    /// Hides the editing surface without changing its committed XML.
    /// </summary>
    public void Hide() => gameObject.SetActive(false);

    /// <summary>
    /// Releases project-owned scopes before their project is closed.
    /// </summary>
    public void Clear()
    {
        eventDraftChanged = null;
        scopes = Array.Empty<ContentEditorXmlScope>();
        ScopeIndex = 0;
        scopeDropdown.ClearOptions();
        ResetDraft();
        Hide();
    }

    /// <summary>
    /// Restores the committed block and resets only that block's draft history.
    /// </summary>
    public void ResetDraft()
    {
        input.SetTextWithoutNotify(Scope?.Text ?? string.Empty);
        HandleDraftChanged(input.text);
        input.GetComponent<TextInputHistory>()?.ClearHistory();
        if (!gameObject.activeInHierarchy)
            return;
        input.textComponent.ForceMeshUpdate();
        input.verticalScrollbar.value = 0;
        input.verticalScrollbar.onValueChanged.Invoke(0);
    }

    /// <summary>
    /// Selects a block after pending changes have been handled by the workspace.
    /// </summary>
    /// <param name="index">The selected block.</param>
    public void SelectScope(int index)
    {
        if (index < 0 || index >= scopes.Count)
            throw new ArgumentOutOfRangeException(nameof(index));
        ScopeIndex = index;
        scopeDropdown.SetValueWithoutNotify(index);
        ResetDraft();
    }

    /// <summary>
    /// Opens the editable XML block containing a requested field.
    /// </summary>
    /// <param name="field">The field whose XML block should be selected.</param>
    /// <returns>Whether an editable block contains the field.</returns>
    internal bool SelectFieldScope(ContentPackEditorField field)
    {
        for (int index = 0; index < scopes.Count; index++)
        {
            if (field.XmlElement.AncestorsAndSelf().Contains(scopes[index].Element))
            {
                SelectScope(index);
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// Requests applying a draft through the workspace's project boundary.
    /// </summary>
    private void RequestApply() => ApplyRequested?.Invoke();

    /// <summary>
    /// Requests confirmation before discarding a draft.
    /// </summary>
    private void RequestDiscard() => DiscardRequested?.Invoke();

    /// <summary>
    /// Requests a context change while preserving the currently committed selection.
    /// </summary>
    /// <param name="index">The proposed block.</param>
    private void RequestScope(int index)
    {
        scopeDropdown.SetValueWithoutNotify(ScopeIndex);
        ScopeRequested?.Invoke(index);
    }
}
