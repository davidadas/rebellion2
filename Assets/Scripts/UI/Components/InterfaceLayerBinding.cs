using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// <summary>
/// Identifies a generated interface control and preserves its authored sibling order.
/// </summary>
public sealed class InterfaceLayerBinding : MonoBehaviour
{
    [SerializeField]
    private string id;

    [SerializeField]
    private int defaultOrder;

    public string ID => id;
    public int DefaultOrder => defaultOrder;
    public int? AppliedOrder { get; private set; }

    /// <summary>
    /// Captures a stable control identity and its authored position relative to its siblings.
    /// </summary>
    /// <param name="elementID">The generated identity shared by the editor and game.</param>
    public void Configure(string elementID)
    {
        id = elementID;
        defaultOrder = transform.GetSiblingIndex();
    }

    /// <summary>
    /// Orders the supplied surface's controls, keeping masks, layout groups and parents intact.
    /// </summary>
    /// <param name="root">The scene subtree or instantiated window to apply.</param>
    /// <param name="shared">Pack-wide overrides in authored order.</param>
    /// <param name="faction">Faction overrides, which take precedence for the same control.</param>
    /// <param name="restoreDefaults">Whether the preview is reusing a surface with previous overrides.</param>
    public static void Apply(
        GameObject root,
        IReadOnlyList<InterfaceLayer> shared,
        IReadOnlyList<InterfaceLayer> faction = null,
        bool restoreDefaults = false
    )
    {
        if (!restoreDefaults && shared is not { Count: > 0 } && faction is not { Count: > 0 })
            return;
        Dictionary<string, int> overrides = new(StringComparer.Ordinal);
        foreach (InterfaceLayer entry in shared ?? Array.Empty<InterfaceLayer>())
            if (!string.IsNullOrEmpty(entry?.ID))
                overrides[entry.ID] = entry.Order;
        foreach (InterfaceLayer entry in faction ?? Array.Empty<InterfaceLayer>())
            if (!string.IsNullOrEmpty(entry?.ID))
                overrides[entry.ID] = entry.Order;

        var groups = new HashSet<Transform>();
        foreach (
            InterfaceLayerBinding binding in root.GetComponentsInChildren<InterfaceLayerBinding>(
                true
            )
        )
        {
            int? next = overrides.TryGetValue(binding.ID, out int order) ? order : null;
            if (next == null && binding.AppliedOrder == null)
                continue;
            binding.AppliedOrder = next;
            if (binding.transform.parent != null)
                groups.Add(binding.transform.parent);
        }
        foreach (Transform parent in groups)
        {
            Transform[] desired = parent.Cast<Transform>().ToArray();
            var slots = desired
                .Select(
                    (child, index) =>
                        (Index: index, Binding: child.GetComponent<InterfaceLayerBinding>())
                )
                .Where(slot => slot.Binding != null)
                .ToArray();
            InterfaceLayerBinding[] ordered = slots
                .Select(slot => slot.Binding)
                .OrderBy(binding => binding.AppliedOrder ?? binding.DefaultOrder)
                .ThenBy(binding => binding.AppliedOrder.HasValue)
                .ThenBy(binding => binding.DefaultOrder)
                .ToArray();
            for (int index = 0; index < slots.Length; index++)
                desired[slots[index].Index] = ordered[index].transform;
            for (int index = 0; index < desired.Length; index++)
                if (desired[index].GetSiblingIndex() != index)
                    desired[index].SetSiblingIndex(index);
        }
    }
}
