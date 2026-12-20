using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Missions;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;

namespace Rebellion.Gameplay
{
    public partial class MovementCommands
    {
        /// <summary>
        /// Records return locations and sends participants departing the same planet as a group.
        /// </summary>
        /// <param name="participants">The participants departing for the mission.</param>
        /// <param name="mission">The mission that will contain the participants.</param>
        internal void SendToMission(
            IReadOnlyList<IMissionParticipant> participants,
            Mission mission
        )
        {
            if (participants == null)
                throw new ArgumentNullException(nameof(participants));
            if (mission == null)
                throw new ArgumentNullException(nameof(mission));

            foreach (IMissionParticipant participant in participants)
            {
                participant.MissionReturnParentInstanceID = participant.GetParent()?.InstanceID;
                participant.MissionReturnLocationInstanceID = participant
                    .GetParentOfType<Planet>()
                    ?.InstanceID;
            }

            foreach (
                var group in participants.GroupBy(participant =>
                    participant.GetParentOfType<Planet>()
                )
            )
                RequestMove(group.Cast<IMovable>().ToList(), mission);
        }

        /// <summary>
        /// Returns mission participants and passengers together when they share a physical route,
        /// preserving each unit's resolved destination container.
        /// </summary>
        /// <param name="participants">The mission participants that are free to return.</param>
        /// <param name="additionalPassengers">Additional units that must travel with a return group.</param>
        /// <param name="returnLocation">Receives the planet paired with the first accepted return destination.</param>
        /// <param name="results">The owning operation's movement and encounter results.</param>
        /// <param name="passengerEscortInstanceID">The participant whose return group carries additional passengers.</param>
        /// <returns>Units that could not be assigned to a return destination.</returns>
        internal List<IMovable> ReturnFromMission(
            IReadOnlyList<IMissionParticipant> participants,
            IReadOnlyList<IMovable> additionalPassengers,
            out Planet returnLocation,
            ICollection<GameResult> results,
            string passengerEscortInstanceID = null
        )
        {
            if (participants == null)
                throw new ArgumentNullException(nameof(participants));
            if (additionalPassengers == null)
                throw new ArgumentNullException(nameof(additionalPassengers));
            if (results == null)
                throw new ArgumentNullException(nameof(results));

            returnLocation = null;

            Dictionary<ContainerNode, List<IMovable>> returnGroups =
                new Dictionary<ContainerNode, List<IMovable>>();
            Dictionary<string, ContainerNode> participantDestinations = new Dictionary<
                string,
                ContainerNode
            >(StringComparer.Ordinal);
            HashSet<IMovable> returningUnits = new HashSet<IMovable>();
            List<IMovable> strandedUnits = new List<IMovable>();

            foreach (IMissionParticipant participant in participants)
            {
                if (participant == null)
                    continue;

                if (!returningUnits.Add(participant))
                    continue;

                ContainerNode destination = _queries.ResolveMissionReturnDestination(participant);
                if (destination == null)
                {
                    strandedUnits.Add(participant);
                    continue;
                }

                AddToReturnGroup(returnGroups, destination, participant);
                if (!string.IsNullOrEmpty(participant.InstanceID))
                    participantDestinations[participant.InstanceID] = destination;
            }

            Dictionary<IMovable, MovementState> interruptedMovements = returningUnits
                .Where(unit => unit.Movement != null)
                .ToDictionary(unit => unit, unit => unit.Movement);
            foreach (IMovable unit in interruptedMovements.Keys)
                unit.Movement = null;

            foreach (
                KeyValuePair<ContainerNode, List<IMovable>> returnGroup in returnGroups.ToList()
            )
            {
                if (!_queries.CanMoveGroup(returnGroup.Value, returnGroup.Key))
                {
                    strandedUnits.AddRange(returnGroup.Value);
                    returnGroups.Remove(returnGroup.Key);
                }
            }

            ContainerNode passengerDestination;
            if (string.IsNullOrEmpty(passengerEscortInstanceID))
                passengerDestination = returnGroups.Keys.FirstOrDefault();
            else
            {
                participantDestinations.TryGetValue(
                    passengerEscortInstanceID,
                    out passengerDestination
                );
                if (passengerDestination != null && !returnGroups.ContainsKey(passengerDestination))
                    passengerDestination = null;
            }
            List<IMovable> passengers = additionalPassengers
                .Where(passenger => passenger != null && returningUnits.Add(passenger))
                .ToList();
            if (passengerDestination == null)
            {
                strandedUnits.AddRange(passengers);
            }
            else if (passengers.Count > 0)
            {
                List<IMovable> passengerGroup = returnGroups[passengerDestination]
                    .Concat(passengers)
                    .ToList();
                if (
                    _queries.CanMoveMissionReturnGroup(
                        passengerGroup,
                        passengerDestination,
                        passengers
                    )
                )
                    returnGroups[passengerDestination] = passengerGroup;
                else
                    strandedUnits.AddRange(passengers);
            }

            RestoreMovement(interruptedMovements);
            ContainerNode firstReturnDestination = returnGroups.Keys.FirstOrDefault();
            if (firstReturnDestination != null)
                returnLocation = MovementQueries.RequireDestinationPlanet(firstReturnDestination);

            var travelGroups = returnGroups
                .SelectMany(group =>
                    group.Value.Select(unit => (Unit: unit, Destination: group.Key))
                )
                .GroupBy(move =>
                    (
                        Origin: move.Unit.GetParentOfType<Planet>(),
                        Position: move.Unit.Movement?.CurrentPosition
                            ?? move.Unit.GetParentOfType<Planet>().GetPosition(),
                        Destination: MovementQueries.RequireDestinationPlanet(move.Destination)
                    )
                );
            foreach (var travelGroup in travelGroups)
            {
                List<IMovable> returningGroup = travelGroup.Select(move => move.Unit).ToList();
                List<ContainerNode> destinations = travelGroup
                    .Select(move => move.Destination)
                    .ToList();
                string movementGroupID = _game.GenerateRuntimeIdentifier();
                int groupTransitTicks = CalculateGroupTransitTicks(returningGroup, destinations);
                List<IMovable> immediatePersonnel = new List<IMovable>();
                foreach (var move in travelGroup)
                {
                    IMovable unit = move.Unit;
                    bool accepted = ExecuteReturnMove(
                        unit,
                        move.Destination,
                        results,
                        movementGroupID,
                        groupTransitTicks
                    );
                    if (
                        accepted
                        && unit.Movement == null
                        && PersonnelMovementEncounterResolver.IsFreePersonnel(unit)
                        && unit.GetParentOfType<Planet>() == travelGroup.Key.Destination
                    )
                        immediatePersonnel.Add(unit);
                }

                if (immediatePersonnel.Count > 0)
                    _personnelEncounters.ResolveEncounters(
                        immediatePersonnel,
                        travelGroup.Key.Destination,
                        results
                    );
            }

            return strandedUnits.Distinct().ToList();
        }

        /// <summary>
        /// Resolves the location that can receive a participant after a scripted withdrawal.
        /// </summary>
        /// <param name="participant">The participant ending the assignment.</param>
        /// <param name="missionPlanet">The planet where the assignment takes place.</param>
        /// <returns>The local planet or an eligible return destination.</returns>
        internal ContainerNode ResolveScriptedWithdrawalDestination(
            IMissionParticipant participant,
            Planet missionPlanet
        ) =>
            participant is Officer { IsCaptured: true } || missionPlanet.CanAcceptChild(participant)
                ? missionPlanet
                : _queries.ResolveMissionReturnDestination(participant);

        /// <summary>
        /// Places mission participants and passengers at a destination without initiating return travel.
        /// </summary>
        /// <param name="participants">The participants and passengers remaining at the mission location.</param>
        /// <param name="destination">The location receiving the departing participants.</param>
        /// <param name="results">The owning operation's movement results.</param>
        /// <returns>Units that could not be placed at the destination.</returns>
        internal List<IMovable> CompleteMissionAtLocation(
            IReadOnlyList<IMovable> participants,
            ContainerNode destination,
            ICollection<GameResult> results
        )
        {
            if (participants == null)
                throw new ArgumentNullException(nameof(participants));
            if (results == null)
                throw new ArgumentNullException(nameof(results));

            Planet destinationPlanet =
                destination as Planet ?? destination?.GetParentOfType<Planet>();
            List<IMovable> strandedUnits = new List<IMovable>();
            foreach (IMovable participant in participants)
            {
                if (
                    participant == null
                    || destinationPlanet?.IsDestroyed != false
                    || !destination.CanAcceptChild(participant)
                )
                {
                    if (participant != null)
                        strandedUnits.Add(participant);
                    continue;
                }

                MoveNode(participant, destination, results);
                participant.Movement = null;
            }

            return strandedUnits;
        }

        /// <summary>
        /// Restores movement states temporarily cleared during return-group validation.
        /// </summary>
        /// <param name="interruptedMovements">The units and movement states to restore.</param>
        private void RestoreMovement(
            IReadOnlyDictionary<IMovable, MovementState> interruptedMovements
        )
        {
            foreach (KeyValuePair<IMovable, MovementState> movement in interruptedMovements)
                movement.Key.Movement = movement.Value;
        }

        /// <summary>
        /// Adds a unit to the movement group for a return destination.
        /// </summary>
        /// <param name="returnGroups">The return groups keyed by destination.</param>
        /// <param name="destination">The destination that identifies the group.</param>
        /// <param name="unit">The unit to add.</param>
        private static void AddToReturnGroup(
            IDictionary<ContainerNode, List<IMovable>> returnGroups,
            ContainerNode destination,
            IMovable unit
        )
        {
            if (!returnGroups.TryGetValue(destination, out List<IMovable> group))
            {
                group = new List<IMovable>();
                returnGroups.Add(destination, group);
            }

            group.Add(unit);
        }
    }
}
