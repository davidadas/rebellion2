using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Rebellion.Game.Units;

namespace Rebellion.Content
{
    /// <summary>
    /// Resolves the artwork for each ship detail level from the GLB scenes and fighter sprites.
    /// </summary>
    public static class ShipModelArtwork
    {
        private static readonly (string SpriteMemberName, string SceneName)[] _detailLevels =
        {
            (nameof(ShipModel.HighDetailSpritePaths), "Near"),
            (nameof(ShipModel.MediumDetailSpritePaths), "Middle"),
            (nameof(ShipModel.LowDetailSpritePaths), "Far"),
        };

        /// <summary>
        /// Lists the serialized fighter sprite fields from highest to lowest detail.
        /// </summary>
        public static IReadOnlyList<string> SpriteDetailNames { get; } =
            Array.AsReadOnly(Array.ConvertAll(_detailLevels, level => level.SpriteMemberName));

        /// <summary>
        /// Selects the authored scene or sprites for each distance level, filling any missing levels.
        /// </summary>
        /// <param name="model">The ship model and any authored sprites.</param>
        /// <param name="models">The shared source of parsed GLB scenes.</param>
        /// <param name="allowSprites">Whether this ship can use fighter sprites.</param>
        /// <param name="cancellationToken">Cancels access to the GLB.</param>
        /// <returns>The scene or sprite set to show at each level, in near-to-far order.</returns>
        public static async Task<(int? SceneIndex, IReadOnlyList<string> Sprites)[]> ResolveAsync(
            ShipModel model,
            ContentModelCache models,
            bool allowSprites,
            CancellationToken cancellationToken
        )
        {
            int?[] scenes = new int?[_detailLevels.Length];
            if (!string.IsNullOrWhiteSpace(model?.ModelPath))
            {
                var (names, defaultIndex) = await models.GetScenesAsync(
                    model.ModelPath,
                    cancellationToken
                );
                if (names.Count == 0)
                    throw new InvalidOperationException(
                        $"The ship model has no scenes: {model.ModelPath}"
                    );

                bool hasNamedDetails = false;
                for (int level = 0; level < scenes.Length; level++)
                {
                    for (int scene = 0; scene < names.Count; scene++)
                    {
                        if (
                            !string.Equals(
                                names[scene],
                                _detailLevels[level].SceneName,
                                StringComparison.OrdinalIgnoreCase
                            )
                        )
                            continue;
                        scenes[level] = scene;
                        hasNamedDetails = true;
                        break;
                    }
                }
                if (!hasNamedDetails)
                    scenes[0] = defaultIndex ?? 0;
            }

            var high = (SceneIndex: scenes[0], Sprites: SpritesFor(model?.HighDetailSpritePaths));
            var medium = (
                SceneIndex: scenes[1],
                Sprites: SpritesFor(model?.MediumDetailSpritePaths)
            );
            var low = (SceneIndex: scenes[2], Sprites: SpritesFor(model?.LowDetailSpritePaths));
            return new[]
            {
                Choose(high, medium, low),
                Choose(medium, high, low),
                Choose(low, medium, high),
            };

            IReadOnlyList<string> SpritesFor(IReadOnlyList<string> detail) =>
                allowSprites && detail is { Count: > 0 } ? detail : null;
        }

        /// <summary>
        /// Picks the preferred available scene or sprite level from the ordered choices.
        /// </summary>
        /// <param name="first">The requested level.</param>
        /// <param name="second">The nearest fallback.</param>
        /// <param name="third">The remaining fallback.</param>
        /// <returns>The selected scene or sprites, or an empty choice when no artwork is authored.</returns>
        private static (int? SceneIndex, IReadOnlyList<string> Sprites) Choose(
            (int? SceneIndex, IReadOnlyList<string> Sprites) first,
            (int? SceneIndex, IReadOnlyList<string> Sprites) second,
            (int? SceneIndex, IReadOnlyList<string> Sprites) third
        ) =>
            first.SceneIndex.HasValue || first.Sprites != null ? first
            : second.SceneIndex.HasValue || second.Sprites != null ? second
            : third;
    }
}
