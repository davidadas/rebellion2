using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Reviews the known missing releases together before the installer changes the library.
/// </summary>
public sealed class ContentEditorPackRecoveryView : MonoBehaviour, ICancelable
{
    [SerializeField]
    private RectTransform panel;

    [SerializeField]
    private TMP_Text heading;

    [SerializeField]
    private TMP_Text status;

    [SerializeField]
    private ScrollAreaLayout scroll;

    [SerializeField]
    private ContentEditorPackSourceRowView rowTemplate;

    [SerializeField]
    private Button match;

    [SerializeField]
    private Button install;

    [SerializeField]
    private Button cancel;
    private ListView<ContentEditorPackSourceRowView> list;
    private Source[] sources;
    private Action<Source[]> approved;
    private Func<Task<string>> chooseArchive;
    private float zoom = 1;
    internal bool IsOpen => gameObject.activeSelf;

    /// <summary>
    /// Holds a draft selection independently of the scroll row and the installation receipts.
    /// </summary>
    internal sealed class Source
    {
        internal ContentPackDependency Required;
        internal ThunderstorePackage Package;
        internal ThunderstorePackageVersion Release;
        internal string Archive;
        internal bool Selected => Release != null || Archive != null;
    }

    /// <summary>
    /// Initializes the controls once for both inactive prefabs and live editor pages.
    /// </summary>
    private void Bind()
    {
        if (list != null)
            return;
        list = new ListView<ContentEditorPackSourceRowView>(
            scroll.ScrollArea,
            rowTemplate,
            "RequiredPack"
        );
        cancel.onClick.AddListener(Hide);
        install.onClick.AddListener(Install);
        match.onClick.AddListener(MatchNames);
    }

    /// <summary>
    /// Presents one source choice per missing native pack with recorded releases already selected.
    /// </summary>
    /// <param name="draft">The missing identities and any previously selected sources.</param>
    /// <param name="catalog">Available community releases.</param>
    /// <param name="picker">Local ZIP picker.</param>
    /// <param name="accept">Receives the approved sources only.</param>
    internal void Show(
        Source[] draft,
        ThunderstorePackage[] catalog,
        Func<Task<string>> picker,
        Action<Source[]> accept
    )
    {
        Bind();
        if (IsOpen)
            Hide();
        sources = draft;
        approved = accept;
        chooseArchive = picker;
        heading.text =
            sources.Length == 1 ? "1 missing game pack" : $"{sources.Length} missing game packs";
        gameObject.SetActive(true);
        transform.SetAsLastSibling();
        OnRectTransformDimensionsChange();
        var options = catalog
            .OrderBy(p => p.full_name, StringComparer.OrdinalIgnoreCase)
            .SelectMany(p => p.versions.Select(v => (Package: p, Release: v)))
            .ToArray();
        list.Render(
            sources,
            sources.Length * 58,
            42,
            true,
            58,
            (row, source, index) => row.Render(source, options, Refresh, PickArchive)
        );
        Refresh();
    }

    /// <summary>
    /// Fills only unique name and version matches after an explicit request for suggestions.
    /// </summary>
    private void MatchNames()
    {
        foreach (var row in list.Rows.Where(row => row.gameObject.activeSelf))
            row.MatchName();
        Refresh();
    }

    /// <summary>
    /// Fits the panel to the current editor scale and window.
    /// </summary>
    /// <param name="value">The editor zoom.</param>
    internal void SetZoom(float value)
    {
        zoom = value;
        if (IsOpen)
            OnRectTransformDimensionsChange();
    }

    /// <summary>
    /// Refits the overlay after a viewport change.
    /// </summary>
    private void OnRectTransformDimensionsChange()
    {
        if (panel != null)
            UILayout.FitPanel(panel, preferredScale: zoom);
    }

    /// <summary>
    /// Counts the selected requirements, allowing a partial repair when some sources are unknown.
    /// </summary>
    private void Refresh()
    {
        int count = sources.Count(s => s.Selected);
        status.text = $"{count} of {sources.Length} selected";
        install.interactable = count > 0;
        install.GetComponentInChildren<TMP_Text>().text =
            count == sources.Length ? "Install and continue" : "Install selected";
        match.interactable = list.Rows.Any(r => r.gameObject.activeSelf && r.CanMatch);
    }

    /// <summary>
    /// Attaches a local archive only while the originating review is still open.
    /// </summary>
    /// <param name="row">The pack whose archive is being chosen.</param>
    private async void PickArchive(ContentEditorPackSourceRowView row)
    {
        var original = sources;
        try
        {
            string path = await chooseArchive();
            if (this != null && original == sources && !string.IsNullOrEmpty(path))
            {
                row.SelectArchive(path);
                Refresh();
            }
        }
        catch (Exception error)
        {
            if (this != null && original == sources)
                status.text = error.Message;
        }
    }

    /// <summary>
    /// Dismisses the review before handing the chosen releases to the transaction.
    /// </summary>
    private void Install()
    {
        var accept = approved;
        var selected = sources.Where(s => s.Selected).ToArray();
        Hide();
        accept(selected);
    }

    /// <summary>
    /// Closes the review and abandons its pending continuation.
    /// </summary>
    internal void Hide()
    {
        gameObject.SetActive(false);
        approved = null;
        chooseArchive = null;
        sources = null;
        list?.Clear();
    }

    /// <summary>
    /// Gives an expanded release selector the first opportunity to consume Escape.
    /// </summary>
    /// <returns>Whether the dialog handled cancellation.</returns>
    public bool TryCancel()
    {
        if (!IsOpen)
            return false;
        if (!list.Rows.Any(row => row.CloseDropdown()))
            Hide();
        return true;
    }
}
