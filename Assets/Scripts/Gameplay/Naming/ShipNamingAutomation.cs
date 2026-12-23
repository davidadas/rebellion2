using System;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Units;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Assigns faction-specific names to eligible game entities.
    /// </summary>
    internal sealed class ShipNamingAutomation
    {
        private readonly GameRoot _game;

        /// <summary>
        /// Creates the automatic ship naming service for one campaign.
        /// </summary>
        /// <param name="game">The active game.</param>
        public ShipNamingAutomation(GameRoot game)
        {
            _game = game ?? throw new ArgumentNullException(nameof(game));
        }

        /// <summary>
        /// Assigns sequential faction names to eligible capital ships.
        /// </summary>
        /// <param name="faction">The faction whose ships should be named.</param>
        /// <returns>The number of ships named.</returns>
        internal int AssignShipNames(Faction faction)
        {
            if (faction == null)
                throw new ArgumentNullException(nameof(faction));
            if (!_game.IsFactionAIControlled(faction) && !faction.ManageNaming)
                return 0;

            int namedShipCount = 0;
            foreach (CapitalShip ship in faction.GetOwnedUnitsByType<CapitalShip>())
            {
                if (
                    ship.HasAssignedName
                    || ship.ManufacturingStatus != ManufacturingStatus.Complete
                    || string.IsNullOrWhiteSpace(ship.ShipNamePoolID)
                )
                    continue;

                if (faction.TryTakeNextShipName(ship.ShipNamePoolID, out string shipName))
                    ship.AssignName(shipName);
                else
                    ship.AssignName(faction.TakeNextGenericShipName(ship));

                namedShipCount++;
            }

            return namedShipCount;
        }
    }
}
