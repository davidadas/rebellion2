using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;
using Rebellion.Content;
using Rebellion.Game;
using Rebellion.Game.Messages;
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
    private const string _move = "Move";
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
        return new GameSerializer(typeof(GameConfig)).Compose(baseline, overlay).OuterXml;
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
            HashSet<string> groups = new(StringComparer.Ordinal);
            HashSet<(XElement Mount, string ID)> banks = new();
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
                    nameof(HardpointGroup.GroupID) => !string.IsNullOrWhiteSpace(id)
                        && groups.Add(id),
                    nameof(WeaponBank.BankID) => !string.IsNullOrWhiteSpace(id)
                        && banks.Add((part.Parent.Parent, id)),
                    _ => true,
                };
                if (!valid)
                    throw new InvalidDataException(
                        $"Ship '{Identity(ship)}' has an empty or repeated {selector} '{id}' on {part.Name}."
                    );
                if (
                    IsMove(part)
                    && (
                        !IsNamedMovablePart(part)
                        || (bool?)part.Attribute(_remove) == true
                        || part.Ancestors().Any(owner => (bool?)owner.Attribute(_inherit) == false)
                    )
                )
                    throw new InvalidDataException(
                        $"Ship '{Identity(ship)}' cannot move {part.Name} '{id}' in this override."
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

        XElement current = FollowPath(root, 1, path.Length);
        if (current != null)
            return current;

        int partIndex = Array.FindIndex(path, IsNamedMovablePart);
        if (partIndex < 0)
            return null;
        int equipmentIndex = Array.FindIndex(path, IsShipComponents);
        if (equipmentIndex < 0 || equipmentIndex >= partIndex)
            return null;

        XElement equipment = FollowPath(root, 1, equipmentIndex + 1);
        XElement part = FindMovablePart(IndexMovableParts(equipment), path[partIndex]);
        return FollowPath(part, partIndex + 1, path.Length);

        XElement FollowPath(XElement parent, int start, int end)
        {
            for (int index = start; index < end && parent != null; index++)
                parent = FindChild(parent, path[index]);
            return parent;
        }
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
    /// <param name="parts">The original movable parts of the ship being merged.</param>
    private static void MergeElement(
        XElement target,
        XElement source,
        IReadOnlyDictionary<string, XElement> parts = null
    )
    {
        if (IsShipComponents(source))
            parts = IndexMovableParts(target);
        Type type = ElementType(target);
        if (type == typeof(MovementCollision))
            MergeMovementCollisionShapes(target, source);
        else if (type == typeof(ShieldGenerator))
            MergeShieldCoverage(target, source);
        else if (typeof(CombatEffect).IsAssignableFrom(type))
            MergeEffectSource(target, source);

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
        if (!source.HasElements && !target.HasElements)
        {
            target.ReplaceNodes(source.Nodes().Select(CloneNode));
            return;
        }
        bool keepsEquipmentOrder = KeepsEquipmentInsertionOrder(type);
        if (
            keepsEquipmentOrder && (bool?)source.Attribute(_inherit) == false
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
            bool move = parts != null && IsMove(child);
            XElement inheritedPart = FindMovablePart(parts, child);
            XElement existing =
                inheritedPart != null && (move || inheritedPart.Ancestors().Any(IsShipComponents))
                    ? inheritedPart
                    : FindChild(target, child);
            if ((bool?)child.Attribute(_remove) == true)
            {
                existing?.Remove();
                continue;
            }
            if (move)
            {
                if (existing == null)
                    continue;
                if (existing.Parent != null)
                    existing.Remove();
                InsertChild(target, child, existing, keepsEquipmentOrder);
                MergeElement(existing, child, parts);
                continue;
            }
            if (existing == null)
            {
                bool isMessage = target.Name.LocalName == "MessageDefinitions";
                if (isMessage && Identity(child) != null && HasOnlyIdentity(child))
                    continue;
                if (IsInheritedEquipment(child))
                    continue;
                bool hasPartReferences =
                    (parts != null || IsShipComponents(child))
                    && child
                        .Descendants()
                        .Any(part =>
                            IsMove(part)
                            || FindMovablePart(parts, part) != null
                            || IsNamedMovablePart(part) && IsInheritedEquipment(part)
                        );
                XElement added = hasPartReferences ? IdentityElement(child) : new XElement(child);
                InsertChild(
                    target,
                    child,
                    added,
                    keepsEquipmentOrder || isMessage && Identity(child) != null
                );
                if (hasPartReferences)
                {
                    MergeElement(added, child, parts);
                    if (HasOnlyIdentity(added))
                        added.Remove();
                }
            }
            else
                MergeElement(existing, child, parts);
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
                .Where(next => (bool?)next.Attribute(_remove) != true && !IsMove(next))
                .Select(next => FindChild(target, next))
                .FirstOrDefault(next => next != null)
            : null;
        if (following == null)
            target.Add(child);
        else
            following.AddBeforeSelf(child);
    }

    /// <summary>
    /// Switches inherited shield ratings when a mod supplies a different coverage layout.
    /// </summary>
    /// <param name="target">The inherited shield generator.</param>
    /// <param name="source">The authored shield override.</param>
    private static void MergeShieldCoverage(XElement target, XElement source)
    {
        bool hasArcs = HasAuthoredMember(source, nameof(ShieldGenerator.Arcs));
        bool hasSharedRatings =
            HasAuthoredMember(source, nameof(ShieldGenerator.Capacity))
            || HasAuthoredMember(source, nameof(ShieldGenerator.RechargeRate));
        if (hasArcs && !hasSharedRatings)
        {
            target.Element(nameof(ShieldGenerator.Capacity))?.Remove();
            target.Element(nameof(ShieldGenerator.RechargeRate))?.Remove();
        }
        else if (hasSharedRatings && !hasArcs)
            target.Element(nameof(ShieldGenerator.Arcs))?.Remove();
    }

    /// <summary>
    /// Switches inherited artwork when a mod supplies a different kind of effect asset.
    /// </summary>
    /// <param name="target">The inherited effect.</param>
    /// <param name="source">The authored effect override.</param>
    private static void MergeEffectSource(XElement target, XElement source)
    {
        bool hasModel = HasAuthoredMember(source, nameof(CombatEffect.ModelPath));
        bool hasFrames = HasAuthoredMember(source, nameof(CombatEffect.FramePaths));
        if (hasModel && !hasFrames)
            target.Element(nameof(CombatEffect.FramePaths))?.Remove();
        else if (hasFrames && !hasModel)
            target.Element(nameof(CombatEffect.ModelPath))?.Remove();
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
    /// Applies a collision override while keeping one movement shape.
    /// </summary>
    /// <param name="target">The inherited movement volume.</param>
    /// <param name="source">The authored collision override.</param>
    private static void MergeMovementCollisionShapes(XElement target, XElement source)
    {
        XElement cylinder = source.Element(nameof(MovementCollision.Cylinder));
        XElement box = source.Element(nameof(MovementCollision.Box));
        bool selectsCylinder = cylinder != null && (bool?)cylinder.Attribute(_remove) != true;
        bool selectsBox = box != null && (bool?)box.Attribute(_remove) != true;
        if (selectsCylinder && !selectsBox)
            target.Element(nameof(MovementCollision.Box))?.Remove();
        if (selectsBox && !selectsCylinder)
            target.Element(nameof(MovementCollision.Cylinder))?.Remove();
    }

    /// <summary>
    /// Builds the authored differences while retaining previously explicit settings.
    /// </summary>
    /// <param name="baseline">The inherited branch.</param>
    /// <param name="edited">The displayed edited branch.</param>
    /// <param name="previous">The preceding authored branch.</param>
    /// <param name="parts">The movable parts of the ship being compared.</param>
    /// <returns>The authored branch, or null for an entirely inherited branch.</returns>
    private static XElement Difference(
        XElement baseline,
        XElement edited,
        XElement previous,
        (
            IReadOnlyDictionary<string, XElement> Baseline,
            IReadOnlyDictionary<string, XElement> Edited,
            IReadOnlyDictionary<string, XElement> Previous
        ) parts = default
    )
    {
        if (edited == null)
        {
            if (FindMovablePart(parts.Edited, baseline) != null)
                return null;
            XElement removed = IdentityElement(baseline);
            removed.SetAttributeValue(_remove, true);
            return removed;
        }

        if (IsShipComponents(edited))
            parts = (
                IndexMovableParts(baseline),
                IndexMovableParts(edited),
                IndexMovableParts(previous)
            );
        XElement inheritedPart = FindMovablePart(parts.Baseline, edited);
        bool move =
            inheritedPart != null
            && (
                inheritedPart.Parent.Name != edited.Parent.Name
                || PartOwner(inheritedPart) != PartOwner(edited)
            );
        if (inheritedPart != null)
        {
            baseline = inheritedPart;
            previous = FindMovablePart(parts.Previous, edited);
        }
        if (baseline == null)
        {
            if (!edited.Descendants().Any(child => FindMovablePart(parts.Baseline, child) != null))
                return new XElement(edited);
            baseline = IdentityElement(edited);
        }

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
            || inheritedPart == null && !baseline.HasElements && !edited.HasElements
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
        if (move)
            result.SetAttributeValue(_move, true);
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
                previous == null ? null : FindChild(previous, child),
                parts
            );
            if (difference != null)
                result.Add(difference);
        }
        foreach (XElement child in baseline.Elements())
            if (FindChild(edited, child) == null)
                result.Add(Difference(child, null, null, parts));
        WithAttributeRemovals(baseline, edited, previous, result);
        WithElementRemovals(edited, previous, result);
        if (KeepsEquipmentInsertionOrder(type))
            AddInsertionAnchors(baseline, edited, result, inheritAnchors: true);
        if (HasOnlyIdentity(result))
            return null;
        if (inheritedPart != null && !move)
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
    /// <returns>True for hardpoint layouts, groups, and weapon banks.</returns>
    private static bool KeepsEquipmentInsertionOrder(Type type) =>
        type == typeof(ShipComponentCollection)
        || type == typeof(List<DockingPort>)
        || type == typeof(List<IHardpointEntry>)
        || type == typeof(HardpointGroup)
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
    /// Recognizes the equipment owned by a single authored ship.
    /// </summary>
    /// <param name="element">The equipment element to inspect.</param>
    /// <returns>True for the Components member of a ship.</returns>
    private static bool IsShipComponents(XElement element) =>
        element.Name == "Components"
        && element.Parent?.Name.LocalName is nameof(CapitalShip) or nameof(Starfighter);

    /// <summary>
    /// Identifies parts that can retain their ID when their owning collection changes.
    /// </summary>
    /// <param name="element">The possible part.</param>
    /// <returns>True for a movable part with a component ID.</returns>
    private static bool IsNamedMovablePart(XElement element) =>
        element != null && IsMovablePart(element) && !string.IsNullOrWhiteSpace(Identity(element));

    /// <summary>
    /// Identifies records that support the overlay move directive.
    /// </summary>
    /// <param name="element">The part to inspect.</param>
    /// <returns>True for a hardpoint or docking port.</returns>
    private static bool IsMovablePart(XElement element) =>
        element.Name.LocalName is nameof(Hardpoint) or nameof(DockingPort);

    /// <summary>
    /// Checks whether the overlay requests a new location for an inherited part.
    /// </summary>
    /// <param name="element">The authored part.</param>
    /// <returns>True for an explicit move.</returns>
    private static bool IsMove(XElement element) =>
        IsMovablePart(element) && (bool?)element.Attribute(_move) == true;

    /// <summary>
    /// Reads the group or fighter bay that owns a movable part, when present.
    /// </summary>
    /// <param name="part">The installed part.</param>
    /// <returns>The owner ID, or null for a part installed directly on the hull.</returns>
    private static string PartOwner(XElement part) =>
        part.Parent.Name.LocalName switch
        {
            nameof(HardpointGroup) => Identity(part.Parent),
            nameof(StarfighterBay.DockingPorts) => Identity(part.Parent.Parent),
            _ => null,
        };

    /// <summary>
    /// Indexes the movable parts by their existing ship-wide component IDs.
    /// </summary>
    /// <param name="components">The ship's equipment branch.</param>
    /// <returns>The indexed parts, or null when the branch is absent.</returns>
    private static IReadOnlyDictionary<string, XElement> IndexMovableParts(XElement components) =>
        components
            ?.Descendants()
            .Where(IsNamedMovablePart)
            .ToDictionary(Identity, StringComparer.Ordinal);

    /// <summary>
    /// Resolves a movable part even when a lower layer installed it under a different owner.
    /// </summary>
    /// <param name="parts">The ship's movable parts by component ID.</param>
    /// <param name="selector">The authored part with the requested ID and type.</param>
    /// <returns>The matching part, or null when the layer does not supply it.</returns>
    private static XElement FindMovablePart(
        IReadOnlyDictionary<string, XElement> parts,
        XElement selector
    ) =>
        parts != null
        && IsNamedMovablePart(selector)
        && parts.TryGetValue(Identity(selector), out XElement part)
        && part.Name == selector.Name
            ? part
            : null;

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
            "Path" when element.Parent?.Name == nameof(CapitalShip.FlightPaths) => nameof(
                FlightPath.Name
            ),
            "Arc"
                when element.Parent == null
                    || element.Parent.Name == nameof(ShieldGenerator.Arcs) => nameof(
                ShieldArc.Facing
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
            "Trait" or nameof(WindowBackgroundArtwork) => "ID",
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
            "HardpointGroup" => nameof(HardpointGroup.GroupID),
            "Bank" => nameof(WeaponBank.BankID),
            nameof(FlightPath) => nameof(FlightPath.Name),
            nameof(ShieldArc) => nameof(ShieldArc.Facing),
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
    /// <returns>True when no setting or removal remains.</returns>
    private static bool HasOnlyIdentity(XElement element) =>
        !element
            .Attributes()
            .Any(attribute => attribute.Name != _inherit && attribute.Name != IdentityName(element))
        && element.Elements().All(IsIdentity)
        && (element.HasElements || string.IsNullOrWhiteSpace(element.Value));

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
        if (type == typeof(FlightPath))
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
        && (attribute.Name != _move || !IsMovablePart(attribute.Parent))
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
