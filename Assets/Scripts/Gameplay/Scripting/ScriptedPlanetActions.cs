using System;
using System.Collections.Generic;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Results;
using Rebellion.Game.Scripting;
using Rebellion.Util.Random;

namespace Rebellion.Gameplay.Scripting
{
    /// <summary>
    /// Applies scripted changes to planetary resources and popular support.
    /// </summary>
    internal static class ScriptedPlanetActions
    {
        /// <summary>
        /// Applies one signed adjustment to every resolved planet.
        /// </summary>
        /// <param name="action">The authored action definition.</param>
        /// <param name="context">The current action execution context.</param>
        /// <param name="category">The changed planet value's result category.</param>
        /// <param name="getValue">Reads the selected planet value.</param>
        /// <param name="setValue">Writes the selected planet value.</param>
        private static void Execute(
            ChangePlanetValueAction action,
            GameActionContext context,
            PlanetChangeCategory category,
            Func<Planet, int> getValue,
            Action<Planet, int> setValue
        )
        {
            bool hasAmount =
                action.Amount.HasValue
                || !string.IsNullOrWhiteSpace(action.AmountBinding)
                || action.RollInteger != null;
            if ((hasAmount ? 1 : 0) + (action.PercentOfCurrent.HasValue ? 1 : 0) != 1)
                throw new InvalidOperationException(
                    $"{action.GetType().Name} requires exactly one amount or percentage adjustment."
                );

            List<GameResult> results = new List<GameResult>();
            foreach (
                Planet planet in PlanetActionTargets.Resolve(
                    action.PlanetInstanceID,
                    action.PlanetBinding,
                    action.Selectors,
                    context,
                    action.GetType().Name
                )
            )
            {
                int oldValue = getValue(planet);
                int adjustment = hasAmount
                    ? GameActionNumericValue.ResolveInteger(
                        action.Amount,
                        action.AmountBinding,
                        action.RollInteger,
                        context,
                        action.GetType().Name,
                        "Amount"
                    )
                    : checked(oldValue * action.PercentOfCurrent.Value / 100);
                int newValue = Math.Max(0, checked(oldValue + adjustment));
                setValue(planet, newValue);
                results.Add(
                    PlanetActionResults.Create(context.Game, planet, category, oldValue, newValue)
                );
            }
            context.Record(results);
        }

        /// <summary>
        /// Applies the authored support change to every resolved planet.
        /// </summary>
        /// <param name="action">The authored action definition.</param>
        /// <param name="context">The current action execution context.</param>
        internal static void Execute(ChangePopularSupportAction action, GameActionContext context)
        {
            Faction faction = PopularSupportChange.ResolveFaction(
                context.Game,
                action.FactionInstanceID,
                "ChangePopularSupport"
            );
            bool hasAmount =
                action.Amount.HasValue
                || !string.IsNullOrWhiteSpace(action.AmountBinding)
                || action.RollInteger != null;
            if ((hasAmount ? 1 : 0) + (action.PercentOfCurrent.HasValue ? 1 : 0) != 1)
                throw new InvalidOperationException(
                    "ChangePopularSupport requires exactly one amount or percentage adjustment."
                );

            foreach (
                Planet planet in PlanetActionTargets.Resolve(
                    action.PlanetInstanceID,
                    action.PlanetBinding,
                    action.Selectors,
                    context,
                    "ChangePopularSupport"
                )
            )
            {
                int oldValue = planet.GetPopularSupport(action.FactionInstanceID);
                int adjustment = hasAmount
                    ? GameActionNumericValue.ResolveInteger(
                        action.Amount,
                        action.AmountBinding,
                        action.RollInteger,
                        context,
                        "ChangePopularSupport",
                        "Amount"
                    )
                    : checked(oldValue * action.PercentOfCurrent.Value / 100);
                PopularSupportChange.Apply(
                    context,
                    planet,
                    faction,
                    checked(oldValue + adjustment)
                );
            }
        }

        /// <summary>
        /// Sets the authored faction support on every resolved planet.
        /// </summary>
        /// <param name="action">The authored action definition.</param>
        /// <param name="context">The current action execution context.</param>
        internal static void Execute(SetPopularSupportAction action, GameActionContext context)
        {
            Faction faction = PopularSupportChange.ResolveFaction(
                context.Game,
                action.FactionInstanceID,
                "SetPopularSupport"
            );
            int support = GameActionNumericValue.ResolveInteger(
                action.Support,
                action.SupportBinding,
                action.RollInteger,
                context,
                "SetPopularSupport",
                "Support"
            );
            foreach (
                Planet planet in PlanetActionTargets.Resolve(
                    action.PlanetInstanceID,
                    action.PlanetBinding,
                    action.Selectors,
                    context,
                    "SetPopularSupport"
                )
            )
                PopularSupportChange.Apply(context, planet, faction, support);
        }

        /// <summary>
        /// Randomly reduces planet resources while enforcing the minimum total loss.
        /// </summary>
        /// <param name="action">The authored action definition.</param>
        /// <param name="context">The current action execution context.</param>
        internal static void Execute(DamagePlanetResourcesAction action, GameActionContext context)
        {
            GameRoot game = context.Game;
            Planet planet = !string.IsNullOrWhiteSpace(action.PlanetBinding)
                ? context.Evaluation?.GetBindingReference<Planet>(action.PlanetBinding)
                : game.GetSceneNodeByInstanceID<Planet>(
                    action.PlanetInstanceID,
                    includeDisabled: true
                );
            if (planet == null)
                throw new InvalidOperationException("DamagePlanetResources requires a planet.");

            double probability = GameActionNumericValue.ResolveDouble(
                action.LossProbabilityPerResource,
                action.ProbabilityBinding,
                action.RollDouble,
                context,
                "DamagePlanetResources",
                "LossProbabilityPerResource"
            );
            if (double.IsNaN(probability) || probability < 0 || probability > 1)
                throw new InvalidOperationException(
                    "DamagePlanetResources.LossProbabilityPerResource must be between zero and one."
                );
            if (action.MinimumTotalLoss < 0)
                throw new InvalidOperationException(
                    "DamagePlanetResources.MinimumTotalLoss cannot be negative."
                );

            int previousRawResourceNodes = planet.NumRawResourceNodes;
            int previousEnergyCapacity = planet.EnergyCapacity;
            int availableResources = previousRawResourceNodes + previousEnergyCapacity;
            if (availableResources == 0)
                return;

            int rawResourceLoss = RollLoss(previousRawResourceNodes, probability, context.Random);
            int energyLoss = RollLoss(previousEnergyCapacity, probability, context.Random);
            int requiredLoss = Math.Min(action.MinimumTotalLoss, availableResources);
            int remainingRequiredLoss = requiredLoss - rawResourceLoss - energyLoss;
            if (remainingRequiredLoss > 0)
            {
                int additionalRawResourceLoss = Math.Min(
                    remainingRequiredLoss,
                    previousRawResourceNodes - rawResourceLoss
                );
                rawResourceLoss += additionalRawResourceLoss;
                remainingRequiredLoss -= additionalRawResourceLoss;
                energyLoss += Math.Min(remainingRequiredLoss, previousEnergyCapacity - energyLoss);
            }

            planet.NumRawResourceNodes = previousRawResourceNodes - rawResourceLoss;
            planet.EnergyCapacity = previousEnergyCapacity - energyLoss;
            context.Record(
                PlanetActionResults.Create(
                    game,
                    planet,
                    PlanetChangeCategory.RawMaterial,
                    previousRawResourceNodes,
                    planet.NumRawResourceNodes
                )
            );
            context.Record(
                PlanetActionResults.Create(
                    game,
                    planet,
                    PlanetChangeCategory.Energy,
                    previousEnergyCapacity,
                    planet.EnergyCapacity
                )
            );
        }

        /// <summary>
        /// Counts successful independent loss rolls for one planet resource.
        /// </summary>
        /// <param name="available">The number of resource points available to lose.</param>
        /// <param name="probability">The normalized loss probability per resource point.</param>
        /// <param name="provider">The random-number provider used for the roll.</param>
        /// <returns>The number of resource points lost.</returns>
        private static int RollLoss(
            int available,
            double probability,
            IRandomNumberProvider provider
        )
        {
            int loss = 0;
            for (int index = 0; index < available; index++)
            {
                if (provider.NextDouble() < probability)
                    loss++;
            }
            return loss;
        }

        /// <summary>
        /// Applies the authored adjustment to the planet's raw-resource count.
        /// </summary>
        /// <param name="action">The authored adjustment.</param>
        /// <param name="context">The shared activation state.</param>
        internal static void Execute(
            ChangeRawResourceNodesAction action,
            GameActionContext context
        ) =>
            Execute(
                action,
                context,
                PlanetChangeCategory.RawMaterial,
                planet => planet.NumRawResourceNodes,
                (planet, value) => planet.NumRawResourceNodes = value
            );

        /// <summary>
        /// Applies the authored adjustment to the planet's energy capacity.
        /// </summary>
        /// <param name="action">The authored adjustment.</param>
        /// <param name="context">The shared activation state.</param>
        internal static void Execute(
            ChangeEnergyCapacityAction action,
            GameActionContext context
        ) =>
            Execute(
                action,
                context,
                PlanetChangeCategory.Energy,
                planet => planet.EnergyCapacity,
                (planet, value) => planet.EnergyCapacity = value
            );
    }
}
