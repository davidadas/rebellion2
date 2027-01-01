using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Rebellion.Util.Logging;
using UnityEngine;
using SharedTableData = UnityEngine.Localization.Tables.SharedTableData;
using StringTable = UnityEngine.Localization.Tables.StringTable;

/// <summary>
/// Owns the local player's loose language tables. The simulation and content catalog retain their
/// authored values, even when two players use different languages.
/// </summary>
internal static class GameText
{
    private const string _defaultLanguage = "en";
    private static readonly List<CultureInfo> _languages = new()
    {
        CultureInfo.GetCultureInfo(_defaultLanguage),
    };
    private static readonly Dictionary<string, StringTable> _tables = new(
        StringComparer.OrdinalIgnoreCase
    );
    private static readonly Regex _placeholder = new(
        @"(?<!\{)\{(\d+)(?:[,}:])",
        RegexOptions.CultureInvariant
    );
    private static StringTable _active;

    internal static bool IsTranslated => !ReferenceEquals(_active, null);
    internal static IReadOnlyList<CultureInfo> Languages => _languages;
    internal static event Action Changed;

    /// <summary>
    /// Discovers optional language files after the game pack is resolved. Invalid files are isolated
    /// so a broken community translation cannot prevent the main menu from opening.
    /// </summary>
    /// <param name="contentRoot">The installation's content directory.</param>
    /// <param name="packID">The currently selected pack.</param>
    /// <param name="language">The player's saved language code.</param>
    internal static void Load(string contentRoot, string packID, string language)
    {
        Clear();
        string directory = Path.Combine(contentRoot, "Localization");
        if (!Directory.Exists(directory))
            return;
        string[] files;
        try
        {
            files = Directory.GetFiles(directory, "*.xml");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            GameLogger.Warning($"Cannot read language directory '{directory}': {error.Message}");
            return;
        }

        Array.Sort(files, StringComparer.Ordinal);
        foreach (string file in files)
        {
            try
            {
                LoadTable(file, packID);
            }
            catch (Exception error)
                when (error
                        is IOException
                            or UnauthorizedAccessException
                            or XmlException
                            or ArgumentException
                            or InvalidDataException
                )
            {
                GameLogger.Warning($"Skipping language file '{file}': {error.Message}");
            }
        }
        Select(language);
    }

    /// <summary>
    /// Loads the common strings and then applies only the translations for the selected pack.
    /// </summary>
    /// <param name="file">The loose translation file.</param>
    /// <param name="packID">The selected game pack identifier.</param>
    private static void LoadTable(string file, string packID)
    {
        using var reader = XmlReader.Create(
            file,
            new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit }
        );
        XElement root = XElement.Load(reader);
        string code = (string)root.Attribute("Language");
        if (root.Name != "Localization" || string.IsNullOrWhiteSpace(code))
            throw new InvalidDataException("Expected a Localization root with a Language code.");
        CultureInfo culture = CultureInfo.GetCultureInfo(code);
        if (culture.Name.Length == 0 || _tables.ContainsKey(culture.Name))
            throw new InvalidDataException($"Invalid or duplicate language '{code}'.");

        Dictionary<string, string> values = ReadStrings(root);
        foreach (
            XElement pack in root.Elements("Pack").Where(p => (string)p.Attribute("ID") == packID)
        )
        {
            foreach (var value in ReadStrings(pack))
                values[value.Key] = value.Value;
        }
        if (values.Count == 0)
            return;

        var table = ScriptableObject.CreateInstance<StringTable>();
        table.SharedData = ScriptableObject.CreateInstance<SharedTableData>();
        table.LocaleIdentifier = culture;
        foreach (var value in values)
            table.AddEntry(value.Key, value.Value);
        _tables.Add(culture.Name, table);
        if (culture.Name != _defaultLanguage)
            _languages.Add(culture);
    }

    /// <summary>
    /// Reads a partial translation. Blank values retain the underlying text.
    /// </summary>
    /// <param name="section">The language or pack section.</param>
    /// <returns>The unique translations in this section.</returns>
    private static Dictionary<string, string> ReadStrings(XElement section)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (XElement entry in section.Elements("String"))
        {
            string key = (string)entry.Attribute("Key");
            if (string.IsNullOrWhiteSpace(key) || entry.HasElements)
                throw new InvalidDataException("Each String requires a Key and plain text.");
            if (!string.IsNullOrWhiteSpace(entry.Value) && !values.TryAdd(key, entry.Value))
                throw new InvalidDataException($"Duplicate translation key '{key}'.");
        }
        return values;
    }

    /// <summary>
    /// Applies the selected language and refreshes labels already on screen.
    /// </summary>
    /// <param name="language">An installed code, or a missing preference to fall back to English.</param>
    internal static void Select(string language)
    {
        if (!_tables.TryGetValue(language ?? _defaultLanguage, out StringTable table))
            _tables.TryGetValue(_defaultLanguage, out table);
        if (ReferenceEquals(_active, table))
            return;
        _active = table;
        Changed?.Invoke();
    }

    /// <summary>
    /// Resolves a presentation key against the active table.
    /// </summary>
    /// <param name="key">The translation key.</param>
    /// <param name="fallback">The authored text when a translation is unavailable.</param>
    /// <returns>The local text, including the original null for absent optional text.</returns>
    internal static string Get(string key, string fallback) =>
        _active?.GetEntry(key)?.Value ?? fallback;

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
        string format = Get(key, null);
        if (format != null && HasAllArguments(format, source.ArgumentCount))
        {
            try
            {
                return string.Format(
                    _active.LocaleIdentifier.CultureInfo,
                    format,
                    source.GetArguments()
                );
            }
            catch (FormatException)
            {
                return source.ToString();
            }
        }
        return source.ToString();
    }

    /// <summary>
    /// Rejects missing or out-of-range placeholders before formatting a translated prompt.
    /// </summary>
    /// <param name="format">The translated composite format string.</param>
    /// <param name="count">The number of values supplied by the UI.</param>
    /// <returns>Whether every argument is represented.</returns>
    private static bool HasAllArguments(string format, int count)
    {
        var seen = new HashSet<int>();
        foreach (Match match in _placeholder.Matches(format))
        {
            if (!int.TryParse(match.Groups[1].Value, out int index) || index >= count)
                return false;
            seen.Add(index);
        }
        return seen.Count == count;
    }

    /// <summary>
    /// Releases runtime-only Unity tables when the owning bootstrap shuts down or changes packs.
    /// </summary>
    internal static void Clear()
    {
        _active = null;
        foreach (StringTable table in _tables.Values)
        {
            if (Application.isPlaying)
            {
                UnityEngine.Object.Destroy(table.SharedData);
                UnityEngine.Object.Destroy(table);
            }
            else
            {
                UnityEngine.Object.DestroyImmediate(table.SharedData);
                UnityEngine.Object.DestroyImmediate(table);
            }
        }
        _tables.Clear();
        _languages.RemoveRange(1, _languages.Count - 1);
    }
}
