using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game;
using Rebellion.Game.Combat;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Results;
using Rebellion.Game.ShipComponents;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;
using Rebellion.Tactical;
using Rebellion.Util.Logging;
using InvalidDataException = global::System.IO.InvalidDataException;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Detects and resolves hostile fleet encounters.
    /// </summary>
    public class SpaceCombatCommands : IPendingCombatQueries
    {
        private readonly GameRoot _game;
        private readonly SpaceCombatQueries _queries;
        private readonly MovementCommands _movement;
        private readonly BlockadeTransitionResolver _blockadeTransitionResolver;
        private readonly SpaceCombatAutoResolver _autoResolver;
        private readonly SpaceCombatWithdrawalResolver _withdrawalResolver;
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
        public List<GameResult> CompleteTacticalCombat(TacticalCombatSession session)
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
            SpaceCombatResult result = BindTacticalResult(session.CaptureResult());
            SpaceCombatWithdrawalResolver.ReconcileTacticalDepartures(result);
            return ImportTacticalResult(result, session.ImmediateResultRequested);
        }

        /// <summary>
        /// Imports one host-ordered outcome against this peer's captured encounter participants.
        /// </summary>
        /// <param name="battleID">The active battle identity from the ordered completion request.</param>
        /// <param name="captured">The detached authoritative tactical outcome.</param>
        /// <returns>The applied campaign result and its resulting domain events.</returns>
        public List<GameResult> CompleteNetworkTacticalCombat(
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
        public bool TryCompleteNetworkTacticalCombat(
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
            SpaceCombatResult result;
            IReadOnlyList<(ISceneNode Node, ContainerNode Parent)> recoveryMoves;
            try
            {
                result = BindTacticalResult(captured, validateNetwork: true);
                Planet planet = _queries.ResolveCombatPlanet(_pendingDecision);
                // Validate the reported berths before drive losses can erase a landing.
                recoveryMoves = PlanFighterRecovery(result, planet);
                if (SpaceCombatWithdrawalResolver.ReconcileTacticalDepartures(result))
                    recoveryMoves = PlanFighterRecovery(result, planet);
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
        /// Projects final tactical state into the campaign's combat result.
        /// </summary>
        /// <param name="captured">The authoritative set of final unit states.</param>
        /// <param name="validateNetwork">Whether peer data requires network admission checks.</param>
        /// <returns>The result whose units are resolved against the campaign.</returns>
        private SpaceCombatResult BindTacticalResult(
            SpaceCombatResult captured,
            bool validateNetwork = false
        )
        {
            if (
                captured?.ShipDamage == null
                || captured.FighterLosses == null
                || captured.FighterRecovery == null
                || captured.WithdrawnUnitInstanceIDs == null
                || validateNetwork
                    && (
                        !Enum.IsDefined(typeof(SpaceCombatResult.BattleOutcome), captured.Winner)
                        || !Enum.IsDefined(
                            typeof(SpaceCombatResult.SideOutcome),
                            captured.AttackerOutcome
                        )
                        || !Enum.IsDefined(
                            typeof(SpaceCombatResult.SideOutcome),
                            captured.DefenderOutcome
                        )
                    )
            )
                throw new InvalidDataException("The tactical outcome is incomplete.");

            var ships = captured.ShipDamage.ToDictionary(
                row => row?.ShipInstanceID ?? string.Empty,
                StringComparer.Ordinal
            );
            var fighters = captured.FighterLosses.ToDictionary(
                row => row?.FighterInstanceID ?? string.Empty,
                StringComparer.Ordinal
            );
            var recovery = captured.FighterRecovery.ToDictionary(
                row => row?.FighterInstanceID ?? string.Empty,
                StringComparer.Ordinal
            );
            var withdrawn = new HashSet<string>(
                captured.WithdrawnUnitInstanceIDs,
                StringComparer.Ordinal
            );

            TacticalCombatSession session = ActiveTacticalCombat;
            if (
                ships.ContainsKey(string.Empty)
                || fighters.ContainsKey(string.Empty)
                || !fighters.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(recovery.Keys)
                || ships.Count + fighters.Count != session.Units.Count
                || withdrawn.Count != captured.WithdrawnUnitInstanceIDs.Count
                || withdrawn.Any(id => string.IsNullOrEmpty(id) || session.GetUnit(id) == null)
            )
                throw new InvalidDataException(
                    "The tactical result does not cover the captured roster."
                );

            SpaceCombatResult result = new()
            {
                AttackerOwnerInstanceID = _pendingDecision.AttackerOwnerInstanceID,
                DefenderOwnerInstanceID = _pendingDecision.DefenderOwnerInstanceID,
                Winner = captured.Winner,
                AttackerOutcome = captured.AttackerOutcome,
                DefenderOutcome = captured.DefenderOutcome,
                IterationsCompleted = captured.IterationsCompleted,
            };
            foreach (CombatUnit unit in session.Units)
            {
                ISceneNode source = ResolveTacticalSource(unit);
                if (
                    source is CapitalShip ship
                    && ships.TryGetValue(unit.InstanceID, out var shipState)
                )
                {
                    if (
                        validateNetwork
                        && (
                            shipState.HullAfter < 0
                            || shipState.HullAfter > Math.Max(1, (int)unit.MaximumHull)
                        )
                    )
                        throw new InvalidDataException("A tactical ship outcome is invalid.");

                    ValidateComponentHealth(ship, shipState.ComponentDamage);
                    result.ShipDamage.Add(
                        new ShipDamageResult
                        {
                            Ship = ship,
                            ShipInstanceID = unit.InstanceID,
                            HullBefore = (int)unit.InitialHull,
                            HullAfter = shipState.HullAfter,
                            ComponentDamage = shipState.ComponentDamage,
                        }
                    );
                    if (withdrawn.Contains(unit.InstanceID))
                        result.WithdrawnUnits.Add(ship);
                    continue;
                }
                if (
                    source is not Starfighter fighter
                    || !fighters.TryGetValue(unit.InstanceID, out var fighterState)
                )
                    throw new InvalidDataException(
                        "A tactical outcome has no matching participant."
                    );
                if (
                    validateNetwork
                    && (
                        fighterState.SquadsAfter < 0
                        || fighterState.SquadsAfter > Math.Max(1, fighter.MaxSquadronSize)
                    )
                )
                    throw new InvalidDataException("A tactical fighter outcome is invalid.");

                CapitalShip carrier = null;
                FighterRecoveryResult fighterRecovery = recovery[unit.InstanceID];
                string carrierID = fighterRecovery.CarrierInstanceID;
                if (
                    validateNetwork
                    && fighterRecovery.DepartedIndependently
                    && (
                        !withdrawn.Contains(unit.InstanceID)
                        || fighter.GetOperationalHyperdrive() <= 0
                    )
                )
                    throw new InvalidDataException("An independent fighter departure is invalid.");
                if (carrierID != null)
                {
                    CombatUnit host = session.GetUnit(carrierID);
                    if (
                        ResolveTacticalSource(host) is not CapitalShip shipHost
                        || validateNetwork && host.Side != unit.Side
                    )
                        throw new InvalidDataException("A tactical recovery host is invalid.");
                    carrier = shipHost;
                }
                result.FighterLosses.Add(
                    new FighterLossResult
                    {
                        Fighter = fighter,
                        FighterInstanceID = unit.InstanceID,
                        SquadsBefore = unit.InitialSquadronSize,
                        SquadsAfter = fighterState.SquadsAfter,
                    }
                );
                result.FighterRecovery.Add(
                    new FighterRecoveryResult
                    {
                        Fighter = fighter,
                        Carrier = carrier,
                        FighterInstanceID = unit.InstanceID,
                        CarrierInstanceID = carrierID,
                        DepartedIndependently = fighterRecovery.DepartedIndependently,
                    }
                );
                if (withdrawn.Contains(unit.InstanceID))
                    result.WithdrawnUnits.Add(fighter);
            }
            result.WithdrawnUnitInstanceIDs.AddRange(captured.WithdrawnUnitInstanceIDs);
            return result;
        }

        /// <summary>
        /// Finds the live campaign unit represented by a detached combatant.
        /// </summary>
        /// <param name="unit">The battle participant being evaluated or updated.</param>
        /// <returns>The campaign participant.</returns>
        private ISceneNode ResolveTacticalSource(CombatUnit unit)
        {
            string sourceID = unit?.InstanceID;
            ISceneNode source = _game.GetSceneNodeByInstanceID<ISceneNode>(
                sourceID,
                includeDisabled: true
            );
            return source
                ?? throw new InvalidDataException(
                    $"Tactical source '{sourceID}' is no longer present in the campaign."
                );
        }

        /// <summary>
        /// Validates component identities and health against the installed campaign equipment.
        /// </summary>
        /// <param name="ship">The campaign ship receiving the battle result.</param>
        /// <param name="states">The component health reported at battle completion.</param>
        private static void ValidateComponentHealth(
            CapitalShip ship,
            ComponentDamageResult[] states
        )
        {
            if (states == null)
                return;

            var components = ship.GetInstalledComponents()
                .Where(component => !string.IsNullOrEmpty(component.ComponentID))
                .ToDictionary(component => component.ComponentID, StringComparer.Ordinal);
            HashSet<string> seen = new(StringComparer.Ordinal);
            foreach (ComponentDamageResult state in states)
                if (
                    string.IsNullOrEmpty(state?.ComponentID)
                    || !seen.Add(state.ComponentID)
                    || !components.TryGetValue(state.ComponentID, out var component)
                    || !double.IsFinite(state.CurrentHealth)
                    || state.CurrentHealth < 0
                    || state.CurrentHealth > component.Health
                )
                    throw new InvalidDataException(
                        "A tactical component health result is invalid."
                    );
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
            SpaceCombatDecision decision = _pendingDecision;
            var encounter = _tacticalEncounter.Value;
            List<Fleet> attackers = _queries.GetFleets(decision.AttackerFleetInstanceIDs);
            List<Fleet> defenders = _queries.GetFleets(decision.DefenderFleetInstanceIDs);
            Planet planet = _queries.ResolveCombatPlanet(decision);
            result.AttackerFleet = SpaceCombatQueries.GetRepresentativeFleet(attackers);
            result.DefenderFleet = SpaceCombatQueries.GetRepresentativeFleet(defenders);
            result.Planet = planet;
            result.PlanetOwnerInstanceID = planet.OwnerInstanceID;
            result.Tick = _game.CurrentTick;
            result.AttackingUnits = encounter.AttackingUnits;
            result.DefendingUnits = encounter.DefendingUnits;
            bool wasBlockaded = BlockadeQueries.IsBlockaded(_game, planet.InstanceID);
            List<GameResult> events = ApplyFighterResults(result, recoveryMoves);
            HashSet<Starfighter> airborne = result
                .FighterRecovery.Where(recovery =>
                    recovery.Carrier == null
                    && (immediateResult || !planet.CanAcceptChild(recovery.Fighter))
                    && SpaceCombatQueries.IsActiveStarfighter(recovery.Fighter)
                )
                .Select(recovery => recovery.Fighter)
                .ToHashSet();
            HashSet<ISceneNode> launchCarriers = airborne
                .Select(fighter => fighter.GetParent())
                .ToHashSet();
            List<ShipDamageResult> deferredDestructions = result
                .ShipDamage.Where(damage =>
                    damage.HullAfter <= 0 && launchCarriers.Contains(damage.Ship)
                )
                .ToList();
            foreach (ShipDamageResult damage in deferredDestructions)
                damage.Ship.CurrentHullStrength = 0;
            events.AddRange(
                ApplyShipDamage(result.ShipDamage.Except(deferredDestructions), planet)
            );
            RemoveEmptyFleets(attackers, defenders);
            if (immediateResult)
                result = ResolveImmediateTacticalContinuation(
                    decision,
                    result,
                    wasBlockaded,
                    events,
                    airborne,
                    deferredDestructions
                );
            else
            {
                HashSet<ISceneNode> departures = result.WithdrawnUnits.ToHashSet();
                SpaceCombatWithdrawalPlan attackerPlan = _queries.GetTacticalWithdrawalPlan(
                    attackers,
                    planet,
                    decision.AttackerOwnerInstanceID,
                    departures,
                    result.FighterRecovery
                );
                SpaceCombatWithdrawalPlan defenderPlan = _queries.GetTacticalWithdrawalPlan(
                    defenders,
                    planet,
                    decision.DefenderOwnerInstanceID,
                    departures,
                    result.FighterRecovery
                );
                CompleteFighterWithdrawal(result, attackerPlan, events);
                CompleteFighterWithdrawal(result, defenderPlan, events);
                if (
                    ApplyUnreservedTacticalWithdrawalLosses(
                        result,
                        attackerPlan,
                        defenderPlan,
                        events
                    )
                )
                    RemoveEmptyFleets(attackers, defenders);
                result.AttackerRetreatPlanetInstanceID = attackerPlan.GetRetreatPlanetInstanceID();
                result.DefenderRetreatPlanetInstanceID = defenderPlan.GetRetreatPlanetInstanceID();
                if (
                    !attackerPlan.CanWithdraw
                    && result.AttackerOutcome == SpaceCombatResult.SideOutcome.Withdrawn
                )
                    result.AttackerOutcome = SpaceCombatResult.SideOutcome.Destroyed;
                if (
                    !defenderPlan.CanWithdraw
                    && result.DefenderOutcome == SpaceCombatResult.SideOutcome.Withdrawn
                )
                    result.DefenderOutcome = SpaceCombatResult.SideOutcome.Destroyed;
                if (airborne.Count != 0)
                {
                    RecoverAirborneFighters(
                        result,
                        airborne,
                        attackers,
                        defenders,
                        attackerPlan,
                        defenderPlan,
                        events
                    );
                }
                RecordFinalFighterRecovery(result);
                if (deferredDestructions.Count != 0)
                {
                    events.AddRange(ApplyShipDamage(deferredDestructions, planet));
                    RemoveEmptyFleets(attackers, defenders);
                }
                result.Events = CompleteCombatResult(
                    result,
                    attackerPlan,
                    defenderPlan,
                    wasBlockaded,
                    events
                );
            }
            result.AttackingUnits = encounter.AttackingUnits;
            result.DefendingUnits = encounter.DefendingUnits;
            IEnumerable<ISceneNode> destroyed = result
                .Events.OfType<GameObjectDestroyedResult>()
                .Select(destruction => destruction.DestroyedObject)
                .OfType<ISceneNode>();
            IEnumerable<ISceneNode> damaged = result
                .ShipDamage.Where(damage => ShipRecoveryRules.HasRepairableDamage(damage.Ship))
                .Select(damage => (ISceneNode)damage.Ship)
                .Concat(
                    result
                        .FighterLosses.Where(loss =>
                            loss.SquadsAfter < loss.Fighter.MaxSquadronSize
                        )
                        .Select(loss => (ISceneNode)loss.Fighter)
                );
            CombatUnitSnapshot.RecordOutcomes(result.AttackingUnits, damaged, destroyed);
            CombatUnitSnapshot.RecordOutcomes(result.DefendingUnits, damaged, destroyed);
            result.IsTacticalCombat = true;
            ClearCombatFlags(decision);
            _pendingDecision = null;
            ClearTacticalEncounter();
            List<GameResult> results = new() { result };
            results.AddRange(
                result.Events.Where(item =>
                    item is GameObjectDestroyedResult or BlockadeChangedResult
                )
            );
            return results;
        }

        /// <summary>
        /// Imports the current losses before automatically resolving survivors through the shared encounter path.
        /// </summary>
        /// <param name="decision">The encounter being continued.</param>
        /// <param name="tactical">The already-applied tactical damage snapshot.</param>
        /// <param name="wasBlockaded">The blockade state before either resolution phase.</param>
        /// <param name="events">The events produced while importing tactical losses.</param>
        /// <param name="airborne">Squadrons that still need their final placement.</param>
        /// <param name="deferredDestructions">Destroyed launch carriers still holding campaign references to airborne fighters.</param>
        /// <returns>The single result spanning both resolution phases.</returns>
        private SpaceCombatResult ResolveImmediateTacticalContinuation(
            SpaceCombatDecision decision,
            SpaceCombatResult tactical,
            bool wasBlockaded,
            List<GameResult> events,
            HashSet<Starfighter> airborne,
            IReadOnlyList<ShipDamageResult> deferredDestructions
        )
        {
            SpaceCombatResult result = ResolveAutomaticFleetEncounter(decision, airborne)
                .OfType<SpaceCombatResult>()
                .SingleOrDefault();
            List<Fleet> attackers = _queries.GetFleets(decision.AttackerFleetInstanceIDs);
            List<Fleet> defenders = _queries.GetFleets(decision.DefenderFleetInstanceIDs);
            if (result == null)
            {
                result = tactical;
                RecoverAirborneFighters(result, airborne, attackers, defenders, null, null, events);
            }
            else
                MergeTacticalLosses(result, tactical);

            if (deferredDestructions.Count != 0)
            {
                events.AddRange(ApplyShipDamage(deferredDestructions, result.Planet));
                RemoveEmptyFleets(attackers, defenders);
            }
            RecordFinalFighterRecovery(result);
            UpdateCombatEncounterResultOutcomes(result, decision);

            result.Events = events
                .Concat(result.Events)
                .Where(resultEvent => resultEvent is not BlockadeChangedResult)
                .ToList();
            BlockadeChangedResult blockade = _blockadeTransitionResolver.Resolve(
                result.Planet,
                wasBlockaded
            );
            if (blockade != null)
                result.Events.Add(blockade);
            return result;
        }

        /// <summary>
        /// Places airborne survivors after withdrawals and before removing destroyed ships.
        /// </summary>
        /// <param name="result">The result receiving any unrecoverable squadron losses.</param>
        /// <param name="airborne">The squadrons that require final placement.</param>
        /// <param name="attackers">The attacking fleets.</param>
        /// <param name="defenders">The defending fleets.</param>
        /// <param name="attackerPlan">The attacking withdrawal plan when available.</param>
        /// <param name="defenderPlan">The defending withdrawal plan when available.</param>
        /// <param name="events">The combat events receiving the carrier placements.</param>
        private void RecoverAirborneFighters(
            SpaceCombatResult result,
            ISet<Starfighter> airborne,
            IReadOnlyList<Fleet> attackers,
            IReadOnlyList<Fleet> defenders,
            SpaceCombatWithdrawalPlan attackerPlan,
            SpaceCombatWithdrawalPlan defenderPlan,
            List<GameResult> events
        )
        {
            if (airborne == null || airborne.Count == 0)
                return;
            Planet planet = result.Planet;
            var airborneByOwner = airborne
                .Where(fighter =>
                {
                    if (
                        !SpaceCombatQueries.IsActiveStarfighter(fighter)
                        || attackerPlan?.FighterRecoveryAssignments.ContainsKey(fighter) == true
                        || defenderPlan?.FighterRecoveryAssignments.ContainsKey(fighter) == true
                    )
                        return false;

                    if (fighter.GetParent() != null)
                        return true;

                    GameLogger.Warning(
                        $"Airborne squadron '{fighter.InstanceID}' has no host for combat recovery."
                    );
                    return false;
                })
                .ToLookup(fighter => fighter.OwnerInstanceID);
            if (airborneByOwner.Count == 0)
                return;

            HashSet<CapitalShip> destroyed = result
                .ShipDamage.Where(damage => damage.HullAfter <= 0)
                .Select(damage => damage.Ship)
                .ToHashSet();
            var carriersByOwner = attackers
                .Concat(defenders)
                .Where(fleet => fleet.Movement == null && fleet.GetParentOfType<Planet>() == planet)
                .SelectMany(SpaceCombatQueries.GetActiveCapitalShips)
                .Where(ship =>
                    !destroyed.Contains(ship)
                    && attackerPlan?.Contains(ship) != true
                    && defenderPlan?.Contains(ship) != true
                )
                .ToLookup(ship => ship.OwnerInstanceID);
            List<FighterRecoveryResult> landings = new();
            List<FighterLossResult> losses = new();
            foreach (var side in airborneByOwner)
            {
                List<CapitalShip> carriers = carriersByOwner[side.Key].Distinct().ToList();
                Dictionary<CapitalShip, int> freeBays = carriers.ToDictionary(
                    carrier => carrier,
                    carrier => carrier.GetExcessStarfighterCapacity()
                );
                foreach (Starfighter fighter in side)
                    if (fighter.GetParent() is CapitalShip carrier && freeBays.ContainsKey(carrier))
                        freeBays[carrier]++;

                foreach (
                    Starfighter fighter in side.OrderBy(fighter =>
                        fighter.GetOperationalHyperdrive() > 0
                    )
                )
                {
                    CapitalShip carrier = fighter.GetParent() as CapitalShip;
                    if (carrier == null || freeBays.GetValueOrDefault(carrier) <= 0)
                        carrier = carriers.FirstOrDefault(candidate => freeBays[candidate] > 0);
                    if (carrier != null)
                        freeBays[carrier]--;
                    if (carrier != null || planet.CanAcceptChild(fighter))
                        landings.Add(
                            new FighterRecoveryResult { Fighter = fighter, Carrier = carrier }
                        );
                    else if (
                        fighter.GetOperationalHyperdrive() <= 0
                        || !_movement.TryEvacuateToNearestFriendlyPlanet(
                            fighter,
                            events,
                            leaveOriginPlanet: true,
                            noDestinationLogLevel: GameLogger.LogLevel.Debug
                        )
                    )
                        losses.Add(
                            new FighterLossResult
                            {
                                Fighter = fighter,
                                SquadsBefore = fighter.CurrentSquadronSize,
                                SquadsAfter = 0,
                            }
                        );
                }
            }
            foreach (FighterLossResult loss in losses)
            {
                result.WithdrawnUnits.Remove(loss.Fighter);
                result.WithdrawnUnitInstanceIDs.Remove(loss.Fighter.InstanceID);
                FighterLossResult recorded = result.FighterLosses.FirstOrDefault(item =>
                    item.Fighter == loss.Fighter
                );
                if (recorded == null)
                    result.FighterLosses.Add(loss);
                else
                    recorded.SquadsAfter = 0;
            }
            events.AddRange(ApplyFighterSquadronLosses(losses, planet));
            events.AddRange(_movement.RecoverStarfighters(planet, landings));
        }

        /// <summary>
        /// Retains original hull and squadron counts and participants lost before automatic continuation.
        /// </summary>
        /// <param name="result">The automatic continuation's result.</param>
        /// <param name="tactical">The previously imported tactical losses.</param>
        private static void MergeTacticalLosses(
            SpaceCombatResult result,
            SpaceCombatResult tactical
        )
        {
            Dictionary<CapitalShip, ShipDamageResult> ships = result.ShipDamage.ToDictionary(
                damage => damage.Ship
            );
            foreach (ShipDamageResult previous in tactical.ShipDamage)
                if (ships.TryGetValue(previous.Ship, out ShipDamageResult damage))
                {
                    damage.HullBefore = previous.HullBefore;
                    damage.ComponentDamage = MergeComponentChanges(
                        previous.ComponentDamage,
                        damage.ComponentDamage
                    );
                }
                else
                    result.ShipDamage.Add(previous);

            Dictionary<Starfighter, FighterLossResult> fighters = result.FighterLosses.ToDictionary(
                loss => loss.Fighter
            );
            foreach (FighterLossResult previous in tactical.FighterLosses)
                if (fighters.TryGetValue(previous.Fighter, out FighterLossResult loss))
                    loss.SquadsBefore = previous.SquadsBefore;
                else
                    result.FighterLosses.Add(previous);
        }

        /// <summary>
        /// Combines component states from both phases of a continued battle.
        /// </summary>
        /// <param name="first">The changes from tactical combat.</param>
        /// <param name="last">The changes from automatic continuation.</param>
        /// <returns>The latest condition reported for each part.</returns>
        private static ComponentDamageResult[] MergeComponentChanges(
            ComponentDamageResult[] first,
            ComponentDamageResult[] last
        )
        {
            if (first == null || last == null)
                return last ?? first;

            var byId = first.ToDictionary(change => change.ComponentID, StringComparer.Ordinal);
            foreach (ComponentDamageResult change in last)
                byId[change.ComponentID] = change;
            return byId.Values.ToArray();
        }

        /// <summary>
        /// Records the carriers that actually hold the surviving squadrons at the end of combat.
        /// </summary>
        /// <param name="result">The result spanning the tactical battle and its automatic continuation.</param>
        private void RecordFinalFighterRecovery(SpaceCombatResult result)
        {
            HashSet<Starfighter> independentDepartures = result
                .FighterRecovery.Where(recovery => recovery.DepartedIndependently)
                .Select(recovery => recovery.Fighter)
                .ToHashSet();
            result.FighterRecovery.Clear();
            foreach (FighterLossResult loss in result.FighterLosses)
            {
                Starfighter fighter = loss.Fighter;
                CapitalShip carrier = null;
                if (
                    loss.SquadsAfter > 0
                    && ReferenceEquals(
                        _game.GetSceneNodeByInstanceID<Starfighter>(fighter.InstanceID),
                        fighter
                    )
                )
                {
                    CapitalShip parent = fighter.GetParent() as CapitalShip;
                    if (
                        parent != null
                        && ReferenceEquals(
                            _game.GetSceneNodeByInstanceID<CapitalShip>(parent.InstanceID),
                            parent
                        )
                    )
                        carrier = parent;
                }
                result.FighterRecovery.Add(
                    new FighterRecoveryResult
                    {
                        Fighter = fighter,
                        FighterInstanceID = fighter.InstanceID,
                        Carrier = carrier,
                        CarrierInstanceID = carrier?.InstanceID,
                        DepartedIndependently = independentDepartures.Contains(fighter),
                    }
                );
            }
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
            _movement = movement ?? throw new ArgumentNullException(nameof(movement));
            _autoResolver = new SpaceCombatAutoResolver(
                game.Config.Combat.SpaceCombat,
                game.Random,
                starfighterTypes
            );
            _queries = queries ?? throw new ArgumentNullException(nameof(queries));
            _withdrawalResolver = new SpaceCombatWithdrawalResolver(game, _queries);
            _blockadeTransitionResolver =
                blockadeTransitionResolver ?? new BlockadeTransitionResolver(game);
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
                results = ResolveBothWithdrawals(decision);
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
        public List<GameResult> AutoResolvePending()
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
        public List<GameResult> ResolvePendingRetreat(string retreatingFactionInstanceId)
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
                || !TryResolveRetreat(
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
        /// Attempts to resolve a pending combat decision by withdrawing one side.
        /// </summary>
        /// <param name="decision">The pending combat decision.</param>
        /// <param name="retreatingFactionInstanceId">The faction requested to withdraw.</param>
        /// <param name="results">Receives the generated combat result.</param>
        /// <returns>True when the side withdrew successfully.</returns>
        private bool TryResolveRetreat(
            SpaceCombatDecision decision,
            string retreatingFactionInstanceId,
            out List<GameResult> results
        )
        {
            Planet planet = _queries.ResolveCombatPlanet(decision);
            results = new List<GameResult>();

            List<Fleet> attackerFleets = _queries.GetFleets(decision.AttackerFleetInstanceIDs);
            List<Fleet> defenderFleets = _queries.GetFleets(decision.DefenderFleetInstanceIDs);
            bool attackerRetreated =
                retreatingFactionInstanceId == decision.AttackerOwnerInstanceID;
            List<Fleet> retreatingFleets = attackerRetreated ? attackerFleets : defenderFleets;
            List<Fleet> opposingFleets = attackerRetreated ? defenderFleets : attackerFleets;

            SpaceCombatResult result = BuildRetreatResult(
                decision,
                attackerRetreated,
                attackerFleets,
                defenderFleets,
                planet
            );
            SpaceCombatWithdrawalPlan withdrawalPlan = _withdrawalResolver.ResolveManualWithdrawal(
                result,
                retreatingFleets,
                opposingFleets,
                retreatingFactionInstanceId,
                attackerRetreated,
                planet
            );
            if (withdrawalPlan == null)
                return false;

            result.ManualRetreatingFactionID = retreatingFactionInstanceId;
            result.Events = ApplyCombatResult(
                result,
                attackerFleets,
                defenderFleets,
                attackerRetreated ? withdrawalPlan : new SpaceCombatWithdrawalPlan(),
                attackerRetreated ? new SpaceCombatWithdrawalPlan() : withdrawalPlan
            );
            string retreatPlanetInstanceId = withdrawalPlan.GetRetreatPlanetInstanceID();
            if (attackerRetreated)
                result.AttackerRetreatPlanetInstanceID = retreatPlanetInstanceId;
            else
                result.DefenderRetreatPlanetInstanceID = retreatPlanetInstanceId;

            results.Add(result);
            results.AddRange(
                result.Events.Where(resultEvent =>
                    resultEvent is GameObjectDestroyedResult or BlockadeChangedResult
                )
            );
            ClearCombatFlags(decision);
            return true;
        }

        /// <summary>
        /// Prepares both existing manual withdrawal plans before applying either side's movement.
        /// Both withdrawals produce a draw and retain each side's ordinary withdrawal eligibility and losses.
        /// </summary>
        /// <param name="decision">The encounter for which both participants selected withdrawal.</param>
        /// <returns>The combined result, or null if either withdrawal is unavailable.</returns>
        private List<GameResult> ResolveBothWithdrawals(SpaceCombatDecision decision)
        {
            Planet planet = _queries.ResolveCombatPlanet(decision);
            List<Fleet> attackers = _queries.GetFleets(decision.AttackerFleetInstanceIDs);
            List<Fleet> defenders = _queries.GetFleets(decision.DefenderFleetInstanceIDs);
            SpaceCombatResult result = BuildRetreatResult(
                decision,
                true,
                attackers,
                defenders,
                planet
            );
            SpaceCombatWithdrawalPlan attackerPlan = _withdrawalResolver.ResolveManualWithdrawal(
                result,
                attackers,
                defenders,
                decision.AttackerOwnerInstanceID,
                true,
                planet
            );
            SpaceCombatWithdrawalPlan defenderPlan = _withdrawalResolver.ResolveManualWithdrawal(
                result,
                defenders,
                attackers,
                decision.DefenderOwnerInstanceID,
                false,
                planet
            );
            if (attackerPlan == null || defenderPlan == null)
                return null;
            result.Winner = SpaceCombatResult.BattleOutcome.Draw;
            result.AttackerRetreatPlanetInstanceID = attackerPlan.GetRetreatPlanetInstanceID();
            result.DefenderRetreatPlanetInstanceID = defenderPlan.GetRetreatPlanetInstanceID();
            result.Events = ApplyCombatResult(
                result,
                attackers,
                defenders,
                attackerPlan,
                defenderPlan
            );
            List<GameResult> results = new() { result };
            results.AddRange(
                result.Events.Where(resultEvent =>
                    resultEvent is GameObjectDestroyedResult or BlockadeChangedResult
                )
            );
            ClearCombatFlags(decision);
            return results;
        }

        /// <summary>
        /// Builds the combat result emitted after a successful force withdrawal.
        /// </summary>
        /// <param name="decision">The resolved combat decision.</param>
        /// <param name="attackerRetreated">Whether the attacking side withdrew.</param>
        /// <param name="attackerFleets">The attacking fleets.</param>
        /// <param name="defenderFleets">The defending fleets.</param>
        /// <param name="planet">The combat location.</param>
        /// <returns>The withdrawal combat result.</returns>
        private SpaceCombatResult BuildRetreatResult(
            SpaceCombatDecision decision,
            bool attackerRetreated,
            IReadOnlyList<Fleet> attackerFleets,
            IReadOnlyList<Fleet> defenderFleets,
            Planet planet
        )
        {
            Fleet attacker = SpaceCombatQueries.GetRepresentativeFleet(attackerFleets);
            Fleet defender = SpaceCombatQueries.GetRepresentativeFleet(defenderFleets);
            SpaceCombatResult result = new SpaceCombatResult
            {
                AttackerFleet = attacker,
                DefenderFleet = defender,
                AttackerOwnerInstanceID = decision.AttackerOwnerInstanceID,
                DefenderOwnerInstanceID = decision.DefenderOwnerInstanceID,
                Planet = planet,
                PlanetOwnerInstanceID = planet.OwnerInstanceID,
                Winner = attackerRetreated
                    ? SpaceCombatResult.BattleOutcome.Defender
                    : SpaceCombatResult.BattleOutcome.Attacker,
                AttackerOutcome = attackerRetreated
                    ? SpaceCombatResult.SideOutcome.Withdrawn
                    : SpaceCombatResult.SideOutcome.Active,
                DefenderOutcome = attackerRetreated
                    ? SpaceCombatResult.SideOutcome.Active
                    : SpaceCombatResult.SideOutcome.Withdrawn,
                Tick = _game.CurrentTick,
            };

            result.AttackingUnits.AddRange(
                CaptureCombatUnits(attackerFleets, planet, decision.AttackerOwnerInstanceID)
            );
            result.DefendingUnits.AddRange(
                CaptureCombatUnits(defenderFleets, planet, decision.DefenderOwnerInstanceID)
            );

            return result;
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
        /// Resolves an entire fleet encounter through the shared automatic tactical resolver.
        /// </summary>
        /// <param name="decision">Encounter context to resolve.</param>
        /// <param name="airborne">Squadrons continuing an interactive battle.</param>
        /// <returns>The result for the encounter.</returns>
        internal List<GameResult> ResolveAutomaticFleetEncounter(
            SpaceCombatDecision decision,
            ISet<Starfighter> airborne = null
        )
        {
            List<GameResult> results = new List<GameResult>();
            List<Fleet> attackerFleets = _queries.GetFleets(decision.AttackerFleetInstanceIDs);
            List<Fleet> defenderFleets = _queries.GetFleets(decision.DefenderFleetInstanceIDs);
            SpaceCombatResult combatResult = null;

            try
            {
                if (_queries.AreForcesContestingPlanet(decision, airborne))
                    combatResult = ResolveCombat(
                        decision,
                        attackerFleets,
                        defenderFleets,
                        airborne
                    );
            }
            finally
            {
                ClearCombatFlags(decision);
            }

            UpdateCombatEncounterResultOutcomes(combatResult, decision);

            if (combatResult != null)
            {
                results.Add(combatResult);
                results.AddRange(
                    combatResult.Events.Where(resultEvent =>
                        resultEvent is GameObjectDestroyedResult or BlockadeChangedResult
                    )
                );
            }

            return results;
        }

        /// <summary>
        /// Updates encounter outcomes from each fleet's final runtime state.
        /// </summary>
        /// <param name="result">The encounter result to update.</param>
        /// <param name="decision">The combat decision identifying both sides.</param>
        private void UpdateCombatEncounterResultOutcomes(
            SpaceCombatResult result,
            SpaceCombatDecision decision
        )
        {
            if (result == null)
                return;

            List<Fleet> attackerFleets = _queries.GetFleets(decision.AttackerFleetInstanceIDs);
            List<Fleet> defenderFleets = _queries.GetFleets(decision.DefenderFleetInstanceIDs);
            List<Starfighter> attackerFighters = GetLiveFighters(result.AttackingUnits);
            List<Starfighter> defenderFighters = GetLiveFighters(result.DefendingUnits);
            (result.AttackerOutcome, result.AttackerRetreatPlanetInstanceID) = GetCombatSideOutcome(
                attackerFleets,
                attackerFighters,
                result.AttackerOwnerInstanceID,
                result.Planet,
                result.AttackerOutcome
            );
            (result.DefenderOutcome, result.DefenderRetreatPlanetInstanceID) = GetCombatSideOutcome(
                defenderFleets,
                defenderFighters,
                result.DefenderOwnerInstanceID,
                result.Planet,
                result.DefenderOutcome
            );
            UpdateCombatEncounterWinner(result);
        }

        /// <summary>
        /// Resolves surviving fighter participants from detached combat snapshots.
        /// </summary>
        /// <param name="snapshots">The combat-side unit snapshots.</param>
        /// <returns>The participating fighters that remain in the live game.</returns>
        private List<Starfighter> GetLiveFighters(IEnumerable<CombatUnitSnapshot> snapshots)
        {
            return (snapshots ?? Enumerable.Empty<CombatUnitSnapshot>())
                .Select(snapshot => snapshot?.Unit?.GetInstanceID())
                .Where(instanceId => !string.IsNullOrEmpty(instanceId))
                .Select(instanceId => _game.GetSceneNodeByInstanceID<Starfighter>(instanceId))
                .Where(fighter => fighter != null)
                .Distinct()
                .ToList();
        }

        /// <summary>
        /// Aligns the encounter winner with the sides that remain active after resolution.
        /// </summary>
        /// <param name="result">The encounter result to update.</param>
        private static void UpdateCombatEncounterWinner(SpaceCombatResult result)
        {
            bool attackerActive = result.AttackerOutcome == SpaceCombatResult.SideOutcome.Active;
            bool defenderActive = result.DefenderOutcome == SpaceCombatResult.SideOutcome.Active;
            if (attackerActive == defenderActive)
                return;

            result.Winner = attackerActive
                ? SpaceCombatResult.BattleOutcome.Attacker
                : SpaceCombatResult.BattleOutcome.Defender;
        }

        /// <summary>
        /// Resolves a combat side's final outcome and retreat destination from its live units.
        /// </summary>
        /// <param name="fleets">The participating fleets.</param>
        /// <param name="fighters">The surviving participating fighter squadrons.</param>
        /// <param name="ownerInstanceId">The participating owner's identifier.</param>
        /// <param name="battlePlanet">The encounter location.</param>
        /// <param name="resolvedOutcome">The outcome recorded by the tactical resolver.</param>
        /// <returns>The outcome and the first retreat planet identifier when known.</returns>
        private static (
            SpaceCombatResult.SideOutcome Outcome,
            string RetreatPlanetInstanceID
        ) GetCombatSideOutcome(
            IReadOnlyList<Fleet> fleets,
            IReadOnlyList<Starfighter> fighters,
            string ownerInstanceId,
            Planet battlePlanet,
            SpaceCombatResult.SideOutcome resolvedOutcome
        )
        {
            if (resolvedOutcome == SpaceCombatResult.SideOutcome.Destroyed)
                return (SpaceCombatResult.SideOutcome.Destroyed, null);

            if (SpaceCombatQueries.HasActiveSpaceUnits(fleets, battlePlanet, ownerInstanceId))
                return (SpaceCombatResult.SideOutcome.Active, null);

            bool inTransit = false;
            bool hasPlanet = false;
            Planet retreatPlanet = null;
            foreach (IMovable participant in fleets.Concat<IMovable>(fighters))
            {
                inTransit |= participant.Movement != null;
                Planet planet = participant.GetParentOfType<Planet>();
                hasPlanet |= planet != null;
                if (planet != battlePlanet)
                    retreatPlanet ??= planet;

                if (retreatPlanet != null && (battlePlanet != null || inTransit))
                    return (SpaceCombatResult.SideOutcome.Withdrawn, retreatPlanet.InstanceID);
            }

            if (inTransit)
                return (SpaceCombatResult.SideOutcome.Withdrawn, null);
            return (
                hasPlanet
                    ? SpaceCombatResult.SideOutcome.Active
                    : SpaceCombatResult.SideOutcome.Destroyed,
                null
            );
        }

        /// <summary>
        /// Clears combat state from fleets that remain after an encounter.
        /// </summary>
        /// <param name="decision">Encounter identifying the affected fleets.</param>
        private void ClearCombatFlags(SpaceCombatDecision decision)
        {
            foreach (
                Fleet fleet in _queries
                    .GetFleets(decision.AttackerFleetInstanceIDs)
                    .Concat(_queries.GetFleets(decision.DefenderFleetInstanceIDs))
            )
            {
                fleet.SetCombatState(false);
            }
        }

        /// <summary>
        /// Resolves one complete space-combat encounter and applies it to the game state.
        /// </summary>
        /// <param name="decision">The combat decision identifying both sides.</param>
        /// <param name="attackerFleets">Attacking fleets.</param>
        /// <param name="defenderFleets">Defending fleets.</param>
        /// <param name="airborne">Squadrons continuing an interactive battle.</param>
        /// <returns>The applied combat result, or null when the encounter is no longer valid.</returns>
        private SpaceCombatResult ResolveCombat(
            SpaceCombatDecision decision,
            IReadOnlyList<Fleet> attackerFleets,
            IReadOnlyList<Fleet> defenderFleets,
            ISet<Starfighter> airborne
        )
        {
            Planet planet = _queries.ResolveCombatPlanet(decision);
            if (planet == null)
            {
                GameLogger.Warning("ResolveCombat: the combat planet no longer exists.");
                return null;
            }

            SpaceCombatResult result = ResolveSpace(
                attackerFleets,
                defenderFleets,
                decision.AttackerOwnerInstanceID,
                decision.DefenderOwnerInstanceID,
                planet,
                _game.CurrentTick,
                out SpaceCombatWithdrawalPlan attackerWithdrawalPlan,
                out SpaceCombatWithdrawalPlan defenderWithdrawalPlan,
                airborne
            );
            result.Events = ApplyCombatResult(
                result,
                attackerFleets,
                defenderFleets,
                attackerWithdrawalPlan,
                defenderWithdrawalPlan,
                airborne
            );

            GameLogger.Log(
                $"Combat at {planet.GetDisplayName()}: "
                    + $"{decision.AttackerOwnerInstanceID} vs "
                    + $"{decision.DefenderOwnerInstanceID} - "
                    + $"Winner: {result.Winner}"
            );

            return result;
        }

        /// <summary>
        /// Commits the campaign losses for tactical departures with no strategic destination.
        /// </summary>
        /// <param name="result">The result whose departures must match the reserved routes.</param>
        /// <param name="attackerPlan">The surviving attacking withdrawal routes.</param>
        /// <param name="defenderPlan">The surviving defending withdrawal routes.</param>
        /// <param name="events">The committed combat events receiving these losses.</param>
        /// <returns>True when at least one destroyed ship can leave an empty fleet behind.</returns>
        private bool ApplyUnreservedTacticalWithdrawalLosses(
            SpaceCombatResult result,
            SpaceCombatWithdrawalPlan attackerPlan,
            SpaceCombatWithdrawalPlan defenderPlan,
            List<GameResult> events
        )
        {
            HashSet<ISceneNode> unreserved = result
                .WithdrawnUnits.Where(unit =>
                    !attackerPlan.Contains(unit) && !defenderPlan.Contains(unit)
                )
                .ToHashSet();
            if (unreserved.Count == 0)
                return false;

            result.WithdrawnUnits.RemoveAll(unreserved.Contains);
            HashSet<string> unreservedIDs = unreserved.Select(unit => unit.InstanceID).ToHashSet();
            result.WithdrawnUnitInstanceIDs.RemoveAll(unreservedIDs.Contains);
            List<FighterLossResult> fighters = unreserved
                .OfType<Starfighter>()
                .Where(fighter => fighter.CurrentSquadronSize > 0)
                .Select(fighter =>
                    SpaceCombatWithdrawalResolver.RecordDestroyedFighter(result, fighter)
                )
                .ToList();
            if (fighters.Count != 0)
                events.AddRange(ApplyFighterSquadronLosses(fighters, result.Planet));
            List<ShipDamageResult> ships = unreserved
                .OfType<CapitalShip>()
                .Where(ship => ship.CurrentHullStrength > 0)
                .Select(ship => SpaceCombatWithdrawalResolver.RecordDestroyedShip(result, ship))
                .ToList();
            if (ships.Count != 0)
                events.AddRange(ApplyShipDamage(ships, result.Planet, useCurrentHull: true));
            return ships.Count != 0;
        }

        /// <summary>
        /// Moves withdrawn fighters to their reserved destinations after losses are applied.
        /// </summary>
        /// <param name="result">The encounter result receiving any failed departures.</param>
        /// <param name="plan">The reserved withdrawal plan.</param>
        /// <param name="events">The committed combat events.</param>
        private void CompleteFighterWithdrawal(
            SpaceCombatResult result,
            SpaceCombatWithdrawalPlan plan,
            List<GameResult> events
        )
        {
            List<FighterLossResult> failed = null;
            foreach (
                KeyValuePair<Starfighter, ContainerNode> assignment in plan.FighterDestinations
            )
            {
                if (!_movement.TryRequestMove(assignment.Key, assignment.Value))
                    (failed ??= new()).Add(
                        SpaceCombatWithdrawalResolver.RecordDestroyedFighter(result, assignment.Key)
                    );
            }
            if (failed != null)
            {
                foreach (FighterLossResult loss in failed)
                {
                    plan.RemoveFighterDestination(loss.Fighter);
                    result.WithdrawnUnits.Remove(loss.Fighter);
                    result.WithdrawnUnitInstanceIDs.Remove(loss.Fighter.InstanceID);
                }
                events.AddRange(ApplyFighterSquadronLosses(failed, result.Planet));
            }

            _movement.ApplyStarfighterCarrierAssignments(plan.FighterRecoveryAssignments);
        }

        /// <summary>
        /// Moves withdrawing fleets to their reserved planets.
        /// </summary>
        /// <param name="plan">The reserved withdrawal plan.</param>
        /// <param name="results">The combat event collection receiving blockade transitions.</param>
        private void CompleteFleetWithdrawal(
            SpaceCombatWithdrawalPlan plan,
            ICollection<GameResult> results
        )
        {
            foreach (KeyValuePair<Fleet, Planet> assignment in plan.FleetDestinations)
            {
                Fleet fleet = assignment.Key;
                List<CapitalShip> escapingShips = fleet
                    .GetChildren<CapitalShip>()
                    .Where(ship => plan.Contains(ship))
                    .ToList();
                if (escapingShips.Count != fleet.GetChildren<CapitalShip>().Count)
                    fleet =
                        new FleetCommands(_game).CreateFleet(
                            escapingShips,
                            fleet.GetOwnerInstanceID()
                        )
                        ?? throw new InvalidOperationException(
                            "The withdrawing ships could not form a fleet."
                        );
                Planet originalPlanet = fleet.GetParentOfType<Planet>();
                if (
                    !_movement.TryRequestMoveWithImmediateBlockadeResults(
                        fleet,
                        assignment.Value,
                        results
                    )
                )
                    continue;

                if (
                    (
                        fleet.Order?.OrderType == FleetOrderType.Attack
                        || fleet.Order?.OrderType == FleetOrderType.Engage
                    )
                    && fleet.Order.TargetPlanetId == originalPlanet?.InstanceID
                )
                    fleet.Order = null;
            }
        }

        /// <summary>
        /// Resolves one battle with the headless tactical auto-resolver.
        /// </summary>
        /// <param name="attackerFleets">The attacking fleets.</param>
        /// <param name="defenderFleets">The defending fleets.</param>
        /// <param name="attackerOwnerInstanceId">The attacking owner identifier.</param>
        /// <param name="defenderOwnerInstanceId">The defending owner identifier.</param>
        /// <param name="planet">Planet where combat occurs.</param>
        /// <param name="tick">Current game tick (recorded on the result).</param>
        /// <param name="attackerWithdrawalPlan">Receives the attacking side's reserved withdrawal.</param>
        /// <param name="defenderWithdrawalPlan">Receives the defending side's reserved withdrawal.</param>
        /// <param name="airborne">Squadrons continuing an interactive battle.</param>
        /// <returns>The combat result with winner, per-ship damage, and fighter losses.</returns>
        private SpaceCombatResult ResolveSpace(
            IReadOnlyList<Fleet> attackerFleets,
            IReadOnlyList<Fleet> defenderFleets,
            string attackerOwnerInstanceId,
            string defenderOwnerInstanceId,
            Planet planet,
            int tick,
            out SpaceCombatWithdrawalPlan attackerWithdrawalPlan,
            out SpaceCombatWithdrawalPlan defenderWithdrawalPlan,
            ISet<Starfighter> airborne
        )
        {
            List<CapitalShip> attackerShips = attackerFleets
                .SelectMany(SpaceCombatQueries.GetActiveCapitalShips)
                .Distinct()
                .ToList();
            List<CapitalShip> defenderShips = defenderFleets
                .SelectMany(SpaceCombatQueries.GetActiveCapitalShips)
                .Distinct()
                .ToList();
            List<Starfighter> attackerPlanetaryFighters = SpaceCombatQueries
                .GetActivePlanetStarfighters(planet, attackerOwnerInstanceId)
                .ToList();
            List<Starfighter> defenderPlanetaryFighters = SpaceCombatQueries
                .GetActivePlanetStarfighters(planet, defenderOwnerInstanceId)
                .ToList();
            if (airborne != null)
            {
                attackerPlanetaryFighters.AddRange(
                    airborne.Where(fighter => fighter.OwnerInstanceID == attackerOwnerInstanceId)
                );
                defenderPlanetaryFighters.AddRange(
                    airborne.Where(fighter => fighter.OwnerInstanceID == defenderOwnerInstanceId)
                );
            }
            List<Starfighter> attackerFighters = attackerShips
                .SelectMany(ship => ship.GetChildren<Starfighter>())
                .Concat(attackerPlanetaryFighters)
                .Where(SpaceCombatQueries.IsActiveStarfighter)
                .Distinct()
                .ToList();
            List<Starfighter> defenderFighters = defenderShips
                .SelectMany(ship => ship.GetChildren<Starfighter>())
                .Concat(defenderPlanetaryFighters)
                .Where(SpaceCombatQueries.IsActiveStarfighter)
                .Distinct()
                .ToList();
            bool attackerCanWithdraw = _withdrawalResolver.CanAutomaticallyWithdraw(
                attackerFleets,
                planet,
                attackerOwnerInstanceId,
                airborne == null ? null : attackerFighters
            );
            bool defenderCanWithdraw = _withdrawalResolver.CanAutomaticallyWithdraw(
                defenderFleets,
                planet,
                defenderOwnerInstanceId,
                airborne == null ? null : defenderFighters
            );
            (Officer Admiral, Officer Commander) attackerCommandOfficers = GetCommandOfficers(
                attackerFleets,
                planet,
                attackerOwnerInstanceId
            );
            (Officer Admiral, Officer Commander) defenderCommandOfficers = GetCommandOfficers(
                defenderFleets,
                planet,
                defenderOwnerInstanceId
            );
            SpaceCombatCommandModifiers attackerCommand = CreateCommandModifiers(
                attackerCommandOfficers
            );
            SpaceCombatCommandModifiers defenderCommand = CreateCommandModifiers(
                defenderCommandOfficers
            );
            SpaceCombatResult result = _autoResolver.Resolve(
                attackerShips,
                attackerFighters,
                defenderShips,
                defenderFighters,
                attackerCanWithdraw,
                defenderCanWithdraw,
                attackerCommand,
                defenderCommand,
                attackerShips
                    .Concat(defenderShips)
                    .Where(ship => SpaceCombatQueries.IsPlanetDestroyerShielded(ship, planet))
                    .ToList(),
                attackerHasInitiative: _game
                    .GetFactions()
                    .FindIndex(faction => faction.InstanceID == attackerOwnerInstanceId)
                    > _game
                        .GetFactions()
                        .FindIndex(faction => faction.InstanceID == defenderOwnerInstanceId),
                attackerUsesRetreatThreshold: ShouldUseRetreatThreshold(
                    attackerOwnerInstanceId,
                    defenderOwnerInstanceId
                ),
                defenderUsesRetreatThreshold: ShouldUseRetreatThreshold(
                    defenderOwnerInstanceId,
                    attackerOwnerInstanceId
                ),
                airborneFighters: airborne
            );
            IncludeCommandOfficers(result.AttackingUnits, attackerCommandOfficers);
            IncludeCommandOfficers(result.DefendingUnits, defenderCommandOfficers);
            result.AttackerFleet = SpaceCombatQueries.GetRepresentativeFleet(attackerFleets);
            result.DefenderFleet = SpaceCombatQueries.GetRepresentativeFleet(defenderFleets);
            result.AttackerOwnerInstanceID = attackerOwnerInstanceId;
            result.DefenderOwnerInstanceID = defenderOwnerInstanceId;
            result.Planet = planet;
            result.PlanetOwnerInstanceID = planet.OwnerInstanceID;
            result.Tick = tick;
            HashSet<ISceneNode> tacticallyWithdrawnUnits = result.WithdrawnUnits.ToHashSet();
            attackerWithdrawalPlan =
                result.AttackerOutcome == SpaceCombatResult.SideOutcome.Withdrawn
                    ? _withdrawalResolver.ResolveAutomaticWithdrawal(
                        result,
                        attackerFleets,
                        attackerOwnerInstanceId,
                        attackerRetreated: true,
                        planet,
                        tacticallyWithdrawnUnits,
                        airborne == null ? null : attackerFighters
                    )
                    : new SpaceCombatWithdrawalPlan();
            defenderWithdrawalPlan =
                result.DefenderOutcome == SpaceCombatResult.SideOutcome.Withdrawn
                    ? _withdrawalResolver.ResolveAutomaticWithdrawal(
                        result,
                        defenderFleets,
                        defenderOwnerInstanceId,
                        attackerRetreated: false,
                        planet,
                        tacticallyWithdrawnUnits,
                        airborne == null ? null : defenderFighters
                    )
                    : new SpaceCombatWithdrawalPlan();
            return result;
        }

        /// <summary>
        /// Determines whether relative combat strength may trigger a participant's retreat.
        /// </summary>
        /// <param name="ownerInstanceID">The participant's faction.</param>
        /// <param name="opponentInstanceID">The opposing faction.</param>
        /// <returns>False for a human facing AI; true otherwise.</returns>
        private bool ShouldUseRetreatThreshold(string ownerInstanceID, string opponentInstanceID)
        {
            return !(
                _game.GetFactionPlayer(ownerInstanceID)?.ControllerType
                    == PlayerControllerType.Human
                && _game.GetFactionPlayer(opponentInstanceID)?.ControllerType
                    != PlayerControllerType.Human
            );
        }

        /// <summary>
        /// Selects the tactical command officers for one side of a space battle.
        /// The best Leadership-rated fleet Admiral commands capital ships; the best Combat-rated
        /// Commander across the system and participating fleets commands starfighters.
        /// </summary>
        /// <param name="fleets">The side's participating fleets in encounter order.</param>
        /// <param name="planet">The system where combat occurs.</param>
        /// <param name="ownerInstanceId">The side's faction instance identifier.</param>
        /// <returns>The selected officers' effective ratings.</returns>
        internal static SpaceCombatCommandModifiers GetCommandModifiers(
            IReadOnlyList<Fleet> fleets,
            Planet planet,
            string ownerInstanceId
        )
        {
            return CreateCommandModifiers(GetCommandOfficers(fleets, planet, ownerInstanceId));
        }

        /// <summary>
        /// Selects the ranking officers who command one side of a space battle.
        /// </summary>
        /// <param name="fleets">The side's participating fleets in encounter order.</param>
        /// <param name="planet">The system where combat occurs.</param>
        /// <param name="ownerInstanceId">The side's faction instance identifier.</param>
        /// <returns>The selected Admiral and Commander.</returns>
        internal static (Officer Admiral, Officer Commander) GetCommandOfficers(
            IReadOnlyList<Fleet> fleets,
            Planet planet,
            string ownerInstanceId
        )
        {
            List<Officer> fleetOfficers = (fleets ?? Array.Empty<Fleet>())
                .SelectMany(SpaceCombatQueries.GetActiveCapitalShips)
                .SelectMany(ship => ship.GetChildren<Officer>())
                .ToList();
            return GetCommandOfficers(fleetOfficers, planet, ownerInstanceId);
        }

        /// <summary>
        /// Computes command ratings from officers aboard a projected departing force.
        /// </summary>
        /// <param name="officers">The officers who will be aboard after transfers.</param>
        /// <param name="ownerInstanceId">The controlling faction.</param>
        /// <returns>The selected officers' effective ratings.</returns>
        internal static SpaceCombatCommandModifiers GetDepartingCommandModifiers(
            IReadOnlyList<Officer> officers,
            string ownerInstanceId
        ) => CreateCommandModifiers(GetCommandOfficers(officers, null, ownerInstanceId));

        /// <summary>
        /// Selects command officers from the supplied fleet and planet personnel.
        /// </summary>
        /// <param name="fleetOfficers">The fleet's officer candidates in ship order.</param>
        /// <param name="planet">The encounter planet, if its officers are eligible.</param>
        /// <param name="ownerInstanceId">The controlling faction.</param>
        /// <returns>The selected Admiral and Commander.</returns>
        private static (Officer Admiral, Officer Commander) GetCommandOfficers(
            IReadOnlyList<Officer> fleetOfficers,
            Planet planet,
            string ownerInstanceId
        )
        {
            Officer admiral = SelectBestCommandOfficer(
                fleetOfficers,
                OfficerRank.Admiral,
                SkillRating.Leadership,
                ownerInstanceId
            );

            IEnumerable<Officer> commanderCandidates = (
                planet?.GetAllOfficers() ?? new List<Officer>()
            ).Concat(fleetOfficers);
            Officer commander = SelectBestCommandOfficer(
                commanderCandidates,
                OfficerRank.Commander,
                SkillRating.Combat,
                ownerInstanceId
            );
            return (admiral, commander);
        }

        /// <summary>
        /// Converts selected command officers to the ratings consumed by tactical resolution.
        /// </summary>
        /// <param name="officers">The selected Admiral and Commander.</param>
        /// <returns>The tactical command modifiers.</returns>
        private static SpaceCombatCommandModifiers CreateCommandModifiers(
            (Officer Admiral, Officer Commander) officers
        )
        {
            return new SpaceCombatCommandModifiers(
                officers.Admiral?.GetEffectiveRating(SkillRating.Leadership) ?? 0,
                officers.Commander?.GetParent() is CapitalShip
                    ? officers.Commander.GetEffectiveRating(SkillRating.Combat)
                    : 0,
                officers.Admiral?.GetParent() as CapitalShip,
                officers.Commander?.GetParent() as CapitalShip
            );
        }

        /// <summary>
        /// Adds selected command officers that are not already carried by a reported fleet.
        /// </summary>
        /// <param name="units">The side's detached combat snapshots.</param>
        /// <param name="officers">The selected Admiral and Commander.</param>
        private static void IncludeCommandOfficers(
            ICollection<CombatUnitSnapshot> units,
            (Officer Admiral, Officer Commander) officers
        )
        {
            HashSet<string> includedIds = units
                .Where(unit => unit?.Unit != null)
                .Select(unit => unit.Unit.GetInstanceID())
                .Where(instanceId => !string.IsNullOrEmpty(instanceId))
                .ToHashSet(StringComparer.Ordinal);
            foreach (Officer officer in new[] { officers.Admiral, officers.Commander })
            {
                if (officer == null || !includedIds.Add(officer.GetInstanceID()))
                    continue;

                units.Add(new CombatUnitSnapshot(officer));
            }
        }

        /// <summary>
        /// Returns the first eligible officer with the highest requested effective rating.
        /// </summary>
        /// <param name="officers">The stable-order candidates to inspect.</param>
        /// <param name="rank">The required command rank.</param>
        /// <param name="rating">The rating used to compare eligible officers.</param>
        /// <param name="ownerInstanceId">The required faction instance identifier.</param>
        /// <returns>The selected officer, or null when no candidate is eligible.</returns>
        private static Officer SelectBestCommandOfficer(
            IEnumerable<Officer> officers,
            OfficerRank rank,
            SkillRating rating,
            string ownerInstanceId
        )
        {
            Officer selected = null;
            int selectedRating = int.MinValue;
            foreach (Officer candidate in officers ?? Enumerable.Empty<Officer>())
            {
                if (
                    candidate == null
                    || candidate.CurrentRank != rank
                    || candidate.GetOwnerInstanceID() != ownerInstanceId
                    || candidate.IsKilled
                    || candidate.IsCaptured
                    || candidate.IsRetired
                    || candidate.Movement != null
                    || candidate.IsOnMission()
                )
                    continue;

                int candidateRating = candidate.GetEffectiveRating(rating);
                if (candidateRating <= selectedRating)
                    continue;

                selected = candidate;
                selectedRating = candidateRating;
            }
            return selected;
        }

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
            List<CombatUnitSnapshot> attackingUnits = CaptureCombatUnits(
                roster.Attacker.Fleets,
                roster.Planet,
                roster.Attacker.OwnerID,
                battleCopies
            );
            List<CombatUnitSnapshot> defendingUnits = CaptureCombatUnits(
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

        /// <summary>
        /// Captures the current units on one side of a combat encounter without resolving damage.
        /// </summary>
        /// <param name="fleets">The participating fleets.</param>
        /// <param name="planet">The combat planet.</param>
        /// <param name="ownerInstanceId">The owner of planetary starfighters to include.</param>
        /// <param name="battleCopies">Detached participants already owned by the tactical battle.</param>
        /// <returns>The detached unit snapshots for the force.</returns>
        private static List<CombatUnitSnapshot> CaptureCombatUnits(
            IReadOnlyList<Fleet> fleets,
            Planet planet,
            string ownerInstanceId,
            IReadOnlyDictionary<string, ISceneNode> battleCopies = null
        )
        {
            List<CapitalShip> ships = (fleets ?? Array.Empty<Fleet>())
                .SelectMany(SpaceCombatQueries.GetActiveCapitalShips)
                .Distinct()
                .ToList();
            List<Starfighter> fighters = ships
                .SelectMany(ship => ship.GetChildren<Starfighter>())
                .Concat(SpaceCombatQueries.GetActivePlanetStarfighters(planet, ownerInstanceId))
                .Where(SpaceCombatQueries.IsActiveStarfighter)
                .Distinct()
                .ToList();
            List<CombatUnitSnapshot> units = ships
                .SelectMany(ship =>
                    new[] { ship }
                        .Cast<ISceneNode>()
                        .Concat(ship.GetChildren<ISceneNode>(recursive: true))
                )
                .Concat(fighters)
                .Where(unit => unit != null)
                .Distinct()
                .Select(unit => new CombatUnitSnapshot(
                    unit,
                    unit.InstanceID == null
                        ? null
                        : battleCopies?.GetValueOrDefault(unit.InstanceID)
                ))
                .ToList();
            IEnumerable<ISceneNode> damagedUnits = ships
                .Where(ShipRecoveryRules.HasRepairableDamage)
                .Cast<ISceneNode>()
                .Concat(
                    fighters
                        .Where(fighter => fighter.CurrentSquadronSize < fighter.MaxSquadronSize)
                        .Cast<ISceneNode>()
                );
            CombatUnitSnapshot.RecordOutcomes(units, damagedUnits, Enumerable.Empty<ISceneNode>());
            return units;
        }

        /// <summary>
        /// Applies a space combat result to the game world: updates hull strength, removes
        /// destroyed ships and depleted fighter squadrons, cleans up empty fleets.
        /// </summary>
        /// <param name="result">The combat result to apply.</param>
        /// <param name="attackerFleets">The attacking fleets to clean up.</param>
        /// <param name="defenderFleets">The defending fleets to clean up.</param>
        /// <param name="attackerWithdrawalPlan">The attacking side's reserved withdrawal.</param>
        /// <param name="defenderWithdrawalPlan">The defending side's reserved withdrawal.</param>
        /// <param name="airborne">Squadrons continuing an interactive battle.</param>
        /// <returns>Events generated from ship damage and destruction.</returns>
        private List<GameResult> ApplyCombatResult(
            SpaceCombatResult result,
            IReadOnlyList<Fleet> attackerFleets,
            IReadOnlyList<Fleet> defenderFleets,
            SpaceCombatWithdrawalPlan attackerWithdrawalPlan,
            SpaceCombatWithdrawalPlan defenderWithdrawalPlan,
            ISet<Starfighter> airborne = null
        )
        {
            bool wasBlockaded = BlockadeQueries.IsBlockaded(_game, result.Planet);
            List<GameResult> events = ApplyFighterResults(result);
            CompleteFighterWithdrawal(result, attackerWithdrawalPlan, events);
            CompleteFighterWithdrawal(result, defenderWithdrawalPlan, events);
            if (airborne is { Count: > 0 })
            {
                HashSet<Starfighter> displaced = airborne.ToHashSet();
                displaced.UnionWith(
                    result
                        .ShipDamage.Where(damage => damage.Ship != null && damage.HullAfter <= 0)
                        .SelectMany(damage => damage.Ship.GetChildren<Starfighter>())
                );
                RecoverAirborneFighters(
                    result,
                    displaced,
                    attackerFleets,
                    defenderFleets,
                    attackerWithdrawalPlan,
                    defenderWithdrawalPlan,
                    events
                );
            }
            else
                events.AddRange(
                    RecoverFightersFromDestroyedCarriers(result, attackerFleets, defenderFleets)
                );
            events.AddRange(ApplyShipResults(result, attackerFleets, defenderFleets));
            return CompleteCombatResult(
                result,
                attackerWithdrawalPlan,
                defenderWithdrawalPlan,
                wasBlockaded,
                events
            );
        }

        /// <summary>
        /// Commits fighter counts and final carrier assignments before departure destinations are applied.
        /// </summary>
        /// <param name="result">The combat result containing fighter losses and recovery assignments.</param>
        /// <param name="recoveryMoves">The landings already validated for a network outcome.</param>
        /// <returns>The fighter destruction and placement results.</returns>
        private List<GameResult> ApplyFighterResults(
            SpaceCombatResult result,
            IReadOnlyList<(ISceneNode Node, ContainerNode Parent)> recoveryMoves = null
        )
        {
            recoveryMoves ??= PlanFighterRecovery(result, result.Planet);
            List<GameResult> events = ApplyFighterSquadronLosses(
                result.FighterLosses,
                result.Planet
            );
            events.AddRange(_movement.RecoverStarfighters(recoveryMoves));
            return events;
        }

        /// <summary>
        /// Validates all fighter landings before either losses or parent changes are committed.
        /// </summary>
        /// <param name="result">The pending battle result.</param>
        /// <param name="planet">The campaign planet holding the battle.</param>
        /// <returns>The ordered parent changes.</returns>
        private IReadOnlyList<(ISceneNode Node, ContainerNode Parent)> PlanFighterRecovery(
            SpaceCombatResult result,
            Planet planet
        ) =>
            StarfighterRecoveryPlanner.Plan(
                planet,
                result
                    .FighterRecovery.Where(recovery =>
                        planet == null
                        || recovery?.Fighter == null
                        || recovery.Carrier != null
                        || !MovementRules.HasStarfighterOwnerConflict(
                            recovery.Fighter,
                            planet,
                            planet
                        )
                    )
                    .ToList(),
                result.FighterLosses,
                result.ShipDamage
            );

        /// <summary>
        /// Commits capital-ship hull and component state and removes fleets left without survivors.
        /// </summary>
        /// <param name="result">The combat result containing final ship damage.</param>
        /// <param name="attackerFleets">The attacking fleets to clean up.</param>
        /// <param name="defenderFleets">The defending fleets to clean up.</param>
        /// <returns>The ship damage and destruction events.</returns>
        private List<GameResult> ApplyShipResults(
            SpaceCombatResult result,
            IReadOnlyList<Fleet> attackerFleets,
            IReadOnlyList<Fleet> defenderFleets
        )
        {
            List<GameResult> events = ApplyShipDamage(result.ShipDamage, result.Planet);
            RemoveEmptyFleets(attackerFleets, defenderFleets);
            return events;
        }

        /// <summary>
        /// Applies fleet departures and blockade transitions, then records destroyed-unit outcomes.
        /// </summary>
        /// <param name="result">The combat result receiving final unit outcomes.</param>
        /// <param name="attackerWithdrawalPlan">The attacking side's reserved withdrawal.</param>
        /// <param name="defenderWithdrawalPlan">The defending side's reserved withdrawal.</param>
        /// <param name="wasBlockaded">Whether the combat planet was blockaded before unit results were committed.</param>
        /// <param name="events">The committed unit events receiving departure and blockade events.</param>
        /// <returns>The complete combat event collection.</returns>
        private List<GameResult> CompleteCombatResult(
            SpaceCombatResult result,
            SpaceCombatWithdrawalPlan attackerWithdrawalPlan,
            SpaceCombatWithdrawalPlan defenderWithdrawalPlan,
            bool wasBlockaded,
            List<GameResult> events
        )
        {
            BlockadeChangedResult blockade = _blockadeTransitionResolver.Resolve(
                result.Planet,
                wasBlockaded
            );
            if (blockade != null)
                events.Add(blockade);
            CompleteFleetWithdrawal(attackerWithdrawalPlan, events);
            CompleteFleetWithdrawal(defenderWithdrawalPlan, events);

            List<ISceneNode> destroyedUnits = events
                .OfType<GameObjectDestroyedResult>()
                .Select(destruction => destruction.DestroyedObject)
                .OfType<ISceneNode>()
                .ToList();
            IEnumerable<CapitalShip> damagedComponents = result
                .ShipDamage.Where(damage => damage.ComponentDamage is { Length: > 0 })
                .Select(damage => damage.Ship);
            CombatUnitSnapshot.RecordOutcomes(
                result.AttackingUnits,
                damagedComponents,
                destroyedUnits
            );
            CombatUnitSnapshot.RecordOutcomes(
                result.DefendingUnits,
                damagedComponents,
                destroyedUnits
            );
            return events;
        }

        /// <summary>
        /// Moves surviving fighter squadrons away from carriers that combat destroyed before those
        /// carrier subtrees are removed. Surviving fleets supply berths first, then a victorious
        /// squadron can land on its own planet or evacuate to another friendly planet.
        /// </summary>
        /// <param name="result">The combat result whose losses identify destroyed carriers.</param>
        /// <param name="attackerFleets">The attacking fleets that participated.</param>
        /// <param name="defenderFleets">The defending fleets that participated.</param>
        /// <returns>Movement and destruction events produced while settling displaced squadrons.</returns>
        private List<GameResult> RecoverFightersFromDestroyedCarriers(
            SpaceCombatResult result,
            IReadOnlyList<Fleet> attackerFleets,
            IReadOnlyList<Fleet> defenderFleets
        )
        {
            HashSet<CapitalShip> destroyedCarriers = result
                .ShipDamage.Where(damage => damage?.Ship != null && damage.HullAfter <= 0)
                .Select(damage => damage.Ship)
                .ToHashSet();
            if (destroyedCarriers.Count == 0)
                return new List<GameResult>();

            List<GameResult> events = new List<GameResult>();
            List<FighterLossResult> unrecoverableLosses = new List<FighterLossResult>();
            RecoverFightersFromDestroyedCarriers(
                attackerFleets,
                destroyedCarriers,
                result.DefenderOutcome == SpaceCombatResult.SideOutcome.Active,
                result.AttackerOutcome == SpaceCombatResult.SideOutcome.Active
                    ? result.Planet
                    : null,
                unrecoverableLosses,
                events
            );
            RecoverFightersFromDestroyedCarriers(
                defenderFleets,
                destroyedCarriers,
                result.AttackerOutcome == SpaceCombatResult.SideOutcome.Active,
                result.DefenderOutcome == SpaceCombatResult.SideOutcome.Active
                    ? result.Planet
                    : null,
                unrecoverableLosses,
                events
            );
            foreach (FighterLossResult unrecoverableLoss in unrecoverableLosses)
            {
                FighterLossResult recordedLoss = result.FighterLosses.FirstOrDefault(loss =>
                    ReferenceEquals(loss.Fighter, unrecoverableLoss.Fighter)
                );
                if (recordedLoss == null)
                    result.FighterLosses.Add(unrecoverableLoss);
                else
                    recordedLoss.SquadsAfter = 0;
            }
            events.AddRange(ApplyFighterSquadronLosses(unrecoverableLosses, result.Planet));
            return events;
        }

        /// <summary>
        /// Recovers one side's surviving squadrons from destroyed carriers in stable fleet order.
        /// </summary>
        /// <param name="fleets">The side's participating fleets.</param>
        /// <param name="destroyedCarriers">The carriers that will be removed.</param>
        /// <param name="opposingForceRemains">Whether the opposing force still blocks departure.</param>
        /// <param name="battlePlanet">The local landing site for a side that remains active.</param>
        /// <param name="unrecoverableLosses">Receives squadrons that cannot leave their carrier.</param>
        /// <param name="events">Receives movement results from independent evacuation.</param>
        private void RecoverFightersFromDestroyedCarriers(
            IReadOnlyList<Fleet> fleets,
            ISet<CapitalShip> destroyedCarriers,
            bool opposingForceRemains,
            Planet battlePlanet,
            ICollection<FighterLossResult> unrecoverableLosses,
            ICollection<GameResult> events
        )
        {
            List<CapitalShip> participatingShips = (fleets ?? Array.Empty<Fleet>())
                .Where(fleet => fleet != null)
                .SelectMany(SpaceCombatQueries.GetActiveCapitalShips)
                .Distinct()
                .ToList();
            List<Starfighter> displacedFighters = participatingShips
                .Where(destroyedCarriers.Contains)
                .SelectMany(ship => ship.GetChildren<Starfighter>(includeDisabled: true))
                .Where(SpaceCombatQueries.IsActiveStarfighter)
                .Distinct()
                .OrderBy(fighter => fighter.GetOperationalHyperdrive() > 0 ? 1 : 0)
                .ToList();
            if (displacedFighters.Count == 0)
                return;

            List<CapitalShip> survivingCarriers = participatingShips
                .Where(ship => !destroyedCarriers.Contains(ship) && ship.StarfighterCapacity > 0)
                .ToList();
            Dictionary<Starfighter, CapitalShip> recoveryAssignments =
                SpaceCombatWithdrawalPlanner.GetRecoveryAssignments(
                    survivingCarriers,
                    displacedFighters,
                    displacedFighters.ToHashSet()
                );

            _movement.ApplyStarfighterCarrierAssignments(recoveryAssignments);
            List<FighterRecoveryResult> landings = new();
            foreach (Starfighter fighter in displacedFighters)
            {
                if (recoveryAssignments.ContainsKey(fighter))
                    continue;

                if (
                    !opposingForceRemains
                    && battlePlanet != null
                    && battlePlanet.GetOwnerInstanceID() == fighter.GetOwnerInstanceID()
                    && battlePlanet.CanAcceptChild(fighter)
                )
                {
                    landings.Add(new FighterRecoveryResult { Fighter = fighter });
                    continue;
                }

                if (
                    fighter.GetOperationalHyperdrive() > 0
                    && _movement.TryEvacuateToNearestFriendlyPlanet(
                        fighter,
                        events,
                        opposingBlockadeAtDeparture: opposingForceRemains
                    )
                )
                    continue;

                unrecoverableLosses.Add(
                    new FighterLossResult
                    {
                        Fighter = fighter,
                        SquadsBefore = fighter.CurrentSquadronSize,
                        SquadsAfter = 0,
                    }
                );
            }
            if (landings.Count > 0)
                foreach (GameResult result in _movement.RecoverStarfighters(battlePlanet, landings))
                    events.Add(result);
        }

        /// <summary>
        /// Removes fleet containers left without capital ships.
        /// </summary>
        /// <param name="attackerFleets">The attacking fleets to clean up.</param>
        /// <param name="defenderFleets">The defending fleets to clean up.</param>
        private void RemoveEmptyFleets(
            IReadOnlyList<Fleet> attackerFleets,
            IReadOnlyList<Fleet> defenderFleets
        )
        {
            foreach (
                Fleet fleet in attackerFleets
                    .Concat(defenderFleets)
                    .Where(fleet =>
                        fleet?.GetParent() != null && fleet.GetChildren<CapitalShip>().Count == 0
                    )
                    .ToList()
            )
            {
                RemoveFleetFromScene(fleet);
            }
        }

        /// <summary>
        /// Writes hull damage back to each ship and records destroyed ships for post-combat
        /// relocation reactions.
        /// </summary>
        /// <param name="damageResults">Ship damage entries produced by the battle.</param>
        /// <param name="planet">The planet where combat occurred.</param>
        /// <param name="useCurrentHull">Whether earlier damage has already been applied to these ships.</param>
        /// <returns>A GameObjectDamagedResult per damaged ship.</returns>
        private List<GameResult> ApplyShipDamage(
            IEnumerable<ShipDamageResult> damageResults,
            Planet planet,
            bool useCurrentHull = false
        )
        {
            List<GameResult> events = new List<GameResult>();
            HashSet<(string PlanetInstanceId, string OwnerInstanceId)> shipyardLocations = null;

            foreach (ShipDamageResult damage in damageResults)
            {
                CapitalShip ship = damage.Ship;
                if (ship == null)
                    continue;

                int hullBefore = useCurrentHull ? ship.CurrentHullStrength : damage.HullBefore;
                bool wasDamaged = ShipRecoveryRules.HasRepairableDamage(ship);
                if (damage.HullAfter > 0 && damage.ComponentDamage is { Length: > 0 } changes)
                {
                    var installed = ship.GetInstalledComponents()
                        .Where(part => !string.IsNullOrEmpty(part.ComponentID))
                        .ToDictionary(part => part.ComponentID, StringComparer.Ordinal);
                    List<ComponentDamageResult> changedHealth = null;
                    foreach (ComponentDamageResult change in changes)
                    {
                        ShipComponent part = installed[change.ComponentID];
                        if (change.CurrentHealth == (part.CurrentHealth ?? part.Health))
                            continue;
                        part.CurrentHealth =
                            change.CurrentHealth == part.Health ? null : change.CurrentHealth;
                        (changedHealth ??= new()).Add(change);
                    }
                    damage.ComponentDamage = changedHealth?.ToArray();
                }

                ship.CurrentHullStrength = damage.HullAfter;
                if (hullBefore > damage.HullAfter)
                    events.Add(
                        new GameObjectDamagedResult
                        {
                            GameObject = ship,
                            DamageValue = hullBefore - damage.HullAfter,
                            Tick = _game.CurrentTick,
                        }
                    );

                if (damage.HullAfter <= 0)
                {
                    foreach (
                        ISceneNode unit in ship.GetChildren<Regiment>(includeDisabled: true)
                            .Cast<ISceneNode>()
                            .Concat(ship.GetChildren<SpecialForces>(includeDisabled: true))
                    )
                    {
                        events.Add(CreateCombatDestructionResult(unit, planet, _game.CurrentTick));
                    }

                    _game.DeleteNode(ship);
                    events.Add(CreateCombatDestructionResult(ship, planet, _game.CurrentTick));
                    GameLogger.Log($"Ship destroyed: {ship.GetDisplayName()}");
                }
                else if (!wasDamaged && ShipRecoveryRules.HasRepairableDamage(ship))
                {
                    shipyardLocations ??= RecoveryLocationRules.BuildShipyardIndex(_game);
                    ship.ScheduleRepair(
                        _game.CurrentTick,
                        ShipRecoveryRules.GetRepairInterval(_game, ship, shipyardLocations)
                    );
                }
            }

            return events;
        }

        /// <summary>
        /// Writes squadron-size losses back to each squadron and detaches any that are wiped out.
        /// </summary>
        /// <param name="lossResults">Fighter loss entries produced by the battle.</param>
        /// <param name="planet">The planet where combat occurred.</param>
        /// <returns>Destruction results for eliminated squadrons.</returns>
        private List<GameResult> ApplyFighterSquadronLosses(
            List<FighterLossResult> lossResults,
            Planet planet
        )
        {
            List<GameResult> events = new List<GameResult>();
            bool needsReplacementSchedule = lossResults.Any(loss =>
                loss.Fighter is Starfighter fighter
                && !fighter.HasLosses()
                && loss.SquadsAfter > 0
                && loss.SquadsAfter < fighter.MaxSquadronSize
            );
            HashSet<(string PlanetInstanceId, string OwnerInstanceId)> shipyardLocations =
                needsReplacementSchedule
                    ? RecoveryLocationRules.BuildShipyardIndex(_game)
                    : new HashSet<(string PlanetInstanceId, string OwnerInstanceId)>();
            foreach (FighterLossResult loss in lossResults)
            {
                Starfighter fighter = loss.Fighter;
                if (fighter == null)
                    continue;

                bool hadLosses = fighter.HasLosses();
                fighter.CurrentSquadronSize = loss.SquadsAfter;

                if (loss.SquadsAfter <= 0)
                {
                    _game.DeleteNode(fighter);
                    events.Add(CreateCombatDestructionResult(fighter, planet, _game.CurrentTick));
                    GameLogger.Log($"Fighter squadron destroyed: {fighter.GetDisplayName()}");
                }
                else if (!hadLosses && fighter.HasLosses())
                {
                    fighter.ScheduleReplacement(
                        _game.CurrentTick,
                        FighterRecoveryRules.GetReplacementInterval(
                            _game,
                            fighter,
                            shipyardLocations
                        )
                    );
                }
            }

            return events;
        }

        /// <summary>
        /// Records a participant destruction and the military loss it contributes.
        /// </summary>
        /// <param name="unit">The battle participant being evaluated or updated.</param>
        /// <param name="planet">The campaign planet where the battle takes place.</param>
        /// <param name="tick">The campaign tick at which destruction takes effect.</param>
        /// <returns>The destruction result for publication with the completed battle.</returns>
        internal static GameObjectDestroyedResult CreateCombatDestructionResult(
            ISceneNode unit,
            Planet planet,
            int tick
        ) =>
            new()
            {
                DestroyedObject = unit,
                Context = planet,
                Reason = UnitDestructionReason.Combat,
                Tick = tick,
                CountsAsMilitaryLoss =
                    unit is CapitalShip or Starfighter
                    || unit
                        is Regiment
                        {
                            ManufacturingStatus: ManufacturingStatus.Complete,
                            Movement: null
                        },
            };

        /// <summary>
        /// Removes a fleet with no remaining capital ships from the scene graph.
        /// </summary>
        /// <param name="fleet">Empty fleet to remove.</param>
        private void RemoveFleetFromScene(Fleet fleet)
        {
            _game.DeleteNode(fleet);
            GameLogger.Log($"Fleet destroyed: {fleet.GetDisplayName()}");
        }
    }
}
