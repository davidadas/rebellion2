using System;
using System.Linq;
using System.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Summarizes the missing game packs and asks for sources only where a choice is needed.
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
    private Button ready;

    [SerializeField]
    private TMP_Text disclosure;

    [SerializeField]
    private Button attention;

    [SerializeField]
    private ScrollAreaLayout scroll;

    [SerializeField]
    private ContentEditorPackSourceRowView rowTemplate;

    [SerializeField]
    private Button partial;

    [SerializeField]
    private Button install;

    [SerializeField]
    private Button cancel;

    private ListView<ContentEditorPackSourceRowView> list;
    private Source[] sources;
    private Source[] editing;
    private (ThunderstorePackage Package, ThunderstorePackageVersion Release)[] options;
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
        internal string PackageReference;
        internal bool Rejected;
        internal string Label => PackageReference ?? $"{Required.ID}  {Required.Version}";
        internal ThunderstorePackage Package;
        internal ThunderstorePackageVersion Release;
        internal string Archive;
        internal (ThunderstorePackage Package, ThunderstorePackageVersion Release)[] Matches;
        internal bool Selected => Release != null || Archive != null;

        /// <summary>
        /// Keeps an invalid match out of automatic selection until the user chooses another source.
        /// </summary>
        internal void Reject()
        {
            Rejected = true;
            Package = null;
            Release = null;
            Archive = null;
        }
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
        cancel.onClick.AddListener(Back);
        install.onClick.AddListener(Continue);
        partial.onClick.AddListener(Install);
        ready.onClick.AddListener(() => Summary(!scroll.gameObject.activeSelf));
        attention.onClick.AddListener(Resolve);
    }

    /// <summary>
    /// Prefers recorded sources and local files, then suggests only unique catalog matches.
    /// Installation still verifies the native pack identities in the selected archives.
    /// </summary>
    /// <param name="draft">Missing identities and any previously selected sources.</param>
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
        options = catalog
            .OrderBy(p => p.full_name, StringComparer.OrdinalIgnoreCase)
            .SelectMany(p => p.versions.Select(v => (Package: p, Release: v)))
            .ToArray();
        var matches = options.ToLookup(o =>
            (ContentEditorModCatalog.MatchKey(o.Package.name), o.Release.version_number)
        );
        var releases = options.ToDictionary(o => (o.Package.full_name, o.Release.version_number));
        var exact = options.ToLookup(
            o => o.Package.full_name + "-" + o.Release.version_number,
            StringComparer.Ordinal
        );
        foreach (Source source in sources)
        {
            source.Matches =
                source.PackageReference != null
                    ? exact[source.PackageReference].ToArray()
                    : matches[
                        (
                            ContentEditorModCatalog.MatchKey(source.Required.ID),
                            source.Required.Version
                        )
                    ]
                        .ToArray();
            if (source.Archive != null || source.Rejected)
                continue;
            if (source.Release != null)
            {
                releases.TryGetValue(
                    (source.Package.full_name, source.Release.version_number),
                    out var current
                );
                (source.Package, source.Release) = current;
            }
            else if (source.Matches.Length == 1)
                (source.Package, source.Release) = source.Matches[0];
        }
        gameObject.SetActive(true);
        transform.SetAsLastSibling();
        if (sources.Any(source => source.Rejected))
            Resolve();
        else
            Summary();
    }

    /// <summary>
    /// Presents the counts and optionally shows the chosen sources for inspection.
    /// </summary>
    /// <param name="showReady">Whether to show the selected releases. Partial installs default to expanded.</param>
    private void Summary(bool? showReady = null)
    {
        editing = null;
        var selected = sources.Where(s => s.Selected).ToArray();
        int missing = sources.Length - selected.Length;
        int local = selected.Count(s => s.Archive != null);
        bool distribution = sources[0].PackageReference != null;
        bool canInstallPart = selected.Length > 0 && missing > 0 && !distribution;
        bool expanded = showReady ?? canInstallPart;
        string noun = distribution ? "package" : "pack";
        string unit = distribution ? "package" : "game pack";
        heading.text =
            sources.Length == 1 ? $"1 missing {unit}" : $"{sources.Length} missing {unit}s";
        ready.gameObject.SetActive(selected.Length > 0);
        ready.GetComponentInChildren<TMP_Text>(true).text =
            local == 0
                ? $"{selected.Length} ready to download"
                : $"{selected.Length} ready to install";
        disclosure.text = expanded ? $"Hide {noun}s  >" : $"View {noun}s  >";
        attention.gameObject.SetActive(missing > 0);
        attention.GetComponentInChildren<TMP_Text>(true).text =
            missing == 1 ? "1 needs your attention" : $"{missing} need your attention";
        status.text =
            missing == 0 ? $"The editor will verify every {noun} before installing it."
            : distribution ? "Choose a ZIP for each unavailable package release."
            : expanded ? "Install the ready packs now or choose the remaining sources."
            : "Choose a release or a local ZIP for each unresolved pack.";
        cancel.GetComponentInChildren<TMP_Text>().text = "Cancel";
        partial.gameObject.SetActive(expanded && canInstallPart);
        partial.GetComponentInChildren<TMP_Text>(true).text =
            selected.Length == 1 ? "Install 1 pack" : $"Install {selected.Length} packs";
        install.interactable = true;
        install.GetComponentInChildren<TMP_Text>().text =
            missing == 0
                ? local == 0
                    ? "Download and continue"
                    : "Install and continue"
                : missing == 1
                    ? $"Resolve 1 {noun}"
                    : $"Resolve {missing} {noun}s";
        int y = selected.Length > 0 ? 134 : 76;
        y += RenderList(expanded ? selected : Array.Empty<Source>(), y);
        UILayout.SetSourceRect((RectTransform)attention.transform, 28, y, 564, 56);
        Layout(y + (missing > 0 ? 56 : 0));
    }

    /// <summary>
    /// Opens the source chooser for the outstanding requirements.
    /// </summary>
    private void Resolve() => Edit(sources.Where(s => !s.Selected).ToArray());

    /// <summary>
    /// Shows only unresolved packs or a single source the user wants to change.
    /// </summary>
    /// <param name="items">The requirements to edit together.</param>
    private void Edit(Source[] items)
    {
        editing = items;
        heading.text =
            items.Length == 1
                ? "Choose a source"
                : $"Choose sources for {items.Length} {(items[0].PackageReference == null ? "packs" : "packages")}";
        ready.gameObject.SetActive(false);
        attention.gameObject.SetActive(false);
        partial.gameObject.SetActive(false);
        cancel.GetComponentInChildren<TMP_Text>().text = "Back";
        install.GetComponentInChildren<TMP_Text>().text = "Review selection";
        Layout(76 + RenderList(items, 76));
        RefreshSelection();
    }

    /// <summary>
    /// Displays compact release details or the controls for choosing sources.
    /// </summary>
    /// <param name="items">The visible sources.</param>
    /// <param name="top">The upper edge of the list.</param>
    /// <returns>Height occupied by the list.</returns>
    private int RenderList(Source[] items, int top)
    {
        list.Clear();
        scroll.gameObject.SetActive(items.Length > 0);
        if (items.Length == 0)
            return 0;
        int pitch = editing == null ? 58 : 114;
        int height = Math.Min(items.Length * pitch, editing == null ? 232 : 342);
        UILayout.SetSourceRect((RectTransform)scroll.transform, 28, top, 564, height);
        list.Render(
            items,
            items.Length * pitch,
            42,
            true,
            pitch,
            (row, source, _) =>
            {
                if (editing == null)
                    row.ShowRelease(source, () => Edit(new[] { source }));
                else
                    row.Render(
                        source,
                        source.PackageReference == null ? options : source.Matches,
                        RefreshSelection,
                        PickArchive
                    );
            }
        );
        return height;
    }

    /// <summary>
    /// Sizes the dialog around the visible rows and the footer.
    /// </summary>
    /// <param name="bottom">The lower edge of the last row.</param>
    private void Layout(int bottom)
    {
        UILayout.SetSourceRect(status.rectTransform, 28, bottom + 8, 564, 30);
        panel.sizeDelta = new Vector2(620, bottom + 126);
        OnRectTransformDimensionsChange();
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
    /// Only choices on the current form enable review. Exact package releases stay together.
    /// </summary>
    private void RefreshSelection()
    {
        int count = sources.Count(s => s.Selected);
        bool packs = sources[0].PackageReference == null;
        install.interactable = packs ? editing.Any(s => s.Selected) : editing.All(s => s.Selected);
        status.text =
            sources.Length > 1
                ? $"{count} of {sources.Length} {(packs ? "packs" : "packages")} ready for review."
                : string.Empty;
    }

    /// <summary>
    /// Attaches a local archive only while its originating source chooser is still open.
    /// </summary>
    /// <param name="row">The pack whose archive is being chosen.</param>
    private async void PickArchive(ContentEditorPackSourceRowView row)
    {
        var original = editing;
        try
        {
            string path = await chooseArchive();
            if (this != null && original == editing && !string.IsNullOrEmpty(path))
                row.SelectArchive(path);
        }
        catch (Exception error)
        {
            if (this != null && original == editing)
                status.text = error.Message;
        }
    }

    /// <summary>
    /// Shows the chosen sources together before allowing an install.
    /// </summary>
    private void Continue()
    {
        if (editing != null)
            Summary(true);
        else if (sources.All(s => s.Selected))
            Install();
        else
            Resolve();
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
    /// Returns to the summary or cancels the review.
    /// </summary>
    private void Back()
    {
        if (editing != null)
            Summary();
        else
            Hide();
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
        editing = null;
        options = null;
        list?.Clear();
    }

    /// <summary>
    /// Closes a dropdown before leaving its chooser or dismissing the dialog.
    /// </summary>
    /// <returns>Whether the dialog handled cancellation.</returns>
    public bool TryCancel()
    {
        if (!IsOpen)
            return false;
        if (!list.Rows.Any(row => row.CloseDropdown()))
            Back();
        return true;
    }
}
