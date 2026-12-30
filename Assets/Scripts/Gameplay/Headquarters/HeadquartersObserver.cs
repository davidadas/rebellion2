using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Routes headquarters lifecycle result batches to headquarters operations.
    /// </summary>
    public sealed class HeadquartersObserver : IResultObserver, IDisposable
    {
        private readonly GameRoot _game;
        private IDisposable _subscription;
        private IDisposable _settledOwnership;

        /// <summary>
        /// Creates the headquarters result observer.
        /// </summary>
        /// <param name="game">The active game graph containing headquarters state.</param>
        public HeadquartersObserver(GameRoot game)
        {
            _game = game ?? throw new ArgumentNullException(nameof(game));
        }

        /// <summary>
        /// Registers the ordered headquarters callback with the result bus.
        /// </summary>
        /// <param name="results">The bus that delivers headquarters lifecycle changes.</param>
        public void Connect(GameResultBus results)
        {
            if (_subscription != null)
                throw new InvalidOperationException("Headquarters observer is already connected.");

            _subscription = (
                results ?? throw new ArgumentNullException(nameof(results))
            ).Subscribe<GameResult>(HandleResults);
            _settledOwnership = results.Observe<PlanetOwnershipChangedResult>(changes =>
                ReportNeutralizations(results, changes)
            );
        }

        /// <summary>
        /// Restores the identity of mobile headquarters saved before unit identity was persisted.
        /// </summary>
        public void ReconcileState()
        {
            foreach (
                Faction faction in _game
                    .GetFactions()
                    .Where(faction => faction?.Settings?.Headquarters?.IsMobile == true)
            )
            {
                if (faction.HasLostHeadquarters)
                    continue;

                if (!string.IsNullOrEmpty(faction.HeadquartersUnitInstanceID))
                {
                    Building persistedHeadquarters = _game.GetSceneNodeByInstanceID<Building>(
                        faction.HeadquartersUnitInstanceID,
                        includeDisabled: true
                    );
                    if (
                        persistedHeadquarters == null
                        || persistedHeadquarters.OwnerInstanceID != faction.InstanceID
                    )
                        MarkHeadquartersLost(faction, null);
                    continue;
                }

                List<Building> candidates = _game
                    .GetRegisteredSceneNodesByType<Building>(includeDisabled: true)
                    .Where(building =>
                        building.OwnerInstanceID == faction.InstanceID
                        && MatchesMobileHeadquartersType(building, faction)
                    )
                    .ToList();
                List<Building> locatedCandidates = candidates
                    .Where(building =>
                        string.IsNullOrEmpty(faction.HQInstanceID)
                            ? building.Movement != null
                            : building.GetParentOfType<Planet>()?.InstanceID == faction.HQInstanceID
                    )
                    .ToList();
                Building headquarters = locatedCandidates.Count == 1 ? locatedCandidates[0] : null;
                if (headquarters == null)
                {
                    MarkHeadquartersLost(faction, null);
                    continue;
                }

                faction.HeadquartersUnitInstanceID = headquarters.InstanceID;
            }
        }

        /// <summary>
        /// Stops receiving headquarters lifecycle changes.
        /// </summary>
        public void Dispose()
        {
            _subscription?.Dispose();
            _settledOwnership?.Dispose();
        }

        /// <summary>
        /// Applies headquarters changes in publication order so a later removal cannot
        /// turn an earlier capture into a destruction.
        /// </summary>
        /// <param name="results">The ordered results for this batch.</param>
        /// <returns>Captures and destructions in order. Neutrality is reported after control settles.</returns>
        public List<GameResult> HandleResults(IReadOnlyList<GameResult> results)
        {
            List<GameResult> reactions = new();
            foreach (GameResult result in results ?? Array.Empty<GameResult>())
            {
                switch (result)
                {
                    case GameObjectEnrouteResult
                    {
                        GameObject: Building { BuildingType: BuildingType.Headquarters } departing
                    } departure:
                        HeadquartersCommands.ClearDepartureMarker(
                            FindHeadquartersFaction(departing),
                            departure.PreviousPlanet
                        );
                        break;
                    case UnitPlacedResult { Unit: Building placed }:
                        ApplyArrival(placed, placed.GetParentOfType<Planet>());
                        break;
                    case UnitArrivedResult { Unit: Building building } arrival:
                        ApplyArrival(building, arrival.Destination);
                        break;
                    case PlanetOwnershipChangedResult transfer:
                        ApplyOwnershipChange(transfer, reactions);
                        break;
                    case UnitOwnershipChangedResult ownership:
                        AddLoss(ApplyUnitOwnershipChange(ownership));
                        break;
                    case BombardmentCompletedResult bombardment:
                        AddLoss(ApplyBombardment(bombardment));
                        break;
                    case UnitDestroyedResult { DestroyedObject: Building } destruction:
                        AddLoss(ApplyDestruction(destruction));
                        break;
                    case GameObjectScrappedResult { ScrappedObject: Building scrapped } scrap:
                        AddLoss(ApplyRemoval(scrapped, scrap.Context as Planet, null, scrap));
                        break;
                }
            }
            return reactions;

            void AddLoss(HeadquartersLostResult loss)
            {
                if (loss != null)
                    reactions.Add(loss);
            }
        }

        /// <summary>
        /// Updates the marker after a mobile headquarters arrives or is placed by a script.
        /// </summary>
        /// <param name="headquarters">The arriving headquarters building.</param>
        /// <param name="destination">The arrival planet.</param>
        private void ApplyArrival(Building headquarters, Planet destination)
        {
            if (headquarters?.BuildingType != BuildingType.Headquarters)
                return;

            Faction faction = FindHeadquartersFaction(headquarters);
            if (
                faction is not { HasLostHeadquarters: false }
                || headquarters.OwnerInstanceID != faction.InstanceID
                || destination == null
            )
                return;

            Planet previous = _game.GetSceneNodeByInstanceID<Planet>(
                faction.HQInstanceID,
                includeDisabled: true
            );
            HeadquartersCommands.ClearDepartureMarker(faction, previous);

            // A subsequent order in the same batch may have sent the headquarters on.
            if (headquarters.Movement != null)
                return;

            destination.IsHeadquarters = true;
            faction.HQInstanceID = destination.InstanceID;
            faction.HasLostHeadquarters = false;
        }

        /// <summary>
        /// Marks the owner of a destroyed mobile headquarters as having lost it.
        /// </summary>
        /// <param name="result">The completed destruction.</param>
        /// <returns>The headquarters destruction result, or null when the unit was not an active headquarters.</returns>
        private HeadquartersDestroyedResult ApplyDestruction(UnitDestroyedResult result)
        {
            Faction attacker = result.DestroyedBy switch
            {
                Faction controller => controller,
                ISceneNode destroyer => _game
                    .GetFactions()
                    .FirstOrDefault(faction =>
                        faction.InstanceID == destroyer.GetOwnerInstanceID()
                    ),
                _ => null,
            };
            return ApplyRemoval(
                result.DestroyedObject as Building,
                result.Location ?? result.Context as Planet,
                attacker,
                result
            );
        }

        /// <summary>
        /// Resolves a bombardment against a fixed marker or the tracked mobile facility.
        /// </summary>
        /// <param name="result">The completed bombardment.</param>
        /// <returns>The headquarters destruction result, or null when no active headquarters was destroyed.</returns>
        private HeadquartersDestroyedResult ApplyBombardment(BombardmentCompletedResult result)
        {
            if (
                !result.HeadquartersDestroyed
                || result.Planet == null
                || (!result.PlanetDestroyed && string.IsNullOrEmpty(result.DefenderOwnerInstanceID))
            )
                return null;

            Faction defender = string.IsNullOrEmpty(result.DefenderOwnerInstanceID)
                ? HeadquartersQueries.GetFixedHeadquartersFaction(_game, result.Planet)
                : _game
                    .GetFactions()
                    .FirstOrDefault(faction =>
                        faction.InstanceID == result.DefenderOwnerInstanceID
                    );
            if (defender is not { HasLostHeadquarters: false })
                return null;

            bool mobile = defender.Settings.Headquarters.IsMobile;
            Building headquarters = result.DestroyedBuildings.FirstOrDefault(building =>
                building.BuildingType == BuildingType.Headquarters
                && (!mobile || building.InstanceID == defender.HeadquartersUnitInstanceID)
            );
            if (mobile && headquarters == null)
                return null;

            return ApplyRemoval(
                headquarters,
                result.Planet,
                result.AttackingFaction,
                result,
                defender
            );
        }

        /// <summary>
        /// Records one headquarters destruction with its originating result.
        /// </summary>
        /// <param name="headquarters">The removed facility, when present.</param>
        /// <param name="planet">The removal location, when available.</param>
        /// <param name="attacker">The responsible opposing faction, when available.</param>
        /// <param name="cause">The result that caused the loss.</param>
        /// <param name="defender">The known defender, otherwise resolved from the mobile facility.</param>
        /// <returns>The loss, or null if the headquarters was already lost or unrelated.</returns>
        private HeadquartersDestroyedResult ApplyRemoval(
            Building headquarters,
            Planet planet,
            Faction attacker,
            GameResult cause,
            Faction defender = null
        )
        {
            defender ??= FindHeadquartersFaction(headquarters);
            if (defender is not { HasLostHeadquarters: false })
                return null;

            planet ??= headquarters?.GetParentOfType<Planet>();
            MarkHeadquartersLost(defender, planet);
            return new HeadquartersDestroyedResult
            {
                Headquarters = headquarters,
                Planet = planet,
                Defender = defender,
                Attacker = attacker,
                Tick = cause.Tick,
                SourceEventInstanceID = cause.SourceEventInstanceID,
            };
        }

        /// <summary>
        /// Marks a mobile headquarters as lost when ownership of its building changes directly.
        /// </summary>
        /// <param name="result">The completed unit ownership change.</param>
        /// <returns>The headquarters capture result, or null when the unit was not an active headquarters.</returns>
        private HeadquartersCapturedResult ApplyUnitOwnershipChange(
            UnitOwnershipChangedResult result
        )
        {
            if (
                result.Unit is not Building headquarters
                || result.PreviousOwner == null
                || result.NewOwner == null
                || result.PreviousOwner == result.NewOwner
                || result.PreviousOwner.HasLostHeadquarters
                || FindHeadquartersFaction(headquarters) != result.PreviousOwner
            )
                return null;

            Planet planet = result.Location ?? headquarters.GetParentOfType<Planet>();
            MarkHeadquartersLost(result.PreviousOwner, planet);
            return new HeadquartersCapturedResult
            {
                Planet = planet,
                Defender = result.PreviousOwner,
                Attacker = result.NewOwner,
                Tick = result.Tick,
                SourceEventInstanceID = result.SourceEventInstanceID,
            };
        }

        /// <summary>
        /// Finds the faction whose persisted headquarters identity matches a building.
        /// </summary>
        /// <param name="building">The headquarters candidate.</param>
        /// <returns>The matching mobile faction, or null.</returns>
        private Faction FindHeadquartersFaction(Building building)
        {
            if (building == null)
                return null;

            return _game
                .GetFactions()
                .FirstOrDefault(faction =>
                    faction?.Settings?.Headquarters?.IsMobile == true
                    && faction.HeadquartersUnitInstanceID == building.InstanceID
                );
        }

        /// <summary>
        /// Determines whether a building has the configured type of a faction's mobile headquarters.
        /// </summary>
        /// <param name="building">The headquarters candidate.</param>
        /// <param name="faction">The faction whose configuration is evaluated.</param>
        /// <returns>True when the building type matches the configured mobile headquarters.</returns>
        private static bool MatchesMobileHeadquartersType(Building building, Faction faction)
        {
            return building?.BuildingType == BuildingType.Headquarters
                && faction?.Settings?.Headquarters?.IsMobile == true
                && (
                    string.IsNullOrEmpty(faction.Settings.Headquarters.FacilityTypeID)
                    || building.TypeID == faction.Settings.Headquarters.FacilityTypeID
                );
        }

        /// <summary>
        /// Clears a faction's headquarters marker and records its loss.
        /// </summary>
        /// <param name="faction">The faction losing its headquarters.</param>
        /// <param name="location">The headquarters location, when available.</param>
        private void MarkHeadquartersLost(Faction faction, Planet location)
        {
            string headquartersPlanetInstanceID = faction.HQInstanceID;
            Planet markedPlanet = _game.GetSceneNodeByInstanceID<Planet>(
                headquartersPlanetInstanceID,
                includeDisabled: true
            );
            if (markedPlanet != null)
                markedPlanet.IsHeadquarters = false;
            if (location != null && location.InstanceID == headquartersPlanetInstanceID)
                location.IsHeadquarters = false;

            faction.HQInstanceID = null;
            faction.HasLostHeadquarters = true;
        }

        /// <summary>
        /// Applies headquarters consequences for one completed ownership change.
        /// </summary>
        /// <param name="result">The ownership change being observed.</param>
        /// <param name="reactions">The collection receiving headquarters results.</param>
        private void ApplyOwnershipChange(
            PlanetOwnershipChangedResult result,
            ICollection<GameResult> reactions
        )
        {
            Planet planet = result.Planet;
            Faction newOwner = result.NewOwner;
            if (planet == null || newOwner == result.PreviousOwner)
                return;

            foreach (
                var (headquarters, journey) in result.HeadquartersAtChange
                    ?? HeadquartersQueries.GetHeadquartersAtChange(planet)
            )
            {
                if (journey != null)
                    continue;

                Faction owner = FindHeadquartersFaction(headquarters);
                if (owner is not { HasLostHeadquarters: false } || newOwner == owner)
                    continue;

                reactions.Add(ApplyRemoval(headquarters, planet, newOwner, result, owner));

                // A later action in the batch may already have removed this building.
                if (
                    _game.GetSceneNodeByInstanceID<Building>(
                        headquarters.InstanceID,
                        includeDisabled: true
                    ) == headquarters
                )
                    _game.DeleteNode(headquarters);
            }

            // A mobile headquarters can be stationed on the other side's captured capital.
            // Removing it clears the shared marker, so restore the fixed marker last.
            HeadquartersCapturedResult capture = UpdateFixedHeadquartersMarker(result);
            if (capture != null)
                reactions.Add(capture);
        }

        /// <summary>
        /// Reports neutrality only when the capital is still neutral after sector support changes.
        /// </summary>
        /// <param name="results">The bus that delivers the settled headquarters result.</param>
        /// <param name="changes">The ownership transitions in this publication.</param>
        private void ReportNeutralizations(
            GameResultBus results,
            IReadOnlyList<PlanetOwnershipChangedResult> changes
        )
        {
            foreach (var group in changes.GroupBy(change => change.Planet))
            {
                PlanetOwnershipChangedResult change = group.Last();
                if (
                    change.NewOwner != null
                    || change.Planet is not { IsDestroyed: false } planet
                    || change.PreviousOwner is not Faction defender
                    || defender.Settings.Headquarters.IsMobile
                    || defender.HQInstanceID != planet.InstanceID
                )
                    continue;

                results.Publish(
                    new HeadquartersNeutralizedResult
                    {
                        Planet = planet,
                        Defender = defender,
                        Tick = _game.CurrentTick,
                        SourceEventInstanceID = change.SourceEventInstanceID,
                    }
                );
            }
        }

        /// <summary>
        /// Updates a fixed headquarters marker after its configured planet changes hands.
        /// </summary>
        /// <param name="result">The completed change of control.</param>
        /// <returns>The capture when an enemy takes the capital, otherwise null.</returns>
        private HeadquartersCapturedResult UpdateFixedHeadquartersMarker(
            PlanetOwnershipChangedResult result
        )
        {
            Planet planet = result.Planet;
            Faction newOwner = result.NewOwner;
            Faction headquartersFaction = HeadquartersQueries.GetFixedHeadquartersFaction(
                _game,
                planet
            );
            if (headquartersFaction == null)
                return null;

            planet.IsHeadquarters = newOwner == headquartersFaction;
            headquartersFaction.HasLostHeadquarters =
                newOwner != null && newOwner != headquartersFaction;
            if (
                !headquartersFaction.HasLostHeadquarters
                || (result.PreviousOwner != null && result.PreviousOwner != headquartersFaction)
            )
                return null;

            return new HeadquartersCapturedResult
            {
                Planet = planet,
                Defender = headquartersFaction,
                Attacker = newOwner,
                Tick = _game.CurrentTick,
                SourceEventInstanceID = result.SourceEventInstanceID,
            };
        }
    }
}
