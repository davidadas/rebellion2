using System.Collections.Generic;
using Rebellion.Game;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Identifies a fleet encounter waiting for space-combat resolution.
    /// </summary>
    internal sealed class SpaceCombatDecision
    {
        public List<string> AttackerFleetInstanceIDs { get; set; } = new List<string>();
        public List<string> DefenderFleetInstanceIDs { get; set; } = new List<string>();
        public string AttackerOwnerInstanceID { get; set; }
        public string DefenderOwnerInstanceID { get; set; }
        public string PlanetInstanceID { get; set; }
        public bool? AttackerRetreatResponse { get; set; }
        public bool? DefenderRetreatResponse { get; set; }
        public bool AttackerTakeCommand { get; set; }
        public bool DefenderTakeCommand { get; set; }
        public string TacticalBattleID { get; set; }
        public uint TacticalSeed { get; set; }
        public int TacticalScenerySeed { get; set; }

        /// <summary>
        /// Checks whether a faction owns either side of the encounter.
        /// </summary>
        /// <param name="factionID">The faction sending a response.</param>
        /// <returns>True for the attacking or defending faction.</returns>
        internal bool IsParticipant(string factionID) =>
            factionID == AttackerOwnerInstanceID || factionID == DefenderOwnerInstanceID;

        /// <summary>
        /// Records a response or restores a side's previous choice if resolution failed.
        /// </summary>
        /// <param name="attacker">Whether the response belongs to the attacker.</param>
        /// <param name="retreat">The withdrawal choice, or null when no response was submitted.</param>
        /// <param name="takeCommand">Whether the side requested tactical control.</param>
        internal void SetResponse(bool attacker, bool? retreat, bool takeCommand)
        {
            if (attacker)
            {
                AttackerRetreatResponse = retreat;
                AttackerTakeCommand = takeCommand;
            }
            else
            {
                DefenderRetreatResponse = retreat;
                DefenderTakeCommand = takeCommand;
            }
        }

        /// <summary>
        /// Checks whether a human participant still needs to respond.
        /// </summary>
        /// <param name="game">The campaign providing the current faction controllers.</param>
        /// <returns>True while a human player has no recorded response.</returns>
        internal bool IsWaitingForResponse(GameRoot game) =>
            game.GetFactionPlayer(AttackerOwnerInstanceID)?.ControllerType
                == PlayerControllerType.Human
                && !AttackerRetreatResponse.HasValue
            || game.GetFactionPlayer(DefenderOwnerInstanceID)?.ControllerType
                == PlayerControllerType.Human
                && !DefenderRetreatResponse.HasValue;
    }
}
