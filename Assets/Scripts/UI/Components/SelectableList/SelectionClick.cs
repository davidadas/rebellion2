using System.Collections.Generic;

/// <summary>
/// Retains selection modifiers for one pointer click on a stable item identity.
/// </summary>
/// <typeparam name="TId">The stable identity of a selectable item.</typeparam>
public sealed class SelectionClick<TId>
{
    private TId pressedItemId;
    private int pressedPointerId;
    private SelectionModifierState? pressedModifiers;

    /// <summary>
    /// Captures the modifiers at the start of a new click, replacing an unfinished press.
    /// </summary>
    /// <param name="itemId">The pressed item's stable identity.</param>
    /// <param name="pointerId">The pointer responsible for the press.</param>
    /// <param name="modifiers">The modifiers held when the press began.</param>
    public void Capture(TId itemId, int pointerId, SelectionModifierState modifiers)
    {
        pressedItemId = itemId;
        pressedPointerId = pointerId;
        pressedModifiers = modifiers;
    }

    /// <summary>
    /// Consumes the press and returns its modifiers only for the matching item and pointer.
    /// </summary>
    /// <param name="itemId">The released item's stable identity.</param>
    /// <param name="pointerId">The pointer completing the click.</param>
    /// <returns>The captured modifiers, or null when no matching press exists.</returns>
    public SelectionModifierState? Complete(TId itemId, int pointerId)
    {
        SelectionModifierState? result =
            pressedPointerId == pointerId
            && EqualityComparer<TId>.Default.Equals(pressedItemId, itemId)
                ? pressedModifiers
                : null;
        Cancel();
        return result;
    }

    /// <summary>
    /// Discards an unfinished gesture when a new press has no valid displayed item.
    /// </summary>
    internal void Cancel()
    {
        pressedModifiers = null;
        pressedItemId = default;
    }
}
