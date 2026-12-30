/// <summary>
/// Reads gameplay assembly metadata without executing user code in the content editor.
/// </summary>
internal interface IModAssemblyInspector
{
    /// <summary>
    /// Requires a single usable gameplay mod entry point in a staged file.
    /// </summary>
    /// <param name="file">The file about to be published or tested.</param>
    void Validate(string file);
}
