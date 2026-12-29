using System;
using System.Globalization;
using System.Xml.Linq;
using UnityEngine;

/// <summary>
/// Identifies the authored horizontal and vertical fields that place one interface image.
/// </summary>
internal sealed class ContentEditorArtworkPlacement
{
    internal ContentPackEditorField XField { get; }

    internal ContentPackEditorField YField { get; }

    internal ContentEditorArtworkPlacement Size { get; }

    /// <summary>
    /// Creates one source-coordinate placement binding.
    /// </summary>
    /// <param name="xField">The authored horizontal source coordinate.</param>
    /// <param name="yField">The authored vertical source coordinate.</param>
    /// <param name="size">The optional width and height associated with the position.</param>
    internal ContentEditorArtworkPlacement(
        ContentPackEditorField xField,
        ContentPackEditorField yField,
        ContentEditorArtworkPlacement size = null
    )
    {
        XField = xField ?? throw new ArgumentNullException(nameof(xField));
        YField = yField ?? throw new ArgumentNullException(nameof(yField));
        Size = size;
    }

    /// <summary>
    /// Creates an optional point edited through a drag or numeric fields.
    /// </summary>
    /// <param name="record">The record storing the position.</param>
    /// <param name="owner">The setting containing the optional point.</param>
    /// <param name="member">The point property name.</param>
    /// <param name="origin">The authored value when the position is absent.</param>
    /// <param name="attachOwner">Attaches the parent setting before saving the point.</param>
    /// <param name="size">The current source size for a control with a size override.</param>
    /// <returns>The horizontal and vertical position fields.</returns>
    internal static ContentEditorArtworkPlacement CreatePoint(
        ContentPackEditorRecord record,
        XElement owner,
        string member,
        Vector2Int origin = default,
        Action attachOwner = null,
        Vector2Int? size = null
    )
    {
        XElement point =
            owner.Element(member)
            ?? new XElement(
                member,
                new XElement(nameof(SourcePointLayout.X), origin.x),
                new XElement(nameof(SourcePointLayout.Y), origin.y)
            );
        Action attach = () =>
        {
            attachOwner?.Invoke();
            if (point.Parent == null)
                owner.Add(point);
        };
        return new ContentEditorArtworkPlacement(
            ContentPackEditorField.CreateOptional(
                record,
                point,
                nameof(SourcePointLayout.X),
                typeof(int),
                attachOwner: attach,
                containerTypeOverride: typeof(SourcePointLayout)
            ),
            ContentPackEditorField.CreateOptional(
                record,
                point,
                nameof(SourcePointLayout.Y),
                typeof(int),
                attachOwner: attach,
                containerTypeOverride: typeof(SourcePointLayout)
            ),
            size is Vector2Int sourceSize
                ? new ContentEditorArtworkPlacement(
                    ContentPackEditorField.CreateOptional(
                        record,
                        point,
                        nameof(SourcePointLayout.Width),
                        typeof(int),
                        attachOwner: attach,
                        containerTypeOverride: typeof(SourcePointLayout),
                        defaultValue: sourceSize.x.ToString(CultureInfo.InvariantCulture)
                    ),
                    ContentPackEditorField.CreateOptional(
                        record,
                        point,
                        nameof(SourcePointLayout.Height),
                        typeof(int),
                        attachOwner: attach,
                        containerTypeOverride: typeof(SourcePointLayout),
                        defaultValue: sourceSize.y.ToString(CultureInfo.InvariantCulture)
                    )
                )
                : null
        );
    }

    /// <summary>
    /// Creates position bindings that attach a complete rectangle only when the author moves it.
    /// </summary>
    /// <param name="record">The theme that owns the position.</param>
    /// <param name="owner">The control receiving a layout.</param>
    /// <param name="member">The layout property name.</param>
    /// <param name="bounds">The currently rendered source rectangle.</param>
    /// <returns>The horizontal and vertical fields used by drag, keyboard, and numeric editing.</returns>
    internal static ContentEditorArtworkPlacement CreateRectangle(
        ContentPackEditorRecord record,
        XElement owner,
        string member,
        RectInt bounds
    )
    {
        ContentPackEditorField[] fields = CreateRectangleFields(record, owner, member, bounds);
        return new ContentEditorArtworkPlacement(fields[0], fields[1], new(fields[2], fields[3]));
    }

    /// <summary>
    /// Binds a rectangle's coordinates and size, attaching optional owners only on an edit.
    /// </summary>
    /// <param name="record">The owning content record.</param>
    /// <param name="owner">The layout containing the region.</param>
    /// <param name="member">The region property name.</param>
    /// <param name="bounds">The effective source rectangle before an override.</param>
    /// <param name="attachOwner">Attaches a missing layout to its owning window.</param>
    /// <returns>The X, Y, width, and height fields, in that order.</returns>
    internal static ContentPackEditorField[] CreateRectangleFields(
        ContentPackEditorRecord record,
        XElement owner,
        string member,
        RectInt bounds,
        Action attachOwner = null
    )
    {
        XElement layout =
            owner.Element(member)
            ?? new(
                member,
                new XElement(nameof(SourceRectLayout.X), bounds.x),
                new XElement(nameof(SourceRectLayout.Y), bounds.y),
                new XElement(nameof(SourceRectLayout.Width), bounds.width),
                new XElement(nameof(SourceRectLayout.Height), bounds.height)
            );
        Action attach = () =>
        {
            attachOwner?.Invoke();
            if (layout.Parent == null)
                owner.Add(layout);
        };
        return new[]
        {
            ContentPackEditorField.CreateOptional(
                record,
                layout,
                nameof(SourceRectLayout.X),
                typeof(int),
                attachOwner: attach,
                containerTypeOverride: typeof(SourceRectLayout)
            ),
            ContentPackEditorField.CreateOptional(
                record,
                layout,
                nameof(SourceRectLayout.Y),
                typeof(int),
                attachOwner: attach,
                containerTypeOverride: typeof(SourceRectLayout)
            ),
            ContentPackEditorField.CreateOptional(
                record,
                layout,
                nameof(SourceRectLayout.Width),
                typeof(int),
                attachOwner: attach,
                containerTypeOverride: typeof(SourceRectLayout)
            ),
            ContentPackEditorField.CreateOptional(
                record,
                layout,
                nameof(SourceRectLayout.Height),
                typeof(int),
                attachOwner: attach,
                containerTypeOverride: typeof(SourceRectLayout)
            ),
        };
    }
}

/// <summary>
/// Describes one authored coordinate produced by moving artwork in a composed preview.
/// </summary>
public readonly struct ContentEditorArtworkPlacementChange
{
    public ContentPackEditorField Field { get; }

    public int Value { get; }

    /// <summary>
    /// Captures one validated integer-coordinate replacement.
    /// </summary>
    /// <param name="field">The authored coordinate field.</param>
    /// <param name="value">The replacement source coordinate.</param>
    public ContentEditorArtworkPlacementChange(ContentPackEditorField field, int value)
    {
        Field = field ?? throw new ArgumentNullException(nameof(field));
        Value = value;
    }
}
