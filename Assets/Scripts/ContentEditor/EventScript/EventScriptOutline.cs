using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Xml;
using System.Xml.Linq;

/// <summary>
/// Produces a readable, indented outline of an authored event so editors can understand what an
/// event does at a glance without reading its XML.
/// </summary>
internal static class EventScriptOutline
{
    private const string _indentUnit = "  ";

    /// <summary>
    /// Describes an event from its serialized XML text, tolerating in-progress edits.
    /// </summary>
    /// <param name="xml">The event XML, which may be incomplete while being typed.</param>
    /// <returns>A readable outline, or a short notice when the XML cannot yet be parsed.</returns>
    internal static string DescribeXml(string xml)
    {
        if (string.IsNullOrWhiteSpace(xml))
            return "(empty event)";
        try
        {
            return Describe(XElement.Parse(xml));
        }
        catch (XmlException)
        {
            return "The outline will update once the XML is valid.";
        }
    }

    /// <summary>
    /// Describes one serialized event element as a multi-line outline.
    /// </summary>
    /// <param name="eventElement">The GameEvent element to describe.</param>
    /// <returns>A human-readable outline, or an explanatory line when the element is empty.</returns>
    internal static string Describe(XElement eventElement)
    {
        if (eventElement == null)
            return "(no event selected)";

        StringBuilder builder = new StringBuilder();
        string instanceId = ReadInstanceId(eventElement);
        string category = (string)eventElement.Attribute("Category");
        builder
            .Append("Event: ")
            .Append(string.IsNullOrEmpty(instanceId) ? "(unnamed)" : instanceId);
        if (!string.IsNullOrEmpty(category) && category != "None")
            builder.Append("  (").Append(category).Append(')');
        builder.Append('\n');

        builder.Append("Runs: ").Append(DescribeTiming(eventElement)).Append('\n');

        XElement conditionals = eventElement.Element("Conditionals");
        if (conditionals != null && conditionals.Elements().Any())
        {
            builder.Append("Only if:\n");
            AppendChildren(builder, conditionals, 1);
        }

        XElement actions = eventElement.Element("Actions");
        if (actions != null && actions.Elements().Any())
        {
            builder.Append("Then:\n");
            AppendChildren(builder, actions, 1);
        }

        return builder.ToString().TrimEnd('\n');
    }

    /// <summary>
    /// Reads the event identifier from either an attribute or a child element.
    /// </summary>
    /// <param name="eventElement">The GameEvent element.</param>
    /// <returns>The identifier, or an empty string when none is present.</returns>
    private static string ReadInstanceId(XElement eventElement)
    {
        return (string)eventElement.Attribute("InstanceID")
            ?? (string)eventElement.Element("InstanceID")
            ?? string.Empty;
    }

    /// <summary>
    /// Describes when the event runs from its schedule or triggers.
    /// </summary>
    /// <param name="eventElement">The GameEvent element.</param>
    /// <returns>A phrase describing the event's timing.</returns>
    private static string DescribeTiming(XElement eventElement)
    {
        XElement schedule = eventElement.Element("Schedule");
        if (schedule != null && schedule.Elements().Any())
            return DescribeSchedule(schedule.Elements().First());

        XElement triggers = eventElement.Element("Triggers");
        if (triggers != null && triggers.Elements().Any())
            return "when "
                + string.Join(
                    ", or ",
                    triggers.Elements().Select(trigger => DescribeInline(trigger))
                );

        return "not scheduled";
    }

    /// <summary>
    /// Describes a single schedule slot in plain language.
    /// </summary>
    /// <param name="slot">The schedule slot element.</param>
    /// <returns>A phrase describing the schedule.</returns>
    private static string DescribeSchedule(XElement slot)
    {
        switch (slot.Name.LocalName)
        {
            case "At":
                return $"once, at tick {(string)slot.Attribute("Tick")}";
            case "Every":
                return $"every {(string)slot.Attribute("Ticks")} ticks";
            case "RandomDelay":
                return $"once, a random {(string)slot.Attribute("MinimumTicks")}–{(string)slot.Attribute("MaximumTicks")} ticks after start";
            case "RandomInterval":
                return $"at random intervals of {(string)slot.Attribute("MinimumTicks")}–{(string)slot.Attribute("MaximumTicks")} ticks";
            case "After":
                return $"{(string)slot.Attribute("DelayTicks")} ticks after event {(string)slot.Attribute("EventInstanceID")}";
            case "AfterAll":
                return "after all of several events";
            case "AfterAny":
                return "after any of several events";
            default:
                return EventScriptNaming.Humanize(slot.Name.LocalName);
        }
    }

    /// <summary>
    /// Appends each child element of a container as an indented outline line.
    /// </summary>
    /// <param name="builder">The outline being built.</param>
    /// <param name="container">The element whose children are listed.</param>
    /// <param name="depth">The indentation depth.</param>
    private static void AppendChildren(StringBuilder builder, XElement container, int depth)
    {
        foreach (XElement child in container.Elements())
            AppendNode(builder, child, depth);
    }

    /// <summary>
    /// Appends one node and, when it nests further blocks, its indented children.
    /// </summary>
    /// <param name="builder">The outline being built.</param>
    /// <param name="node">The node element to describe.</param>
    /// <param name="depth">The indentation depth.</param>
    private static void AppendNode(StringBuilder builder, XElement node, int depth)
    {
        for (int level = 0; level < depth; level++)
            builder.Append(_indentUnit);
        builder.Append("• ").Append(DescribeInline(node)).Append('\n');

        foreach (XElement nested in NestedBlocks(node))
        {
            string label = nested.Name.LocalName;
            if (label == "Conditionals" || label == "Actions" || label == "Else" || label == "From")
            {
                for (int level = 0; level < depth + 1; level++)
                    builder.Append(_indentUnit);
                builder.Append(NestedLabel(label)).Append('\n');
                AppendChildren(builder, nested, depth + 2);
            }
            else
            {
                AppendNode(builder, nested, depth + 1);
            }
        }
    }

    /// <summary>
    /// Returns the child container elements that hold nested blocks for a node.
    /// </summary>
    /// <param name="node">The node element.</param>
    /// <returns>The nested container elements, in document order.</returns>
    private static IEnumerable<XElement> NestedBlocks(XElement node)
    {
        return node.Elements()
            .Where(child =>
                child.Name.LocalName == "Conditionals"
                || child.Name.LocalName == "Actions"
                || child.Name.LocalName == "Else"
                || IsLogicContainer(node)
            );
    }

    /// <summary>
    /// Determines whether a node is a boolean grouping that directly holds child conditionals.
    /// </summary>
    /// <param name="node">The node element.</param>
    /// <returns>True for And/Or/Not/Xor groupings.</returns>
    private static bool IsLogicContainer(XElement node)
    {
        switch (node.Name.LocalName)
        {
            case "Any":
            case "All":
            case "Not":
            case "Xor":
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// Produces a friendly heading for a nested container.
    /// </summary>
    /// <param name="label">The container element name.</param>
    /// <returns>A readable heading.</returns>
    private static string NestedLabel(string label)
    {
        switch (label)
        {
            case "Conditionals":
                return "if:";
            case "Actions":
                return "do:";
            case "Else":
                return "otherwise:";
            case "From":
                return "from:";
            default:
                return EventScriptNaming.Humanize(label) + ":";
        }
    }

    /// <summary>
    /// Describes a single node inline using its name and its scalar attributes.
    /// </summary>
    /// <param name="node">The node element.</param>
    /// <returns>A one-line description of the node.</returns>
    private static string DescribeInline(XElement node)
    {
        string name = EventScriptNaming.Humanize(node.Name.LocalName);
        List<string> parts = new List<string>();
        foreach (XAttribute attribute in node.Attributes())
            parts.Add(
                $"{EventScriptNaming.Humanize(attribute.Name.LocalName).ToLowerInvariant()}: {attribute.Value}"
            );

        XElement subject = node.Element("Subject");
        if (subject != null && !string.IsNullOrWhiteSpace(subject.Value))
            parts.Add($"“{subject.Value.Trim()}”");

        return parts.Count == 0 ? name : $"{name} ({string.Join(", ", parts)})";
    }
}
