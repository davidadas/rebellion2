using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Presents one reusable mod card with artwork and a short description.
/// </summary>
public sealed class ContentEditorModCardView : SelectableListRowView
{
    private const double _listingClickCooldownSeconds = 0.75;

    [SerializeField]
    private RawImage hitArea;

    [SerializeField]
    private Button primaryAction;

    [SerializeField]
    private Button activationAction;

    [SerializeField]
    private Button likeAction;

    [SerializeField]
    private RawImage artwork;

    [SerializeField]
    private TextMeshProUGUI initials;

    [SerializeField]
    private TextMeshProUGUI caption;

    [SerializeField]
    private TextMeshProUGUI author;

    [SerializeField]
    private TextMeshProUGUI description;

    [SerializeField]
    private TextMeshProUGUI popularity;

    private Action<string> select;
    private Action<string> install;
    private Action<string> openListing;
    private Action<ContentEditorModEntry> activate;
    private bool requiresInstallation;
    private bool bound;
    private string lastOpenedListing;
    private double listingClickAvailableAt;
    internal ContentEditorModEntry Entry { get; private set; }

    /// <summary>
    /// Binds a card without retaining a callback or image belonging to its previous package.
    /// </summary>
    /// <param name="index">The row position in the shared selectable list.</param>
    /// <param name="entry">The combined public listing and installation state.</param>
    /// <param name="interactive">Whether another operation permits selection.</param>
    /// <param name="operationsAvailable">Whether the controller can start an operation.</param>
    /// <param name="onSelect">The package-selection callback.</param>
    /// <param name="onInstall">The callback for installing the latest online release.</param>
    /// <param name="onOpenListing">Opens the public listing for the card's current package.</param>
    /// <param name="onActivate">Changes saved enablement for the Library card, when available.</param>
    /// <param name="texture">The cached package artwork, or null while loading.</param>
    internal void Render(
        int index,
        ContentEditorModEntry entry,
        bool interactive,
        bool operationsAvailable,
        Action<string> onSelect,
        Action<string> onInstall,
        Action<string> onOpenListing,
        Action<ContentEditorModEntry> onActivate,
        Texture2D texture
    )
    {
        ConfigureSelectableRow(index, hitArea);
        if (!bound)
        {
            primaryAction.onClick.AddListener(PerformPrimaryAction);
            likeAction.onClick.AddListener(OpenListing);
            activationAction.onClick.AddListener(ChangeEnablement);
            bound = true;
        }
        Entry = entry;
        select = onSelect;
        install = onInstall;
        openListing = onOpenListing;
        activate = onActivate;
        requiresInstallation =
            entry.Listing != null && (entry.Installation == null || entry.HasUpdate);
        ContentEditorAppearance.SetActionStyle(primaryAction, requiresInstallation);
        primaryAction.GetComponentInChildren<TMP_Text>(true).text =
            entry.HasUpdate ? "Update"
            : requiresInstallation ? "Install"
            : "Manage";
        caption.text = entry.Name;
        bool canShowActivation = activate != null && entry.IsModEnabled.HasValue;
        string state = entry.GetState(showEnablement: !canShowActivation);
        author.text =
            string.IsNullOrEmpty(entry.Author) ? state
            : !canShowActivation && entry.IsModEnabled.HasValue ? state + " · by " + entry.Author
            : string.IsNullOrEmpty(state) || !(entry.IsInstalled || entry.IsDeprecated)
                ? "by " + entry.Author
            : "by " + entry.Author + " · " + state;
        description.text = entry.Description;
        popularity.text = entry.Popularity;
        bool hasListing = !string.IsNullOrWhiteSpace(entry.Listing?.package_url);
        likeAction.gameObject.SetActive(hasListing);
        activationAction.gameObject.SetActive(canShowActivation);
        activationAction.GetComponentInChildren<TMP_Text>(true).text =
            entry.IsModEnabled == true ? "Disable" : "Enable";
        SetInteractable(interactive, operationsAvailable);
        initials.text = string.IsNullOrEmpty(entry.Name)
            ? "?"
            : entry.Name.Substring(0, Math.Min(2, entry.Name.Length)).ToUpperInvariant();
        SetArtwork(texture);
        gameObject.SetActive(true);
    }

    /// <summary>
    /// Applies a cache-owned icon without retaining a texture lifetime in the row.
    /// </summary>
    /// <param name="texture">The shared artwork, or null for the initial-letter fallback.</param>
    internal void SetArtwork(Texture2D texture)
    {
        artwork.texture = texture;
        artwork.enabled = texture != null;
        initials.gameObject.SetActive(texture == null);
    }

    /// <summary>
    /// Updates interaction while preserving the selected card's visual styling.
    /// </summary>
    /// <param name="value">Whether the row may be selected.</param>
    /// <param name="operationsAvailable">Whether the controller can start an operation.</param>
    internal void SetInteractable(bool value, bool operationsAvailable)
    {
        enabled = value;
        hitArea.raycastTarget = value;
        primaryAction.interactable = value && (!requiresInstallation || operationsAvailable);
        likeAction.interactable = value;
        activationAction.interactable =
            value && operationsAvailable && string.IsNullOrEmpty(Entry?.CompatibilityIssue);
    }

    /// <summary>
    /// Emits the current package identity through the one registered button callback.
    /// </summary>
    private void Select() => select?.Invoke(Entry.ID);

    /// <summary>
    /// Starts an installation or opens management for an already installed package.
    /// </summary>
    private void PerformPrimaryAction()
    {
        if (requiresInstallation)
            install?.Invoke(Entry.ID);
        else
            Select();
    }

    /// <summary>
    /// Opens the package represented by this card so the browser can handle its rating.
    /// </summary>
    private void OpenListing()
    {
        string url = Entry?.Listing?.package_url;
        if (!likeAction.IsInteractable() || string.IsNullOrWhiteSpace(url) || openListing == null)
            return;
        double now = Time.realtimeSinceStartupAsDouble;
        if (url == lastOpenedListing && now < listingClickAvailableAt)
            return;
        lastOpenedListing = url;
        listingClickAvailableAt = now + _listingClickCooldownSeconds;
        openListing(url);
    }

    /// <summary>
    /// Requests an enablement change for the package currently represented by the card.
    /// </summary>
    private void ChangeEnablement() => activate?.Invoke(Entry);

    /// <summary>
    /// Releases the button listener when the owning manager is destroyed.
    /// </summary>
    private void OnDestroy()
    {
        if (bound)
        {
            primaryAction.onClick.RemoveListener(PerformPrimaryAction);
            likeAction.onClick.RemoveListener(OpenListing);
            activationAction.onClick.RemoveListener(ChangeEnablement);
        }
    }
}
