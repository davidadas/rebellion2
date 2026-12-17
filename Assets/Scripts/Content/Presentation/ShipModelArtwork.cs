using System;
using System.Collections.Generic;
using System.IO;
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
        /// <summary>
        /// Resolves the mesh scene or fighter sprites for each authored level.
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
            IReadOnlyList<string> names = null;
            int? defaultIndex = null;
            if (!string.IsNullOrWhiteSpace(model?.ModelPath))
                (names, defaultIndex) = await models.GetScenesAsync(
                    model.ModelPath,
                    cancellationToken
                );

            return SelectDetails(model, allowSprites, names, defaultIndex);
        }

        /// <summary>
        /// Applies the detail fallbacks for a model or a set of fighter sprites.
        /// </summary>
        /// <param name="model">The ship artwork definition.</param>
        /// <param name="allowSprites">Whether the ship can use fighter sprites.</param>
        /// <param name="names">The optional model's scene names in index order.</param>
        /// <param name="defaultIndex">The model's default scene index, if declared.</param>
        /// <returns>The chosen artwork in near-to-far order.</returns>
        internal static (int? SceneIndex, IReadOnlyList<string> Sprites)[] SelectDetails(
            ShipModel model,
            bool allowSprites,
            IReadOnlyList<string> names = null,
            int? defaultIndex = null
        )
        {
            if (names is { Count: 0 })
                throw new InvalidOperationException(
                    $"The ship model has no scenes: {model.ModelPath}"
                );
            if (model?.LODs is not { Count: > 0 } levels)
                return new (int?, IReadOnlyList<string>)[]
                {
                    (names == null ? null : defaultIndex ?? 0, null),
                };

            var result = new (int? SceneIndex, IReadOnlyList<string> Sprites)[levels.Count];
            float previous = float.PositiveInfinity;
            for (int index = 0; index < levels.Count; index++)
            {
                ShipModelLOD level = levels[index];
                if (
                    level == null
                    || index > 0
                        && (
                            !float.IsFinite(level.MaxScreenHeight)
                            || level.MaxScreenHeight <= 0
                            || level.MaxScreenHeight >= previous
                        )
                )
                    throw new InvalidDataException(
                        $"LOD {index} needs a positive maximum screen height below the preceding level."
                    );
                if (index > 0)
                    previous = level.MaxScreenHeight;
                if (names != null && !string.IsNullOrWhiteSpace(level.Scene))
                {
                    for (int scene = 0; scene < names.Count; scene++)
                    {
                        if (
                            !string.Equals(
                                names[scene],
                                level.Scene,
                                StringComparison.OrdinalIgnoreCase
                            )
                        )
                            continue;
                        result[index].SceneIndex = scene;
                        break;
                    }
                }
                if (result[index].SceneIndex == null)
                {
                    if (allowSprites && level.SpritePaths is { Count: > 0 })
                        result[index].Sprites = level.SpritePaths;
                    else if (names != null && string.IsNullOrWhiteSpace(level.Scene))
                        result[index].SceneIndex = defaultIndex ?? 0;
                    else
                        throw new InvalidDataException(
                            $"LOD {index} has no usable artwork in {model.ModelPath} (scene '{level.Scene}')."
                        );
                }
            }
            return result;
        }
    }
}
