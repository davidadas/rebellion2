using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game.Factions;
using Rebellion.Game.Messages;
using Rebellion.Game.PlayerRequests;
using Rebellion.Game.Results;
using Rebellion.Game.UIState;
using Rebellion.Game.Units;
using Rebellion.PlayerRequests;
using Rebellion.Util.Logging;
using UnityEngine;

/// <summary>
/// Owns advisor notification scheduling, presentation projection, audio, and input routing.
/// </summary>
public sealed class StrategyAdvisorController : IContextMenuReceiver
{
    private readonly Func<Faction> getPlayerFaction;
    private readonly IPlayerRequestDispatcher playerRequests;
    private readonly Func<string, float> getAudioDuration;
    private readonly Func<string, Texture2D> getTexture;
    private readonly Action<string> playSfx;
    private readonly Func<string, AudioPlaybackHandle> playSfxInstance;
    private readonly Func<int, int> selectRandomIndex;
    private readonly List<AudioPlaybackHandle> activeAudioPlaybacks =
        new List<AudioPlaybackHandle>();
    private readonly Queue<PendingAdvisorNotification> pendingNotifications =
        new Queue<PendingAdvisorNotification>();
    private readonly Dictionary<
        AdvisorNotificationType,
        PendingAdvisorNotification
    > pendingTimedNotifications =
        new Dictionary<AdvisorNotificationType, PendingAdvisorNotification>();
    private readonly HashSet<AdvisorNotificationType> queuedNotificationTypes =
        new HashSet<AdvisorNotificationType>();

    private Func<PlayerUIState> getNotificationState;
    private Func<int> getCurrentTick;
    private PlayerUIState timingUIState;
    private AdvisorNotificationTiming notificationTiming;
    private bool timedRestorationRequired = true;
    private IStrategyHudActions actions;
    private StrategyAdvisorTheme theme;
    private StrategyAdvisorView view;
    private bool cancellingPlayback;
    private bool notificationPlaybackSubmitted;
    private Action playbackCompleted;
    private Action playbackStarted;

    /// <summary>
    /// Creates an advisor controller with faction, texture, and audio dependencies.
    /// </summary>
    /// <param name="getPlayerFaction">Resolves the current player faction.</param>
    /// <param name="getTexture">Resolves a texture from a configured resource path.</param>
    /// <param name="playSfx">Plays a strategy sound-effect path.</param>
    /// <param name="playerRequests">Completes advisor requests through the session action boundary.</param>
    /// <param name="selectRandomIndex">Selects a zero-based index below the supplied count.</param>
    /// <param name="playSfxInstance">Plays an independently stoppable advisor response.</param>
    /// <param name="getAudioDuration">Gets the duration of a loaded advisor response.</param>
    public StrategyAdvisorController(
        Func<Faction> getPlayerFaction,
        Func<string, Texture2D> getTexture,
        Action<string> playSfx,
        IPlayerRequestDispatcher playerRequests,
        Func<int, int> selectRandomIndex = null,
        Func<string, AudioPlaybackHandle> playSfxInstance = null,
        Func<string, float> getAudioDuration = null
    )
    {
        this.getPlayerFaction =
            getPlayerFaction ?? throw new ArgumentNullException(nameof(getPlayerFaction));
        this.getTexture = getTexture ?? throw new ArgumentNullException(nameof(getTexture));
        this.playSfx = playSfx ?? throw new ArgumentNullException(nameof(playSfx));
        this.playerRequests =
            playerRequests ?? throw new ArgumentNullException(nameof(playerRequests));
        this.playSfxInstance = playSfxInstance;
        this.getAudioDuration = getAudioDuration ?? (_ => 0f);
        this.selectRandomIndex = selectRandomIndex ?? (count => UnityEngine.Random.Range(0, count));
    }

    /// <summary>
    /// Connects advisor commands to strategy-screen actions.
    /// </summary>
    /// <param name="actions">The strategy-screen action boundary.</param>
    public void Initialize(IStrategyHudActions actions)
    {
        this.actions = actions ?? throw new ArgumentNullException(nameof(actions));
    }

    /// <summary>
    /// Binds timed notifications to the current local player's saved state and simulation counter.
    /// </summary>
    /// <param name="getPlayerUIState">Returns the local player's interface state for the active game.</param>
    /// <param name="getSimulationTick">Returns the active game's current simulation counter.</param>
    public void BindNotificationContext(
        Func<PlayerUIState> getPlayerUIState,
        Func<int> getSimulationTick
    )
    {
        getNotificationState =
            getPlayerUIState ?? throw new ArgumentNullException(nameof(getPlayerUIState));
        getCurrentTick =
            getSimulationTick ?? throw new ArgumentNullException(nameof(getSimulationTick));
        timingUIState = null;
        notificationTiming = null;
        timedRestorationRequired = true;
    }

    /// <summary>
    /// Subscribes the controller to one authored advisor view exactly once.
    /// </summary>
    /// <param name="nextView">The authored advisor view.</param>
    public void BindView(StrategyAdvisorView nextView)
    {
        if (nextView == null)
            throw new ArgumentNullException(nameof(nextView));

        EnsureInitialized();
        if (view == nextView)
            return;

        ReleaseView();
        view = nextView;
        view.Destroyed += HandleViewDestroyed;
        view.DroidClicked += HandleDroidClicked;
        view.DroidContextRequested += HandleDroidContextRequested;
        view.PlaybackStarted += HandlePlaybackStarted;
        view.PlaybackCompleted += HandlePlaybackCompleted;
        view.ProtocolContextRequested += HandleProtocolContextRequested;
        view.Render(CreateViewData(theme));
    }

    /// <summary>
    /// Releases the controller from the supplied view when it is currently bound.
    /// </summary>
    /// <param name="boundView">The advisor view expected to be bound.</param>
    public void UnbindView(StrategyAdvisorView boundView)
    {
        if (!ReferenceEquals(view, boundView))
            return;

        ReleaseView();
    }

    /// <summary>
    /// Applies a changed advisor theme or refreshes asynchronously loaded idle frames.
    /// </summary>
    /// <param name="nextTheme">The active faction advisor theme.</param>
    public void Render(StrategyAdvisorTheme nextTheme)
    {
        if (ReferenceEquals(theme, nextTheme))
        {
            if (theme != null)
            {
                if (
                    !string.IsNullOrWhiteSpace(theme.ProtocolModelPath)
                    && !string.IsNullOrWhiteSpace(theme.DroidModelPath)
                )
                    return;

                StrategyAdvisorViewData data = CreateViewData(theme);
                GetRequiredView()
                    .RefreshIdleFrames(data.ProtocolIdleTexture, data.DroidIdleTexture);
            }

            return;
        }

        ClearNotificationState();
        theme = nextTheme;
        GetRequiredView().Render(CreateViewData(theme));
    }

    /// <summary>
    /// Begins construction targeting from the protocol advisor's authored position.
    /// </summary>
    /// <param name="manufacturingType">The requested manufacturing category.</param>
    public void BeginConstruction(ManufacturingType manufacturingType)
    {
        EnsureInitialized();
        if (getPlayerFaction() == null)
            return;

        RectInt? protocolBounds = ToRect(theme?.ProtocolSourceLayout);
        int sourceX = protocolBounds?.x + protocolBounds?.width / 2 ?? 0;
        int sourceY = protocolBounds?.y + protocolBounds?.height / 2 ?? 0;
        actions.BeginAdvisorConstruction(manufacturingType, sourceX, sourceY);
    }

    /// <summary>
    /// Queues a pending notification derived from a delivered message.
    /// </summary>
    /// <param name="delivery">The delivered message and transient presentation request.</param>
    /// <param name="notificationEnabled">Whether its message category permits notification.</param>
    public void Notify(MessageDeliveredResult delivery, bool notificationEnabled)
    {
        if (delivery?.Message == null || theme == null || !notificationEnabled)
            return;

        StrategyAdvisorNotificationTheme notification = ResolveNotification(delivery);
        if (notification == null)
            return;

        RefreshNotificationContext();
        RestoreTimedNotifications();
        AdvisorNotificationType notificationType = GetCoalescedNotificationType(delivery);
        if (notification.MaxPendingTicks.HasValue)
        {
            AdvisorNotificationTiming timing = GetRequiredNotificationTiming();
            timing.RecordArrival(notificationType, notification.MaxPendingTicks.Value);
            if (!pendingTimedNotifications.ContainsKey(notificationType))
            {
                PendingAdvisorNotification timed = new PendingAdvisorNotification(
                    notificationType,
                    notification
                );
                pendingTimedNotifications.Add(notificationType, timed);
                pendingNotifications.Enqueue(timed);
            }
            return;
        }
        if (
            notificationType != AdvisorNotificationType.None
            && queuedNotificationTypes.Contains(notificationType)
        )
            return;

        if (notificationType != AdvisorNotificationType.None)
            queuedNotificationTypes.Add(notificationType);

        pendingNotifications.Enqueue(
            new PendingAdvisorNotification(notificationType, notification)
        );
    }

    /// <summary>
    /// Resolves notification.
    /// </summary>
    /// <param name="delivery">The delivery.</param>
    /// <returns>The resolved notification.</returns>
    private StrategyAdvisorNotificationTheme ResolveNotification(MessageDeliveredResult delivery)
    {
        AdvisorNotification authored = delivery.AdvisorNotification;
        StrategyAdvisorNotificationTheme preset = null;
        if (authored?.Preset.HasValue != false)
        {
            preset = theme.GetNotification(
                delivery.NotificationType,
                delivery.AdvisorSubjectTypeID,
                delivery.AdvisorSubjectNotification
            );
        }
        if (authored?.HasOverrides != true)
            return preset;

        return new StrategyAdvisorNotificationTheme
        {
            MaxPendingTicks = preset?.MaxPendingTicks,
            RepeatCooldownTicks = preset?.RepeatCooldownTicks,
            Droid = MergeAnimation(preset?.Droid, authored.Droid),
            Protocol = MergeAnimation(preset?.Protocol, authored.Protocol),
        };
    }

    /// <summary>
    /// Gets the general notification type that remains unique while its presentation is scheduled.
    /// </summary>
    /// <param name="delivery">The delivered message and presentation request.</param>
    /// <returns>The coalesced type, or <see cref="AdvisorNotificationType.None"/>.</returns>
    private static AdvisorNotificationType GetCoalescedNotificationType(
        MessageDeliveredResult delivery
    ) =>
        delivery.AdvisorSubjectNotification == AdvisorSubjectNotification.None
            ? delivery.NotificationType
            : AdvisorNotificationType.None;

    /// <summary>
    /// Merges authored advisor animation settings over a preset.
    /// </summary>
    /// <param name="preset">The preset.</param>
    /// <param name="authored">The authored.</param>
    /// <returns>The merged advisor animation theme.</returns>
    private static StrategyAdvisorAnimationTheme MergeAnimation(
        StrategyAdvisorAnimationTheme preset,
        AdvisorAnimation authored
    )
    {
        if (authored == null)
            return preset;

        return new StrategyAdvisorAnimationTheme
        {
            Animation = authored.Animation ?? preset?.Animation,
            AnimationPath = authored.AnimationPath ?? preset?.AnimationPath,
            FrameCount = authored.FrameCount ?? preset?.FrameCount ?? 0,
            Audio = authored.Audio ?? preset?.Audio,
            AudioPath = authored.AudioPath ?? preset?.AudioPath,
            DelayBeforeSeconds = authored.DelayBeforeSeconds ?? preset?.DelayBeforeSeconds ?? 0f,
            RequiresAnnouncementsEnabled =
                authored.RequiresAnnouncementsEnabled
                ?? preset?.RequiresAnnouncementsEnabled
                ?? false,
        };
    }

    /// <summary>
    /// Consumes the next pending notification in delivery order.
    /// </summary>
    /// <param name="announcementsEnabled">Whether gated protocol announcements may play.</param>
    public void ProcessPending(bool announcementsEnabled)
    {
        RefreshNotificationContext();
        RestoreTimedNotifications();
        notificationTiming?.SampleClock(getCurrentTick());
        if (theme == null || notificationPlaybackSubmitted)
            return;

        while (pendingNotifications.Count > 0)
        {
            PendingAdvisorNotification pending = pendingNotifications.Peek();
            if (pending.Timed && !pending.Dispatched)
            {
                pendingTimedNotifications.Remove(pending.Type);
                pending.Dispatched = true;
                if (
                    !GetRequiredNotificationTiming()
                        .TryConsume(pending.Type, pending.Theme.RepeatCooldownTicks)
                )
                {
                    pendingNotifications.Dequeue();
                    continue;
                }
                pending.DispatchAnnouncementsEnabled = announcementsEnabled;
            }
            if (
                !TryCreatePlaybackBatch(
                    pending.Theme,
                    pending.Timed ? pending.DispatchAnnouncementsEnabled : announcementsEnabled,
                    out IReadOnlyList<StrategyAdvisorAnimationViewData> playbackBatch
                )
            )
                return;
            if (playbackBatch.Count == 0)
            {
                CompletePendingNotification();
                return;
            }
            notificationPlaybackSubmitted = true;
            GetRequiredView().EnqueuePlaybacks(playbackBatch);
            return;
        }
    }

    /// <summary>
    /// Immediately plays the authored response for an order rejected during transit.
    /// </summary>
    public void PlayInTransitOrderRejected()
    {
        PlayResponse(theme?.InTransitOrderRejected);
    }

    /// <summary>
    /// Immediately plays the authored response for an invalid order.
    /// </summary>
    public void PlayInvalidOrderRejected()
    {
        PlayResponse(theme?.InvalidOrderRejected);
    }

    /// <summary>
    /// Immediately plays the authored response for an order targeting a unit under construction.
    /// </summary>
    public void PlayUnitUnderConstructionOrderRejected()
    {
        PlayResponse(theme?.UnitUnderConstructionOrderRejected);
    }

    /// <summary>
    /// Resolves and immediately plays one authored advisor response.
    /// </summary>
    /// <param name="animationTheme">The response animation and audio.</param>
    private void PlayResponse(StrategyAdvisorAnimationTheme animationTheme)
    {
        List<StrategyAdvisorAnimationViewData> playbacks =
            new List<StrategyAdvisorAnimationViewData>();
        string audio = animationTheme?.Audio;
        if (animationTheme?.AudioOptions?.Count > 0)
            audio = animationTheme.AudioOptions[
                selectRandomIndex(animationTheme.AudioOptions.Count)
            ];

        if (!TryAddPlayback(playbacks, animationTheme, false, audio))
            return;

        StrategyAdvisorAnimationViewData playback = playbacks.FirstOrDefault();
        if (playback != null)
            ReplaceAnimation(playback, null, null);
    }

    /// <summary>
    /// Cancels current protocol-advisor playback and replaces it with one resolved animation.
    /// </summary>
    /// <param name="animation">The resolved animation presentation.</param>
    /// <param name="started">Invoked when playback starts after its configured delay.</param>
    /// <param name="completed">Invoked after playback completes.</param>
    public void ReplaceAnimation(
        StrategyAdvisorAnimationViewData animation,
        Action started,
        Action completed
    )
    {
        StrategyAdvisorView targetView = GetRequiredView();
        playbackStarted = null;
        playbackCompleted = null;
        StopActiveAudioPlaybacks();
        CancelViewPlayback(targetView, preservePause: animation?.FrameCount > 0);

        if (animation == null || animation.FrameCount == 0)
        {
            completed?.Invoke();
            return;
        }

        playbackStarted = started;
        playbackCompleted = completed;
        targetView.EnqueuePlaybacks(new[] { animation });
    }

    /// <summary>
    /// Cancels the active advisor animation without invoking its completion callback.
    /// </summary>
    public void CancelAnimation()
    {
        playbackStarted = null;
        playbackCompleted = null;
        StopActiveAudioPlaybacks();
        CancelViewPlayback(GetRequiredView());
    }

    /// <summary>
    /// Pauses the active advisor animation without discarding its position.
    /// </summary>
    public void PauseAnimation()
    {
        GetRequiredView().PausePlayback();
    }

    /// <summary>
    /// Resumes the active advisor animation from its paused position.
    /// </summary>
    public void ResumeAnimation()
    {
        GetRequiredView().ResumePlayback();
    }

    /// <summary>
    /// Invokes and clears the callback associated with completed generic playback.
    /// </summary>
    private void HandlePlaybackCompleted()
    {
        if (notificationPlaybackSubmitted)
        {
            notificationPlaybackSubmitted = false;
            if (!cancellingPlayback && pendingNotifications.Count > 0)
                CompletePendingNotification();
        }

        playbackStarted = null;
        Action completed = playbackCompleted;
        playbackCompleted = null;
        completed?.Invoke();
    }

    /// <summary>
    /// Releases the notification at the head of the controller-owned delivery queue.
    /// </summary>
    private void CompletePendingNotification()
    {
        PendingAdvisorNotification completed = pendingNotifications.Dequeue();
        if (!completed.Timed && completed.Type != AdvisorNotificationType.None)
            queuedNotificationTypes.Remove(completed.Type);
    }

    /// <summary>
    /// Cancels view playback while retaining an interrupted advisor notification for replay.
    /// </summary>
    /// <param name="targetView">The bound advisor view.</param>
    /// <param name="preservePause">Whether a replacement should wait for the current pause to end.</param>
    private void CancelViewPlayback(StrategyAdvisorView targetView, bool preservePause = false)
    {
        cancellingPlayback = true;
        try
        {
            targetView.CancelPlayback(preservePause);
        }
        finally
        {
            cancellingPlayback = false;
        }
    }

    /// <summary>
    /// Clears pending and active advisor presentation from a replaced game session.
    /// </summary>
    public void ResetSession()
    {
        timingUIState = null;
        notificationTiming = null;
        pendingNotifications.Clear();
        pendingTimedNotifications.Clear();
        queuedNotificationTypes.Clear();
        timedRestorationRequired = true;
        notificationPlaybackSubmitted = false;
        playbackStarted = null;
        playbackCompleted = null;
        StopActiveAudioPlaybacks();
        view?.ResetPlayback();
    }

    /// <summary>
    /// Builds the protocol advisor command menu in authored display order.
    /// </summary>
    /// <param name="faction">The active player faction, or null when unavailable.</param>
    /// <returns>The advisor command presentation.</returns>
    internal static IReadOnlyList<StrategyMenuCommand> BuildCommandMenu(Faction faction)
    {
        return new List<StrategyMenuCommand>
        {
            new StrategyMenuCommand(
                StrategyMenuAction.AdvisorBuildShips,
                "Build Ships",
                faction != null
            ),
            new StrategyMenuCommand(
                StrategyMenuAction.AdvisorBuildTroops,
                "Build Troops",
                faction != null
            ),
            new StrategyMenuCommand(
                StrategyMenuAction.AdvisorBuildFacilities,
                "Build Facilities",
                faction != null
            ),
            new StrategyMenuCommand(
                StrategyMenuAction.AdvisorGalaxyOverview,
                "Galaxy Overview",
                faction != null
            ),
            new StrategyMenuCommand(
                StrategyMenuAction.AdvisorObjectives,
                "Objectives",
                faction != null
            ),
            CreateToggleCommand(
                StrategyMenuAction.AdvisorManageGarrisons,
                "Manage Garrisons",
                faction != null,
                faction?.ManageGarrisons == true
            ),
            CreateToggleCommand(
                StrategyMenuAction.AdvisorManageProduction,
                "Manage Production",
                faction != null,
                faction?.ManageProduction == true
            ),
            CreateToggleCommand(
                StrategyMenuAction.AdvisorManageNaming,
                "Manage Naming",
                faction != null,
                faction?.ManageNaming == true
            ),
            CreateToggleCommand(
                StrategyMenuAction.AdvisorTranslateCounterpart,
                "Translate Counterpart",
                faction != null,
                faction?.TranslateCounterpart == true
            ),
            CreateToggleCommand(
                StrategyMenuAction.AdvisorAgentAdvice,
                "Agent Advice",
                faction != null,
                faction?.AgentAdvice == true
            ),
        };
    }

    /// <summary>
    /// Builds the droid advisor notification menu in authored display order.
    /// </summary>
    /// <param name="faction">The active player faction, or null when unavailable.</param>
    /// <returns>The advisor notification presentation.</returns>
    internal static IReadOnlyList<StrategyMenuCommand> BuildNotificationMenu(Faction faction)
    {
        List<StrategyMenuCommand> alerts = new List<StrategyMenuCommand>();
        AddMessageCommand(
            alerts,
            faction,
            StrategyMenuAction.AdvisorLoyaltyMessages,
            "Loyalty",
            MessageType.PopularSupport
        );
        AddMessageCommand(
            alerts,
            faction,
            StrategyMenuAction.AdvisorFleetMessages,
            "Fleets",
            MessageType.Fleet
        );
        AddMessageCommand(
            alerts,
            faction,
            StrategyMenuAction.AdvisorMissionMessages,
            "Mission",
            MessageType.Mission
        );
        AddMessageCommand(
            alerts,
            faction,
            StrategyMenuAction.AdvisorResourceMessages,
            "Resources",
            MessageType.Resource
        );
        AddMessageCommand(
            alerts,
            faction,
            StrategyMenuAction.AdvisorManufacturingMessages,
            "Manufacturing",
            MessageType.Manufacturing
        );
        AddMessageCommand(
            alerts,
            faction,
            StrategyMenuAction.AdvisorDefenseMessages,
            "Defense",
            MessageType.Defense
        );
        AddMessageCommand(
            alerts,
            faction,
            StrategyMenuAction.AdvisorConflictMessages,
            "Conflict",
            MessageType.Conflict
        );
        AddMessageCommand(
            alerts,
            faction,
            StrategyMenuAction.AdvisorAdviceMessages,
            "Advice",
            MessageType.Advice
        );
        AddMessageCommand(
            alerts,
            faction,
            StrategyMenuAction.AdvisorStoryMessages,
            "Story",
            MessageType.Story
        );
        return new List<StrategyMenuCommand>
        {
            new StrategyMenuCommand(
                StrategyMenuAction.AdvisorMessages,
                "Messages",
                faction != null
            ),
            new StrategyMenuCommand(
                StrategyMenuAction.AdvisorMarkAllMessagesRead,
                "Mark All Read",
                faction?.HasUnreadMessages() == true
            ),
            new StrategyMenuCommand("Message Alerts", faction != null, alerts),
        };
    }

    /// <summary>
    /// Executes one command selected from an advisor-owned context-menu request.
    /// </summary>
    /// <param name="request">The completed advisor request.</param>
    /// <param name="command">The selected advisor command.</param>
    public async void OnContextMenuCommandSelected(
        ContextMenuRequest request,
        IContextMenuCommand command
    )
    {
        if (
            request?.Source is not AdvisorContextMenuSource source
            || command is not StrategyMenuCommand menuCommand
            || !menuCommand.Enabled
        )
            return;

        if (TryGetManufacturingType(menuCommand.Action, out ManufacturingType manufacturingType))
        {
            actions.BeginAdvisorConstruction(manufacturingType, source.SourceX, source.SourceY);
            return;
        }

        switch (menuCommand.Action)
        {
            case StrategyMenuAction.AdvisorGalaxyOverview:
                actions.OpenAdvisorReport(AdvisorReportMode.GalaxyOverview);
                return;
            case StrategyMenuAction.AdvisorObjectives:
                actions.OpenAdvisorReport(AdvisorReportMode.Objectives);
                return;
            case StrategyMenuAction.AdvisorMessages:
                actions.OpenMessagesTab(MessagesTab.All);
                return;
        }

        Faction faction = getPlayerFaction();
        if (faction == null)
            return;

        StrategyAdvisorView requestedView = view;
        PlayerRequest playerRequest = menuCommand.Action switch
        {
            StrategyMenuAction.AdvisorMarkAllMessagesRead => new MarkAllMessagesReadRequest(),
            StrategyMenuAction.AdvisorManageGarrisons => new ToggleAdvisorOptionRequest
            {
                Option = PlayerAdvisorOption.ManageGarrisons,
            },
            StrategyMenuAction.AdvisorManageProduction => new ToggleAdvisorOptionRequest
            {
                Option = PlayerAdvisorOption.ManageProduction,
            },
            StrategyMenuAction.AdvisorManageNaming => new ToggleAdvisorOptionRequest
            {
                Option = PlayerAdvisorOption.ManageNaming,
            },
            StrategyMenuAction.AdvisorTranslateCounterpart => new ToggleAdvisorOptionRequest
            {
                Option = PlayerAdvisorOption.TranslateCounterpart,
            },
            StrategyMenuAction.AdvisorAgentAdvice => new ToggleAdvisorOptionRequest
            {
                Option = PlayerAdvisorOption.AgentAdvice,
            },
            _ => null,
        };
        if (
            playerRequest == null
            && TryGetMessageType(menuCommand.Action, out MessageType messageType)
        )
            playerRequest = new ToggleMessageNotificationRequest { MessageType = messageType };
        if (
            playerRequest == null
            || !(await playerRequests.ExecuteAsync(playerRequest)).Accepted
            || !ReferenceEquals(faction, getPlayerFaction())
            || requestedView == null
            || !ReferenceEquals(view, requestedView)
        )
            return;

        if (menuCommand.Action == StrategyMenuAction.AdvisorManageGarrisons)
            PlayResponse(
                faction.ManageGarrisons
                    ? theme?.PlanetaryGarrisonManagementEnabled
                    : theme?.PlanetaryGarrisonManagementDisabled
            );
        else if (menuCommand.Action == StrategyMenuAction.AdvisorManageProduction)
            PlayResponse(
                faction.ManageProduction
                    ? theme?.ResourceProductionManagementEnabled
                    : theme?.ResourceProductionManagementDisabled
            );
    }

    /// <summary>
    /// Handles cancellation of an advisor-owned context-menu request.
    /// </summary>
    /// <param name="request">The canceled advisor request.</param>
    public void OnContextMenuCancelled(ContextMenuRequest request) { }

    /// <summary>
    /// Creates immutable advisor idle presentation from a configured theme.
    /// </summary>
    /// <param name="advisorTheme">The configured advisor theme.</param>
    /// <returns>The complete idle presentation snapshot.</returns>
    private StrategyAdvisorViewData CreateViewData(StrategyAdvisorTheme advisorTheme)
    {
        if (advisorTheme == null)
            return new StrategyAdvisorViewData(false, null, null, null, null, 0f);

        return new StrategyAdvisorViewData(
            true,
            ResolveTexture(advisorTheme.GetFramePath(advisorTheme.ProtocolIdleAnimation, 0, false)),
            ResolveTexture(advisorTheme.GetFramePath(advisorTheme.DroidIdleAnimation, 0, true)),
            ToRect(advisorTheme.ProtocolSourceLayout),
            ToRect(advisorTheme.DroidSourceLayout),
            advisorTheme.FrameIntervalSeconds
        );
    }

    /// <summary>
    /// Tries to project droid and optional protocol animations after every frame is available.
    /// </summary>
    /// <param name="notification">The selected advisor notification.</param>
    /// <param name="announcementsEnabled">Whether gated protocol announcements may play.</param>
    /// <param name="playbackBatch">Receives the ordered immutable playback batch.</param>
    /// <returns>True when every required animation frame is available.</returns>
    private bool TryCreatePlaybackBatch(
        StrategyAdvisorNotificationTheme notification,
        bool announcementsEnabled,
        out IReadOnlyList<StrategyAdvisorAnimationViewData> playbackBatch
    )
    {
        List<StrategyAdvisorAnimationViewData> playbacks =
            new List<StrategyAdvisorAnimationViewData>();
        bool droidReady = TryAddPlayback(playbacks, notification.Droid, true);
        bool protocolReady = true;
        if (notification.Protocol?.RequiresAnnouncementsEnabled != true || announcementsEnabled)
            protocolReady = TryAddPlayback(playbacks, notification.Protocol, false);

        playbackBatch = playbacks;
        return droidReady && protocolReady;
    }

    /// <summary>
    /// Tries to project one configured animation after every frame is available.
    /// </summary>
    /// <param name="playbacks">The destination playback batch.</param>
    /// <param name="animation">The configured animation.</param>
    /// <param name="usesDroid">Whether the droid image presents the animation.</param>
    /// <param name="audio">The optional audio name selected for this playback.</param>
    /// <returns>True when the animation is absent, empty, or fully available.</returns>
    private bool TryAddPlayback(
        ICollection<StrategyAdvisorAnimationViewData> playbacks,
        StrategyAdvisorAnimationTheme animation,
        bool usesDroid,
        string audio = null
    )
    {
        if (animation == null || animation.FrameCount <= 0)
            return true;

        bool explicitPath = !string.IsNullOrWhiteSpace(animation.AnimationPath);
        string directory = explicitPath
            ? animation.AnimationPath.Trim().TrimEnd('/', '\\')
            : theme.GetFrameDirectory(animation.Animation, usesDroid);
        var source = new StrategyAdvisorFrames(directory, getTexture);
        string clip = explicitPath ? null : theme.GetModelClip(animation.Animation, usesDroid);
        IReadOnlyList<Texture2D> frames = null;
        if (clip == null)
        {
            frames = source.Read(animation.FrameCount, out string unresolved);
            if (unresolved != null && !GetRequiredView().IsFrameUnavailable(unresolved))
                return false;

            if (frames == null)
            {
                clip = theme.GetModelClipForDirectory(directory, usesDroid);
                if (clip == null)
                    GameLogger.Warning(
                        $"Cannot load advisor frames from '{directory}'. Holding the idle portrait."
                    );
            }
        }

        string audioPath =
            !string.IsNullOrWhiteSpace(animation.AudioPath) ? animation.AudioPath
            : string.IsNullOrWhiteSpace(audio ?? animation.Audio) ? null
            : theme.GetAudioPath(audio ?? animation.Audio);
        float minimumPlaybackSeconds = string.IsNullOrEmpty(audioPath)
            ? 0f
            : getAudioDuration(audioPath);
        StrategyAdvisorAnimationViewData playback =
            clip != null
                ? new StrategyAdvisorAnimationViewData(
                    clip,
                    animation.FrameCount,
                    usesDroid,
                    audioPath,
                    animation.DelayBeforeSeconds,
                    minimumPlaybackSeconds,
                    fallbackFrames: explicitPath ? default : source
                )
            : frames != null
                ? new StrategyAdvisorAnimationViewData(
                    frames,
                    usesDroid,
                    audioPath,
                    animation.DelayBeforeSeconds,
                    minimumPlaybackSeconds
                )
            : new StrategyAdvisorAnimationViewData(
                animation.FrameCount,
                usesDroid,
                audioPath,
                animation.DelayBeforeSeconds,
                minimumPlaybackSeconds
            );
        playbacks.Add(playback);
        return true;
    }

    /// <summary>
    /// Routes a droid click to the messages index.
    /// </summary>
    private void HandleDroidClicked()
    {
        actions.OpenMessagesTab(MessagesTab.All);
    }

    /// <summary>
    /// Routes a droid context request to the notification menu.
    /// </summary>
    /// <param name="sourceX">The source-space horizontal pointer coordinate.</param>
    /// <param name="sourceY">The source-space vertical pointer coordinate.</param>
    private void HandleDroidContextRequested(int sourceX, int sourceY)
    {
        IReadOnlyList<StrategyMenuCommand> commands = BuildNotificationMenu(getPlayerFaction());
        actions.OpenAdvisorNotificationContextMenu(
            CreateContextMenuRequest(commands, sourceX, sourceY),
            sourceX,
            sourceY
        );
    }

    /// <summary>
    /// Requests the configured animation audio when local playback starts.
    /// </summary>
    /// <param name="animation">The animation that began playback.</param>
    private void HandlePlaybackStarted(StrategyAdvisorAnimationViewData animation)
    {
        Action started = playbackStarted;
        playbackStarted = null;
        started?.Invoke();
        if (
            string.IsNullOrEmpty(animation?.AudioPath)
            || view == null
            || !ReferenceEquals(view.PlayingAnimation, animation)
        )
            return;

        activeAudioPlaybacks.RemoveAll(playback => playback?.IsActive != true);
        AudioPlaybackHandle playback = playSfxInstance?.Invoke(animation.AudioPath);
        if (playback != null)
        {
            activeAudioPlaybacks.Add(playback);
            if (animation.MinimumPlaybackSeconds == 0f)
                view.WaitForVoice(playback);
        }
        if (playSfxInstance == null)
            playSfx(animation.AudioPath);
    }

    /// <summary>
    /// Routes a protocol advisor context request to the command menu.
    /// </summary>
    /// <param name="sourceX">The source-space horizontal pointer coordinate.</param>
    /// <param name="sourceY">The source-space vertical pointer coordinate.</param>
    private void HandleProtocolContextRequested(int sourceX, int sourceY)
    {
        IReadOnlyList<StrategyMenuCommand> commands = BuildCommandMenu(getPlayerFaction());
        actions.OpenAdvisorCommandContextMenu(
            CreateContextMenuRequest(commands, sourceX, sourceY),
            sourceX,
            sourceY
        );
    }

    /// <summary>
    /// Creates one advisor-owned context-menu request at its source position.
    /// </summary>
    /// <param name="commands">The ordered advisor commands.</param>
    /// <param name="sourceX">The source-space horizontal pointer coordinate.</param>
    /// <param name="sourceY">The source-space vertical pointer coordinate.</param>
    /// <returns>The completed context-menu request.</returns>
    private ContextMenuRequest CreateContextMenuRequest(
        IReadOnlyList<StrategyMenuCommand> commands,
        int sourceX,
        int sourceY
    )
    {
        return new ContextMenuRequest(
            new AdvisorContextMenuSource(sourceX, sourceY),
            commands,
            this
        );
    }

    /// <summary>
    /// Creates one advisor toggle command with a selection check mark.
    /// </summary>
    /// <param name="action">The semantic action identifier.</param>
    /// <param name="text">The displayed command label.</param>
    /// <param name="enabled">Whether the command may be selected.</param>
    /// <param name="selected">Whether the persisted option is selected.</param>
    /// <returns>The completed advisor command.</returns>
    private static StrategyMenuCommand CreateToggleCommand(
        StrategyMenuAction action,
        string text,
        bool enabled,
        bool selected
    )
    {
        return new StrategyMenuCommand(
            action,
            text,
            enabled,
            selected ? StrategyContextMenuIconKeys.CheckMark : StrategyContextMenuIconKeys.None
        );
    }

    /// <summary>
    /// Adds one persisted advisor message-category toggle.
    /// </summary>
    /// <param name="commands">The destination command collection.</param>
    /// <param name="faction">The active player faction, or null when unavailable.</param>
    /// <param name="action">The semantic action identifier.</param>
    /// <param name="text">The displayed command label.</param>
    /// <param name="messageType">The persisted message category.</param>
    private static void AddMessageCommand(
        ICollection<StrategyMenuCommand> commands,
        Faction faction,
        StrategyMenuAction action,
        string text,
        MessageType messageType
    )
    {
        commands.Add(
            CreateToggleCommand(
                action,
                text,
                faction != null,
                faction?.IsAdvisorMessageNotificationEnabled(messageType) == true
            )
        );
    }

    /// <summary>
    /// Maps an advisor notification action to its persisted message category.
    /// </summary>
    /// <param name="action">The semantic action identifier.</param>
    /// <param name="messageType">Receives the mapped message category.</param>
    /// <returns>True when the action represents a message-category toggle.</returns>
    private static bool TryGetMessageType(StrategyMenuAction action, out MessageType messageType)
    {
        switch (action)
        {
            case StrategyMenuAction.AdvisorLoyaltyMessages:
                messageType = MessageType.PopularSupport;
                return true;
            case StrategyMenuAction.AdvisorFleetMessages:
                messageType = MessageType.Fleet;
                return true;
            case StrategyMenuAction.AdvisorMissionMessages:
                messageType = MessageType.Mission;
                return true;
            case StrategyMenuAction.AdvisorResourceMessages:
                messageType = MessageType.Resource;
                return true;
            case StrategyMenuAction.AdvisorManufacturingMessages:
                messageType = MessageType.Manufacturing;
                return true;
            case StrategyMenuAction.AdvisorDefenseMessages:
                messageType = MessageType.Defense;
                return true;
            case StrategyMenuAction.AdvisorConflictMessages:
                messageType = MessageType.Conflict;
                return true;
            case StrategyMenuAction.AdvisorStoryMessages:
                messageType = MessageType.Story;
                return true;
            case StrategyMenuAction.AdvisorAdviceMessages:
                messageType = MessageType.Advice;
                return true;
            default:
                messageType = default;
                return false;
        }
    }

    /// <summary>
    /// Maps an advisor construction action to its manufacturing category.
    /// </summary>
    /// <param name="action">The semantic action identifier.</param>
    /// <param name="manufacturingType">Receives the mapped manufacturing category.</param>
    /// <returns>True when the action represents advisor-directed construction.</returns>
    private static bool TryGetManufacturingType(
        StrategyMenuAction action,
        out ManufacturingType manufacturingType
    )
    {
        switch (action)
        {
            case StrategyMenuAction.AdvisorBuildShips:
                manufacturingType = ManufacturingType.Ship;
                return true;
            case StrategyMenuAction.AdvisorBuildTroops:
                manufacturingType = ManufacturingType.Troop;
                return true;
            case StrategyMenuAction.AdvisorBuildFacilities:
                manufacturingType = ManufacturingType.Building;
                return true;
            default:
                manufacturingType = ManufacturingType.None;
                return false;
        }
    }

    /// <summary>
    /// Releases subscriptions when the bound authored advisor view is destroyed.
    /// </summary>
    /// <param name="destroyedView">The destroyed advisor view.</param>
    private void HandleViewDestroyed(StrategyAdvisorView destroyedView)
    {
        if (!ReferenceEquals(view, destroyedView))
            return;

        ReleaseView();
    }

    /// <summary>
    /// Releases subscriptions from the currently bound advisor view.
    /// </summary>
    private void ReleaseView()
    {
        StopActiveAudioPlaybacks();
        notificationPlaybackSubmitted = false;
        if (ReferenceEquals(view, null))
            return;

        view.Destroyed -= HandleViewDestroyed;
        view.DroidClicked -= HandleDroidClicked;
        view.DroidContextRequested -= HandleDroidContextRequested;
        view.PlaybackCompleted -= HandlePlaybackCompleted;
        view.PlaybackStarted -= HandlePlaybackStarted;
        view.ProtocolContextRequested -= HandleProtocolContextRequested;
        view = null;
    }

    /// <summary>
    /// Stops the active advisor response without affecting unrelated sound effects.
    /// </summary>
    private void StopActiveAudioPlaybacks()
    {
        for (int i = 0; i < activeAudioPlaybacks.Count; i++)
            activeAudioPlaybacks[i]?.Stop();
        activeAudioPlaybacks.Clear();
    }

    /// <summary>
    /// Resolves one non-empty configured texture path.
    /// </summary>
    /// <param name="path">The configured resource path.</param>
    /// <returns>The resolved texture, or null for an empty path.</returns>
    private Texture2D ResolveTexture(string path)
    {
        StrategyAdvisorFrames.TryRead(getTexture, path, out Texture2D image);
        return image;
    }

    /// <summary>
    /// Clears pending notification state for a theme change.
    /// </summary>
    private void ClearNotificationState()
    {
        pendingNotifications.Clear();
        pendingTimedNotifications.Clear();
        queuedNotificationTypes.Clear();
        timedRestorationRequired = true;
        notificationPlaybackSubmitted = false;
    }

    /// <summary>
    /// Rebinds timed scheduling when the loaded local player state changes.
    /// </summary>
    private void RefreshNotificationContext()
    {
        if (getNotificationState == null)
            return;
        PlayerUIState current =
            getNotificationState()
            ?? throw new InvalidOperationException(
                "Advisor notifications require the local player's interface state."
            );
        if (ReferenceEquals(current, timingUIState) && notificationTiming != null)
            return;
        if (timingUIState != null)
            ResetSession();
        timingUIState = current;
        notificationTiming = new AdvisorNotificationTiming(current);
        timedRestorationRequired = true;
    }

    /// <summary>
    /// Recreates pending semantic presentations once after loading player state or changing themes.
    /// </summary>
    private void RestoreTimedNotifications()
    {
        if (!timedRestorationRequired || notificationTiming == null || theme == null)
            return;
        foreach (StrategyAdvisorNotificationTheme notification in theme.Notifications)
        {
            AdvisorNotificationType type = notification.NotificationType;
            if (
                !notification.MaxPendingTicks.HasValue
                || !notificationTiming.HasPending(type)
                || pendingTimedNotifications.ContainsKey(type)
            )
                continue;
            PendingAdvisorNotification pending = new PendingAdvisorNotification(type, notification);
            pendingTimedNotifications.Add(type, pending);
            pendingNotifications.Enqueue(pending);
        }
        timedRestorationRequired = false;
    }

    /// <summary>
    /// Requires explicit saved-state and clock ownership before applying authored timing.
    /// </summary>
    /// <returns>The local player's timed notification scheduler.</returns>
    private AdvisorNotificationTiming GetRequiredNotificationTiming()
    {
        return notificationTiming
            ?? throw new InvalidOperationException(
                "Timed advisor notifications require a bound player state and simulation clock."
            );
    }

    /// <summary>
    /// Verifies strategy-screen action routing is available.
    /// </summary>
    private void EnsureInitialized()
    {
        if (actions == null)
            throw new InvalidOperationException(
                $"{nameof(StrategyAdvisorController)} must be initialized before use."
            );
    }

    /// <summary>
    /// Gets the bound advisor view and rejects incomplete HUD composition.
    /// </summary>
    /// <returns>The bound authored advisor view.</returns>
    private StrategyAdvisorView GetRequiredView()
    {
        EnsureInitialized();
        return view
            ?? throw new InvalidOperationException(
                $"{nameof(StrategyAdvisorController)} must bind a view before rendering."
            );
    }

    /// <summary>
    /// Converts optional serialized source-space layout to immutable bounds.
    /// </summary>
    /// <param name="layout">The optional serialized layout.</param>
    /// <returns>The equivalent immutable bounds, or null.</returns>
    private static RectInt? ToRect(SourceRectLayout layout)
    {
        return layout == null ? null : new RectInt(layout.X, layout.Y, layout.Width, layout.Height);
    }

    /// <summary>
    /// Preserves the pointer position for one advisor-owned context-menu request.
    /// </summary>
    private sealed class AdvisorContextMenuSource
    {
        public int SourceX { get; }

        public int SourceY { get; }

        /// <summary>
        /// Creates advisor request state at one source-space position.
        /// </summary>
        /// <param name="sourceX">The source-space horizontal pointer coordinate.</param>
        /// <param name="sourceY">The source-space vertical pointer coordinate.</param>
        public AdvisorContextMenuSource(int sourceX, int sourceY)
        {
            SourceX = sourceX;
            SourceY = sourceY;
        }
    }

    /// <summary>
    /// Separates one dispatched presentation from a later pending arrival of the same semantic type.
    /// </summary>
    private sealed class PendingAdvisorNotification
    {
        public AdvisorNotificationType Type { get; }
        public StrategyAdvisorNotificationTheme Theme { get; }
        public bool Timed => Theme.MaxPendingTicks.HasValue;
        public bool Dispatched { get; set; }
        public bool DispatchAnnouncementsEnabled { get; set; }

        /// <summary>
        /// Captures the semantic type and resolved presentation for one queue entry.
        /// </summary>
        /// <param name="type">The semantic notification identifier.</param>
        /// <param name="theme">The resolved notification presentation and optional timing policy.</param>
        public PendingAdvisorNotification(
            AdvisorNotificationType type,
            StrategyAdvisorNotificationTheme theme
        )
        {
            Type = type;
            Theme = theme;
        }
    }
}
