using System;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Presents the final campaign snapshot until the player returns to the main menu.
/// </summary>
public sealed class VictoryScreenView : MonoBehaviour
{
    [SerializeField]
    private RawImage background;

    [SerializeField]
    private TextMeshProUGUI title;

    [SerializeField]
    private TextMeshProUGUI[] values;

    [SerializeField]
    private Button continueButton;

    private Texture placeholder;
    private Action onContinue;

    private void Awake()
    {
        if (
            background == null
            || title == null
            || values == null
            || values.Length != 10
            || Array.Exists(values, value => value == null)
            || continueButton == null
        )
            throw new MissingReferenceException(
                "The victory screen is missing its authored controls."
            );
        placeholder = background.texture;
        continueButton.onClick.AddListener(Continue);
    }

    private void OnDestroy()
    {
        if (continueButton != null)
            continueButton.onClick.RemoveListener(Continue);
    }

    internal void Show(VictorySummary summary, Texture artwork, Action completed)
    {
        if (summary == null)
            throw new ArgumentNullException(nameof(summary));
        onContinue = completed ?? throw new ArgumentNullException(nameof(completed));
        gameObject.SetActive(true);
        background.texture = artwork != null ? artwork : placeholder;
        title.text = summary.Faction switch
        {
            "Alliance" or "Rebel Alliance" => "Rebel Victory",
            "Empire" or "Galactic Empire" => "Imperial Victory",
            _ => summary.Faction + " Victory",
        };
        string difficulty = summary.Difficulty.ToString();
        if (summary.IsCustomGame)
            difficulty += " (Custom)";
        string[] entries =
        {
            summary.GamePack,
            summary.GalaxySize.ToString(),
            difficulty,
            summary.Day.ToString("N0", CultureInfo.CurrentCulture),
            summary.Seed.ToString(CultureInfo.InvariantCulture),
            summary.Planets.ToString("N0", CultureInfo.CurrentCulture),
            summary.ConstructionYards.ToString("N0", CultureInfo.CurrentCulture),
            summary.TrainingFacilities.ToString("N0", CultureInfo.CurrentCulture),
            summary.Shipyards.ToString("N0", CultureInfo.CurrentCulture),
            summary.FriendlyCaptives.ToString("N0", CultureInfo.CurrentCulture)
                + " / "
                + summary.OpposingCaptives.ToString("N0", CultureInfo.CurrentCulture),
        };
        for (int index = 0; index < entries.Length; index++)
            values[index].text = entries[index];
        EventSystem.current?.SetSelectedGameObject(continueButton.gameObject);
    }

    private void Continue()
    {
        Action completed = onContinue;
        onContinue = null;
        gameObject.SetActive(false);
        completed?.Invoke();
    }
}
