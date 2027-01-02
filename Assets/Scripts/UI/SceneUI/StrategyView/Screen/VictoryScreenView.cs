using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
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
    private Image summaryPanel;

    [SerializeField]
    private Image snapshotPanel;

    [SerializeField]
    private Image[] tablePanels;

    [SerializeField]
    private Outline[] frameOutlines;

    [SerializeField]
    private Image[] accentBars;

    [SerializeField]
    private Image[] headerBars;

    [SerializeField]
    private TextMeshProUGUI[] labels;

    [SerializeField]
    private TextMeshProUGUI[] headings;

    [SerializeField]
    private TextMeshProUGUI[] values;

    [SerializeField]
    private ScrollRect historyScroll;

    [SerializeField]
    private ScrollRect missionScroll;

    [SerializeField]
    private Button continueButton;

    private Texture placeholder;
    private Action onContinue;
    private Color tableHeaderColor;
    private Color separatorColor;

    /// <summary>
    /// Validates and connects the authored controls.
    /// </summary>
    private void Awake()
    {
        if (
            background == null
            || title == null
            || summaryPanel == null
            || snapshotPanel == null
            || tablePanels == null
            || tablePanels.Length != 2
            || Array.Exists(tablePanels, item => item == null)
            || frameOutlines == null
            || frameOutlines.Length != 5
            || Array.Exists(frameOutlines, item => item == null)
            || accentBars == null
            || accentBars.Length != 2
            || Array.Exists(accentBars, item => item == null)
            || headerBars == null
            || headerBars.Length != 2
            || Array.Exists(headerBars, item => item == null)
            || labels == null
            || labels.Length != 10
            || Array.Exists(labels, item => item == null)
            || headings == null
            || headings.Length != 2
            || Array.Exists(headings, item => item == null)
            || values == null
            || values.Length != 10
            || Array.Exists(values, value => value == null)
            || historyScroll == null
            || missionScroll == null
            || continueButton == null
        )
            throw new MissingReferenceException(
                "The victory screen is missing its authored controls."
            );
        placeholder = background.texture;
        continueButton.onClick.AddListener(Continue);
    }

    /// <summary>
    /// Disconnects the continue button when the view is destroyed.
    /// </summary>
    private void OnDestroy()
    {
        if (continueButton != null)
            continueButton.onClick.RemoveListener(Continue);
    }

    /// <summary>
    /// Displays a finished campaign and its optional faction artwork.
    /// </summary>
    /// <param name="summary">The captured campaign results.</param>
    /// <param name="artwork">The faction artwork, or null for the placeholder.</param>
    /// <param name="completed">The action to invoke when the player continues.</param>
    internal void Show(VictorySummary summary, Texture artwork, Action completed)
    {
        if (summary == null)
            throw new ArgumentNullException(nameof(summary));
        onContinue = completed ?? throw new ArgumentNullException(nameof(completed));
        gameObject.SetActive(true);
        background.texture = artwork != null ? artwork : placeholder;
        ApplyFactionStyle(summary);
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
        Canvas.ForceUpdateCanvases();
        PopulateTables(summary);
        EventSystem.current?.SetSelectedGameObject(continueButton.gameObject);
    }

    /// <summary>
    /// Builds the faction and mission tables from the captured results.
    /// </summary>
    /// <param name="summary">The captured results.</param>
    private void PopulateTables(VictorySummary summary)
    {
        Clear(historyScroll.content);
        Clear(missionScroll.content);
        if (summary.Factions.Count == 0)
        {
            AddRow(
                historyScroll,
                new[] { summary.HistoryStatus },
                new[] { Width(historyScroll) },
                0,
                false
            );
            SizeContent(historyScroll, Width(historyScroll), 40);
            AddRow(
                missionScroll,
                new[] { summary.HistoryStatus },
                new[] { Width(missionScroll) },
                0,
                false
            );
            SizeContent(missionScroll, Width(missionScroll), 40);
            return;
        }

        string[] labels =
        {
            "Battles won",
            "Ships destroyed",
            "Faction officers captured",
            "Faction officers killed",
            "Resources mined (gross)",
            "Resources refined (gross)",
            "Resources used (raw material refined)",
        };
        float[] historyWidths = ColumnWidths(historyScroll, summary.Factions.Count, 0.48f);
        float historyY = 0;
        if (!string.IsNullOrEmpty(summary.HistoryStatus))
            historyY += AddRow(
                historyScroll,
                new[] { summary.HistoryStatus },
                new[] { historyWidths.Sum() },
                historyY,
                false
            );
        historyY += AddRow(
            historyScroll,
            new[] { "Statistic" }
                .Concat(summary.Factions.Select(faction => faction.Name))
                .ToArray(),
            historyWidths,
            historyY,
            true
        );
        for (int index = 0; index < labels.Length; index++)
        {
            int row = index;
            historyY += AddRow(
                historyScroll,
                new[] { labels[index] }
                    .Concat(summary.Factions.Select(faction => faction.Values[row]))
                    .ToArray(),
                historyWidths,
                historyY,
                false
            );
        }
        historyY +=
            AddRow(
                historyScroll,
                new[] { "Manufacturing consumption is not currently tracked." },
                new[] { historyWidths.Sum() },
                historyY + 6,
                false
            ) + 6;
        SizeContent(historyScroll, historyWidths.Sum(), historyY);

        float[] missionWidths = ColumnWidths(missionScroll, summary.Factions.Count, 0.33f);
        float missionY = AddRow(
            missionScroll,
            new[] { "Mission type" }
                .Concat(summary.Factions.Select(faction => faction.Name))
                .ToArray(),
            missionWidths,
            0,
            true
        );
        string[] missions = summary
            .Factions.SelectMany(faction => faction.Missions.Keys)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(id => id, StringComparer.Ordinal)
            .ToArray();
        if (missions.Length == 0)
            missionY += AddRow(
                missionScroll,
                new[] { "No successful missions recorded." },
                new[] { missionWidths.Sum() },
                missionY,
                false
            );
        foreach (string mission in missions)
            missionY += AddRow(
                missionScroll,
                new[] { VictorySummary.MissionLabel(mission) }
                    .Concat(
                        summary.Factions.Select(faction =>
                            faction.Missions.TryGetValue(mission, out string leader) ? leader : "—"
                        )
                    )
                    .ToArray(),
                missionWidths,
                missionY,
                false
            );
        SizeContent(missionScroll, missionWidths.Sum(), missionY);
    }

    /// <summary>
    /// Returns the available table viewport width.
    /// </summary>
    /// <param name="scroll">The table scroll control.</param>
    /// <returns>The viewport width.</returns>
    private static float Width(ScrollRect scroll) => scroll.viewport.rect.width;

    /// <summary>
    /// Allocates room for two factions while allowing additional columns.
    /// </summary>
    /// <param name="scroll">The table scroll control.</param>
    /// <param name="factionCount">The number of faction columns.</param>
    /// <param name="labelFraction">The viewport fraction reserved for labels.</param>
    /// <returns>The widths of the label and faction columns.</returns>
    private static float[] ColumnWidths(ScrollRect scroll, int factionCount, float labelFraction)
    {
        float width = Width(scroll);
        float label = width * labelFraction;
        float column = (width - label) / 2;
        return new[] { label }
            .Concat(Enumerable.Repeat(column, Math.Max(2, factionCount)))
            .ToArray();
    }

    /// <summary>
    /// Adds a row sized to fit its wrapped contents.
    /// </summary>
    /// <param name="scroll">The table scroll control.</param>
    /// <param name="values">The row's cell contents.</param>
    /// <param name="widths">The column widths.</param>
    /// <param name="y">The row's distance from the content top.</param>
    /// <param name="header">Whether to style the row as a header.</param>
    /// <returns>The row height.</returns>
    private float AddRow(ScrollRect scroll, string[] values, float[] widths, float y, bool header)
    {
        List<TextMeshProUGUI> cells = new List<TextMeshProUGUI>();
        float x = 0;
        float height = 15.5f;
        for (int index = 0; index < values.Length; index++)
        {
            GameObject cellObject = new GameObject("Cell" + index, typeof(RectTransform));
            cellObject.transform.SetParent(scroll.content, false);
            TextMeshProUGUI cell = cellObject.AddComponent<TextMeshProUGUI>();
            cell.text = values[index];
            cell.fontSize = 10.5f;
            cell.fontStyle = header ? FontStyles.Bold : FontStyles.Normal;
            cell.color = header ? tableHeaderColor : Color.white;
            cell.richText = false;
            cell.raycastTarget = false;
            cell.textWrappingMode = TextWrappingModes.Normal;
            cell.overflowMode = TextOverflowModes.Overflow;
            cell.alignment = TextAlignmentOptions.MidlineLeft;
            RectTransform rect = cell.rectTransform;
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
            rect.anchoredPosition = new Vector2(x + 2, -y);
            rect.sizeDelta = new Vector2(widths[index] - 4, height);
            height = Mathf.Max(
                height,
                cell.GetPreferredValues(cell.text, widths[index] - 4, 0).y + 3
            );
            cells.Add(cell);
            x += widths[index];
        }
        foreach (TextMeshProUGUI cell in cells)
            cell.rectTransform.sizeDelta = new Vector2(cell.rectTransform.sizeDelta.x, height);

        GameObject lineObject = new GameObject("Separator", typeof(RectTransform));
        lineObject.transform.SetParent(scroll.content, false);
        Image line = lineObject.AddComponent<Image>();
        line.raycastTarget = false;
        line.color = separatorColor;
        RectTransform lineRect = line.rectTransform;
        lineRect.anchorMin = lineRect.anchorMax = lineRect.pivot = new Vector2(0, 1);
        lineRect.anchoredPosition = new Vector2(0, -y - height);
        lineRect.sizeDelta = new Vector2(widths.Sum(), 0.4f);
        return height;
    }

    /// <summary>
    /// Sizes the scroll content and returns it to its starting position.
    /// </summary>
    /// <param name="scroll">The table scroll control.</param>
    /// <param name="width">The content width.</param>
    /// <param name="height">The content height.</param>
    private static void SizeContent(ScrollRect scroll, float width, float height)
    {
        scroll.content.sizeDelta = new Vector2(width, height + 1);
        scroll.horizontalNormalizedPosition = 0;
        scroll.verticalNormalizedPosition = 1;
    }

    /// <summary>
    /// Removes the previous table rows before displaying new results.
    /// </summary>
    /// <param name="content">The table content transform.</param>
    private static void Clear(RectTransform content)
    {
        for (int index = content.childCount - 1; index >= 0; index--)
        {
            GameObject child = content.GetChild(index).gameObject;
            child.transform.SetParent(null, false);
            if (Application.isPlaying)
                Destroy(child);
            else
                DestroyImmediate(child);
        }
    }

    /// <summary>
    /// Applies provisional faction-specific colors to the authored controls.
    /// </summary>
    /// <param name="summary">The captured campaign results.</param>
    private void ApplyFactionStyle(VictorySummary summary)
    {
        bool alliance =
            summary.FactionID == "FNALL1"
            || (
                summary.FactionID != "FNEMP1"
                && (summary.Faction == "Alliance" || summary.Faction == "Rebel Alliance")
            );
        bool empire =
            summary.FactionID == "FNEMP1"
            || (
                summary.FactionID != "FNALL1"
                && (summary.Faction == "Empire" || summary.Faction == "Galactic Empire")
            );

        Color frame;
        Color surface;
        Color inset;
        Color header;
        Color accent;
        Color caption;
        Color button;
        if (alliance)
        {
            frame = new Color(0.58f, 0.49f, 0.38f);
            surface = new Color(0.10f, 0.09f, 0.075f, 0.96f);
            inset = new Color(0.035f, 0.05f, 0.04f, 0.96f);
            header = new Color(0.10f, 0.23f, 0.13f);
            accent = new Color(0.43f, 0.12f, 0.08f);
            caption = new Color(0.75f, 0.81f, 0.68f);
            button = new Color(0.16f, 0.34f, 0.18f);
        }
        else if (empire)
        {
            frame = new Color(0.43f, 0.44f, 0.46f);
            surface = new Color(0.035f, 0.04f, 0.05f, 0.97f);
            inset = new Color(0.015f, 0.018f, 0.023f, 0.97f);
            header = new Color(0.19f, 0.025f, 0.025f);
            accent = new Color(0.68f, 0.045f, 0.035f);
            caption = new Color(0.86f, 0.79f, 0.72f);
            button = new Color(0.32f, 0.045f, 0.04f);
        }
        else
        {
            frame = new Color(0.25f, 0.39f, 0.46f);
            surface = new Color(0.01f, 0.035f, 0.07f, 0.88f);
            inset = new Color(0.04f, 0.08f, 0.11f, 0.90f);
            header = new Color(0.06f, 0.16f, 0.21f);
            accent = new Color(0.25f, 0.39f, 0.46f);
            caption = new Color(0.66f, 0.81f, 0.9f);
            button = new Color(0.09f, 0.27f, 0.38f);
        }
        summaryPanel.color = surface;
        snapshotPanel.color = inset;
        foreach (Image panel in tablePanels)
            panel.color = inset;
        foreach (Outline outline in frameOutlines)
            outline.effectColor = frame;
        foreach (Image bar in accentBars)
            bar.color = accent;
        foreach (Image bar in headerBars)
            bar.color = header;
        foreach (TextMeshProUGUI label in labels)
            label.color = caption;
        foreach (TextMeshProUGUI heading in headings)
            heading.color = Color.white;
        title.color = Color.white;
        continueButton.targetGraphic.color = button;
        tableHeaderColor = caption;
        separatorColor = new Color(frame.r, frame.g, frame.b, 0.7f);
    }

    /// <summary>
    /// Closes the overlay and invokes its completion action.
    /// </summary>
    private void Continue()
    {
        Action completed = onContinue;
        onContinue = null;
        gameObject.SetActive(false);
        completed?.Invoke();
    }
}
