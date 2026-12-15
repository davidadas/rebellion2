using System;
using System.Collections.Generic;

namespace Rebellion.SceneGraph
{
    /// <summary>
    /// Identifies the independently drawn parts of a unit's gameplay artwork.
    /// </summary>
    public enum GameplayArtworkLayer
    {
        Entity,
        Travel,
        Damage,
        Captured,
    }

    /// <summary>
    /// Resolves optional artwork ordering without dropping unconfigured status layers.
    /// </summary>
    public static class GameplayArtworkOrder
    {
        private static readonly IReadOnlyList<GameplayArtworkLayer> _default = Array.AsReadOnly(
            new[]
            {
                GameplayArtworkLayer.Entity,
                GameplayArtworkLayer.Travel,
                GameplayArtworkLayer.Damage,
                GameplayArtworkLayer.Captured,
            }
        );

        /// <summary>
        /// Draws ship and fleet effects behind their hull artwork.
        /// </summary>
        public static IReadOnlyList<GameplayArtworkLayer> ShipDefault { get; } =
            Array.AsReadOnly(
                new[]
                {
                    GameplayArtworkLayer.Travel,
                    GameplayArtworkLayer.Damage,
                    GameplayArtworkLayer.Captured,
                    GameplayArtworkLayer.Entity,
                }
            );

        /// <summary>
        /// Draws travel behind the officer portrait and injury and capture above it.
        /// </summary>
        public static IReadOnlyList<GameplayArtworkLayer> OfficerDefault { get; } =
            Array.AsReadOnly(
                new[]
                {
                    GameplayArtworkLayer.Travel,
                    GameplayArtworkLayer.Entity,
                    GameplayArtworkLayer.Damage,
                    GameplayArtworkLayer.Captured,
                }
            );

        /// <summary>
        /// Resolves a back-to-front stack, retaining the established order for omitted entries.
        /// </summary>
        /// <param name="configured">The optional order authored for this unit.</param>
        /// <returns>Each supported layer exactly once, in drawing order.</returns>
        public static IReadOnlyList<GameplayArtworkLayer> Resolve(
            IEnumerable<GameplayArtworkLayer> configured
        ) => Resolve(configured, _default);

        /// <summary>
        /// Resolves a back-to-front stack and fills omitted entries from a presentation-specific
        /// default.
        /// </summary>
        /// <param name="configured">The optional order authored for this unit.</param>
        /// <param name="fallback">The order used for omitted entries.</param>
        /// <returns>Each supported layer exactly once, in drawing order.</returns>
        public static IReadOnlyList<GameplayArtworkLayer> Resolve(
            IEnumerable<GameplayArtworkLayer> configured,
            IReadOnlyList<GameplayArtworkLayer> fallback
        )
        {
            fallback ??= _default;
            if (
                (configured ?? fallback) is IReadOnlyList<GameplayArtworkLayer> preset
                && (
                    ReferenceEquals(preset, _default)
                    || ReferenceEquals(preset, ShipDefault)
                    || ReferenceEquals(preset, OfficerDefault)
                )
            )
                return preset;
            var result = new List<GameplayArtworkLayer>(4);
            if (configured != null)
                foreach (GameplayArtworkLayer layer in configured)
                    if (
                        (uint)layer <= (uint)GameplayArtworkLayer.Captured
                        && !result.Contains(layer)
                    )
                        result.Add(layer);
            foreach (GameplayArtworkLayer layer in fallback)
                if ((uint)layer <= (uint)GameplayArtworkLayer.Captured && !result.Contains(layer))
                    result.Add(layer);
            foreach (GameplayArtworkLayer layer in _default)
                if (!result.Contains(layer))
                    result.Add(layer);
            return result;
        }
    }
}
