using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Renders one authored strategy dropdown row and emits its semantic selection.
/// </summary>
public sealed class StrategyDropdownItemView : MonoBehaviour
{
    [SerializeField]
    private Button button;

    [SerializeField]
    private RawImage itemImage;

    [SerializeField]
    private TextMeshProUGUI itemTextField;

    [SerializeField]
    private MissionOddsOverlayView missionOddsOverlay;

    [SerializeField]
    private bool preserveAuthoredImageRect;

    private float? nameRightInset;
    private RectInt imageSlot;
    private bool hasImageSlot;

    /// <summary>
    /// Raised when this row's authored button is selected.
    /// </summary>
    public event Action<StrategyDropdownItemView> Clicked;

    public int Index { get; private set; }

    /// <summary>
    /// Gets the authored row height in strategy source units.
    /// </summary>
    public int Height => UILayout.GetSourceRect(transform as RectTransform).height;

    /// <summary>
    /// Verifies authored references and binds the row button.
    /// </summary>
    private void Awake()
    {
        VerifyReferences();
        button.onClick.AddListener(HandleClicked);
    }

    /// <summary>
    /// Releases the row's authored button listener.
    /// </summary>
    private void OnDestroy()
    {
        if (button != null)
            button.onClick.RemoveListener(HandleClicked);
    }

    /// <summary>
    /// Assigns the row's stable visual index.
    /// </summary>
    /// <param name="index">The zero-based dropdown index.</param>
    public void SetIndex(int index)
    {
        Index = index;
    }

    /// <summary>
    /// Fits the label and button to the list viewport.
    /// </summary>
    /// <param name="width">The available viewport width.</param>
    internal void SetAvailableWidth(float width) =>
        UILayout.FitRowWidth(
            (RectTransform)transform,
            itemTextField.rectTransform,
            width,
            ref nameRightInset
        );

    /// <summary>
    /// Applies one complete dropdown-row presentation snapshot.
    /// </summary>
    /// <param name="data">The immutable row presentation.</param>
    public void Render(StrategyDropdownItemRenderData data)
    {
        if (data == null)
            throw new ArgumentNullException(nameof(data));

        VerifyReferences();
        if (preserveAuthoredImageRect)
        {
            RectInt crop =
                data.Texture == null
                    ? default
                    : new RectInt(0, 0, data.Texture.width, data.Texture.height);
            UILayout.SetCroppedImage(itemImage, data.Texture, crop, imageSlot);
        }
        else
            UILayout.SetHorizontallyCenteredImage(itemImage, data.Texture, imageSlot);
        UILayout.SetTextContent(itemTextField, data.Label, data.LabelColor);
        RenderMissionOdds(data.MissionOdds);
        gameObject.SetActive(true);
    }

    /// <summary>
    /// Emits this row's semantic selection.
    /// </summary>
    private void HandleClicked()
    {
        Clicked?.Invoke(this);
    }

    /// <summary>
    /// Renders the optional mission-planning overlay used by Mission Create rows.
    /// </summary>
    /// <param name="odds">The mission odds, or null for ordinary dropdown rows.</param>
    private void RenderMissionOdds(MissionOddsRenderData odds)
    {
        if (missionOddsOverlay == null)
        {
            if (odds != null)
                throw new MissingReferenceException($"{name}/MissionOddsOverlay is missing.");
            return;
        }

        missionOddsOverlay.Render(odds);
    }

    /// <summary>
    /// Verifies the complete authored row hierarchy and captures its image slot once.
    /// </summary>
    private void VerifyReferences()
    {
        if (button == null)
            throw new MissingReferenceException($"{name}/Button is missing.");
        if (itemImage == null)
            throw new MissingReferenceException($"{name}/ItemImage is missing.");
        if (itemTextField == null)
            throw new MissingReferenceException($"{name}/ItemTextField is missing.");

        if (!hasImageSlot)
        {
            imageSlot = UILayout.GetSourceRect(itemImage.rectTransform);
            hasImageSlot = true;
        }
    }
}

/// <summary>
/// Contains immutable presentation data for one shared strategy dropdown row.
/// </summary>
public sealed class StrategyDropdownItemRenderData
{
    public Texture Texture { get; }

    public string Label { get; }

    public Color32 LabelColor { get; }

    public MissionOddsRenderData MissionOdds { get; }

    /// <summary>
    /// Creates one complete dropdown-row presentation snapshot.
    /// </summary>
    /// <param name="texture">The displayed row image.</param>
    /// <param name="label">The displayed row label.</param>
    /// <param name="labelColor">The displayed label color.</param>
    /// <param name="missionOdds">Optional planning odds displayed over a mission icon.</param>
    public StrategyDropdownItemRenderData(
        Texture texture,
        string label,
        Color32 labelColor,
        MissionOddsRenderData missionOdds = null
    )
    {
        Texture = texture;
        Label = label ?? string.Empty;
        LabelColor = labelColor;
        MissionOdds = missionOdds;
    }
}
