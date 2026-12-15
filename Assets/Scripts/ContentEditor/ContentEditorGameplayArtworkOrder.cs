using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.SceneGraph;

/// <summary>
/// Connects editable effect-layer placement to the combined gameplay artwork stack.
/// </summary>
internal static class ContentEditorGameplayArtworkOrder
{
    /// <summary>
    /// Determines whether a visible effect is drawn in front of the linked unit artwork.
    /// </summary>
    /// <param name="layers">The effect recipe in back-to-front order.</param>
    /// <returns>Whether any visible effect follows the unit artwork.</returns>
    internal static bool HasForegroundEffect(IEnumerable<ContentEditorArtworkLayer> layers)
    {
        bool foundSubject = false;
        foreach (
            ContentEditorArtworkLayer layer in layers
                ?? Enumerable.Empty<ContentEditorArtworkLayer>()
        )
        {
            if (layer.Role == ContentEditorArtworkLayerRole.Subject)
                foundSubject = true;
            else if (
                foundSubject
                && layer.Role == ContentEditorArtworkLayerRole.Effect
                && !layer.Hidden
            )
                return true;
        }
        return false;
    }

    /// <summary>
    /// Produces the minimal combined-order update needed to render damage in front of the unit.
    /// </summary>
    /// <param name="record">The ship definition receiving foreground damage artwork.</param>
    /// <returns>The promoted order, or null when damage is already in front.</returns>
    internal static IReadOnlyList<string> GetDamagePromotion(ContentPackEditorRecord record)
    {
        IReadOnlyList<string> values = record
            .GetField(nameof(BaseGameEntity.ArtworkLayerOrder))
            .Values;
        List<GameplayArtworkLayer> order = GameplayArtworkOrder
            .Resolve(
                values.Count == 0
                    ? null
                    : values.Select(value => Enum.Parse<GameplayArtworkLayer>(value)),
                GameplayArtworkOrder.ShipDefault
            )
            .ToList();
        int damage = order.IndexOf(GameplayArtworkLayer.Damage);
        int entity = order.IndexOf(GameplayArtworkLayer.Entity);
        if (damage > entity)
            return null;

        order.RemoveAt(damage);
        entity = order.IndexOf(GameplayArtworkLayer.Entity);
        order.Insert(entity + 1, GameplayArtworkLayer.Damage);
        return order.Select(layer => layer.ToString()).ToArray();
    }
}
