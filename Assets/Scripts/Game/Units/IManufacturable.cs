using System;
using System.Collections.Generic;
using Rebellion.SceneGraph;

namespace Rebellion.Game.Units
{
    public enum ManufacturingStatus
    {
        Building,
        Delivering,
        Complete,
    }

    public enum ManufacturingType
    {
        None,
        Ship,
        Building,
        Troop,
    }

    /// <summary>
    /// Interface for manufacturable objects with default properties and methods.
    /// <remarks>
    /// Manufacturable objects can be constructed, maintained, and researched and include
    /// objects like ships, buildings, and troops.
    /// </remarks>
    /// </summary>
    public interface IManufacturable : IMovable
    {
        // Construction Info.
        public int ConstructionCost { get; set; }
        public int MaintenanceCost { get; set; }
        public bool IsAutoscrapRequested { get; set; }
        public int BaseBuildSpeed { get; set; }
        public List<string> ManufacturingFactionInstanceIDs { get; set; }

        // Research Info.
        public int ResearchOrder { get; set; }
        public int ResearchDifficulty { get; set; }

        // Manufacturing Info.
        public string ProducerOwnerID { get; set; }
        public string ProducerPlanetID { get; set; }
        public string ManufacturingDestinationID { get; set; }
        public long ManufacturingQueueSequence { get; set; }
        public int ManufacturingProgress { get; set; }
        public ManufacturingStatus ManufacturingStatus { get; set; }

        /// <summary>
        /// Resolves the requested system or fleet while it still contains the assigned carrier.
        /// A carrier that has split away becomes the delivery target in its own right.
        /// </summary>
        /// <returns>The current delivery target, or null after detachment.</returns>
        public ISceneNode GetManufacturingDestination()
        {
            ISceneNode assigned = GetParent();
            ISceneNode group = assigned?.GetParent();
            return
                ManufacturingDestinationID != null
                && group?.InstanceID == ManufacturingDestinationID
                ? group
                : assigned;
        }

        /// <summary>
        /// Records the selected destination when it differs from the item's assigned container.
        /// </summary>
        /// <param name="destination">The destination selected for the item.</param>
        public void RecordManufacturingDestination(ISceneNode destination)
        {
            string destinationId = destination.InstanceID;
            ManufacturingDestinationID =
                destinationId == GetParent()?.InstanceID ? null : destinationId;
        }

        /// <summary>
        /// Copies the item's production state to another instance.
        /// </summary>
        /// <param name="destination">The copied item receiving the manufacturing state.</param>
        public void CopyManufacturingStateTo(IManufacturable destination)
        {
            destination.ProducerOwnerID = ProducerOwnerID;
            destination.ProducerPlanetID = ProducerPlanetID;
            destination.ManufacturingDestinationID = ManufacturingDestinationID;
            destination.ManufacturingQueueSequence = ManufacturingQueueSequence;
            destination.ManufacturingProgress = ManufacturingProgress;
            destination.ManufacturingStatus = ManufacturingStatus;
        }

        /// <summary>
        /// Returns the construction cost of the manufacturable.
        /// </summary>
        /// <returns>The construction cost of the manufacturable.</returns>
        public int GetConstructionCost()
        {
            return ConstructionCost;
        }

        /// <summary>
        /// Returns the maintenance cost of the manufacturable.
        /// </summary>
        /// <returns>The maintenance cost of the manufacturable.</returns>
        public int GetMaintenanceCost()
        {
            return MaintenanceCost;
        }

        /// <summary>
        /// Returns the position in the research unlock sequence for this unit's manufacturing type.
        /// 0 = available at game start without research.
        /// </summary>
        /// <returns>Research unlock order index (0 = no research needed).</returns>
        public int GetResearchOrder()
        {
            return ResearchOrder;
        }

        /// <summary>
        /// Returns the accumulated research capacity cost required to unlock this unit.
        /// </summary>
        /// <returns>Total research capacity cost to unlock.</returns>
        public int GetResearchDifficulty()
        {
            return ResearchDifficulty;
        }

        /// <summary>
        /// Returns the manufacturing progress of the manufacturable.
        /// </summary>
        /// <returns>The manufacturing progress of the manufacturable.</returns>
        public int GetManufacturingProgress()
        {
            return ManufacturingProgress;
        }

        /// <summary>
        /// Increments the manufacturing progress of the manufacturable.
        /// </summary>
        /// <param name="progress">The amount to increment the progress by.</param>
        /// <returns>The new manufacturing progress of the manufacturable.</returns>
        public int IncrementManufacturingProgress(int progress)
        {
            ManufacturingProgress += progress;
            return ManufacturingProgress;
        }

        /// <summary>
        /// Returns the base build speed of the manufacturable.
        /// </summary>
        /// <returns></returns>
        public bool IsManufacturingComplete()
        {
            return GetConstructionCost() <= GetManufacturingProgress();
        }

        /// <summary>
        /// Returns the manufacturing type of the manufacturable.
        /// </summary>
        /// <returns>The manufacturing type of the manufacturable.</returns>
        public ManufacturingType GetManufacturingType();

        /// <summary>
        /// Returns the manufacturing status of the manufacturable.
        /// </summary>
        /// <returns>The manufacturing status of the manufacturable.</returns>
        public ManufacturingStatus GetManufacturingStatus()
        {
            return ManufacturingStatus;
        }

        /// <summary>
        /// Returns whether the specified faction may manufacture this definition.
        /// </summary>
        /// <param name="manufacturable">Definition whose manufacturing access should be checked.</param>
        /// <param name="factionInstanceID">Faction whose manufacturing access should be checked.</param>
        /// <returns>True when the definition is available to that faction.</returns>
        public static bool CanBeManufacturedBy(
            IManufacturable manufacturable,
            string factionInstanceID
        )
        {
            return manufacturable.ManufacturingFactionInstanceIDs?.Contains(factionInstanceID)
                != false;
        }

        /// <summary>
        /// Sets the manufacturing status of the manufacturable.
        /// </summary>
        /// <param name="status">The new manufacturing status.</param>
        /// <exception cref="InvalidOperationException">Thrown when the status is invalid.</exception>
        public void SetManufacturingStatus(ManufacturingStatus status)
        {
            if (
                (
                    GetManufacturingStatus() == ManufacturingStatus.Delivering
                    && status == ManufacturingStatus.Building
                )
                || (
                    GetManufacturingStatus() == ManufacturingStatus.Complete
                    && status != ManufacturingStatus.Complete
                )
            )
            {
                throw new InvalidOperationException(
                    $"Invalid manufacturing status transition from '{GetManufacturingStatus()}' to '{status}'."
                );
            }

            ManufacturingStatus = status;
        }
    }
}
