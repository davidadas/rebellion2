using System.IO;
using System.Xml;
using UnityEngine;

/// <summary>
/// Compiles an engine schema once for a fixture and reads each sample independently.
/// </summary>
internal sealed class TestSchema
{
    private readonly XmlReaderSettings settings = new() { ValidationType = ValidationType.Schema };

    /// <summary>
    /// Loads the schema from the game checkout without opening an installed pack.
    /// </summary>
    /// <param name="fileName">The schema file name.</param>
    internal TestSchema(string fileName)
    {
        settings.Schemas.Add(
            null,
            Path.Combine(Application.dataPath, "Content", "Application", "Schemas", fileName)
        );
        settings.Schemas.Compile();
    }

    /// <summary>
    /// Reads the entire document so that invalid elements raise validation errors.
    /// </summary>
    /// <param name="xml">The sample document.</param>
    internal void Validate(string xml)
    {
        using StringReader source = new(xml);
        using XmlReader reader = XmlReader.Create(source, settings);
        while (reader.Read()) { }
    }
}
