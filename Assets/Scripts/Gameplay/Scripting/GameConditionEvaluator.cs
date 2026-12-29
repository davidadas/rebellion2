using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Missions;
using Rebellion.Game.Results;
using Rebellion.Game.Scripting;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;

namespace Rebellion.Gameplay.Scripting
{
    /// <summary>
    /// Evaluates authored conditions against game state and execution bindings.
    /// </summary>
    public static class GameConditionEvaluator
    {
        /// <summary>
        /// Evaluates an authored condition against its activation context.
        /// </summary>
        /// <param name="definition">The authored condition to evaluate.</param>
        /// <param name="context">The existing game and activation context.</param>
        /// <returns>Whether the condition matches.</returns>
        public static bool IsMet(GameConditional definition, GameConditionContext context) =>
            definition switch
            {
                AllConditional value => IsMet(value, context),
                AnyConditional value => IsMet(value, context),
                NotConditional value => IsMet(value, context),
                XorConditional value => IsMet(value, context),
                TickCountConditional value => IsMet(value, context),
                HasEventActivatedConditional value => IsMet(value, context),
                IsEventCompleteConditional value => IsMet(value, context),
                EvaluateEventVariableConditional value => IsMet(value, context),
                EvaluateBindingConditional value => IsMet(value, context),
                BindingIncludesUnitConditional value => IsMet(value, context),
                OfficerBooleanConditional value => IsMet(value, context),
                HasOfficerTraitConditional value => IsMet(value, context),
                HasOfficerRankConditional value => ResolveExclusiveNode<Officer>(
                    context,
                    value.OfficerInstanceID,
                    value.OfficerBinding,
                    "HasOfficerRank"
                )?.CurrentRank == value.Rank,
                HasForceRankConditional value => IsMet(value, context),
                HasBuildingTypeConditional value => IsMet(value, context),
                HasStarfighterTypesConditional value => IsMet(value, context),
                IsOwnedConditional value => IsMet(value, context),
                RollAgainstPopularSupportConditional value => IsMet(value, context),
                ShareParentConditional value => IsMet(value, context),
                ShareAncestorConditional value => IsMet(value, context),
                AreOnOpposingFactionsConditional value => IsMet(value, context),
                IsOnMissionConditional value => IsMet(value, context),
                IsActiveConditional value => IsMet(value, context),
                IsInTransitConditional value => IsMet(value, context),
                IsAtLocationConditional value => IsMet(value, context),
                HasParentConditional value => IsMet(value, context),
                null => throw new NullReferenceException(),
                _ => throw new InvalidOperationException(
                    $"Unsupported condition '{definition.GetType().Name}'."
                ),
            };

        /// <summary>
        /// Evaluates an authored condition against the current game.
        /// </summary>
        /// <param name="definition">The authored condition to evaluate.</param>
        /// <param name="game">The current game state.</param>
        /// <returns>Whether the condition matches.</returns>
        public static bool IsMet(GameConditional definition, GameRoot game) =>
            IsMet(definition, new GameConditionContext(game));

        /// <summary>
        /// Evaluates an authored condition against a triggering result.
        /// </summary>
        /// <param name="definition">The authored condition to evaluate.</param>
        /// <param name="game">The current game state.</param>
        /// <param name="triggerResult">The result triggering this evaluation.</param>
        /// <returns>Whether the condition matches.</returns>
        public static bool IsMet(
            GameConditional definition,
            GameRoot game,
            GameResult triggerResult
        ) => IsMet(definition, new GameConditionContext(game, triggerResult));

        /// <summary>
        /// Evaluates an authored condition against existing activation bindings.
        /// </summary>
        /// <param name="definition">The authored condition to evaluate.</param>
        /// <param name="game">The current game state.</param>
        /// <param name="evaluation">The existing activation bindings.</param>
        /// <returns>Whether the condition matches.</returns>
        internal static bool IsMet(
            GameConditional definition,
            GameRoot game,
            GameEvaluationContext evaluation
        ) => IsMet(definition, new GameConditionContext(game, evaluation));

        /// <summary>
        /// Reads the officer state selected by an authored condition.
        /// </summary>
        /// <param name="definition">The authored officer condition.</param>
        /// <param name="officer">The officer being evaluated.</param>
        /// <returns>Whether the selected state matches.</returns>
        private static bool Evaluate(OfficerBooleanConditional definition, Officer officer) =>
            definition switch
            {
                IsCapturedConditional value => Evaluate(value, officer),
                IsKilledConditional => officer.IsKilled,
                IsInjuredConditional => officer.InjuryPoints > 0,
                IsForceEligibleConditional => officer.IsForceEligible,
                IsForceSensitiveConditional => officer.IsForceSensitive,
                _ => throw new InvalidOperationException(
                    $"Unsupported officer condition '{definition.GetType().Name}'."
                ),
            };

        /// <summary>
        /// Evaluates the AND composition: all child conditions must be met.
        /// </summary>
        /// <param name="definition">The authored condition being evaluated.</param>
        /// <param name="context">The current condition-evaluation context.</param>
        /// <returns>True if every child condition is met; otherwise false.</returns>
        private static bool IsMet(AllConditional definition, GameConditionContext context) =>
            definition.Conditionals.All(conditional => IsMet(conditional, context));

        /// <summary>
        /// Evaluates the OR composition: at least one child condition must be met.
        /// </summary>
        /// <param name="definition">The authored condition being evaluated.</param>
        /// <param name="context">The current condition-evaluation context.</param>
        /// <returns>True if any child condition is met; otherwise false.</returns>
        private static bool IsMet(AnyConditional definition, GameConditionContext context) =>
            definition.Conditionals.Any(conditional => IsMet(conditional, context));

        /// <summary>
        /// Evaluates the NOT composition: no child condition may be met.
        /// </summary>
        /// <param name="definition">The authored condition being evaluated.</param>
        /// <param name="context">The current condition-evaluation context.</param>
        /// <returns>True if every child condition is unmet; otherwise false.</returns>
        private static bool IsMet(NotConditional definition, GameConditionContext context) =>
            definition.Conditionals.All(conditional => !IsMet(conditional, context));

        /// <summary>
        /// Evaluates the XOR composition: exactly one child condition must be met.
        /// </summary>
        /// <param name="definition">The authored condition being evaluated.</param>
        /// <param name="context">The current condition-evaluation context.</param>
        /// <returns>True if precisely one child condition is met; otherwise false.</returns>
        private static bool IsMet(XorConditional definition, GameConditionContext context) =>
            definition.Conditionals.Count(conditional => IsMet(conditional, context)) == 1;

        /// <summary>
        /// Compares the current tick against the authored tick count.
        /// </summary>
        /// <param name="definition">The authored condition being evaluated.</param>
        /// <param name="context">The context providing the current game state.</param>
        /// <returns>True when the tick comparison holds; otherwise false.</returns>
        private static bool IsMet(TickCountConditional definition, GameConditionContext context)
        {
            GameRoot game = context.Game;
            return IntegerComparison.Evaluate(
                game.CurrentTick,
                definition.Comparison,
                definition.Ticks
            );
        }

        /// <summary>
        /// Checks whether the event with the configured instance ID has activated at least once.
        /// </summary>
        /// <param name="definition">The authored condition being evaluated.</param>
        /// <param name="context">The context providing event runtime state.</param>
        /// <returns>True if the event has activated; otherwise false.</returns>
        private static bool IsMet(
            HasEventActivatedConditional definition,
            GameConditionContext context
        )
        {
            return context.Game.EventRuntime.GetState(definition.EventInstanceID).ActivationCount
                > 0;
        }

        /// <summary>
        /// Checks the persisted completion state for the referenced event.
        /// </summary>
        /// <param name="definition">The authored condition being evaluated.</param>
        /// <param name="context">The context providing event runtime state.</param>
        /// <returns>True when the referenced event is permanently complete.</returns>
        private static bool IsMet(
            IsEventCompleteConditional definition,
            GameConditionContext context
        )
        {
            return context.Game.EventRuntime.GetState(definition.EventInstanceID).IsComplete;
        }

        /// <summary>
        /// Compares the current event variable value with the authored integer.
        /// </summary>
        /// <param name="definition">The authored condition being evaluated.</param>
        /// <param name="context">The context providing event runtime state.</param>
        /// <returns>True when the variable comparison succeeds.</returns>
        private static bool IsMet(
            EvaluateEventVariableConditional definition,
            GameConditionContext context
        )
        {
            bool hasLiteral = definition.CompareTo.HasValue;
            bool hasVariable = !string.IsNullOrWhiteSpace(definition.CompareToVariable);
            if (hasLiteral == hasVariable)
                throw new InvalidOperationException(
                    "EvaluateEventVariable requires exactly one CompareTo or CompareToVariable."
                );
            int current = context.Game.EventRuntime.GetVariable(definition.Key);
            int expected = hasVariable
                ? context.Game.EventRuntime.GetVariable(definition.CompareToVariable)
                : definition.CompareTo.Value;
            return IntegerComparison.Evaluate(current, definition.Comparison, expected);
        }

        /// <summary>
        /// Checks whether the condition is met.
        /// </summary>
        /// <param name="definition">The authored condition being evaluated.</param>
        /// <param name="context">The context.</param>
        /// <returns>True when the condition is met; otherwise false.</returns>
        private static bool IsMet(
            EvaluateBindingConditional definition,
            GameConditionContext context
        )
        {
            bool hasLiteral = definition.CompareTo != null;
            bool hasBinding = !string.IsNullOrWhiteSpace(definition.CompareToBinding);
            if (hasLiteral == hasBinding)
                throw new InvalidOperationException(
                    "EvaluateBinding requires exactly one CompareTo or CompareToBinding."
                );
            if (
                context.Evaluation == null
                || !context.Evaluation.TryGetBindingReference(definition.Binding, out object actual)
            )
                return false;

            if (actual is Faction faction)
                actual = faction.InstanceID;

            object expected;
            if (hasBinding)
            {
                if (
                    !context.Evaluation.TryGetBindingReference(
                        definition.CompareToBinding,
                        out expected
                    )
                )
                    return false;
                if (expected is Faction otherFaction)
                    expected = otherFaction.InstanceID;
            }
            else
            {
                if (actual == null)
                    return definition.Comparison == ComparisonOperator.NotEqual;
                expected = ConvertLiteral(actual, definition.CompareTo);
            }

            int comparison = Compare(definition, actual, expected);
            return definition.Comparison switch
            {
                ComparisonOperator.Equal => comparison == 0,
                ComparisonOperator.NotEqual => comparison != 0,
                ComparisonOperator.GreaterThan => comparison > 0,
                ComparisonOperator.GreaterThanOrEqual => comparison >= 0,
                ComparisonOperator.LessThan => comparison < 0,
                ComparisonOperator.LessThanOrEqual => comparison <= 0,
                _ => throw new InvalidOperationException(
                    $"Unsupported binding comparison '{definition.Comparison}'."
                ),
            };
        }

        /// <summary>
        /// Converts an authored literal to the runtime type supplied by the compared binding.
        /// </summary>
        /// <param name="actual">The runtime value that establishes the required type.</param>
        /// <param name="literal">The authored scalar text.</param>
        /// <returns>The converted scalar value.</returns>
        private static object ConvertLiteral(object actual, string literal)
        {
            if (actual == null)
                return null;
            if (actual is bool && bool.TryParse(literal, out bool boolean))
                return boolean;
            if (actual is bool)
                throw new InvalidOperationException($"'{literal}' is not a Boolean value.");
            if (actual is int)
            {
                if (
                    !int.TryParse(
                        literal,
                        NumberStyles.Integer,
                        CultureInfo.InvariantCulture,
                        out int integer
                    )
                )
                    throw new InvalidOperationException($"'{literal}' is not an integer value.");
                return integer;
            }
            if (actual is double)
            {
                if (
                    !double.TryParse(
                        literal,
                        NumberStyles.Float,
                        CultureInfo.InvariantCulture,
                        out double number
                    )
                )
                    throw new InvalidOperationException($"'{literal}' is not a double value.");
                return number;
            }
            if (actual is Enum)
            {
                Type enumType = actual.GetType();
                if (!Enum.GetNames(enumType).Contains(literal))
                    throw new InvalidOperationException(
                        $"'{literal}' is not a valid {enumType.Name} value."
                    );
                return Enum.Parse(enumType, literal, false);
            }
            if (actual is string)
                return literal;
            throw new InvalidOperationException(
                $"Binding values of type '{actual?.GetType().Name ?? "null"}' cannot be compared."
            );
        }

        /// <summary>
        /// Compares two compatible runtime scalar values.
        /// </summary>
        /// <param name="definition">The authored condition being evaluated.</param>
        /// <param name="actual">The value exposed by the primary binding.</param>
        /// <param name="expected">The authored or bound comparison value.</param>
        /// <returns>A negative, zero, or positive comparison result.</returns>
        private static int Compare(
            EvaluateBindingConditional definition,
            object actual,
            object expected
        )
        {
            if (actual == null || expected == null)
            {
                if (IsOrderedComparison(definition))
                    throw new InvalidOperationException(
                        "Null bindings cannot participate in ordered comparisons."
                    );
                return actual == null && expected == null ? 0 : 1;
            }

            if (actual.GetType() != expected.GetType())
                throw new InvalidOperationException(
                    $"Bindings '{definition.Binding}' and '{definition.CompareToBinding}' have incompatible value types '{actual.GetType().Name}' and '{expected.GetType().Name}'."
                );
            if (actual is int integer)
                return integer.CompareTo((int)expected);
            if (actual is double number)
                return number.CompareTo((double)expected);
            if (IsOrderedComparison(definition))
                throw new InvalidOperationException(
                    $"Binding '{definition.Binding}' supports ordered comparisons only for numeric values."
                );
            if (actual is bool boolean)
                return boolean.CompareTo((bool)expected);
            if (actual is string text)
                return string.Compare(text, (string)expected, StringComparison.Ordinal);
            if (actual is Enum)
                return Equals(actual, expected) ? 0 : 1;
            throw new InvalidOperationException(
                $"Binding values of type '{actual.GetType().Name}' cannot be compared."
            );
        }

        /// <summary>
        /// Returns whether the authored operator requires ordered scalar values.
        /// </summary>
        /// <param name="definition">The authored condition being evaluated.</param>
        /// <returns>True when the ordered comparison condition is met; otherwise false.</returns>
        private static bool IsOrderedComparison(EvaluateBindingConditional definition) =>
            definition.Comparison
                is ComparisonOperator.GreaterThan
                    or ComparisonOperator.GreaterThanOrEqual
                    or ComparisonOperator.LessThan
                    or ComparisonOperator.LessThanOrEqual;

        /// <summary>
        /// Checks whether the condition is met.
        /// </summary>
        /// <param name="definition">The authored condition being evaluated.</param>
        /// <param name="context">The context.</param>
        /// <returns>True when the condition is met; otherwise false.</returns>
        private static bool IsMet(
            BindingIncludesUnitConditional definition,
            GameConditionContext context
        )
        {
            if (
                context.Evaluation == null
                || !context.Evaluation.TryGetBindingReference(definition.Binding, out object actual)
                || actual is not IEnumerable values
            )
                return false;

            foreach (object value in values)
            {
                if (
                    value is IGameEntity entity
                    && string.Equals(
                        entity.InstanceID,
                        definition.UnitInstanceID,
                        StringComparison.Ordinal
                    )
                )
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Checks whether the condition is met.
        /// </summary>
        /// <param name="definition">The authored condition being evaluated.</param>
        /// <param name="context">The context.</param>
        /// <returns>True when the condition is met; otherwise false.</returns>
        private static bool IsMet(
            OfficerBooleanConditional definition,
            GameConditionContext context
        )
        {
            Officer officer = ResolveExclusiveNode<Officer>(
                context,
                definition.OfficerInstanceID,
                definition.OfficerBinding,
                GetConditionName(definition)
            );
            return officer != null && Evaluate(definition, officer);
        }

        /// <summary>
        /// Tests whether the selected officer currently has the requested authored or granted
        /// trait.
        /// </summary>
        /// <param name="definition">The authored condition being evaluated.</param>
        /// <param name="context">The context providing the current game state and bindings.</param>
        /// <returns>True when the selected officer has the requested trait.</returns>
        private static bool IsMet(
            HasOfficerTraitConditional definition,
            GameConditionContext context
        )
        {
            if (string.IsNullOrWhiteSpace(definition.TraitID))
                throw new InvalidOperationException("HasOfficerTrait requires a TraitID.");
            Officer officer = ResolveExclusiveNode<Officer>(
                context,
                definition.OfficerInstanceID,
                definition.OfficerBinding,
                "HasOfficerTrait"
            );
            return officer?.HasActiveTrait(definition.TraitID) == true;
        }

        /// <summary>
        /// Evaluates the requested operation.
        /// </summary>
        /// <param name="definition">The authored condition being evaluated.</param>
        /// <param name="officer">The officer.</param>
        /// <returns>True when the officer is captured by the configured faction; otherwise false.</returns>
        private static bool Evaluate(IsCapturedConditional definition, Officer officer) =>
            officer.IsCaptured
            && (
                string.IsNullOrWhiteSpace(definition.CaptorFactionInstanceID)
                || officer.CaptorInstanceID == definition.CaptorFactionInstanceID
            );

        /// <summary>
        /// Compares the officer's Force rank with the configured rank threshold.
        /// </summary>
        /// <param name="definition">The authored condition being evaluated.</param>
        /// <param name="context">The context providing the current game state.</param>
        /// <returns>True when the Force-rank comparison succeeds.</returns>
        private static bool IsMet(HasForceRankConditional definition, GameConditionContext context)
        {
            Officer officer = ResolveExclusiveNode<Officer>(
                context,
                definition.OfficerInstanceID,
                definition.OfficerBinding,
                "HasForceRank"
            );
            if (officer == null)
                return false;

            int current = officer.ForceRank;
            int expected = context.Game.GetConfig().Jedi.GetMinimumRank(definition.Rank);
            if (expected == int.MaxValue)
                throw new InvalidOperationException(
                    $"Force rank '{definition.Rank}' is not configured."
                );
            return IntegerComparison.Evaluate(current, definition.Comparison, expected);
        }

        /// <summary>
        /// Checks only the specified system, including fighters aboard ships in orbit.
        /// </summary>
        /// <param name="definition">The system, faction and required squadron types.</param>
        /// <param name="context">The current campaign.</param>
        /// <returns>Whether all required types are present and complete.</returns>
        private static bool IsMet(
            HasStarfighterTypesConditional definition,
            GameConditionContext context
        )
        {
            Planet planet = context.Game.GetSceneNodeByInstanceID<Planet>(
                definition.PlanetInstanceID
            );
            if (planet == null || definition.TypeIDs.Count == 0)
                return false;

            HashSet<string> missing = new(definition.TypeIDs, StringComparer.Ordinal);
            foreach (Starfighter fighter in planet.GetChildren<Starfighter>(recursive: true))
                if (
                    fighter.OwnerInstanceID == definition.OwnerFactionInstanceID
                    && fighter.ManufacturingStatus == ManufacturingStatus.Complete
                    && ((IMovable)fighter).GetTransitMovement() == null
                    && missing.Remove(fighter.TypeID)
                    && missing.Count == 0
                )
                    return true;
            return false;
        }

        /// <summary>
        /// Checks whether the condition is met.
        /// </summary>
        /// <param name="definition">The authored condition being evaluated.</param>
        /// <param name="context">The context.</param>
        /// <returns>True when the condition is met; otherwise false.</returns>
        private static bool IsMet(
            HasBuildingTypeConditional definition,
            GameConditionContext context
        )
        {
            Planet planet = ResolveExclusiveNode<Planet>(
                context,
                definition.PlanetInstanceID,
                definition.PlanetBinding,
                "HasBuildingType"
            );
            return planet
                    ?.GetChildren<Building>(includeDisabled: true)
                    .Any(building =>
                        building.IsEnabled
                        && building.BuildingType == definition.Type
                        && building.ManufacturingStatus == ManufacturingStatus.Complete
                    ) == true;
        }

        /// <summary>
        /// Checks whether the condition is met.
        /// </summary>
        /// <param name="definition">The authored condition being evaluated.</param>
        /// <param name="context">The context.</param>
        /// <returns>True when the condition is met; otherwise false.</returns>
        private static bool IsMet(IsOwnedConditional definition, GameConditionContext context)
        {
            GameRoot game = context.Game;
            Planet planet = ResolveExclusiveNode<Planet>(
                context,
                definition.PlanetInstanceID,
                definition.PlanetBinding,
                "IsOwned"
            );
            if (planet?.IsDestroyed != false)
                return false;

            Faction owner = game.GetFactions()
                .FirstOrDefault(faction => faction.InstanceID == planet.OwnerInstanceID);
            return owner != null
                && (
                    string.IsNullOrWhiteSpace(definition.FactionInstanceID)
                    || owner.InstanceID == definition.FactionInstanceID
                );
        }

        /// <summary>
        /// Checks whether the condition is met.
        /// </summary>
        /// <param name="definition">The authored condition being evaluated.</param>
        /// <param name="context">The context.</param>
        /// <returns>True when the condition is met; otherwise false.</returns>
        private static bool IsMet(
            RollAgainstPopularSupportConditional definition,
            GameConditionContext context
        )
        {
            Planet planet = ResolveExclusiveNode<Planet>(
                context,
                definition.PlanetInstanceID,
                definition.PlanetBinding,
                "RollAgainstPopularSupport"
            );
            if (planet == null || string.IsNullOrWhiteSpace(definition.FactionInstanceID))
                return false;

            int support = planet.GetPopularSupport(definition.FactionInstanceID);
            return context.Random.NextInt(0, 100) < support;
        }

        /// <summary>
        /// Checks whether the condition is met.
        /// </summary>
        /// <param name="definition">The authored condition being evaluated.</param>
        /// <param name="context">The context.</param>
        /// <returns>True when the condition is met; otherwise false.</returns>
        private static bool IsMet(ShareParentConditional definition, GameConditionContext context)
        {
            List<ISceneNode> nodes = SceneConditionUnits.ResolveDistinct(
                context,
                definition.Units?.Select(reference => reference.UnitInstanceID),
                definition.Selectors
            );
            if (nodes == null)
                return false;
            ISceneNode parent = nodes[0].GetParent();
            return parent != null && nodes.All(node => ReferenceEquals(node.GetParent(), parent));
        }

        /// <summary>
        /// Checks whether the condition is met.
        /// </summary>
        /// <param name="definition">The authored condition being evaluated.</param>
        /// <param name="context">The context.</param>
        /// <returns>True when the condition is met; otherwise false.</returns>
        private static bool IsMet(ShareAncestorConditional definition, GameConditionContext context)
        {
            List<ISceneNode> nodes = SceneConditionUnits.ResolveDistinct(
                context,
                definition.Units?.Select(reference => reference.UnitInstanceID),
                definition.Selectors
            );
            if (nodes == null)
                return false;
            List<ISceneNode> ancestors = nodes.ConvertAll(node =>
                SceneAncestors.Resolve(node, definition.Type)
            );
            return ancestors[0] != null
                && ancestors.All(ancestor => ReferenceEquals(ancestor, ancestors[0]));
        }

        /// <summary>
        /// Checks whether the two referenced units belong to different owners.
        /// </summary>
        /// <param name="definition">The authored condition being evaluated.</param>
        /// <param name="context">The context used to resolve unit references.</param>
        /// <returns>True if exactly two units are referenced and their owner instance IDs differ.</returns>
        private static bool IsMet(
            AreOnOpposingFactionsConditional definition,
            GameConditionContext context
        )
        {
            List<ISceneNode> sceneNodes = SceneConditionUnits.ResolveDistinct(
                context,
                definition.UnitInstanceIDs,
                definition.Selectors
            );

            // Check if the units are on opposing factions.
            return sceneNodes?.Count == 2
                && sceneNodes[0].OwnerInstanceID != sceneNodes[1].OwnerInstanceID;
        }

        /// <summary>
        /// Checks whether the referenced unit is assigned to a mission.
        /// </summary>
        /// <param name="definition">The authored condition being evaluated.</param>
        /// <param name="context">The context used to resolve the unit.</param>
        /// <returns>True when the unit's immediate parent is a mission.</returns>
        private static bool IsMet(IsOnMissionConditional definition, GameConditionContext context)
        {
            ISceneNode sceneNode = ResolveExclusiveNode<ISceneNode>(
                context,
                definition.UnitInstanceID,
                definition.UnitBinding,
                "IsOnMission"
            );
            return sceneNode?.GetParent() is Mission;
        }

        /// <summary>
        /// Checks whether the referenced node is active in its hierarchy.
        /// </summary>
        /// <param name="definition">The authored condition being evaluated.</param>
        /// <param name="context">The context providing the current game state.</param>
        /// <returns>True when the node and its ancestors are active.</returns>
        private static bool IsMet(IsActiveConditional definition, GameConditionContext context)
        {
            ISceneNode node = ResolveExclusiveNode<ISceneNode>(
                context,
                definition.NodeInstanceID,
                definition.NodeBinding,
                "IsActive"
            );
            return node?.IsActive() == true;
        }

        /// <summary>
        /// Checks whether the condition is met.
        /// </summary>
        /// <param name="definition">The authored condition being evaluated.</param>
        /// <param name="context">The context.</param>
        /// <returns>True when the condition is met; otherwise false.</returns>
        private static bool IsMet(
            IsInTransitConditional definition,
            GameConditionContext context
        ) =>
            ResolveExclusiveNode<ISceneNode>(
                context,
                definition.UnitInstanceID,
                definition.UnitBinding,
                "IsInTransit"
            )
                is IMovable movable
            && movable.GetTransitMovement() != null;

        /// <summary>
        /// Checks whether the configured unit is contained by the configured location.
        /// </summary>
        /// <param name="definition">The authored condition being evaluated.</param>
        /// <param name="context">The context providing the current game state.</param>
        /// <returns>True when the unit is contained by the location.</returns>
        private static bool IsMet(IsAtLocationConditional definition, GameConditionContext context)
        {
            ISceneNode unit = ResolveExclusiveNode<ISceneNode>(
                context,
                definition.UnitInstanceID,
                definition.UnitBinding,
                "IsAtLocation unit"
            );
            ISceneNode location = ResolveExclusiveNode<ISceneNode>(
                context,
                definition.LocationInstanceID,
                definition.LocationBinding,
                "IsAtLocation location"
            );
            for (ISceneNode current = unit; current != null; current = current.GetParent())
            {
                if (current == location)
                    return true;
            }

            return false;
        }

        /// <summary>
        /// Checks whether the configured node has the configured immediate parent.
        /// </summary>
        /// <param name="definition">The authored condition being evaluated.</param>
        /// <param name="context">The context providing the current game state.</param>
        /// <returns>True when the node's immediate parent matches.</returns>
        private static bool IsMet(HasParentConditional definition, GameConditionContext context)
        {
            ISceneNode node = ResolveExclusiveNode<ISceneNode>(
                context,
                definition.UnitInstanceID,
                definition.UnitBinding,
                "HasParent unit"
            );
            ISceneNode parent = ResolveExclusiveNode<ISceneNode>(
                context,
                definition.ParentInstanceID,
                definition.ParentBinding,
                "HasParent parent"
            );
            return node != null && parent != null && ReferenceEquals(node.GetParent(), parent);
        }

        /// <summary>
        /// Resolves an authored binding or instance identifier as a registered scene node.
        /// </summary>
        /// <typeparam name="T">The required scene-node type.</typeparam>
        /// <param name="context">The current condition evaluation.</param>
        /// <param name="instanceID">The optional explicit scene-node identifier.</param>
        /// <param name="binding">The optional binding holding the scene node.</param>
        /// <returns>The resolved scene node, or null when the configured reference is absent.</returns>
        private static T ResolveNode<T>(
            GameConditionContext context,
            string instanceID,
            string binding
        )
            where T : class, ISceneNode
        {
            return !string.IsNullOrWhiteSpace(binding)
                ? context.Evaluation?.GetBindingReference<T>(binding)
                : context.Game.GetSceneNodeByInstanceID<T>(instanceID, includeDisabled: true);
        }

        /// <summary>
        /// Returns the authored XML name for one conditional definition.
        /// </summary>
        /// <param name="definition">The conditional whose XML name is required.</param>
        /// <returns>The condition type name without its implementation suffix.</returns>
        private static string GetConditionName(GameConditional definition)
        {
            const string suffix = "Conditional";
            string name = definition.GetType().Name;
            return name.EndsWith(suffix, StringComparison.Ordinal)
                ? name.Substring(0, name.Length - suffix.Length)
                : name;
        }

        /// <summary>
        /// Resolves exactly one authored instance identifier or binding as a registered scene node.
        /// </summary>
        /// <typeparam name="T">The required scene-node type.</typeparam>
        /// <param name="context">The current condition evaluation.</param>
        /// <param name="instanceID">The optional explicit scene-node identifier.</param>
        /// <param name="binding">The optional binding holding the scene node.</param>
        /// <param name="conditionName">The condition name used in validation diagnostics.</param>
        /// <returns>The resolved scene node, or null when the configured reference is absent.</returns>
        private static T ResolveExclusiveNode<T>(
            GameConditionContext context,
            string instanceID,
            string binding,
            string conditionName
        )
            where T : class, ISceneNode
        {
            bool hasInstanceID = !string.IsNullOrWhiteSpace(instanceID);
            bool hasBinding = !string.IsNullOrWhiteSpace(binding);
            if (hasInstanceID == hasBinding)
                throw new InvalidOperationException(
                    $"{conditionName} requires exactly one instance ID or binding."
                );
            return ResolveNode<T>(context, instanceID, binding);
        }
    }

    /// <summary>
    /// Applies the shared authored comparison vocabulary to integer values.
    /// </summary>
    internal static class IntegerComparison
    {
        /// <summary>
        /// Compares an actual integer with an expected integer using the selected operator.
        /// </summary>
        /// <param name="actual">The actual.</param>
        /// <param name="operation">The operation.</param>
        /// <param name="expected">The expected.</param>
        /// <returns>True when the comparison between the actual and expected values holds.</returns>
        internal static bool Evaluate(int actual, ComparisonOperator operation, int expected) =>
            operation switch
            {
                ComparisonOperator.Equal => actual == expected,
                ComparisonOperator.NotEqual => actual != expected,
                ComparisonOperator.GreaterThan => actual > expected,
                ComparisonOperator.GreaterThanOrEqual => actual >= expected,
                ComparisonOperator.LessThan => actual < expected,
                ComparisonOperator.LessThanOrEqual => actual <= expected,
                _ => throw new InvalidOperationException(
                    $"Unsupported comparison operator '{operation}'."
                ),
            };
    }

    internal static class SceneConditionUnits
    {
        /// <summary>
        /// Resolves distinct scene nodes from legacy identifiers and authored selectors.
        /// </summary>
        /// <param name="context">The current condition evaluation.</param>
        /// <param name="instanceIDs">The explicit scene-node identifiers.</param>
        /// <param name="selectors">The additional authored selectors.</param>
        /// <returns>At least two distinct resolved nodes, or null when the references are invalid.</returns>
        public static List<ISceneNode> ResolveDistinct(
            GameConditionContext context,
            IEnumerable<string> instanceIDs,
            IEnumerable<GameSelector> selectors
        )
        {
            List<string> ids = (instanceIDs ?? Enumerable.Empty<string>()).ToList();
            if (ids.Any(string.IsNullOrWhiteSpace) || ids.Distinct().Count() != ids.Count)
                return null;
            List<ISceneNode> nodes = ids.ConvertAll(id =>
                context.Game.GetSceneNodeByInstanceID<ISceneNode>(id, includeDisabled: true)
            );
            if (nodes.Any(node => node == null))
                return null;
            foreach (GameSelector selector in selectors ?? Enumerable.Empty<GameSelector>())
            {
                nodes.AddRange(
                    GameSelectorResolver.Select(
                        selector,
                        context.Game,
                        context.Random,
                        context.Evaluation
                    )
                );
            }
            nodes = nodes.Distinct().ToList();
            return nodes.Count >= 2 ? nodes : null;
        }
    }
}
