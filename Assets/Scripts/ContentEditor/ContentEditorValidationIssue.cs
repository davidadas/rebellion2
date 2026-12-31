using System;

/// <summary>
/// Carries an authoring failure and the place where it can be corrected.
/// </summary>
internal sealed class ContentEditorValidationIssue
{
    private static readonly object _issueDataKey = new object();

    private readonly Exception exception;

    public ContentPackEditorField Field { get; }

    public string FieldError { get; }
    internal string MediaAddress { get; }

    public string DocumentAddress { get; }

    public string Section { get; }

    internal string EventRecordKey { get; }

    internal (int Line, int Column)? XmlLocation { get; }

    public string Message => exception.Message;
    internal bool BlocksSave { get; }

    /// <summary>
    /// Creates a navigable validation issue from a contextual field failure.
    /// </summary>
    /// <param name="exception">The contextual validation failure.</param>
    /// <param name="field">The authored field responsible for the failure.</param>
    /// <param name="fieldError">The concise message displayed beside the field.</param>
    /// <param name="mediaAddress">The specific recording that failed validation, if known.</param>
    public ContentEditorValidationIssue(
        Exception exception,
        ContentPackEditorField field,
        string fieldError,
        string mediaAddress = null
    )
        : this(exception, field?.Document.Address)
    {
        Field = field;
        MediaAddress = mediaAddress?.Trim().Replace('\\', '/');
        FieldError = fieldError ?? throw new ArgumentNullException(nameof(fieldError));
    }

    /// <summary>
    /// Creates a link to an inspector section or to the authored XML for a document.
    /// </summary>
    /// <param name="exception">The contextual validation failure.</param>
    /// <param name="documentAddress">The logical content address, or null when no location is known.</param>
    /// <param name="section">The editor tab, or null to open the authored XML.</param>
    /// <param name="blocksSave">Whether the document must be corrected before saving.</param>
    /// <param name="eventRecordKey">The event to open on the canvas, if applicable.</param>
    /// <param name="xmlLocation">The location of the affected member in formatted authored XML.</param>
    public ContentEditorValidationIssue(
        Exception exception,
        string documentAddress = null,
        string section = null,
        bool blocksSave = false,
        string eventRecordKey = null,
        (int Line, int Column)? xmlLocation = null
    )
    {
        this.exception = exception ?? throw new ArgumentNullException(nameof(exception));
        DocumentAddress = documentAddress;
        Section = section;
        BlocksSave = blocksSave;
        EventRecordKey = eventRecordKey;
        XmlLocation = xmlLocation;
    }

    /// <summary>
    /// Preserves a known correction target while retaining save restrictions from wrapping failures.
    /// </summary>
    /// <param name="source">The issue whose target and message are retained.</param>
    /// <param name="blocksSave">The combined save restriction.</param>
    private ContentEditorValidationIssue(ContentEditorValidationIssue source, bool blocksSave)
    {
        exception = source.exception;
        Field = source.Field;
        FieldError = source.FieldError;
        MediaAddress = source.MediaAddress;
        DocumentAddress = source.DocumentAddress;
        Section = source.Section;
        EventRecordKey = source.EventRecordKey;
        XmlLocation = source.XmlLocation;
        BlocksSave = blocksSave;
    }

    /// <summary>
    /// Retains the correction link when the failure propagates through the operation's error handler.
    /// </summary>
    /// <returns>The original exception carrying this issue.</returns>
    public Exception AttachToException()
    {
        exception.Data[_issueDataKey] = this;
        return exception;
    }

    /// <summary>
    /// Gets the correction link attached at the validation boundary.
    /// </summary>
    /// <param name="exception">The reported failure.</param>
    /// <returns>The validation issue, or null for an error without an authoring target.</returns>
    public static ContentEditorValidationIssue FromException(Exception exception)
    {
        ContentEditorValidationIssue first = null;
        ContentEditorValidationIssue target = null;
        bool blocksSave = false;
        for (Exception current = exception; current != null; current = current.InnerException)
            if (current.Data[_issueDataKey] is ContentEditorValidationIssue issue)
            {
                first ??= issue;
                if (
                    issue.DocumentAddress != null
                    && (target == null || target.Field == null && issue.Field != null)
                )
                    target = issue;
                blocksSave |= issue.BlocksSave;
            }
        ContentEditorValidationIssue result = target ?? first;
        return result != null && blocksSave != result.BlocksSave
            ? new ContentEditorValidationIssue(result, blocksSave)
            : result;
    }
}
