using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;
using Rebellion.Util.Logging;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.Localization;
using UnityEngine.Localization.Settings;
using UnityEngine.Localization.Tables;
using UnityEngine.ResourceManagement.AsyncOperations;

/// <summary>
/// Provides Unity with the locales and shared string table collection installed for this pack.
/// </summary>
internal sealed class XmlLanguageTables : ILocalesProvider, ITableProvider, IDisposable
{
    private readonly Dictionary<Locale, StringTable> _tables = new();

    public List<Locale> Locales { get; } = new();
    internal SharedTableData Keys { get; } = ScriptableObject.CreateInstance<SharedTableData>();

    /// <summary>
    /// Loads shared and pack-specific translations, keeping English available without an XML file.
    /// </summary>
    /// <param name="contentRoot">The installation's content directory.</param>
    /// <param name="packID">The selected content pack.</param>
    internal XmlLanguageTables(string contentRoot, string packID)
    {
        Keys.TableCollectionName = "Game";
        AddLocale(Locale.CreateLocale("en"));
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
    }

    /// <summary>
    /// Finds the installed locale with the requested identifier.
    /// </summary>
    /// <param name="id">The Unity locale identifier.</param>
    /// <returns>The matching locale, or null when the language is unavailable.</returns>
    public Locale GetLocale(LocaleIdentifier id) => Locales.Find(locale => locale.Identifier == id);

    /// <summary>
    /// Adds an empty table so all locales can resolve keys through Unity's fallback chain.
    /// </summary>
    /// <param name="locale">The installed language.</param>
    public void AddLocale(Locale locale)
    {
        if (locale == null || GetLocale(locale.Identifier) != null)
            return;
        var table = ScriptableObject.CreateInstance<StringTable>();
        table.SharedData = Keys;
        table.LocaleIdentifier = locale.Identifier;
        _tables.Add(locale, table);
        Locales.Add(locale);
    }

    /// <summary>
    /// Removes a language and releases its runtime table.
    /// </summary>
    /// <param name="locale">The language to remove.</param>
    /// <returns>Whether the language was registered.</returns>
    public bool RemoveLocale(Locale locale)
    {
        if (!Locales.Remove(locale))
            return false;
        Release(_tables[locale]);
        _tables.Remove(locale);
        return true;
    }

    /// <summary>
    /// Supplies a fully loaded XML table to the Unity string database.
    /// </summary>
    /// <typeparam name="TTable">The requested Unity table type.</typeparam>
    /// <param name="tableCollectionName">The requested collection.</param>
    /// <param name="locale">The language selected by Unity.</param>
    /// <returns>A completed table request, or an invalid handle for unrelated collections.</returns>
    [SuppressMessage(
        "Roslynator",
        "RCS1047",
        Justification = "Unity's ITableProvider requires this method name and an AsyncOperationHandle."
    )]
    AsyncOperationHandle<TTable> ITableProvider.ProvideTableAsync<TTable>(
        string tableCollectionName,
        Locale locale
    )
    {
        if (
            tableCollectionName != Keys.TableCollectionName
            || !_tables.TryGetValue(locale, out StringTable table)
        )
            return default;
        return Addressables.ResourceManager.CreateCompletedOperation(table as TTable, null);
    }

    /// <summary>
    /// Frees the runtime tables, their common keys and the locales created from XML.
    /// </summary>
    public void Dispose()
    {
        foreach (Locale locale in Locales)
        {
            Release(_tables[locale]);
            Release(locale);
        }
        _tables.Clear();
        Locales.Clear();
        Release(Keys);
    }

    /// <summary>
    /// Releases an in-memory Unity object in the player or editor.
    /// </summary>
    /// <param name="value">The owned object to release.</param>
    internal static void Release(UnityEngine.Object value)
    {
        if (Application.isPlaying)
            UnityEngine.Object.Destroy(value);
        else
            UnityEngine.Object.DestroyImmediate(value);
    }

    /// <summary>
    /// Loads the common strings and then applies only the translations for the selected pack.
    /// </summary>
    /// <param name="file">The loose translation file.</param>
    /// <param name="packID">The selected game pack identifier.</param>
    private void LoadTable(string file, string packID)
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
        Locale locale = GetLocale(culture);
        if (culture.Name.Length == 0 || (locale != null && _tables[locale].Count > 0))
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

        if (locale == null)
        {
            locale = Locale.CreateLocale(culture);
            AddLocale(locale);
        }
        StringTable table = _tables[locale];
        foreach (var value in values)
            table.AddEntry(value.Key, value.Value).IsSmart = value.Value.Contains(":plural:");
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
}
