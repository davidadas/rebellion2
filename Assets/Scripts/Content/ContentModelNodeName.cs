using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Preserves a glTF node's authored name when Unity needs a unique animation path.
/// </summary>
internal sealed class ContentModelNodeName : MonoBehaviour
{
    [SerializeField]
    private string authoredName;

    /// <summary>
    /// Renames only nodes that can't be addressed uniquely by Unity animation curves.
    /// </summary>
    /// <param name="parent">The root of the hierarchy to normalize.</param>
    internal static void MakeAnimationPathsUnique(Transform parent)
    {
        if (parent.childCount == 0)
            return;
        HashSet<string> reserved = new(StringComparer.Ordinal);
        foreach (Transform child in parent)
            reserved.Add(child.name);

        HashSet<string> used = new(StringComparer.Ordinal);
        foreach (Transform child in parent)
        {
            string name = child.name;
            if (name.Contains('/') || !used.Add(name))
            {
                child.gameObject.AddComponent<ContentModelNodeName>().authoredName = name;
                string stem = name.Replace('/', '_');
                string candidate = stem;
                for (int suffix = 2; !reserved.Add(candidate); suffix++)
                    candidate = $"{stem}_{suffix}";
                child.name = candidate;
            }
            MakeAnimationPathsUnique(child);
        }
    }

    /// <summary>
    /// Returns the name stored in the source GLB.
    /// </summary>
    /// <param name="node">The model node.</param>
    /// <returns>The name before animation paths were normalized.</returns>
    internal static string GetAuthoredName(Transform node) =>
        node.TryGetComponent(out ContentModelNodeName alias) ? alias.authoredName : node.name;

    /// <summary>
    /// Resolves an authored path that includes an imported node alias.
    /// </summary>
    /// <param name="parent">The current model node.</param>
    /// <param name="path">The remaining authored path.</param>
    /// <returns>The matching transform, if present.</returns>
    internal static Transform FindAuthoredPath(Transform parent, string path)
    {
        foreach (Transform child in parent)
        {
            string name = GetAuthoredName(child);
            if (path == name)
                return child;
            if (
                path.Length > name.Length
                && path[name.Length] == '/'
                && path.StartsWith(name, StringComparison.Ordinal)
                && FindAuthoredPath(child, path[(name.Length + 1)..]) is { } match
            )
                return match;
        }
        return null;
    }
}
