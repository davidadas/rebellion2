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
    /// Aligns one editable composition with the shared placement used by every card size.
    /// </summary>
    /// <param name="record">The ship definition that owns the shared order.</param>
    /// <param name="layer">The status layer represented by the editable composition.</param>
    /// <param name="layers">The editable composition in back-to-front order.</param>
    internal static void AlignWithSharedPlacement(
        ContentPackEditorRecord record,
        GameplayArtworkLayer layer,
        IList<ContentEditorArtworkLayer> layers
    )
    {
        List<GameplayArtworkLayer> order = ReadOrder(record).ToList();
        AlignWithPlacement(
            layers,
            order.IndexOf(layer) > order.IndexOf(GameplayArtworkLayer.Entity)
        );
    }

    /// <summary>
    /// Places the unit artwork on the requested side of the authored effect layers.
    /// </summary>
    /// <param name="layers">The editable composition in back-to-front order.</param>
    /// <param name="foreground">Whether effect layers belong above the unit.</param>
    internal static void AlignWithPlacement(
        IList<ContentEditorArtworkLayer> layers,
        bool foreground
    )
    {
        if (layers == null || HasForegroundPlacement(layers) == foreground)
            return;
        int subject = -1;
        for (int index = 0; index < layers.Count; index++)
            if (layers[index].Role == ContentEditorArtworkLayerRole.Subject)
            {
                subject = index;
                break;
            }
        if (subject < 0)
            return;

        ContentEditorArtworkLayer subjectLayer = layers[subject];
        layers.RemoveAt(subject);
        int insertion = layers.Count;
        if (foreground)
            for (int index = 0; index < layers.Count; index++)
                if (layers[index].Role == ContentEditorArtworkLayerRole.Effect)
                {
                    insertion = index;
                    break;
                }
        layers.Insert(insertion, subjectLayer);
    }

    /// <summary>
    /// Finds the insertion point that keeps a new effect on the shared side of the unit artwork.
    /// </summary>
    /// <param name="layers">The editable composition in back-to-front order.</param>
    /// <param name="foreground">Whether effect layers belong above the unit.</param>
    /// <returns>The index at which a new effect retains the shared placement.</returns>
    internal static int GetEffectInsertionIndex(
        IReadOnlyList<ContentEditorArtworkLayer> layers,
        bool foreground
    )
    {
        if (layers == null)
            return 0;
        int subject = -1;
        for (int index = 0; index < layers.Count; index++)
            if (layers[index].Role == ContentEditorArtworkLayerRole.Subject)
            {
                subject = index;
                break;
            }
        if (subject < 0)
            return layers.Count;
        if (!foreground)
            return subject;

        int insertion = subject + 1;
        while (
            insertion < layers.Count
            && layers[insertion].Role == ContentEditorArtworkLayerRole.Effect
        )
            insertion++;
        return insertion;
    }

    /// <summary>
    /// Determines whether rendered status artwork is drawn in front of the linked unit artwork.
    /// </summary>
    /// <param name="layers">The effect recipe in back-to-front order.</param>
    /// <returns>Whether any rendered status content follows the unit artwork.</returns>
    internal static bool HasForegroundContent(IEnumerable<ContentEditorArtworkLayer> layers)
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
                && (
                    layer.Role == ContentEditorArtworkLayerRole.Background
                    || (layer.Role == ContentEditorArtworkLayerRole.Effect && !layer.Hidden)
                )
            )
                return true;
        }
        return false;
    }

    /// <summary>
    /// Determines whether the editable status stack places any authored layer above the unit.
    /// </summary>
    /// <param name="layers">The effect recipe in back-to-front order.</param>
    /// <returns>Whether any status layer follows the unit, including a hidden authored effect.</returns>
    internal static bool HasForegroundPlacement(IEnumerable<ContentEditorArtworkLayer> layers)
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
                && layer.Role
                    is ContentEditorArtworkLayerRole.Background
                        or ContentEditorArtworkLayerRole.Effect
            )
                return true;
        }
        return false;
    }

    /// <summary>
    /// Produces the minimal combined-order update needed to match one status layer's placement.
    /// </summary>
    /// <param name="record">The ship definition receiving the status artwork.</param>
    /// <param name="layer">The status layer whose placement changed.</param>
    /// <param name="foreground">Whether the status layer contains content above the unit.</param>
    /// <returns>The updated order, or null when the current order already matches.</returns>
    internal static IReadOnlyList<string> GetPlacementUpdate(
        ContentPackEditorRecord record,
        GameplayArtworkLayer layer,
        bool foreground
    )
    {
        return GetPlacementUpdate(
            record,
            new[] { new KeyValuePair<GameplayArtworkLayer, bool>(layer, foreground) }
        );
    }

    /// <summary>
    /// Produces the combined-order update needed to match several status-layer placements.
    /// </summary>
    /// <param name="record">The ship definition receiving the status artwork.</param>
    /// <param name="placements">The desired foreground state for each edited status layer.</param>
    /// <returns>The updated order, or null when the current order already matches.</returns>
    internal static IReadOnlyList<string> GetPlacementUpdate(
        ContentPackEditorRecord record,
        IEnumerable<KeyValuePair<GameplayArtworkLayer, bool>> placements
    )
    {
        List<GameplayArtworkLayer> order = ReadOrder(record).ToList();
        bool changed = false;
        foreach ((GameplayArtworkLayer layer, bool foreground) in placements)
        {
            int status = order.IndexOf(layer);
            int entity = order.IndexOf(GameplayArtworkLayer.Entity);
            if ((status > entity) == foreground)
                continue;

            order.RemoveAt(status);
            entity = order.IndexOf(GameplayArtworkLayer.Entity);
            order.Insert(foreground ? entity + 1 : entity, layer);
            changed = true;
        }
        return changed ? order.Select(layer => layer.ToString()).ToArray() : null;
    }

    /// <summary>
    /// Resolves the ship's complete shared drawing order.
    /// </summary>
    /// <param name="record">The ship definition containing an optional authored order.</param>
    /// <returns>Every gameplay artwork layer in back-to-front order.</returns>
    private static IReadOnlyList<GameplayArtworkLayer> ReadOrder(ContentPackEditorRecord record)
    {
        IReadOnlyList<string> values = record
            .GetField(nameof(BaseGameEntity.ArtworkLayerOrder))
            .Values;
        return GameplayArtworkOrder.Resolve(
            values.Count == 0
                ? null
                : values.Select(value => Enum.Parse<GameplayArtworkLayer>(value)),
            GameplayArtworkOrder.ShipDefault
        );
    }
}
