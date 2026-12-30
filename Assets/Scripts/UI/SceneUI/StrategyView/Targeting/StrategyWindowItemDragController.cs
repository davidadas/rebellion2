using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.SceneGraph;
using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>
/// Resolves one strategy window's current item-drag preview.
/// </summary>
/// <param name="window">The source strategy window.</param>
/// <param name="sourceX">The pointer's source-space horizontal coordinate.</param>
/// <param name="sourceY">The pointer's source-space vertical coordinate.</param>
/// <param name="preview">Receives the drag preview.</param>
/// <returns>True when the source feature supplied a drawable preview.</returns>
public delegate bool StrategyWindowDragPreviewResolver(
    UIWindow window,
    int sourceX,
    int sourceY,
    out DragPreview preview
);

/// <summary>
/// Identifies the state transition produced while promoting an item-drag candidate.
/// </summary>
public enum StrategyWindowItemDragStartResult
{
    None,
    CandidateCleared,
    TargetingStarted,
    SourceDragStarted,
}

/// <summary>
/// Owns strategy-window item-drag candidates, source previews, and targeting requests.
/// </summary>
public sealed class StrategyWindowItemDragController : ITargetingReceiver
{
    private readonly TargetingController targetingController;
    private readonly DragController dragController;
    private readonly Func<UIWindow, IReadOnlyList<ISceneNode>> getContextItems;
    private readonly StrategyWindowDragPreviewResolver tryGetDragPreview;
    private readonly Func<PointerEventData, StrategyMissionTarget> getGalaxyMapDropTarget;
    private readonly IStrategyWindowCommandActions commands;
    private int candidateHotspotX;
    private int candidateHotspotY;
    private List<ISceneNode> candidateItems = new List<ISceneNode>();
    private DragPreview candidatePreview;
    private TargetingRequest candidateRequest;
    private TargetingRequest activeDragRequest;
    private bool candidateHasPreview;

    internal FacilityWindowController.FacilityDestinationTargetingSource ManufacturingCandidate =>
        candidateRequest?.Source as FacilityWindowController.FacilityDestinationTargetingSource;

    public bool HasCandidate => dragController.HasCandidate;

    public bool SourceDragActive => dragController.IsDragging;

    public bool HasDirectInteraction =>
        dragController.CandidateRequest?.Source is ISceneNode
        || dragController.ActiveRequest?.Source is ISceneNode
        || targetingController.ActiveRequest?.Receiver == this
            && targetingController.ActiveRequest.Source
                is StrategyWindowTargetingSource { Window: null };

    /// <summary>
    /// Creates the strategy-window item-drag controller.
    /// </summary>
    /// <param name="targetingController">Owns the active semantic targeting request.</param>
    /// <param name="dragController">Owns drag threshold and preview geometry.</param>
    /// <param name="getContextItems">Gets the semantic selection for a source window.</param>
    /// <param name="tryGetDragPreview">Builds the visual preview for a source window.</param>
    /// <param name="getGalaxyMapDropTarget">Resolves a galaxy-map target beneath a pointer.</param>
    /// <param name="commands">Executes move and mission commands.</param>
    public StrategyWindowItemDragController(
        TargetingController targetingController,
        DragController dragController,
        Func<UIWindow, IReadOnlyList<ISceneNode>> getContextItems,
        StrategyWindowDragPreviewResolver tryGetDragPreview,
        Func<PointerEventData, StrategyMissionTarget> getGalaxyMapDropTarget,
        IStrategyWindowCommandActions commands
    )
    {
        this.targetingController =
            targetingController ?? throw new ArgumentNullException(nameof(targetingController));
        this.dragController =
            dragController ?? throw new ArgumentNullException(nameof(dragController));
        this.getContextItems =
            getContextItems ?? throw new ArgumentNullException(nameof(getContextItems));
        this.tryGetDragPreview =
            tryGetDragPreview ?? throw new ArgumentNullException(nameof(tryGetDragPreview));
        this.getGalaxyMapDropTarget =
            getGalaxyMapDropTarget
            ?? throw new ArgumentNullException(nameof(getGalaxyMapDropTarget));
        this.commands = commands ?? throw new ArgumentNullException(nameof(commands));
    }

    /// <summary>
    /// Captures one source-window selection as a possible item drag.
    /// </summary>
    /// <param name="window">The source strategy window.</param>
    /// <param name="x">The horizontal source-space coordinate.</param>
    /// <param name="y">The vertical source-space coordinate.</param>
    /// <param name="request">The targeting request, or null for an ordinary move.</param>
    public void StartCandidate(UIWindow window, int x, int y, TargetingRequest request = null)
    {
        if (window == null)
            return;

        candidateHotspotX = x;
        candidateHotspotY = y;
        CaptureCandidate(window, x, y);
        candidateRequest = request;
        dragController.StartCandidate(new DragRequest(window), x, y);
    }

    /// <summary>
    /// Captures one directly supplied scene node as a possible item drag.
    /// </summary>
    /// <param name="item">The direct drag source.</param>
    /// <param name="preview">The optional direct drag preview.</param>
    /// <param name="x">The horizontal source-space coordinate.</param>
    /// <param name="y">The vertical source-space coordinate.</param>
    public void StartCandidate(ISceneNode item, DragPreview preview, int x, int y)
    {
        if (item == null)
            return;

        candidateHotspotX = x;
        candidateHotspotY = y;
        ClearCapturedCandidate();
        candidateItems.Add(item);
        candidatePreview = preview;
        candidateHasPreview = preview?.HasDrawableImages == true;
        dragController.StartCandidate(new DragRequest(item), x, y);
    }

    /// <summary>
    /// Promotes a threshold-crossing candidate into a source drag or targeting request.
    /// </summary>
    /// <param name="x">The current horizontal source-space coordinate.</param>
    /// <param name="y">The current vertical source-space coordinate.</param>
    /// <returns>The candidate transition result.</returns>
    public StrategyWindowItemDragStartResult TryStartMoveDragFromCandidate(int x, int y)
    {
        if (
            ManufacturingCandidate != null
                ? x == candidateHotspotX && y == candidateHotspotY
                : !dragController.HasCandidateDragStarted(x, y)
        )
            return StrategyWindowItemDragStartResult.None;

        object candidateSource = dragController.CandidateRequest?.Source;
        if (candidateSource is not UIWindow && candidateSource is not ISceneNode)
        {
            ClearCandidate();
            return StrategyWindowItemDragStartResult.CandidateCleared;
        }

        UIWindow window = candidateSource as UIWindow;

        if (candidateHasPreview)
        {
            if (TryBeginSourceDrag(window, x, y))
                return StrategyWindowItemDragStartResult.SourceDragStarted;

            ClearCandidate();
            return StrategyWindowItemDragStartResult.CandidateCleared;
        }

        if (candidateRequest == null && candidateItems.Count > 0)
        {
            StartMoveTargeting(window, x, y);
            return StrategyWindowItemDragStartResult.TargetingStarted;
        }

        ClearCandidate();
        return StrategyWindowItemDragStartResult.CandidateCleared;
    }

    /// <summary>
    /// Moves the active source-image drag.
    /// </summary>
    /// <param name="x">The current horizontal source-space coordinate.</param>
    /// <param name="y">The current vertical source-space coordinate.</param>
    /// <returns>True when an active source drag moved.</returns>
    public bool TryMoveSourceDrag(int x, int y)
    {
        return dragController.Move(x, y);
    }

    /// <summary>
    /// Completes an active source drag and offers its destination to targeting.
    /// </summary>
    /// <param name="eventData">The pointer-release event.</param>
    /// <param name="x">The final horizontal source-space coordinate.</param>
    /// <param name="y">The final vertical source-space coordinate.</param>
    /// <returns>True when an active source drag consumed the release.</returns>
    public bool TryHandleSourceDragPointerUp(PointerEventData eventData, int x, int y)
    {
        if (!dragController.End(x, y, out _))
            return false;

        // A window may already have handled the drop before Unity ends the source drag.
        TargetingRequest request = activeDragRequest;
        activeDragRequest = null;
        if (
            request == targetingController.ActiveRequest
            && request != null
            && !TrySelectGalaxyMapDropTarget(eventData)
        )
            targetingController.Cancel();

        return true;
    }

    /// <summary>
    /// Tries to get the active source-drag presentation.
    /// </summary>
    /// <param name="texture">Receives the active drag texture.</param>
    /// <param name="bounds">Receives the active drag bounds.</param>
    /// <returns>True when a drawable source-drag preview is active.</returns>
    public bool TryGetOverlay(out Texture texture, out RectInt bounds)
    {
        if (
            !dragController.TryGetPreview(
                out texture,
                out int x,
                out int y,
                out int width,
                out int height
            )
        )
        {
            bounds = default;
            return false;
        }

        bounds = new RectInt(x, y, width, height);
        return true;
    }

    /// <summary>
    /// Tries to get the complete active source-drag presentation.
    /// </summary>
    /// <param name="preview">Receives the ordered drag-preview presentation.</param>
    /// <param name="pointerX">Receives the current source-space horizontal pointer coordinate.</param>
    /// <param name="pointerY">Receives the current source-space vertical pointer coordinate.</param>
    /// <returns>True when a drawable source-drag preview is active.</returns>
    public bool TryGetOverlay(out DragPreview preview, out int pointerX, out int pointerY)
    {
        return dragController.TryGetPreview(out preview, out pointerX, out pointerY);
    }

    /// <summary>
    /// Clears drag state owned by one closing source window.
    /// </summary>
    /// <param name="window">The closing source window.</param>
    public void ClearWindow(UIWindow window)
    {
        if (ReferenceEquals(dragController.CandidateRequest?.Source, window))
            ClearCapturedCandidate();

        if (ReferenceEquals(dragController.ActiveRequest?.Source, window))
            CancelDragTargeting();
        dragController.ClearSource(window);
    }

    /// <summary>
    /// Clears only the pending drag candidate and its captured semantic selection.
    /// </summary>
    public void ClearCandidate()
    {
        dragController.ClearCandidate();
        candidateHotspotX = 0;
        candidateHotspotY = 0;
        ClearCapturedCandidate();
    }

    /// <summary>
    /// Clears all candidate, preview, and active source-drag state.
    /// </summary>
    public void Clear()
    {
        CancelDragTargeting();
        dragController.Clear();
        candidateHotspotX = 0;
        candidateHotspotY = 0;
        ClearCapturedCandidate();
    }

    /// <summary>
    /// Cancels only the request that belongs to the abandoned drag.
    /// </summary>
    private void CancelDragTargeting()
    {
        if (activeDragRequest != null && activeDragRequest == targetingController.ActiveRequest)
            targetingController.Cancel();
        activeDragRequest = null;
    }

    /// <summary>
    /// Cancels drag or targeting state whose source was supplied without a strategy window.
    /// </summary>
    /// <returns>True when direct-source interaction state was canceled.</returns>
    public bool TryCancelDirectInteraction()
    {
        bool hasDirectDrag =
            dragController.CandidateRequest?.Source is ISceneNode
            || dragController.ActiveRequest?.Source is ISceneNode;
        bool hasDirectTargeting =
            targetingController.ActiveRequest?.Receiver == this
            && targetingController.ActiveRequest.Source
                is StrategyWindowTargetingSource { Window: null };
        if (!hasDirectDrag && !hasDirectTargeting)
            return false;

        if (hasDirectDrag)
            Clear();
        if (hasDirectTargeting)
            targetingController.Cancel();
        return true;
    }

    /// <summary>
    /// Executes the command represented by a completed move-targeting request.
    /// </summary>
    /// <param name="request">The completed targeting request.</param>
    /// <param name="target">The selected target.</param>
    public void OnTargetSelected(TargetingRequest request, object target)
    {
        if (
            request?.Source is not StrategyWindowTargetingSource source
            || target is not StrategyMissionTarget missionTarget
        )
            return;

        if (source.Action == StrategyMenuAction.Move)
            commands.ExecuteItemDrop(source.Window, missionTarget, source.Items);
    }

    /// <summary>
    /// Handles cancellation of a targeting request without additional item-drag state changes.
    /// </summary>
    /// <param name="request">The cancelled targeting request.</param>
    public void OnTargetingCancelled(TargetingRequest request) { }

    /// <summary>
    /// Begins a visual source drag from the captured candidate preview.
    /// </summary>
    /// <param name="window">The source window.</param>
    /// <param name="x">The current horizontal source-space coordinate.</param>
    /// <param name="y">The current vertical source-space coordinate.</param>
    /// <returns>True when a captured preview started dragging.</returns>
    private bool TryBeginSourceDrag(UIWindow window, int x, int y)
    {
        if (!candidateHasPreview || candidatePreview == null)
            return false;

        activeDragRequest = candidateRequest ?? CreateMoveTargetingRequest(window);
        targetingController.Begin(activeDragRequest);
        dragController.BeginDrag(candidatePreview, x, y);
        ClearCapturedCandidate();
        return true;
    }

    /// <summary>
    /// Begins cursor-based move targeting from a candidate without a visual preview.
    /// </summary>
    /// <param name="window">The source window.</param>
    /// <param name="x">The current horizontal source-space coordinate.</param>
    /// <param name="y">The current vertical source-space coordinate.</param>
    private void StartMoveTargeting(UIWindow window, int x, int y)
    {
        targetingController.Begin(CreateMoveTargetingRequest(window), x, y);
        ClearCandidate();
    }

    /// <summary>
    /// Creates the semantic move-targeting request for the captured selection.
    /// </summary>
    /// <param name="window">The source window.</param>
    /// <returns>The complete targeting request.</returns>
    private TargetingRequest CreateMoveTargetingRequest(UIWindow window)
    {
        return new TargetingRequest(
            StrategyWindowTargetingSource.GetPrompt(StrategyMenuAction.Move),
            new StrategyWindowTargetingSource(
                window,
                StrategyMenuAction.Move,
                candidateHotspotX,
                candidateHotspotY,
                new List<ISceneNode>(candidateItems)
            ),
            this
        );
    }

    /// <summary>
    /// Offers the galaxy-map target beneath one pointer to the active targeting request.
    /// </summary>
    /// <param name="eventData">The pointer event.</param>
    /// <returns>True when targeting accepted a resolved map target.</returns>
    private bool TrySelectGalaxyMapDropTarget(PointerEventData eventData)
    {
        if (!targetingController.IsTargeting)
            return false;

        StrategyMissionTarget target = getGalaxyMapDropTarget(eventData);
        return target != null && targetingController.TrySelectTarget(target);
    }

    /// <summary>
    /// Captures the semantic selection and optional visual preview for one pointer press.
    /// </summary>
    /// <param name="window">The source strategy window.</param>
    /// <param name="x">The horizontal source-space coordinate.</param>
    /// <param name="y">The vertical source-space coordinate.</param>
    private void CaptureCandidate(UIWindow window, int x, int y)
    {
        ClearCapturedCandidate();
        IReadOnlyList<ISceneNode> selectedItems = getContextItems(window);
        candidateItems = selectedItems?.ToList() ?? new List<ISceneNode>();
        if (
            tryGetDragPreview(window, x, y, out DragPreview preview)
            && preview?.HasDrawableImages == true
        )
        {
            candidatePreview = preview;
            candidateHasPreview = true;
        }
    }

    /// <summary>
    /// Releases the selection and preview captured for a pending candidate.
    /// </summary>
    private void ClearCapturedCandidate()
    {
        candidateItems = new List<ISceneNode>();
        candidateRequest = null;
        candidatePreview = null;
        candidateHasPreview = false;
    }
}
