using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game.Galaxy;
using Rebellion.Game.UIState;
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
    /// Requests the planet marker artwork and fallback icons used by bookmarks.
    /// </summary>
    internal void RequestIconTextures()
    {
        foreach (
            string factionId in uiContext
                .GetAllThemes()
                .Select(theme => theme.FactionInstanceID)
                .Append(null)
        )
        {
            GetBookmarkFactionArtwork(factionId, PlanetIcon.Facility);
            GetBookmarkFactionArtwork(factionId, PlanetIcon.Defense);
            GetBookmarkFactionArtwork(factionId, PlanetIcon.Fleet);
            GetBookmarkFactionArtwork(factionId, PlanetIcon.Mission);
        }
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
    /// <returns>The resolved artwork, or an empty result for an unresolved or unsupported target.</returns>
    private (Texture2D Texture, RectInt Crop) GetBookmarkArtwork(BookmarkEntry bookmark)
    {
        Planet planet = bookmark?.Planet?.Planet;
        if (planet == null)
            return default;

        PlanetIcon icon = bookmark.Icon;
        string playerFactionId = uiContext.GetPlayerFactionInstanceID();
        return icon switch
        {
            PlanetIcon.Facility or PlanetIcon.Defense => GetBookmarkFactionArtwork(
                planet.OwnerInstanceID,
                icon
            ),
            PlanetIcon.Fleet => GetBookmarkFactionArtwork(
                PlanetSectorWindowProjector.GetOverlayFactionID(planet, icon, playerFactionId)
                    ?? planet.OwnerInstanceID,
                icon
            ),
            PlanetIcon.Mission => GetBookmarkFactionArtwork(
                PlanetSectorWindowProjector.GetOverlayFactionID(planet, icon, playerFactionId),
                icon
            ),
            _ => default,
        };
    }

    /// <summary>
    /// Frames the planet marker in the bookmark slot or loads its themed fallback icon.
    /// </summary>
    /// <param name="factionId">The faction presentation identifier.</param>
    /// <param name="icon">The feature category.</param>
    /// <returns>The icon and its optional visible-pixel crop, or an empty result when the theme is missing.</returns>
    private (Texture2D Texture, RectInt Crop) GetBookmarkFactionArtwork(
        string factionId,
        PlanetIcon icon
    )
    {
        if (!uiContext.TryGetTheme(factionId, out FactionTheme theme))
            return default;

        Texture2D marker = uiContext.GetSmoothTexture(
            PlanetSectorWindowProjector.GetOverlayImagePath(theme, icon, pressed: false)
        );
        if (marker != null)
            return (marker, uiContext.GetTextureContentBounds(marker));

        string path = GetBookmarkImagePath(theme.StrategyBookmarkIcons, icon);
        Texture2D fallback = string.IsNullOrEmpty(factionId)
            ? uiContext.GetSmoothTexture(path)
            : uiContext.GetTexture(path);
        return (fallback, default);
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
}
