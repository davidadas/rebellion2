using System;
using System.Collections.Generic;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Records settled combat and officer transitions in the saved campaign statistics.
    /// </summary>
    internal sealed class CampaignStatisticsObserver : IResultObserver, IDisposable
    {
        private readonly GameRoot _game;
        private IDisposable _subscription;

        /// <summary>
        /// Creates the campaign statistics observer.
        /// </summary>
        /// <param name="game">The game owning the counters.</param>
        public CampaignStatisticsObserver(GameRoot game)
        {
            _game = game ?? throw new ArgumentNullException(nameof(game));
        }

        /// <summary>
        /// Observes results only after gameplay reactions have settled.
        /// </summary>
        /// <param name="results">The game result bus.</param>
        public void Connect(GameResultBus results)
        {
            if (results == null)
                throw new ArgumentNullException(nameof(results));
            if (_subscription != null)
                throw new InvalidOperationException("Campaign statistics are already connected.");
            _subscription = results.ObserveAll(RecordResults);
        }

        /// <summary>
        /// Stops recording results.
        /// </summary>
        public void Dispose() => _subscription?.Dispose();

        /// <summary>
        /// Records the outcomes and transitions in one settled result batch.
        /// </summary>
        /// <param name="results">The settled results in publication order.</param>
        internal void RecordResults(IReadOnlyList<GameResult> results)
        {
            Dictionary<GameObjectDestroyedResult, string> credits = new();
            foreach (GameResult result in results)
            {
                if (result is SpaceCombatResult space)
                    AddDestructionCredits(
                        credits,
                        space.Events,
                        space.AttackerOwnerInstanceID,
                        space.DefenderOwnerInstanceID
                    );
                else if (result is BombardmentResult bombardment)
                    AddDestructionCredits(
                        credits,
                        bombardment.Events,
                        bombardment.AttackerOwnerInstanceID,
                        bombardment.DefenderOwnerInstanceID
                    );
            }

            HashSet<string> destroyedShips = new(StringComparer.Ordinal);
            foreach (GameResult result in results)
            {
                switch (result)
                {
                    case SpaceCombatResult space:
                        RecordSpaceBattle(space);
                        break;
                    case PlanetaryAssaultResult assault:
                        RecordAssault(assault);
                        break;
                    case GameObjectDestroyedResult destruction:
                        RecordDestruction(destruction, credits, destroyedShips);
                        break;
                    case EvacuationLossesResult evacuation:
                        foreach (CapitalShip ship in evacuation.LostShips)
                            RecordShipLoss(ship, null, destroyedShips);
                        break;
                    case OfficerCaptureStateResult capture:
                        RecordCapture(capture);
                        break;
                    case OfficerKilledResult death:
                        RecordDeath(death);
                        break;
                }
            }
        }

        /// <summary>
        /// Records the decisive outcome of a space battle.
        /// </summary>
        /// <param name="result">The settled battle.</param>
        private void RecordSpaceBattle(SpaceCombatResult result)
        {
            if (result.WinningSide is not CombatSide winner)
                return;
            string winnerID = result.GetOwner(winner);
            string loserID = result.GetOwner(SpaceCombatResult.OpposingSide(winner).Value);
            RecordBattle(winnerID, loserID);
        }

        /// <summary>
        /// Records the outcome of an actual defended ground battle.
        /// </summary>
        /// <param name="result">The settled assault.</param>
        private void RecordAssault(PlanetaryAssaultResult result)
        {
            if (
                result.BlockedByShields
                || result.InitialAttackerRegimentCount <= 0
                || result.InitialDefenderRegimentCount <= 0
            )
                return;
            RecordBattle(
                result.Success ? result.AttackerOwnerInstanceID : result.DefenderOwnerInstanceID,
                result.Success ? result.DefenderOwnerInstanceID : result.AttackerOwnerInstanceID
            );
        }

        /// <summary>
        /// Credits a decisive battle to its distinct participating factions.
        /// </summary>
        /// <param name="winnerID">The winning faction.</param>
        /// <param name="loserID">The losing faction.</param>
        private void RecordBattle(string winnerID, string loserID)
        {
            if (
                string.IsNullOrEmpty(winnerID)
                || string.IsNullOrEmpty(loserID)
                || winnerID == loserID
            )
                return;
            _game.CampaignStatistics.ForFaction(winnerID).BattlesWon++;
            _game.CampaignStatistics.ForFaction(loserID).BattlesLost++;
        }

        /// <summary>
        /// Associates combat losses with the opposing faction.
        /// </summary>
        /// <param name="credits">The destruction credits to update.</param>
        /// <param name="events">The combat's resulting events.</param>
        /// <param name="attackerID">The attacking faction.</param>
        /// <param name="defenderID">The defending faction.</param>
        private static void AddDestructionCredits(
            Dictionary<GameObjectDestroyedResult, string> credits,
            IEnumerable<GameResult> events,
            string attackerID,
            string defenderID
        )
        {
            foreach (GameResult item in events ?? Array.Empty<GameResult>())
            {
                if (
                    item is not GameObjectDestroyedResult { DestroyedObject: CapitalShip ship } loss
                )
                    continue;
                string ownerID = ship.GetOwnerInstanceID();
                if (ownerID == attackerID && !string.IsNullOrEmpty(defenderID))
                    credits[loss] = defenderID;
                else if (ownerID == defenderID && !string.IsNullOrEmpty(attackerID))
                    credits[loss] = attackerID;
            }
        }

        /// <summary>
        /// Records a destroyed capital ship and its credited destroyer.
        /// </summary>
        /// <param name="result">The destruction event.</param>
        /// <param name="credits">The combat-derived destruction credits.</param>
        /// <param name="destroyedShips">Ships already recorded in this batch.</param>
        private void RecordDestruction(
            GameObjectDestroyedResult result,
            Dictionary<GameObjectDestroyedResult, string> credits,
            HashSet<string> destroyedShips
        )
        {
            if (result.DestroyedObject is not CapitalShip ship)
                return;
            string destroyerID = result.DestroyedBy switch
            {
                Faction faction => faction.InstanceID,
                ISceneNode node => node.GetOwnerInstanceID(),
                _ => null,
            };
            if (string.IsNullOrEmpty(destroyerID))
                credits.TryGetValue(result, out destroyerID);
            RecordShipLoss(ship, destroyerID, destroyedShips);
        }

        /// <summary>
        /// Records a ship loss once per settled batch.
        /// </summary>
        /// <param name="ship">The lost capital ship.</param>
        /// <param name="destroyerID">The responsible faction, if known.</param>
        /// <param name="recorded">Ships already recorded in this batch.</param>
        private void RecordShipLoss(CapitalShip ship, string destroyerID, HashSet<string> recorded)
        {
            if (
                ship == null
                || string.IsNullOrEmpty(ship.InstanceID)
                || !recorded.Add(ship.InstanceID)
            )
                return;
            string ownerID = ship.GetOwnerInstanceID();
            if (!string.IsNullOrEmpty(ownerID))
                _game.CampaignStatistics.ForFaction(ownerID).ShipsLost++;
            if (!string.IsNullOrEmpty(destroyerID) && destroyerID != ownerID)
                _game.CampaignStatistics.ForFaction(destroyerID).ShipsDestroyed++;
        }

        /// <summary>
        /// Counts new capture transitions and clears released officers.
        /// </summary>
        /// <param name="result">The capture-state transition.</param>
        private void RecordCapture(OfficerCaptureStateResult result)
        {
            Officer officer = result.TargetOfficer;
            if (officer == null || string.IsNullOrEmpty(officer.InstanceID))
                return;
            Dictionary<string, bool> captured = _game.CampaignStatistics.CapturedOfficers;
            if (!result.IsCaptured)
            {
                captured.Remove(officer.InstanceID);
                return;
            }
            if (!captured.TryAdd(officer.InstanceID, true))
                return;
            string ownerID = officer.GetOwnerInstanceID();
            if (!string.IsNullOrEmpty(ownerID))
                _game.CampaignStatistics.ForFaction(ownerID).OfficersCaptured++;
        }

        /// <summary>
        /// Counts an officer's death once.
        /// </summary>
        /// <param name="result">The officer's death.</param>
        private void RecordDeath(OfficerKilledResult result)
        {
            Officer officer = result.TargetOfficer;
            if (officer == null || string.IsNullOrEmpty(officer.InstanceID))
                return;
            CampaignStatistics statistics = _game.CampaignStatistics;
            statistics.CapturedOfficers.Remove(officer.InstanceID);
            if (!statistics.KilledOfficers.TryAdd(officer.InstanceID, true))
                return;
            string ownerID = officer.GetOwnerInstanceID();
            if (!string.IsNullOrEmpty(ownerID))
                statistics.ForFaction(ownerID).OfficersKilled++;
        }
    }
}
