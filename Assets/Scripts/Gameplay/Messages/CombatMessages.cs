using System.Collections.Generic;
using System.Linq;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Messages;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Builds fleet battle, bombardment and planetary assault reports.
    /// </summary>
    internal sealed class CombatMessages
    {
        private readonly MessageComposer _composer;

        /// <summary>
        /// Uses the message definitions for the current campaign.
        /// </summary>
        /// <param name="composer">Shared definition selection and message formatting.</param>
        internal CombatMessages(MessageComposer composer)
        {
            _composer = composer;
        }

        /// <summary>
        /// Adds combat messages.
        /// </summary>
        /// <param name="battles">The battles.</param>
        /// <param name="bombardments">The bombardments.</param>
        /// <param name="assaults">The assaults.</param>
        /// <param name="game">The game.</param>
        /// <param name="deliveries">The deliveries.</param>
        internal void AddCombatMessages(
            IEnumerable<SpaceCombatResult> battles,
            IEnumerable<BombardmentResult> bombardments,
            IEnumerable<PlanetaryAssaultResult> assaults,
            GameRoot game,
            ICollection<MessageDelivery> deliveries
        )
        {
            foreach (SpaceCombatResult result in battles)
            {
                Faction attacker = GetCombatFaction(game, GetOwnerID(result, CombatSide.Attacker));
                Faction defender = GetCombatFaction(game, GetOwnerID(result, CombatSide.Defender));
                AddCombatDelivery(
                    deliveries,
                    attacker,
                    CreateSpaceBattle(attacker, result, defender, game)
                );
                if (defender?.InstanceID != attacker?.InstanceID)
                    AddCombatDelivery(
                        deliveries,
                        defender,
                        CreateSpaceBattle(defender, result, attacker, game)
                    );
            }

            foreach (BombardmentResult result in bombardments)
            {
                if (result?.AttackingFaction == null || result.Planet == null)
                    continue;
                Faction defender = GetCombatFaction(game, GetBombardmentDefenderID(result));
                AddCombatDelivery(
                    deliveries,
                    result.AttackingFaction,
                    CreateBombardment(result.AttackingFaction, result, defender)
                );
                if (defender?.InstanceID != result.AttackingFaction.InstanceID)
                    AddCombatDelivery(
                        deliveries,
                        defender,
                        CreateBombardment(defender, result, defender)
                    );
            }

            foreach (PlanetaryAssaultResult result in assaults)
            {
                if (result?.AttackingFaction == null || result.Planet == null)
                    continue;
                Faction defender =
                    result.OwnershipChange?.PreviousOwner
                    ?? GetCombatFaction(game, result.Planet.OwnerInstanceID);
                AddCombatDelivery(
                    deliveries,
                    result.AttackingFaction,
                    CreateAssault(result.AttackingFaction, result, defender)
                );
                if (defender?.InstanceID != result.AttackingFaction.InstanceID)
                    AddCombatDelivery(
                        deliveries,
                        defender,
                        CreateAssault(defender, result, defender)
                    );
            }
        }

        /// <summary>
        /// Creates space battle.
        /// </summary>
        /// <param name="faction">The faction.</param>
        /// <param name="result">The result.</param>
        /// <param name="opponent">The opponent.</param>
        /// <param name="game">The game.</param>
        /// <returns>The created space battle.</returns>
        private MessageDelivery CreateSpaceBattle(
            Faction faction,
            SpaceCombatResult result,
            Faction opponent,
            GameRoot game
        )
        {
            if (result == null)
                return null;
            MessageResultOutcome outcome = GetOutcome(faction, result);
            if (outcome == MessageResultOutcome.None)
                return null;

            MessageDefinition definition = _composer.GetDefinition(
                MessageResultType.SpaceBattle,
                outcome
            );
            Dictionary<string, string> values = new Dictionary<string, string>
            {
                { "faction", faction?.GetDisplayName() ?? string.Empty },
                { "opponent", opponent?.GetDisplayName() ?? string.Empty },
                { "system", result.Planet?.GetDisplayName() ?? string.Empty },
                { "factionOutcome", GetSideOutcome(faction, result).ToString() },
                { "opponentOutcome", GetSideOutcome(opponent, result).ToString() },
                {
                    "retreatSystem",
                    GetPlanetName(game, GetRetreatPlanetInstanceID(faction, result))
                },
                {
                    "opponentRetreatSystem",
                    GetPlanetName(game, GetRetreatPlanetInstanceID(opponent, result))
                },
            };
            MessageDelivery message = BuildCombatMessage(definition, faction, values);
            SetCombatLocation(message, result.Planet, GetFleet(faction, result));
            SetCombatReport(message, result, faction);
            return message;
        }

        /// <summary>
        /// Creates bombardment.
        /// </summary>
        /// <param name="faction">The faction.</param>
        /// <param name="result">The result.</param>
        /// <param name="targetFaction">The target faction.</param>
        /// <returns>The created bombardment.</returns>
        private MessageDelivery CreateBombardment(
            Faction faction,
            BombardmentResult result,
            Faction targetFaction
        )
        {
            MessageDefinition definition = _composer.GetDefinition(
                MessageResultType.Bombardment,
                GetBombardmentOutcome(result),
                GetBombardmentOwnership(result),
                planetDestroyed: result.PlanetDestroyed
            );
            MessageDelivery message = BuildCombatMessage(
                definition,
                faction,
                CombatValues(result.AttackingFaction, targetFaction, result.Planet)
            );
            MessageComposer.WithAdvisorNotification(
                message,
                faction?.InstanceID == result.AttackingFaction?.InstanceID
                    ? AdvisorNotificationType.None
                    : AdvisorNotificationType.Bombardment
            );
            SetCombatLocation(message, result.Planet, result.Planet);
            SetCombatReport(message, result, faction);
            return message;
        }

        /// <summary>
        /// Creates assault.
        /// </summary>
        /// <param name="faction">The faction.</param>
        /// <param name="result">The result.</param>
        /// <param name="targetFaction">The target faction.</param>
        /// <returns>The created assault.</returns>
        private MessageDelivery CreateAssault(
            Faction faction,
            PlanetaryAssaultResult result,
            Faction targetFaction
        )
        {
            MessageDefinition definition = _composer.GetDefinition(
                MessageResultType.PlanetaryAssault,
                result.Success ? MessageResultOutcome.Success : MessageResultOutcome.Failed,
                GetAssaultOwnership(result)
            );
            MessageDelivery message = BuildCombatMessage(
                definition,
                faction,
                CombatValues(result.AttackingFaction, targetFaction, result.Planet),
                result.AttackingFaction
            );
            MessageComposer.WithAdvisorNotification(
                message,
                faction?.InstanceID == result.AttackingFaction?.InstanceID
                    ? AdvisorNotificationType.None
                    : AdvisorNotificationType.PlanetaryAssault
            );
            SetCombatLocation(message, result.Planet, result.Planet);
            SetCombatReport(message, result, faction);
            return message;
        }

        /// <summary>
        /// Builds combat message.
        /// </summary>
        /// <param name="definition">The definition.</param>
        /// <param name="faction">The faction.</param>
        /// <param name="values">The values.</param>
        /// <param name="imageFaction">The image faction.</param>
        /// <returns>The constructed combat message.</returns>
        private MessageDelivery BuildCombatMessage(
            MessageDefinition definition,
            Faction faction,
            Dictionary<string, string> values,
            Faction imageFaction = null
        )
        {
            MessageDelivery message = _composer.Templates.Build(
                definition,
                faction,
                values,
                imageFaction
            );
            return MessageComposer.WithAdvisorNotification(
                message,
                AdvisorNotificationPolicy.GetDefault(definition?.ResultType)
            );
        }

        /// <summary>
        /// Gets outcome.
        /// </summary>
        /// <param name="faction">The faction.</param>
        /// <param name="result">The result.</param>
        /// <returns>The requested outcome.</returns>
        private static MessageResultOutcome GetOutcome(Faction faction, SpaceCombatResult result)
        {
            if (result.Winner == SpaceCombatResult.BattleOutcome.Draw)
                return MessageResultOutcome.Stalemate;
            if (GetSide(faction, result) is not CombatSide side)
                return MessageResultOutcome.None;
            return result.WinningSide == side
                ? MessageResultOutcome.Victory
                : MessageResultOutcome.Defeat;
        }

        /// <summary>
        /// Gets side.
        /// </summary>
        /// <param name="faction">The faction.</param>
        /// <param name="result">The result.</param>
        /// <returns>The requested side.</returns>
        private static CombatSide? GetSide(Faction faction, SpaceCombatResult result)
        {
            if (faction?.InstanceID == GetOwnerID(result, CombatSide.Attacker))
                return CombatSide.Attacker;
            if (faction?.InstanceID == GetOwnerID(result, CombatSide.Defender))
                return CombatSide.Defender;
            return null;
        }

        /// <summary>
        /// Gets side outcome.
        /// </summary>
        /// <param name="faction">The faction.</param>
        /// <param name="result">The result.</param>
        /// <returns>The requested side outcome.</returns>
        private static SpaceCombatResult.SideOutcome GetSideOutcome(
            Faction faction,
            SpaceCombatResult result
        ) => result.GetOutcome(GetSide(faction, result));

        /// <summary>
        /// Returns the recorded withdrawal destination for one battle perspective.
        /// </summary>
        /// <param name="faction">The faction.</param>
        /// <param name="result">The result.</param>
        /// <returns>The requested retreat planet instance id.</returns>
        private static string GetRetreatPlanetInstanceID(
            Faction faction,
            SpaceCombatResult result
        ) =>
            GetSide(faction, result) switch
            {
                CombatSide.Attacker => result.AttackerRetreatPlanetInstanceID,
                CombatSide.Defender => result.DefenderRetreatPlanetInstanceID,
                _ => null,
            };

        /// <summary>
        /// Resolves a recorded planet ID for display without inferring combat state.
        /// </summary>
        /// <param name="game">The game.</param>
        /// <param name="planetInstanceID">The planet instance id.</param>
        /// <returns>The requested planet name.</returns>
        private static string GetPlanetName(GameRoot game, string planetInstanceID) =>
            game.GetSceneNodeByInstanceID<Planet>(planetInstanceID)?.GetDisplayName()
            ?? string.Empty;

        /// <summary>
        /// Gets fleet.
        /// </summary>
        /// <param name="faction">The faction.</param>
        /// <param name="result">The result.</param>
        /// <returns>The requested fleet.</returns>
        private static Fleet GetFleet(Faction faction, SpaceCombatResult result) =>
            GetSide(faction, result) switch
            {
                CombatSide.Attacker => result.AttackerFleet,
                CombatSide.Defender => result.DefenderFleet,
                _ => null,
            };

        /// <summary>
        /// Gets owner id.
        /// </summary>
        /// <param name="result">The result.</param>
        /// <param name="side">The side.</param>
        /// <returns>The requested owner id.</returns>
        private static string GetOwnerID(SpaceCombatResult result, CombatSide side)
        {
            string ownerID = result?.GetOwner(side);
            if (!string.IsNullOrEmpty(ownerID))
                return ownerID;

            Fleet fleet = side switch
            {
                CombatSide.Attacker => result?.AttackerFleet,
                CombatSide.Defender => result?.DefenderFleet,
                _ => null,
            };
            return fleet?.GetOwnerInstanceID();
        }

        /// <summary>
        /// Gets bombardment outcome.
        /// </summary>
        /// <param name="result">The result.</param>
        /// <returns>The requested bombardment outcome.</returns>
        private static MessageResultOutcome GetBombardmentOutcome(BombardmentResult result)
        {
            if (
                result.PlanetDestroyed
                || result.HeadquartersDestroyed
                || result.EnergyCapacityDamage > 0
                || result.RawResourceDamage > 0
                || result.DestroyedBuildings.Any()
                || result.DestroyedRegiments.Any()
            )
                return MessageResultOutcome.TargetLosses;
            return result.DestroyedCapitalShips.Any() || result.AttackerShipDamage.Any()
                ? MessageResultOutcome.AttackerLosses
                : MessageResultOutcome.NoLosses;
        }

        /// <summary>
        /// Gets bombardment ownership.
        /// </summary>
        /// <param name="result">The result.</param>
        /// <returns>The requested bombardment ownership.</returns>
        private static MessagePlanetOwnership GetBombardmentOwnership(BombardmentResult result) =>
            Ownership(GetBombardmentDefenderID(result));

        /// <summary>
        /// Resolves the defending owner captured before bombardment changed planetary control.
        /// </summary>
        /// <param name="result">The bombardment whose defending faction is required.</param>
        /// <returns>The captured defender ID, with ownership-state fallbacks for older results.</returns>
        private static string GetBombardmentDefenderID(BombardmentResult result) =>
            !string.IsNullOrEmpty(result?.DefenderOwnerInstanceID) ? result.DefenderOwnerInstanceID
            : result?.OwnershipChange != null ? result.OwnershipChange.PreviousOwner?.InstanceID
            : result?.Planet?.OwnerInstanceID;

        /// <summary>
        /// Gets assault ownership.
        /// </summary>
        /// <param name="result">The result.</param>
        /// <returns>The requested assault ownership.</returns>
        private static MessagePlanetOwnership GetAssaultOwnership(PlanetaryAssaultResult result) =>
            result?.OwnershipChange != null
                ? Ownership(result.OwnershipChange.PreviousOwner?.InstanceID)
                : Ownership(result?.Planet?.OwnerInstanceID);

        /// <summary>
        /// Classifies a planet by whether it has an owner.
        /// </summary>
        /// <param name="ownerID">The owner id.</param>
        /// <returns>Owned when an owner ID is present; otherwise neutral.</returns>
        private static MessagePlanetOwnership Ownership(string ownerID) =>
            string.IsNullOrEmpty(ownerID)
                ? MessagePlanetOwnership.Neutral
                : MessagePlanetOwnership.Owned;

        /// <summary>
        /// Builds template values describing combat participants and location.
        /// </summary>
        /// <param name="attacker">The attacker.</param>
        /// <param name="target">The target.</param>
        /// <param name="planet">The planet.</param>
        /// <returns>The combat message template values.</returns>
        private static Dictionary<string, string> CombatValues(
            Faction attacker,
            Faction target,
            Planet planet
        ) =>
            new Dictionary<string, string>
            {
                { "faction", attacker?.GetDisplayName() ?? string.Empty },
                { "target", target?.GetDisplayName() ?? string.Empty },
                { "system", planet?.GetDisplayName() ?? string.Empty },
            };

        /// <summary>
        /// Sets combat location.
        /// </summary>
        /// <param name="message">The message.</param>
        /// <param name="planet">The planet.</param>
        /// <param name="target">The target.</param>
        private static void SetCombatLocation(
            MessageDelivery message,
            Planet planet,
            IGameEntity target
        )
        {
            if (message == null)
                return;
            message.Message.EventLocationInstanceID = planet?.InstanceID;
            message.Message.NavigationTargetInstanceID = target?.InstanceID ?? planet?.InstanceID;
        }

        /// <summary>
        /// Creates the combat report delivered by a combat-result delivery.
        /// </summary>
        /// <param name="delivery">The prepared delivery that receives the combat report.</param>
        /// <param name="result">The completed combat result to capture.</param>
        /// <param name="recipient">The faction whose perspective the report represents.</param>
        private static void SetCombatReport(
            MessageDelivery delivery,
            GameResult result,
            Faction recipient
        )
        {
            if (delivery == null)
                return;

            delivery.ExistingMessage = CombatReport.Capture(
                result,
                recipient?.InstanceID,
                delivery.Message.Title,
                delivery.Message.Body
            );
        }

        /// <summary>
        /// Adds combat delivery.
        /// </summary>
        /// <param name="deliveries">The deliveries.</param>
        /// <param name="faction">The faction.</param>
        /// <param name="message">The message.</param>
        private void AddCombatDelivery(
            ICollection<MessageDelivery> deliveries,
            Faction faction,
            MessageDelivery message
        ) => MessageComposer.AddDelivery(deliveries, faction, message);

        /// <summary>
        /// Gets combat faction.
        /// </summary>
        /// <param name="game">The game.</param>
        /// <param name="instanceID">The instance id.</param>
        /// <returns>The requested combat faction.</returns>
        private static Faction GetCombatFaction(GameRoot game, string instanceID) =>
            string.IsNullOrEmpty(instanceID)
                ? null
                : game.GetFactions().FirstOrDefault(faction => faction.InstanceID == instanceID);
    }
}
