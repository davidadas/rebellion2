using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;
using Rebellion.Content;
using Rebellion.Game;
using Rebellion.Game.Messages;
using Rebellion.Game.Missions;
using Rebellion.Game.ShipComponents;
using Rebellion.Game.Units;
using Rebellion.Util.Serialization;

/// <summary>
/// Composes explicit setting overrides while preserving legacy whole-document replacements.
/// Identified records merge by identity; ordered and unidentified collections replace as a unit.
/// </summary>
public static class ContentXmlOverrides
{
    private const string _inherit = "Inherit";
    private const string _remove = "Remove";
    private const string _removeAttributes = "RemoveAttributes";

    /// <summary>
    /// Reads the content layers in base-to-override order.
    /// </summary>
    /// <param name="resolver">The content path owner.</param>
    /// <param name="address">The logical XML address.</param>
    /// <param name="defaults">Optional application defaults beneath pack-owned rules.</param>
    /// <returns>The resolved XML, without authoring directives.</returns>
    public static string Load(ContentFileResolver resolver, string address, string defaults = null)
    {
        IReadOnlyList<string> layers = resolver.ResolveFileLayers(address);
        if (layers.Count == 0)
            throw new FileNotFoundException("Content document not found: " + address);
        string result = defaults;
        List<string> overlays = new List<string>();
        foreach (string path in layers.Reverse())
        {
            string authored = File.ReadAllText(path);
            if (IsOverlay(authored))
                overlays.Add(authored);
            else
            {
                result = defaults == null ? authored : MergeRules(defaults, authored);
                break;
            }
        }
        foreach (string overlay in overlays.AsEnumerable().Reverse())
            result = Merge(result, overlay);
        return result ?? throw new FileNotFoundException("Content document not found: " + address);
    }

    /// <summary>
    /// Checks whether a document explicitly requests setting inheritance.
    /// </summary>
    /// <param name="text">The authored XML.</param>
    /// <returns>True for an explicit setting overlay.</returns>
    public static bool IsOverlay(string text) =>
        text != null && (bool?)XElement.Parse(text).Attribute(_inherit) == true;

    /// <summary>
    /// Finds settings addressed by two sparse overlays to the same document.
    /// </summary>
    /// <param name="earlier">The lower-priority authored overlay.</param>
    /// <param name="later">The higher-priority authored overlay.</param>
    /// <returns>The affected setting paths and higher-priority scalar values, when present.</returns>
    internal static IEnumerable<(string Path, string Value)> GetOverlappingSettings(
        string earlier,
        string later
    )
    {
        string[] lower = GetEdits(XElement.Parse(earlier), string.Empty)
            .Select(edit => edit.Path)
            .ToArray();
        foreach (var edit in GetEdits(XElement.Parse(later), string.Empty))
            if (
                lower.Any(path =>
                    path == edit.Path
                    || path.StartsWith(edit.Path + "/", StringComparison.Ordinal)
                    || edit.Path.StartsWith(path + "/", StringComparison.Ordinal)
                )
            )
                yield return edit;
    }

    /// <summary>
    /// Resolves either legacy sparse rules or explicit setting directives over their defaults.
    /// </summary>
    /// <param name="defaults">The applicable resolved rules defaults.</param>
    /// <param name="authored">The authored rules layer.</param>
    /// <returns>The resolved rules without authoring directives.</returns>
    public static string MergeRules(string defaults, string authored)
    {
        if (IsOverlay(authored))
            return Merge(defaults, authored);
        XmlDocument baseline = new XmlDocument();
        baseline.LoadXml(defaults);
        XmlDocument overlay = new XmlDocument();
        overlay.LoadXml(authored);
        XmlDocument rules = new GameSerializer(typeof(GameConfig)).Compose(baseline, overlay);

        // Legacy packs replace whole curves, including an explicitly empty one.
        // Packs predating Death Star Sabotage share the resolved sabotage curve.
        XmlElement mission = overlay.DocumentElement["ProbabilityTables"]?["Mission"];
        if (
            mission != null
            && rules.DocumentElement["ProbabilityTables"]?["Mission"] is { } resolved
            && resolved[MissionTypeIDs.DeathStarSabotage] is { } station
        )
        {
            if (mission[MissionTypeIDs.DeathStarSabotage] is { } curve)
                station.InnerXml = curve.InnerXml;
            else if (mission[MissionTypeIDs.Sabotage] != null)
                station.InnerXml = resolved[MissionTypeIDs.Sabotage].InnerXml;
        }

        return rules.OuterXml;
    }

    /// <summary>
    /// Applies one sparse document over its resolved base.
    /// </summary>
    /// <param name="defaults">The inherited XML.</param>
    /// <param name="overlay">The authored setting overlay.</param>
    /// <returns>The composed XML.</returns>
    public static string Merge(string defaults, string overlay)
    {
        if (defaults == null)
            throw new InvalidDataException("A setting override requires an inherited document.");
        XElement target = XElement.Parse(defaults);
        XElement source = XElement.Parse(overlay);
        if (target.Name != source.Name)
            throw new InvalidDataException("A setting override must keep its inherited root name.");
        ValidateShipOverrides(target);
        if (IsEmpty(overlay))
            return defaults;
        ValidateShipOverrides(source);
        MergeElement(target, source);
        // A new branch is copied intact when the parent has no matching defaults.
        MissionSettings(target)
            ?.Elements()
            .Where(ReplacesMissionTable)
            .Attributes(_inherit)
            .Remove();
        target
            .Descendants()
            .Where(element =>
                (
                    (bool?)element.Attribute(_inherit) == true
                    || (bool?)element.Attribute(_remove) == true
                ) && KeepsEquipmentInsertionOrder(ElementType(element.Parent))
            )
            .Remove();
        return target.ToString();
    }

    /// <summary>
    /// Rejects ambiguous ship selectors before inheritance can conceal them.
    /// </summary>
    /// <param name="source">The authored overlay.</param>
    private static void ValidateShipOverrides(XElement source)
    {
        foreach (
            XElement ship in source
                .DescendantsAndSelf()
                .Where(element =>
                    element.Name.LocalName is nameof(CapitalShip) or nameof(Starfighter)
                )
        )
        {
            if (ship.Element("Components") is not { } components)
                continue;
            HashSet<string> partsByID = new(StringComparer.Ordinal);
            HashSet<(XElement Owner, XName Kind)> unnamed = new();
            HashSet<(XElement Mount, string ID)> banks = new();
            HashSet<(XElement Owner, string Name)> routes = new();
            foreach (XElement part in components.Descendants())
            {
                string selector = IdentityMemberName(part);
                if (selector == null)
                    continue;
                string id = Identity(part);
                bool valid = selector switch
                {
                    nameof(ShipComponent.ComponentID) => string.IsNullOrWhiteSpace(id)
                        ? !ShipComponent.RequiresComponentID(ElementType(part))
                            && unnamed.Add((part.Parent, part.Name))
                        : partsByID.Add(id),
                    nameof(WeaponBank.BankID) => !string.IsNullOrWhiteSpace(id)
                        && banks.Add((part.Parent.Parent, id)),
                    nameof(FlightPath.Name) when part.Name == nameof(FlightPath) => (
                        id == null || !string.IsNullOrWhiteSpace(id)
                    ) && routes.Add((part.Parent, id)),
                    _ => true,
                };
                if (!valid)
                    throw new InvalidDataException(
                        $"Ship '{Identity(ship)}' has an empty or repeated {selector} '{id}' on {part.Name}."
                    );
            }
        }
    }

    /// <summary>
    /// Creates an empty overlay without copying inherited settings.
    /// </summary>
    /// <param name="defaults">The inherited XML.</param>
    /// <returns>The empty authored overlay.</returns>
    public static string Create(string defaults) =>
        new XElement(XElement.Parse(defaults).Name, new XAttribute(_inherit, true)).ToString();

    /// <summary>
    /// Records edits without materializing inherited values into the authored layer.
    /// </summary>
    /// <param name="defaults">The resolved inherited XML.</param>
    /// <param name="effective">The edited displayed XML.</param>
    /// <param name="previous">The preceding authored layer, including explicitly pinned values.</param>
    /// <returns>The sparse authored XML.</returns>
    public static string Update(string defaults, string effective, string previous)
    {
        XElement baseline = XElement.Parse(defaults);
        XElement edited = XElement.Parse(effective);
        XElement authored = previous == null ? null : XElement.Parse(previous);
        if (
            IsAtomicCollection(baseline)
            || baseline.Name.LocalName == "MessageDefinitions" && IsAtomicCollection(edited)
        )
            return XNode.DeepEquals(baseline, edited) && (previous == null || IsEmpty(previous))
                ? Create(defaults)
                : edited.ToString();

        PreserveMissionTables(authored, edited);
        XElement result = Difference(baseline, edited, authored) ?? new XElement(baseline.Name);
        result.SetAttributeValue(_inherit, true);
        if (baseline.Name.LocalName == "MessageDefinitions")
        {
            AddInsertionAnchors(baseline, edited, result);
            XElement merged = XElement.Parse(Merge(defaults, result.ToString()));
            if (
                !merged
                    .Elements()
                    .Select(Identity)
                    .SequenceEqual(edited.Elements().Select(Identity))
            )
                return edited.ToString();
        }
        return result.ToString();
    }

    /// <summary>
    /// Keeps sparse rules in their existing format when it can represent the edited settings.
    /// </summary>
    /// <param name="applicationDefaults">The defaults used by legacy rules.</param>
    /// <param name="inherited">The resolved rules beneath the working document.</param>
    /// <param name="effective">The edited settings displayed by the editor.</param>
    /// <param name="previous">The preceding authored rules.</param>
    /// <returns>The sparse rules that reproduce the edited settings.</returns>
    public static string UpdateLegacyRules(
        string applicationDefaults,
        string inherited,
        string effective,
        string previous
    )
    {
        // Compare against what the author opened. Keys absent from a legacy replacement
        // table were never inherited, so they must not become per-key deletions on save.
        string original =
            previous == null ? applicationDefaults : MergeRules(applicationDefaults, previous);
        XElement edited = XElement.Parse(effective);
        XElement legacy =
            Difference(
                XElement.Parse(original),
                edited,
                previous == null ? null : XElement.Parse(previous)
            ) ?? new XElement(edited.Name);

        string authored = legacy.ToString();
        if (
            !legacy
                .DescendantsAndSelf()
                .Attributes()
                .Any(attribute => attribute.Name == _remove || attribute.Name == _removeAttributes)
            && XNode.DeepEquals(XElement.Parse(MergeRules(applicationDefaults, authored)), edited)
        )
            return authored;

        return Update(inherited, effective, previous);
    }

    /// <summary>
    /// Checks whether an overlay contains any authored values or record removals.
    /// </summary>
    /// <param name="text">The authored XML.</param>
    /// <returns>True when only the inheritance directive remains.</returns>
    public static bool IsEmpty(string text)
    {
        XElement root = XElement.Parse(text);
        return !root.Elements().Any()
            && !root.Attributes().Any(attribute => attribute.Name != _inherit)
            && string.IsNullOrWhiteSpace(root.Value);
    }

    /// <summary>
    /// Checks whether a setting can inherit independently without removing a record selector.
    /// </summary>
    /// <param name="element">The displayed member.</param>
    /// <param name="attribute">The edited attribute, when present.</param>
    /// <param name="container">The owner of an absent optional member.</param>
    /// <param name="authoredRoot">The overlay defining any explicitly replaced collections.</param>
    /// <returns>True for non-selector settings outside the contents of an atomic collection.</returns>
    public static bool CanResetSetting(
        XElement element,
        XName attribute = null,
        XElement container = null,
        XElement authoredRoot = null
    )
    {
        if (IsSelector(element, attribute, container))
            return false;
        bool missing = element.Parent == null && container != null;
        if ((missing ? container.AncestorsAndSelf() : element.Ancestors()).Any(IsAtomicCollection))
            return false;

        XElement authored = FindEquivalent(missing ? container : element, authoredRoot);
        return (missing ? authored?.AncestorsAndSelf() : authored?.Ancestors())?.Any(
                IsAtomicCollection
            ) != true;
    }

    /// <summary>
    /// Locates an effective member in another version of the same document.
    /// </summary>
    /// <param name="source">The displayed member.</param>
    /// <param name="root">The alternate document root.</param>
    /// <returns>The matching member, or null when that layer omits it.</returns>
    public static XElement FindEquivalent(XElement source, XElement root)
    {
        if (source == null || root == null)
            return null;
        XElement[] path = source.AncestorsAndSelf().Reverse().ToArray();
        if (path[0].Name != root.Name)
            return null;

        XElement current = root;
        for (int index = 1; index < path.Length && current != null; index++)
            current = FindChild(current, path[index]);
        return current;
    }

    /// <summary>
    /// Checks whether an authored layer owns a displayed scalar or collection.
    /// </summary>
    /// <param name="text">The authored overlay.</param>
    /// <param name="element">The displayed member.</param>
    /// <param name="attribute">The edited attribute name, when applicable.</param>
    /// <returns>True when the value is explicitly authored.</returns>
    public static bool IsOverridden(string text, XElement element, XName attribute = null) =>
        IsOverridden(XElement.Parse(text), element, attribute);

    /// <summary>
    /// Checks ownership using an already parsed authored layer.
    /// </summary>
    /// <param name="root">The authored layer root.</param>
    /// <param name="element">The displayed member.</param>
    /// <param name="attribute">The edited attribute name, when applicable.</param>
    /// <returns>True when the member is explicitly authored.</returns>
    public static bool IsOverridden(XElement root, XElement element, XName attribute = null)
    {
        XElement value = FindEquivalent(element, root);
        return !IsSelector(element, attribute)
            && value != null
            && !(IsInheritedEquipment(value) && HasOnlyIdentity(value))
            && (
                attribute == null
                || value.Attribute(attribute) != null
                || RemovedAttributes(value).Contains(attribute)
            );
    }

    /// <summary>
    /// Removes one authored setting and prunes empty override branches.
    /// </summary>
    /// <param name="text">The authored overlay.</param>
    /// <param name="element">The displayed member being reset.</param>
    /// <param name="attribute">The edited attribute name, when applicable.</param>
    /// <returns>The resulting authored overlay.</returns>
    public static string Reset(string text, XElement element, XName attribute = null)
    {
        if (IsSelector(element, attribute))
            throw new InvalidOperationException("Record selectors cannot be reset independently.");
        XElement root = XElement.Parse(text);
        XElement target = FindEquivalent(element, root);
        if (target == null)
            return text;
        XElement parent = target.Parent;
        if (attribute == null)
        {
            if (IsInheritedEquipment(target))
            {
                XElement anchor = IdentityElement(target);
                anchor.SetAttributeValue(_inherit, true);
                target.ReplaceWith(anchor);
            }
            else
                target.Remove();
        }
        else
        {
            target.Attribute(attribute)?.Remove();
            XName[] remaining = RemovedAttributes(target)
                .Where(name => name != attribute)
                .ToArray();
            target.SetAttributeValue(
                _removeAttributes,
                remaining.Length == 0
                    ? null
                    : string.Join(" ", remaining.Select(name => name.ToString()))
            );
            parent = target;
        }
        while (
            parent != null
            && parent != root
            && HasOnlyIdentity(parent)
            && !IsInheritedEquipment(parent)
        )
        {
            XElement next = parent.Parent;
            parent.Remove();
            parent = next;
        }
        return root.ToString();
    }

    /// <summary>
    /// Applies one branch using presence rather than deserialized default values.
    /// </summary>
    /// <param name="target">The inherited branch to update.</param>
    /// <param name="source">The explicit authored branch.</param>
    private static void MergeElement(XElement target, XElement source)
    {
        Type type = ElementType(target);
        if (target.Name != source.Name && target.Parent != null)
        {
            Type owner = ElementType(target.Parent);
            if (
                SerializationMetadata.GetSingleItemCollectionName(owner, target.Name.LocalName)
                    != null
                || SerializationMetadata.GetSingleItemCollectionName(owner, source.Name.LocalName)
                    != null
            )
                target.Name = source.Name;
        }
        if (typeof(CombatEffect).IsAssignableFrom(type))
            RemoveInheritedAlternative(
                target,
                source,
                nameof(CombatEffect.ModelPath),
                nameof(CombatEffect.FramePaths)
            );
        else if (type == typeof(WeaponBank))
            RemoveInheritedAlternative(
                target,
                source,
                nameof(WeaponBank.ShotsPerVolley),
                nameof(WeaponBank.FiringSequence)
            );

        foreach (XName name in RemovedAttributes(source))
            target.Attribute(name)?.Remove();
        foreach (XAttribute attribute in source.Attributes().Where(IsValueAttribute))
        {
            string member = SerializationMetadata.GetMemberIdentity(type, attribute.Name.LocalName);
            if (member != null)
            {
                foreach (
                    XElement child in target
                        .Elements()
                        .Where(child =>
                            SerializationMetadata.GetMemberIdentity(type, child.Name.LocalName)
                            == member
                        )
                        .ToArray()
                )
                    child.Remove();
                foreach (
                    XAttribute existing in target
                        .Attributes()
                        .Where(existing =>
                            existing.Name != attribute.Name
                            && SerializationMetadata.GetMemberIdentity(
                                type,
                                existing.Name.LocalName
                            ) == member
                        )
                        .ToArray()
                )
                    existing.Remove();
            }
            target.SetAttributeValue(attribute.Name, attribute.Value);
        }
        if (!source.HasElements && (!target.HasElements || IsDeathStarCurve(target)))
        {
            target.ReplaceNodes(source.Nodes().Select(CloneNode));
            return;
        }
        bool keepsEquipmentOrder = KeepsEquipmentInsertionOrder(type);
        if (
            keepsEquipmentOrder && (bool?)source.Attribute(_inherit) == false
            || ReplacesMissionTable(source)
            || IsAtomicCollection(target)
            || target.Name.LocalName == "MessageDefinitions" && IsAtomicCollection(source)
        )
        {
            target.ReplaceNodes(source.Nodes().Select(CloneNode));
            return;
        }
        foreach (XElement child in source.Elements())
        {
            string member = SerializationMetadata.GetMemberIdentity(type, child.Name.LocalName);
            if (member != null)
                foreach (
                    XAttribute attribute in target
                        .Attributes()
                        .Where(attribute =>
                            SerializationMetadata.GetMemberIdentity(type, attribute.Name.LocalName)
                            == member
                        )
                        .ToArray()
                )
                    attribute.Remove();
            XElement existing = FindChild(target, child);
            if ((bool?)child.Attribute(_remove) == true)
            {
                existing?.Remove();
                continue;
            }
            if (existing == null)
            {
                bool isMessage = target.Name.LocalName == "MessageDefinitions";
                if (isMessage && Identity(child) != null && HasOnlyIdentity(child))
                    continue;
                if (IsInheritedEquipment(child))
                    continue;
                InsertChild(
                    target,
                    child,
                    new XElement(child),
                    keepsEquipmentOrder || isMessage && Identity(child) != null
                );
            }
            else
                MergeElement(existing, child);
        }
    }

    /// <summary>
    /// Inserts an authored child before the next retained sibling when order matters.
    /// </summary>
    /// <param name="target">The receiving element.</param>
    /// <param name="source">The authored child and its sibling order.</param>
    /// <param name="child">The new or relocated child.</param>
    /// <param name="ordered">Whether the collection preserves authored order.</param>
    private static void InsertChild(XElement target, XElement source, XElement child, bool ordered)
    {
        XElement following = ordered
            ? source
                .ElementsAfterSelf()
                .Where(next => (bool?)next.Attribute(_remove) != true)
                .Select(next => FindChild(target, next))
                .FirstOrDefault(next => next != null)
            : null;
        if (following == null)
            target.Add(child);
        else
            following.AddBeforeSelf(child);
    }

    /// <summary>
    /// Drops an inherited setting when an override supplies its alternative.
    /// </summary>
    /// <param name="target">The inherited object.</param>
    /// <param name="source">The authored override.</param>
    /// <param name="first">The first alternative member.</param>
    /// <param name="second">The second alternative member.</param>
    private static void RemoveInheritedAlternative(
        XElement target,
        XElement source,
        string first,
        string second
    )
    {
        bool hasFirst = HasAuthoredMember(source, first);
        bool hasSecond = HasAuthoredMember(source, second);
        if (hasFirst && !hasSecond)
            target.Element(second)?.Remove();
        else if (hasSecond && !hasFirst)
            target.Element(first)?.Remove();
    }

    /// <summary>
    /// Checks for an explicitly supplied element that is available after overlay removals.
    /// </summary>
    /// <param name="source">The authored XML branch.</param>
    /// <param name="member">The element name.</param>
    /// <returns>Whether the overlay supplies the member.</returns>
    private static bool HasAuthoredMember(XElement source, string member) =>
        source.Element(member) is { } child && (bool?)child.Attribute(_remove) != true;

    /// <summary>
    /// Gets the mission settings in a game rules document.
    /// </summary>
    /// <param name="rules">The game rules or another content document.</param>
    /// <returns>The mission settings, if present.</returns>
    private static XElement MissionSettings(XElement rules) =>
        rules?.Name == nameof(GameConfig)
            ? rules.Element("ProbabilityTables")?.Element("Mission")
            : null;

    /// <summary>
    /// Keeps whole tables when the editor needs a per-score overlay for a different mission.
    /// </summary>
    /// <param name="previous">The preceding authored layer.</param>
    /// <param name="edited">The working copy of the displayed rules.</param>
    private static void PreserveMissionTables(XElement previous, XElement edited)
    {
        if (
            MissionSettings(previous) is not { } prior
            || MissionSettings(edited) is not { } current
        )
            return;

        bool legacy = (bool?)previous.Attribute(_inherit) != true;
        foreach (XElement table in current.Elements())
        {
            XElement original = prior.Element(table.Name);
            if (legacy && table.Name == MissionTypeIDs.DeathStarSabotage)
                original ??= prior.Element(MissionTypeIDs.Sabotage);
            if (
                original != null
                && (legacy || (bool?)original.Attribute(_inherit) == false)
                && ElementType(table) == typeof(Dictionary<int, int>)
            )
                table.SetAttributeValue(_inherit, false);
        }
    }

    /// <summary>
    /// Identifies an entire mission probability table retained in a sparse overlay.
    /// </summary>
    /// <param name="table">The authored setting.</param>
    /// <returns>True when the table explicitly opts out of per-score inheritance.</returns>
    private static bool ReplacesMissionTable(XElement table) =>
        (bool?)table.Attribute(_inherit) == false
        && table.Parent != null
        && ElementType(table.Parent) == typeof(GameConfig.MissionProbabilityTablesConfig)
        && ElementType(table) == typeof(Dictionary<int, int>);

    /// <summary>
    /// An empty Death Star curve explicitly selects the default probability, even if a
    /// parent pack adds new scores later.
    /// </summary>
    /// <param name="element">The rule being merged or saved.</param>
    /// <returns>Whether the rule is the dedicated Death Star sabotage table.</returns>
    private static bool IsDeathStarCurve(XElement element) =>
        element.Name == MissionTypeIDs.DeathStarSabotage
        && element.Parent != null
        && ElementType(element.Parent) == typeof(GameConfig.MissionProbabilityTablesConfig);

    /// <summary>
    /// Builds the authored differences while retaining previously explicit settings.
    /// </summary>
    /// <param name="baseline">The inherited branch.</param>
    /// <param name="edited">The displayed edited branch.</param>
    /// <param name="previous">The preceding authored branch.</param>
    /// <returns>The authored branch, or null for an entirely inherited branch.</returns>
    private static XElement Difference(XElement baseline, XElement edited, XElement previous)
    {
        if (edited == null)
        {
            XElement removed = IdentityElement(baseline);
            removed.SetAttributeValue(_remove, true);
            return removed;
        }

        if (baseline == null || ReplacesMissionTable(edited))
            return new XElement(edited);

        if (!edited.HasElements && IsDeathStarCurve(edited))
        {
            // Keep an existing set of individual deletions sparse. Clearing the last
            // visible score instead selects the default chance for the entire curve.
            if (
                previous is { HasElements: true }
                && previous.Elements().All(entry => (bool?)entry.Attribute(_remove) == true)
                && baseline.Elements().All(entry => FindChild(previous, entry) != null)
            )
                return new XElement(previous);
            if (baseline.HasElements || previous != null)
                return new XElement(edited);
        }

        bool inheritedHardpoint = edited.Name == nameof(Hardpoint) && Identity(edited) != null;
        Type type = ElementType(edited);
        bool isEquipmentCollection = KeepsEquipmentInsertionOrder(type);
        bool replaceEquipmentCollection =
            isEquipmentCollection
            && (
                (bool?)previous?.Attribute(_inherit) == false
                || !KeepsEquipmentOrder(baseline, edited)
            );
        if (
            IsAtomicCollection(baseline)
            || replaceEquipmentCollection
            || !inheritedHardpoint && !baseline.HasElements && !edited.HasElements
        )
        {
            if (XNode.DeepEquals(baseline, edited) && previous == null)
                return null;
            XElement replacement = new(edited);
            if (isEquipmentCollection)
            {
                replacement.SetAttributeValue(_inherit, false);
                return replacement;
            }
            return WithElementRemovals(
                edited,
                previous,
                WithAttributeRemovals(baseline, edited, previous, replacement)
            );
        }

        XElement result = IdentityElement(edited);
        foreach (XAttribute attribute in edited.Attributes().Where(IsValueAttribute))
            if (
                attribute.Value != (string)baseline.Attribute(attribute.Name)
                || previous?.Attribute(attribute.Name) != null
            )
                result.SetAttributeValue(attribute.Name, attribute.Value);
        foreach (XElement child in edited.Elements())
        {
            if (IsIdentity(child))
                continue;
            XElement difference = Difference(
                FindChild(baseline, child),
                child,
                previous == null ? null : FindChild(previous, child)
            );
            if (difference != null)
                result.Add(difference);
        }
        foreach (XElement child in baseline.Elements())
            if (FindChild(edited, child) == null)
                result.Add(Difference(child, null, null));
        WithAttributeRemovals(baseline, edited, previous, result);
        WithElementRemovals(edited, previous, result);
        if (KeepsEquipmentInsertionOrder(type))
            AddInsertionAnchors(baseline, edited, result, inheritAnchors: true);
        if (HasOnlyIdentity(result, IdentityName(edited)))
            return null;
        if (inheritedHardpoint)
            result.SetAttributeValue(_inherit, true);
        return result;
    }

    /// <summary>
    /// Checks whether keyed edits can express the requested equipment order.
    /// </summary>
    /// <param name="baseline">The inherited equipment.</param>
    /// <param name="edited">The equipment in its requested order.</param>
    /// <returns>True when a sparse edit can preserve the order.</returns>
    private static bool KeepsEquipmentOrder(XElement baseline, XElement edited) =>
        baseline
            .Elements()
            .Where(part => FindChild(edited, part) != null)
            .Select(part => (part.Name, Identity(part)))
            .SequenceEqual(
                edited
                    .Elements()
                    .Where(part => FindChild(baseline, part) != null)
                    .Select(part => (part.Name, Identity(part)))
            );

    /// <summary>
    /// Identifies equipment lists that can reference inherited neighbors for insertions.
    /// </summary>
    /// <param name="type">The declared XML value type.</param>
    /// <returns>True for components, hardpoints, and weapon banks.</returns>
    private static bool KeepsEquipmentInsertionOrder(Type type) =>
        type == typeof(ShipComponentCollection)
        || type == typeof(List<Hardpoint>)
        || type == typeof(List<WeaponBank>);

    /// <summary>
    /// Retains explicit deletions when a base update also omits the removed member.
    /// </summary>
    /// <param name="edited">The displayed branch after editing.</param>
    /// <param name="previous">The preceding authored branch.</param>
    /// <param name="result">The sparse branch being produced.</param>
    /// <returns>The branch including still-authored deletions.</returns>
    private static XElement WithElementRemovals(XElement edited, XElement previous, XElement result)
    {
        if (previous != null)
            foreach (
                XElement removal in previous
                    .Elements()
                    .Where(child => (bool?)child.Attribute(_remove) == true)
            )
                if (FindChild(edited, removal) == null && FindChild(result, removal) == null)
                    result.Add(new XElement(removal));
        return result;
    }

    /// <summary>
    /// Preserves explicit attribute deletion separately from inheritance.
    /// </summary>
    /// <param name="baseline">The inherited attributes.</param>
    /// <param name="edited">The displayed edited element.</param>
    /// <param name="previous">The preceding authored element.</param>
    /// <param name="result">The sparse element being produced.</param>
    /// <returns>The element including explicit attribute removals.</returns>
    private static XElement WithAttributeRemovals(
        XElement baseline,
        XElement edited,
        XElement previous,
        XElement result
    )
    {
        XName[] removed = baseline
            .Attributes()
            .Where(IsValueAttribute)
            .Select(attribute => attribute.Name)
            .Concat(previous == null ? Enumerable.Empty<XName>() : RemovedAttributes(previous))
            .Where(name => edited.Attribute(name) == null)
            .Distinct()
            .ToArray();
        result.SetAttributeValue(
            _removeAttributes,
            removed.Length == 0 ? null : string.Join(" ", removed.Select(name => name.ToString()))
        );
        return result;
    }

    /// <summary>
    /// Reads the names of attributes explicitly removed by one overlay.
    /// </summary>
    /// <param name="element">The authored element.</param>
    /// <returns>The removed attribute names.</returns>
    private static IEnumerable<XName> RemovedAttributes(XElement element) =>
        ((string)element.Attribute(_removeAttributes) ?? string.Empty)
            .Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(XName.Get);

    /// <summary>
    /// Matches identified collection records or singleton object members.
    /// </summary>
    /// <param name="parent">The branch to search.</param>
    /// <param name="source">The requested member or record.</param>
    /// <returns>The matching child, or null.</returns>
    private static XElement FindChild(XElement parent, XElement source)
    {
        string key = Identity(source);
        bool isComponent = IdentityMemberName(source) == nameof(ShipComponent.ComponentID);
        Type type = ElementType(parent);
        string member = SerializationMetadata.GetMemberIdentity(type, source.Name.LocalName);
        IEnumerable<XElement> candidates = parent
            .Elements()
            .Where(child =>
                child.Name == source.Name
                || member != null
                    && SerializationMetadata.GetMemberIdentity(type, child.Name.LocalName) == member
            );
        if (key != null && (!isComponent || !string.IsNullOrWhiteSpace(key)))
            return candidates.SingleOrDefault(child => Identity(child) == key);
        if (isComponent)
            return candidates.SingleOrDefault(child => string.IsNullOrWhiteSpace(Identity(child)));
        int index = source.ElementsBeforeSelf(source.Name).Count();
        return candidates.ElementAtOrDefault(index);
    }

    /// <summary>
    /// Retains insertion positions by referencing the next inherited record.
    /// </summary>
    /// <param name="baseline">The inherited collection.</param>
    /// <param name="edited">The records in the author's requested order.</param>
    /// <param name="result">The sparse settings and removals being saved.</param>
    /// <param name="inheritAnchors">Whether the reference explicitly requires an inherited record.</param>
    private static void AddInsertionAnchors(
        XElement baseline,
        XElement edited,
        XElement result,
        bool inheritAnchors = false
    )
    {
        HashSet<(XName Name, string ID)> anchors = edited
            .Elements()
            .Where(record => FindChild(baseline, record) == null)
            .Select(record =>
                record.ElementsAfterSelf().FirstOrDefault(next => FindChild(baseline, next) != null)
            )
            .Where(record => record != null)
            .Select(record => (record.Name, Identity(record)))
            .ToHashSet();
        if (anchors.Count == 0)
            return;
        Dictionary<(XName Name, string ID), XElement> changes = result
            .Elements()
            .ToDictionary(record => (record.Name, Identity(record)));
        List<XElement> ordered = new();
        foreach (XElement record in edited.Elements())
        {
            var key = (record.Name, Identity(record));
            bool anchor = anchors.Contains(key);
            bool changed = changes.Remove(key, out XElement change);
            if (!changed && !anchor)
                continue;
            XElement entry = changed ? new XElement(change) : IdentityElement(record);
            if (anchor && inheritAnchors)
                entry.SetAttributeValue(_inherit, true);
            ordered.Add(entry);
        }
        ordered.AddRange(changes.Values.Select(record => new XElement(record)));
        result.ReplaceNodes(ordered);
    }

    /// <summary>
    /// Checks whether an equipment entry refers to an existing part for insertion order.
    /// </summary>
    /// <param name="element">The authored entry.</param>
    /// <returns>Whether the entry references an inherited part.</returns>
    private static bool IsInheritedEquipment(XElement element) =>
        (bool?)element.Attribute(_inherit) == true
        && element.Parent != null
        && KeepsEquipmentInsertionOrder(ElementType(element.Parent));

    /// <summary>
    /// Recognizes the stable identities already used by content catalogs.
    /// </summary>
    /// <param name="element">The record to inspect.</param>
    /// <returns>The identity member name, or null for an ordered item.</returns>
    private static XName IdentityName(XElement element)
    {
        string name = IdentityMemberName(element);
        return name != null && (element.Element(name) != null || element.Attribute(name) != null)
            ? name
            : null;
    }

    /// <summary>
    /// Identifies the selector for a record in its authored collection.
    /// </summary>
    /// <param name="element">The authored record.</param>
    /// <returns>The stable selector name, or null for ordered records.</returns>
    private static string IdentityMemberName(XElement element) =>
        element.Name.LocalName switch
        {
            "Preload" when element.Parent?.Parent?.Name == "ContentPack" => "ID",
            "Control" when element.Parent?.Name == nameof(MainMenuLayout) => nameof(
                MainMenuControlLayout.ID
            ),
            _ => IdentityMemberName(element.Name.LocalName),
        };

    /// <summary>
    /// Identifies the stable selector declared by a supported record kind even in empty lists.
    /// </summary>
    /// <param name="elementName">The serialized record name.</param>
    /// <returns>The stable selector name, or null for ordered records.</returns>
    private static string IdentityMemberName(string elementName) =>
        elementName switch
        {
            "Officer"
            or "CapitalShip"
            or "Starfighter"
            or "Regiment"
            or "SpecialForce"
            or "Building"
            or "PlanetSector"
            or "Unit" => "TypeID",
            "Planet" or "GameEvent" or "Faction" or "MessageDefinition" => "InstanceID",
            "FactionTheme" => "FactionInstanceID",
            "Trait"
            or nameof(WindowBackgroundArtwork)
            or nameof(ButtonArtworkOverride)
            or nameof(InterfaceLayer) => "ID",
            "TacticalCombatHudImage" => "Key",
            "Cue" => nameof(TacticalCombatCue.Name),
            "Effect" => "EffectID",
            "Hardpoint"
            or "SublightEngine"
            or "Hyperdrive"
            or "ShieldGenerator"
            or "StarfighterBay"
            or "GravityWellGenerator"
            or "TractorBeam"
            or "DockingPort" => "ComponentID",
            "Bank" => nameof(WeaponBank.BankID),
            nameof(FlightPath) => nameof(FlightPath.Name),
            "Entry" => "Key",
            _ => null,
        };

    /// <summary>
    /// Reads one record's stable identity.
    /// </summary>
    /// <param name="element">The record to inspect.</param>
    /// <returns>The identity, or null for an ordered item.</returns>
    private static string Identity(XElement element)
    {
        if (IsPackRegistration(element))
            return element.Value;
        XName name = IdentityName(element);
        if (name == null)
            return null;
        return (string)element.Element(name) ?? (string)element.Attribute(name);
    }

    /// <summary>
    /// Lists the paths to explicitly authored values, removals, and whole collections.
    /// </summary>
    /// <param name="element">The authored branch to inspect.</param>
    /// <param name="parent">The path of its containing branch.</param>
    /// <returns>The setting paths and scalar values under the branch.</returns>
    private static IEnumerable<(string Path, string Value)> GetEdits(
        XElement element,
        string parent
    )
    {
        if (IsInheritedEquipment(element) && HasOnlyIdentity(element))
            yield break;

        string key = Identity(element);
        string path = parent + "/" + element.Name.LocalName;
        if (key != null)
            path += "[" + Uri.EscapeDataString(key) + "]";
        if (
            element.Parent != null
            && (
                (bool?)element.Attribute(_remove) == true
                || !element.HasElements
                || IsAtomicCollection(element)
            )
        )
        {
            string value =
                !element.HasElements && (bool?)element.Attribute(_remove) != true
                    ? element.Value
                    : null;
            yield return (path, value);
            yield break;
        }
        foreach (
            XAttribute attribute in element
                .Attributes()
                .Where(attribute =>
                    IsValueAttribute(attribute) && attribute.Name != IdentityName(element)
                )
        )
            yield return (path + "/@" + attribute.Name.LocalName, attribute.Value);
        foreach (XName removed in RemovedAttributes(element))
            yield return (path + "/@" + removed.LocalName, null);
        foreach (XElement child in element.Elements().Where(child => !IsIdentity(child)))
        foreach (var edit in GetEdits(child, path))
            yield return edit;
    }

    /// <summary>
    /// Creates the identity-only selector for an inherited record.
    /// </summary>
    /// <param name="element">The identified record.</param>
    /// <returns>The record selector.</returns>
    private static XElement IdentityElement(XElement element)
    {
        if (IsPackRegistration(element))
            return new XElement(element.Name, element.Value);
        XElement result = new XElement(element.Name);
        XName key = IdentityName(element);
        if (key != null)
            if (element.Element(key) is XElement value)
                result.Add(new XElement(value));
            else
                result.SetAttributeValue(key, (string)element.Attribute(key));
        return result;
    }

    /// <summary>
    /// Recognizes pack manifest entries whose paths identify their registration.
    /// </summary>
    /// <param name="element">The list item to inspect.</param>
    /// <returns>True for faction and scenario registrations.</returns>
    private static bool IsPackRegistration(XElement element) =>
        element.Name == "Path"
        && element.Parent?.Parent?.Name == "ContentPack"
        && element.Parent.Name.LocalName is "FactionPaths" or "ScenarioPaths" or "ThemePaths";

    /// <summary>
    /// Checks whether a member is its containing record's identity selector.
    /// </summary>
    /// <param name="element">The member to inspect.</param>
    /// <returns>True for an identity member.</returns>
    private static bool IsIdentity(XElement element) =>
        element.Parent != null && IdentityName(element.Parent) == element.Name;

    /// <summary>
    /// Recognizes selector members and their contents using the merger's record identities.
    /// </summary>
    /// <param name="element">The edited element or attribute owner.</param>
    /// <param name="attribute">The edited attribute, when present.</param>
    /// <param name="container">The owner of an absent optional member.</param>
    /// <returns>True when changing inheritance would remove all or part of a record selector.</returns>
    private static bool IsSelector(XElement element, XName attribute, XElement container = null) =>
        element != null
        && (
            attribute != null && IdentityName(element) == attribute
            || element.AncestorsAndSelf().Any(IsIdentity)
            || element.Parent == null
                && container != null
                && (XName)IdentityMemberName(container) == element.Name
        );

    /// <summary>
    /// Checks whether a sparse branch carries only structural identity.
    /// </summary>
    /// <param name="element">The branch to inspect.</param>
    /// <param name="identity">The selector from the source record when the branch is detached.</param>
    /// <returns>True when no setting or removal remains.</returns>
    private static bool HasOnlyIdentity(XElement element, XName identity = null)
    {
        identity ??= IdentityName(element);
        return !element
                .Attributes()
                .Any(attribute => attribute.Name != _inherit && attribute.Name != identity)
            && element.Elements().All(child => child.Name == identity)
            && (element.HasElements || string.IsNullOrWhiteSpace(element.Value));
    }

    /// <summary>
    /// Preserves explicit ordered-list replacement semantics, including empty lists.
    /// </summary>
    /// <param name="element">The inherited element.</param>
    /// <returns>True for a collection without stable record identities.</returns>
    private static bool IsAtomicCollection(XElement element)
    {
        Type type = ElementType(element);
        if (KeepsEquipmentInsertionOrder(type))
            return (bool?)element.Attribute(_inherit) == false;
        if (type == typeof(FlightPath) || ReplacesMissionTable(element))
            return true;

        XElement[] children = element.Elements().ToArray();
        if (children.Length > 0 && children.All(child => Identity(child) != null))
            return false;
        Type itemType = SerializationMetadata.GetCollectionItemType(type);
        if (itemType == typeof(MessageDefinition) && children.Length > 0)
            return true;
        if (
            type != null && TypeHelper.IsDictionary(type)
            || itemType != null
                && IdentityMemberName(SerializationMetadata.GetElementName(itemType)) != null
        )
            return false;
        return type != null && TypeHelper.IsEnumerable(type)
            || children.GroupBy(child => child.Name).Any(group => group.Count() > 1);
    }

    /// <summary>
    /// Resolves declared collection types through serializer metadata.
    /// </summary>
    /// <param name="element">The element to inspect.</param>
    /// <returns>The declared type, or null for an unknown extension.</returns>
    private static Type ElementType(XElement element)
    {
        if (element.Parent == null)
            return element.Name.LocalName switch
            {
                "Scenario" => typeof(ContentScenarioDefinition),
                "ContentPreload" => typeof(ContentPreloadManifest),
                "MessageDefinitions" => typeof(MessageDefinition[]),
                "Faction" when element.Element("FactionDataPath") != null =>
                    typeof(ContentFactionDefinition),
                _ => RegisteredType(element.Name.LocalName),
            };
        Type parent = ElementType(element.Parent);
        if (parent != null)
        {
            Type item = SerializationMetadata.GetCollectionItemType(parent);
            if (item != null)
                return item.IsAbstract || item.IsInterface
                    ? SerializationMetadata
                        .GetTypes(element.Name.LocalName)
                        .SingleOrDefault(item.IsAssignableFrom)
                        ?? item
                    : item;
            Type member = SerializationMetadata.GetElementType(parent, element.Name.LocalName);
            if (member != null)
                return member;
        }
        return RegisteredType(element.Name.LocalName);
    }

    /// <summary>
    /// Resolves an unambiguous registered object name.
    /// </summary>
    /// <param name="name">The serialized object name.</param>
    /// <returns>The unique registered type, or null.</returns>
    private static Type RegisteredType(string name)
    {
        IReadOnlyList<Type> types = SerializationMetadata.GetTypes(name);
        return types.Count == 1 ? types[0] : null;
    }

    /// <summary>
    /// Distinguishes data attributes from overlay instructions.
    /// </summary>
    /// <param name="attribute">The authored attribute.</param>
    /// <returns>True for a data attribute.</returns>
    private static bool IsValueAttribute(XAttribute attribute) =>
        !attribute.IsNamespaceDeclaration
        && attribute.Name != _inherit
        && attribute.Name != _remove
        && attribute.Name != _removeAttributes;

    /// <summary>
    /// Copies one XML node while preserving ordered collection contents.
    /// </summary>
    /// <param name="node">The source node.</param>
    /// <returns>An independent node.</returns>
    private static XNode CloneNode(XNode node) =>
        node switch
        {
            XElement element => new XElement(element),
            XComment comment => new XComment(comment.Value),
            XCData data => new XCData(data.Value),
            XText text => new XText(text.Value),
            XProcessingInstruction instruction => new XProcessingInstruction(instruction),
            _ => throw new InvalidDataException("Unsupported node in a setting override."),
        };
}
