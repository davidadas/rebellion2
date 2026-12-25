using System;
using System.IO;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Pairs one required game pack with a community release or a local ZIP.
/// </summary>
public sealed class ContentEditorPackSourceRowView : MonoBehaviour
{
    [SerializeField]
    private TMP_Text identity;

    [SerializeField]
    private TMP_Text version;

    [SerializeField]
    private TMP_Dropdown release;

    [SerializeField]
    private Button archive;
    private ContentEditorPackRecoveryView.Source source;
    private (ThunderstorePackage Package, ThunderstorePackageVersion Release)[] choices;
    private Action changed;
    private Action<ContentEditorPackSourceRowView> pick;
    private int suggestion;
    internal bool CanMatch => !source.Selected && suggestion > 0;

    /// <summary>
    /// Shows the pack release separately from the distribution release that might supply it.
    /// </summary>
    /// <param name="draft">Source selection retained until installation or dismissal.</param>
    /// <param name="options">Releases from the local catalog snapshot.</param>
    /// <param name="refresh">Updates the summary after a selection.</param>
    /// <param name="choose">Opens the ZIP picker for this row.</param>
    internal void Render(
        ContentEditorPackRecoveryView.Source draft,
        (ThunderstorePackage Package, ThunderstorePackageVersion Release)[] options,
        Action refresh,
        Action<ContentEditorPackSourceRowView> choose
    )
    {
        source = draft;
        changed = refresh;
        pick = choose;
        identity.text = source.Required.ID;
        version.text = source.Required.Version;
        choices = options;
        var matches = options
            .Select((item, index) => (item, index))
            .Where(pair =>
                string.Equals(
                    pair.item.Package.name.Replace('_', '-'),
                    source.Required.ID.Replace('_', '-'),
                    StringComparison.OrdinalIgnoreCase
                )
                && pair.item.Release.version_number == source.Required.Version
            )
            .ToArray();
        suggestion = matches.Length == 1 ? matches[0].index + 1 : 0;
        release.ClearOptions();
        release.AddOptions(
            options
                .Select(o => o.Package.full_name + "  " + o.Release.version_number)
                .Prepend("Choose release")
                .ToList()
        );
        int selected =
            Array.FindIndex(
                options,
                o =>
                    o.Package.full_name == source.Package?.full_name
                    && o.Release.version_number == source.Release?.version_number
            ) + 1;
        if (selected == 0 && source.Release != null)
        {
            source.Package = null;
            source.Release = null;
        }
        release.SetValueWithoutNotify(selected);
        if (source.Archive != null)
            SelectArchive(source.Archive);
        release.RefreshShownValue();
        release.onValueChanged.AddListener(Select);
        archive.onClick.AddListener(Browse);
        gameObject.SetActive(true);
    }

    /// <summary>
    /// Suggests a matching source for review without authorizing a download.
    /// </summary>
    internal void MatchName()
    {
        if (CanMatch)
            release.value = suggestion;
    }

    /// <summary>
    /// Replaces the online source with a local archive.
    /// </summary>
    /// <param name="path">The selected ZIP file.</param>
    internal void SelectArchive(string path)
    {
        source.Archive = path;
        source.Package = null;
        source.Release = null;
        if (release.options.Count == choices.Length + 1)
            release.options.Add(new TMP_Dropdown.OptionData());
        release.options[^1].text = Path.GetFileName(path);
        release.SetValueWithoutNotify(release.options.Count - 1);
        release.RefreshShownValue();
    }

    /// <summary>
    /// Clears the current selection or records the selected community release.
    /// </summary>
    /// <param name="index">One-based release choice, with zero for no selection.</param>
    private void Select(int index)
    {
        if (index > choices.Length)
            return;
        source.Archive = null;
        if (release.options.Count > choices.Length + 1)
            release.options.RemoveAt(choices.Length + 1);
        (source.Package, source.Release) = index == 0 ? default : choices[index - 1];
        changed();
    }

    /// <summary>
    /// Requests a local source for the current native requirement.
    /// </summary>
    private void Browse() => pick(this);

    /// <summary>
    /// Closes the active dropdown when Escape is pressed.
    /// </summary>
    /// <returns>Whether an open list consumed the request.</returns>
    internal bool CloseDropdown()
    {
        if (!release.IsExpanded)
            return false;
        release.Hide();
        return true;
    }
}
