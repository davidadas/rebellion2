using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Rebellion.Game.Galaxy;
using Rebellion.Game.ShipComponents;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;

namespace Rebellion.Game.Encyclopedia
{
    /// <summary>
    /// Builds encyclopedia catalogs from authored entries and static game data.
    /// </summary>
    public sealed class EncyclopediaCatalogBuilder
    {
        private static readonly TacticalWeaponArc[] _weaponDisplayOrder =
        {
            TacticalWeaponArc.Forward,
            TacticalWeaponArc.Aft,
            TacticalWeaponArc.Port,
            TacticalWeaponArc.Starboard,
        };

        /// <summary>
        /// Builds the encyclopedia catalog from authored entries and static game data.
        /// </summary>
        /// <param name="authoredEntries">The authored encyclopedia entries.</param>
        /// <param name="planetSectors">The static planet sector data.</param>
        /// <param name="buildings">The static building data.</param>
        /// <param name="capitalShips">The static capital ship data.</param>
        /// <param name="starfighters">The static starfighter data.</param>
        /// <param name="regiments">The static regiment data.</param>
        /// <param name="specialForces">The static special forces data.</param>
        /// <param name="officers">The static officer data.</param>
        /// <param name="defaultBackground">Resolves the configured default for a unit and its faction.</param>
        /// <param name="arrivalOfficers">Officers whose authored entries stay hidden until they join.</param>
        /// <returns>The built encyclopedia catalog.</returns>
        public EncyclopediaCatalog Build(
            EncyclopediaEntries authoredEntries,
            IEnumerable<PlanetSector> planetSectors,
            IEnumerable<Building> buildings,
            IEnumerable<CapitalShip> capitalShips,
            IEnumerable<Starfighter> starfighters,
            IEnumerable<Regiment> regiments,
            IEnumerable<SpecialForces> specialForces,
            IEnumerable<Officer> officers,
            Func<BaseGameEntity, string, string> defaultBackground = null,
            IEnumerable<Officer> arrivalOfficers = null
        )
        {
            HashSet<string> arrivals = new(
                arrivalOfficers?.Select(o => o.TypeID) ?? Enumerable.Empty<string>(),
                StringComparer.Ordinal
            );
            List<EncyclopediaEntry> generatedEntries = BuildGeneratedEntries(
                planetSectors,
                buildings,
                capitalShips,
                starfighters,
                regiments,
                specialForces,
                officers,
                defaultBackground
            );
            Dictionary<string, EncyclopediaEntry> generatedByTypeId = generatedEntries
                .Where(entry => entry != null && !string.IsNullOrEmpty(entry.TypeID))
                .GroupBy(entry => entry.TypeID)
                .ToDictionary(group => group.Key, group => group.First());
            List<EncyclopediaEntry> mergedEntries = new List<EncyclopediaEntry>();

            if (authoredEntries != null)
            {
                foreach (EncyclopediaEntry authoredEntry in authoredEntries)
                {
                    if (authoredEntry == null)
                        continue;

                    if (
                        string.IsNullOrEmpty(authoredEntry.TypeID)
                        || !generatedByTypeId.ContainsKey(authoredEntry.TypeID)
                    )
                    {
                        mergedEntries.Add(Clone(authoredEntry));
                    }
                }
            }

            foreach (EncyclopediaEntry generatedEntry in generatedEntries)
            {
                if (generatedEntry != null)
                    mergedEntries.Add(generatedEntry);
            }

            bool IsArrival(EncyclopediaEntry entry) =>
                entry.Category == EncyclopediaEntryCategory.Personnel
                && arrivals.Contains(entry.TypeID);

            EncyclopediaCatalog catalog = new(mergedEntries.Where(entry => !IsArrival(entry)));
            foreach (EncyclopediaEntry entry in mergedEntries.Where(IsArrival))
                catalog.ArrivalEntries.TryAdd(entry.TypeID, entry);
            return catalog;
        }

        /// <summary>
        /// Adds personnel that joined this campaign without a matching static catalog entry.
        /// </summary>
        /// <param name="catalog">The pack's encyclopedia entries.</param>
        /// <param name="officers">The officers registered in the current campaign, including inactive officers.</param>
        /// <param name="defaultBackground">Resolves the faction artwork for a new entry.</param>
        /// <returns>The catalog visible after these officers joined.</returns>
        internal static EncyclopediaCatalog IncludeCampaignOfficers(
            EncyclopediaCatalog catalog,
            IEnumerable<Officer> officers,
            Func<BaseGameEntity, string, string> defaultBackground
        )
        {
            HashSet<string> known = new(
                catalog.Select(entry => entry.TypeID),
                StringComparer.Ordinal
            );
            List<EncyclopediaEntry> entries = catalog.ToList();
            HashSet<string> updatedTypes = new(StringComparer.Ordinal);
            bool changed = false;
            foreach (Officer officer in officers)
            {
                if (string.IsNullOrWhiteSpace(officer.TypeID))
                    continue;
                if (!known.Add(officer.TypeID))
                {
                    if (!officer.HasAppliedJediArtwork || !updatedTypes.Add(officer.TypeID))
                        continue;
                    int index = entries.FindIndex(entry =>
                        entry.TypeID == officer.TypeID
                        && entry.Category == EncyclopediaEntryCategory.Personnel
                    );
                    if (index < 0)
                        continue;
                    EncyclopediaEntry updated = Clone(entries[index]);
                    changed |= ApplyOfficerArtwork(updated, officer);
                    entries[index] = updated;
                    continue;
                }
                EncyclopediaEntry entry = catalog.ArrivalEntries.TryGetValue(
                    officer.TypeID,
                    out EncyclopediaEntry authored
                )
                    ? Clone(authored)
                    : CreateEntry(officer, EncyclopediaEntryCategory.Personnel, defaultBackground);
                if (entry == null)
                    continue;
                if (authored != null && officer.HasAppliedJediArtwork)
                    ApplyOfficerArtwork(entry, officer);
                updatedTypes.Add(officer.TypeID);
                entry.VisibleFactionInstanceID =
                    officer.ArrivalFactionInstanceID ?? officer.OwnerInstanceID;
                entries.Add(entry);
                changed = true;
            }
            return changed ? new EncyclopediaCatalog(entries) : catalog;
        }

        /// <summary>
        /// Updates an existing personnel entry with the officer's trained artwork.
        /// </summary>
        /// <param name="entry">The independent entry to update.</param>
        /// <param name="officer">The trained officer.</param>
        /// <returns>Whether a trained image was applied.</returns>
        private static bool ApplyOfficerArtwork(EncyclopediaEntry entry, Officer officer)
        {
            bool changed = false;
            if (
                !string.IsNullOrWhiteSpace(officer.JediArtwork?.EncyclopediaImagePath)
                && officer.EncyclopediaImagePath == officer.JediArtwork.EncyclopediaImagePath
            )
            {
                entry.ImageFallbackPath =
                    officer.GetJediArtworkFallback(OfficerArtworkSlot.Encyclopedia)
                    ?? entry.ImagePath;
                entry.ImagePath = officer.EncyclopediaImagePath;
                changed = true;
            }
            if (
                !string.IsNullOrWhiteSpace(officer.JediArtwork?.BackgroundImagePath)
                && officer.BackgroundImagePath == officer.JediArtwork.BackgroundImagePath
            )
            {
                entry.BackgroundFallbackPath =
                    officer.GetJediArtworkFallback(OfficerArtworkSlot.Background)
                    ?? entry.BackgroundImagePath;
                entry.BackgroundImagePath = officer.BackgroundImagePath;
                changed = true;
            }
            return changed;
        }

        /// <summary>
        /// Builds generated encyclopedia entries from static game data.
        /// </summary>
        /// <param name="planetSectors">The static planet sector data.</param>
        /// <param name="buildings">The static building data.</param>
        /// <param name="capitalShips">The static capital ship data.</param>
        /// <param name="starfighters">The static starfighter data.</param>
        /// <param name="regiments">The static regiment data.</param>
        /// <param name="specialForces">The static special forces data.</param>
        /// <param name="officers">The static officer data.</param>
        /// <param name="defaultBackground">Resolves the configured default for a unit and its faction.</param>
        /// <returns>The generated encyclopedia entries.</returns>
        private static List<EncyclopediaEntry> BuildGeneratedEntries(
            IEnumerable<PlanetSector> planetSectors,
            IEnumerable<Building> buildings,
            IEnumerable<CapitalShip> capitalShips,
            IEnumerable<Starfighter> starfighters,
            IEnumerable<Regiment> regiments,
            IEnumerable<SpecialForces> specialForces,
            IEnumerable<Officer> officers,
            Func<BaseGameEntity, string, string> defaultBackground
        )
        {
            List<EncyclopediaEntry> entries = new List<EncyclopediaEntry>();
            AddPlanets(entries, planetSectors);
            AddEntities(entries, buildings, EncyclopediaEntryCategory.Facility);
            AddEntities(entries, capitalShips, EncyclopediaEntryCategory.Ship, defaultBackground);
            AddEntities(entries, starfighters, EncyclopediaEntryCategory.Ship, defaultBackground);
            AddEntities(entries, regiments, EncyclopediaEntryCategory.Troop);
            AddEntities(entries, specialForces, EncyclopediaEntryCategory.Troop);
            AddEntities(entries, officers, EncyclopediaEntryCategory.Personnel, defaultBackground);
            return entries;
        }

        /// <summary>
        /// Adds planet entries from planet sector data.
        /// </summary>
        /// <param name="entries">The entry accumulator.</param>
        /// <param name="planetSectors">The static planet sector data.</param>
        private static void AddPlanets(
            List<EncyclopediaEntry> entries,
            IEnumerable<PlanetSector> planetSectors
        )
        {
            if (planetSectors == null)
                return;

            foreach (PlanetSector planetSector in planetSectors)
            {
                if (planetSector?.GetChildren<Planet>() == null)
                    continue;

                foreach (Planet planet in planetSector.GetChildren<Planet>())
                {
                    EncyclopediaEntry entry = CreateEntry(planet, EncyclopediaEntryCategory.System);
                    if (entry != null)
                        entries.Add(entry);
                }
            }
        }

        /// <summary>
        /// Adds entity entries for one encyclopedia category.
        /// </summary>
        /// <typeparam name="T">The entity type being added.</typeparam>
        /// <param name="entries">The entry accumulator.</param>
        /// <param name="entities">The entities to add.</param>
        /// <param name="category">The encyclopedia category for the entities.</param>
        /// <param name="defaultBackground">Resolves the configured default for a unit and its faction.</param>
        private static void AddEntities<T>(
            List<EncyclopediaEntry> entries,
            IEnumerable<T> entities,
            EncyclopediaEntryCategory category,
            Func<BaseGameEntity, string, string> defaultBackground = null
        )
            where T : BaseGameEntity, IEncyclopediaSource
        {
            if (entities == null)
                return;

            foreach (T entity in entities)
            {
                EncyclopediaEntry entry = CreateEntry(entity, category, defaultBackground);
                if (entry != null)
                    entries.Add(entry);
            }
        }

        /// <summary>
        /// Creates an encyclopedia entry from a game entity.
        /// </summary>
        /// <typeparam name="T">The encyclopedia-backed entity type.</typeparam>
        /// <param name="entity">The entity to convert.</param>
        /// <param name="category">The encyclopedia category for the entity.</param>
        /// <param name="defaultBackground">Resolves the configured default for a unit and its faction.</param>
        /// <returns>The created entry, or null when no entity was provided.</returns>
        private static EncyclopediaEntry CreateEntry<T>(
            T entity,
            EncyclopediaEntryCategory category,
            Func<BaseGameEntity, string, string> defaultBackground = null
        )
            where T : BaseGameEntity, IEncyclopediaSource
        {
            if (entity?.HasEncyclopediaData != true)
                return null;

            string owner = GetEncyclopediaOwnerInstanceID(entity);
            return new EncyclopediaEntry
            {
                TypeID = entity.TypeID,
                DisplayName = entity.DisplayName,
                Category = category,
                OwnerInstanceID = owner,
                ImagePath = entity.EncyclopediaImagePath,
                BackgroundImagePath = GetArtworkBackground(entity, owner, defaultBackground),
                ImageFallbackPath = (entity as Officer)?.GetJediArtworkFallback(
                    OfficerArtworkSlot.Encyclopedia
                ),
                BackgroundFallbackPath =
                    entity is Officer officer
                    && !string.IsNullOrWhiteSpace(officer.JediArtwork?.BackgroundImagePath)
                    && officer.BackgroundImagePath == officer.JediArtwork.BackgroundImagePath
                        ? officer.GetJediArtworkFallback(OfficerArtworkSlot.Background)
                            ?? defaultBackground?.Invoke(entity, owner)
                        : null,
                Stats = CloneStats(entity.EncyclopediaStats, entity),
                Description = GetEncyclopediaDescription(entity),
            };
        }

        /// <summary>
        /// Resolves the unit's own background or the corresponding artwork default for its faction.
        /// </summary>
        /// <param name="entity">The entity whose entry artwork is being prepared.</param>
        /// <param name="owner">The faction associated with the entry.</param>
        /// <param name="defaultBackground">Resolves the configured default for a unit and its faction.</param>
        /// <returns>The optional background image address.</returns>
        private static string GetArtworkBackground(
            BaseGameEntity entity,
            string owner,
            Func<BaseGameEntity, string, string> defaultBackground
        )
        {
            string overridePath = entity switch
            {
                Officer officer => officer.BackgroundImagePath,
                CapitalShip ship => ship.BackgroundImagePath,
                Starfighter fighter => fighter.BackgroundImagePath,
                _ => null,
            };
            return string.IsNullOrWhiteSpace(overridePath)
                ? defaultBackground?.Invoke(entity, owner)
                : overridePath;
        }

        /// <summary>
        /// Gets the owner ID to associate with an entity encyclopedia entry.
        /// </summary>
        /// <param name="entity">The entity whose encyclopedia owner is being resolved.</param>
        /// <returns>The owner ID, or null when the entry is not faction-owned.</returns>
        private static string GetEncyclopediaOwnerInstanceID(BaseGameEntity entity)
        {
            if (entity is not ISceneNode node)
                return null;

            string ownerInstanceId = node.GetOwnerInstanceID();
            if (!string.IsNullOrEmpty(ownerInstanceId))
                return ownerInstanceId;

            if (entity is IManufacturable manufacturable)
                return manufacturable.ManufacturingFactionInstanceIDs?.Count == 1
                    ? manufacturable.ManufacturingFactionInstanceIDs[0]
                    : null;

            return entity is Officer officer && officer.RecruitingFactionInstanceIDs?.Count == 1
                ? officer.RecruitingFactionInstanceIDs[0]
                : null;
        }

        /// <summary>
        /// Gets the text body used by the encyclopedia for an entity.
        /// </summary>
        /// <typeparam name="T">The encyclopedia-backed entity type.</typeparam>
        /// <param name="entity">The entity whose encyclopedia description is being resolved.</param>
        /// <returns>The encyclopedia description.</returns>
        private static string GetEncyclopediaDescription<T>(T entity)
            where T : BaseGameEntity, IEncyclopediaSource
        {
            return string.IsNullOrEmpty(entity.EncyclopediaDescription)
                ? entity.Description
                : entity.EncyclopediaDescription;
        }

        /// <summary>
        /// Creates a copy of an encyclopedia entry.
        /// </summary>
        /// <param name="entry">The entry to copy.</param>
        /// <returns>The copied entry, or null when no entry was provided.</returns>
        private static EncyclopediaEntry Clone(EncyclopediaEntry entry)
        {
            if (entry == null)
                return null;

            return new EncyclopediaEntry
            {
                TypeID = entry.TypeID,
                DisplayName =
                    entry.Category == EncyclopediaEntryCategory.Mission
                    && string.IsNullOrWhiteSpace(entry.DisplayName)
                        ? entry.TypeID
                        : entry.DisplayName,
                Category = entry.Category,
                VisibleFactionInstanceID = entry.VisibleFactionInstanceID,
                OwnerInstanceID = entry.OwnerInstanceID,
                ImagePath = entry.ImagePath,
                BackgroundImagePath = entry.BackgroundImagePath,
                ImageFallbackPath = entry.ImageFallbackPath,
                BackgroundFallbackPath = entry.BackgroundFallbackPath,
                Stats = CloneStats(entry.Stats),
                Description = entry.Description,
            };
        }

        /// <summary>
        /// Creates copies of encyclopedia stat rows.
        /// </summary>
        /// <param name="stats">The stat rows to copy.</param>
        /// <param name="ship">The source ship when a row reads its installed weapons.</param>
        /// <returns>The copied stat rows.</returns>
        private static List<EncyclopediaEntryStat> CloneStats(
            List<EncyclopediaEntryStat> stats,
            BaseGameEntity ship = null
        )
        {
            List<EncyclopediaEntryStat> clonedStats = new List<EncyclopediaEntryStat>();
            if (stats == null)
                return clonedStats;

            foreach (EncyclopediaEntryStat stat in stats)
            {
                if (stat == null)
                    continue;

                clonedStats.Add(
                    new EncyclopediaEntryStat
                    {
                        Label = stat.Label,
                        Value = stat.WeaponType is { } weaponType
                            ? GetWeaponStatValue(ship, weaponType) ?? stat.Value
                            : stat.Value,
                    }
                );
            }

            return clonedStats;
        }

        /// <summary>
        /// Formats the weapon rating from the ship design's installed armament.
        /// </summary>
        /// <param name="source">The ship or squadron supplying the armament.</param>
        /// <param name="weapon">The weapon type displayed in the encyclopedia.</param>
        /// <returns>The weapon rating, when the source supports that row.</returns>
        private static string GetWeaponStatValue(
            BaseGameEntity source,
            HardpointWeaponType weapon
        ) =>
            source switch
            {
                CapitalShip ship => string.Join(
                    "\t\t",
                    _weaponDisplayOrder.Select(arc =>
                        ship.GetWeaponStrength(weapon, arc).ToString(CultureInfo.InvariantCulture)
                    )
                ),
                Starfighter fighter when weapon == HardpointWeaponType.LaserCannon =>
                    fighter.LaserCannon.ToString(CultureInfo.InvariantCulture),
                Starfighter fighter when weapon == HardpointWeaponType.IonCannon =>
                    fighter.IonCannon.ToString(CultureInfo.InvariantCulture),
                Starfighter fighter when weapon == HardpointWeaponType.TorpedoLauncher =>
                    fighter.Torpedoes.ToString(CultureInfo.InvariantCulture),
                _ => null,
            };
    }
}
