using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;

/// <summary>
/// Keeps authored XML separate from the effective values displayed by the editor.
/// </summary>
public sealed class ContentPackEditorDocument
{
    private readonly string inheritedText;
    private readonly string legacyRulesDefaults;
    private readonly Dictionary<string, string> observedFiles = new(StringComparer.Ordinal);
    private string text;
    private string authoredText;
    private string savedAuthoredText;
    private string lastValidAuthoredText;
    private bool usesSettingOverrides;
    private XElement inheritedRoot;
    private XElement authoredRoot;

    public string Address { get; }
    public string DisplayName { get; }
    public string Group { get; }
    public string SourcePath { get; }
    public string TargetPath { get; }
    public bool IsInherited { get; private set; }
    public bool IsDirty { get; private set; }
    public string Text => text;

    /// <summary>
    /// Gets the effective XML before any unfinished edits in the current draft.
    /// </summary>
    internal string LastValidText =>
        authoredText == lastValidAuthoredText ? text : ResolveAuthoredText(lastValidAuthoredText);

    internal string AuthoredText => authoredText;
    internal bool IsApplicationRulesOverride { get; }
    internal bool IsModPackOverlay { get; }
    internal XElement GameplayThemes { get; }
    internal bool IsModManifest => Address == ContentPackageManifest.FileName;
    internal bool IsRemoved => authoredText == null;

    /// <summary>
    /// Gets the effective XML at the save point, including settings inherited by a sparse override.
    /// </summary>
    internal string SavedText { get; private set; }

    internal bool InheritsAll =>
        authoredText != null && UsesSettingOverrides && ContentXmlOverrides.IsEmpty(authoredText);
    private bool UsesSettingOverrides => usesSettingOverrides;
    private XElement InheritedRoot => inheritedRoot ??= XElement.Parse(inheritedText);
    private XElement AuthoredRoot => authoredRoot ??= XElement.Parse(lastValidAuthoredText);

    /// <summary>
    /// Reports authored state changes for reversible project history.
    /// </summary>
    public event Action<ContentPackEditorDocument, string> Changed;
    internal event Action<ContentPackEditorDocument, ContentPackEditorDocumentState> StateChanged;

    /// <summary>
    /// Reads the mod identity from this document's current revision.
    /// </summary>
    /// <returns>The validated package definition.</returns>
    internal ContentModDefinition ReadModDefinition()
    {
        var document = new XmlDocument();
        document.LoadXml(AuthoredText);
        return ContentFileResolver.ReadValidatedMod(document);
    }

    /// <summary>
    /// Creates a legacy document without setting inheritance.
    /// </summary>
    /// <param name="address">The logical document address.</param>
    /// <param name="sourcePath">The resolved source file.</param>
    /// <param name="targetPath">The local destination file.</param>
    /// <param name="sourceText">The observed source contents.</param>
    public ContentPackEditorDocument(
        string address,
        string sourcePath,
        string targetPath,
        string sourceText
    )
        : this(address, sourcePath, targetPath, sourceText, null, null) { }

    /// <summary>
    /// Opens a document with its inherited layer and observed source files.
    /// </summary>
    /// <param name="address">The logical document address.</param>
    /// <param name="sourcePath">The highest resolved source file.</param>
    /// <param name="targetPath">The local destination file.</param>
    /// <param name="sourceText">The highest layer's authored XML.</param>
    /// <param name="inheritedText">The effective XML beneath the local pack.</param>
    /// <param name="sources">The observed source files, including inherited dependencies.</param>
    /// <param name="isApplicationRulesOverride">Whether only application rules exist beneath this rules path.</param>
    /// <param name="legacyRulesDefaults">The resolved application baseline used by legacy sparse rules.</param>
    /// <param name="isModPackOverlay">Whether this document stores changes to a mod's base game pack.</param>
    /// <param name="gameplayThemes">The combat scheduler's source for a client-only theme document.</param>
    internal ContentPackEditorDocument(
        string address,
        string sourcePath,
        string targetPath,
        string sourceText,
        string inheritedText,
        IReadOnlyDictionary<string, string> sources,
        bool isApplicationRulesOverride = false,
        string legacyRulesDefaults = null,
        bool isModPackOverlay = false,
        XElement gameplayThemes = null
    )
    {
        Address = address ?? throw new ArgumentNullException(nameof(address));
        SourcePath = Path.GetFullPath(
            sourcePath ?? throw new ArgumentNullException(nameof(sourcePath))
        );
        TargetPath = Path.GetFullPath(
            targetPath ?? throw new ArgumentNullException(nameof(targetPath))
        );
        this.inheritedText = inheritedText;
        this.legacyRulesDefaults = legacyRulesDefaults;
        IsApplicationRulesOverride = isApplicationRulesOverride;
        IsModPackOverlay = isModPackOverlay;
        GameplayThemes = gameplayThemes;
        string relative = address.StartsWith("Pack/", StringComparison.Ordinal)
            ? address[5..]
            : address;
        DisplayName = relative;
        int separator = relative.IndexOf('/');
        Group = separator < 0 ? "Pack" : relative[..separator];
        IsInherited = !string.Equals(SourcePath, TargetPath, StringComparison.OrdinalIgnoreCase);
        if (sourceText == null)
            throw new ArgumentNullException(nameof(sourceText));
        authoredText =
            IsInherited && inheritedText != null
                ? ContentXmlOverrides.Create(inheritedText)
                : sourceText;
        savedAuthoredText = authoredText;
        lastValidAuthoredText = authoredText;
        usesSettingOverrides = ContentXmlOverrides.IsOverlay(authoredText);
        text = ResolveAuthoredText(authoredText);
        SavedText = text;
        if (sources != null)
            foreach (var source in sources)
                observedFiles[source.Key] = source.Value;
        observedFiles[SourcePath] = sourceText;
        observedFiles[TargetPath] = IsInherited ? null : sourceText;
    }

    /// <summary>
    /// Creates an unsaved document tracked by the project history.
    /// </summary>
    /// <param name="address">The logical document address.</param>
    /// <param name="targetPath">The local destination file.</param>
    internal ContentPackEditorDocument(string address, string targetPath)
    {
        Address = address;
        SourcePath = TargetPath = Path.GetFullPath(targetPath);
        DisplayName = address[5..];
        int separator = DisplayName.IndexOf('/');
        Group = separator < 0 ? "Pack" : DisplayName[..separator];
        observedFiles[TargetPath] = null;
    }

    /// <summary>
    /// Finds the saved counterpart of a displayed setting before discarding this draft.
    /// For ordered entries the caller must also verify the identifying values at that position.
    /// </summary>
    /// <param name="element">The setting in the current catalog.</param>
    /// <returns>The setting at the save point, or null for a missing path or unsaved document.</returns>
    internal XElement FindSavedElement(XElement element) =>
        SavedText == null ? null
        : !IsDirty ? element
        : ContentXmlOverrides.FindEquivalent(element, XElement.Parse(SavedText));

    /// <summary>
    /// Checks whether a displayed setting has an inherited value or a built-in interface default.
    /// </summary>
    /// <param name="element">The displayed member.</param>
    /// <param name="container">The owner of an absent optional member.</param>
    /// <param name="attribute">The edited attribute, when present.</param>
    /// <returns>True for a setting with an inherited owner or an implicit interface default.</returns>
    internal bool CanInherit(XElement element, XElement container = null, XName attribute = null)
    {
        if (
            inheritedText == null
            || !ContentXmlOverrides.CanResetSetting(
                element,
                attribute,
                container,
                UsesSettingOverrides ? AuthoredRoot : null
            )
        )
            return false;
        XElement owner = element.Parent ?? container ?? element;
        if (HasInheritedElement(owner))
            return true;

        // Reset can prune an optional owner created by this layer. A tactical cue is
        // keyed by name and has only one editable setting, its list of paths.
        XElement theme = owner.Name.LocalName switch
        {
            nameof(FactionTheme.ColorScheme) => owner.Parent,
            "Cue"
                when element.Name == "Paths"
                    && owner.Parent?.Name.LocalName is "SoundEffects" or "VoiceSet"
                    && owner.Parent.Parent?.Name == nameof(FactionTheme.SpaceCombat) => owner
                .Parent
                .Parent
                .Parent,
            _ => null,
        };
        if (theme != null)
            return theme.Name == nameof(FactionTheme) && HasInheritedElement(theme);

        // The prefab supplies these defaults when the inherited theme or pack omits
        // the entire control. Only attached settings can override those defaults.
        if (element.Parent == null)
            return false;
        XElement record = owner
            .Ancestors()
            .FirstOrDefault(parent =>
                parent.Name == nameof(FactionTheme) || parent.Name == nameof(ContentPack)
            );
        if (record == null)
            return false;
        Type type = ContentPackEditorFieldSchema.GetValueType(record, owner);
        return (
                type == typeof(InterfaceLayer)
                || type == typeof(SourceRectLayout)
                || type == typeof(SourcePointLayout)
                || type == typeof(WindowBackgroundArtwork)
                || type == typeof(ButtonArtworkOverride)
                || type == typeof(FinderWindowTheme)
                    && element.Name.LocalName.EndsWith(
                        "FinderBackgroundImagePath",
                        StringComparison.Ordinal
                    )
            ) && HasInheritedElement(record);
    }

    /// <summary>
    /// Checks whether the base content defines the supplied object, including its record selector.
    /// </summary>
    /// <param name="element">The effective element in the editor.</param>
    /// <returns>Whether the inherited document contains the same object.</returns>
    internal bool HasInheritedElement(XElement element) =>
        inheritedText != null && ContentXmlOverrides.FindEquivalent(element, InheritedRoot) != null;

    /// <summary>
    /// Gets an individual artwork reference from the record beneath the working pack.
    /// </summary>
    /// <param name="record">The effective record in the editor.</param>
    /// <param name="member">The serialized member name.</param>
    /// <returns>The inherited value, when that record defines one.</returns>
    internal string GetInheritedRecordMember(XElement record, string member) =>
        inheritedText == null
            ? null
            : ContentXmlOverrides.FindEquivalent(record, InheritedRoot)?.Element(member)?.Value;

    /// <summary>
    /// Reads the inherited slots of a collection whose owner has a stable XML identity.
    /// </summary>
    /// <param name="field">The effective list displayed by the editor.</param>
    /// <returns>The original values in order, including silent slots, or an empty list.</returns>
    internal string[] GetInheritedList(ContentPackEditorField field) =>
        inheritedText == null
            ? Array.Empty<string>()
            : field.ReadListValues(
                ContentXmlOverrides.FindEquivalent(field.XmlElement, InheritedRoot)
            );

    /// <summary>
    /// Reads inherited references even when the working records stop using them.
    /// </summary>
    /// <param name="kind">The record element owning the references.</param>
    /// <param name="member">The image or other scalar member being collected.</param>
    /// <returns>The distinct inherited values without exposing the mutable XML tree.</returns>
    internal IReadOnlyList<string> GetInheritedRecordValues(string kind, string member) =>
        inheritedText == null
            ? Array.Empty<string>()
            : InheritedRoot
                .Descendants(kind)
                .Select(record => record.Element(member)?.Value)
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .Distinct(StringComparer.Ordinal)
                .ToArray();

    /// <summary>
    /// Checks which layer owns one displayed field.
    /// </summary>
    /// <param name="element">The displayed member.</param>
    /// <param name="attribute">The edited attribute, when present.</param>
    /// <param name="container">The owner of an absent optional member.</param>
    /// <returns>True when the field has no authored override.</returns>
    internal bool IsSettingInherited(XElement element, XName attribute, XElement container = null)
    {
        if (!UsesSettingOverrides && legacyRulesDefaults == null)
            return false;
        if (element.Parent != null || container == null)
            return !ContentXmlOverrides.IsOverridden(AuthoredRoot, element, attribute);
        return ContentXmlOverrides.FindEquivalent(container, AuthoredRoot)?.Element(element.Name)
            == null;
    }

    /// <summary>
    /// Removes a setting override without changing the other authored values.
    /// </summary>
    /// <param name="element">The displayed member.</param>
    /// <param name="attribute">The edited attribute, when present.</param>
    /// <param name="container">The owner of an absent optional member.</param>
    internal void ResetSetting(XElement element, XName attribute, XElement container = null)
    {
        if (!CanInherit(element, container, attribute))
            throw new InvalidOperationException(
                "This setting has no independently inherited value."
            );
        string overlay = UsesSettingOverrides
            ? authoredText
            : ContentXmlOverrides.Update(inheritedText, text, authoredText);
        if (element.Parent == null && container != null)
        {
            XElement copy = new XElement(container.AncestorsAndSelf().Last());
            XElement parent = ContentXmlOverrides.FindEquivalent(container, copy);
            element = new XElement(element);
            parent.Add(element);
        }
        string reset = ContentXmlOverrides.Reset(overlay, element, attribute);
        // Moving a prefab button can temporarily recreate a deleted Finder button with only
        // a layout. An empty button would mask the fallback theme after the last coordinate resets.
        if (
            element.Parent?.Name == nameof(WindowButtonImageTheme.SourceLayout)
            && element.Parent.Parent is { } button
            && button.Parent?.Name == nameof(StrategyWindowsTheme.Finder)
            && !button.Elements().Any(child => child != element.Parent)
            && ContentXmlOverrides.FindEquivalent(button, InheritedRoot)?.HasElements == true
        )
        {
            XElement effective = XElement.Parse(ResolveAuthoredText(reset));
            XElement remaining = ContentXmlOverrides.FindEquivalent(button, effective);
            if (remaining is { HasElements: false, HasAttributes: false })
            {
                remaining.Remove();
                reset = ContentXmlOverrides.Update(inheritedText, effective.ToString(), reset);
            }
        }
        RestoreText(reset);
    }

    /// <summary>
    /// Records changes made to the effective form without copying untouched defaults.
    /// </summary>
    /// <param name="value">The edited effective XML.</param>
    internal void SetText(string value)
    {
        value ??= string.Empty;
        try
        {
            XElement.Parse(value);
        }
        catch (XmlException)
        {
            RestoreText(value);
            return;
        }
        RestoreText(
            UsesSettingOverrides
                    ? ContentXmlOverrides.Update(inheritedText, value, lastValidAuthoredText)
                : legacyRulesDefaults != null
                    ? ContentXmlOverrides.UpdateLegacyRules(
                        legacyRulesDefaults,
                        inheritedText,
                        value,
                        lastValidAuthoredText
                    )
                : value,
            value
        );
    }

    /// <summary>
    /// Resolves the editor's display from the same rules layers used by the game.
    /// </summary>
    /// <param name="authored">The working authored XML, or null for a removed document.</param>
    /// <returns>The effective document presented to the editor.</returns>
    private string ResolveAuthoredText(string authored)
    {
        if (authored == null)
            return null;
        if (UsesSettingOverrides)
            return ContentXmlOverrides.Merge(inheritedText, authored);
        return legacyRulesDefaults == null
            ? authored
            : ContentXmlOverrides.MergeRules(legacyRulesDefaults, authored);
    }

    /// <summary>
    /// Restores authored state during undo, redo, and structural edits.
    /// </summary>
    /// <param name="value">The authored XML, or null for a removed document.</param>
    /// <param name="effectiveText">The exact edited display text, when supplied by a form or XML edit.</param>
    internal void RestoreText(string value, string effectiveText = null)
    {
        if (value == authoredText && (effectiveText == null || effectiveText == text))
            return;
        ContentPackEditorDocumentState previous = CaptureState();
        string effective = value;
        try
        {
            usesSettingOverrides = ContentXmlOverrides.IsOverlay(value);
            effective = ResolveAuthoredText(value);
            lastValidAuthoredText = value;
        }
        catch (XmlException)
        {
            // Invalid drafts remain editable and are rejected by the save boundary.
        }
        authoredText = value;
        authoredRoot = null;
        text = effectiveText ?? effective;
        IsDirty = !string.Equals(authoredText, savedAuthoredText, StringComparison.Ordinal);
        Changed?.Invoke(this, previous.Text);
        StateChanged?.Invoke(this, previous);
    }

    /// <summary>
    /// Captures authored values and the exact displayed draft for project history.
    /// </summary>
    /// <returns>The immutable editing state.</returns>
    internal ContentPackEditorDocumentState CaptureState() =>
        new ContentPackEditorDocumentState(
            authoredText,
            text,
            lastValidAuthoredText,
            usesSettingOverrides
        );

    /// <summary>
    /// Restores a complete editing state without recomputing authored intent.
    /// </summary>
    /// <param name="state">The prior or subsequent editing state.</param>
    internal void RestoreState(ContentPackEditorDocumentState state)
    {
        ContentPackEditorDocumentState previous = CaptureState();
        authoredText = state.AuthoredText;
        authoredRoot = null;
        text = state.Text;
        lastValidAuthoredText = state.LastValidAuthoredText;
        usesSettingOverrides = state.UsesSettingOverrides;
        IsDirty = authoredText != savedAuthoredText;
        Changed?.Invoke(this, previous.Text);
        StateChanged?.Invoke(this, previous);
    }

    /// <summary>
    /// Applies a pending draft to new inherited sources while retaining its local save point.
    /// </summary>
    /// <param name="pending">The previous document with an unsaved authored layer.</param>
    /// <returns>The last saved state resolved against the new inherited sources.</returns>
    internal ContentPackEditorDocumentState ReapplyDraft(ContentPackEditorDocument pending)
    {
        observedFiles[TargetPath] = pending.observedFiles[pending.TargetPath];
        IsInherited = pending.IsInherited;
        RestoreText(pending.savedAuthoredText);
        SavedText = text;
        savedAuthoredText = authoredText;
        IsDirty = false;
        ContentPackEditorDocumentState saved = CaptureState();
        RestoreText(pending.lastValidAuthoredText);
        RestoreText(pending.authoredText);
        return saved;
    }

    /// <summary>
    /// Validates both authored syntax and the effective displayed document.
    /// </summary>
    public void Validate()
    {
        if (IsRemoved)
            return;
        XmlDocument document = new XmlDocument();
        document.LoadXml(authoredText);
        document.LoadXml(text);
    }

    /// <summary>
    /// Verifies the observed sources, including the exact disk revision approved for replacement.
    /// </summary>
    /// <param name="overwrite">The user's approval for a local file revision, if any.</param>
    internal void VerifyUnchangedSources(ContentPackEditorFileConflict overwrite = null)
    {
        foreach (var source in observedFiles)
        {
            string expected =
                overwrite?.Document == this
                && overwrite.CanOverwrite
                && source.Key == overwrite.FilePath
                    ? overwrite.DiskText
                    : source.Value;
            VerifyRevision(source.Key, expected);
        }
    }

    /// <summary>
    /// Checks the authored file before staging a snapshot. Inherited files are resolved from the selected releases.
    /// </summary>
    internal void VerifyUnchangedTarget() => VerifyRevision(TargetPath, observedFiles[TargetPath]);

    /// <summary>
    /// Reports a conflict if a tracked file was created, changed or removed outside the editor.
    /// </summary>
    /// <param name="path">The tracked file.</param>
    /// <param name="expected">The observed contents, or null for an absent file.</param>
    private void VerifyRevision(string path, string expected)
    {
        string diskText = File.Exists(path) ? File.ReadAllText(path) : null;
        if (diskText != expected)
            throw new ContentPackEditorFileConflict(this, path, diskText).CreateError();
    }

    /// <summary>
    /// Accepts persistence while keeping inherited dependencies observed.
    /// </summary>
    internal void AcceptSave()
    {
        IsInherited = InheritsAll;
        observedFiles[TargetPath] = IsRemoved || InheritsAll ? null : authoredText;
        SavedText = text;
        savedAuthoredText = authoredText;
        IsDirty = false;
    }
}

/// <summary>
/// Identifies a file revision that conflicts with the editor's working state.
/// </summary>
internal sealed class ContentPackEditorFileConflict
{
    private static readonly object _errorKey = new();
    internal ContentPackEditorDocument Document { get; }
    internal string FilePath { get; }
    internal string DiskText { get; }
    internal bool CanOverwrite =>
        Document != null
        && string.Equals(FilePath, Document.TargetPath, StringComparison.OrdinalIgnoreCase)
        && !Document.IsRemoved
        && !Document.InheritsAll;

    /// <summary>
    /// Captures the conflicting source and the disk text presented for approval.
    /// </summary>
    /// <param name="document">The open XML document, when applicable.</param>
    /// <param name="filePath">The changed source file.</param>
    /// <param name="diskText">The observed XML text, when present.</param>
    internal ContentPackEditorFileConflict(
        ContentPackEditorDocument document,
        string filePath,
        string diskText
    )
    {
        Document = document;
        FilePath = filePath;
        DiskText = diskText;
    }

    /// <summary>
    /// Carries the conflict through the existing I/O error boundary.
    /// </summary>
    /// <returns>The file error with the conflicting revision.</returns>
    internal IOException CreateError()
    {
        var exception = new IOException("The file " + FilePath + " changed on disk.");
        exception.Data[_errorKey] = this;
        return exception;
    }

    /// <summary>
    /// Retrieves the disk conflict when it caused this operation to fail.
    /// </summary>
    /// <param name="exception">The reported error.</param>
    /// <returns>The captured file conflict, if present.</returns>
    internal static ContentPackEditorFileConflict FromException(Exception exception) =>
        exception?.Data[_errorKey] as ContentPackEditorFileConflict;
}

/// <summary>
/// Retains both authored intent and exact draft text across undo and redo.
/// </summary>
internal sealed class ContentPackEditorDocumentState
{
    internal string AuthoredText { get; }
    internal string Text { get; }
    internal string LastValidAuthoredText { get; }
    internal bool UsesSettingOverrides { get; }

    /// <summary>
    /// Captures a document editing state without reading its source files.
    /// </summary>
    /// <param name="authoredText">The authored layer or removed state.</param>
    /// <param name="text">The exact displayed draft.</param>
    /// <param name="lastValidAuthoredText">The preceding syntactically valid authored state.</param>
    /// <param name="usesSettingOverrides">Whether edits are authored as setting overrides.</param>
    internal ContentPackEditorDocumentState(
        string authoredText,
        string text,
        string lastValidAuthoredText,
        bool usesSettingOverrides
    )
    {
        AuthoredText = authoredText;
        Text = text;
        LastValidAuthoredText = lastValidAuthoredText;
        UsesSettingOverrides = usesSettingOverrides;
    }

    /// <summary>
    /// Checks whether two history states represent the same editing intent and draft.
    /// </summary>
    /// <param name="other">The state to compare.</param>
    /// <returns>True when the states match.</returns>
    internal bool Matches(ContentPackEditorDocumentState other) =>
        AuthoredText == other.AuthoredText
        && Text == other.Text
        && LastValidAuthoredText == other.LastValidAuthoredText
        && UsesSettingOverrides == other.UsesSettingOverrides;
}
