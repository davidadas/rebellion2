using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Missions;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.Util.Random;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Starts and ends uprisings and coordinates their timed and mission-driven changes.
    /// </summary>
    internal sealed class UprisingLifecycle
    {
        private readonly GameRoot _game;
        private readonly IRandomNumberProvider _provider;
        private readonly PlanetaryControlCommands _planetaryControl;
        private readonly GarrisonRules _rules;
        private readonly GarrisonWarnings _warnings;
        private readonly UprisingTimers _timers;
        private readonly UprisingResolver _resolver;
        private readonly UprisingIncidents _incidents;

        /// <summary>
        /// Starts and ends uprisings and coordinates their timed and mission-driven changes.
        /// </summary>
        /// <param name="game">The active campaign.</param>
        /// <param name="provider">The campaign random number provider.</param>
        /// <param name="planetaryControl">Applies support and ownership changes.</param>
        /// <param name="rules">Garrison strength and control rules.</param>
        /// <param name="warnings">Garrison warning history for this campaign.</param>
        /// <param name="timers">Schedules uprising pulses.</param>
        /// <param name="resolver">Rolls the incident outcome.</param>
        /// <param name="incidents">Applies the effects of an uprising incident.</param>
        public UprisingLifecycle(
            GameRoot game,
            IRandomNumberProvider provider,
            PlanetaryControlCommands planetaryControl,
            GarrisonRules rules,
            GarrisonWarnings warnings,
            UprisingTimers timers,
            UprisingResolver resolver,
            UprisingIncidents incidents
        )
        {
            _game = game ?? throw new ArgumentNullException(nameof(game));
            _provider = provider ?? throw new ArgumentNullException(nameof(provider));
            _planetaryControl =
                planetaryControl ?? throw new ArgumentNullException(nameof(planetaryControl));
            _rules = rules ?? throw new ArgumentNullException(nameof(rules));
            _warnings = warnings ?? throw new ArgumentNullException(nameof(warnings));
            _timers = timers ?? throw new ArgumentNullException(nameof(timers));
            _resolver = resolver ?? throw new ArgumentNullException(nameof(resolver));
            _incidents = incidents ?? throw new ArgumentNullException(nameof(incidents));
        }

        /// <summary>
        /// Checks one planet's garrison and resolves its active uprising.
        /// </summary>
        /// <param name="planet">The planet whose uprising state should advance.</param>
        /// <param name="results">The collection receiving uprising changes.</param>
        internal void ProcessPlanet(Planet planet, List<GameResult> results)
        {
            Faction faction = _rules.GetControllingFaction(planet);
            if (faction == null)
            {
                _warnings.Reset(planet);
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
            Faction faction = _rules.GetControllingFaction(planet);
            if (faction == null)
            {
                return results;
            }

            if (planet.IsInUprising)
            {
                _timers.SynchronizeActiveUprising(planet, faction);
                return results;
            }

            ReconcileGarrison(planet, faction, results);
            return results;
        }

        /// <summary>
        /// Starts an uprising if the garrison is too weak to hold the planet.
        /// </summary>
        /// <param name="planet">The planet to evaluate.</param>
        /// <param name="faction">The controlling faction.</param>
        /// <param name="results">Collection to append uprising results to.</param>
        private void ReconcileGarrison(Planet planet, Faction faction, List<GameResult> results)
        {
            int currentSurplus = _rules.CalculateGarrisonSurplus(planet, faction);

            if (currentSurplus < 0)
            {
                planet.BeginUprising();
                _timers.SynchronizeActiveUprising(planet, faction);
                results.Add(
                    new PlanetUprisingStartedResult
                    {
                        Planet = planet,
                        InstigatorFaction = _rules.FindLeadingOpposingFaction(
                            planet,
                            faction.InstanceID
                        ),
                        Tick = _game.CurrentTick,
                    }
                );
                return;
            }
        }

        /// <summary>
        /// Resolves an uprising mission when the supplied mission belongs to this system.
        /// </summary>
        /// <param name="mission">The completed mission to inspect.</param>
        /// <param name="results">The uprising mission results when handled; otherwise an empty list.</param>
        /// <param name="attempt">The validated participant result, or null to roll normally.</param>
        /// <returns>True when this system handled the mission.</returns>
        internal bool TryExecuteMission(
            Mission mission,
            out List<GameResult> results,
            MissionAttempt attempt = null
        )
        {
            if (mission is not InciteUprisingMission && mission is not SubdueUprisingMission)
            {
                results = new List<GameResult>();
                return false;
            }

            results = ExecuteMission(mission, attempt);
            return true;
        }

        /// <summary>
        /// Resolves one uprising mission attempt sequence.
        /// </summary>
        /// <param name="mission">The uprising mission ready to execute.</param>
        /// <param name="attempt">The validated participant result, or null to roll normally.</param>
        /// <returns>The uprising effects followed by the terminal mission result.</returns>
        private List<GameResult> ExecuteMission(Mission mission, MissionAttempt attempt)
        {
            List<GameResult> results = new List<GameResult>();
            IMissionParticipant participant = mission.ResolveParticipantAttempt(
                _provider,
                _game,
                attempt
            );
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

            Faction controller = _rules.GetControllingFaction(planet);
            int previousSupport = 0;
            if (controller != null)
            {
                previousSupport = planet.GetPopularSupport(controller.InstanceID);
                _incidents.ApplyIncident(planet, controller, results);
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
                    && regiment.IsAtAssignedContainer()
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
            int supportShift = _resolver.RollSubdueSupportShift(mission, planet);
            ApplyUprisingSupportShift(planet, missionFaction, supportShift, results);
            results.AddRange(_planetaryControl.ReconcilePlanet(planet));

            if (!planet.IsInUprising)
                return true;

            Faction controller = _rules.GetControllingFaction(planet);
            if (
                controller == null
                || GarrisonRules.CountControllingRegiments(planet, controller)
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

            _timers.SynchronizeActiveUprising(planet, faction);

            while (planet.IsInUprising)
            {
                if (_timers.IsSupportDriftNext(planet))
                {
                    ResolveSupportDriftPulse(planet, faction, results);
                    continue;
                }

                if (_timers.IsIncidentNext(planet))
                {
                    ResolveIncidentPulse(planet, faction, results);
                    continue;
                }

                if (_timers.IsClearNext(planet))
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

            _timers.RescheduleSupportDrift(planet, faction, scheduledTick);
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
            _incidents.ApplyIncident(planet, faction, results);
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

            _timers.RescheduleIncident(planet, faction, scheduledTick);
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
            PlanetSupportChangedResult change = _planetaryControl.ApplyPopularSupportChange(
                planet,
                faction,
                shift
            );
            if (change != null)
                results.Add(change);
        }
    }
}
