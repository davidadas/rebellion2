using UnityEngine;

/// <summary>
/// Measures the rendered extent of a model hierarchy in world space.
/// </summary>
internal static class ModelRendererBounds
{
    /// <summary>
    /// Computes the combined world bounds of a model's renderers.
    /// </summary>
    /// <param name="model">The model to measure.</param>
    /// <param name="bounds">The combined world bounds when renderers exist.</param>
    /// <returns>True when the model has at least one renderer.</returns>
    internal static bool TryGetBounds(Transform model, out Bounds bounds)
    {
        Renderer[] renderers = model.GetComponentsInChildren<Renderer>();
        if (renderers.Length == 0)
        {
            bounds = default;
            return false;
        }

        bounds = renderers[0].bounds;
        for (int i = 1; i < renderers.Length; i++)
            bounds.Encapsulate(renderers[i].bounds);
        return true;
    }
}
