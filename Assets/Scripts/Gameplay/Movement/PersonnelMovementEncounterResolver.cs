using System.Collections.Generic;
using System.Linq;
using Rebellion.Game;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Missions;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;
using Rebellion.Util.Random;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Resolves detection, evasion and capture for personnel crossing a checkpoint.
    /// </summary>
    internal sealed class PersonnelMovementEncounterResolver
    {
        private readonly GameRoot _game;
        private readonly MovementQueries _queries;
        private readonly IRandomNumberProvider _movementRandom;
        private readonly PersonnelCommands _personnelCommands;
        private readonly JediCommands _jediCommands;

        /// <summary>
        /// Uses the same random stream and officer operations as the rest of movement.
        /// </summary>
        /// <param name="game">The active game.</param>
        /// <param name="queries">The shared movement rules.</param>
        /// <param name="random">The movement random stream.</param>
        /// <param name="personnel">The officer lifecycle operations.</param>
        /// <param name="jedi">The Force progression operations.</param>
        internal PersonnelMovementEncounterResolver(
            GameRoot game,
            MovementQueries queries,
            IRandomNumberProvider random,
            PersonnelCommands personnel,
            JediCommands jedi
        )
        {
            _game = game;
            _queries = queries;
            _movementRandom = random;
            _personnelCommands = personnel;
            _jediCommands = jedi;
        }

        /// <summary>
        /// Returns whether a unit is free personnel eligible for a transit encounter.
        /// </summary>
        /// <param name="movable">The unit to inspect.</param>
        /// <returns>True for an active, uncaptured officer or special-forces unit.</returns>
        internal static bool IsFreePersonnel(IMovable movable)
        {
            return movable switch
            {
                Officer officer => !officer.IsKilled && !officer.IsCaptured,
                SpecialForces specialForces => specialForces.IsActive(),
                _ => false,
            };
        }

        /// <summary>
        /// Resolves one arrival encounter for each completed personnel movement group.
        /// </summary>
        /// <param name="arrivals">The units that completed transit this tick.</param>
        /// <param name="results">The collection receiving encounter results.</param>
        internal void ResolveArrivals(
            IReadOnlyList<IMovable> arrivals,
            ICollection<GameResult> results
        )
        {
            List<IMovable> personnel = arrivals
                .Where(movable =>
                    IsFreePersonnel(movable)
                    && movable.GetParent() is not Mission
                    && movable.Movement?.ResolveEncounterOnArrival == true
                )
                .ToList();
            foreach (
                IGrouping<(string GroupID, Planet Destination), IMovable> group in personnel
                    .Where(movable => !string.IsNullOrEmpty(movable.Movement?.MovementGroupID))
                    .GroupBy(movable =>
                        (movable.Movement.MovementGroupID, movable.GetParentOfType<Planet>())
                    )
            )
            {
                ResolveEncounters(group.ToList(), group.Key.Destination, results);
            }

            foreach (
                IMovable movable in personnel.Where(movable =>
                    string.IsNullOrEmpty(movable.Movement?.MovementGroupID)
                )
            )
            {
                ResolveEncounters(new[] { movable }, movable.GetParentOfType<Planet>(), results);
            }
        }

        /// <summary>
        /// Resolves hostile detection against personnel crossing one planetary system.
        /// </summary>
        /// <param name="movables">The personnel crossing together.</param>
        /// <param name="planet">The planetary system being crossed.</param>
        /// <param name="results">The collection receiving encounter results.</param>
        internal void ResolveEncounters(
            IReadOnlyList<IMovable> movables,
            Planet planet,
            ICollection<GameResult> results
        )
        {
            if (movables == null || planet == null || results == null)
                return;

            foreach (
                IGrouping<string, IMissionParticipant> group in movables
                    .OfType<IMissionParticipant>()
                    .Where(IsFreePersonnel)
                    .GroupBy(participant => participant.GetOwnerInstanceID())
            )
                ResolveGroup(group.ToList(), planet, results);
        }

        /// <summary>
        /// Resolves detection and confrontation for one faction's personnel.
        /// </summary>
        /// <param name="participants">The personnel crossing together.</param>
        /// <param name="planet">The planetary system being crossed.</param>
        /// <param name="results">The collection receiving encounter results.</param>
        /// <param name="location">The local area the personnel are crossing.</param>
        internal void ResolveGroup(
            IReadOnlyList<IMissionParticipant> participants,
            Planet planet,
            ICollection<GameResult> results,
            PersonnelMovementEncounterLocation location = PersonnelMovementEncounterLocation.Orbit
        )
        {
            PersonnelMovementEncounterOdds encounter = _queries.GetPersonnelEncounterOdds(
                participants,
                planet,
                location
            );
            bool detected = encounter.Detectors.Any(detector =>
                RollMovementPercent(detector.DetectionProbability)
            );
            if (!detected)
                return;

            foreach (
                IMissionParticipant participant in participants
                    .OrderBy(participant =>
                        participant is Officer { IsMain: true } ? 0
                        : participant is Officer ? 1
                        : 2
                    )
                    .ToList()
            )
            {
                if (!IsFreePersonnel(participant))
                    continue;
                PersonnelMovementDetectorOdds detector = encounter.Detectors[
                    _movementRandom.NextInt(0, encounter.Detectors.Count)
                ];
                ResolveDetectedPersonnel(participant, detector, planet, results);
            }
        }

        /// <summary>
        /// Resolves one detected participant's confrontation.
        /// </summary>
        /// <param name="participant">The detected participant.</param>
        /// <param name="encounter">The hostile detector and calculated probabilities.</param>
        /// <param name="planet">The planetary system where the encounter occurs.</param>
        /// <param name="results">The collection receiving encounter results.</param>
        private void ResolveDetectedPersonnel(
            IMissionParticipant participant,
            PersonnelMovementDetectorOdds encounter,
            Planet planet,
            ICollection<GameResult> results
        )
        {
            bool evaded = RollMovementPercent(encounter.GetEvasionProbability(participant));
            if (participant is SpecialForces specialForces)
            {
                if (!evaded)
                    DestroyDetectedSpecialForces(specialForces, planet, results);
                return;
            }

            if (participant is not Officer officer)
                return;

            List<GameResult> injuryResults = new List<GameResult>();
            bool killed = Mission.ApplyEvasionInjury(
                officer,
                encounter.Commander ?? encounter.Detector as IGameEntity,
                planet,
                _game,
                _movementRandom,
                injuryResults
            );
            foreach (GameResult injuryResult in injuryResults)
                results.Add(injuryResult);

            if (evaded)
            {
                ForceExperienceResult growth = _jediCommands.ApplyCaptureEvasionGrowth(officer);
                if (growth != null)
                    results.Add(growth);
            }
            if (killed)
            {
                _personnelCommands.MarkOfficerKilled(officer);
                return;
            }
            if (evaded)
            {
                return;
            }

            ISceneNode capturingUnit = encounter.Commander ?? encounter.Detector;
            MovementState interruptedMovement = officer.Movement;
            officer.Movement = null;
            if (
                !officer.TryCapture(
                    capturingUnit.GetOwnerInstanceID(),
                    _game.Config?.Captive?.EscapeAttemptInterval,
                    _game.CurrentTick,
                    _movementRandom
                )
            )
            {
                officer.Movement = interruptedMovement;
                return;
            }

            results.Add(
                new OfficerCaptureStateResult
                {
                    TargetOfficer = officer,
                    IsCaptured = true,
                    CaptorInstanceID = capturingUnit.GetOwnerInstanceID(),
                    ParentAtCapture = officer.GetParent(),
                    CapturingUnit = capturingUnit,
                    Context = planet,
                    Tick = _game.CurrentTick,
                }
            );
        }

        /// <summary>
        /// Removes detected special forces that fail to evade.
        /// </summary>
        /// <param name="specialForces">The unit to remove.</param>
        /// <param name="planet">The planetary system where the unit was destroyed.</param>
        /// <param name="results">The collection receiving the destruction result.</param>
        private void DestroyDetectedSpecialForces(
            SpecialForces specialForces,
            Planet planet,
            ICollection<GameResult> results
        )
        {
            specialForces.Movement = null;
            _game.DeleteNode(specialForces);
            results.Add(
                new GameObjectDestroyedResult
                {
                    DestroyedObject = specialForces,
                    Context = planet,
                    Reason = UnitDestructionReason.Detection,
                    Tick = _game.CurrentTick,
                }
            );
        }

        /// <summary>
        /// Rolls against a movement encounter percentage.
        /// </summary>
        /// <param name="probability">The percentage chance of success.</param>
        /// <returns>True when the roll succeeds.</returns>
        private bool RollMovementPercent(double probability)
        {
            return probability > 0 && _movementRandom.NextDouble() * 100 < probability;
        }
    }
}
