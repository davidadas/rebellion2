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

    [SerializeField]
    private Button change;
    private ContentEditorPackRecoveryView.Source source;
    private (ThunderstorePackage Package, ThunderstorePackageVersion Release)[] choices;
    private Action changed;
    private Action<ContentEditorPackSourceRowView> pick;

    /// <summary>
    /// Displays a proposed source without allocating a release picker for it.
    /// </summary>
    /// <param name="draft">The selected source.</param>
    /// <param name="edit">Opens the source chooser for this pack.</param>
    internal void ShowRelease(ContentEditorPackRecoveryView.Source draft, Action edit)
    {
        identity.text = draft.Label;
        version.text =
            draft.Archive != null
                ? Path.GetFileName(draft.Archive)
                : $"{draft.Package.full_name}  {draft.Release.version_number}";
        release.gameObject.SetActive(false);
        archive.gameObject.SetActive(false);
        change.onClick.AddListener(() => edit());
    }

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
        change.gameObject.SetActive(false);
        identity.text = source.Label;
        choices = source.Matches.Length == 0 ? options : source.Matches.Union(options).ToArray();
        archive.onClick.AddListener(Browse);
        gameObject.SetActive(true);
        release.gameObject.SetActive(choices.Length > 0);
        if (choices.Length == 0)
        {
            UILayout.SetSourceRect((RectTransform)archive.transform, 16, 59, 148, 40);
            RefreshSource();
            return;
        }
        release.ClearOptions();
        release.AddOptions(
            choices
                .Select(o => o.Package.full_name + "  " + o.Release.version_number)
                .Prepend("Choose release")
                .ToList()
        );
        int selected =
            Array.FindIndex(
                choices,
                o =>
                    o.Package.full_name == source.Package?.full_name
                    && o.Release.version_number == source.Release?.version_number
            ) + 1;
        release.SetValueWithoutNotify(selected);
        RefreshSource();
        release.onValueChanged.AddListener(Select);
    }

    /// <summary>
    /// Replaces the online source with a local archive.
    /// </summary>
    /// <param name="path">The selected ZIP file.</param>
    internal void SelectArchive(string path)
    {
        source.Rejected = false;
        source.Archive = path;
        source.Package = null;
        source.Release = null;
        RefreshSource();
        changed();
    }

    /// <summary>
    /// Updates the source guidance and shows the current filename after a choice or a retry.
    /// </summary>
    private void RefreshSource()
    {
        if (choices.Length == 0)
        {
            archive.GetComponentInChildren<TMP_Text>().text =
                source.Archive == null ? "Choose ZIP…" : "Change ZIP…";
            version.text =
                source.Rejected ? "Source failed verification. Choose another ZIP."
                : source.Archive != null ? Path.GetFileName(source.Archive)
                : source.PackageReference != null ? "Choose the ZIP for this exact package release."
                : "Choose a ZIP containing this game pack.";
            return;
        }

        if (source.Archive != null)
        {
            if (release.options.Count == choices.Length + 1)
                release.options.Add(new TMP_Dropdown.OptionData());
            release.options[^1].text = Path.GetFileName(source.Archive);
            release.SetValueWithoutNotify(release.options.Count - 1);
        }
        else if (release.options.Count > choices.Length + 1)
            release.options.RemoveAt(choices.Length + 1);
        release.RefreshShownValue();
        version.text =
            source.Rejected ? "Source failed verification. Choose another source."
            : source.Selected ? "The editor will verify this source before installation."
            : source.PackageReference != null ? "Use this exact release or choose its ZIP."
            : source.Matches.Length > 1
                ? $"{source.Matches.Length} packages match this name and version."
            : source.Matches.Length == 1 ? "Choose a release or a local ZIP."
            : "No exact match. Choose another release or a local ZIP.";
    }

    /// <summary>
    /// Clears the current selection or records the selected community release.
    /// </summary>
    /// <param name="index">One-based release choice, with zero for no selection.</param>
    private void Select(int index)
    {
        if (index > choices.Length)
            return;
        source.Rejected = false;
        source.Archive = null;
        (source.Package, source.Release) = index == 0 ? default : choices[index - 1];
        RefreshSource();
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
