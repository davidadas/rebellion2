using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game;
using Rebellion.Game.Encyclopedia;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;
using UnityEngine;

/// <summary>
/// Provides strategy presentation state, theme lookup, and UI assets.
/// </summary>
public sealed class UIContext
{
    private GameRoot game;
    private readonly FactionThemeLibrary themeLibrary;
    private readonly EncyclopediaCatalog packCatalog;
    private EncyclopediaCatalog campaignCatalog;
    private Officer[] catalogOfficers;
    private (string Image, string Background)[] catalogOfficerArtwork;
    private readonly Func<string, Texture2D> loadTexture;
    private readonly Func<string, Texture2D> loadSmoothTexture;
    private readonly Func<string, Color32, Texture2D> loadAlphaTintedTexture;
    private readonly Func<Texture2D, RectInt> getTextureContentBounds;
    private IReadOnlyList<Faction> factionPresentations;
    private GameConfig.GarrisonConfig garrisonConfig;
    private int ownershipTransferThreshold;
    private Faction playerFactionPresentation;
    private string playerFactionInstanceId;

    public GameRoot Game => game;

    public EncyclopediaCatalog EncyclopediaCatalog
    {
        get
        {
            IReadOnlyList<Officer> officers = game.RegisteredOfficers;
            if (
                catalogOfficers?.SequenceEqual(officers) != true
                || catalogOfficerArtwork == null
                || officers
                    .Select(officer =>
                        (
                            officer.GetImagePath(OfficerArtworkSlot.Encyclopedia),
                            officer.GetImagePath(OfficerArtworkSlot.Background)
                        )
                    )
                    .Where((artwork, index) => artwork != catalogOfficerArtwork[index])
                    .Any()
            )
            {
                catalogOfficers = officers.ToArray();
                catalogOfficerArtwork = officers
                    .Select(officer =>
                        (
                            officer.GetImagePath(OfficerArtworkSlot.Encyclopedia),
                            officer.GetImagePath(OfficerArtworkSlot.Background)
                        )
                    )
                    .ToArray();
                campaignCatalog = EncyclopediaCatalogBuilder.IncludeCampaignOfficers(
                    packCatalog,
                    officers,
                    themeLibrary.GetEncyclopediaArtworkBackground
                );
            }
            return campaignCatalog;
        }
    }

    /// <summary>
    /// Creates a presentation context for one active game.
    /// </summary>
    /// <param name="game">The active game.</param>
    /// <param name="themeLibrary">The faction-theme library.</param>
    /// <param name="encyclopediaCatalog">The Encyclopedia catalog.</param>
    /// <param name="loadTexture">The active content texture resolver.</param>
    /// <param name="getTextureContentBounds">The optional visible-pixel bounds resolver.</param>
    /// <param name="loadSmoothTexture">The optional resolver for substantially reduced artwork.</param>
    /// <param name="loadAlphaTintedTexture">The optional resolver for colorized shared alpha masks.</param>
    public UIContext(
        GameRoot game,
        FactionThemeLibrary themeLibrary,
        EncyclopediaCatalog encyclopediaCatalog,
        Func<string, Texture2D> loadTexture,
        Func<Texture2D, RectInt> getTextureContentBounds = null,
        Func<string, Texture2D> loadSmoothTexture = null,
        Func<string, Color32, Texture2D> loadAlphaTintedTexture = null
    )
    {
        if (game == null)
            throw new ArgumentNullException(nameof(game));

        if (themeLibrary == null)
            throw new ArgumentNullException(nameof(themeLibrary));

        if (encyclopediaCatalog == null)
            throw new ArgumentNullException(nameof(encyclopediaCatalog));
        if (loadTexture == null)
            throw new ArgumentNullException(nameof(loadTexture));

        SetGame(game);
        this.themeLibrary = themeLibrary;
        this.loadTexture = loadTexture;
        this.loadSmoothTexture = loadSmoothTexture ?? loadTexture;
        this.loadAlphaTintedTexture = loadAlphaTintedTexture;
        this.getTextureContentBounds =
            getTextureContentBounds
            ?? (
                texture =>
                    texture == null ? default : new RectInt(0, 0, texture.width, texture.height)
            );
        packCatalog = encyclopediaCatalog;
    }

    /// <summary>
    /// Replaces the game used for strategy projection after a hot load.
    /// </summary>
    /// <param name="newGame">The replacement active game.</param>
    public void ReplaceGame(GameRoot newGame)
    {
        SetGame(newGame);
    }

    /// <summary>
    /// Gets the configured theme for a faction identifier.
    /// </summary>
    /// <param name="factionInstanceId">The faction identifier.</param>
    /// <returns>The matching theme or the configured default theme.</returns>
    public FactionTheme GetTheme(string factionInstanceId)
    {
        return themeLibrary.GetTheme(factionInstanceId);
    }

    /// <summary>
    /// Resolves optional faction artwork without throwing for an unidentified faction.
    /// </summary>
    /// <param name="factionInstanceId">The faction identifier, or null for Neutral.</param>
    /// <param name="theme">The theme bound to the identifier.</param>
    /// <returns>Whether the theme is available.</returns>
    internal bool TryGetTheme(string factionInstanceId, out FactionTheme theme) =>
        themeLibrary.TryGetTheme(factionInstanceId, out theme);

    /// <summary>
    /// Gets the current player faction's presentation theme.
    /// </summary>
    /// <returns>The current player faction theme.</returns>
    public FactionTheme GetPlayerFactionTheme()
    {
        return GetTheme(playerFactionInstanceId);
    }

    /// <summary>
    /// Loads the requested mission icon from the viewing faction's theme.
    /// </summary>
    /// <param name="factionInstanceId">The faction displaying the mission, or null for Neutral.</param>
    /// <param name="key">The mission icon key.</param>
    /// <param name="small">Whether the compact icon is requested.</param>
    /// <returns>The faction's configured mission texture, when available.</returns>
    public Texture2D GetMissionIconTexture(string factionInstanceId, string key, bool small) =>
        GetTexture(GetTheme(factionInstanceId).MissionIcons?.GetImagePath(key, small));

    /// <summary>
    /// Gets the current player faction identifier.
    /// </summary>
    /// <returns>The current player faction identifier.</returns>
    public string GetPlayerFactionInstanceID()
    {
        return playerFactionInstanceId;
    }

    /// <summary>
    /// Gets detached faction identities used by presentation-only faction selectors.
    /// </summary>
    /// <returns>The known faction identities.</returns>
    public IReadOnlyList<Faction> GetFactionPresentations()
    {
        return factionPresentations;
    }

    /// <summary>
    /// Gets detached identity data for the current player faction.
    /// </summary>
    /// <returns>The player faction presentation, or <see langword="null"/>.</returns>
    public Faction GetPlayerFactionPresentation()
    {
        return playerFactionPresentation;
    }

    /// <summary>
    /// Gets the presentation snapshot of the configured garrison rules.
    /// </summary>
    /// <returns>An independent copy of the active garrison rules.</returns>
    public GameConfig.GarrisonConfig GetGarrisonConfig()
    {
        return garrisonConfig;
    }

    /// <summary>
    /// Gets the support threshold used to present planetary control.
    /// </summary>
    /// <returns>The configured ownership-transfer threshold.</returns>
    public int GetOwnershipTransferThreshold()
    {
        return ownershipTransferThreshold;
    }

    /// <summary>
    /// Replaces the active game and captures presentation-safe faction identity metadata.
    /// </summary>
    /// <param name="newGame">The replacement active game.</param>
    private void SetGame(GameRoot newGame)
    {
        game = newGame ?? throw new ArgumentNullException(nameof(newGame));
        catalogOfficers = null;
        playerFactionInstanceId = !string.IsNullOrWhiteSpace(game.LocalPlayerFactionID)
            ? game.LocalPlayerFactionID
            : game.GetPlayers()
                .FirstOrDefault(player => player.ControllerType == PlayerControllerType.Human)
                ?.FactionID
                ?? game.Summary?.PlayerFactionID
                ?? string.Empty;
        factionPresentations = game.GetFactions()
            .Where(faction => faction != null)
            .Select(faction => new Faction
            {
                InstanceID = faction.InstanceID,
                DisplayName = faction.DisplayName,
            })
            .ToList()
            .AsReadOnly();
        playerFactionPresentation = factionPresentations.FirstOrDefault(faction =>
            string.Equals(faction.InstanceID, playerFactionInstanceId, StringComparison.Ordinal)
        );
        garrisonConfig = game.Config?.AI?.Garrison?.CreateCopy() ?? new GameConfig.GarrisonConfig();
        ownershipTransferThreshold = game.Config?.SupportShift?.OwnershipTransferThreshold ?? 0;
    }

    /// <summary>
    /// Resolves the configured display color for a faction.
    /// </summary>
    /// <param name="factionInstanceId">The faction identifier.</param>
    /// <returns>The configured faction color.</returns>
    public Color ResolveFactionColor(string factionInstanceId)
    {
        return GetTheme(factionInstanceId).GetPrimaryColor();
    }

    /// <summary>
    /// Resolves a texture by resource path.
    /// </summary>
    /// <param name="path">The resource path.</param>
    /// <returns>The resolved texture, or <see langword="null"/>.</returns>
    public Texture2D GetTexture(string path)
    {
        if (string.IsNullOrEmpty(path))
            return null;

        return loadTexture(path);
    }

    /// <summary>
    /// Resolves an officer image, cascading through active Force-rank tiers down to default artwork if a texture is missing.
    /// </summary>
    /// <param name="officer">The represented officer.</param>
    /// <param name="slot">The artwork slot being displayed.</param>
    /// <returns>The first available image texture, or <see langword="null"/>.</returns>
    public Texture2D GetOfficerArtworkTexture(Officer officer, OfficerArtworkSlot slot)
    {
        if (officer == null)
            return null;
        foreach (string candidate in officer.GetImagePathCandidates(slot))
        {
            Texture2D texture = GetTexture(candidate);
            if (texture != null)
                return texture;
        }
        return null;
    }

    /// <summary>
    /// Resolves artwork through the loader intended for substantial on-screen reduction.
    /// </summary>
    /// <param name="path">The resource path.</param>
    /// <returns>The smoothly filtered texture, or <see langword="null"/>.</returns>
    public Texture2D GetSmoothTexture(string path)
    {
        if (string.IsNullOrEmpty(path))
            return null;

        return loadSmoothTexture(path);
    }

    /// <summary>
    /// Resolves a shared alpha mask using one faction-configured color.
    /// </summary>
    /// <param name="path">The shared mask content address.</param>
    /// <param name="color">The color applied independently of the mask's source RGB.</param>
    /// <returns>The tinted texture, or the regular texture when no tint resolver is configured.</returns>
    public Texture2D GetAlphaTintedTexture(string path, Color color)
    {
        if (string.IsNullOrEmpty(path))
            return null;
        return loadAlphaTintedTexture?.Invoke(path, (Color32)color) ?? GetTexture(path);
    }

    /// <summary>
    /// Resolves legacy theme artwork or its color-scheme mask through the same asset source.
    /// </summary>
    /// <param name="path">The theme image address.</param>
    /// <param name="theme">The faction theme supplying the image and optional scheme.</param>
    /// <param name="mask">The color setting used by this image.</param>
    /// <returns>The texture for this interface element.</returns>
    internal Texture2D GetFactionMask(string path, FactionTheme theme, FactionMaskColor mask) =>
        theme?.GetMaskTint(mask) is Color tint
            ? GetAlphaTintedTexture(path, tint)
            : GetTexture(path);

    /// <summary>
    /// Gets the smallest texture rectangle containing every visible pixel.
    /// </summary>
    /// <param name="texture">The texture to measure.</param>
    /// <returns>The visible-pixel bounds.</returns>
    public RectInt GetTextureContentBounds(Texture2D texture)
    {
        return getTextureContentBounds(texture);
    }

    /// <summary>
    /// Resolves a scene node's regular or compact display texture.
    /// </summary>
    /// <param name="node">The scene node to represent.</param>
    /// <param name="small">Whether compact artwork is preferred.</param>
    /// <returns>The resolved display texture, or <see langword="null"/>.</returns>
    public Texture2D GetEntityTexture(ISceneNode node, bool small)
    {
        if (node == null)
            return null;

        Officer officer = node as Officer;
        OfficerImageSet officerImages = officer?.GetImageSet();
        string path = officerImages?.DisplayImagePath ?? node.GetDisplayImagePath();
        if (string.IsNullOrEmpty(path))
            return null;

        if (small)
        {
            Texture2D configuredSmallTexture =
                officer != null
                    ? GetOfficerArtworkTexture(officer, OfficerArtworkSlot.SmallDisplay)
                    : GetTexture(node.SmallDisplayImagePath);
            if (configuredSmallTexture != null)
                return configuredSmallTexture;

            if (officer != null)
            {
                foreach (
                    string candidate in officer.GetImagePathCandidates(OfficerArtworkSlot.Display)
                )
                {
                    Texture2D smallCandidate = GetTexture(GetSmallTexturePath(candidate));
                    if (smallCandidate != null)
                        return smallCandidate;
                }
            }
            else
            {
                Texture2D smallTexture = GetTexture(GetSmallTexturePath(path));
                if (smallTexture != null)
                    return smallTexture;
            }
        }

        return officer != null
            ? GetOfficerArtworkTexture(officer, OfficerArtworkSlot.Display)
            : GetTexture(path);
    }

    /// <summary>
    /// Resolves transient status artwork for a scene node.
    /// </summary>
    /// <param name="node">The scene node to inspect.</param>
    /// <param name="small">Whether compact artwork is preferred.</param>
    /// <returns>The resolved status texture, or <see langword="null"/>.</returns>
    public Texture2D GetEntityStatusTexture(ISceneNode node, bool small)
    {
        string path = GetEntityStatusImagePath(node, small);
        if (node is not Officer officer || string.IsNullOrEmpty(path))
            return GetTexture(path);
        OfficerImageSet images = officer.GetImageSet();
        OfficerArtworkSlot slot =
            officer.InjuryPoints > 0 && !string.IsNullOrEmpty(images.InjuredImagePath)
                ? OfficerArtworkSlot.Injured
            : small && !string.IsNullOrEmpty(images.InTransitSmallImagePath)
                ? OfficerArtworkSlot.InTransitSmall
            : OfficerArtworkSlot.InTransit;
        return GetOfficerArtworkTexture(officer, slot);
    }

    /// <summary>
    /// Resolves the captured overlay for a captured officer.
    /// </summary>
    /// <param name="node">The scene node to inspect.</param>
    /// <returns>The captured overlay texture, or <see langword="null"/>.</returns>
    public Texture2D GetEntityCapturedOverlayTexture(ISceneNode node)
    {
        return node is Officer { IsCaptured: true } officer
            ? GetOfficerArtworkTexture(officer, OfficerArtworkSlot.CapturedOverlay)
            : null;
    }

    /// <summary>
    /// Resolves a planet texture while honoring destroyed-planet presentation.
    /// </summary>
    /// <param name="planet">The planet to represent.</param>
    /// <param name="iconPath">The regular planet icon path.</param>
    /// <returns>The resolved planet texture, or <see langword="null"/>.</returns>
    public Texture2D GetPlanetTexture(Planet planet, string iconPath)
    {
        if (planet == null)
            return null;

        string path = planet.IsDestroyed
            ? GetPlayerFactionTheme()?.GalaxyBackground?.DestroyedPlanetIconPath
            : iconPath;

        return GetTexture(path);
    }

    /// <summary>
    /// Resolves a planet's configured display texture.
    /// </summary>
    /// <param name="planet">The planet to represent.</param>
    /// <returns>The resolved planet texture, or <see langword="null"/>.</returns>
    public Texture2D GetPlanetTexture(Planet planet)
    {
        return GetPlanetTexture(planet, planet?.GetPlanetIconPath());
    }

    /// <summary>
    /// Gets all configured non-default faction themes in load order.
    /// </summary>
    /// <returns>An isolated list of faction themes.</returns>
    public List<FactionTheme> GetAllThemes()
    {
        return themeLibrary.GetAllThemes();
    }

    /// <summary>
    /// Selects the configured transient status image path for a scene node.
    /// </summary>
    /// <param name="node">The scene node to inspect.</param>
    /// <param name="small">Whether compact artwork is preferred.</param>
    /// <returns>The selected resource path, or <see langword="null"/>.</returns>
    private static string GetEntityStatusImagePath(ISceneNode node, bool small)
    {
        if (node == null)
            return null;

        OfficerImageSet officerImages = (node as Officer)?.GetImageSet();
        string injuredPath = officerImages?.InjuredImagePath ?? node.InjuredImagePath;
        string inTransitSmallPath =
            officerImages?.InTransitSmallImagePath ?? node.InTransitSmallImagePath;
        string inTransitPath = officerImages?.InTransitImagePath ?? node.InTransitImagePath;

        if (node is Officer { InjuryPoints: > 0 } && !string.IsNullOrEmpty(injuredPath))
            return injuredPath;

        if (
            node is IMovable movable
            && movable.GetTransitMovement() != null
            && !string.IsNullOrEmpty(SelectStatusPath(small, inTransitSmallPath, inTransitPath))
        )
            return SelectStatusPath(small, inTransitSmallPath, inTransitPath);

        if (
            node is CapitalShip capitalShip
            && capitalShip.NeedsRepair
            && !string.IsNullOrEmpty(
                SelectStatusPath(small, node.DamagedSmallImagePath, node.DamagedImagePath)
            )
        )
            return SelectStatusPath(small, node.DamagedSmallImagePath, node.DamagedImagePath);

        if (
            node is Starfighter starfighter
            && starfighter.HasLosses()
            && !string.IsNullOrEmpty(
                SelectStatusPath(small, node.DamagedSmallImagePath, node.DamagedImagePath)
            )
        )
            return SelectStatusPath(small, node.DamagedSmallImagePath, node.DamagedImagePath);

        return null;
    }

    /// <summary>
    /// Selects a preferred resource path with a fallback.
    /// </summary>
    /// <param name="preferredPath">The preferred resource path.</param>
    /// <param name="fallbackPath">The fallback resource path.</param>
    /// <returns>The preferred non-empty path or the fallback.</returns>
    private static string SelectStatusPath(string preferredPath, string fallbackPath)
    {
        return !string.IsNullOrEmpty(preferredPath) ? preferredPath : fallbackPath;
    }

    /// <summary>
    /// Selects compact or regular status artwork according to presentation mode.
    /// </summary>
    /// <param name="small">Whether compact artwork is preferred.</param>
    /// <param name="smallPath">The compact resource path.</param>
    /// <param name="normalPath">The regular resource path.</param>
    /// <returns>The selected resource path.</returns>
    private static string SelectStatusPath(bool small, string smallPath, string normalPath)
    {
        return small ? SelectStatusPath(smallPath, normalPath) : normalPath;
    }

    /// <summary>
    /// Converts a primary display path to its compact-art naming convention.
    /// </summary>
    /// <param name="path">The primary display resource path.</param>
    /// <returns>The compact display resource path.</returns>
    private static string GetSmallTexturePath(string path)
    {
        const string primarySuffix = "_primary";
        return path.EndsWith(primarySuffix, StringComparison.OrdinalIgnoreCase)
            ? path[..^primarySuffix.Length] + "_small"
            : $"{path}_small";
    }
}
