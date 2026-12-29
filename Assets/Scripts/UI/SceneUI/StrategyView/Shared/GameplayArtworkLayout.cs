using System.Collections.Generic;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;
using UnityEngine;

/// <summary>
/// Defines shared sizing and layering for strategy artwork.
/// </summary>
internal static class GameplayArtworkLayout
{
    internal const int PlanetIconSize = 37;

    /// <summary>
    /// Reads a unit's authored drawing order or selects its presentation default.
    /// </summary>
    /// <param name="unit">The unit represented by the artwork.</param>
    /// <returns>The complete resolved drawing order.</returns>
    internal static IReadOnlyList<GameplayArtworkLayer> GetUnitOrder(IGameEntity unit) =>
        GameplayArtworkOrder.Resolve(
            unit?.ArtworkLayerOrder,
            unit switch
            {
                Officer => GameplayArtworkOrder.OfficerDefault,
                CapitalShip or Starfighter => GameplayArtworkOrder.ShipDefault,
                _ => null,
            }
        );

    /// <summary>
    /// Applies the unit's drawing order and keeps its statistics attached to the entity image.
    /// </summary>
    /// <param name="order">The resolved back-to-front order.</param>
    /// <param name="entity">The unit image.</param>
    /// <param name="travel">The optional movement image.</param>
    /// <param name="damage">The optional damage or injury image.</param>
    /// <param name="captured">The capture image.</param>
    /// <param name="stats">The optional statistics drawn immediately above the unit.</param>
    internal static void Apply(
        IReadOnlyList<GameplayArtworkLayer> order,
        Transform entity,
        Transform travel,
        Transform damage,
        Transform captured = null,
        Transform stats = null
    )
    {
        int first = entity.GetSiblingIndex();
        if (travel != null)
            first = Mathf.Min(first, travel.GetSiblingIndex());
        if (damage != null)
            first = Mathf.Min(first, damage.GetSiblingIndex());
        if (captured != null)
            first = Mathf.Min(first, captured.GetSiblingIndex());
        int next = first;
        bool needsOrder = false;
        foreach (GameplayArtworkLayer layer in order)
        {
            Transform image = Image(layer, entity, travel, damage, captured);
            if (image == null)
                continue;
            needsOrder |= image.GetSiblingIndex() != next++;
            if (layer == GameplayArtworkLayer.Entity && stats != null)
                needsOrder |= stats.GetSiblingIndex() != next++;
        }
        if (!needsOrder)
            return;
        // Move the image group back-to-front without disturbing unrelated siblings.
        for (int i = order.Count - 1; i >= 0; i--)
        {
            Transform image = Image(order[i], entity, travel, damage, captured);
            if (image == null)
                continue;
            if (order[i] == GameplayArtworkLayer.Entity && stats != null)
                stats.SetSiblingIndex(first);
            image.SetSiblingIndex(first);
        }
    }

    /// <summary>
    /// Finds the existing image that owns one semantic layer.
    /// </summary>
    /// <param name="layer">The unit artwork layer.</param>
    /// <param name="entity">The unit image.</param>
    /// <param name="travel">The movement image.</param>
    /// <param name="damage">The damage or injury image.</param>
    /// <param name="captured">The capture image.</param>
    /// <returns>The image occupying that layer.</returns>
    private static Transform Image(
        GameplayArtworkLayer layer,
        Transform entity,
        Transform travel,
        Transform damage,
        Transform captured
    ) =>
        layer switch
        {
            GameplayArtworkLayer.Travel => travel,
            GameplayArtworkLayer.Damage => damage,
            GameplayArtworkLayer.Captured => captured,
            _ => entity,
        };
}
