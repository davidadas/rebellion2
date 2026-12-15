using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.FogOfWar;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Missions;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;
using Rebellion.Util.Mathematics;
using Rebellion.Util.Random;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Manages planetary uprisings based on garrison strength vs. popular support.
    /// </summary>
    public class UprisingResolver
    {
        private readonly GameRoot _game;
        private readonly IRandomNumberProvider _provider;
        private readonly PlanetaryControlCommands _planetaryControl;
        private readonly CaptiveCommands _captives;
        private readonly DuelResolver _duelResolver;
        private readonly FogOfWarRecorder _intelligence = new();
        private readonly Dictionary<Planet, int> _garrisonSurplusByPlanet =
            new Dictionary<Planet, int>();

        /// <summary>
        /// Creates uprising operations and records the initial garrison state.
        /// </summary>
        /// <param name="game">The game instance.</param>
        /// <param name="provider">Random number provider for uprising rolls.</param>
        /// <param name="planetaryControl">Planetary control operations for ownership changes.</param>
        /// <param name="jediCommands">The session-owned Force progression operations.</param>
        /// <param name="captives">Releases captives when their travel to safety is accepted.</param>
        public UprisingResolver(
            GameRoot game,
            IRandomNumberProvider provider,
            PlanetaryControlCommands planetaryControl,
            JediCommands jediCommands,
            CaptiveCommands captives
        )
        {
            _game = game;
            _provider = provider;
            _planetaryControl = planetaryControl;
            _captives = captives ?? throw new ArgumentNullException(nameof(captives));
            _duelResolver = new DuelResolver(
                game,
                provider,
                jediCommands ?? throw new ArgumentNullException(nameof(jediCommands))
            );
            InitializeGarrisonSurplus();
        }

        /// <summary>
        /// Checks one planet's garrison and resolves its active uprising.
        /// </summary>
        /// <param name="planet">The planet whose uprising state should advance.</param>
        /// <param name="results">The collection receiving uprising changes.</param>
        internal void ProcessPlanet(Planet planet, List<GameResult> results)
        {
            Faction faction = GetControllingFaction(planet);
            if (faction == null)
            {
                _garrisonSurplusByPlanet[planet] = 0;
                if (planet.IsInUprising)
                    planet.EndUprising();
                return;
            }

            if (planet.IsInUprising)
                ResolveActiveUprising(planet, faction, results);
            else
                ReconcileGarrison(planet, faction, results);
        }

        /// <summary>
        /// Reconciles uprising state for one planet after its garrison changes.
        /// </summary>
        /// <param name="planet">The planet whose garrison changed.</param>
        /// <returns>The uprising results produced by reconciliation.</returns>
        internal List<GameResult> ReconcileGarrison(Planet planet)
        {
            List<GameResult> results = new List<GameResult>();
            Faction faction = GetControllingFaction(planet);
            if (faction == null)
            {
                return results;
            }

            if (planet.IsInUprising)
            {
                SynchronizeActiveUprising(planet, faction);
                return results;
            }

            ReconcileGarrison(planet, faction, results);
            return results;
        }

        /// <summary>
        /// Resolves an uprising mission when the supplied mission belongs to this system.
        /// </summary>
        /// <param name="mission">The completed mission to inspect.</param>
        /// <param name="results">The uprising mission results when handled; otherwise an empty list.</param>
        /// <returns>True when this system handled the mission.</returns>
        internal bool TryExecuteMission(Mission mission, out List<GameResult> results)
        {
            if (mission is not InciteUprisingMission && mission is not SubdueUprisingMission)
            {
                results = new List<GameResult>();
                return false;
            }

            results = ExecuteMission(mission);
            return true;
        }

        /// <summary>
        /// Resolves one uprising mission attempt sequence.
        /// </summary>
        /// <param name="mission">The uprising mission ready to execute.</param>
        /// <returns>The uprising effects followed by the terminal mission result.</returns>
        private List<GameResult> ExecuteMission(Mission mission)
        {
            List<GameResult> results = new List<GameResult>();
            IMissionParticipant participant = mission.RollParticipantAttempts(_provider, _game);
            bool objectiveAchieved = false;
            bool reducedEnemySupport = false;
            if (participant != null)
            {
                objectiveAchieved = mission is InciteUprisingMission inciteMission
                    ? ResolveInciteMissionAttempt(inciteMission, results, out reducedEnemySupport)
                    : ResolveSubdueMissionAttempt((SubdueUprisingMission)mission, results);
                if (objectiveAchieved)
                    mission.ImproveMissionParticipantRating(participant);
            }

            MissionOutcome outcome = objectiveAchieved
                ? MissionOutcome.Success
                : MissionOutcome.Failed;
            MissionCompletionReason completionReason = objectiveAchieved
                ? MissionCompletionReason.Success
                : MissionCompletionReason.Failure;
            if (
                !objectiveAchieved
                && mission is InciteUprisingMission
                && mission.GetParentOfType<Planet>()?.IsInUprising == true
            )
                completionReason = MissionCompletionReason.UprisingProgress;
            MissionCompletedResult report = mission.BuildCompletedResult(
                outcome,
                completionReason,
                _game
            );
            report.ReducedEnemySupport = reducedEnemySupport;
            results.Add(report);
            return results;
        }

        /// <summary>
        /// Applies one successful incite-uprising attempt and reconciles planetary control.
        /// </summary>
        /// <param name="mission">The incite-uprising mission being resolved.</param>
        /// <param name="results">The result collection receiving uprising and control effects.</param>
        /// <param name="reducedEnemySupport">Whether support fell for the enemy faction still controlling the target.</param>
        /// <returns>True when the mission's control objective is achieved.</returns>
        private bool ResolveInciteMissionAttempt(
            InciteUprisingMission mission,
            List<GameResult> results,
            out bool reducedEnemySupport
        )
        {
            reducedEnemySupport = false;
            Planet planet = mission?.GetParentOfType<Planet>();
            if (planet == null)
                return false;

            Faction controller = GetControllingFaction(planet);
            int previousSupport = 0;
            if (controller != null)
            {
                previousSupport = planet.GetPopularSupport(controller.InstanceID);
                ResolveUprisingIncident(planet, controller, results);
            }

            results.AddRange(_planetaryControl.ReconcilePlanet(planet));
            results.AddRange(ReconcileGarrison(planet));

            string opposingFactionId = _game
                .GetFactions()
                .Select(faction => faction.InstanceID)
                .FirstOrDefault(instanceId => instanceId != mission.OwnerInstanceID);
            bool opposingFactionControlsPlanet = planet.OwnerInstanceID == opposingFactionId;
            reducedEnemySupport =
                opposingFactionControlsPlanet
                && controller != null
                && controller.InstanceID == opposingFactionId
                && planet.GetPopularSupport(opposingFactionId) < previousSupport;
            bool missionFactionHasTroops = planet
                .GetAllRegiments()
                .Any(regiment =>
                    regiment.OwnerInstanceID == mission.OwnerInstanceID
                    && regiment.ManufacturingStatus == ManufacturingStatus.Complete
                    && regiment.Movement == null
                );
            return !opposingFactionControlsPlanet && !missionFactionHasTroops;
        }

        /// <summary>
        /// Applies one successful subdue-uprising attempt and reconciles planetary control.
        /// </summary>
        /// <param name="mission">The subdue-uprising mission being resolved.</param>
        /// <param name="results">The result collection receiving uprising and control effects.</param>
        /// <returns>True when the uprising ends.</returns>
        private bool ResolveSubdueMissionAttempt(
            SubdueUprisingMission mission,
            List<GameResult> results
        )
        {
            Planet planet = mission?.GetParentOfType<Planet>();
            if (planet?.IsInUprising != true)
                return false;

            Faction missionFaction = _game.GetFactionByOwnerInstanceID(mission.OwnerInstanceID);
            int supportShift = RollSubdueSupportShift(mission, planet);
            ApplyUprisingSupportShift(planet, missionFaction, supportShift, results);
            results.AddRange(_planetaryControl.ReconcilePlanet(planet));

            if (!planet.IsInUprising)
                return true;

            Faction controller = GetControllingFaction(planet);
            if (
                controller == null
                || CountControllingRegiments(planet, controller)
                    < UprisingQueries.CalculateNormalGarrisonRequirement(
                        planet,
                        controller,
                        _game.Config.AI.Garrison
                    )
            )
                return false;

            planet.EndUprising();
            results.Add(
                new PlanetUprisingEndedResult
                {
                    Planet = planet,
                    Faction = controller,
                    Tick = _game.CurrentTick,
                }
            );
            return true;
        }

        /// <summary>
        /// Rolls the popular-support shift caused by a subdue-uprising attempt.
        /// </summary>
        /// <param name="mission">The subdue-uprising mission.</param>
        /// <param name="planet">The target planet.</param>
        /// <returns>The support shift for the planet's current ownership state.</returns>
        private int RollSubdueSupportShift(SubdueUprisingMission mission, Planet planet)
        {
            GameConfig.UprisingConfig config = _game.Config.Uprising;
            if (planet.OwnerInstanceID == mission.OwnerInstanceID)
            {
                return config.SubdueOwnedSupportBase
                    + _provider.NextInt(0, config.SubdueOwnedSupportRange + 1);
            }

            if (string.IsNullOrEmpty(planet.OwnerInstanceID))
            {
                return config.SubdueNeutralSupportBase
                    + _provider.NextInt(0, config.SubdueNeutralSupportRange + 1);
            }

            return 0;
        }

        /// <summary>
        /// Captures the initial garrison surplus for every planet.
        /// </summary>
        private void InitializeGarrisonSurplus()
        {
            foreach (Planet planet in _game.GetSceneNodesByType<Planet>())
            {
                Faction faction = GetControllingFaction(planet);
                _garrisonSurplusByPlanet[planet] =
                    faction == null ? 0 : CalculateGarrisonSurplus(planet, faction);
            }
        }

        /// <summary>
        /// Returns the controlling faction for a planet, or null if the planet is
        /// unowned, unpopulated, or its faction cannot be resolved.
        /// </summary>
        /// <param name="planet">The planet to evaluate.</param>
        /// <returns>The controlling faction, or null if no faction controls the planet.</returns>
        private Faction GetControllingFaction(Planet planet)
        {
            if (string.IsNullOrEmpty(planet.OwnerInstanceID))
                return null;
            if (!planet.IsPopulated())
                return null;
            return _game.GetFactionByOwnerInstanceID(planet.OwnerInstanceID);
        }

        /// <summary>
        /// Starts an uprising if the garrison is too weak to hold the planet.
        /// </summary>
        /// <param name="planet">The planet to evaluate.</param>
        /// <param name="faction">The controlling faction.</param>
        /// <param name="results">Collection to append uprising results to.</param>
        private void ReconcileGarrison(Planet planet, Faction faction, List<GameResult> results)
        {
            int currentSurplus = CalculateGarrisonSurplus(planet, faction);

            if (currentSurplus < 0)
            {
                planet.BeginUprising();
                SynchronizeActiveUprising(planet, faction);
                results.Add(
                    new PlanetUprisingStartedResult
                    {
                        Planet = planet,
                        InstigatorFaction = FindLeadingOpposingFaction(planet, faction.InstanceID),
                        Tick = _game.CurrentTick,
                    }
                );
                return;
            }
        }

        /// <summary>
        /// Records a near-uprising warning only when an observed change crosses the garrison threshold.
        /// Loading a world establishes a silent baseline instead of replaying earlier notifications.
        /// </summary>
        /// <param name="planet">The planet affected by a completed change.</param>
        /// <param name="results">The collection receiving a new warning.</param>
        internal void RecordGarrisonWarning(Planet planet, List<GameResult> results)
        {
            if (!planet.IsActive())
            {
                _garrisonSurplusByPlanet[planet] = 0;
                return;
            }
            Faction faction = GetControllingFaction(planet);
            int current = faction == null ? 0 : CalculateGarrisonSurplus(planet, faction);
            int previous = _garrisonSurplusByPlanet.TryGetValue(planet, out int stored)
                ? stored
                : current;
            _garrisonSurplusByPlanet[planet] = current;
            if (
                faction != null
                && !planet.IsInUprising
                && current == 0
                && previous != 0
                && CountControllingRegiments(planet, faction) > 0
            )
                results.Add(
                    new PlanetNearUprisingResult { Planet = planet, Tick = _game.CurrentTick }
                );
        }

        /// <summary>
        /// Calculates available controlling regiments beyond the planet's requirement.
        /// </summary>
        /// <param name="planet">The planet to evaluate.</param>
        /// <param name="faction">The controlling faction.</param>
        /// <returns>The signed garrison surplus.</returns>
        private int CalculateGarrisonSurplus(Planet planet, Faction faction)
        {
            return CountControllingRegiments(planet, faction)
                - UprisingQueries.CalculateGarrisonRequirement(
                    planet,
                    faction,
                    _game.Config.AI.Garrison
                );
        }

        /// <summary>
        /// Counts completed, stationary regiments belonging to a planet's controller.
        /// </summary>
        /// <param name="planet">The planet to inspect.</param>
        /// <param name="faction">The controlling faction.</param>
        /// <returns>The active controlling regiment count.</returns>
        private static int CountControllingRegiments(Planet planet, Faction faction)
        {
            return planet
                .GetAllRegiments()
                .Count(regiment =>
                    regiment.GetOwnerInstanceID() == faction.InstanceID
                    && regiment.ManufacturingStatus == ManufacturingStatus.Complete
                    && regiment.Movement == null
                );
        }

        /// <summary>
        /// Rolls uprising dice, applies consequences, and shifts controller support.
        /// </summary>
        /// <param name="planet">The planet in uprising.</param>
        /// <param name="faction">The controlling faction.</param>
        /// <param name="results">Collection to append uprising results to.</param>
        private void ResolveActiveUprising(Planet planet, Faction faction, List<GameResult> results)
        {
            results.AddRange(_planetaryControl.ReconcilePlanet(planet));
            if (!planet.IsInUprising)
                return;

            SynchronizeActiveUprising(planet, faction);

            while (planet.IsInUprising)
            {
                if (IsSupportDriftNext(planet))
                {
                    ResolveSupportDriftPulse(planet, faction, results);
                    continue;
                }

                if (IsIncidentNext(planet))
                {
                    ResolveIncidentPulse(planet, faction, results);
                    continue;
                }

                if (IsClearNext(planet))
                {
                    ResolveClearPulse(planet, faction, results);
                    continue;
                }

                break;
            }
        }

        /// <summary>
        /// Applies a due uprising support shift and schedules the next support pulse.
        /// </summary>
        /// <param name="planet">The planet in uprising.</param>
        /// <param name="faction">The controlling faction.</param>
        /// <param name="results">The result collection receiving control changes.</param>
        private void ResolveSupportDriftPulse(
            Planet planet,
            Faction faction,
            List<GameResult> results
        )
        {
            int scheduledTick = planet.NextUprisingSupportDriftTick;
            planet.NextUprisingSupportDriftTick = 0;
            planet.UprisingSupportDriftTimerOrder = 0;

            ApplyUprisingSupportShift(
                planet,
                faction,
                _game.Config.Uprising.ControllerSupportShift,
                results
            );
            results.AddRange(_planetaryControl.ReconcilePlanet(planet));
            if (!planet.IsInUprising)
                return;

            SynchronizeUprisingClearTimer(planet, faction);
            GameConfig.UprisingConfig config = _game.Config.Uprising;
            planet.NextUprisingSupportDriftTick = AdvanceTimer(
                scheduledTick,
                config.ActiveSupportDriftMinTicks,
                config.ActiveSupportDriftMaxTicks
            );
            planet.UprisingSupportDriftTimerOrder = ClaimTimerOrder(planet);
        }

        /// <summary>
        /// Resolves a due uprising incident and schedules the next incident pulse.
        /// </summary>
        /// <param name="planet">The planet in uprising.</param>
        /// <param name="faction">The controlling faction.</param>
        /// <param name="results">The result collection receiving incident and control effects.</param>
        private void ResolveIncidentPulse(Planet planet, Faction faction, List<GameResult> results)
        {
            int scheduledTick = planet.NextUprisingIncidentTick;
            planet.NextUprisingIncidentTick = 0;
            planet.UprisingIncidentTimerOrder = 0;

            int incidentResultStart = results.Count;
            ResolveUprisingIncident(planet, faction, results);
            bool garrisonChanged = results
                .Skip(incidentResultStart)
                .OfType<PlanetGarrisonChangedResult>()
                .Any(result => result.Planet == planet);
            List<GameResult> controlResults = _planetaryControl.ReconcilePlanet(planet);
            if (garrisonChanged)
            {
                foreach (
                    PlanetOwnershipChangedResult ownershipChange in controlResults.OfType<PlanetOwnershipChangedResult>()
                )
                    ownershipChange.Reason = PlanetOwnershipChangeReason.GarrisonRemoved;
            }
            results.AddRange(controlResults);
            if (!planet.IsInUprising)
                return;

            SynchronizeUprisingClearTimer(planet, faction);
            GameConfig.UprisingConfig config = _game.Config.Uprising;
            planet.NextUprisingIncidentTick = AdvanceTimer(
                scheduledTick,
                config.IncidentPulseMinTicks,
                config.IncidentPulseMaxTicks
            );
            planet.UprisingIncidentTimerOrder = ClaimTimerOrder(planet);
        }

        /// <summary>
        /// Ends an uprising when its garrison-clear timer becomes due.
        /// </summary>
        /// <param name="planet">The planet whose uprising is ending.</param>
        /// <param name="faction">The controlling faction.</param>
        /// <param name="results">The result collection receiving the uprising-ended result.</param>
        private void ResolveClearPulse(Planet planet, Faction faction, List<GameResult> results)
        {
            planet.NextUprisingClearTick = 0;
            planet.UprisingClearTimerOrder = 0;

            planet.EndUprising();
            results.Add(
                new PlanetUprisingEndedResult
                {
                    Planet = planet,
                    Faction = faction,
                    Tick = _game.CurrentTick,
                }
            );
        }

        /// <summary>
        /// Resolves one uprising incident and applies its consequences.
        /// </summary>
        /// <param name="planet">The planet in uprising.</param>
        /// <param name="faction">The controlling faction.</param>
        /// <param name="results">The result collection receiving incident effects.</param>
        private void ResolveUprisingIncident(
            Planet planet,
            Faction faction,
            List<GameResult> results
        )
        {
            RevealIncidentIntelligence(planet, faction, results);
            int ownerSupport = planet.GetPopularSupport(faction.InstanceID);
            int troopCount = CountControllingRegiments(planet, faction);

            ResolveUprisingTableResults(
                planet,
                faction,
                ownerSupport,
                troopCount,
                out int uprisingEffect,
                out int uprisingSeverity
            );

            ApplyUprisingConsequence(planet, faction.InstanceID, uprisingEffect, results);
            ApplyUprisingConsequence(planet, faction.InstanceID, uprisingSeverity, results);

            if (HasActiveInciteMission(planet))
                ApplyUprisingSupportShift(
                    planet,
                    faction,
                    _game.Config.Uprising.InciteMissionSupportShift,
                    results
                );
        }

        /// <summary>
        /// Records the information supplied by informants before incident consequences change it.
        /// </summary>
        /// <param name="planet">The planet supplying the information.</param>
        /// <param name="controller">The faction controlling the planet before the incident.</param>
        /// <param name="results">The collection receiving the incident report.</param>
        private void RevealIncidentIntelligence(
            Planet planet,
            Faction controller,
            List<GameResult> results
        )
        {
            List<PlanetIntelligenceCategory> categories = _game
                .Config
                .Uprising
                .IncidentIntelligence;
            if (categories.Count == 0)
                return;
            Faction recipient = _game
                .GetFactions()
                .FirstOrDefault(faction => faction != controller);
            PlanetSector sector = planet.GetParentOfType<PlanetSector>();
            if (recipient == null || sector == null)
                return;

            PlanetIntelligenceCategory category = categories[
                _provider.NextInt(0, categories.Count)
            ];
            _intelligence.RecordIntelligenceSnapshot(
                recipient,
                planet,
                sector,
                _game.CurrentTick,
                category,
                includeDescendants: false
            );
            results.Add(
                new PlanetUprisingIncidentResult
                {
                    Planet = planet,
                    Faction = controller,
                    Recipient = recipient,
                    Intelligence = category,
                    Tick = _game.CurrentTick,
                }
            );
        }

        /// <summary>
        /// Ensures every timer required by an active uprising is armed.
        /// </summary>
        /// <param name="planet">The planet in uprising.</param>
        /// <param name="faction">The controlling faction.</param>
        private void SynchronizeActiveUprising(Planet planet, Faction faction)
        {
            GameConfig.UprisingConfig config = _game.Config.Uprising;
            SynchronizeUprisingClearTimer(planet, faction);

            if (planet.NextUprisingSupportDriftTick <= 0)
            {
                planet.NextUprisingSupportDriftTick = ArmTimer(
                    config.ActiveSupportDriftMinTicks,
                    config.ActiveSupportDriftMaxTicks
                );
                planet.UprisingSupportDriftTimerOrder = ClaimTimerOrder(planet);
            }

            if (planet.NextUprisingIncidentTick <= 0)
            {
                planet.NextUprisingIncidentTick = ArmTimer(
                    config.IncidentPulseMinTicks,
                    config.IncidentPulseMaxTicks
                );
                planet.UprisingIncidentTimerOrder = ClaimTimerOrder(planet);
            }
        }

        /// <summary>
        /// Arms or clears the uprising-end timer according to current garrison strength.
        /// </summary>
        /// <param name="planet">The planet in uprising.</param>
        /// <param name="faction">The controlling faction.</param>
        private void SynchronizeUprisingClearTimer(Planet planet, Faction faction)
        {
            int surplus = CalculateGarrisonSurplus(planet, faction);
            if (surplus < 0)
            {
                planet.NextUprisingClearTick = 0;
                planet.UprisingClearTimerOrder = 0;
                return;
            }

            if (planet.NextUprisingClearTick > 0)
                return;

            GameConfig.UprisingConfig config = _game.Config.Uprising;
            planet.NextUprisingClearTick = ArmTimer(
                config.ClearUprisingMinTicks,
                config.ClearUprisingMaxTicks
            );
            planet.UprisingClearTimerOrder = ClaimTimerOrder(planet);
        }

        /// <summary>
        /// Returns whether the support-drift timer is the next due uprising timer.
        /// </summary>
        /// <param name="planet">The planet whose timers are evaluated.</param>
        /// <returns>True when support drift should resolve next.</returns>
        private bool IsSupportDriftNext(Planet planet)
        {
            return IsNextDueTimer(
                planet.NextUprisingSupportDriftTick,
                planet.UprisingSupportDriftTimerOrder,
                planet.NextUprisingIncidentTick,
                planet.UprisingIncidentTimerOrder,
                planet.NextUprisingClearTick,
                planet.UprisingClearTimerOrder
            );
        }

        /// <summary>
        /// Returns whether the incident timer is the next due uprising timer.
        /// </summary>
        /// <param name="planet">The planet whose timers are evaluated.</param>
        /// <returns>True when an incident should resolve next.</returns>
        private bool IsIncidentNext(Planet planet)
        {
            return IsNextDueTimer(
                planet.NextUprisingIncidentTick,
                planet.UprisingIncidentTimerOrder,
                planet.NextUprisingSupportDriftTick,
                planet.UprisingSupportDriftTimerOrder,
                planet.NextUprisingClearTick,
                planet.UprisingClearTimerOrder
            );
        }

        /// <summary>
        /// Returns whether the uprising-clear timer is the next due uprising timer.
        /// </summary>
        /// <param name="planet">The planet whose timers are evaluated.</param>
        /// <returns>True when the uprising should clear next.</returns>
        private bool IsClearNext(Planet planet)
        {
            return IsNextDueTimer(
                planet.NextUprisingClearTick,
                planet.UprisingClearTimerOrder,
                planet.NextUprisingSupportDriftTick,
                planet.UprisingSupportDriftTimerOrder,
                planet.NextUprisingIncidentTick,
                planet.UprisingIncidentTimerOrder
            );
        }

        /// <summary>
        /// Returns whether a candidate timer is due before two competing timers.
        /// </summary>
        /// <param name="candidateTick">The candidate timer's scheduled tick.</param>
        /// <param name="candidateOrder">The candidate timer's tie-break order.</param>
        /// <param name="firstOtherTick">The first competing timer's scheduled tick.</param>
        /// <param name="firstOtherOrder">The first competing timer's tie-break order.</param>
        /// <param name="secondOtherTick">The second competing timer's scheduled tick.</param>
        /// <param name="secondOtherOrder">The second competing timer's tie-break order.</param>
        /// <returns>True when the candidate is due and no competing timer precedes it.</returns>
        private bool IsNextDueTimer(
            int candidateTick,
            int candidateOrder,
            int firstOtherTick,
            int firstOtherOrder,
            int secondOtherTick,
            int secondOtherOrder
        )
        {
            if (candidateTick <= 0 || candidateTick > _game.CurrentTick)
                return false;

            return !IsScheduledBefore(
                    firstOtherTick,
                    firstOtherOrder,
                    candidateTick,
                    candidateOrder
                )
                && !IsScheduledBefore(
                    secondOtherTick,
                    secondOtherOrder,
                    candidateTick,
                    candidateOrder
                );
        }

        /// <summary>
        /// Returns whether a scheduled timer is due before a candidate timer.
        /// </summary>
        /// <param name="scheduledTick">The competing timer's scheduled tick.</param>
        /// <param name="timerOrder">The competing timer's tie-break order.</param>
        /// <param name="candidateTick">The candidate timer's scheduled tick.</param>
        /// <param name="candidateOrder">The candidate timer's tie-break order.</param>
        /// <returns>True when the competing timer should resolve first.</returns>
        private bool IsScheduledBefore(
            int scheduledTick,
            int timerOrder,
            int candidateTick,
            int candidateOrder
        )
        {
            return scheduledTick > 0
                && scheduledTick <= _game.CurrentTick
                && (
                    scheduledTick < candidateTick
                    || scheduledTick == candidateTick && timerOrder < candidateOrder
                );
        }

        /// <summary>
        /// Schedules a new uprising timer from the current tick.
        /// </summary>
        /// <param name="minimumDelay">The minimum timer delay.</param>
        /// <param name="maximumDelay">The maximum timer delay.</param>
        /// <returns>The scheduled tick.</returns>
        private int ArmTimer(int minimumDelay, int maximumDelay)
        {
            return _game.CurrentTick + RollTimerDelay(minimumDelay, maximumDelay);
        }

        /// <summary>
        /// Advances a recurring uprising timer from its prior scheduled tick.
        /// </summary>
        /// <param name="scheduledTick">The timer's prior scheduled tick.</param>
        /// <param name="minimumDelay">The minimum recurrence delay.</param>
        /// <param name="maximumDelay">The maximum recurrence delay.</param>
        /// <returns>The next scheduled tick.</returns>
        private int AdvanceTimer(int scheduledTick, int minimumDelay, int maximumDelay)
        {
            return scheduledTick + RollTimerDelay(minimumDelay, maximumDelay);
        }

        /// <summary>
        /// Rolls an inclusive uprising timer delay within two configured bounds.
        /// </summary>
        /// <param name="minimumDelay">The first configured delay bound.</param>
        /// <param name="maximumDelay">The second configured delay bound.</param>
        /// <returns>The rolled delay.</returns>
        private int RollTimerDelay(int minimumDelay, int maximumDelay)
        {
            int lowerBound = Math.Min(minimumDelay, maximumDelay);
            int upperBound = Math.Max(minimumDelay, maximumDelay);
            return _provider.NextInt(lowerBound, upperBound + 1);
        }

        /// <summary>
        /// Claims the next deterministic tie-break order for a planet's uprising timers.
        /// </summary>
        /// <param name="planet">The planet owning the timers.</param>
        /// <returns>The claimed timer order.</returns>
        private static int ClaimTimerOrder(Planet planet)
        {
            planet.NextUprisingTimerOrder++;
            return planet.NextUprisingTimerOrder;
        }

        /// <summary>
        /// Resolves uprising outcome using dice rolls and consequence table lookups.
        /// </summary>
        /// <param name="planet">The planet in uprising.</param>
        /// <param name="faction">The controlling faction.</param>
        /// <param name="supportForController">Popular support value for the controlling faction.</param>
        /// <param name="controllerTroopCount">Number of controller's troops on the planet.</param>
        /// <param name="uprisingEffect">Output: primary consequence table result.</param>
        /// <param name="uprisingSeverity">Output: secondary consequence table result.</param>
        private void ResolveUprisingTableResults(
            Planet planet,
            Faction faction,
            int supportForController,
            int controllerTroopCount,
            out int uprisingEffect,
            out int uprisingSeverity
        )
        {
            uprisingEffect = 0;
            uprisingSeverity = 0;

            GameConfig.UprisingConfig config = _game.Config.Uprising;

            int rollA = _provider.NextInt(0, config.DiceRange + 1) + config.DiceAddend;
            int rollB = _provider.NextInt(0, config.DiceRange + 1) + config.DiceAddend;

            int missionAdjustment = CalculateUprisingMissionAdjustment(planet, config);

            int combinedScore = IntegerMath.SaturateToInt(
                (long)rollA
                    + rollB
                    + planet.GetUprisingIncidentBaseScore(
                        faction,
                        _game.Config.AI.Garrison,
                        supportForController,
                        controllerTroopCount,
                        missionAdjustment,
                        planet.GetUprisingSuppression(config)
                    )
            );

            uprisingEffect = ProbabilityTable.Lookup(config.PrimaryConsequenceTable, combinedScore);

            if (config.PrimaryConsequenceTable.Count > 0)
                uprisingSeverity = ProbabilityTable.Lookup(
                    config.SecondaryConsequenceTable,
                    combinedScore
                );
        }

        /// <summary>
        /// Calculates the net incident adjustment from active uprising missions.
        /// </summary>
        /// <param name="planet">The planet whose missions are evaluated.</param>
        /// <param name="config">The uprising configuration.</param>
        /// <returns>The signed mission adjustment.</returns>
        private int CalculateUprisingMissionAdjustment(
            Planet planet,
            GameConfig.UprisingConfig config
        )
        {
            int adjustment = 0;
            foreach (Mission mission in GetActiveUprisingMissions(planet))
            {
                int missionAdjustment =
                    mission.GetAverageLeadership() / config.MissionLeadershipDivisor;

                if (mission is InciteUprisingMission)
                    adjustment += missionAdjustment;
                else if (mission is SubdueUprisingMission)
                    adjustment -= missionAdjustment;
            }

            return adjustment;
        }

        /// <summary>
        /// Returns initiated uprising missions whose participants have reached a planet.
        /// </summary>
        /// <param name="planet">The planet whose missions are inspected.</param>
        /// <returns>The active incite and subdue uprising missions.</returns>
        private IEnumerable<Mission> GetActiveUprisingMissions(Planet planet)
        {
            return _game
                .GetSceneNodesByType<Mission>()
                .Where(mission =>
                    mission.GetParentOfType<Planet>() == planet
                    && mission.HasInitiated
                    && !mission.IsWaitingForParticipants()
                    && (mission is InciteUprisingMission || mission is SubdueUprisingMission)
                );
        }

        /// <summary>
        /// Returns whether a planet has an active incite-uprising mission.
        /// </summary>
        /// <param name="planet">The planet to inspect.</param>
        /// <returns>True when an active incite-uprising mission is present.</returns>
        private bool HasActiveInciteMission(Planet planet)
        {
            return GetActiveUprisingMissions(planet)
                .Any(mission => mission is InciteUprisingMission);
        }

        /// <summary>
        /// Dispatches an uprising consequence to its handler based on the table result code.
        /// </summary>
        /// <param name="planet">The planet experiencing the uprising.</param>
        /// <param name="controllerInstanceId">The controlling faction's instance ID.</param>
        /// <param name="consequence">The consequence code from the uprising table.</param>
        /// <param name="results">Result list to append events to.</param>
        private void ApplyUprisingConsequence(
            Planet planet,
            string controllerInstanceId,
            int consequence,
            List<GameResult> results
        )
        {
            switch (consequence)
            {
                case 1:
                    DestroyRandomBuilding(planet, controllerInstanceId, results);
                    return;
                case 2:
                    DestroyRandomRegiment(planet, controllerInstanceId, results);
                    return;
                case 3:
                    InjureRandomOfficer(planet, controllerInstanceId, results);
                    return;
                case 4:
                    FreeRandomCapturedOfficer(planet, controllerInstanceId, results);
                    return;
                case 5:
                    FreeAllCapturedOfficers(planet, controllerInstanceId, results);
                    return;
            }
        }

        /// <summary>
        /// Destroys a random controller-owned building on the planet.
        /// </summary>
        /// <param name="planet">The planet experiencing the uprising.</param>
        /// <param name="controllerInstanceId">The controlling faction's instance ID.</param>
        /// <param name="results">Result list to append events to.</param>
        private void DestroyRandomBuilding(
            Planet planet,
            string controllerInstanceId,
            List<GameResult> results
        )
        {
            List<Building> facilities = planet
                .GetAllBuildings()
                .Where(b =>
                    b.GetOwnerInstanceID() == controllerInstanceId
                    && b.ManufacturingStatus == ManufacturingStatus.Complete
                    && b.Movement == null
                )
                .ToList();

            DestroyRandomUprisingTarget(facilities, planet, results);
        }

        /// <summary>
        /// Destroys a random controller-owned regiment on the planet.
        /// </summary>
        /// <param name="planet">The planet experiencing the uprising.</param>
        /// <param name="controllerInstanceId">The controlling faction's instance ID.</param>
        /// <param name="results">Result list to append events to.</param>
        private void DestroyRandomRegiment(
            Planet planet,
            string controllerInstanceId,
            List<GameResult> results
        )
        {
            List<Regiment> regiments = planet
                .GetAllRegiments()
                .Where(r =>
                    r.GetOwnerInstanceID() == controllerInstanceId
                    && r.ManufacturingStatus == ManufacturingStatus.Complete
                    && r.Movement == null
                )
                .ToList();

            if (DestroyRandomUprisingTarget(regiments, planet, results))
            {
                results.Add(
                    new PlanetGarrisonChangedResult { Planet = planet, Tick = _game.CurrentTick }
                );
            }
        }

        /// <summary>
        /// Destroys a random uprising target and records its destruction.
        /// </summary>
        /// <typeparam name="T">Type of scene node that can be destroyed.</typeparam>
        /// <param name="candidates">Possible incident targets.</param>
        /// <param name="planet">Planet where the incident occurs.</param>
        /// <param name="results">Result list to append events to.</param>
        /// <returns>True when a target was destroyed.</returns>
        private bool DestroyRandomUprisingTarget<T>(
            List<T> candidates,
            Planet planet,
            List<GameResult> results
        )
            where T : class, ISceneNode
        {
            if (candidates.Count == 0)
                return false;

            ISceneNode destroyed = candidates[_provider.NextInt(0, candidates.Count)];
            _game.DeleteNode(destroyed);
            results.Add(
                new GameObjectDestroyedResult
                {
                    DestroyedObject = destroyed,
                    Context = planet,
                    Tick = _game.CurrentTick,
                }
            );
            return true;
        }

        /// <summary>
        /// Rolls combat-based injury for a random uncaptured controller-owned officer.
        /// </summary>
        /// <param name="planet">The planet experiencing the uprising.</param>
        /// <param name="controllerInstanceId">The controlling faction's instance ID.</param>
        /// <param name="results">Result list to append events to.</param>
        private void InjureRandomOfficer(
            Planet planet,
            string controllerInstanceId,
            List<GameResult> results
        )
        {
            List<Officer> candidates = GetIncidentOfficers(
                planet,
                controllerInstanceId,
                isCaptured: false
            );
            if (candidates.Count == 0)
                return;

            Officer target = candidates[_provider.NextInt(0, candidates.Count)];
            results.AddRange(_duelResolver.InjureOfficer(target));
        }

        /// <summary>
        /// Frees one randomly selected officer held captive by the controller on the planet.
        /// </summary>
        /// <param name="planet">The planet experiencing the uprising.</param>
        /// <param name="controllerInstanceId">The controlling faction's instance ID.</param>
        /// <param name="results">Result list to append events to.</param>
        private void FreeRandomCapturedOfficer(
            Planet planet,
            string controllerInstanceId,
            List<GameResult> results
        )
        {
            List<Officer> candidates = GetIncidentOfficers(
                planet,
                controllerInstanceId,
                isCaptured: true
            );
            if (candidates.Count == 0)
                return;

            Officer target = candidates[_provider.NextInt(0, candidates.Count)];
            FreeOfficer(target, planet, results);
        }

        /// <summary>
        /// Frees all officers held captive by the controller on the planet.
        /// </summary>
        /// <param name="planet">The planet experiencing the uprising.</param>
        /// <param name="controllerInstanceId">The controlling faction's instance ID.</param>
        /// <param name="results">Result list to append events to.</param>
        private void FreeAllCapturedOfficers(
            Planet planet,
            string controllerInstanceId,
            List<GameResult> results
        )
        {
            List<Officer> captured = GetIncidentOfficers(
                planet,
                controllerInstanceId,
                isCaptured: true
            );
            foreach (Officer target in captured)
                FreeOfficer(target, planet, results);
        }

        /// <summary>
        /// Gets stationary, living officers on the surface or a local mission.
        /// Free officers must serve the controller; captives must be held by the controller.
        /// </summary>
        /// <param name="planet">The planet whose officers are inspected.</param>
        /// <param name="controllerInstanceId">The controlling faction identifier.</param>
        /// <param name="isCaptured">The required capture state.</param>
        /// <returns>The officers eligible for an uprising incident.</returns>
        private static List<Officer> GetIncidentOfficers(
            Planet planet,
            string controllerInstanceId,
            bool isCaptured
        )
        {
            return planet
                .GetAllOfficers()
                .Concat(
                    planet
                        .GetChildren<Mission>()
                        .SelectMany(mission =>
                            mission
                                .GetMainParticipants(includeDisabled: true)
                                .Concat(mission.GetDecoyParticipants(includeDisabled: true))
                        )
                        .OfType<Officer>()
                )
                .Where(officer =>
                    (isCaptured ? officer.CaptorInstanceID : officer.GetOwnerInstanceID())
                        == controllerInstanceId
                    && officer.Movement == null
                    && !officer.IsKilled
                    && officer.IsCaptured == isCaptured
                    && (!isCaptured || officer.IsActive())
                )
                .ToList();
        }

        /// <summary>
        /// Sends a captive to safety and records the release after movement is accepted.
        /// </summary>
        /// <param name="officer">The officer whose state changes.</param>
        /// <param name="planet">The planet where the incident occurs.</param>
        /// <param name="results">The result collection receiving the state change.</param>
        private void FreeOfficer(Officer officer, Planet planet, List<GameResult> results)
        {
            OfficerCaptureStateResult release = _captives.TryReleaseToSafety(officer, planet);
            if (release != null)
                results.Add(release);
        }

        /// <summary>
        /// Applies an uprising support shift with the controlling faction's configured penalty.
        /// </summary>
        /// <param name="planet">The planet whose support changes.</param>
        /// <param name="faction">The controlling faction.</param>
        /// <param name="shift">The signed support adjustment.</param>
        /// <param name="results">The completed support changes.</param>
        private void ApplyUprisingSupportShift(
            Planet planet,
            Faction faction,
            int shift,
            List<GameResult> results
        )
        {
            PlanetSupportChangedResult change = _planetaryControl.ChangePopularSupport(
                planet,
                faction,
                shift
            );
            if (change != null)
                results.Add(change);
        }

        /// <summary>
        /// Returns the opposing faction with the highest popular support on this planet,
        /// or null if no opposing faction has any support.
        /// </summary>
        /// <param name="planet">The planet to check support on.</param>
        /// <param name="ownerInstanceId">The current owner's instance ID to exclude.</param>
        /// <returns>The opposing faction with the most support, or null.</returns>
        private Faction FindLeadingOpposingFaction(Planet planet, string ownerInstanceId)
        {
            string opposingFactionId = null;
            int maxSupport = 0;
            foreach (KeyValuePair<string, int> kvp in planet.PopularSupport)
            {
                if (kvp.Key != ownerInstanceId && kvp.Value > maxSupport)
                {
                    maxSupport = kvp.Value;
                    opposingFactionId = kvp.Key;
                }
            }
            return opposingFactionId != null
                ? _game.GetFactionByOwnerInstanceID(opposingFactionId)
                : null;
        }
    }
}
