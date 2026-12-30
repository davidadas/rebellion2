using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.FogOfWar;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Missions;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Applies completed-result knowledge changes to faction intelligence.
    /// </summary>
    public sealed class FogOfWarObserver : IResultObserver, IDisposable
    {
        private readonly GameRoot _game;
        private readonly FogOfWarCommands _commands;
        private readonly FogOfWarQueries _queries;
        private readonly FogOfWarRecorder _recorder;
        private readonly ConditionalWeakTable<
            PlanetOwnershipChangedResult,
            object
        > _observedOwnershipChanges = new();
        private IDisposable[] _subscriptions;

        /// <summary>
        /// Creates the observer that updates faction intelligence.
        /// </summary>
        /// <param name="game">The game containing the observing factions.</param>
        /// <param name="commands">The commands that record and invalidate observations.</param>
        /// <param name="queries">The visibility rules used to identify informed factions.</param>
        /// <param name="recorder">The recorder used to repair saved intelligence indexes.</param>
        public FogOfWarObserver(
            GameRoot game,
            FogOfWarCommands commands,
            FogOfWarQueries queries,
            FogOfWarRecorder recorder
        )
        {
            _game = game ?? throw new ArgumentNullException(nameof(game));
            _commands = commands ?? throw new ArgumentNullException(nameof(commands));
            _queries = queries ?? throw new ArgumentNullException(nameof(queries));
            _recorder = recorder ?? throw new ArgumentNullException(nameof(recorder));
        }

        /// <summary>
        /// Registers the settled-result callback with the result bus.
        /// </summary>
        /// <param name="results">The bus that delivers completed game results.</param>
        public void Connect(GameResultBus results)
        {
            if (_subscriptions != null)
                throw new InvalidOperationException("Fog of war observer is already connected.");
            if (results == null)
                throw new ArgumentNullException(nameof(results));

            _subscriptions = new IDisposable[] { results.Observe<GameResult>(ProcessResults) };
        }

        /// <summary>
        /// Stops receiving completed game results.
        /// </summary>
        public void Dispose()
        {
            foreach (IDisposable subscription in _subscriptions ?? Array.Empty<IDisposable>())
                subscription.Dispose();
        }

        /// <summary>
        /// Records intelligence at the instant an ownership transition completes.
        /// </summary>
        /// <param name="result">The completed ownership transition.</param>
        internal void ObserveOwnershipChange(PlanetOwnershipChangedResult result)
        {
            if (result?.Planet == null)
                return;

            RecordOwnershipChange(result);
            _observedOwnershipChanges.Add(result, new object());
        }

        /// <summary>
        /// Applies selected entity or category intelligence emitted by a simulation event.
        /// </summary>
        /// <param name="results">The intelligence results to record.</param>
        /// <returns>No reactions; snapshots are updated directly.</returns>
        public List<GameResult> HandleResults(IReadOnlyList<IntelligenceRevealedResult> results)
        {
            foreach (IntelligenceRevealedResult result in results)
            {
                if (result.Category == PlanetIntelligenceCategory.None)
                {
                    _commands.TryRecordEntitySnapshots(
                        result.Recipient,
                        result.Observations,
                        result.Tick
                    );
                    continue;
                }
                foreach (Planet planet in result.Observations.OfType<Planet>())
                    _commands.TryRecordPlanetIntelligence(
                        result.Recipient,
                        planet,
                        result.Category,
                        result.IncludeDescendants,
                        result.Tick
                    );
            }

            return new List<GameResult>();
        }

        /// <summary>
        /// Applies completed game results to the knowledge of factions informed by those results.
        /// </summary>
        /// <param name="results">The game results to process.</param>
        public void ProcessResults(IReadOnlyList<GameResult> results)
        {
            if (results == null)
                return;

            HandleResults(results.OfType<IntelligenceRevealedResult>().ToList());
            List<PlanetaryAssaultResult> planetaryAssaults = results
                .OfType<PlanetaryAssaultResult>()
                .ToList();

            foreach (
                GameObjectDestroyedResult result in results.OfType<GameObjectDestroyedResult>()
            )
                RecordKnownDestruction(result);
            foreach (OfficerKilledResult result in results.OfType<OfficerKilledResult>())
                RecordKnownOfficerDeath(result);
            foreach (SpaceCombatResult result in results.OfType<SpaceCombatResult>())
                RecordCombatLosses(
                    result.AttackerOwnerInstanceID,
                    result.DefenderOwnerInstanceID,
                    result.AttackingUnits.Concat(result.DefendingUnits)
                );
            foreach (BombardmentResult result in results.OfType<BombardmentResult>())
            {
                RecordCombatLosses(
                    result.AttackerOwnerInstanceID,
                    result.DefenderOwnerInstanceID,
                    result.AttackingUnits.Concat(result.DefendingUnits)
                );
                if (result.PlanetDestroyed)
                {
                    foreach (Faction faction in _game.GetFactions())
                        RecordPlanetDestruction(faction, result.Planet, result.Tick);
                }
            }
            foreach (PlanetaryAssaultResult result in planetaryAssaults)
                RecordCombatLosses(
                    result.AttackerOwnerInstanceID,
                    result.DefenderOwnerInstanceID,
                    result.AttackingUnits.Concat(result.DefendingUnits)
                );
            foreach (EvacuationLossesResult result in results.OfType<EvacuationLossesResult>())
                RecordEvacuationLosses(result);
            foreach (
                OfficerCaptureStateResult result in results.OfType<OfficerCaptureStateResult>()
            )
                RecordCaptureState(result);
            foreach (MissionCompletedResult result in results.OfType<MissionCompletedResult>())
                RemoveAbsentMissionTargetObservation(result);
            foreach (
                PlanetOwnershipChangedResult result in results.OfType<PlanetOwnershipChangedResult>()
            )
                RecordSettledOwnershipChange(result);
            foreach (PlanetaryAssaultResult result in planetaryAssaults)
                RecordAssaultLanding(result);
        }

        /// <summary>
        /// Records the attacking fleet and landed regiments observed during a successful planetary assault.
        /// </summary>
        /// <param name="result">The completed planetary assault.</param>
        private void RecordAssaultLanding(PlanetaryAssaultResult result)
        {
            if (result?.Success != true)
                return;

            _recorder.RecordAssaultLanding(
                FindFaction(result.DefenderOwnerInstanceID),
                result.Planet,
                result.AttackingFleets,
                result.LandedRegiments,
                result.Tick
            );
        }

        /// <summary>
        /// Refreshes visible intelligence and repairs saved entity locations.
        /// </summary>
        internal void ReconcileKnowledge()
        {
            RefreshVisibleKnowledge();
            ReconcileDestroyedPlanetKnowledge();
            foreach (Faction faction in _game.GetFactions())
                _recorder.ReconcileEntityLocations(faction);
        }

        /// <summary>
        /// Supplies public destruction reports missing from saved faction knowledge.
        /// </summary>
        private void ReconcileDestroyedPlanetKnowledge()
        {
            foreach (
                Planet planet in _game
                    .GetSceneNodesByType<Planet>()
                    .Where(planet => planet.IsDestroyed)
            )
            {
                PlanetSector sector = planet.GetParentOfType<PlanetSector>();
                if (sector == null)
                    continue;

                foreach (Faction faction in _game.GetFactions())
                {
                    if (
                        faction.Fog.Snapshots.TryGetValue(
                            sector.InstanceID,
                            out PlanetSectorSnapshot sectorSnapshot
                        )
                        && sectorSnapshot.Planets.TryGetValue(
                            planet.InstanceID,
                            out PlanetSnapshot snapshot
                        )
                        && snapshot.IsDestroyed
                    )
                        continue;

                    _commands.TryRecordPlanetIntelligence(
                        faction,
                        planet,
                        PlanetIntelligenceCategory.Planet
                    );
                }
            }
        }

        /// <summary>
        /// Replaces remembered state for every currently visible planet.
        /// </summary>
        internal void RefreshVisibleKnowledge()
        {
            Dictionary<Planet, IReadOnlyList<ISceneNode>> activeChildren = new();

            // Recording observations changes remembered intelligence and visitors, leaving live occupancy fixed.
            Func<Planet, IReadOnlyList<ISceneNode>> getActiveChildren = planet =>
            {
                if (!activeChildren.TryGetValue(planet, out var children))
                {
                    children = planet.GetChildren();
                    activeChildren.Add(planet, children);
                }
                return children;
            };

            foreach (Faction faction in _game.GetFactions())
                _commands.RecordVisiblePlanets(
                    faction,
                    EnumerateVisiblePlanets(faction, getActiveChildren),
                    activeChildren: getActiveChildren
                );
        }

        /// <summary>
        /// Evaluates each planet's existing visibility rule only when its observation is requested.
        /// </summary>
        /// <param name="faction">The faction whose visible planets are enumerated.</param>
        /// <param name="activeChildren">Looks up the active children shared by this refresh.</param>
        /// <returns>The visible planets in their existing sector and child order.</returns>
        private IEnumerable<Planet> EnumerateVisiblePlanets(
            Faction faction,
            Func<Planet, IReadOnlyList<ISceneNode>> activeChildren
        )
        {
            foreach (PlanetSector sector in _game.Galaxy.GetChildren<PlanetSector>())
            {
                foreach (Planet planet in sector.GetChildren<Planet>())
                    if (_queries.IsPlanetVisible(planet, faction, activeChildren(planet)))
                        yield return planet;
            }
        }

        /// <summary>
        /// Removes a destroyed object from the knowledge of informed factions.
        /// </summary>
        /// <param name="result">The destruction result to process.</param>
        private void RecordKnownDestruction(GameObjectDestroyedResult result)
        {
            if (result?.DestroyedObject == null)
                return;

            string entityId = result.DestroyedObject.GetInstanceID();
            if (string.IsNullOrEmpty(entityId))
                return;

            foreach (
                Faction faction in GetInformedFactions(
                    result.DestroyedObject,
                    result.DestroyedBy,
                    result.Context
                )
            )
            {
                _commands.TryForgetEntityIntel(faction, entityId);
            }
        }

        /// <summary>
        /// Removes a dead officer from the knowledge of factions informed of the death.
        /// </summary>
        /// <param name="result">The officer death result.</param>
        private void RecordKnownOfficerDeath(OfficerKilledResult result)
        {
            if (result?.TargetOfficer == null)
                return;

            foreach (
                Faction faction in GetInformedFactions(
                    result.TargetOfficer,
                    result.Assassin,
                    result.Context
                )
            )
            {
                _commands.TryForgetEntityIntel(faction, result.TargetOfficer.InstanceID);
            }
        }

        /// <summary>
        /// Removes combatants confirmed destroyed to both participating factions.
        /// </summary>
        /// <param name="attackerFactionId">The attacking faction identifier.</param>
        /// <param name="defenderFactionId">The defending faction identifier.</param>
        /// <param name="units">The detached combat unit outcomes.</param>
        private void RecordCombatLosses(
            string attackerFactionId,
            string defenderFactionId,
            IEnumerable<CombatUnitSnapshot> units
        )
        {
            List<Faction> informedFactions = new[]
            {
                FindFaction(attackerFactionId),
                FindFaction(defenderFactionId),
            }
                .Where(faction => faction != null)
                .Distinct()
                .ToList();
            foreach (
                string entityId in (units ?? Enumerable.Empty<CombatUnitSnapshot>())
                    .Where(unit => unit?.Destroyed == true)
                    .Select(unit => unit.Unit?.InstanceID)
                    .Where(entityId => !string.IsNullOrEmpty(entityId))
                    .Distinct()
            )
            {
                foreach (Faction faction in informedFactions)
                    _commands.TryForgetEntityIntel(faction, entityId);
            }
        }

        /// <summary>
        /// Removes evacuation casualties from the affected faction's remembered state.
        /// </summary>
        /// <param name="result">The evacuation-loss result.</param>
        private void RecordEvacuationLosses(EvacuationLossesResult result)
        {
            if (result?.Faction == null)
                return;

            IEnumerable<ISceneNode> lostUnits = result
                .LostShips.Cast<ISceneNode>()
                .Concat(result.LostStarfighters)
                .Concat(result.LostRegiments);
            foreach (ISceneNode lostUnit in lostUnits.Where(unit => unit != null))
                _commands.TryForgetEntityIntel(result.Faction, lostUnit.InstanceID);
        }

        /// <summary>
        /// Records or removes knowledge after an officer's custody state changes.
        /// </summary>
        /// <param name="result">The completed custody-state change.</param>
        private void RecordCaptureState(OfficerCaptureStateResult result)
        {
            Officer officer = result?.TargetOfficer;
            if (officer == null || string.IsNullOrEmpty(officer.InstanceID))
                return;

            if (result.IsCaptured == true)
                return;

            Faction owner = FindFaction(officer.OwnerInstanceID);
            Faction captor = FindFaction(result.CaptorInstanceID);

            _commands.TryForgetEntityIntel(owner, officer.InstanceID);
            if (captor != owner)
                _commands.TryForgetEntityIntel(captor, officer.InstanceID);
        }

        /// <summary>
        /// Removes a mission target from the location where the mission proved it absent.
        /// </summary>
        /// <param name="result">The completed entity-targeting mission.</param>
        private void RemoveAbsentMissionTargetObservation(MissionCompletedResult result)
        {
            if (
                result?.CompletionReason != MissionCompletionReason.TargetUnavailable
                || result.Mission is not IEntityTargetingMission targetedMission
                || result.Location == null
            )
                return;

            ISceneNode target = _game.GetSceneNodeByInstanceID<ISceneNode>(
                targetedMission.TargetEntityInstanceID,
                true
            );
            Faction owner = FindFaction(result.Mission.OwnerInstanceID);
            if (target?.GetParentOfType<Planet>()?.InstanceID == result.Location.InstanceID)
            {
                // A later arrival is still possible only while the target is bound for this planet.
                if (
                    target is not IMovable movable
                    || movable.GetTransitMovement() == null
                    || _queries.HasPendingArrival(
                        owner,
                        result.Location,
                        targetedMission.TargetEntityInstanceID
                    )
                )
                    return;
            }

            _commands.TryForgetEntityIntelAtPlanet(
                owner,
                targetedMission.TargetEntityInstanceID,
                result.Location
            );
        }

        /// <summary>
        /// Updates planet knowledge after a completed ownership change.
        /// </summary>
        /// <param name="result">The ownership change being observed.</param>
        private void RecordOwnershipChange(PlanetOwnershipChangedResult result)
        {
            if (result?.Planet == null)
                return;

            if (result.PreviousOwner != null)
                _commands.RecordPlanetLoss(result.PreviousOwner, result.Planet, result.Tick);

            IEnumerable<Faction> observers = result.ObserverFactionInstanceIDs
                is { Count: > 0 } observerIds
                ? observerIds.Select(FindFaction).Where(faction => faction != null)
                : _game
                    .GetFactions()
                    .Where(faction => _queries.IsPlanetControlVisible(result.Planet, faction));
            _commands.TryRecordPlanetOwnership(result.Planet, observers, result.Tick);
        }

        /// <summary>
        /// Records ownership and refreshes public Core production intelligence after takeover reactions.
        /// </summary>
        /// <param name="result">The completed ownership change.</param>
        private void RecordSettledOwnershipChange(PlanetOwnershipChangedResult result)
        {
            bool alreadyObserved = _observedOwnershipChanges.Remove(result);
            if (result.Planet is not { IsDestroyed: false } planet)
                return;

            if (!alreadyObserved)
                RecordOwnershipChange(result);

            if (planet.GetParentOfType<PlanetSector>()?.SectorType != PlanetSectorType.Core)
                return;

            foreach (Faction faction in _game.GetFactions())
                _commands.TryRecordPlanetIntelligence(
                    faction,
                    planet,
                    PlanetIntelligenceCategory.Buildings | PlanetIntelligenceCategory.Manufacturing,
                    observedAtTick: result.Tick
                );
        }

        /// <summary>
        /// Records a destroyed planet's status, stationed units, facilities, and production.
        /// </summary>
        /// <param name="faction">The faction receiving the public report.</param>
        /// <param name="planet">The destroyed planet.</param>
        /// <param name="tick">The tick represented by the report.</param>
        private void RecordPlanetDestruction(Faction faction, Planet planet, int tick)
        {
            _commands.TryRecordPlanetIntelligence(
                faction,
                planet,
                PlanetIntelligenceCategory.Planet
                    | PlanetIntelligenceCategory.Buildings
                    | PlanetIntelligenceCategory.GroundForces
                    | PlanetIntelligenceCategory.Starfighters
                    | PlanetIntelligenceCategory.Officers
                    | PlanetIntelligenceCategory.Manufacturing,
                includeDescendants: false,
                observedAtTick: tick
            );
        }

        /// <summary>
        /// Gets every faction that necessarily knows about a completed entity destruction.
        /// </summary>
        /// <param name="destroyedObject">The destroyed object.</param>
        /// <param name="destroyedBy">The object responsible for the destruction.</param>
        /// <param name="context">The location context of the destruction.</param>
        /// <returns>The informed factions.</returns>
        private HashSet<Faction> GetInformedFactions(
            IGameEntity destroyedObject,
            IGameEntity destroyedBy,
            IGameEntity context
        )
        {
            HashSet<Faction> factions = new HashSet<Faction>();
            AddFaction(factions, (destroyedObject as ISceneNode)?.GetOwnerInstanceID());
            AddFaction(factions, (destroyedBy as ISceneNode)?.GetOwnerInstanceID());

            ISceneNode contextNode = context as ISceneNode;
            Planet planet = contextNode as Planet ?? contextNode?.GetParentOfType<Planet>();
            if (planet != null)
            {
                foreach (
                    Faction faction in _game
                        .GetFactions()
                        .Where(faction => _queries.IsPlanetVisible(planet, faction))
                )
                {
                    factions.Add(faction);
                }
            }

            return factions;
        }

        /// <summary>
        /// Adds a faction to a set when its identifier resolves in the active game.
        /// </summary>
        /// <param name="factions">The destination set.</param>
        /// <param name="factionId">The faction identifier.</param>
        private void AddFaction(ISet<Faction> factions, string factionId)
        {
            Faction faction = FindFaction(factionId);
            if (faction != null)
                factions.Add(faction);
        }

        /// <summary>
        /// Resolves a faction without throwing when an optional owner identifier is absent.
        /// </summary>
        /// <param name="factionId">The faction identifier.</param>
        /// <returns>The matching faction, or null.</returns>
        private Faction FindFaction(string factionId)
        {
            return string.IsNullOrEmpty(factionId)
                ? null
                : _game.GetFactions().FirstOrDefault(faction => faction.InstanceID == factionId);
        }
    }
}
