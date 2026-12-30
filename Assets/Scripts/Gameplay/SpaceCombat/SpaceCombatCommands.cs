using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game;
using Rebellion.Game.Combat;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;
using Rebellion.Tactical;
using InvalidDataException = global::System.IO.InvalidDataException;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Owns pending combat decisions and the active tactical session for the campaign.
    /// </summary>
    public class SpaceCombatCommands : IPendingCombatQueries
    {
        private readonly GameRoot _game;
        private readonly SpaceCombatQueries _queries;
        private readonly SpaceCombatEncounterResolver _encounters;
        private readonly TacticalCombatResultBinder _binder;
        private readonly TacticalCombatResultImporter _tacticalResults;
        private SpaceCombatDecision _pendingDecision;
        private readonly TacticalCombatFactory _tacticalFactory;
        private readonly SpaceCombatAftermath _aftermath;
        private (
            TacticalCombatSession Session,
            string BattleID,
            List<CombatUnitSnapshot> AttackingUnits,
            List<CombatUnitSnapshot> DefendingUnits
        )? _tacticalEncounter;

        /// <summary>
        /// Whether a player-involved combat encounter is waiting for resolution.
        /// </summary>
        public bool HasPendingDecision => _pendingDecision != null;

        /// <summary>
        /// Gets the captured manual encounter while the campaign decision remains suspended.
        /// </summary>
        public TacticalCombatSession ActiveTacticalCombat => _tacticalEncounter?.Session;

        /// <summary>
        /// Gets the identity of the active network battle, or null outside network combat.
        /// </summary>
        public string ActiveTacticalBattleID => _tacticalEncounter?.BattleID;

        internal bool CanCaptureTacticalCombat =>
            _pendingDecision != null && ActiveTacticalCombat?.CanCaptureForSave == true;

        /// <summary>
        /// Gets whether the waiting encounter has complete tactical deployment definitions.
        /// </summary>
        public bool CanTakeCommand => TryGetPendingTacticalRoster(out _);

        /// <summary>
        /// Creates space-combat commands.
        /// </summary>
        /// <param name="game">Active game state.</param>
        /// <param name="movement">Movement operations used for retreats and evacuation.</param>
        /// <param name="queries">Encounter and retreat eligibility queries.</param>
        /// <param name="blockadeTransitionResolver">Resolves blockade changes after combat mutations.</param>
        /// <param name="tacticalFactory">Captures interactive deployment from the selected content.</param>
        /// <param name="starfighterTypes">The available fighter designs used to build combat formations.</param>
        /// <param name="aftermath">The session's manual battle aftermath owner.</param>
        public SpaceCombatCommands(
            GameRoot game,
            MovementCommands movement,
            SpaceCombatQueries queries,
            BlockadeTransitionResolver blockadeTransitionResolver = null,
            TacticalCombatFactory tacticalFactory = null,
            IReadOnlyList<Starfighter> starfighterTypes = null,
            SpaceCombatAftermath aftermath = null
        )
        {
            _game = game ?? throw new ArgumentNullException(nameof(game));
            _tacticalFactory = tacticalFactory;
            _aftermath = aftermath;
            if (movement == null)
                throw new ArgumentNullException(nameof(movement));
            _queries = queries ?? throw new ArgumentNullException(nameof(queries));
            var blockades = blockadeTransitionResolver ?? new BlockadeTransitionResolver(game);
            var losses = new SpaceCombatLossApplier(game);
            var fighters = new SpaceCombatFighterRecovery(game, movement, losses);
            var results = new SpaceCombatResultApplier(game, movement, blockades, fighters, losses);
            var automatic = new SpaceCombatAutoResolver(
                game.Config.Combat.SpaceCombat,
                game.Random,
                starfighterTypes
            );
            _encounters = new SpaceCombatEncounterResolver(
                game,
                queries,
                automatic,
                new SpaceCombatWithdrawalResolver(game, queries),
                results
            );
            _binder = new TacticalCombatResultBinder(game);
            _tacticalResults = new TacticalCombatResultImporter(
                game,
                queries,
                _encounters,
                results,
                fighters,
                losses,
                blockades
            );
        }

        /// <summary>
        /// Gets the presentation snapshot for the combat encounter awaiting player input.
        /// </summary>
        /// <param name="result">Receives the pending encounter snapshot.</param>
        /// <returns>True when an encounter is waiting for player input.</returns>
        public bool TryGetPendingCombat(out PendingCombatResult result)
        {
            result =
                _pendingDecision == null
                    ? null
                    : _queries.BuildPendingCombatResult(_pendingDecision);
            return result != null;
        }

        /// <summary>
        /// Checks the current encounter against the same deployment rules used by the strategy screen.
        /// </summary>
        /// <param name="roster">The participants eligible to deploy.</param>
        /// <returns>Whether the pending battle can be entered.</returns>
        internal bool TryGetPendingTacticalRoster(
            out TacticalCombatFactory.EncounterRoster roster
        ) => _queries.TryGetTacticalRoster(_pendingDecision, _tacticalFactory, out roster);

        /// <summary>
        /// Captures the active encounter and the campaign forces awaiting its result.
        /// </summary>
        internal void CaptureTacticalCombat()
        {
            if (!CanCaptureTacticalCombat)
                throw new InvalidOperationException("There is no local battle ready to save.");

            ActiveTacticalCombat.CaptureForSave();
            _game.ActiveBattle.Resume.AttackerFleetIDs.AddRange(
                _pendingDecision.AttackerFleetInstanceIDs
            );
            _game.ActiveBattle.Resume.DefenderFleetIDs.AddRange(
                _pendingDecision.DefenderFleetInstanceIDs
            );
        }

        /// <summary>
        /// Restores the saved tactical battle and the campaign decision it will resolve.
        /// </summary>
        /// <returns>Whether the campaign contained a resumable tactical encounter.</returns>
        internal bool RestoreSavedTacticalCombat()
        {
            ActiveBattle battle = _game.ActiveBattle;
            if (battle == null)
                return false;
            if (battle.Resume == null)
            {
                if (battle.Kind == BattleKind.Space)
                {
                    Planet planet = _game.GetSceneNodeByInstanceID<Planet>(battle.PlanetInstanceID);
                    if (planet != null)
                        foreach (Fleet fleet in planet.GetChildren<Fleet>())
                            if (
                                battle.AttackingFactionIDs.Contains(fleet.OwnerInstanceID)
                                || battle.DefendingFactionIDs.Contains(fleet.OwnerInstanceID)
                            )
                                fleet.SetCombatState(false);
                    _game.ActiveBattle = null;
                }
                return false;
            }
            if (
                battle.Kind != BattleKind.Space
                || battle.AttackingFactionIDs.Count != 1
                || battle.DefendingFactionIDs.Count != 1
                || _tacticalEncounter.HasValue
                || _pendingDecision != null
            )
                throw new InvalidDataException(
                    "The saved battle cannot be restored to this campaign."
                );

            SpaceCombatDecision decision = new()
            {
                PlanetInstanceID = battle.PlanetInstanceID,
                AttackerOwnerInstanceID = battle.AttackingFactionIDs[0],
                DefenderOwnerInstanceID = battle.DefendingFactionIDs[0],
                AttackerFleetInstanceIDs = new(battle.Resume.AttackerFleetIDs),
                DefenderFleetInstanceIDs = new(battle.Resume.DefenderFleetIDs),
            };
            if (_tacticalFactory == null || !_tacticalFactory.TryPrepare(decision, out var roster))
                throw new InvalidDataException(
                    "The saved battle's forces or tactical content are unavailable."
                );

            _aftermath?.ValidateBattle(roster);
            TacticalCombatSession session = _tacticalFactory.Resume(roster, battle);
            PublishTacticalEncounter(roster, battle, session);
            _pendingDecision = decision;
            return true;
        }

        /// <summary>
        /// Captures an interactive battle while keeping campaign time and its pending decision suspended.
        /// </summary>
        /// <returns>The deployed tactical encounter.</returns>
        public TacticalCombatSession BeginTacticalCombat()
        {
            if (_tacticalEncounter.HasValue)
                throw new InvalidOperationException("A tactical encounter is already active.");
            if (!TryGetPendingTacticalRoster(out var roster))
                throw new InvalidOperationException(
                    "Tactical deployment is unavailable for this encounter."
                );
            _aftermath?.ValidateBattle(roster);
            (ActiveBattle battle, TacticalCombatSession session) = _tacticalFactory.Create(roster);
            PublishTacticalEncounter(roster, battle, session);
            return session;
        }

        /// <summary>
        /// Starts the committed multiplayer encounter using the first manual response's identity and seeds.
        /// </summary>
        /// <param name="decision">The encounter whose response barrier has been satisfied.</param>
        /// <param name="roster">The validated roster from the final manual response.</param>
        private void BeginNetworkTacticalCombat(
            SpaceCombatDecision decision,
            TacticalCombatFactory.EncounterRoster roster
        )
        {
            if (
                decision.AttackerRetreatResponse != false
                || decision.DefenderRetreatResponse != false
            )
                throw new InvalidOperationException("The encounter cannot enter tactical combat.");

            bool isReplica =
                _game.LocalPlayerFactionID != _game.Metadata.MultiplayerCampaign.HostFactionID;
            (ActiveBattle battle, TacticalCombatSession session) = _tacticalFactory.Create(
                roster,
                decision.TacticalSeed,
                unchecked((uint)decision.TacticalScenerySeed),
                isReplica
            );
            if (!isReplica)
            {
                session.SetAutomated(CombatSide.Attacker, false);
                session.SetAutomated(CombatSide.Defender, false);
            }
            PublishTacticalEncounter(roster, battle, session, decision.TacticalBattleID);
        }

        /// <summary>
        /// Releases a prepared encounter whose required presentation assets could not be loaded.
        /// </summary>
        /// <param name="session">The unstarted encounter to release.</param>
        public void CancelTacticalPreparation(TacticalCombatSession session)
        {
            if (
                session == null
                || !ReferenceEquals(session, ActiveTacticalCombat)
                || session.WasRestored
                || session.SystemTime != 3
            )
                throw new InvalidOperationException(
                    "Only an unstarted tactical encounter can be released."
                );
            ClearTacticalEncounter();
        }

        /// <summary>
        /// Commits a completed interactive encounter through the campaign's combat result boundary.
        /// </summary>
        /// <param name="session">The completed encounter created by these commands.</param>
        /// <returns>The applied combat result and its destruction and blockade events.</returns>
        internal List<GameResult> CompleteTacticalCombat(TacticalCombatSession session)
        {
            if (
                session == null
                || !ReferenceEquals(session, ActiveTacticalCombat)
                || !session.IsComplete
                || _pendingDecision == null
            )
                throw new InvalidOperationException(
                    "The tactical encounter is not ready to commit."
                );
            SpaceCombatResult result = _binder.Bind(
                _pendingDecision,
                ActiveTacticalCombat,
                session.CaptureResult()
            );
            SpaceCombatWithdrawalResolver.ReconcileTacticalDepartures(result);
            return ImportTacticalResult(result, session.ImmediateResultRequested);
        }

        /// <summary>
        /// Imports one host-ordered outcome against this peer's captured encounter participants.
        /// </summary>
        /// <param name="battleID">The active battle identity from the ordered completion request.</param>
        /// <param name="captured">The detached authoritative tactical outcome.</param>
        /// <returns>The applied campaign result and its resulting domain events.</returns>
        internal List<GameResult> CompleteNetworkTacticalCombat(
            string battleID,
            SpaceCombatResult captured
        )
        {
            if (!TryCompleteNetworkTacticalCombat(battleID, captured, out List<GameResult> results))
                throw new InvalidOperationException(
                    "The network battle outcome cannot be committed."
                );
            return results;
        }

        /// <summary>
        /// Rejects stale or malformed outcomes before entering the campaign mutation boundary.
        /// </summary>
        /// <param name="battleID">The host-issued identity of the completed encounter.</param>
        /// <param name="captured">The authoritative final tactical pools.</param>
        /// <param name="results">The applied result and domain events, or null after rejection.</param>
        /// <returns>Whether the final outcome was validated and committed.</returns>
        internal bool TryCompleteNetworkTacticalCombat(
            string battleID,
            SpaceCombatResult captured,
            out List<GameResult> results
        )
        {
            results = null;
            if (
                ActiveTacticalCombat?.IsComplete != true
                || _pendingDecision == null
                || string.IsNullOrEmpty(ActiveTacticalBattleID)
                || !string.Equals(ActiveTacticalBattleID, battleID, StringComparison.Ordinal)
            )
                return false;
            return TryImportCapturedResult(captured, out results);
        }

        /// <summary>
        /// Accepts an externally resolved battle only for the reserved, unstarted local deployment.
        /// </summary>
        /// <param name="session">The reserved battle.</param>
        /// <param name="captured">The detached outcome to bind.</param>
        /// <param name="results">The committed battle events.</param>
        /// <returns>False if the reservation expired or validation failed.</returns>
        internal bool TryCompleteProvidedCombat(
            TacticalCombatSession session,
            SpaceCombatResult captured,
            out List<GameResult> results
        )
        {
            results = null;
            return _game.Metadata?.IsMultiplayer != true
                && _pendingDecision != null
                && session is { WasRestored: false, SystemTime: 3 }
                && ReferenceEquals(ActiveTacticalCombat, session)
                && TryImportCapturedResult(captured, out results);
        }

        /// <summary>
        /// Validates roster coverage, damage, departures and fighter recovery before committing any effects.
        /// </summary>
        /// <param name="captured">The external or network outcome.</param>
        /// <param name="results">The committed battle events.</param>
        /// <returns>True when the complete result could be applied.</returns>
        private bool TryImportCapturedResult(
            SpaceCombatResult captured,
            out List<GameResult> results
        )
        {
            results = null;
            SpaceCombatResult result;
            IReadOnlyList<(ISceneNode Node, ContainerNode Parent)> recoveryMoves;
            try
            {
                result = _binder.Bind(
                    _pendingDecision,
                    ActiveTacticalCombat,
                    captured,
                    validateNetwork: true
                );
                Planet planet = _queries.ResolveCombatPlanet(_pendingDecision);
                // Validate the reported berths before drive losses can erase a landing.
                recoveryMoves = SpaceCombatFighterRecovery.PlanFighterRecovery(result, planet);
                if (SpaceCombatWithdrawalResolver.ReconcileTacticalDepartures(result))
                    recoveryMoves = SpaceCombatFighterRecovery.PlanFighterRecovery(result, planet);
            }
            catch (Exception error)
                when (error
                        is InvalidDataException
                            or ArgumentException
                            or InvalidOperationException
                )
            {
                return false;
            }
            results = ImportTacticalResult(result, immediateResult: false, recoveryMoves);
            return true;
        }

        /// <summary>
        /// Applies captured tactical pools through the shared campaign loss and withdrawal boundary.
        /// </summary>
        /// <param name="result">The completed encounter's result using local campaign references.</param>
        /// <param name="immediateResult">Whether surviving forces require automatic continuation.</param>
        /// <param name="recoveryMoves">The landings already validated for a network outcome.</param>
        /// <returns>The final campaign result and its resulting domain events.</returns>
        private List<GameResult> ImportTacticalResult(
            SpaceCombatResult result,
            bool immediateResult,
            IReadOnlyList<(ISceneNode Node, ContainerNode Parent)> recoveryMoves = null
        )
        {
            var encounter = _tacticalEncounter.Value;
            result = _tacticalResults.Import(
                _pendingDecision,
                encounter.AttackingUnits,
                encounter.DefendingUnits,
                result,
                immediateResult,
                recoveryMoves
            );
            _pendingDecision = null;
            ClearTacticalEncounter();
            List<GameResult> results = new() { result };
            results.AddRange(
                result.Events.Where(item =>
                    item
                        is GameObjectDestroyedResult
                            or BlockadeChangedResult
                            or CapitalShipRepairedResult
                )
            );
            return results;
        }

        /// <summary>
        /// Detects a hostile fleet encounter while skipping fleets already handled this tick.
        /// </summary>
        /// <param name="excludedFleetIds">Fleet instance IDs to skip.</param>
        /// <param name="decision">The detected encounter.</param>
        /// <returns>True if a hostile encounter was detected.</returns>
        internal bool TryBeginFleetCombat(
            HashSet<string> excludedFleetIds,
            out SpaceCombatDecision decision
        )
        {
            decision = null;

            if (
                !_queries.TryFindContestedForces(
                    excludedFleetIds,
                    out Planet planet,
                    out string attackerOwnerInstanceId,
                    out string defenderOwnerInstanceId,
                    out List<Fleet> attackerFleets,
                    out List<Fleet> defenderFleets
                )
            )
                return false;

            foreach (Fleet fleet in attackerFleets.Concat(defenderFleets))
                fleet.SetCombatState(true);

            decision = new SpaceCombatDecision
            {
                AttackerFleetInstanceIDs = attackerFleets.ConvertAll(fleet =>
                    fleet.GetInstanceID()
                ),
                DefenderFleetInstanceIDs = defenderFleets.ConvertAll(fleet =>
                    fleet.GetInstanceID()
                ),
                AttackerOwnerInstanceID = attackerOwnerInstanceId,
                DefenderOwnerInstanceID = defenderOwnerInstanceId,
                PlanetInstanceID = planet.GetInstanceID(),
            };

            return true;
        }

        /// <summary>
        /// Attempts to auto-resolve a detected combat encounter when both sides are AI-controlled.
        /// </summary>
        /// <param name="decision">The detected encounter to resolve.</param>
        /// <param name="resolvedFleetIds">Set updated with both fleet IDs on successful resolution.</param>
        /// <param name="results">Output list that receives combat results.</param>
        /// <returns>True if auto-resolved; false if either side is player-controlled.</returns>
        internal bool TryAutoResolveAICombat(
            SpaceCombatDecision decision,
            HashSet<string> resolvedFleetIds,
            List<GameResult> results
        )
        {
            if (!_queries.BothSidesAIControlled(decision))
                return false;

            results.AddRange(ResolveAutomaticFleetEncounter(decision));

            if (IsEncounterStillContested(decision))
            {
                resolvedFleetIds.UnionWith(decision.AttackerFleetInstanceIDs);
                resolvedFleetIds.UnionWith(decision.DefenderFleetInstanceIDs);
            }

            return true;
        }

        /// <summary>
        /// Stores a player-involved encounter and creates its presentation result.
        /// </summary>
        /// <param name="decision">The encounter awaiting player input.</param>
        /// <returns>The pending-combat result exposed to presentation.</returns>
        internal PendingCombatResult DeferCombatDecision(SpaceCombatDecision decision)
        {
            _pendingDecision = decision ?? throw new ArgumentNullException(nameof(decision));
            return _queries.BuildPendingCombatResult(decision);
        }

        /// <summary>
        /// Checks whether both sides in the encounter still occupy a contested planet.
        /// </summary>
        /// <param name="decision">The combat decision to evaluate.</param>
        /// <returns>True when both sides still contest the same planet.</returns>
        private bool IsEncounterStillContested(SpaceCombatDecision decision)
        {
            return _queries.AreForcesContestingPlanet(decision);
        }

        /// <summary>
        /// Records a participant's response and resolves only after every human participant has responded.
        /// AI-only encounters continue through their existing automatic path.
        /// </summary>
        /// <param name="factionID">The authenticated responding faction.</param>
        /// <param name="retreat">Whether that faction chooses withdrawal.</param>
        /// <param name="results">The resolved results, or null while another human response is outstanding.</param>
        /// <param name="tacticalRoster">The admitted roster for a response taking manual control.</param>
        /// <returns>Whether the response was valid for the pending encounter.</returns>
        internal bool TrySubmitResponse(
            string factionID,
            bool retreat,
            out List<GameResult> results,
            TacticalCombatFactory.EncounterRoster tacticalRoster = null
        )
        {
            results = null;
            SpaceCombatDecision decision = _pendingDecision;
            if (_tacticalEncounter.HasValue || decision?.IsParticipant(factionID) != true)
                return false;
            bool takeCommand = tacticalRoster != null;
            bool attacker = factionID == decision.AttackerOwnerInstanceID;
            bool? previous = attacker
                ? decision.AttackerRetreatResponse
                : decision.DefenderRetreatResponse;
            bool previousCommand = attacker
                ? decision.AttackerTakeCommand
                : decision.DefenderTakeCommand;
            if (retreat)
            {
                PendingCombatResult pending = _queries.BuildPendingCombatResult(decision);
                if (!(attacker ? pending.AttackerCanRetreat : pending.DefenderCanRetreat))
                    return false;
            }
            decision.SetResponse(attacker, retreat, takeCommand);
            if (decision.IsWaitingForResponse(_game))
                return true;
            if (
                decision.AttackerRetreatResponse == true
                && decision.DefenderRetreatResponse == true
            )
            {
                results = _encounters.ResolveBothWithdrawals(decision);
                if (results != null)
                    _pendingDecision = null;
            }
            else if (
                decision.AttackerRetreatResponse == true
                || decision.DefenderRetreatResponse == true
            )
                results = ResolvePendingRetreat(
                    decision.AttackerRetreatResponse == true
                        ? decision.AttackerOwnerInstanceID
                        : decision.DefenderOwnerInstanceID
                );
            else if (decision.AttackerTakeCommand && decision.DefenderTakeCommand)
            {
                BeginNetworkTacticalCombat(decision, tacticalRoster);
                return true;
            }
            else
                results = AutoResolvePending();
            if (results != null)
                return true;
            decision.SetResponse(attacker, previous, previousCommand);
            return false;
        }

        /// <summary>
        /// Records a manual preference through the same participant response barrier as automatic combat and retreat.
        /// </summary>
        /// <param name="factionID">The authenticated participant taking command.</param>
        /// <param name="battleID">The host-issued identity of the first manual response.</param>
        /// <param name="seed">The host-issued battle seed.</param>
        /// <param name="scenerySeed">The host-issued scenery seed.</param>
        /// <param name="results">The automatic combat or withdrawal result, or null while waiting or entering manual combat.</param>
        /// <returns>Whether this pending encounter admitted the manual response.</returns>
        internal bool TrySubmitTacticalResponse(
            string factionID,
            string battleID,
            uint seed,
            int scenerySeed,
            out List<GameResult> results
        )
        {
            results = null;
            SpaceCombatDecision decision = _pendingDecision;
            if (
                _game.Metadata?.IsMultiplayer != true
                || !Guid.TryParseExact(battleID, "N", out _)
                || _tacticalEncounter.HasValue
                || decision?.IsParticipant(factionID) != true
                || !TryGetPendingTacticalRoster(out var roster)
            )
                return false;
            try
            {
                _aftermath?.ValidateBattle(roster);
            }
            catch (InvalidOperationException)
            {
                return false;
            }
            if (
                string.IsNullOrEmpty(decision.TacticalBattleID)
                || !decision.AttackerTakeCommand && !decision.DefenderTakeCommand
            )
            {
                decision.TacticalBattleID = battleID;
                decision.TacticalSeed = seed;
                decision.TacticalScenerySeed = scenerySeed;
            }
            return TrySubmitResponse(factionID, false, out results, roster);
        }

        /// <summary>
        /// Resolves and clears the player-involved encounter waiting for a decision.
        /// </summary>
        /// <returns>Combat results generated by the encounter.</returns>
        internal List<GameResult> AutoResolvePending()
        {
            if (_tacticalEncounter.HasValue)
                throw new InvalidOperationException(
                    "The active manual encounter must finish first."
                );
            if (_pendingDecision == null)
                throw new InvalidOperationException("No pending combat to resolve.");

            SpaceCombatDecision decision = _pendingDecision;
            List<GameResult> results = ResolveAutomaticFleetEncounter(decision);
            _pendingDecision = null;
            return results;
        }

        /// <summary>
        /// Resolves a withdrawal by the requested side of the pending encounter.
        /// </summary>
        /// <param name="retreatingFactionInstanceId">The withdrawing faction identifier.</param>
        /// <returns>The combat results, or null when that side cannot withdraw.</returns>
        internal List<GameResult> ResolvePendingRetreat(string retreatingFactionInstanceId)
        {
            if (_tacticalEncounter.HasValue)
                throw new InvalidOperationException(
                    "The active manual encounter must finish first."
                );
            if (_pendingDecision == null)
                throw new InvalidOperationException("No pending combat to resolve.");

            if (
                retreatingFactionInstanceId != _pendingDecision.AttackerOwnerInstanceID
                    && retreatingFactionInstanceId != _pendingDecision.DefenderOwnerInstanceID
                || !_encounters.TryResolveRetreat(
                    _pendingDecision,
                    retreatingFactionInstanceId,
                    out List<GameResult> results
                )
            )
                return null;

            _pendingDecision = null;
            return results;
        }

        /// <summary>
        /// Resolves the encounter selected by a player or by the simulation.
        /// </summary>
        /// <param name="decision">The forces involved in the encounter.</param>
        /// <returns>The combat result and the events to send to the tick processor.</returns>
        internal List<GameResult> ResolveAutomaticFleetEncounter(SpaceCombatDecision decision) =>
            _encounters.ResolveAutomaticFleetEncounter(decision);

        /// <summary>
        /// Publishes the encounter after both forces' report rows have been captured.
        /// </summary>
        /// <param name="roster">The validated roster captured for this encounter.</param>
        /// <param name="battle">The encounter's detached battle state.</param>
        /// <param name="session">The encounter's initialized tactical session.</param>
        /// <param name="battleID">The network encounter identity, when synchronized.</param>
        private void PublishTacticalEncounter(
            TacticalCombatFactory.EncounterRoster roster,
            ActiveBattle battle,
            TacticalCombatSession session,
            string battleID = null
        )
        {
            Dictionary<string, ISceneNode> battleCopies = session.Units.ToDictionary(
                unit => unit.InstanceID,
                unit => (ISceneNode)unit.Unit,
                StringComparer.Ordinal
            );
            List<CombatUnitSnapshot> attackingUnits =
                SpaceCombatEncounterResolver.CaptureCombatUnits(
                    roster.Attacker.Fleets,
                    roster.Planet,
                    roster.Attacker.OwnerID,
                    battleCopies
                );
            List<CombatUnitSnapshot> defendingUnits =
                SpaceCombatEncounterResolver.CaptureCombatUnits(
                    roster.Defender.Fleets,
                    roster.Planet,
                    roster.Defender.OwnerID,
                    battleCopies
                );
            _tacticalEncounter = (session, battleID, attackingUnits, defendingUnits);
            _game.ActiveBattle = battle;
        }

        /// <summary>
        /// Removes the active encounter and its saved battle state from the campaign.
        /// </summary>
        private void ClearTacticalEncounter()
        {
            _tacticalEncounter = null;
            _game.ActiveBattle = null;
        }
    }
}
