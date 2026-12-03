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

    public string DocumentAddress { get; }

    public string Section { get; }

    public string Message => exception.Message;

    /// <summary>
    /// Creates a navigable validation issue from a contextual field failure.
    /// </summary>
    /// <param name="exception">The contextual validation failure.</param>
    /// <param name="field">The authored field responsible for the failure.</param>
    /// <param name="fieldError">The concise message displayed beside the field.</param>
    public ContentEditorValidationIssue(
        Exception exception,
        ContentPackEditorField field,
        string fieldError
    )
        : this(exception, field?.Document.Address)
    {
        Field = field;
        FieldError = fieldError ?? throw new ArgumentNullException(nameof(fieldError));
    }

    /// <summary>
    /// Creates a link to an inspector section or to the authored XML for a document.
    /// </summary>
    /// <param name="exception">The contextual validation failure.</param>
    /// <param name="documentAddress">The logical content address, including for staged copies.</param>
    /// <param name="section">The editor tab, or null to open the authored XML.</param>
    public ContentEditorValidationIssue(
        Exception exception,
        string documentAddress,
        string section = null
    )
    {
        this.exception = exception ?? throw new ArgumentNullException(nameof(exception));
        DocumentAddress =
            documentAddress ?? throw new ArgumentNullException(nameof(documentAddress));
        Section = section;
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
    public static ContentEditorValidationIssue FromException(Exception exception) =>
        exception?.Data[_issueDataKey] as ContentEditorValidationIssue;
}
