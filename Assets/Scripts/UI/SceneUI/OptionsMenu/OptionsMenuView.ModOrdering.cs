using System;
using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;

public sealed partial class OptionsMenuView
{
    internal const int ModEnableWidth = 80;
    internal const int ModInfoWidth = 24;

    private int _sortableModCount;
    private SortableRowView _draggedMod;
    private CardReorderDrag _modDrag;

    /// <summary>
    /// Gets or sets the controller's dependency check for a proposed move.
    /// </summary>
    internal Func<int, int, string> CheckModMove { get; set; }

    /// <summary>
    /// Starts a drag on a compatible mod and retains the pointer used for auto-scrolling.
    /// </summary>
    /// <param name="card">The card that began dragging.</param>
    /// <param name="eventData">The current drag pointer.</param>
    private void BeginModDrag(SortableRowView card, PointerEventData eventData)
    {
        if (_draggedMod != null)
            return;
        _draggedMod = card;
        _modDrag ??= new CardReorderDrag(
            _modsScrollArea,
            (RectTransform)_modsPage.transform.parent,
            _rowIdleSprite
        )
        {
            CheckMove = (origin, target) => CheckModMove?.Invoke(origin + 1, target + 1),
        };
        _modDrag.Accent = _accentColor;
        _modDrag.Error = _errorColor;
        _modDrag.Begin(_modCards.Take(_sortableModCount), _modCards.IndexOf(card), eventData);
    }

    /// <summary>
    /// Issues one move request on drop so the controller can validate and stage it.
    /// </summary>
    /// <param name="card">The card that owns the drag.</param>
    /// <param name="eventData">The final pointer event.</param>
    private void EndModDrag(SortableRowView card, PointerEventData eventData)
    {
        if (_draggedMod != card)
            return;
        int destination = _modDrag.Drop(card.Rect, eventData.position);
        TryCancelModDrag();
        if (destination >= 0)
            ModMoveRequested?.Invoke(card.ItemID, destination + 1);
    }

    /// <summary>
    /// Animates neighboring cards and scrolls while the pointer is near a viewport edge.
    /// </summary>
    private void Update() => _modDrag?.Update(Time.unscaledDeltaTime);

    /// <summary>
    /// Clears ordering interaction when the Options window becomes inactive.
    /// </summary>
    private void OnDisable() => TryCancelModDrag();

    /// <summary>
    /// Cancels a mod drag and restores the card layout and pickup styling.
    /// </summary>
    /// <returns>Whether a drag was active.</returns>
    internal bool TryCancelModDrag()
    {
        if (_draggedMod == null)
            return false;
        _modDrag.Cancel();
        _draggedMod = null;
        return true;
    }
}
