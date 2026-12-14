using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Identifies generated controls so previews and game windows share the same draw-order settings.
/// </summary>
internal static class InterfaceLayerPrefabBuilder
{
    /// <summary>
    /// Records the authoritative identities and sibling order of the source hierarchy.
    /// </summary>
    /// <param name="parent">The parent of the controls to identify.</param>
    /// <param name="scope">The semantic surface or containing layer.</param>
    internal static void BindChildren(Transform parent, string scope)
    {
        Dictionary<string, int> occurrences = new(StringComparer.Ordinal);
        foreach (Transform child in parent)
        {
            if (child is not RectTransform)
                continue;
            occurrences.TryGetValue(child.name, out int index);
            occurrences[child.name] = index + 1;
            string key = scope + "/" + Uri.EscapeDataString(child.name);
            if (index != 0)
                key += "#" + index;
            if (!child.TryGetComponent(out InterfaceLayerBinding binding))
                child.gameObject.AddComponent<InterfaceLayerBinding>().Configure(key);
            BindChildren(child, key);
        }
    }
}
