using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>
/// Records the release and source of each dependency while an authored project is open.
/// Installed releases are identified by ID and version. A development copy also requires its folder.
/// </summary>
public sealed class ContentModBindings
{
    public IReadOnlyDictionary<string, string> Versions { get; }
    public IReadOnlyDictionary<string, string> Projects { get; }

    /// <summary>
    /// Captures the resolved dependencies without binding the editable mod's own version.
    /// </summary>
    /// <param name="mods">The active mods in the project's resolver.</param>
    /// <param name="projectID">Identity of the editable mod.</param>
    public ContentModBindings(IEnumerable<ContentModDefinition> mods, string projectID)
    {
        var dependencies = mods.Where(mod => mod.ID != projectID).ToArray();
        Versions = dependencies.ToDictionary(
            mod => mod.ID,
            mod => mod.Version,
            StringComparer.Ordinal
        );
        Projects = dependencies
            .Where(mod => mod.ProjectFolder != null)
            .ToDictionary(mod => mod.ID, mod => mod.ProjectFolder, StringComparer.Ordinal);
    }

    /// <summary>
    /// Restores the selection from a launch request, including older requests with only folder choices.
    /// </summary>
    /// <param name="versions">The dependency versions recorded for this launch.</param>
    /// <param name="projects">The chosen development folders.</param>
    public ContentModBindings(
        IReadOnlyDictionary<string, string> versions,
        IReadOnlyDictionary<string, string> projects
    )
    {
        Versions = versions ?? new Dictionary<string, string>(StringComparer.Ordinal);
        Projects = projects ?? new Dictionary<string, string>(StringComparer.Ordinal);
    }

    /// <summary>
    /// Uses Library choices only for dependencies that have not yet been resolved for this project.
    /// </summary>
    /// <param name="preferences">Development folders selected in the Library.</param>
    /// <returns>The working folders for this project and any newly requested dependencies.</returns>
    public IReadOnlyDictionary<string, string> WithPreferences(
        IReadOnlyDictionary<string, string> preferences
    )
    {
        if (preferences == null || preferences.Count == 0)
            return Projects;
        var folders = new Dictionary<string, string>(Projects, StringComparer.Ordinal);
        foreach (var pair in preferences)
            if (!Versions.ContainsKey(pair.Key))
                folders.TryAdd(pair.Key, pair.Value);
        return folders;
    }

    /// <summary>
    /// Checks the exact source for existing dependencies and leaves new requirements to the resolver.
    /// </summary>
    /// <param name="mod">An available installation or development copy.</param>
    /// <returns>Whether this release can participate in the editing session.</returns>
    internal bool Allows(ContentModDefinition mod)
    {
        bool pinned = Versions.TryGetValue(mod.ID, out string version);
        bool draft = Projects.TryGetValue(mod.ID, out string folder);
        return (!pinned || version == mod.Version)
            && (!(pinned || draft) || folder == mod.ProjectFolder);
    }
}
