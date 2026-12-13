using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Missions;
using Rebellion.Game.UIState;
using Rebellion.Game.Units;
using UnityEngine;

/// <summary>
/// Owns strategy bookmark slots, reconciliation, restoration, and presentation projection.
/// </summary>
public sealed class BookmarkController
{
    private readonly BookmarkEntry[] bookmarks;
    private List<BookmarkedItem> savedBookmarks;
    private readonly UIContext uiContext;

    /// <summary>
    /// Creates bookmark storage from the active faction's authored slot layout.
    /// </summary>
    /// <param name="uiContext">The active strategy presentation context.</param>
    /// <param name="savedBookmarks">The durable bookmark records to read and update.</param>
    public BookmarkController(UIContext uiContext, List<BookmarkedItem> savedBookmarks)
    {
        this.uiContext = uiContext ?? throw new ArgumentNullException(nameof(uiContext));
        StrategyBookmarkLayout layout = uiContext.GetPlayerFactionTheme()?.StrategyBookmarkLayout;
        if (layout == null)
            throw new MissingReferenceException("StrategyBookmarkLayout is missing.");

        bookmarks = new BookmarkEntry[layout.GetSlotCount()];
        ResetSession(savedBookmarks);
    }

    /// <summary>
    /// Replaces bookmark state after the active game changes.
    /// </summary>
    /// <param name="nextBookmarks">The replacement game's durable bookmarks.</param>
    public void ResetSession(List<BookmarkedItem> nextBookmarks)
    {
        savedBookmarks = nextBookmarks ?? throw new ArgumentNullException(nameof(nextBookmarks));
        Array.Clear(bookmarks, 0, bookmarks.Length);
        foreach (BookmarkedItem bookmark in savedBookmarks)
        {
            if (
                bookmark?.SlotIndex is int slotIndex
                && slotIndex >= 0
                && slotIndex < bookmarks.Length
            )
                bookmarks[slotIndex] = new BookmarkEntry(bookmark);
        }
    }

    /// <summary>
    /// Projects every bookmark slot into immutable presentation data.
    /// </summary>
    /// <returns>The bookmark presentations in stable slot order.</returns>
    public IReadOnlyList<BookmarkRenderData> BuildRenderData()
    {
        List<BookmarkRenderData> data = new List<BookmarkRenderData>(bookmarks.Length);
        foreach (BookmarkEntry bookmark in bookmarks)
        {
            var artwork = GetBookmarkArtwork(bookmark);
            data.Add(
                new BookmarkRenderData(
                    bookmark?.Planet != null,
                    GetBookmarkLabel(bookmark),
                    artwork.Texture,
                    artwork.Crop
                )
            );
        }

        return data;
    }

    /// <summary>
    /// Requests every small bookmark icon that can appear as bookmark ownership changes.
    /// </summary>
    internal void RequestIconTextures()
    {
        List<FactionTheme> themes = uiContext.GetAllThemes();
        foreach (FactionTheme theme in themes)
        {
            StrategyBookmarkIcons icons = theme?.StrategyBookmarkIcons;
            uiContext.GetTexture(icons?.FacilityImagePath);
            uiContext.GetTexture(icons?.DefenseImagePath);
            uiContext.GetTexture(icons?.FleetImagePath);
            uiContext.GetTexture(icons?.MissionImagePath);
        }
        GetBookmarkFactionArtwork(null, PlanetIcon.Facility);
        GetBookmarkFactionArtwork(null, PlanetIcon.Defense);
        GetBookmarkFactionArtwork(null, PlanetIcon.Fleet);
        GetBookmarkFactionArtwork(null, PlanetIcon.Mission);
    }

    /// <summary>
    /// Adds one bookmark to the first available authored slot.
    /// </summary>
    /// <param name="icon">The bookmarked feature category.</param>
    /// <param name="x">The source-space horizontal window coordinate.</param>
    /// <param name="y">The source-space vertical window coordinate.</param>
    /// <param name="planet">The bookmarked galaxy-map planet.</param>
    /// <returns>True when an available slot accepted the bookmark.</returns>
    public bool TryAdd(PlanetIcon icon, int x, int y, GalaxyMapPlanet planet)
    {
        if (planet == null || icon == PlanetIcon.None)
            return false;

        for (int i = 0; i < bookmarks.Length; i++)
        {
            if (bookmarks[i] != null)
                continue;

            BookmarkEntry entry = new BookmarkEntry(icon, x, y, planet);
            entry.State.SlotIndex = i;
            bookmarks[i] = entry;
            savedBookmarks.Add(entry.State);
            return true;
        }

        return false;
    }

    /// <summary>
    /// Removes and returns the bookmark stored in one slot.
    /// </summary>
    /// <param name="index">The zero-based authored slot index.</param>
    /// <param name="bookmark">Receives the removed bookmark.</param>
    /// <returns>True when the slot contained a valid bookmark.</returns>
    public bool TryTake(int index, out BookmarkEntry bookmark)
    {
        bookmark = null;
        if (index < 0 || index >= bookmarks.Length)
            return false;

        bookmark = bookmarks[index];
        if (bookmark?.Planet == null)
            return false;

        bookmarks[index] = null;
        savedBookmarks.Remove(bookmark.State);
        return true;
    }

    /// <summary>
    /// Removes and returns a bookmark matching one planet and feature category.
    /// </summary>
    /// <param name="planet">The bookmarked galaxy-map planet.</param>
    /// <param name="icon">The bookmarked feature category.</param>
    /// <returns>The removed bookmark, or null when no slot matches.</returns>
    public BookmarkEntry Take(GalaxyMapPlanet planet, PlanetIcon icon)
    {
        for (int i = 0; i < bookmarks.Length; i++)
        {
            BookmarkEntry bookmark = bookmarks[i];
            if (bookmark?.Planet != planet || bookmark.Icon != icon)
                continue;

            bookmarks[i] = null;
            savedBookmarks.Remove(bookmark.State);
            return bookmark;
        }

        return null;
    }

    /// <summary>
    /// Replaces stale bookmarked planet projections from the latest visible galaxy snapshot.
    /// </summary>
    /// <param name="sectors">The latest visible galaxy sectors.</param>
    public void ReconcilePlanets(IReadOnlyList<GalaxyMapSector> sectors)
    {
        if (sectors == null)
            return;

        Dictionary<string, GalaxyMapPlanet> planetsById = BuildPlanetLookup(sectors);
        for (int i = 0; i < bookmarks.Length; i++)
        {
            string planetId = bookmarks[i]?.State?.TargetInstanceID;
            if (planetId == null)
                continue;

            if (planetsById.TryGetValue(planetId, out GalaxyMapPlanet freshPlanet))
                bookmarks[i].ReconcilePlanet(freshPlanet);
        }
    }

    /// <summary>
    /// Builds a stable planet lookup from the latest visible galaxy sectors.
    /// </summary>
    /// <param name="sectors">The visible galaxy sectors.</param>
    /// <returns>Galaxy-map planets keyed by persistent planet identifier.</returns>
    private static Dictionary<string, GalaxyMapPlanet> BuildPlanetLookup(
        IReadOnlyList<GalaxyMapSector> sectors
    )
    {
        Dictionary<string, GalaxyMapPlanet> planetsById = new Dictionary<string, GalaxyMapPlanet>();
        foreach (GalaxyMapSector sector in sectors)
        {
            if (sector?.Planets == null)
                continue;

            foreach (GalaxyMapPlanet planet in sector.Planets)
            {
                string planetId = planet?.Planet?.InstanceID;
                if (planetId != null)
                    planetsById[planetId] = planet;
            }
        }

        return planetsById;
    }

    /// <summary>
    /// Gets one bookmark's displayed planet name.
    /// </summary>
    /// <param name="bookmark">The bookmark to project.</param>
    /// <returns>The displayed planet name, or an empty string.</returns>
    private string GetBookmarkLabel(BookmarkEntry bookmark)
    {
        if (bookmark?.Planet == null)
            return string.Empty;

        return bookmark.Planet.Planet?.GetDisplayName() ?? string.Empty;
    }

    /// <summary>
    /// Resolves one bookmark's feature icon from current domain state and faction theme.
    /// </summary>
    /// <param name="bookmark">The bookmark to project.</param>
    /// <returns>The resolved artwork, or an empty result when there is no supported bookmark target.</returns>
    private (Texture2D Texture, RectInt Crop) GetBookmarkArtwork(BookmarkEntry bookmark)
    {
        Planet planet = bookmark?.Planet?.Planet;
        if (planet == null)
            return default;

        PlanetIcon icon = bookmark.Icon;
        return icon switch
        {
            PlanetIcon.Facility or PlanetIcon.Defense => GetBookmarkFactionArtwork(
                planet.OwnerInstanceID,
                icon
            ),
            PlanetIcon.Fleet => GetBookmarkFleetArtwork(planet),
            PlanetIcon.Mission => GetBookmarkMissionArtwork(planet),
            _ => default,
        };
    }

    /// <summary>
    /// Uses the player's fleet artwork first, then another fleet owner's, then the planet owner's.
    /// </summary>
    /// <param name="planet">The bookmarked planet.</param>
    /// <returns>The resolved fleet bookmark artwork.</returns>
    private (Texture2D Texture, RectInt Crop) GetBookmarkFleetArtwork(Planet planet)
    {
        (string player, string other) = GetPresentFactionIDs(
            planet.GetChildren<Fleet>().Select(fleet => fleet.OwnerInstanceID),
            planet.OwnerInstanceID
        );
        return GetBookmarkFactionArtwork(
            player ?? other ?? planet.OwnerInstanceID,
            PlanetIcon.Fleet
        );
    }

    /// <summary>
    /// Uses opposing mission participants first, then the player's, then neutral artwork.
    /// </summary>
    /// <param name="planet">The bookmarked planet.</param>
    /// <returns>The resolved mission bookmark artwork.</returns>
    private (Texture2D Texture, RectInt Crop) GetBookmarkMissionArtwork(Planet planet)
    {
        (string player, string other) = GetPresentFactionIDs(
            GetMissionParticipantFactionIDs(planet),
            planet.OwnerInstanceID
        );
        return GetBookmarkFactionArtwork(other ?? player, PlanetIcon.Mission);
    }

    /// <summary>
    /// Resolves one themed icon and frames any positioned Neutral planet artwork reused by it.
    /// </summary>
    /// <param name="factionId">The faction presentation identifier.</param>
    /// <param name="icon">The feature category.</param>
    /// <returns>The icon and its optional visible-pixel crop.</returns>
    private (Texture2D Texture, RectInt Crop) GetBookmarkFactionArtwork(
        string factionId,
        PlanetIcon icon
    )
    {
        FactionTheme theme = uiContext.GetTheme(factionId);
        string path = GetBookmarkImagePath(theme?.StrategyBookmarkIcons, icon);
        if (!string.IsNullOrEmpty(factionId))
            return (uiContext.GetTexture(path), default);

        Texture2D texture = uiContext.GetSmoothTexture(path);
        PlanetOverlayIcons overlays = theme?.PlanetOverlayTheme?.PlanetOverlayIcons;
        string overlayPath = icon switch
        {
            PlanetIcon.Facility => overlays?.Buildings?.NormalImagePath,
            PlanetIcon.Defense => overlays?.Defenses?.NormalImagePath,
            _ => null,
        };
        RectInt crop =
            texture != null && path == overlayPath
                ? uiContext.GetTextureContentBounds(texture)
                : default;
        return (texture, crop);
    }

    /// <summary>
    /// Selects a bookmark image path from one themed icon collection.
    /// </summary>
    /// <param name="icons">The faction bookmark icons.</param>
    /// <param name="icon">The feature category.</param>
    /// <returns>The selected image path.</returns>
    private static string GetBookmarkImagePath(StrategyBookmarkIcons icons, PlanetIcon icon)
    {
        return icon switch
        {
            PlanetIcon.Facility => icons?.FacilityImagePath,
            PlanetIcon.Defense => icons?.DefenseImagePath,
            PlanetIcon.Fleet => icons?.FleetImagePath,
            PlanetIcon.Mission => icons?.MissionImagePath,
            _ => null,
        };
    }

    /// <summary>
    /// Enumerates faction identifiers for active participants assigned to missions at the planet.
    /// </summary>
    /// <param name="planet">The planet to inspect.</param>
    /// <returns>The faction identifiers of assigned primary and decoy participants.</returns>
    private static IEnumerable<string> GetMissionParticipantFactionIDs(Planet planet)
    {
        foreach (Mission mission in planet.GetChildren<Mission>())
        {
            foreach (
                IMissionParticipant participant in mission
                    .GetMainParticipants(includeDisabled: true)
                    .Concat(mission.GetDecoyParticipants(includeDisabled: true))
            )
            {
                if (participant.ParentInstanceID == mission.InstanceID && participant.IsActive())
                    yield return participant.OwnerInstanceID;
            }
        }
    }

    /// <summary>
    /// Finds the player faction and a representative of the other factions present.
    /// </summary>
    /// <param name="presentFactionIds">The faction identifiers currently present.</param>
    /// <param name="ownerFactionId">The planet owner, given lower priority among other factions.</param>
    /// <returns>The player and other faction identifiers, each null when absent.</returns>
    private (string Player, string Other) GetPresentFactionIDs(
        IEnumerable<string> presentFactionIds,
        string ownerFactionId
    )
    {
        string playerFactionId = uiContext.GetPlayerFactionInstanceID();
        string player = null;
        string other = null;
        foreach (string factionId in presentFactionIds)
        {
            if (string.IsNullOrEmpty(factionId))
                continue;

            if (factionId == playerFactionId)
                player = factionId;
            else if (other == null || other == ownerFactionId)
                other = factionId;
        }

        return (player, other);
    }
}
