using System;
using System.Linq;
using System.Xml.Linq;

/// <summary>
/// Creates and mutates the serialized elements behind an event so the editor can author correct
/// XML from palette choices without the author reading or writing any markup.
/// </summary>
internal static class EventScriptAuthoring
{
    /// <summary>
    /// Creates a new, empty element for a palette block.
    /// </summary>
    /// <param name="block">The palette block to instantiate.</param>
    /// <returns>A new element named for the block.</returns>
    internal static XElement CreateBlock(EventScriptBlock block)
    {
        if (block == null)
            throw new ArgumentNullException(nameof(block));
        return new XElement(block.ElementName);
    }

    /// <summary>
    /// Reads the current value of a scalar field from a node.
    /// </summary>
    /// <param name="node">The element holding the field.</param>
    /// <param name="field">The field to read.</param>
    /// <returns>The current value, or an empty string when unset.</returns>
    internal static string GetField(XElement node, EventScriptField field)
    {
        if (node == null || field == null)
            return string.Empty;
        if (field.IsAttribute)
            return (string)node.Attribute(field.SerializedName) ?? string.Empty;
        return node.Element(field.SerializedName)?.Value ?? string.Empty;
    }

    /// <summary>
    /// Sets or clears a scalar field value on a node.
    /// </summary>
    /// <param name="node">The element holding the field.</param>
    /// <param name="field">The scalar field to write.</param>
    /// <param name="value">The new value; a null or empty value clears the field.</param>
    internal static void SetField(XElement node, EventScriptField field, string value)
    {
        if (node == null || field == null)
            throw new ArgumentNullException(node == null ? nameof(node) : nameof(field));
        if (IsChildField(field))
            throw new InvalidOperationException(
                $"Field '{field.MemberName}' holds child blocks and cannot be set as a scalar value."
            );

        bool clear = string.IsNullOrEmpty(value);
        if (field.IsAttribute)
        {
            node.SetAttributeValue(field.SerializedName, clear ? null : value);
            return;
        }

        XElement child = node.Element(field.SerializedName);
        if (clear)
        {
            child?.Remove();
            return;
        }
        if (child == null)
        {
            child = new XElement(field.SerializedName);
            node.Add(child);
        }
        child.Value = value;
    }

    /// <summary>
    /// Appends a child block within a container field, creating the container when required.
    /// </summary>
    /// <param name="parent">The element that owns the container field.</param>
    /// <param name="containerField">The child-block field to add into.</param>
    /// <param name="itemBlock">The palette block to append.</param>
    /// <returns>The newly created child element.</returns>
    internal static XElement AddChild(
        XElement parent,
        EventScriptField containerField,
        EventScriptBlock itemBlock
    )
    {
        if (parent == null || containerField == null || itemBlock == null)
            throw new ArgumentNullException(
                parent == null ? nameof(parent)
                : containerField == null ? nameof(containerField)
                : nameof(itemBlock)
            );
        if (!IsChildField(containerField))
            throw new InvalidOperationException(
                $"Field '{containerField.MemberName}' does not hold child blocks."
            );

        XElement container = parent.Element(containerField.SerializedName);
        if (container == null)
        {
            container = new XElement(containerField.SerializedName);
            parent.Add(container);
        }

        XElement item = CreateBlock(itemBlock);
        container.Add(item);
        return item;
    }

    /// <summary>
    /// Removes a child block and prunes its container when it becomes empty.
    /// </summary>
    /// <param name="item">The child element to remove.</param>
    internal static void RemoveChild(XElement item)
    {
        if (item == null)
            return;
        XElement container = item.Parent;
        item.Remove();
        if (container != null && !container.Elements().Any())
            container.Remove();
    }

    /// <summary>
    /// Reorders a child block among its sibling blocks.
    /// </summary>
    /// <param name="item">The child element to move.</param>
    /// <param name="offset">The number of positions to move; negative moves earlier.</param>
    /// <returns>True when the element moved.</returns>
    internal static bool MoveChild(XElement item, int offset)
    {
        if (item == null || item.Parent == null || offset == 0)
            return false;

        XElement[] siblings = item.Parent.Elements().ToArray();
        int current = Array.IndexOf(siblings, item);
        int target = current + offset;
        if (target < 0 || target >= siblings.Length)
            return false;

        item.Remove();
        if (target == 0)
            siblings[0].AddBeforeSelf(item);
        else
            siblings[target > current ? target : target - 1].AddAfterSelf(item);
        return true;
    }

    /// <summary>
    /// Determines whether a field holds nested child blocks rather than a scalar value.
    /// </summary>
    /// <param name="field">The field to test.</param>
    /// <returns>True when the field holds child blocks.</returns>
    private static bool IsChildField(EventScriptField field)
    {
        switch (field.Kind)
        {
            case EventScriptFieldKind.ChildConditionals:
            case EventScriptFieldKind.ChildActions:
            case EventScriptFieldKind.ChildSelectors:
            case EventScriptFieldKind.ChildBindings:
            case EventScriptFieldKind.ChildObjects:
                return true;
            default:
                return false;
        }
    }
}
