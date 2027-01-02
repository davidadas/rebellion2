using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine.AddressableAssets;
using UnityEngine.Localization;
using UnityEngine.Localization.Metadata;
using UnityEngine.Localization.Settings;
using UnityEngine.Localization.SmartFormat;
using UnityEngine.Localization.SmartFormat.Core.Formatting;
using UnityEngine.Localization.SmartFormat.Core.Parsing;
using UnityEngine.Localization.SmartFormat.Extensions;
using UnityEngine.Localization.Tables;
using UnityEngine.ResourceManagement.AsyncOperations;

/// <summary>
/// Runs Unity Localization against an in-memory collection for the current content pack.
/// </summary>
internal sealed class GameLocalizationSettings : LocalizationSettings
{
    private static readonly Regex _placeholder = new(
        @"(?<!\{)\{(\d+)(?:[,}:])",
        RegexOptions.CultureInvariant
    );
    private readonly Dictionary<long, StringTableEntry> _entries = new();
    private AsyncOperationHandle<LocalizationSettings> _ready;
    private LocalizationSettings _previous;
    private XmlLanguageTables _tables;
    private Action _refresh;

    internal bool IsTranslated { get; private set; }
    internal IReadOnlyList<CultureInfo> Languages { get; private set; }

    /// <summary>
    /// Installs the pack's locales and limits Smart Strings to numbered arguments and plurals.
    /// </summary>
    /// <param name="contentRoot">The installation's content directory.</param>
    /// <param name="packID">The currently selected pack.</param>
    /// <param name="refresh">Redraws the interface after a language change.</param>
    /// <returns>The settings to release when the pack is unloaded.</returns>
    internal static GameLocalizationSettings Install(
        string contentRoot,
        string packID,
        Action refresh
    )
    {
        var tables = new XmlLanguageTables(contentRoot, packID);
        LocalizationSettings previous = GetInstanceDontCreateDefault();
        var settings = CreateInstance<GameLocalizationSettings>();
        settings._previous = previous;
        settings._tables = tables;
        settings._refresh = refresh;
        settings.Languages = tables
            .Locales.Select(locale => locale.Identifier.CultureInfo)
            .ToArray();
        settings.OnSelectedLocaleChanged += settings.Refresh;
        Instance = settings;
        AvailableLocales = tables;
        ProjectLocale = tables.GetLocale("en");
        var formatter = new SmartFormatter();
        formatter.AddExtensions(new DefaultSource(formatter));
        formatter.AddExtensions(new PluralLocalizationFormatter(), new DefaultFormatter());
        StringDatabase = new LocalizedStringDatabase
        {
            DefaultTable = tables.Keys.TableCollectionName,
            TableProvider = tables,
            UseFallback = true,
            SmartFormatter = formatter,
        };

        // Unity follows the culture's parent first. End each chain at the English table.
        foreach (Locale locale in tables.Locales)
        {
            if (locale != ProjectLocale && !locale.GetFallbacks().Any())
                locale.Metadata.AddMetadata(new FallbackLocale(ProjectLocale));
        }
        return settings;
    }

    /// <summary>
    /// The XML tables and locales are already loaded. No Addressables catalog is shipped.
    /// </summary>
    /// <returns>The completed operation shared by Unity's locale and table requests.</returns>
    public override AsyncOperationHandle<LocalizationSettings> GetInitializationOperation()
    {
        if (!_ready.IsValid())
            _ready = Addressables.ResourceManager.CreateCompletedOperation<LocalizationSettings>(
                this,
                null
            );
        return _ready;
    }

    /// <summary>
    /// Applies an installed language or restores the project locale if its file is missing.
    /// </summary>
    /// <param name="language">The saved language code.</param>
    internal void Select(string language) =>
        SetSelectedLocale(_tables.GetLocale(language) ?? ProjectLocale);

    /// <summary>
    /// Reads an unformatted label or report template.
    /// </summary>
    /// <param name="key">The interface or content key.</param>
    /// <returns>The translated text or null for an unavailable entry.</returns>
    internal string Get(string key) => Find(key)?.Value;

    /// <summary>
    /// Formats validated positional arguments in the language of the resolved entry.
    /// </summary>
    /// <param name="key">The translation key.</param>
    /// <param name="arguments">The displayed values in source order.</param>
    /// <returns>Null when the translation is missing or malformed.</returns>
    internal string TryFormat(string key, object[] arguments)
    {
        StringTableEntry entry = Find(key);
        if (entry == null || !HasAllArguments(entry.Value, arguments.Length))
            return null;
        try
        {
            return entry.GetLocalizedString(arguments);
        }
        catch (Exception error)
            when (error is FormatException or FormattingException or ParsingErrors)
        {
            return null;
        }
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
    /// Resolves an installed key once per language through Unity's string database and fallbacks.
    /// </summary>
    /// <param name="key">The interface or content key.</param>
    /// <returns>The translated entry, or null to keep the authored wording.</returns>
    private StringTableEntry Find(string key)
    {
        if (!IsTranslated || string.IsNullOrEmpty(key))
            return null;
        long id = _tables.Keys.GetId(key);
        if (id == SharedTableData.EmptyId)
            return null;
        if (_entries.TryGetValue(id, out StringTableEntry entry))
            return entry;

        var operation = StringDatabase.GetTableEntryAsync(StringDatabase.DefaultTable, id);
        entry = operation.Result.Entry;
        // Unity schedules entry handles for automatic release only in Play Mode.
        if (!UnityEngine.Application.isPlaying)
            operation.Release();
        _entries.Add(id, entry);
        return entry;
    }

    /// <summary>
    /// Invalidates cached entries and checks whether the new locale supplies translations.
    /// </summary>
    /// <param name="locale">The newly selected language.</param>
    private void Refresh(Locale locale)
    {
        _entries.Clear();
        IsTranslated =
            locale != null
            && (
                locale != ProjectLocale
                || StringDatabase.GetTable(StringDatabase.DefaultTable, locale).Count > 0
            );
        _refresh.Invoke();
    }

    /// <summary>
    /// Releases the loaded collection and restores any settings owned by the editor.
    /// </summary>
    internal void Uninstall()
    {
        OnSelectedLocaleChanged -= Refresh;
        Instance = _previous;
        ((IDisposable)this).Dispose();
        if (_ready.IsValid())
            _ready.Release();
        XmlLanguageTables.Release(this);
    }
}
