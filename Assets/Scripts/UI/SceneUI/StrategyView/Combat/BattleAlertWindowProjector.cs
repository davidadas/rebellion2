using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;
using UnityEngine;

/// <summary>
/// Projects pending encounters and completed combat results into immutable window presentation.
/// </summary>
internal sealed class BattleAlertWindowProjector
{
    private readonly BattleResultTableProjector resultTableProjector =
        new BattleResultTableProjector();

    /// <summary>
    /// Projects the current encounter state for one window.
    /// </summary>
    /// <param name="mode">The controller-owned window mode.</param>
    /// <param name="pendingPanel">The controller-owned pending-combat panel.</param>
    /// <param name="resultPanel">The controller-owned completed-result panel.</param>
    /// <param name="resultCategory">The controller-owned completed-result category.</param>
    /// <param name="pending">The current pending encounter.</param>
    /// <param name="result">The completed result owned by this window.</param>
    /// <param name="playerFactionId">The current player faction identifier.</param>
    /// <param name="x">The source-space horizontal window position.</param>
    /// <param name="y">The source-space vertical window position.</param>
    /// <param name="uiContext">The current strategy UI context.</param>
    /// <param name="pendingPlanet">The pending encounter's faction-visible planet projection.</param>
    /// <param name="takeCommandEnabled">Whether Take Command accepts input.</param>
    /// <param name="responseEnabled">Whether the session can accept a new battle response.</param>
    /// <param name="takeCommandUnavailableReason">The reason Take Command is unavailable, if relevant.</param>
    /// <returns>The complete immutable window presentation.</returns>
    internal BattleAlertWindowRenderData Project(
        BattleAlertWindowMode mode,
        BattleAlertPanel pendingPanel,
        BattleResultPanel resultPanel,
        BattleResultCategory resultCategory,
        PendingCombatResult pending,
        BattleResultPresentation result,
        string playerFactionId,
        int x,
        int y,
        UIContext uiContext,
        Planet pendingPlanet,
        bool takeCommandEnabled = false,
        bool responseEnabled = true,
        string takeCommandUnavailableReason = null
    )
    {
        BattleAlertWindowTheme theme = uiContext
            ?.GetPlayerFactionTheme()
            ?.StrategyWindows?.BattleAlert;
        Color titleColor = uiContext?.GetPlayerFactionTheme()?.GetPrimaryColor() ?? Color.white;

        if (mode == BattleAlertWindowMode.Result && result != null)
        {
            return ProjectResult(
                resultPanel,
                resultCategory,
                result,
                playerFactionId,
                x,
                y,
                uiContext,
                theme,
                titleColor
            );
        }

        if (mode != BattleAlertWindowMode.Pending || pending == null)
            return ProjectHidden(x, y, titleColor);

        return ProjectPending(
            pendingPanel,
            pending,
            pendingPlanet,
            playerFactionId,
            x,
            y,
            uiContext,
            theme,
            titleColor,
            takeCommandEnabled,
            responseEnabled,
            takeCommandUnavailableReason
        );
    }

    /// <summary>
    /// Projects sample units using the completed battle window's presentation data.
    /// </summary>
    /// <param name="theme">The faction theme supplying the artwork and colors.</param>
    /// <param name="panel">The selected result panel.</param>
    /// <param name="category">The selected result category.</param>
    /// <param name="planetary">Whether to use the planetary result layout.</param>
    /// <param name="firstVictorious">Whether to show the first side as victorious.</param>
    /// <param name="background">The resolved background for the selected panel.</param>
    /// <param name="getTexture">Resolves the faction's artwork addresses.</param>
    /// <param name="examples">The unit names and icons to show in the result table.</param>
    /// <returns>The preview window's immutable presentation.</returns>
    internal static BattleAlertWindowRenderData ProjectResultPreview(
        FactionTheme theme,
        BattleResultPanel panel,
        BattleResultCategory category,
        bool planetary,
        bool firstVictorious,
        Texture2D background,
        Func<string, Texture2D> getTexture,
        IEnumerable<(string Name, Texture2D Icon)> examples
    )
    {
        BattleAlertWindowTheme artwork = theme.StrategyWindows?.BattleAlert;
        WindowButtonImageTheme[] buttons =
        {
            artwork?.ResultSummaryButton,
            firstVictorious
                ? artwork?.FirstForcesResultVictoriousButton
                : artwork?.FirstForcesResultDefeatedButton,
            firstVictorious
                ? artwork?.SecondForcesResultDefeatedButton
                : artwork?.SecondForcesResultVictoriousButton,
            artwork?.ResultDirectButton,
        };
        var items = examples
            .Select(unit => new BattleResultItemRenderData(unit.Name, unit.Icon))
            .ToArray();
        IReadOnlyList<BattleResultCategory> categories = planetary
            ? BattleResultCategoryCatalog.Ordered
            : BattleResultCategoryCatalog.GetForResult(null);
        Color titleColor = theme.GetPrimaryColor();
        return new BattleAlertWindowRenderData(
            BattleAlertWindowMode.Result,
            0,
            0,
            background,
            getTexture(artwork?.ResultFrameImagePath ?? artwork?.FrameImagePath),
            titleColor,
            buttons.Select(
                (button, index) => CreatePreviewButton(button, getTexture, (int)panel == index)
            ),
            null,
            new BattleAlertResultRenderData(
                panel,
                category,
                GameText.Label("Battle results"),
                panel == BattleResultPanel.Direct
                    ? GameText.Label("Choose a destination.")
                    : GameText.Label("The battle has ended."),
                CreatePreviewButton(artwork?.ResultCloseButton, getTexture),
                panel == BattleResultPanel.SecondForces
                    ? GameText.Label("Defending forces")
                    : GameText.Label("Attacking forces"),
                titleColor,
                GetCategoryTitle(category),
                GetColumnHeaders(category),
                categories.Select(
                    (item, slot) =>
                    {
                        WindowButtonImageTheme buttonTheme = GetCategoryButtonTheme(artwork, item);
                        return new BattleResultCategoryRenderData(
                            item,
                            CreatePreviewButton(
                                buttonTheme,
                                getTexture,
                                item == category,
                                GetCategoryButtonBounds(artwork, buttonTheme, planetary, item, slot)
                            )
                        );
                    }
                ),
                planetary,
                new[]
                {
                    CreatePreviewButton(artwork?.ResultDirectSectorButton, getTexture),
                    CreatePreviewButton(artwork?.ResultDirectFleetButton, getTexture),
                },
                new BattleResultTableRenderData(items.Take(1), items.Skip(1))
            )
        );
    }

    /// <summary>
    /// Resolves one button's preview artwork and source bounds.
    /// </summary>
    /// <param name="theme">The button artwork.</param>
    /// <param name="getTexture">Resolves artwork addresses.</param>
    /// <param name="selected">Whether the preview shows the button pressed.</param>
    /// <param name="bounds">The optional panel-specific bounds.</param>
    /// <returns>The preview button presentation.</returns>
    private static BattleAlertButtonRenderData CreatePreviewButton(
        WindowButtonImageTheme theme,
        Func<string, Texture2D> getTexture,
        bool selected = false,
        RectInt? bounds = null
    ) =>
        new(
            true,
            getTexture(theme?.GetImagePath(selected)),
            getTexture(theme?.DownImagePath),
            bounds ?? GetSourceBounds(theme?.SourceLayout)
        );

    /// <summary>
    /// Projects a pending encounter.
    /// </summary>
    /// <param name="panel">The controller-owned pending-combat panel.</param>
    /// <param name="pending">The pending encounter.</param>
    /// <param name="pendingPlanet">The encounter's faction-visible planet projection.</param>
    /// <param name="playerFactionId">The current player faction identifier.</param>
    /// <param name="x">The source-space horizontal window position.</param>
    /// <param name="y">The source-space vertical window position.</param>
    /// <param name="uiContext">The current strategy UI context.</param>
    /// <param name="theme">The active battle-alert theme.</param>
    /// <param name="titleColor">The faction-themed title color.</param>
    /// <param name="takeCommandEnabled">Whether Take Command accepts input.</param>
    /// <param name="responseEnabled">Whether the session can accept a new battle response.</param>
    /// <param name="takeCommandUnavailableReason">The reason Take Command is unavailable, if relevant.</param>
    /// <returns>The pending-combat window presentation.</returns>
    private static BattleAlertWindowRenderData ProjectPending(
        BattleAlertPanel panel,
        PendingCombatResult pending,
        Planet pendingPlanet,
        string playerFactionId,
        int x,
        int y,
        UIContext uiContext,
        BattleAlertWindowTheme theme,
        Color titleColor,
        bool takeCommandEnabled,
        bool responseEnabled,
        string takeCommandUnavailableReason
    )
    {
        IReadOnlyList<BattleAlertRowRenderData> rows =
            panel == BattleAlertPanel.Summary
                ? Array.Empty<BattleAlertRowRenderData>()
                : GetPendingRows(uiContext, pending, pendingPlanet, panel);
        BattleAlertPendingRenderData pendingData = new BattleAlertPendingRenderData(
            panel,
            GameText.Format("Battle.BattleAt", $"Battle at {GetPlanetName(pendingPlanet)}"),
            GetPendingHeader(uiContext, pending, panel),
            panel == BattleAlertPanel.Summary
                ? GetPendingSummary(uiContext, pending, pendingPlanet)
                : string.Empty,
            rows,
            CreatePendingCommandButtons(
                uiContext,
                theme,
                pending,
                playerFactionId,
                takeCommandEnabled,
                responseEnabled
            ),
            GetResponseStatus(pending, playerFactionId),
            takeCommandUnavailableReason
        );

        return new BattleAlertWindowRenderData(
            BattleAlertWindowMode.Pending,
            x,
            y,
            GetTexture(
                uiContext,
                panel == BattleAlertPanel.Summary
                    ? theme?.SummaryBackgroundImagePath
                    : theme?.ListBackgroundImagePath
            ),
            GetTexture(uiContext, theme?.FrameImagePath),
            titleColor,
            CreatePendingViewButtons(uiContext, theme, panel),
            pendingData,
            null
        );
    }

    /// <summary>
    /// Projects a completed encounter.
    /// </summary>
    /// <param name="panel">The controller-owned completed-result panel.</param>
    /// <param name="category">The controller-owned completed-result category.</param>
    /// <param name="result">The completed combat result.</param>
    /// <param name="playerFactionId">The current player faction identifier.</param>
    /// <param name="x">The source-space horizontal window position.</param>
    /// <param name="y">The source-space vertical window position.</param>
    /// <param name="uiContext">The current strategy UI context.</param>
    /// <param name="theme">The active battle-alert theme.</param>
    /// <param name="titleColor">The faction-themed title color.</param>
    /// <returns>The completed-result window presentation.</returns>
    private BattleAlertWindowRenderData ProjectResult(
        BattleResultPanel panel,
        BattleResultCategory category,
        BattleResultPresentation result,
        string playerFactionId,
        int x,
        int y,
        UIContext uiContext,
        BattleAlertWindowTheme theme,
        Color titleColor
    )
    {
        bool detail = panel is BattleResultPanel.FirstForces or BattleResultPanel.SecondForces;
        bool direct = panel == BattleResultPanel.Direct;
        bool planetaryResult = result.UsesPlanetaryLayout;
        string ownerInstanceId = GetForcesOwnerInstanceID(
            uiContext,
            result.AttackerOwnerInstanceID,
            result.DefenderOwnerInstanceID,
            panel == BattleResultPanel.SecondForces
        );
        BattleResultTableRenderData table = detail
            ? resultTableProjector.Project(uiContext, result, ownerInstanceId, category)
            : null;
        BattleAlertResultRenderData resultData = new BattleAlertResultRenderData(
            panel,
            category,
            result.Title,
            direct ? GetDirectNavigationPrompt(result, playerFactionId)
                : panel == BattleResultPanel.Summary ? result.GetSummary(uiContext, playerFactionId)
                : string.Empty,
            CreateButton(uiContext, theme?.ResultCloseButton, true, false),
            detail ? GetForcesHeader(uiContext, ownerInstanceId) : string.Empty,
            detail ? GetOwnerColor(uiContext, ownerInstanceId) : Color.white,
            detail ? GetCategoryTitle(category) : string.Empty,
            detail ? GetColumnHeaders(category) : Array.Empty<string>(),
            detail
                ? CreateCategoryButtons(uiContext, theme, result, category)
                : Array.Empty<BattleResultCategoryRenderData>(),
            planetaryResult,
            direct
                ? CreateDirectButtons(uiContext, theme, result, playerFactionId)
                : Array.Empty<BattleAlertButtonRenderData>(),
            table
        );

        return new BattleAlertWindowRenderData(
            BattleAlertWindowMode.Result,
            x,
            y,
            GetTexture(
                uiContext,
                GetResultBackgroundPath(uiContext, theme, result, panel, category)
            ),
            GetTexture(uiContext, theme?.ResultFrameImagePath ?? theme?.FrameImagePath),
            titleColor,
            CreateResultViewButtons(uiContext, theme, panel),
            null,
            resultData
        );
    }

    /// <summary>
    /// Projects an inactive window when no encounter is available.
    /// </summary>
    /// <param name="x">The source-space horizontal window position.</param>
    /// <param name="y">The source-space vertical window position.</param>
    /// <param name="titleColor">The faction-themed title color.</param>
    /// <returns>The hidden window presentation.</returns>
    private static BattleAlertWindowRenderData ProjectHidden(int x, int y, Color titleColor)
    {
        return new BattleAlertWindowRenderData(
            BattleAlertWindowMode.Hidden,
            x,
            y,
            null,
            null,
            titleColor,
            Array.Empty<BattleAlertButtonRenderData>(),
            null,
            null
        );
    }

    /// <summary>
    /// Creates the four primary pending-combat buttons.
    /// </summary>
    /// <param name="uiContext">The current strategy UI context.</param>
    /// <param name="theme">The active battle-alert theme.</param>
    /// <param name="activePanel">The controller-owned pending panel.</param>
    /// <returns>The primary buttons in source order.</returns>
    private static IReadOnlyList<BattleAlertButtonRenderData> CreatePendingViewButtons(
        UIContext uiContext,
        BattleAlertWindowTheme theme,
        BattleAlertPanel activePanel
    )
    {
        WindowButtonImageTheme[] themes =
        {
            theme?.SummaryButton,
            theme?.FirstForcesButton,
            theme?.SecondForcesButton,
            theme?.SystemAssetsButton,
        };
        BattleAlertButtonRenderData[] buttons = new BattleAlertButtonRenderData[themes.Length];
        for (int i = 0; i < themes.Length; i++)
        {
            buttons[i] = CreateButton(
                uiContext,
                themes[i],
                true,
                activePanel == BattleAlertPanelCatalog.Ordered[i]
            );
        }

        return buttons;
    }

    /// <summary>
    /// Creates retreat, automatic-resolution, and take-command buttons.
    /// </summary>
    /// <param name="uiContext">The current strategy UI context.</param>
    /// <param name="theme">The active battle-alert theme.</param>
    /// <param name="pending">The pending encounter.</param>
    /// <param name="playerFactionId">The current player faction identifier.</param>
    /// <param name="takeCommandEnabled">Whether Take Command accepts input.</param>
    /// <param name="responseEnabled">Whether the session can accept a new battle response.</param>
    /// <returns>The command buttons in source order.</returns>
    private static IReadOnlyList<BattleAlertButtonRenderData> CreatePendingCommandButtons(
        UIContext uiContext,
        BattleAlertWindowTheme theme,
        PendingCombatResult pending,
        string playerFactionId,
        bool takeCommandEnabled,
        bool responseEnabled
    )
    {
        bool attacker = pending.AttackerOwnerInstanceID == playerFactionId;
        bool defender = pending.DefenderOwnerInstanceID == playerFactionId;
        bool canRespond =
            responseEnabled && !string.IsNullOrEmpty(playerFactionId) && (attacker || defender);
        bool? choice =
            attacker ? pending.AttackerRetreatResponse
            : defender ? pending.DefenderRetreatResponse
            : null;
        return new[]
        {
            CreateButton(
                uiContext,
                theme?.RetreatButton,
                canRespond && CanPlayerRetreat(pending, playerFactionId),
                choice == true,
                useUpImageWhenDisabled: false
            ),
            CreateButton(
                uiContext,
                theme?.AutoResolveButton,
                canRespond,
                choice == false,
                useUpImageWhenDisabled: false
            ),
            CreateButton(
                uiContext,
                theme?.TakeCommandButton,
                canRespond && takeCommandEnabled,
                false,
                useUpImageWhenDisabled: false
            ),
        };
    }

    /// <summary>
    /// Shows response receipt without disclosing either participant's combat choice.
    /// </summary>
    /// <param name="pending">The shared encounter and receipt facts.</param>
    /// <param name="playerFactionId">The locally presented participant.</param>
    /// <returns>The local and opposing receipt status for a two-human encounter.</returns>
    private static string GetResponseStatus(PendingCombatResult pending, string playerFactionId)
    {
        if (!pending.RequiresBothResponses)
            return string.Empty;
        bool attacker = pending.AttackerOwnerInstanceID == playerFactionId;
        bool own = attacker ? pending.AttackerHasResponded : pending.DefenderHasResponded;
        bool other = attacker ? pending.DefenderHasResponded : pending.AttackerHasResponded;
        return own && !other ? GameText.Label("Waiting for player") : string.Empty;
    }

    /// <summary>
    /// Creates the four primary completed-result buttons.
    /// </summary>
    /// <param name="uiContext">The current strategy UI context.</param>
    /// <param name="theme">The active battle-alert theme.</param>
    /// <param name="activePanel">The controller-owned result panel.</param>
    /// <returns>The primary result buttons in source order.</returns>
    private static IReadOnlyList<BattleAlertButtonRenderData> CreateResultViewButtons(
        UIContext uiContext,
        BattleAlertWindowTheme theme,
        BattleResultPanel activePanel
    )
    {
        WindowButtonImageTheme[] themes =
        {
            theme?.ResultSummaryButton,
            theme?.FirstForcesResultDefeatedButton,
            theme?.SecondForcesResultVictoriousButton,
            theme?.ResultDirectButton,
        };
        BattleAlertButtonRenderData[] buttons = new BattleAlertButtonRenderData[themes.Length];
        for (int i = 0; i < themes.Length; i++)
        {
            buttons[i] = CreateButton(
                uiContext,
                themes[i],
                true,
                activePanel
                    == BattleAlertPanelCatalog.ToResultPanel(BattleAlertPanelCatalog.Ordered[i])
            );
        }

        return buttons;
    }

    /// <summary>
    /// Creates completed-result category filters in displayed order.
    /// </summary>
    /// <param name="uiContext">The current strategy UI context.</param>
    /// <param name="theme">The active battle-alert theme.</param>
    /// <param name="result">The completed combat result.</param>
    /// <param name="activeCategory">The controller-owned result category.</param>
    /// <returns>The category controls in displayed order.</returns>
    private static IReadOnlyList<BattleResultCategoryRenderData> CreateCategoryButtons(
        UIContext uiContext,
        BattleAlertWindowTheme theme,
        BattleResultPresentation result,
        BattleResultCategory activeCategory
    )
    {
        IReadOnlyList<BattleResultCategory> resultCategories =
            BattleResultCategoryCatalog.GetForResult(result);
        List<BattleResultCategoryRenderData> categories = new List<BattleResultCategoryRenderData>(
            resultCategories.Count
        );
        for (int slot = 0; slot < resultCategories.Count; slot++)
        {
            BattleResultCategory category = resultCategories[slot];
            WindowButtonImageTheme buttonTheme = GetCategoryButtonTheme(theme, category);
            RectInt bounds = GetCategoryButtonBounds(
                theme,
                buttonTheme,
                result.UsesPlanetaryLayout,
                category,
                slot
            );
            categories.Add(
                new BattleResultCategoryRenderData(
                    category,
                    CreateButton(uiContext, buttonTheme, true, activeCategory == category, bounds)
                )
            );
        }

        return categories;
    }

    /// <summary>
    /// Creates completed-result navigation controls.
    /// </summary>
    /// <param name="uiContext">The current strategy UI context.</param>
    /// <param name="theme">The active battle-alert theme.</param>
    /// <param name="result">The completed battle presentation.</param>
    /// <param name="playerFactionId">The current player's faction identifier.</param>
    /// <returns>The system and fleet controls in source order.</returns>
    private static IReadOnlyList<BattleAlertButtonRenderData> CreateDirectButtons(
        UIContext uiContext,
        BattleAlertWindowTheme theme,
        BattleResultPresentation result,
        string playerFactionId
    )
    {
        bool hasFleetDestination = !string.IsNullOrEmpty(
            result?.GetFleetPlanetInstanceID(playerFactionId)
        );
        return new[]
        {
            CreateButton(uiContext, theme?.ResultDirectSectorButton, true, false),
            hasFleetDestination
                ? CreateButton(uiContext, theme?.ResultDirectFleetButton, true, false)
                : null,
        };
    }

    /// <summary>
    /// Returns the direct-navigation instruction appropriate to the surviving player forces.
    /// </summary>
    /// <param name="result">The completed battle presentation.</param>
    /// <param name="playerFactionId">The current player's faction identifier.</param>
    /// <returns>The singular or plural navigation instruction.</returns>
    private static string GetDirectNavigationPrompt(
        BattleResultPresentation result,
        string playerFactionId
    )
    {
        return string.IsNullOrEmpty(result?.GetFleetPlanetInstanceID(playerFactionId))
            ? GameText.Get(
                "Battle.CloseDisplay",
                "Select the following button to close this display and go directly to..."
            )
            : GameText.Get(
                "Battle.CloseOptions",
                "Select one of the following buttons to close this display and go directly to..."
            );
    }

    /// <summary>
    /// Creates one themed button presentation.
    /// </summary>
    /// <param name="uiContext">The current strategy UI context.</param>
    /// <param name="theme">The button theme.</param>
    /// <param name="enabled">Whether the button accepts input.</param>
    /// <param name="selected">Whether the selected-state texture is displayed.</param>
    /// <param name="bounds">The optional panel-specific bounds.</param>
    /// <param name="useUpImageWhenDisabled">Whether enabled artwork may stand in for unconfigured disabled artwork.</param>
    /// <returns>The immutable button presentation.</returns>
    private static BattleAlertButtonRenderData CreateButton(
        UIContext uiContext,
        WindowButtonImageTheme theme,
        bool enabled,
        bool selected,
        RectInt? bounds = null,
        bool useUpImageWhenDisabled = true
    )
    {
        string normalPath = enabled
            ? selected
                ? theme?.DownImagePath ?? theme?.UpImagePath
                : theme?.UpImagePath
            : theme?.DisabledImagePath ?? (useUpImageWhenDisabled ? theme?.UpImagePath : null);
        return new BattleAlertButtonRenderData(
            enabled,
            GetTexture(uiContext, normalPath),
            enabled ? GetTexture(uiContext, theme?.DownImagePath) : null,
            bounds ?? GetSourceBounds(theme?.SourceLayout),
            selected,
            uiContext?.GetPlayerFactionTheme()?.GetHighlightTextColor() ?? Color.white
        );
    }

    /// <summary>
    /// Converts an optional configured source layout to immutable render bounds.
    /// </summary>
    /// <param name="layout">The configured source layout.</param>
    /// <returns>The source bounds, or null when no layout is configured.</returns>
    private static RectInt? GetSourceBounds(SourceRectLayout layout)
    {
        return layout == null ? null : new RectInt(layout.X, layout.Y, layout.Width, layout.Height);
    }

    /// <summary>
    /// Projects pending-combat rows for the selected panel.
    /// </summary>
    /// <param name="uiContext">The current strategy UI context.</param>
    /// <param name="pending">The pending encounter.</param>
    /// <param name="pendingPlanet">The encounter's faction-visible planet projection.</param>
    /// <param name="panel">The selected pending panel.</param>
    /// <returns>The displayed rows, including an empty-state row when needed.</returns>
    private static IReadOnlyList<BattleAlertRowRenderData> GetPendingRows(
        UIContext uiContext,
        PendingCombatResult pending,
        Planet pendingPlanet,
        BattleAlertPanel panel
    )
    {
        List<BattleAlertRowRenderData> rows = new List<BattleAlertRowRenderData>();
        switch (panel)
        {
            case BattleAlertPanel.FirstForces:
            case BattleAlertPanel.SecondForces:
                AddFleetRows(
                    rows,
                    pendingPlanet,
                    GetPendingOwnerInstanceID(uiContext, pending, panel),
                    uiContext
                );
                break;
            case BattleAlertPanel.SystemAssets:
                AddSystemRows(rows, pendingPlanet, uiContext);
                break;
        }

        if (rows.Count > 0)
            return rows;

        string emptyText =
            panel == BattleAlertPanel.SystemAssets
                ? GameText.Label("No system assets found.")
                : GameText.Label("No units found.");
        return new[] { new BattleAlertRowRenderData(emptyText, null) };
    }

    /// <summary>
    /// Adds fleets owned by one side of a pending encounter without duplicates.
    /// </summary>
    /// <param name="rows">The destination row collection.</param>
    /// <param name="planet">The encounter's faction-visible planet projection.</param>
    /// <param name="ownerInstanceId">The represented owner identifier.</param>
    /// <param name="uiContext">The current strategy UI context.</param>
    private static void AddFleetRows(
        List<BattleAlertRowRenderData> rows,
        Planet planet,
        string ownerInstanceId,
        UIContext uiContext
    )
    {
        HashSet<string> addedFleetIds = new HashSet<string>();
        if (planet == null)
            return;

        foreach (Fleet fleet in planet.GetChildren<Fleet>())
            AddFleet(rows, fleet, ownerInstanceId, addedFleetIds, uiContext);

        AddPlanetStarfighterRows(rows, planet, ownerInstanceId, uiContext);
    }

    /// <summary>
    /// Adds active planetary starfighters owned by one combat side to pending rows.
    /// </summary>
    /// <param name="rows">The destination row collection.</param>
    /// <param name="planet">The battle planet.</param>
    /// <param name="ownerInstanceId">The represented owner identifier.</param>
    /// <param name="uiContext">The current strategy UI context.</param>
    private static void AddPlanetStarfighterRows(
        List<BattleAlertRowRenderData> rows,
        Planet planet,
        string ownerInstanceId,
        UIContext uiContext
    )
    {
        foreach (
            Starfighter fighter in planet
                .GetChildren<Starfighter>()
                .Where(fighter =>
                    fighter.GetOwnerInstanceID() == ownerInstanceId && IsActiveStarfighter(fighter)
                )
        )
        {
            rows.Add(
                new BattleAlertRowRenderData(
                    fighter.LocalizedName(),
                    uiContext?.GetEntityTexture(fighter, true)
                )
            );
        }
    }

    /// <summary>
    /// Adds one matching fleet hierarchy when it has not already been represented.
    /// </summary>
    /// <param name="rows">The destination row collection.</param>
    /// <param name="fleet">The candidate fleet.</param>
    /// <param name="ownerInstanceId">The represented owner identifier.</param>
    /// <param name="addedFleetIds">The fleet identifiers already represented.</param>
    /// <param name="uiContext">The current strategy UI context.</param>
    private static void AddFleet(
        List<BattleAlertRowRenderData> rows,
        Fleet fleet,
        string ownerInstanceId,
        HashSet<string> addedFleetIds,
        UIContext uiContext
    )
    {
        if (
            fleet == null
            || fleet.GetOwnerInstanceID() != ownerInstanceId
            || !ShouldIncludePendingUnit(fleet)
        )
            return;
        if (!addedFleetIds.Add(fleet.GetInstanceID()))
            return;

        rows.Add(
            new BattleAlertRowRenderData(fleet.LocalizedName(), GetFleetTexture(uiContext, fleet))
        );
        AddDescendantRows(rows, fleet, uiContext);
    }

    /// <summary>
    /// Adds system assets and their descendants while excluding fleets and starfighters.
    /// </summary>
    /// <param name="rows">The destination row collection.</param>
    /// <param name="planet">The battle planet.</param>
    /// <param name="uiContext">The current strategy UI context.</param>
    private static void AddSystemRows(
        List<BattleAlertRowRenderData> rows,
        Planet planet,
        UIContext uiContext
    )
    {
        if (planet == null)
            return;

        foreach (ISceneNode child in planet.GetChildren())
        {
            if (child is Fleet or Starfighter || !ShouldIncludePendingUnit(child))
                continue;

            rows.Add(
                new BattleAlertRowRenderData(
                    child.LocalizedName(),
                    uiContext?.GetEntityTexture(child, true)
                )
            );
            AddDescendantRows(rows, child, uiContext);
        }
    }

    /// <summary>
    /// Returns whether a planetary starfighter can participate in a pending battle.
    /// </summary>
    /// <param name="fighter">The starfighter to inspect.</param>
    /// <returns>True when the squadron is complete, stationary, and has surviving fighters.</returns>
    private static bool IsActiveStarfighter(Starfighter fighter)
    {
        return ShouldIncludePendingUnit(fighter) && fighter.CurrentSquadronSize > 0;
    }

    /// <summary>
    /// Returns whether a scene node belongs in a pending-combat unit list.
    /// </summary>
    /// <param name="unit">The candidate battle unit.</param>
    /// <returns>True when the unit is neither unfinished nor in transit.</returns>
    private static bool ShouldIncludePendingUnit(ISceneNode unit)
    {
        return unit is not IMovable movable
            || movable.IsAtAssignedContainer() && movable.GetTransitMovement() == null;
    }

    /// <summary>
    /// Adds all descendants of a pending-combat row in scene-graph order.
    /// </summary>
    /// <param name="rows">The destination row collection.</param>
    /// <param name="node">The parent scene node.</param>
    /// <param name="uiContext">The current strategy UI context.</param>
    private static void AddDescendantRows(
        List<BattleAlertRowRenderData> rows,
        ISceneNode node,
        UIContext uiContext
    )
    {
        if (node == null)
            return;

        foreach (ISceneNode child in node.GetChildren())
        {
            if (!ShouldIncludePendingUnit(child))
                continue;

            rows.Add(
                new BattleAlertRowRenderData(
                    child.LocalizedName(),
                    uiContext?.GetEntityTexture(child, true)
                )
            );
            AddDescendantRows(rows, child, uiContext);
        }
    }

    /// <summary>
    /// Returns the themed fleet-list texture for a fleet owner.
    /// </summary>
    /// <param name="uiContext">The current strategy UI context.</param>
    /// <param name="fleet">The fleet to represent.</param>
    /// <returns>The fleet-list texture, or null when no mapping exists.</returns>
    private static Texture2D GetFleetTexture(UIContext uiContext, Fleet fleet)
    {
        string ownerId = fleet?.GetOwnerInstanceID();
        return string.IsNullOrEmpty(ownerId)
            ? null
            : uiContext?.GetTexture(
                uiContext
                    .GetTheme(ownerId)
                    ?.PlanetOverlayTheme?.UnitTileIcons?.FleetListIconImagePath
            );
    }

    /// <summary>
    /// Returns the active pending-panel header.
    /// </summary>
    /// <param name="uiContext">The current strategy UI context.</param>
    /// <param name="pending">The pending encounter.</param>
    /// <param name="panel">The selected pending panel.</param>
    /// <returns>The displayed panel header.</returns>
    private static string GetPendingHeader(
        UIContext uiContext,
        PendingCombatResult pending,
        BattleAlertPanel panel
    )
    {
        return panel switch
        {
            BattleAlertPanel.FirstForces or BattleAlertPanel.SecondForces => GetForcesHeader(
                uiContext,
                GetPendingOwnerInstanceID(uiContext, pending, panel)
            ),
            BattleAlertPanel.SystemAssets => GameText.Label("System Assets"),
            _ => GameText.Label("Battle Summary"),
        };
    }

    /// <summary>
    /// Returns the owner represented by a pending-combat force panel.
    /// </summary>
    /// <param name="uiContext">The current strategy UI context.</param>
    /// <param name="pending">The pending encounter.</param>
    /// <param name="panel">The selected pending panel.</param>
    /// <returns>The represented owner identifier.</returns>
    private static string GetPendingOwnerInstanceID(
        UIContext uiContext,
        PendingCombatResult pending,
        BattleAlertPanel panel
    )
    {
        string attackerOwnerInstanceId = pending?.AttackerOwnerInstanceID;
        string defenderOwnerInstanceId = pending?.DefenderOwnerInstanceID;
        return GetForcesOwnerInstanceID(
            uiContext,
            attackerOwnerInstanceId,
            defenderOwnerInstanceId,
            panel == BattleAlertPanel.SecondForces
        );
    }

    /// <summary>
    /// Resolves a faction-icon slot independently of which faction attacked.
    /// </summary>
    /// <param name="uiContext">The current strategy UI context.</param>
    /// <param name="attackerOwnerInstanceId">The attacking faction identifier.</param>
    /// <param name="defenderOwnerInstanceId">The defending faction identifier.</param>
    /// <param name="secondForces">Whether to resolve the second faction-icon slot.</param>
    /// <returns>The owner represented by the requested faction-icon slot.</returns>
    private static string GetForcesOwnerInstanceID(
        UIContext uiContext,
        string attackerOwnerInstanceId,
        string defenderOwnerInstanceId,
        bool secondForces
    )
    {
        string[] participants = { attackerOwnerInstanceId, defenderOwnerInstanceId };
        IEnumerable<string> configuredFactionOrder =
            uiContext?.GetFactionPresentations()?.Select(faction => faction?.InstanceID)
            ?? Enumerable.Empty<string>();
        List<string> orderedParticipants = configuredFactionOrder
            .Concat(participants)
            .Where(ownerInstanceId =>
                !string.IsNullOrEmpty(ownerInstanceId) && participants.Contains(ownerInstanceId)
            )
            .Distinct()
            .ToList();
        return orderedParticipants.ElementAtOrDefault(secondForces ? 1 : 0);
    }

    /// <summary>
    /// Builds the pending-combat summary text.
    /// </summary>
    /// <param name="uiContext">The current strategy UI context.</param>
    /// <param name="pending">The pending encounter.</param>
    /// <param name="pendingPlanet">The encounter's faction-visible planet projection.</param>
    /// <returns>The displayed pending-combat summary.</returns>
    private static string GetPendingSummary(
        UIContext uiContext,
        PendingCombatResult pending,
        Planet pendingPlanet
    )
    {
        string attackerSide = GetOwnerLabel(
            uiContext,
            pending.AttackerOwnerInstanceID,
            GameText.Label("Attacking")
        );
        string defenderSide = GetOwnerLabel(
            uiContext,
            pending.DefenderOwnerInstanceID,
            GameText.Label("Defending")
        );
        return GameText.Format(
            "Battle.FleetArrival",
            $"The {attackerSide} fleet has entered the {GetPlanetName(pendingPlanet)} system. {defenderSide} forces have been detected on an intercept course."
        );
    }

    /// <summary>
    /// Builds the completed space-combat summary text.
    /// </summary>
    /// <param name="uiContext">The current strategy UI context.</param>
    /// <param name="result">The completed space-combat result.</param>
    /// <param name="playerFactionId">The current player faction identifier.</param>
    /// <returns>The displayed completed-result summary.</returns>
    internal static string GetSpaceResultSummary(
        UIContext uiContext,
        SpaceCombatResult result,
        string playerFactionId
    )
    {
        if (result?.WinningSide is not CombatSide winner)
            return GameText.Format(
                "Battle.Indecisive",
                $"The battle at {GetPlanetName(result?.Planet)} is indecisive.\n\nThere has been no victor."
            );

        string planetName = GetPlanetName(result.Planet);
        CombatSide? playerSide = result.GetSideForOwner(playerFactionId);
        CombatSide? losingSide = SpaceCombatResult.OpposingSide(winner);
        string winnerName = GetSideLabel(uiContext, result, winner, GameText.Label("Victorious"));
        string winnerOwnerInstanceId = result.GetOwner(winner);

        if (playerSide.HasValue && winner != playerSide.Value)
        {
            string playerName = GetSideLabel(
                uiContext,
                result,
                playerSide.Value,
                GameText.Label("Your")
            );
            return result.GetOutcome(playerSide.Value) == SpaceCombatResult.SideOutcome.Destroyed
                ? GameText.Format(
                    "Battle.FleetDestroyed",
                    $"The {playerName} fleet was defeated at {planetName}. Your fleet has been destroyed."
                )
                : GameText.Format(
                    "Battle.FleetDefeated",
                    $"The {playerName} fleet was defeated at {planetName}. Your fleet has withdrawn."
                );
        }

        string losingFleetText = string.Empty;
        if (losingSide.HasValue)
        {
            string loserName = GetSideLabel(
                uiContext,
                result,
                losingSide.Value,
                GameText.Label("opposing")
            );
            losingFleetText =
                result.GetOutcome(losingSide.Value) == SpaceCombatResult.SideOutcome.Destroyed
                    ? GameText.Format(
                        "Battle.FleetEliminated",
                        $"The {loserName} fleet has been completely destroyed."
                    )
                    : GameText.Format(
                        "Battle.FleetWithdrew",
                        $"The {loserName} fleet has withdrawn."
                    );
        }

        bool winnerOwnsPlanet =
            !string.IsNullOrEmpty(winnerOwnerInstanceId)
            && string.Equals(
                winnerOwnerInstanceId,
                result.PlanetOwnerInstanceID,
                StringComparison.Ordinal
            );
        string resultDetails = winnerOwnsPlanet
            ? losingFleetText
            : GameText.Format(
                "Battle.Blockade",
                $"{planetName} is now under blockade by {winnerName} forces. {losingFleetText}"
            );
        return GameText.Format(
            "Battle.Victory",
            $"The {winnerName} fleet is victorious.\n\n{resultDetails}"
        );
    }

    /// <summary>
    /// Builds the completed orbital-bombardment summary text.
    /// </summary>
    /// <param name="uiContext">The current strategy UI context.</param>
    /// <param name="result">The completed bombardment result.</param>
    /// <returns>The displayed bombardment summary.</returns>
    internal static string GetBombardmentSummary(UIContext uiContext, BombardmentResult result)
    {
        return GetBombardmentSummary(
            uiContext,
            result?.AttackerOwnerInstanceID,
            result?.DefenderOwnerInstanceID,
            GetPlanetName(result?.Planet),
            result?.AttackerShipDamage?.Select(damage =>
                (damage?.Ship?.LocalizedName(), damage?.HullBefore ?? 0, damage?.HullAfter ?? 0)
            ),
            result?.DefenseFireAbsorbedByShields ?? 0
        );
    }

    /// <summary>
    /// Builds bombardment summary text from detached report fields.
    /// </summary>
    /// <param name="uiContext">The current strategy UI context.</param>
    /// <param name="attackerOwnerInstanceId">The attacking faction identifier.</param>
    /// <param name="defenderOwnerInstanceId">The defending faction identifier.</param>
    /// <param name="planetName">The target planet name.</param>
    /// <param name="shipDamage">The capital-ship hull changes caused by planetary defenses.</param>
    /// <param name="defenseFireAbsorbedByShields">The defensive fire absorbed by ship shields.</param>
    /// <param name="baseSummary">The configured summary text, or null to build the default text.</param>
    /// <returns>The displayed bombardment summary.</returns>
    internal static string GetBombardmentSummary(
        UIContext uiContext,
        string attackerOwnerInstanceId,
        string defenderOwnerInstanceId,
        string planetName,
        IEnumerable<(string UnitName, int HullBefore, int HullAfter)> shipDamage = null,
        int defenseFireAbsorbedByShields = 0,
        string baseSummary = null
    )
    {
        string summary = baseSummary;
        if (string.IsNullOrEmpty(summary))
        {
            string attacker = GetOwnerLabel(
                uiContext,
                attackerOwnerInstanceId,
                GameText.Label("Attacking")
            );
            string planet = string.IsNullOrEmpty(planetName)
                ? GameText.Label("the target planet")
                : planetName;
            summary = string.IsNullOrEmpty(defenderOwnerInstanceId)
                ? GameText.Format(
                    "Battle.NeutralStrike",
                    $"{attacker} ships have conducted an orbital strike on the non-aligned system {planet}."
                )
                : GameText.Format(
                    "Battle.Strike",
                    $"{attacker} ships have conducted an orbital strike on the {GetOwnerLabel(uiContext, defenderOwnerInstanceId, GameText.Label("defending"))} system of {planet}."
                );
        }

        return AppendBombardmentDefenseSummary(summary, shipDamage, defenseFireAbsorbedByShields);
    }

    /// <summary>
    /// Appends the observable effect of planetary defense fire to a bombardment summary.
    /// </summary>
    /// <param name="summary">The base bombardment summary.</param>
    /// <param name="shipDamage">The capital-ship hull changes caused by planetary defenses.</param>
    /// <param name="defenseFireAbsorbedByShields">The defensive fire absorbed by ship shields.</param>
    /// <returns>The summary with defense-fire details when any effect was recorded.</returns>
    private static string AppendBombardmentDefenseSummary(
        string summary,
        IEnumerable<(string UnitName, int HullBefore, int HullAfter)> shipDamage,
        int defenseFireAbsorbedByShields
    )
    {
        List<(string UnitName, int HullBefore, int HullAfter)> damage = (
            shipDamage ?? Enumerable.Empty<(string UnitName, int HullBefore, int HullAfter)>()
        )
            .Where(entry => entry.HullAfter < entry.HullBefore)
            .ToList();
        if (damage.Count == 0)
        {
            return defenseFireAbsorbedByShields > 0
                ? GameText.Format(
                    "Battle.ShieldAbsorbed",
                    $"{summary}\n\nPlanetary defense fire was absorbed by ship shields."
                )
                : summary;
        }

        List<string> details = new List<string>();
        List<string> destroyed = damage
            .Where(entry => entry.HullAfter <= 0)
            .Select(entry => GetBombardmentShipName(entry.UnitName))
            .ToList();
        if (destroyed.Count > 0)
            details.Add(
                GameText.Format("Battle.Destroyed", $"Destroyed: {string.Join(", ", destroyed)}.")
            );

        List<string> damaged = damage
            .Where(entry => entry.HullAfter > 0)
            .Select(entry =>
                GameText.Format(
                    "Battle.Hull",
                    $"{GetBombardmentShipName(entry.UnitName)} ({entry.HullBefore} → {entry.HullAfter} hull)"
                )
            )
            .ToList();
        if (damaged.Count > 0)
            details.Add(
                GameText.Format("Battle.Damaged", $"Damaged: {string.Join(", ", damaged)}.")
            );
        if (defenseFireAbsorbedByShields > 0)
            details.Add(GameText.Label("Ship shields absorbed part of the defensive fire."));

        return GameText.Format(
            "Battle.PlanetaryDefenses",
            $"{summary}\n\nPlanetary defenses:\n{string.Join("\n", details)}"
        );
    }

    /// <summary>
    /// Returns a display-safe capital-ship name for a bombardment outcome.
    /// </summary>
    /// <param name="unitName">The captured ship name.</param>
    /// <returns>The captured name, or a generic capital-ship label.</returns>
    private static string GetBombardmentShipName(string unitName)
    {
        return string.IsNullOrWhiteSpace(unitName) ? GameText.Label("Capital ship") : unitName;
    }

    /// <summary>
    /// Builds the completed planetary-assault summary text.
    /// </summary>
    /// <param name="uiContext">The current strategy UI context.</param>
    /// <param name="result">The completed planetary-assault result.</param>
    /// <returns>The displayed planetary-assault summary.</returns>
    internal static string GetPlanetaryAssaultSummary(
        UIContext uiContext,
        PlanetaryAssaultResult result
    )
    {
        return GetPlanetaryAssaultSummary(
            uiContext,
            result?.AttackerOwnerInstanceID,
            result?.DefenderOwnerInstanceID,
            GetPlanetName(result?.Planet),
            result?.Success == true
        );
    }

    /// <summary>
    /// Builds planetary-assault summary text from detached report fields.
    /// </summary>
    /// <param name="uiContext">The current strategy UI context.</param>
    /// <param name="attackerOwnerInstanceId">The attacking faction identifier.</param>
    /// <param name="defenderOwnerInstanceId">The defending faction identifier.</param>
    /// <param name="planetName">The target planet name.</param>
    /// <param name="success">Whether the assault succeeded.</param>
    /// <returns>The displayed planetary-assault summary.</returns>
    internal static string GetPlanetaryAssaultSummary(
        UIContext uiContext,
        string attackerOwnerInstanceId,
        string defenderOwnerInstanceId,
        string planetName,
        bool success
    )
    {
        string attacker = GetOwnerLabel(
            uiContext,
            attackerOwnerInstanceId,
            GameText.Label("Attacking")
        );
        string planet = string.IsNullOrEmpty(planetName)
            ? GameText.Label("the target planet")
            : planetName;
        if (string.IsNullOrEmpty(defenderOwnerInstanceId))
        {
            return success
                ? GameText.Format(
                    "Battle.Seized",
                    $"{attacker} troops have seized control of the neutral system {planet}."
                )
                : GameText.Format(
                    "Battle.NeutralDefense",
                    $"The neutral system {planet} has repulsed an attack by {attacker} troops."
                );
        }

        string defender = GetOwnerLabel(
            uiContext,
            defenderOwnerInstanceId,
            GameText.Label("defending")
        );
        return success
            ? GameText.Format(
                "Battle.Captured",
                $"{attacker} troops have taken control of the {defender} system {planet}."
            )
            : GameText.Format(
                "Battle.Defended",
                $"{defender} Troops have defended {planet} from an {attacker} assault."
            );
    }

    /// <summary>
    /// Returns the completed-result background path for the selected panel and category.
    /// </summary>
    /// <param name="uiContext">The current strategy UI context.</param>
    /// <param name="theme">The active battle-alert theme.</param>
    /// <param name="result">The completed combat result.</param>
    /// <param name="panel">The selected result panel.</param>
    /// <param name="category">The selected result category.</param>
    /// <returns>The selected result background path.</returns>
    private static string GetResultBackgroundPath(
        UIContext uiContext,
        BattleAlertWindowTheme theme,
        BattleResultPresentation result,
        BattleResultPanel panel,
        BattleResultCategory category
    )
    {
        return panel switch
        {
            BattleResultPanel.FirstForces or BattleResultPanel.SecondForces =>
                theme?.GetResultListBackgroundImagePath(category == BattleResultCategory.Personnel),
            BattleResultPanel.Direct => BattleResultPresentation.FirstNonBlank(
                theme?.ResultDirectBackgroundImagePath,
                theme?.ResultSummaryImagePath
            ),
            _ => result.GetSummaryImagePath(uiContext, theme),
        };
    }

    /// <summary>
    /// Returns bombardment summary artwork according to the sides that sustained losses.
    /// </summary>
    /// <param name="theme">The active battle-alert theme.</param>
    /// <param name="result">The completed bombardment result.</param>
    /// <returns>The selected bombardment artwork path.</returns>
    internal static string GetBombardmentSummaryImagePath(
        BattleAlertWindowTheme theme,
        BombardmentResult result
    )
    {
        if (HasBombardmentAttackerDestruction(result))
            return theme?.BombardmentAttackerLossesImagePath;
        if (HasBombardmentTargetLosses(result))
            return theme?.BombardmentTargetLossesImagePath;
        return theme?.BombardmentNoLossesImagePath;
    }

    /// <summary>
    /// Returns whether planetary defenses destroyed an attacking capital ship.
    /// </summary>
    /// <param name="result">The completed bombardment result.</param>
    /// <returns>True when an attacking capital ship was destroyed.</returns>
    private static bool HasBombardmentAttackerDestruction(BombardmentResult result)
    {
        return result?.AttackingUnits?.Any(unit => unit?.Destroyed == true) == true;
    }

    /// <summary>
    /// Returns whether the bombardment damaged the target system.
    /// </summary>
    /// <param name="result">The completed bombardment result.</param>
    /// <returns>True when any target asset or system value was destroyed.</returns>
    private static bool HasBombardmentTargetLosses(BombardmentResult result)
    {
        return result != null
            && (
                result.PlanetDestroyed
                || result.HeadquartersDestroyed
                || result.EnergyCapacityDamage > 0
                || result.RawResourceDamage > 0
                || result.DefendingUnits?.Any(unit => unit?.Destroyed == true) == true
            );
    }

    /// <summary>
    /// Returns the header for a represented force.
    /// </summary>
    /// <param name="uiContext">The current strategy UI context.</param>
    /// <param name="ownerInstanceId">The represented owner identifier.</param>
    /// <returns>The displayed force header.</returns>
    private static string GetForcesHeader(UIContext uiContext, string ownerInstanceId)
    {
        return GameText.Format(
            "Battle.Forces",
            $"{GetOwnerLabel(uiContext, ownerInstanceId, GameText.Label("Unknown"))} Forces"
        );
    }

    /// <summary>
    /// Returns the display title for a completed-result category.
    /// </summary>
    /// <param name="category">The selected result category.</param>
    /// <returns>The displayed category title.</returns>
    private static string GetCategoryTitle(BattleResultCategory category)
    {
        return category switch
        {
            BattleResultCategory.Starfighters => GameText.Label("Starfighters"),
            BattleResultCategory.Manufacturing => GameText.Label("Manufacturing Facilities"),
            BattleResultCategory.Defense => GameText.Label("Defensive Facilities"),
            BattleResultCategory.Troops => GameText.Label("Troops"),
            BattleResultCategory.Personnel => GameText.Label("Personnel"),
            _ => GameText.Label("Capital Ships"),
        };
    }

    /// <summary>
    /// Returns result-table column headers for a selected category.
    /// </summary>
    /// <param name="category">The selected result category.</param>
    /// <returns>The displayed column headers in source order.</returns>
    private static IReadOnlyList<string> GetColumnHeaders(BattleResultCategory category)
    {
        return category == BattleResultCategory.Personnel
            ? new[]
            {
                GameText.Label("Survivors"),
                GameText.Label("Captured"),
                GameText.Label("Killed"),
            }
            : new[] { GameText.Label("Operational"), GameText.Label("Destroyed") };
    }

    /// <summary>
    /// Returns the configured filter-button theme for a completed-result category.
    /// </summary>
    /// <param name="theme">The active battle-alert theme.</param>
    /// <param name="category">The requested result category.</param>
    /// <returns>The category button theme.</returns>
    private static WindowButtonImageTheme GetCategoryButtonTheme(
        BattleAlertWindowTheme theme,
        BattleResultCategory category
    )
    {
        return category switch
        {
            BattleResultCategory.Starfighters => theme?.ResultStarfightersButton,
            BattleResultCategory.Manufacturing => theme?.ResultManufacturingButton,
            BattleResultCategory.Defense => theme?.ResultDefenseButton,
            BattleResultCategory.Troops => theme?.ResultTroopsButton,
            BattleResultCategory.Personnel => theme?.ResultPersonnelButton,
            _ => theme?.ResultCapitalShipsButton,
        };
    }

    /// <summary>
    /// Resolves a result category button's bounds within its own strip.
    /// </summary>
    /// <param name="theme">The active battle-alert theme.</param>
    /// <param name="buttonTheme">The selected category button theme.</param>
    /// <param name="planetary">Whether the result uses the planetary strip.</param>
    /// <param name="category">The requested result category.</param>
    /// <param name="slot">The category's position in the selected strip.</param>
    /// <returns>The category button bounds.</returns>
    private static RectInt GetCategoryButtonBounds(
        BattleAlertWindowTheme theme,
        WindowButtonImageTheme buttonTheme,
        bool planetary,
        BattleResultCategory category,
        int slot
    )
    {
        SourceRectLayout layout = planetary
            ? GetPlanetaryCategoryLayout(theme, category)
            : buttonTheme?.SourceLayout;
        return GetSourceBounds(layout)
            ?? BattleResultCategoryCatalog.GetDefaultButtonBounds(planetary, slot);
    }

    /// <summary>
    /// Returns the planetary-result layout for one category.
    /// </summary>
    /// <param name="theme">The active battle-alert theme.</param>
    /// <param name="category">The requested result category.</param>
    /// <returns>The configured contextual layout.</returns>
    private static SourceRectLayout GetPlanetaryCategoryLayout(
        BattleAlertWindowTheme theme,
        BattleResultCategory category
    )
    {
        return category switch
        {
            BattleResultCategory.CapitalShips => theme?.PlanetaryResultCapitalShipsLayout,
            BattleResultCategory.Starfighters => theme?.PlanetaryResultStarfightersLayout,
            BattleResultCategory.Manufacturing => theme?.PlanetaryResultManufacturingLayout,
            BattleResultCategory.Defense => theme?.PlanetaryResultDefenseLayout,
            BattleResultCategory.Troops => theme?.PlanetaryResultTroopsLayout,
            BattleResultCategory.Personnel => theme?.PlanetaryResultPersonnelLayout,
            _ => null,
        };
    }

    /// <summary>
    /// Returns the faction color represented by a result owner.
    /// </summary>
    /// <param name="uiContext">The current strategy UI context.</param>
    /// <param name="ownerInstanceId">The represented owner identifier.</param>
    /// <returns>The configured faction color, or white when no owner is available.</returns>
    private static Color GetOwnerColor(UIContext uiContext, string ownerInstanceId)
    {
        return uiContext == null || string.IsNullOrEmpty(ownerInstanceId)
            ? Color.white
            : uiContext.ResolveFactionColor(ownerInstanceId);
    }

    /// <summary>
    /// Returns whether the player's represented combat side may retreat.
    /// </summary>
    /// <param name="pending">The pending encounter.</param>
    /// <param name="playerFactionId">The current player faction identifier.</param>
    /// <returns>True when the player's side may retreat.</returns>
    private static bool CanPlayerRetreat(PendingCombatResult pending, string playerFactionId)
    {
        if (pending == null || string.IsNullOrEmpty(playerFactionId))
            return false;
        string attackerOwnerInstanceId = pending.AttackerOwnerInstanceID;
        string defenderOwnerInstanceId = pending.DefenderOwnerInstanceID;
        if (attackerOwnerInstanceId == playerFactionId)
            return pending.AttackerCanRetreat;
        if (defenderOwnerInstanceId == playerFactionId)
            return pending.DefenderCanRetreat;
        return false;
    }

    /// <summary>
    /// Returns a faction-derived label for an owner.
    /// </summary>
    /// <param name="uiContext">The current strategy UI context.</param>
    /// <param name="ownerInstanceId">The represented owner identifier.</param>
    /// <param name="fallback">The fallback label.</param>
    /// <returns>The displayed side label.</returns>
    private static string GetOwnerLabel(
        UIContext uiContext,
        string ownerInstanceId,
        string fallback
    )
    {
        Faction faction = uiContext
            ?.GetFactionPresentations()
            ?.FirstOrDefault(item => item?.InstanceID == ownerInstanceId);
        string factionName = faction?.LocalizedName();
        return string.IsNullOrEmpty(factionName) ? fallback : factionName;
    }

    /// <summary>
    /// Returns a completed-result side label from its fleet.
    /// </summary>
    /// <param name="uiContext">The current strategy UI context.</param>
    /// <param name="result">The completed combat result.</param>
    /// <param name="side">The represented combat side.</param>
    /// <param name="fallback">The fallback label.</param>
    /// <returns>The displayed side label.</returns>
    private static string GetSideLabel(
        UIContext uiContext,
        SpaceCombatResult result,
        CombatSide side,
        string fallback
    )
    {
        return GetOwnerLabel(uiContext, result?.GetOwner(side), fallback);
    }

    /// <summary>
    /// Returns a texture from the current UI context.
    /// </summary>
    /// <param name="uiContext">The current strategy UI context.</param>
    /// <param name="path">The configured texture path.</param>
    /// <returns>The loaded texture, or null when unavailable.</returns>
    private static Texture2D GetTexture(UIContext uiContext, string path)
    {
        return uiContext?.GetTexture(path);
    }

    /// <summary>
    /// Returns a planet display name with the established missing-planet fallback.
    /// </summary>
    /// <param name="planet">The planet to name.</param>
    /// <returns>The displayed planet name.</returns>
    internal static string GetPlanetName(Planet planet)
    {
        return planet?.LocalizedName() ?? GameText.Label("Unknown System");
    }
}
