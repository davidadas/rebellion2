using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game;
using Rebellion.Game.Galaxy;
using Rebellion.Game.ShipComponents;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Applies shared movement restrictions for individual units and fleets.
    /// </summary>
    internal static class MovementRules
    {
        /// <summary>
        /// Returns whether a movable unit is still being manufactured.
        /// </summary>
        /// <param name="unit">The unit to inspect.</param>
        /// <returns>True if the unit is still under construction.</returns>
        private static bool IsUnderConstruction(IMovable unit)
        {
            return unit is IManufacturable manufacturable
                && manufacturable.ManufacturingStatus == ManufacturingStatus.Building;
        }

        /// <summary>
        /// Returns whether an order changes a manufacturing destination instead of initiating
        /// physical travel. A fleet containing only unfinished ships represents their shared
        /// delivery destination and therefore follows the same rule as one unfinished item.
        /// </summary>
        /// <param name="unit">The unit or fleet receiving the order.</param>
        /// <returns>True when the order only retargets manufacturing delivery.</returns>
        internal static bool IsManufacturingDestinationChange(IMovable unit)
        {
            if (IsUnderConstruction(unit))
                return true;

            if (unit is not Fleet fleet)
                return false;

            IReadOnlyList<CapitalShip> ships = fleet.GetChildren<CapitalShip>();
            return ships.Count > 0 && ships.All(IsUnderConstruction);
        }

        /// <summary>
        /// Returns whether a captured officer has a valid escort in the movement group.
        /// </summary>
        /// <param name="capturedOfficer">The captured officer to check.</param>
        /// <param name="units">The units being moved together.</param>
        /// <returns>True if the group includes an escort from the captor faction.</returns>
        internal static bool HasEscortForCapturedOfficer(
            Officer capturedOfficer,
            IEnumerable<ISceneNode> units
        )
        {
            string captorId = capturedOfficer.CaptorInstanceID;
            return !string.IsNullOrEmpty(captorId)
                && units
                    .OfType<IMovable>()
                    .Any(escort => CanEscortCapturedOfficer(escort, capturedOfficer));
        }

        /// <summary>
        /// Returns whether every captured officer in a group has an escort from the captor faction.
        /// </summary>
        /// <param name="units">The units being kept or moved together.</param>
        /// <param name="unescortedCapturedOfficer">Receives the first captured officer without an escort.</param>
        /// <returns>True when every captured officer has a valid escort.</returns>
        internal static bool HasRequiredCapturedOfficerEscorts(
            IReadOnlyCollection<IMovable> units,
            out Officer unescortedCapturedOfficer
        )
        {
            foreach (Officer capturedOfficer in units.OfType<Officer>().Where(o => o.IsCaptured))
            {
                if (HasEscortForCapturedOfficer(capturedOfficer, units))
                    continue;

                unescortedCapturedOfficer = capturedOfficer;
                return false;
            }

            unescortedCapturedOfficer = null;
            return true;
        }

        /// <summary>
        /// Returns whether a unit can escort a specific captured officer during group movement.
        /// </summary>
        /// <param name="escort">The possible escort.</param>
        /// <param name="capturedOfficer">The captured officer that needs an escort.</param>
        /// <returns>True if the unit can escort the captured officer.</returns>
        private static bool CanEscortCapturedOfficer(IMovable escort, Officer capturedOfficer)
        {
            return !ReferenceEquals(escort, capturedOfficer)
                && escort.GetOwnerInstanceID() == capturedOfficer.CaptorInstanceID
                && (escort is SpecialForces || escort is Officer officer && !officer.IsCaptured);
        }

        /// <summary>
        /// Returns the faction that controls movement and arrival visibility for a unit.
        /// </summary>
        /// <param name="movable">The unit whose controlling owner should be resolved.</param>
        /// <returns>The controlling owner instance id, or null when none is available.</returns>
        internal static string GetMovementControlOwner(IMovable movable)
        {
            if (
                movable is Officer { IsCaptured: true } capturedOfficer
                && !string.IsNullOrEmpty(capturedOfficer.CaptorInstanceID)
            )
                return capturedOfficer.CaptorInstanceID;

            return movable.GetOwnerInstanceID();
        }

        /// <summary>
        /// Returns whether a unit type requires an unobstructed destination.
        /// </summary>
        /// <param name="unit">The unit requesting access.</param>
        /// <param name="destinationPlanet">The planet receiving the unit.</param>
        /// <param name="game">The campaign evaluating the blockade.</param>
        /// <returns>True when an opposing blockade prevents the unit from entering.</returns>
        internal static bool IsBlockedFromDestinationByBlockade(
            IMovable unit,
            Planet destinationPlanet,
            GameRoot game
        )
        {
            return unit is Starfighter or Regiment or Building
                && BlockadeQueries.IsBlockadedFor(
                    game,
                    destinationPlanet,
                    GetMovementControlOwner(unit)
                );
        }

        /// <summary>
        /// Returns true when the unit type is allowed to finish movement at a hostile planet.
        /// </summary>
        /// <param name="movable">The unit completing movement.</param>
        /// <param name="destination">The destination container receiving the unit.</param>
        /// <returns>True if hostile arrival is a valid end state for this unit.</returns>
        internal static bool CanEnterHostileOrbit(IMovable movable, ContainerNode destination)
        {
            if (movable is Fleet)
                return true;

            string movableOwner = GetMovementControlOwner(movable);
            if (string.IsNullOrEmpty(movableOwner))
                return false;

            return (destination as Fleet)?.GetOwnerInstanceID() == movableOwner
                || (destination as CapitalShip)?.GetOwnerInstanceID() == movableOwner;
        }

        /// <summary>
        /// Returns whether a populated destination's ownership prevents a starfighter's orbital
        /// entry.
        /// </summary>
        /// <param name="starfighter">The starfighter entering orbit.</param>
        /// <param name="destination">The destination container receiving the unit.</param>
        /// <param name="destinationPlanet">The planet containing the destination.</param>
        /// <returns>True when the destination is hostile and cannot receive the unit in orbit.</returns>
        internal static bool HasStarfighterOwnerConflict(
            Starfighter starfighter,
            ContainerNode destination,
            Planet destinationPlanet
        )
        {
            string destinationOwner = destinationPlanet.GetOwnerInstanceID();
            return destinationOwner != GetMovementControlOwner(starfighter)
                && !string.IsNullOrEmpty(destinationOwner)
                && !CanEnterHostileOrbit(starfighter, destination);
        }

        /// <summary>
        /// Returns whether a unit can cross interplanetary space under its own power.
        /// A fleet needs a working hyperdrive on every completed ship accompanying it.
        /// </summary>
        /// <param name="unit">The unit attempting to travel.</param>
        /// <returns>True when the unit has a valid interplanetary movement source.</returns>
        internal static bool CanTravelBetweenPlanets(IMovable unit)
        {
            return unit switch
            {
                Starfighter fighter => fighter.GetOperationalHyperdrive() > 0,
                CapitalShip capitalShip => capitalShip.GetOperationalHyperdrive() > 0,
                Fleet fleet => CanFleetTravel(fleet, requireWorkingHyperdrive: true),
                _ => unit != null,
            };
        }

        /// <summary>
        /// Checks whether a ship or fleet can start a new journey under its own power.
        /// </summary>
        /// <param name="unit">The unit receiving the move.</param>
        /// <param name="destination">The requested destination planet.</param>
        /// <returns>True when the move can start.</returns>
        internal static bool CanStartTravel(IMovable unit, Planet destination)
        {
            Planet origin = unit?.GetParentOfType<Planet>();
            if (
                unit is not (CapitalShip or Fleet or Starfighter)
                || origin == destination
                || (
                    destination?.InstanceID is { Length: > 0 }
                    && origin?.InstanceID == destination.InstanceID
                )
                || IsManufacturingDestinationChange(unit)
                || unit.GetTransitMovement() != null
            )
                return true;

            return unit switch
            {
                CapitalShip ship => ship.GetOperationalHyperdrive() > 0,
                Fleet fleet => CanFleetTravel(fleet, requireWorkingHyperdrive: false),
                _ => !HasDisabledHyperdrives(unit),
            };
        }

        /// <summary>
        /// Determines whether loss of every rated drive strands a ship or one of a fleet's ready ships.
        /// </summary>
        /// <param name="unit">The ship or fleet to check.</param>
        /// <returns>True when disabled hyperdrives prevent departure.</returns>
        internal static bool HasDisabledHyperdrives(IMovable unit)
        {
            return unit switch
            {
                CapitalShip ship => HasDisabledHyperdrives(ship.Components),
                Fleet fleet => fleet
                    .GetOperationalCapitalShips()
                    .Any(ship => HasDisabledHyperdrives(ship.Components)),
                _ => false,
            };
        }

        /// <summary>
        /// Checks that every completed ship accompanying the fleet has a working drive.
        /// </summary>
        /// <param name="fleet">The fleet attempting to travel.</param>
        /// <param name="requireWorkingHyperdrive">Whether the fleet needs a rated drive of its own.</param>
        /// <returns>Whether the fleet meets the drive requirements for travel.</returns>
        internal static bool CanFleetTravel(Fleet fleet, bool requireWorkingHyperdrive)
        {
            bool hasWorkingHyperdrive = false;
            foreach (CapitalShip ship in fleet.GetChildren<CapitalShip>())
            {
                if (!ship.IsAtAssignedContainer())
                    continue;

                int hyperdrive = ship.GetOperationalHyperdrive();
                if (hyperdrive <= 0)
                    return false;

                if (hyperdrive > 0 && ship.CurrentHullStrength > 0)
                    hasWorkingHyperdrive = true;
            }
            return !requireWorkingHyperdrive || hasWorkingHyperdrive;
        }

        /// <summary>
        /// Checks whether the ship has rated hyperdrives and all are disabled.
        /// </summary>
        /// <param name="components">The ship's equipment.</param>
        /// <returns>Whether disabling the drives has stranded the ship.</returns>
        private static bool HasDisabledHyperdrives(ShipComponentCollection components) =>
            components.GetHyperdriveRating(operationalOnly: true) == 0
            && components.GetHyperdriveRating(operationalOnly: false) > 0;

        /// <summary>
        /// Returns the planet that contains a movement destination.
        /// </summary>
        /// <param name="destination">The destination to resolve.</param>
        /// <returns>The planet containing the destination.</returns>
        internal static Planet RequireDestinationPlanet(ContainerNode destination)
        {
            Planet destinationPlanet =
                destination as Planet ?? destination.GetParentOfType<Planet>();
            if (destinationPlanet != null)
                return destinationPlanet;

            throw new InvalidOperationException(
                $"Destination {destination.GetDisplayName()} is not at a planet location. "
                    + "All movement must resolve to a planet."
            );
        }

        /// <summary>
        /// Checks the neutral landing exception shared by diversion, production and dispatch.
        /// New manufacturing orders still require an owned surface destination.
        /// </summary>
        /// <param name="unit">The reinforcement being redirected or delivered.</param>
        /// <param name="destination">The assigned landing site.</param>
        /// <returns>True for a regiment landing on a known, empty and unclaimed world.</returns>
        internal static bool CanLandDivertedRegiment(IMovable unit, ContainerNode destination) =>
            unit is Regiment
            && destination is Planet { IsDestroyed: false, IsColonized: false } planet
            && string.IsNullOrEmpty(planet.GetOwnerInstanceID())
            && !string.IsNullOrEmpty(unit.GetOwnerInstanceID())
            && planet.WasVisitedBy(unit.GetOwnerInstanceID());
    }
}
