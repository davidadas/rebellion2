using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Messages;
using Rebellion.Game.Missions;
using Rebellion.PlayerRequests;
using Rebellion.SceneGraph;
using Rebellion.Util.Logging;
using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>
/// Performs window-level actions requested by the Messages feature.
/// </summary>
public interface IMessagesWindowActions
{
    /// <summary>
    /// Opens a combat report in the battle-result view.
    /// </summary>
    /// <param name="report">The durable combat report.</param>
    /// <param name="returnTab">The Messages tab to restore when the report is closed.</param>
    void OpenCombatReport(CombatReport report, MessagesTab returnTab);

    /// <summary>
    /// Opens the strategy location represented by a message target.
    /// </summary>
    /// <param name="targetInstanceId">The preferred target instance identifier.</param>
    /// <param name="secondaryTargetInstanceId">The fallback target instance identifier.</param>
    /// <param name="locationInstanceId">The event location instance identifier.</param>
    /// <returns>True when a target location was opened.</returns>
    bool OpenMessageTarget(
        string targetInstanceId,
        string secondaryTargetInstanceId,
        string locationInstanceId
    );

    /// <summary>
    /// Aborts the active mission represented by a continuing mission report.
    /// </summary>
    /// <param name="missionInstanceId">The active mission identifier.</param>
    /// <returns>A task containing true when the mission was aborted.</returns>
    Task<bool> TryAbortMissionAsync(string missionInstanceId);
}

/// <summary>
/// Owns per-window Messages state, domain mutations, audio policy, and navigation requests.
/// </summary>
public sealed class MessagesWindowController
{
    private readonly Action<UIWindow> closeWindow;
    private readonly List<AudioPlaybackHandle> detailAudioPlaybacks =
        new List<AudioPlaybackHandle>();
    private readonly Func<Vector2Int> getWindowPosition;
    private readonly Func<SelectionModifierState> getSelectionModifiers;
    private readonly Func<UIContext> getUIContext;
    private readonly Action markDirty;
    private readonly Action<string> playSfx;
    private readonly Func<string, AudioPlaybackHandle> playSfxInstance;
    private readonly HashSet<string> pendingMissionAborts = new HashSet<string>(
        StringComparer.Ordinal
    );
    private readonly Dictionary<MessagesWindowView, MessagesWindowSession> sessions =
        new Dictionary<MessagesWindowView, MessagesWindowSession>();
    private readonly Func<bool> useOriginalControls;
    private readonly StrategyWindowLayerView windowLayer;
    private readonly UIWindowManager windowManager;
    private readonly MessagesPlayerActions messageActions;
    private IMessagesWindowActions actions;

    /// <summary>
    /// Gets whether a Messages window is currently registered.
    /// </summary>
    public bool IsOpen => FindWindow() != null;

    /// <summary>
    /// Gets whether the foreground report has a default action for Enter.
    /// </summary>
    internal bool OwnsSubmit => TryGetDetailAction(out _, out _);

    private bool UsesOriginalControls => useOriginalControls?.Invoke() == true;

    /// <summary>
    /// Creates the Messages feature controller with current presentation-resource access.
    /// </summary>
    /// <param name="playerRequests">The active player action execution boundary.</param>
    /// <param name="playSfx">Plays a strategy sound effect path.</param>
    /// <param name="playSfxInstance">Plays an independently controllable sound effect path.</param>
    /// <param name="getUIContext">Resolves the current theme and texture context.</param>
    /// <param name="windowLayer">Provides the authored Messages prefab and modal layer.</param>
    /// <param name="windowManager">Owns strategy-window creation, focus, and registration.</param>
    /// <param name="getWindowPosition">Returns the authored Messages placement.</param>
    /// <param name="closeWindow">Closes a registered strategy window.</param>
    /// <param name="markDirty">Invalidates strategy presentation after window changes.</param>
    /// <param name="getSelectionModifiers">Returns the active list-selection modifiers.</param>
    /// <param name="useOriginalControls">Whether the report list should start with a keyboard selection.</param>
    public MessagesWindowController(
        IPlayerRequestDispatcher playerRequests,
        Action<string> playSfx,
        Func<string, AudioPlaybackHandle> playSfxInstance,
        Func<UIContext> getUIContext,
        StrategyWindowLayerView windowLayer,
        UIWindowManager windowManager,
        Func<Vector2Int> getWindowPosition,
        Action<UIWindow> closeWindow,
        Action markDirty,
        Func<SelectionModifierState> getSelectionModifiers,
        Func<bool> useOriginalControls = null
    )
    {
        this.playSfx = playSfx ?? throw new ArgumentNullException(nameof(playSfx));
        this.playSfxInstance =
            playSfxInstance ?? throw new ArgumentNullException(nameof(playSfxInstance));
        this.getUIContext = getUIContext ?? throw new ArgumentNullException(nameof(getUIContext));
        this.windowLayer = windowLayer ?? throw new ArgumentNullException(nameof(windowLayer));
        this.windowManager =
            windowManager ?? throw new ArgumentNullException(nameof(windowManager));
        this.getWindowPosition =
            getWindowPosition ?? throw new ArgumentNullException(nameof(getWindowPosition));
        this.closeWindow = closeWindow ?? throw new ArgumentNullException(nameof(closeWindow));
        this.markDirty = markDirty ?? throw new ArgumentNullException(nameof(markDirty));
        this.getSelectionModifiers =
            getSelectionModifiers ?? throw new ArgumentNullException(nameof(getSelectionModifiers));
        this.useOriginalControls = useOriginalControls;
        messageActions = new MessagesPlayerActions(
            playerRequests,
            () => getUIContext()?.Game?.GetPlayerFaction()
        );
        this.windowManager.WindowClosed += HandleWindowClosed;
    }

    /// <summary>
    /// Connects the controller to window-level strategy actions.
    /// </summary>
    /// <param name="actions">The feature-specific Messages actions.</param>
    public void Initialize(IMessagesWindowActions actions)
    {
        this.actions = actions ?? throw new ArgumentNullException(nameof(actions));
    }

    /// <summary>
    /// Subscribes the controller to a Messages view and creates its session exactly once.
    /// </summary>
    /// <param name="view">The Messages view to bind.</param>
    public void BindWindow(MessagesWindowView view)
    {
        if (view == null)
            throw new ArgumentNullException(nameof(view));

        EnsureInitialized();
        if (sessions.ContainsKey(view))
            return;

        UIWindow window = view.GetComponent<UIWindow>();
        if (window == null)
            throw new MissingReferenceException($"{view.name} is missing UIWindow.");

        MessagesWindowSession session = new MessagesWindowSession(window);
        RefreshSession(session);
        sessions.Add(view, session);
        view.ScrollReportText = useOriginalControls;
        view.CloseRequested += HandleCloseRequested;
        view.ContextRequested += HandleContextRequested;
        view.ControlPressed += HandleControlPressed;
        view.Destroyed += HandleViewDestroyed;
        view.DisplayRequested += HandleDisplayRequested;
        view.IndexRequested += HandleIndexRequested;
        view.MessageNextRequested += HandleMessageNextRequested;
        view.MessagePreviousRequested += HandleMessagePreviousRequested;
        view.MessageRemovalRequested += HandleMessageRemovalRequested;
        view.MessageRowActivated += HandleMessageRowActivated;
        view.MessageRowSelected += HandleMessageRowSelected;
        view.MessageSelectAllRequested += HandleMessageSelectAllRequested;
        view.MessageTargetRequested += HandleMessageTargetRequested;
        view.MissionAbortRequested += HandleMissionAbortRequested;
        view.MissionContinueRequested += HandleMissionContinueRequested;
        view.NotificationToggleRequested += HandleNotificationToggleRequested;
        view.TabRequested += HandleTabRequested;
    }

    /// <summary>
    /// Selects a Messages tab and resets panel and selection state for one window session.
    /// </summary>
    /// <param name="view">The Messages view whose session should change.</param>
    /// <param name="tab">The semantic Messages tab.</param>
    public async void OpenTab(MessagesWindowView view, MessagesTab tab)
    {
        await OpenTabAsync(view, tab);
    }

    /// <summary>
    /// Completes pending message gestures before changing the local category.
    /// </summary>
    /// <param name="view">The Messages view whose session should change.</param>
    /// <param name="tab">The semantic Messages tab.</param>
    /// <returns>A task that completes after the category transition.</returns>
    private async Task OpenTabAsync(MessagesWindowView view, MessagesTab tab)
    {
        MessagesWindowSession session = GetSession(view);
        int generation = session.Generation;
        if (session.DetailVisible)
            await messageActions.ConsumeContinuationAsync(session.GetSelectedMessage());
        StopMessageDetailAudio();
        MessagesTab requestedTab = MessagesTabCatalog.Clamp((int)tab);
        if (session.HasPresentedTab && session.ActiveTab != requestedTab)
        {
            if (await messageActions.AcknowledgeAsync(session.Messages))
                markDirty();
        }

        if (!IsCurrentSession(view, session) || generation != session.Generation)
            return;
        session.SelectTab(
            requestedTab,
            GetRows(GetPlayerFaction(), requestedTab),
            preserveSelection: UsesOriginalControls
        );
        session.MarkTabPresented();
    }

    /// <summary>
    /// Toggles the exclusive Messages window on a requested tab.
    /// </summary>
    /// <param name="initialTab">The semantic Messages tab to display.</param>
    public async void Open(MessagesTab initialTab)
    {
        UIWindow window = ToggleWindow(initialTab, out MessagesWindowView view);
        if (window == null)
            return;

        BindWindow(view);
        await OpenTabAsync(view, initialTab);
        markDirty();
    }

    /// <summary>
    /// Opens the Messages window directly on one delivered message detail.
    /// </summary>
    /// <param name="message">The delivered message to display.</param>
    /// <param name="tab">The message category containing the message.</param>
    public async void OpenDetail(Message message, MessagesTab tab)
    {
        if (message == null)
            return;

        UIWindow window = FindWindow();
        MessagesWindowView view;
        if (window != null)
        {
            if (
                !windowManager.CanInteractWithWindow(window)
                || !windowManager.TryGetWindowView(window, out view)
            )
                return;

            await OpenTabAsync(view, tab);
        }
        else
        {
            window = ToggleWindow(tab, out view);
            if (window == null)
                return;

            BindWindow(view);
            await OpenTabAsync(view, tab);
        }

        if (!TryGetSession(view, out MessagesWindowSession session))
            return;

        RefreshSession(session);
        Message currentMessage = GetMessage(session.Messages, message.InstanceID);
        if (currentMessage == null)
            return;

        session.SelectOnly(currentMessage);
        await messageActions.MarkReadAsync(currentMessage);
        if (
            !IsCurrentSession(view, session)
            || session.SelectedMessageId != currentMessage?.InstanceID
        )
            return;
        if (TryOpenCombatReport(session, currentMessage))
            return;

        session.ShowDetail();
        PlayMessageDetailAudio(currentMessage);
        windowManager.Focus(window);
        markDirty();
    }

    /// <summary>
    /// Applies exclusive-window replacement and same-tab toggle policy for Messages.
    /// </summary>
    /// <param name="initialTab">The semantic Messages tab requested by the caller.</param>
    /// <param name="view">Receives a newly created Messages view.</param>
    /// <returns>The created Messages window, or null when the request closed or was blocked.</returns>
    private UIWindow ToggleWindow(MessagesTab initialTab, out MessagesWindowView view)
    {
        MessagesTab requestedTab = MessagesTabCatalog.Clamp((int)initialTab);
        Vector2Int position = getWindowPosition();
        return windowManager.ToggleExclusiveWindow(
            windowLayer.MessagesWindowPrefab,
            windowLayer.GetWindowParent(true),
            "MessagesWindow",
            position.x,
            position.y,
            windowLayer.GetWindowSize(windowLayer.MessagesWindowPrefab),
            false,
            existingView => GetActiveTab(existingView) == requestedTab,
            out view
        );
    }

    /// <summary>
    /// Renders every registered Messages window.
    /// </summary>
    public void RenderWindows()
    {
        foreach (UIWindow window in windowManager.Windows)
        {
            if (windowManager.TryGetWindowView(window, out MessagesWindowView view))
                RenderWindow(view, window);
        }
    }

    /// <summary>
    /// Projects current message state and renders a Messages window.
    /// </summary>
    /// <param name="view">The destination Messages view.</param>
    /// <param name="window">The window shell supplying position and layout state.</param>
    public void RenderWindow(MessagesWindowView view, UIWindow window)
    {
        if (view == null)
            throw new ArgumentNullException(nameof(view));
        if (window == null)
            throw new ArgumentNullException(nameof(window));

        MessagesWindowSession session = GetSession(view);
        UIContext uiContext = GetRequiredUIContext();
        Faction playerFaction = uiContext.Game?.GetPlayerFaction();
        IReadOnlyList<Message> messages = session.Messages;
        Message selectedMessage = session.GetSelectedMessage();
        bool missionContinuationChoiceVisible = CanChooseMissionContinuation(
            uiContext.Game,
            playerFaction?.InstanceID,
            selectedMessage
        );
        view.ApplyLayout(uiContext.GetPlayerFactionTheme()?.StrategyWindows?.Messages?.Layout);
        view.Render(
            MessagesWindowProjector.Project(
                uiContext,
                messages,
                session.ActiveTab,
                session.DetailVisible,
                session.SelectedMessageId,
                session.GetSelectedMessageIDs(),
                IsMessageNotificationEnabled(playerFaction, session.ActiveTab),
                HasNavigationTarget(selectedMessage),
                window.X,
                window.Y,
                missionContinuationChoiceVisible
            )
        );
    }

    /// <summary>
    /// Reconciles every open Messages session with the current player message collections.
    /// </summary>
    public void ReconcileWindows()
    {
        foreach (MessagesWindowSession session in sessions.Values)
            RefreshSession(session);
    }

    /// <summary>
    /// Gets the active tab stored in one controller-owned Messages session.
    /// </summary>
    /// <param name="view">The Messages view whose session should be inspected.</param>
    /// <returns>The active semantic tab, or the aggregate tab when no session exists.</returns>
    internal MessagesTab GetActiveTab(MessagesWindowView view)
    {
        return TryGetSession(view, out MessagesWindowSession session)
            ? session.ActiveTab
            : MessagesTab.All;
    }

    /// <summary>
    /// Gets whether one controller-owned Messages session displays message detail.
    /// </summary>
    /// <param name="view">The Messages view whose session should be inspected.</param>
    /// <returns>True when the detail panel is active.</returns>
    internal bool IsDetailVisible(MessagesWindowView view)
    {
        return TryGetSession(view, out MessagesWindowSession session) && session.DetailVisible;
    }

    /// <summary>
    /// Uses the same Continue or target command as the displayed report.
    /// </summary>
    /// <returns>Whether an active report accepted the key.</returns>
    internal bool TrySubmitActiveWindow()
    {
        if (!TryGetDetailAction(out MessagesWindowView view, out bool continueMission))
            return false;

        if (continueMission)
            HandleMissionContinueRequested(view);
        else
            HandleMessageTargetRequested(view);
        return true;
    }

    /// <summary>
    /// Resolves the current report again on submission, since it can change after key capture.
    /// A pending continuation has priority over the mission's location.
    /// </summary>
    /// <param name="view">The active Messages view.</param>
    /// <param name="continueMission">Whether Enter chooses Continue.</param>
    /// <returns>Whether the report offers a default action.</returns>
    private bool TryGetDetailAction(out MessagesWindowView view, out bool continueMission)
    {
        continueMission = false;
        view = windowManager.ActiveWindow?.Content as MessagesWindowView;
        if (!TryGetSession(view, out MessagesWindowSession session) || !session.DetailVisible)
            return false;

        Message message = session.GetSelectedMessage();
        if (message?.MissionContinuationPending == true)
        {
            GameRoot game = GetRequiredUIContext().Game;
            continueMission = CanChooseMissionContinuation(
                game,
                game?.GetPlayerFaction()?.InstanceID,
                message
            );
        }
        return continueMission || HasNavigationTarget(message);
    }

    /// <summary>
    /// Returns the available audio paths for one message detail.
    /// </summary>
    /// <param name="message">The source message.</param>
    /// <returns>The non-empty audio paths associated with the message.</returns>
    internal static IReadOnlyList<string> GetDetailAudioPaths(Message message)
    {
        if (message == null)
            return Array.Empty<string>();

        List<string> paths = new List<string>();
        AddDetailAudioPath(paths, message.BackgroundAudioPath);
        AddDetailAudioPath(paths, message.OfficerVoicePath);
        return paths;
    }

    /// <summary>
    /// Acknowledges notifications presented by one Messages window before it closes.
    /// </summary>
    /// <param name="window">The Messages window being closed.</param>
    /// <returns>A task that completes after presented notifications are acknowledged.</returns>
    private async Task AcknowledgeWindowAsync(UIWindow window)
    {
        if (window == null)
            return;

        MessagesWindowSession session = sessions.Values.FirstOrDefault(candidate =>
            candidate.Window == window
        );
        if (
            session?.HasPresentedTab == true
            && await messageActions.AcknowledgeAsync(session.Messages)
        )
            markDirty();
    }

    /// <summary>
    /// Plays the detail audio assigned to a message.
    /// </summary>
    /// <param name="message">The message whose detail was presented.</param>
    internal void PlayMessageDetailAudio(Message message)
    {
        StopMessageDetailAudio();
        foreach (string path in GetDetailAudioPaths(message))
        {
            AudioPlaybackHandle playback = playSfxInstance(path);
            if (playback != null)
                detailAudioPlaybacks.Add(playback);
        }
    }

    /// <summary>
    /// Requests navigation to a message target when the message supplies one.
    /// </summary>
    /// <param name="message">The message whose target should open.</param>
    /// <returns>True when navigation was requested and completed.</returns>
    internal bool OpenMessageTarget(Message message)
    {
        if (!HasNavigationTarget(message))
            return false;

        EnsureInitialized();
        return actions.OpenMessageTarget(
            message.NavigationTargetInstanceID,
            message.NavigationSecondaryTargetInstanceID,
            message.EventLocationInstanceID
        );
    }

    /// <summary>
    /// Returns whether a message identifies a strategy navigation destination.
    /// </summary>
    /// <param name="message">The message to inspect.</param>
    /// <returns>True when at least one navigation identifier is present.</returns>
    internal static bool HasNavigationTarget(Message message)
    {
        return message != null
            && (
                !string.IsNullOrEmpty(message.NavigationTargetInstanceID)
                || !string.IsNullOrEmpty(message.NavigationSecondaryTargetInstanceID)
                || !string.IsNullOrEmpty(message.EventLocationInstanceID)
            );
    }

    /// <summary>
    /// Returns whether one report currently owns an abortable continuing mission choice.
    /// </summary>
    /// <param name="game">The active game state.</param>
    /// <param name="playerFactionId">The player faction identifier.</param>
    /// <param name="message">The selected report.</param>
    /// <returns>True when the report's mission remains active and player-controlled.</returns>
    internal static bool CanChooseMissionContinuation(
        GameRoot game,
        string playerFactionId,
        Message message
    )
    {
        if (
            game == null
            || string.IsNullOrEmpty(playerFactionId)
            || message?.MissionContinuationPending != true
            || string.IsNullOrEmpty(message?.MissionInstanceID)
        )
            return false;

        Mission mission = game.GetSceneNodeByInstanceID<Mission>(message.MissionInstanceID);
        return mission != null
            && StrategyContextMenuAvailability.CanAbortMissions(
                new ISceneNode[] { mission },
                playerFactionId
            );
    }

    /// <summary>
    /// Returns messages for a semantic tab without changing their stored ordering.
    /// </summary>
    /// <param name="faction">The faction that owns the messages.</param>
    /// <param name="tab">The semantic Messages tab.</param>
    /// <returns>The messages represented by the requested tab.</returns>
    internal static List<Message> GetRows(Faction faction, MessagesTab tab)
    {
        if (faction == null)
            return new List<Message>();

        if (tab == MessagesTab.All)
        {
            return faction
                .Messages.Where(entry => entry.Key != MessageType.Advice)
                .SelectMany(entry => entry.Value)
                .OrderBy(message => message.CreatedTick)
                .ToList();
        }

        MessageType? type = MessagesTabCatalog.GetMessageType(tab);
        if (!type.HasValue || !faction.Messages.TryGetValue(type.Value, out List<Message> messages))
            return new List<Message>();

        return messages;
    }

    /// <summary>
    /// Returns whether notifications are enabled for a semantic Messages tab.
    /// </summary>
    /// <param name="faction">The faction that owns the notification settings.</param>
    /// <param name="tab">The semantic Messages tab.</param>
    /// <returns>True when the tab is configured to notify.</returns>
    internal static bool IsMessageNotificationEnabled(Faction faction, MessagesTab tab)
    {
        if (faction == null)
            return false;

        MessageType? messageType = MessagesTabCatalog.GetMessageType(tab);
        return messageType.HasValue
            ? faction.IsAdvisorMessageNotificationEnabled(messageType.Value)
            : faction.AdvisorMessageNotificationsEnabled;
    }

    /// <summary>
    /// Appends a non-empty audio path.
    /// </summary>
    /// <param name="paths">The ordered audio path collection.</param>
    /// <param name="path">The candidate path.</param>
    private static void AddDetailAudioPath(List<string> paths, string path)
    {
        if (!string.IsNullOrEmpty(path))
            paths.Add(path);
    }

    /// <summary>
    /// Returns a message by stable identifier when present.
    /// </summary>
    /// <param name="messages">The active tab's messages.</param>
    /// <param name="messageId">The source message identifier.</param>
    /// <returns>The matching message, or null when the identifier is unavailable.</returns>
    private static Message GetMessage(IReadOnlyList<Message> messages, string messageId)
    {
        return messages == null || string.IsNullOrEmpty(messageId)
            ? null
            : messages.FirstOrDefault(message => message?.InstanceID == messageId);
    }

    /// <summary>
    /// Focuses and closes the window associated with a view request.
    /// </summary>
    /// <param name="view">The requesting Messages view.</param>
    private async void HandleCloseRequested(MessagesWindowView view)
    {
        FocusWindow(view);
        if (TryGetSession(view, out MessagesWindowSession session))
        {
            int generation = session.Generation;
            if (session.DetailVisible)
                await messageActions.ConsumeContinuationAsync(session.GetSelectedMessage());
            StopMessageDetailAudio();
            await AcknowledgeWindowAsync(session.Window);
            if (IsCurrentSession(view, session) && generation == session.Generation)
                closeWindow(session.Window);
        }
    }

    /// <summary>
    /// Routes a row context-menu gesture to the strategy input owner.
    /// </summary>
    /// <param name="view">The requesting Messages view.</param>
    /// <param name="eventData">The pointer event that requested the context menu.</param>
    private void HandleContextRequested(MessagesWindowView view, PointerEventData eventData)
    {
        if (TryGetSession(view, out MessagesWindowSession session))
            session.Window.RequestContext(eventData);
    }

    /// <summary>
    /// Plays the shared command-control sound.
    /// </summary>
    private void HandleControlPressed()
    {
        playSfx(StrategyUISoundPaths.ControlPress);
    }

    /// <summary>
    /// Opens the selected message in the detail panel and plays its assigned audio.
    /// </summary>
    /// <param name="view">The requesting Messages view.</param>
    private async void HandleDisplayRequested(MessagesWindowView view)
    {
        if (!TryGetSession(view, out MessagesWindowSession session))
            return;

        FocusWindow(view);
        IReadOnlyList<Message> messages = session.Messages;
        if (messages.Count == 0)
            return;

        if (session.GetSelectedMessage() == null)
            session.SelectOnly(messages[messages.Count - 1]);

        Message message = session.GetSelectedMessage();
        await messageActions.MarkReadAsync(message);
        if (!IsCurrentSession(view, session) || session.SelectedMessageId != message?.InstanceID)
            return;
        if (TryOpenCombatReport(session, message))
            return;

        session.ShowDetail();
        PlayMessageDetailAudio(message);
        RequestRender();
    }

    /// <summary>
    /// Returns the requesting session to the message index.
    /// </summary>
    /// <param name="view">The requesting Messages view.</param>
    internal async void HandleIndexRequested(MessagesWindowView view)
    {
        if (!TryGetSession(view, out MessagesWindowSession session) || !session.DetailVisible)
            return;

        FocusWindow(view);
        int generation = session.Generation;
        await messageActions.ConsumeContinuationAsync(session.GetSelectedMessage());
        if (!IsCurrentSession(view, session) || generation != session.Generation)
            return;
        StopMessageDetailAudio();
        session.HideDetail();
        RequestRender();
    }

    /// <summary>
    /// Moves selection toward newer source indexes.
    /// </summary>
    /// <param name="view">The requesting Messages view.</param>
    private void HandleMessageNextRequested(MessagesWindowView view)
    {
        MoveSelection(view, 1);
    }

    /// <summary>
    /// Moves selection toward older source indexes.
    /// </summary>
    /// <param name="view">The requesting Messages view.</param>
    private void HandleMessagePreviousRequested(MessagesWindowView view)
    {
        MoveSelection(view, -1);
    }

    /// <summary>
    /// Removes selected messages and resets incompatible session state after success.
    /// </summary>
    /// <param name="view">The requesting Messages view.</param>
    private async void HandleMessageRemovalRequested(MessagesWindowView view)
    {
        if (!TryGetSession(view, out MessagesWindowSession session))
            return;

        FocusWindow(view);
        int generation = session.Generation;
        string selected = session.SelectedMessageId;
        if (!await messageActions.RemoveAsync(session.GetSelectedMessageIDs()))
            return;
        if (!IsCurrentSession(view, session))
            return;
        if (generation != session.Generation || selected != session.SelectedMessageId)
        {
            // Another tab or report took focus while the removal was pending.
            RefreshSession(session);
            RequestRender();
            return;
        }

        StopMessageDetailAudio();
        session.SelectAdjacentMessage(preferOlder: UsesOriginalControls);
        if (!UsesOriginalControls || session.SelectedMessageId == null)
            session.HideDetail();
        RefreshSession(session);
        await PresentSelectionAsync(view, session, moved: true);
    }

    /// <summary>
    /// Selects and opens an activated row in the detail panel.
    /// </summary>
    /// <param name="view">The requesting Messages view.</param>
    /// <param name="messageId">The activated source message identifier.</param>
    private async void HandleMessageRowActivated(MessagesWindowView view, string messageId)
    {
        if (!TryGetSession(view, out MessagesWindowSession session))
            return;

        FocusWindow(view);
        Message message = GetMessage(session.Messages, messageId);
        if (message == null)
            return;

        session.SelectOnly(message);
        await messageActions.MarkReadAsync(message);
        if (!IsCurrentSession(view, session) || session.SelectedMessageId != message?.InstanceID)
            return;
        if (TryOpenCombatReport(session, message))
            return;

        session.ShowDetail();
        PlayMessageDetailAudio(message);
        RequestRender();
    }

    /// <summary>
    /// Selects a row and records its read state.
    /// </summary>
    /// <param name="view">The requesting Messages view.</param>
    /// <param name="messageId">The selected source message identifier.</param>
    private async void HandleMessageRowSelected(MessagesWindowView view, string messageId)
    {
        if (!TryGetSession(view, out MessagesWindowSession session))
            return;

        FocusWindow(view);
        Message message = GetMessage(session.Messages, messageId);
        if (message == null)
            return;

        session.Select(message, getSelectionModifiers());
        // In the original list, selection only changes the available actions.
        // Opening the report or visiting its subject marks it read.
        if (!UsesOriginalControls)
            await messageActions.MarkReadAsync(message);
        RequestRender();
    }

    /// <summary>
    /// Replaces the Messages window with the full saved combat outcome when one is available.
    /// </summary>
    /// <param name="session">The requesting Messages session.</param>
    /// <param name="message">The message being displayed.</param>
    /// <returns>True when a combat report was opened.</returns>
    private bool TryOpenCombatReport(MessagesWindowSession session, Message message)
    {
        if (message is not CombatReport report)
            return false;

        StopMessageDetailAudio();
        closeWindow(session.Window);
        actions.OpenCombatReport(report, session.ActiveTab);
        markDirty();
        return true;
    }

    /// <summary>
    /// Selects every message in the requesting session's active tab.
    /// </summary>
    /// <param name="view">The requesting Messages view.</param>
    private void HandleMessageSelectAllRequested(MessagesWindowView view)
    {
        if (!TryGetSession(view, out MessagesWindowSession session))
            return;

        if (session.DetailVisible)
            return;
        FocusWindow(view);
        session.SelectAll();
        RequestRender();
    }

    /// <summary>
    /// Opens the strategy destination associated with the selected message.
    /// </summary>
    /// <param name="view">The requesting Messages view.</param>
    private async void HandleMessageTargetRequested(MessagesWindowView view)
    {
        if (!TryGetSession(view, out MessagesWindowSession session))
            return;

        Message message = session.GetSelectedMessage();
        if (!HasNavigationTarget(message))
            return;

        FocusWindow(view);
        if (OpenMessageTarget(message) && UsesOriginalControls && !session.DetailVisible)
            await messageActions.MarkReadAsync(message);
    }

    /// <summary>
    /// Keeps the report's mission active and returns to the message index.
    /// </summary>
    /// <param name="view">The requesting Messages view.</param>
    private async void HandleMissionContinueRequested(MessagesWindowView view)
    {
        if (!TryGetSession(view, out MessagesWindowSession session))
            return;

        FocusWindow(view);
        await CompleteMissionContinuationChoiceAsync(session, session.GetSelectedMessage());
        RequestRender();
    }

    /// <summary>
    /// Aborts the report's continuing mission and returns to the message index.
    /// </summary>
    /// <param name="view">The requesting Messages view.</param>
    private async void HandleMissionAbortRequested(MessagesWindowView view)
    {
        if (!TryGetSession(view, out MessagesWindowSession session))
            return;

        FocusWindow(view);
        Message message = session.GetSelectedMessage();
        string missionInstanceId = message?.MissionInstanceID;
        if (string.IsNullOrEmpty(missionInstanceId) || !pendingMissionAborts.Add(missionInstanceId))
            return;

        bool accepted;
        try
        {
            accepted = await actions.TryAbortMissionAsync(missionInstanceId);
        }
        catch (Exception exception)
        {
            GameLogger.LogException(exception);
            accepted = false;
        }
        finally
        {
            pendingMissionAborts.Remove(missionInstanceId);
        }

        if (
            accepted
            && view != null
            && TryGetSession(view, out MessagesWindowSession current)
            && ReferenceEquals(current, session)
            && current.DetailVisible
            && current.SelectedMessageId == message?.InstanceID
        )
        {
            await CompleteMissionContinuationChoiceAsync(current, current.GetSelectedMessage());
            RequestRender();
        }
    }

    /// <summary>
    /// Consumes a mission continuation choice and restores the message index.
    /// </summary>
    /// <param name="session">The Messages session displaying the report.</param>
    /// <param name="message">The report whose continuation choice was resolved.</param>
    /// <returns>A task that completes after the choice is reflected in the window.</returns>
    private async Task CompleteMissionContinuationChoiceAsync(
        MessagesWindowSession session,
        Message message
    )
    {
        if (
            !await messageActions.ConsumeContinuationAsync(message)
            || session.Window == null
            || session.SelectedMessageId != message?.InstanceID
        )
            return;
        StopMessageDetailAudio();
        session.HideDetail();
    }

    /// <summary>
    /// Toggles notification policy for the active Messages tab.
    /// </summary>
    /// <param name="view">The requesting Messages view.</param>
    private async void HandleNotificationToggleRequested(MessagesWindowView view)
    {
        if (!TryGetSession(view, out MessagesWindowSession session))
            return;

        FocusWindow(view);
        await messageActions.ToggleNotificationAsync(session.ActiveTab);
        RequestRender();
    }

    /// <summary>
    /// Changes categories through the same acknowledgment path as a click.
    /// </summary>
    /// <param name="view">The active report window.</param>
    /// <param name="forward">Whether to go to the next category.</param>
    internal void ChangeTab(MessagesWindowView view, bool forward)
    {
        if (!TryGetSession(view, out MessagesWindowSession session) || session.DetailVisible)
            return;

        int index = UIWindowManager.GetAdjacentTabIndex(
            (int)session.ActiveTab,
            MessagesTabCatalog.Count,
            forward
        );
        MessagesTab tab = MessagesTabCatalog.GetAt(index);
        if (tab != session.ActiveTab)
            HandleTabRequested(view, tab);
    }

    /// <summary>
    /// Applies an authored tab gesture to the requesting session.
    /// </summary>
    /// <param name="view">The requesting Messages view.</param>
    /// <param name="tab">The requested semantic Messages tab.</param>
    private async void HandleTabRequested(MessagesWindowView view, MessagesTab tab)
    {
        if (!TryGetSession(view, out _))
            return;

        FocusWindow(view);
        await OpenTabAsync(view, tab);
        RequestRender();
    }

    /// <summary>
    /// Unsubscribes a destroyed Messages view and releases its controller-owned session.
    /// </summary>
    /// <param name="view">The destroyed Messages view.</param>
    private async void HandleViewDestroyed(MessagesWindowView view)
    {
        if (
            ReferenceEquals(view, null)
            || !sessions.TryGetValue(view, out MessagesWindowSession session)
        )
            return;

        sessions.Remove(view);

        StopMessageDetailAudio();
        Message continuation = session.DetailVisible ? session.GetSelectedMessage() : null;
        view.ScrollReportText = null;
        view.CloseRequested -= HandleCloseRequested;
        view.ContextRequested -= HandleContextRequested;
        view.ControlPressed -= HandleControlPressed;
        view.Destroyed -= HandleViewDestroyed;
        view.DisplayRequested -= HandleDisplayRequested;
        view.IndexRequested -= HandleIndexRequested;
        view.MessageNextRequested -= HandleMessageNextRequested;
        view.MessagePreviousRequested -= HandleMessagePreviousRequested;
        view.MessageRemovalRequested -= HandleMessageRemovalRequested;
        view.MessageRowActivated -= HandleMessageRowActivated;
        view.MessageRowSelected -= HandleMessageRowSelected;
        view.MessageSelectAllRequested -= HandleMessageSelectAllRequested;
        view.MessageTargetRequested -= HandleMessageTargetRequested;
        view.MissionAbortRequested -= HandleMissionAbortRequested;
        view.MissionContinueRequested -= HandleMissionContinueRequested;
        view.NotificationToggleRequested -= HandleNotificationToggleRequested;
        view.TabRequested -= HandleTabRequested;
        if (continuation != null && await messageActions.ConsumeContinuationAsync(continuation))
            markDirty();
    }

    /// <summary>
    /// Acknowledges notifications after a Messages window leaves the window registry.
    /// </summary>
    /// <param name="window">The window that closed.</param>
    private async void HandleWindowClosed(UIWindow window)
    {
        MessagesWindowSession session = sessions.Values.FirstOrDefault(candidate =>
            candidate.Window == window
        );
        if (
            session?.DetailVisible == true
            && await messageActions.ConsumeContinuationAsync(session.GetSelectedMessage())
        )
            markDirty();
        await AcknowledgeWindowAsync(window);
    }

    /// <summary>
    /// Moves one session's primary selection and applies detail read and audio transitions.
    /// </summary>
    /// <param name="view">The requesting Messages view.</param>
    /// <param name="direction">The signed source-index offset.</param>
    private async void MoveSelection(MessagesWindowView view, int direction)
    {
        if (!TryGetSession(view, out MessagesWindowSession session))
            return;

        FocusWindow(view);
        Message previousMessage = session.GetSelectedMessage();
        bool moved = session.MoveSelection(direction);
        if (moved && session.DetailVisible)
            await messageActions.ConsumeContinuationAsync(previousMessage);
        await PresentSelectionAsync(view, session, moved);
    }

    /// <summary>
    /// Applies the read, report and audio behavior shared by navigation and removal.
    /// </summary>
    /// <param name="view">The requesting window.</param>
    /// <param name="session">The window's current selection.</param>
    /// <param name="moved">Whether a different detail needs to be presented.</param>
    /// <returns>A task that completes after the active report is updated.</returns>
    private async Task PresentSelectionAsync(
        MessagesWindowView view,
        MessagesWindowSession session,
        bool moved
    )
    {
        Message message = session.GetSelectedMessage();
        if (session.DetailVisible || !UsesOriginalControls)
            await messageActions.MarkReadAsync(message);
        if (!IsCurrentSession(view, session) || session.SelectedMessageId != message?.InstanceID)
            return;
        if (session.DetailVisible && moved)
        {
            if (TryOpenCombatReport(session, message))
                return;
            PlayMessageDetailAudio(message);
        }
        RequestRender();
    }

    /// <summary>
    /// Stops every sound owned by the currently displayed message detail.
    /// </summary>
    private void StopMessageDetailAudio()
    {
        foreach (AudioPlaybackHandle playback in detailAudioPlaybacks)
            playback.Stop();

        detailAudioPlaybacks.Clear();
    }

    /// <summary>
    /// Checks that an asynchronous completion still belongs to a live registered window.
    /// </summary>
    /// <param name="view">The requesting view.</param>
    /// <param name="session">The session captured before submission.</param>
    /// <returns>True when the same view and session remain registered.</returns>
    private bool IsCurrentSession(MessagesWindowView view, MessagesWindowSession session)
    {
        return view != null
            && TryGetSession(view, out MessagesWindowSession current)
            && ReferenceEquals(current, session);
    }

    /// <summary>
    /// Gives one Messages window focus through its lifecycle owner.
    /// </summary>
    /// <param name="view">The Messages view whose window should receive focus.</param>
    private void FocusWindow(MessagesWindowView view)
    {
        if (TryGetSession(view, out MessagesWindowSession session))
            session.Window.RequestFocus();
    }

    /// <summary>
    /// Requests a new strategy render after controller-owned state changes.
    /// </summary>
    private void RequestRender()
    {
        markDirty();
    }

    /// <summary>
    /// Returns the current Messages presentation context.
    /// </summary>
    /// <returns>The current theme and texture context.</returns>
    private UIContext GetRequiredUIContext()
    {
        return getUIContext()
            ?? throw new InvalidOperationException(
                "MessagesWindowController requires an active UIContext before rendering."
            );
    }

    /// <summary>
    /// Gets the active player faction from the current game context.
    /// </summary>
    /// <returns>The active player faction, or null when no game is available.</returns>
    private Faction GetPlayerFaction()
    {
        return GetRequiredUIContext().Game?.GetPlayerFaction();
    }

    /// <summary>
    /// Refreshes one session's ordered messages and reconciles its identity-backed selection.
    /// </summary>
    /// <param name="session">The Messages session to refresh.</param>
    private void RefreshSession(MessagesWindowSession session)
    {
        if (session == null)
            throw new ArgumentNullException(nameof(session));

        session.Reconcile(GetRows(GetPlayerFaction(), session.ActiveTab));
    }

    /// <summary>
    /// Returns the controller-owned session for an initialized Messages view.
    /// </summary>
    /// <param name="view">The initialized Messages view.</param>
    /// <returns>The session owned by the view.</returns>
    private MessagesWindowSession GetSession(MessagesWindowView view)
    {
        if (view == null)
            throw new ArgumentNullException(nameof(view));
        if (sessions.TryGetValue(view, out MessagesWindowSession session))
            return session;

        throw new InvalidOperationException($"{view.name} has not been initialized.");
    }

    /// <summary>
    /// Gets the controller-owned session for one Messages view.
    /// </summary>
    /// <param name="view">The Messages view whose session should be resolved.</param>
    /// <param name="session">The resolved session.</param>
    /// <returns>True when a session exists.</returns>
    private bool TryGetSession(MessagesWindowView view, out MessagesWindowSession session)
    {
        if (view == null)
        {
            session = null;
            return false;
        }

        return sessions.TryGetValue(view, out session);
    }

    /// <summary>
    /// Finds the registered Messages window.
    /// </summary>
    /// <returns>The registered window, or null when Messages is closed.</returns>
    private UIWindow FindWindow()
    {
        foreach (UIWindow window in windowManager.Windows)
        {
            if (windowManager.TryGetWindowView(window, out MessagesWindowView _))
                return window;
        }

        return null;
    }

    /// <summary>
    /// Verifies that window actions were connected before use.
    /// </summary>
    private void EnsureInitialized()
    {
        if (actions == null)
            throw new InvalidOperationException(
                "MessagesWindowController.Initialize must be called first."
            );
    }
}
