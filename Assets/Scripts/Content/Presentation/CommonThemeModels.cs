using System.Xml.Serialization;
using Rebellion.Util.Serialization;
using UnityEngine;

/// <summary>
/// Overrides the placement or draw order of a control within its existing parent.
/// </summary>
[PersistableObject]
public sealed class InterfaceLayer
{
    [PersistableAttribute]
    [XmlAttribute]
    public string ID { get; set; }

    public int? Order { get; set; }

    public int? X { get; set; }
    public int? Y { get; set; }
    public int? Width { get; set; }
    public int? Height { get; set; }

    /// <summary>
    /// Keeps the inherited draw order when a mod changes only placement.
    /// </summary>
    /// <returns>Whether an order is specified.</returns>
    public bool ShouldSerializeOrder() => Order.HasValue;

    /// <summary>
    /// Keeps an inherited horizontal position implicit.
    /// </summary>
    /// <returns>Whether the control sets its own horizontal position.</returns>
    public bool ShouldSerializeX() => X.HasValue;

    /// <summary>
    /// Keeps an inherited vertical position implicit.
    /// </summary>
    /// <returns>Whether the control sets its own vertical position.</returns>
    public bool ShouldSerializeY() => Y.HasValue;

    /// <summary>
    /// Keeps an inherited width implicit.
    /// </summary>
    /// <returns>Whether the control sets its own width.</returns>
    public bool ShouldSerializeWidth() => Width.HasValue;

    /// <summary>
    /// Keeps an inherited height implicit.
    /// </summary>
    /// <returns>Whether the control sets its own height.</returns>
    public bool ShouldSerializeHeight() => Height.HasValue;
}

/// <summary>
/// Defines a rectangle in source-resolution coordinates.
/// </summary>
[PersistableObject]
public class SourceRectLayout
{
    public int X { get; set; }

    public int Y { get; set; }

    public int Width { get; set; }

    public int Height { get; set; }
}

/// <summary>
/// Defines a point in source-resolution coordinates.
/// </summary>
[PersistableObject]
public class SourcePointLayout
{
    public int X { get; set; }

    public int Y { get; set; }

    public int? Width { get; set; }

    public int? Height { get; set; }

    /// <summary>
    /// Keeps the default width implicit in the saved layout.
    /// </summary>
    /// <returns>Whether the layout supplies a width.</returns>
    public bool ShouldSerializeWidth() => Width.HasValue;

    /// <summary>
    /// Keeps the default height implicit in the saved layout.
    /// </summary>
    /// <returns>Whether the layout supplies a height.</returns>
    public bool ShouldSerializeHeight() => Height.HasValue;

    /// <summary>
    /// Converts the configured point to a Unity integer vector.
    /// </summary>
    /// <returns>The source position as a vector.</returns>
    public Vector2Int ToVector2Int()
    {
        return new Vector2Int(X, Y);
    }
}

/// <summary>
/// Defines active and inactive title artwork for a strategy window.
/// </summary>
[PersistableObject]
public class WindowTitleTheme
{
    public string ActiveImagePath { get; set; }

    public string InactiveImagePath { get; set; }
}

/// <summary>
/// Defines artwork for the supported states of a window tab.
/// </summary>
[PersistableObject]
public class WindowTabImageTheme
{
    public string ActiveImagePath { get; set; }

    public string InactiveImagePath { get; set; }

    public string DisabledImagePath { get; set; }

    public string EmptyImagePath { get; set; }

    /// <summary>
    /// Gets the image path for a numeric tab state.
    /// </summary>
    /// <param name="state">Zero for active, one for inactive, or another value for disabled.</param>
    /// <returns>The image path for the requested state.</returns>
    public string GetImagePath(int state)
    {
        return state switch
        {
            0 => ActiveImagePath,
            1 => InactiveImagePath,
            _ => DisabledImagePath,
        };
    }

    /// <summary>
    /// Gets the image path for the tab's enabled and active state.
    /// </summary>
    /// <param name="enabled">Whether the tab is enabled.</param>
    /// <param name="active">Whether the tab is active.</param>
    /// <returns>The image path for the requested state.</returns>
    public string GetImagePath(bool enabled, bool active)
    {
        if (active)
            return ActiveImagePath;

        return enabled ? InactiveImagePath : DisabledImagePath;
    }

    /// <summary>
    /// Gets the image path for a tab whose content may be empty.
    /// </summary>
    /// <param name="hasItems">Whether the tab has content.</param>
    /// <param name="active">Whether the tab is active.</param>
    /// <returns>The image path for the requested state.</returns>
    public string GetImagePathForContent(bool hasItems, bool active)
    {
        if (active)
            return ActiveImagePath;

        return hasItems ? InactiveImagePath : EmptyImagePath;
    }
}

/// <summary>
/// Defines artwork and layout for a window button.
/// </summary>
[PersistableObject]
public class WindowButtonImageTheme
{
    public string UpImagePath { get; set; }

    public string DownImagePath { get; set; }

    public string DisabledImagePath { get; set; }

    public SourceRectLayout SourceLayout { get; set; }

    /// <summary>
    /// Gets the image path for the button's pressed state.
    /// </summary>
    /// <param name="pressed">Whether the button is pressed.</param>
    /// <returns>The image path for the requested state.</returns>
    public string GetImagePath(bool pressed)
    {
        return pressed ? DownImagePath : UpImagePath;
    }
}

/// <summary>
/// Parses optional serialized HTML colors without mutating their configured values.
/// </summary>
internal static class ThemeColorParser
{
    /// <summary>
    /// Parses a configured HTML color or returns a caller-selected fallback.
    /// </summary>
    /// <param name="configuredValue">The serialized HTML color value.</param>
    /// <param name="fallback">The value returned when configuration is absent or invalid.</param>
    /// <returns>The parsed color or the supplied fallback.</returns>
    public static Color Parse(string configuredValue, Color fallback) =>
        TryParse(configuredValue, out Color color) ? color : fallback;

    /// <summary>
    /// Attempts to parse an authored HTML color with or without its number sign.
    /// </summary>
    /// <param name="configuredValue">The serialized HTML color value.</param>
    /// <param name="color">The parsed color, when available.</param>
    /// <returns>Whether the value specifies a valid color.</returns>
    public static bool TryParse(string configuredValue, out Color color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(configuredValue))
            return false;

        string htmlValue = configuredValue.StartsWith("#")
            ? configuredValue
            : "#" + configuredValue;
        return ColorUtility.TryParseHtmlString(htmlValue, out color);
    }
}
