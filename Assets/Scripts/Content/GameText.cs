using System;
using System.Collections.Generic;
using System.Globalization;
using Smart = UnityEngine.Localization.SmartFormat.Smart;

/// <summary>
/// Resolves player-facing text without changing authored content or simulation data.
/// </summary>
internal static class GameText
{
    private static readonly CultureInfo _english = CultureInfo.GetCultureInfo("en");
    private static readonly CultureInfo[] _defaultLanguages = { _english };
    private static GameLocalizationSettings _settings;

    internal static bool IsTranslated => _settings?.IsTranslated ?? false;
    internal static IReadOnlyList<CultureInfo> Languages =>
        _settings?.Languages ?? _defaultLanguages;
    internal static event Action Changed;

    /// <summary>
    /// Installs the current pack's languages before opening the main menu.
    /// </summary>
    /// <param name="contentRoot">The installation's content directory.</param>
    /// <param name="packID">The currently selected pack.</param>
    /// <param name="language">The player's saved language code.</param>
    internal static void Load(string contentRoot, string packID, string language)
    {
        Clear();
        _settings = GameLocalizationSettings.Install(contentRoot, packID, () => Changed?.Invoke());
        Select(language);
    }

    /// <summary>
    /// Applies the saved language to Unity Localization.
    /// </summary>
    /// <param name="language">An installed code, or a missing preference to fall back to English.</param>
    internal static void Select(string language) => _settings?.Select(language);

    /// <summary>
    /// Resolves a presentation key against the active language and its fallbacks.
    /// </summary>
    /// <param name="key">The translation key.</param>
    /// <param name="fallback">The authored text when a translation is unavailable.</param>
    /// <returns>The local text, including the original null for absent optional text.</returns>
    internal static string Get(string key, string fallback) => _settings?.Get(key) ?? fallback;

    /// <summary>
    /// Looks up a short, reusable interface label using its authored wording.
    /// </summary>
    /// <param name="text">The source label.</param>
    /// <returns>The translated label.</returns>
    internal static string Label(string text) =>
        string.IsNullOrEmpty(text) ? text : Get(text, text);

    /// <summary>
    /// Formats an interface sentence with reorderable arguments. A malformed translation cannot
    /// prevent the English version of the same prompt from being displayed.
    /// </summary>
    /// <param name="key">The translation key.</param>
    /// <param name="source">The default sentence and its arguments.</param>
    /// <returns>The formatted text.</returns>
    internal static string Format(string key, FormattableString source)
    {
        return _settings?.TryFormat(key, source.GetArguments()) ?? source.ToString();
    }

    /// <summary>
    /// Formats a count with Unity's plural rules, including the English fallback.
    /// </summary>
    /// <param name="key">The translation key.</param>
    /// <param name="count">The quantity displayed by the interface.</param>
    /// <param name="source">The English Smart String.</param>
    /// <returns>The translated sentence or its English wording.</returns>
    internal static string Plural(string key, int count, string source) =>
        _settings?.TryFormat(key, new object[] { count })
        ?? Smart.Format(_english, source, new object[] { count });

    /// <summary>
    /// Releases the selected pack's localization settings when the bootstrap shuts down.
    /// </summary>
    internal static void Clear()
    {
        _settings?.Uninstall();
        _settings = null;
    }
}
