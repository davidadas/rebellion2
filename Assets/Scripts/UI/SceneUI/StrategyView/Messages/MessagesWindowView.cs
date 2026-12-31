using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// Renders immutable Messages snapshots and emits semantic interaction gestures.
/// </summary>
public sealed class MessagesWindowView : MonoBehaviour, ICancelable
{
    [SerializeField]
    private UIWindow windowShell;

    [SerializeField]
    private RawImage overlayFrameImage;

    [SerializeField]
    private MessagesCommandBarView commandBar;

    [SerializeField]
    private MessagesIndexPanelView indexPanel;

    [SerializeField]
    private MessagesDetailPanelView detailPanel;

    private bool initialized;
    private bool renderedDetail;

    /// <summary>
    /// Reads the current arrow-key policy even if the preset changes while the window stays open.
    /// </summary>
    internal Func<bool> ScrollReportText { private get; set; }

    /// <summary>
    /// Gets the named source rectangles of the message detail panel.
    /// </summary>
    public IReadOnlyDictionary<string, WindowLayoutRegion> LayoutRegions =>
        detailPanel.LayoutRegions;

    /// <summary>
    /// Raised when the owning strategy window should close.
    /// </summary>
    public event Action<MessagesWindowView> CloseRequested;

    /// <summary>
    /// Raised when an index row requests the strategy context menu.
    /// </summary>
    public event Action<MessagesWindowView, PointerEventData> ContextRequested;

    /// <summary>
    /// Raised when a command control requests its configured press sound.
    /// </summary>
    public event Action ControlPressed;

    /// <summary>
    /// Raised when the view is destroyed so its controller can release subscriptions.
    /// </summary>
    public event Action<MessagesWindowView> Destroyed;

    /// <summary>
    /// Raised when the selected message should be displayed.
    /// </summary>
    public event Action<MessagesWindowView> DisplayRequested;

    /// <summary>
    /// Raised when the message index should be displayed.
    /// </summary>
    public event Action<MessagesWindowView> IndexRequested;

    /// <summary>
    /// Raised when selection should move toward newer source indexes.
    /// </summary>
    public event Action<MessagesWindowView> MessageNextRequested;

    /// <summary>
    /// Raised when selection should move toward older source indexes.
    /// </summary>
    public event Action<MessagesWindowView> MessagePreviousRequested;

    /// <summary>
    /// Raised when the selected messages should be removed.
    /// </summary>
    public event Action<MessagesWindowView> MessageRemovalRequested;

    /// <summary>
    /// Raised when a message row is activated.
    /// </summary>
    public event Action<MessagesWindowView, string> MessageRowActivated;

    /// <summary>
    /// Raised when a message row is selected.
    /// </summary>
    public event Action<MessagesWindowView, string> MessageRowSelected;

    /// <summary>
    /// Raised when every message in the active tab should be selected.
    /// </summary>
    public event Action<MessagesWindowView> MessageSelectAllRequested;

    /// <summary>
    /// Raised when the selected message target should be opened.
    /// </summary>
    public event Action<MessagesWindowView> MessageTargetRequested;

    /// <summary>
    /// Raised when the continuing mission represented by the selected report should remain active.
    /// </summary>
    public event Action<MessagesWindowView> MissionContinueRequested;

    /// <summary>
    /// Raised when the continuing mission represented by the selected report should be aborted.
    /// </summary>
    public event Action<MessagesWindowView> MissionAbortRequested;

    /// <summary>
    /// Raised when notification policy should be toggled for the active tab.
    /// </summary>
    public event Action<MessagesWindowView> NotificationToggleRequested;

    /// <summary>
    /// Raised when another semantic Messages tab is requested.
    /// </summary>
    internal event Action<MessagesWindowView, MessagesTab> TabRequested;

    /// <summary>
    /// Reports whether the selected message displays a content region.
    /// </summary>
    /// <param name="member">The layout member to inspect.</param>
    /// <returns>Whether that region is displayed.</returns>
    public bool IsRegionVisible(string member) =>
        renderedDetail && detailPanel.IsRegionVisible(member);

    /// <summary>
    /// Applies the faction's optional message layout to the detail panel.
    /// </summary>
    /// <param name="layout">The optional message-region bounds.</param>
    public void ApplyLayout(MessagesWindowLayout layout)
    {
        EnsureInitialized();
        detailPanel.ApplyLayout(layout);
    }

    /// <summary>
    /// Applies a complete Messages presentation snapshot to the authored hierarchy.
    /// </summary>
    /// <param name="data">The projected Messages presentation.</param>
    public void Render(MessagesWindowRenderData data)
    {
        EnsureInitialized();
        if (data == null)
            throw new ArgumentNullException(nameof(data));

        UILayout.SetSourcePosition(
            transform as RectTransform,
            data.FramePosition.x,
            data.FramePosition.y
        );
        UILayout.SetImageTexture(overlayFrameImage, data.OverlayFrameTexture);
        commandBar.Render(data.CommandBar);

        renderedDetail = data.DetailVisible;
        if (data.DetailVisible)
        {
            indexPanel.Hide();
            detailPanel.Render(data.DetailPanel);
        }
        else
        {
            detailPanel.Hide();
            indexPanel.Render(data.IndexPanel);
        }

        gameObject.SetActive(true);
    }

    /// <summary>
    /// Returns detail or a chat draft to the index before the owning window can close.
    /// </summary>
    /// <returns>True when a panel inside the window handled cancellation.</returns>
    public bool TryCancel()
    {
        if (!renderedDetail || IndexRequested == null)
            return false;
        IndexRequested?.Invoke(this);
        return true;
    }

    /// <summary>
    /// Verifies authored references and binds focused child views.
    /// </summary>
    private void Awake()
    {
        EnsureInitialized();
    }

    /// <summary>
    /// Notifies the controller that this view can release its subscriptions and state.
    /// </summary>
    private void OnDestroy()
    {
        UnbindChildViews();
        Destroyed?.Invoke(this);
    }

    /// <summary>
    /// Reserves message navigation, selection and removal while this window has focus.
    /// </summary>
    /// <param name="key">The pressed key.</param>
    /// <returns>Whether the message list handles the key.</returns>
    internal bool OwnsShortcut(Key key) =>
        CanNavigateRows()
        && (
            key is Key.UpArrow or Key.DownArrow or Key.Delete or Key.Backspace
            || key == Key.A
                && Keyboard.current is Keyboard keyboard
                && IsSelectAllModifierPressed(keyboard)
        );

    /// <summary>
    /// Navigates the report list or scrolls the open report with the original controls.
    /// </summary>
    /// <param name="movement">The movement in displayed row order.</param>
    internal void NavigateRows(ListNavigation movement)
    {
        if (renderedDetail && ScrollReportText?.Invoke() == true)
        {
            if (movement is ListNavigation.Up or ListNavigation.Down)
                detailPanel.ScrollLine(movement == ListNavigation.Down);
            return;
        }

        // Move the focused row itself so a subsequent Submit opens the selected message.
        // Without row focus, the controller owns the current report and its display order.
        if (movement is ListNavigation.Up or ListNavigation.Down && !HasFocusedMessageRow())
        {
            if (movement == ListNavigation.Down)
                MessagePreviousRequested?.Invoke(this);
            else
                MessageNextRequested?.Invoke(this);
        }
        else if (!renderedDetail)
            indexPanel.NavigateRows(movement);
    }

    /// <summary>
    /// Translates active-window keyboard input into semantic Messages gestures.
    /// </summary>
    private void Update()
    {
        if (!CanNavigateRows())
            return;

        Keyboard keyboard = Keyboard.current;
        if (keyboard == null)
            return;

        bool rowHasFocus = HasFocusedMessageRow();
        if (!rowHasFocus && UIInputFocus.WasPressed(keyboard.upArrowKey))
        {
            NavigateRows(ListNavigation.Up);
            return;
        }

        if (!rowHasFocus && UIInputFocus.WasPressed(keyboard.downArrowKey))
        {
            NavigateRows(ListNavigation.Down);
            return;
        }

        if (IsSelectAllModifierPressed(keyboard) && UIInputFocus.WasPressed(keyboard.aKey))
            MessageSelectAllRequested?.Invoke(this);
        else if (
            UIInputFocus.WasPressed(keyboard.deleteKey)
            || UIInputFocus.WasPressed(keyboard.backspaceKey)
        )
            MessageRemovalRequested?.Invoke(this);
    }

    /// <summary>
    /// Initializes child event routing exactly once.
    /// </summary>
    private void EnsureInitialized()
    {
        if (initialized)
            return;

        VerifyReferences();
        indexPanel.Initialize(CanNavigateRows, transform);
        commandBar.CloseRequested += HandleCloseRequested;
        commandBar.ControlPressed += HandleControlPressed;
        commandBar.DisplayRequested += HandleDisplayRequested;
        commandBar.IndexRequested += HandleIndexRequested;
        commandBar.SignalRequested += HandleSignalRequested;
        commandBar.TargetRequested += HandleTargetRequested;
        indexPanel.ContextRequested += HandleContextRequested;
        indexPanel.RemoveSelectedRequested += HandleRemoveSelectedRequested;
        indexPanel.RowClicked += HandleRowClicked;
        indexPanel.RowDoubleClicked += HandleRowDoubleClicked;
        indexPanel.SelectAllRequested += HandleSelectAllRequested;
        indexPanel.TabRequested += HandleTabRequested;
        detailPanel.NextRequested += HandleNextRequested;
        detailPanel.PreviousRequested += HandlePreviousRequested;
        detailPanel.MissionChoiceControlPressed += HandleControlPressed;
        detailPanel.MissionContinueRequested += HandleMissionContinueRequested;
        detailPanel.MissionAbortRequested += HandleMissionAbortRequested;
        initialized = true;
    }

    /// <summary>
    /// Detaches every child-view event owned by this window.
    /// </summary>
    private void UnbindChildViews()
    {
        if (!initialized)
            return;

        if (commandBar != null)
        {
            commandBar.CloseRequested -= HandleCloseRequested;
            commandBar.ControlPressed -= HandleControlPressed;
            commandBar.DisplayRequested -= HandleDisplayRequested;
            commandBar.IndexRequested -= HandleIndexRequested;
            commandBar.SignalRequested -= HandleSignalRequested;
            commandBar.TargetRequested -= HandleTargetRequested;
        }

        if (indexPanel != null)
        {
            indexPanel.ContextRequested -= HandleContextRequested;
            indexPanel.RemoveSelectedRequested -= HandleRemoveSelectedRequested;
            indexPanel.RowClicked -= HandleRowClicked;
            indexPanel.RowDoubleClicked -= HandleRowDoubleClicked;
            indexPanel.SelectAllRequested -= HandleSelectAllRequested;
            indexPanel.TabRequested -= HandleTabRequested;
        }

        if (detailPanel != null)
        {
            detailPanel.NextRequested -= HandleNextRequested;
            detailPanel.PreviousRequested -= HandlePreviousRequested;
            detailPanel.MissionChoiceControlPressed -= HandleControlPressed;
            detailPanel.MissionContinueRequested -= HandleMissionContinueRequested;
            detailPanel.MissionAbortRequested -= HandleMissionAbortRequested;
        }
    }

    /// <summary>
    /// Emits the semantic close command.
    /// </summary>
    private void HandleCloseRequested()
    {
        CloseRequested?.Invoke(this);
    }

    /// <summary>
    /// Emits a row context-menu gesture.
    /// </summary>
    /// <param name="eventData">The pointer event that requested the context menu.</param>
    private void HandleContextRequested(PointerEventData eventData)
    {
        ContextRequested?.Invoke(this, eventData);
    }

    /// <summary>
    /// Forwards a command-control press gesture.
    /// </summary>
    private void HandleControlPressed()
    {
        ControlPressed?.Invoke();
    }

    /// <summary>
    /// Emits the semantic display command.
    /// </summary>
    private void HandleDisplayRequested()
    {
        DisplayRequested?.Invoke(this);
    }

    /// <summary>
    /// Emits the semantic index command.
    /// </summary>
    private void HandleIndexRequested()
    {
        IndexRequested?.Invoke(this);
    }

    /// <summary>
    /// Emits the semantic next-message command.
    /// </summary>
    private void HandleNextRequested()
    {
        MessageNextRequested?.Invoke(this);
    }

    /// <summary>
    /// Emits the semantic previous-message command.
    /// </summary>
    private void HandlePreviousRequested()
    {
        MessagePreviousRequested?.Invoke(this);
    }

    /// <summary>
    /// Emits the semantic continue-mission choice.
    /// </summary>
    private void HandleMissionContinueRequested()
    {
        MissionContinueRequested?.Invoke(this);
    }

    /// <summary>
    /// Emits the semantic abort-mission choice.
    /// </summary>
    private void HandleMissionAbortRequested()
    {
        MissionAbortRequested?.Invoke(this);
    }

    /// <summary>
    /// Emits the semantic remove-selected command.
    /// </summary>
    private void HandleRemoveSelectedRequested()
    {
        MessageRemovalRequested?.Invoke(this);
    }

    /// <summary>
    /// Emits a semantic row-selection gesture.
    /// </summary>
    /// <param name="messageId">The selected source message identifier.</param>
    private void HandleRowClicked(string messageId)
    {
        MessageRowSelected?.Invoke(this, messageId);
    }

    /// <summary>
    /// Emits a semantic row-activation gesture.
    /// </summary>
    /// <param name="messageId">The activated source message identifier.</param>
    private void HandleRowDoubleClicked(string messageId)
    {
        MessageRowActivated?.Invoke(this, messageId);
    }

    /// <summary>
    /// Emits the semantic select-all command.
    /// </summary>
    private void HandleSelectAllRequested()
    {
        MessageSelectAllRequested?.Invoke(this);
    }

    /// <summary>
    /// Emits the semantic notification-toggle command.
    /// </summary>
    private void HandleSignalRequested()
    {
        NotificationToggleRequested?.Invoke(this);
    }

    /// <summary>
    /// Emits a semantic tab-selection gesture.
    /// </summary>
    /// <param name="tab">The requested semantic Messages tab.</param>
    private void HandleTabRequested(MessagesTab tab)
    {
        TabRequested?.Invoke(this, tab);
    }

    /// <summary>
    /// Emits the semantic target-navigation command.
    /// </summary>
    private void HandleTargetRequested()
    {
        MessageTargetRequested?.Invoke(this);
    }

    /// <summary>
    /// Recognizes either Control or Command for list selection.
    /// </summary>
    /// <param name="keyboard">The active keyboard.</param>
    /// <returns>Whether a selection modifier is held.</returns>
    private static bool IsSelectAllModifierPressed(Keyboard keyboard) =>
        keyboard.ctrlKey.isPressed
        || keyboard.leftCommandKey.isPressed
        || keyboard.rightCommandKey.isPressed;

    /// <summary>
    /// Returns whether the event system is routing navigation through a message row.
    /// </summary>
    /// <returns>True when a row inside this window owns keyboard focus.</returns>
    private bool HasFocusedMessageRow()
    {
        GameObject selectedObject = EventSystem.current?.currentSelectedGameObject;
        if (selectedObject == null)
            return false;

        return selectedObject.activeInHierarchy
            && selectedObject.transform.IsChildOf(transform)
            && selectedObject.GetComponentInParent<MessageWindowRowView>() != null;
    }

    /// <summary>
    /// Returns whether the owning Messages window currently accepts keyboard navigation.
    /// </summary>
    /// <returns>True when the active window has keyboard input.</returns>
    private bool CanNavigateRows()
    {
        return windowShell.ActiveWindow && !UIInputFocus.BlocksShortcuts;
    }

    /// <summary>
    /// Verifies every authored root and child-view reference before use.
    /// </summary>
    private void VerifyReferences()
    {
        if (windowShell == null)
            throw new MissingReferenceException($"{name}/WindowShell is missing.");
        if (overlayFrameImage == null)
            throw new MissingReferenceException($"{name}/OverlayFrameImage is missing.");
        if (commandBar == null)
            throw new MissingReferenceException($"{name}/CommandBar is missing.");
        if (indexPanel == null)
            throw new MissingReferenceException($"{name}/IndexPanel is missing.");
        if (detailPanel == null)
            throw new MissingReferenceException($"{name}/DetailPanel is missing.");
    }
}
