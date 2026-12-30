using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Missions;
using Rebellion.Game.Results;
using Rebellion.Game.Scripting;
using Rebellion.Game.Units;

namespace Rebellion.Gameplay.Scripting
{
    /// <summary>
    /// Matches authored triggers against simulation results and their argument contracts.
    /// </summary>
    public static partial class GameTriggerMatcher
    {
        /// <summary>
        /// Returns the declared result type, including base contracts for related result families.
        /// </summary>
        /// <param name="definition">The XML subscription.</param>
        /// <returns>The type delivered by the simulation.</returns>
        internal static Type GetResultType(GameTrigger definition) => definition.ResultType;

        /// <summary>
        /// Resolves the declared value type for an authored trigger argument.
        /// </summary>
        /// <param name="definition">The authored trigger or participant filter.</param>
        /// <param name="argument">The authored trigger argument name.</param>
        /// <returns>The declared argument type.</returns>
        internal static Type GetBindingType(GameTrigger definition, string argument) =>
            GameTriggerArguments.Get(GetResultType(definition), argument).ValueType;

        /// <summary>
        /// Lists the result arguments that authors can bind for a given trigger.
        /// </summary>
        /// <param name="definition">The trigger identifying the result contract.</param>
        /// <returns>The names and declared value types of the available arguments.</returns>
        public static IReadOnlyDictionary<string, Type> GetBindingArguments(
            GameTrigger definition
        ) => GameTriggerArguments.ForResult(GetResultType(definition));

        /// <summary>
        /// Compares an optional authored instance ID with an actual instance ID.
        /// </summary>
        /// <param name="expected">The optional authored instance ID.</param>
        /// <param name="actual">The actual instance ID.</param>
        /// <returns>True when no value was authored or the instance IDs match.</returns>
        private static bool MatchesInstanceID(string expected, string actual) =>
            string.IsNullOrWhiteSpace(expected)
            || string.Equals(expected, actual, StringComparison.Ordinal);

        /// <summary>
        /// Resolves the authored outcome represented by a headquarters-loss result.
        /// </summary>
        /// <param name="result">The headquarters-loss result.</param>
        /// <returns>The corresponding authored outcome.</returns>
        [ScriptField("Outcome", "Outcome")]
        internal static HeadquartersLossOutcome GetHeadquartersLossOutcome(
            HeadquartersLostResult result
        ) =>
            result switch
            {
                HeadquartersCapturedResult => HeadquartersLossOutcome.Captured,
                HeadquartersNeutralizedResult => HeadquartersLossOutcome.Neutralized,
                HeadquartersDestroyedResult => HeadquartersLossOutcome.Destroyed,
                null => throw new ArgumentNullException(nameof(result)),
                _ => throw new InvalidOperationException(
                    $"Unsupported headquarters loss result '{result.GetType().Name}'."
                ),
            };

        /// <summary>
        /// Checks whether a mission satisfies the authored participant filter.
        /// </summary>
        /// <param name="definition">The authored participant filter.</param>
        /// <param name="participants">The mission's actual participants.</param>
        /// <param name="location">The mission location captured by the triggering result.</param>
        /// <returns>True when no filter is authored or at least one participant is selected.</returns>
        private static bool Matches(
            MissionParticipantFilter definition,
            IReadOnlyCollection<IMissionParticipant> participants,
            Planet location
        )
        {
            if (definition == null)
                return true;

            IReadOnlyCollection<GameSelector> selectors = definition.Selectors;
            if (selectors == null || selectors.Count == 0)
                return true;
            return (participants ?? Array.Empty<IMissionParticipant>()).Any(participant =>
                selectors.Any(selector =>
                    GameSelectorResolver.MatchesMissionParticipant(selector, participant, location)
                )
            );
        }

        /// <summary>
        /// Evaluates the additional OfficerRankChanged rule after ordinary field comparisons.
        /// </summary>
        /// <param name="filter">The authored constraints.</param>
        /// <param name="result">The matched result.</param>
        /// <param name="game">The current campaign.</param>
        /// <returns>Whether the result satisfies the additional predicate.</returns>
        private static bool Qualifies(
            OfficerRankChangedTrigger filter,
            CommandKindChangedResult result,
            GameRoot game
        ) => result.Officer != null && result.CommandKind != result.Detail;

        /// <summary>
        /// Evaluates the additional IntelligenceRevealed rule after ordinary field comparisons.
        /// </summary>
        /// <param name="filter">The authored constraints.</param>
        /// <param name="result">The matched result.</param>
        /// <param name="game">The current campaign.</param>
        /// <returns>Whether the result satisfies the additional predicate.</returns>
        private static bool Qualifies(
            IntelligenceRevealedTrigger filter,
            IntelligenceRevealedResult result,
            GameRoot game
        ) =>
            string.IsNullOrWhiteSpace(filter.ObservationInstanceID)
            || result.Observations?.Any(item =>
                MatchesInstanceID(filter.ObservationInstanceID, item?.InstanceID)
            ) == true;

        /// <summary>
        /// Evaluates the additional MissionStarted rule after ordinary field comparisons.
        /// </summary>
        /// <param name="filter">The authored constraints.</param>
        /// <param name="result">The matched result.</param>
        /// <param name="game">The current campaign.</param>
        /// <returns>Whether the result satisfies the additional predicate.</returns>
        private static bool Qualifies(
            MissionStartedTrigger filter,
            MissionStartedResult result,
            GameRoot game
        ) => Matches(filter.Participants, result.Participants, result.Location);

        /// <summary>
        /// Evaluates the additional MissionCompleted rule after ordinary field comparisons.
        /// </summary>
        /// <param name="filter">The authored constraints.</param>
        /// <param name="result">The matched result.</param>
        /// <param name="game">The current campaign.</param>
        /// <returns>Whether the result satisfies the additional predicate.</returns>
        private static bool Qualifies(
            MissionCompletedTrigger filter,
            MissionCompletedResult result,
            GameRoot game
        ) => Matches(filter.Participants, result.Participants, result.Location);

        /// <summary>
        /// Evaluates the additional ForceRankChanged rule after ordinary field comparisons.
        /// </summary>
        /// <param name="filter">The authored constraints.</param>
        /// <param name="result">The matched result.</param>
        /// <param name="game">The current campaign.</param>
        /// <returns>Whether the result satisfies the additional predicate.</returns>
        private static bool Qualifies(
            ForceRankChangedTrigger filter,
            ForceProgressionResult result,
            GameRoot game
        )
        {
            if (result.Officer == null || result.PreviousForceRank == result.CurrentForceRank)
                return false;
            GameConfig.JediConfig jedi = game.GetConfig().Jedi;
            ForceRankLabel previous = jedi.GetRankLabel(result.PreviousForceRank);
            ForceRankLabel current = jedi.GetRankLabel(result.CurrentForceRank);
            return previous != current
                && (!filter.PreviousRank.HasValue || filter.PreviousRank == previous)
                && (!filter.Rank.HasValue || filter.Rank == current);
        }

        /// <summary>
        /// Projects the scripted Headquarters value from the recorded result.
        /// </summary>
        /// <param name="result">The matched result.</param>
        /// <returns>The value used by the event.</returns>
        [ScriptField("Headquarters")]
        internal static Building ReadHeadquartersLostHeadquarters(HeadquartersLostResult result) =>
            (result as HeadquartersDestroyedResult)?.Headquarters;

        /// <summary>
        /// Projects the scripted filter value from the recorded result.
        /// </summary>
        /// <param name="result">The matched result.</param>
        /// <returns>The value used by the event.</returns>
        [ScriptField(null, "TechnologyTypeID")]
        internal static string ReadResearchOrderedTechnologyTypeID(ResearchOrderedResult result) =>
            result.Technology?.Manufacturable?.GetTypeID();

        /// <summary>
        /// Projects the scripted filter value from the recorded result.
        /// </summary>
        /// <param name="result">The matched result.</param>
        /// <returns>The value used by the event.</returns>
        [ScriptField(null, "OfficerInstanceID")]
        internal static string ReadOfficerCaptureStateOfficerInstanceID(
            OfficerCaptureStateResult result
        ) => (result.TargetOfficer ?? result.CapturedOfficer)?.InstanceID;

        /// <summary>
        /// Projects the scripted PreviousRank value from the recorded result.
        /// </summary>
        /// <param name="result">The matched result.</param>
        /// <returns>The value used by the event.</returns>
        [ScriptField("PreviousRank", "PreviousRank")]
        internal static OfficerRank ReadCommandKindChangedPreviousRank(
            CommandKindChangedResult result
        ) => (OfficerRank)result.Detail;

        /// <summary>
        /// Projects the scripted Rank value from the recorded result.
        /// </summary>
        /// <param name="result">The matched result.</param>
        /// <returns>The value used by the event.</returns>
        [ScriptField("Rank", "Rank")]
        internal static OfficerRank ReadCommandKindChangedRank(CommandKindChangedResult result) =>
            (OfficerRank)result.CommandKind;

        /// <summary>
        /// Projects the scripted filter value from the recorded result.
        /// </summary>
        /// <param name="result">The matched result.</param>
        /// <returns>The value used by the event.</returns>
        [ScriptField(null, "DestinationInstanceID")]
        internal static string ReadUnitArrivedDestinationInstanceID(UnitArrivedResult result) =>
            result.OffMapDestination?.InstanceID ?? result.Destination?.InstanceID;

        /// <summary>
        /// Projects the scripted EncounteredParticipantInstanceID value from the recorded result.
        /// </summary>
        /// <param name="result">The matched result.</param>
        /// <returns>The value used by the event.</returns>
        [ScriptField("EncounteredParticipantInstanceID")]
        internal static string ReadDuelEncounteredParticipantInstanceID(DuelResult result) =>
            result.EncounteredParticipant?.InstanceID;

        /// <summary>
        /// Projects the scripted OpposingParticipantInstanceID value from the recorded result.
        /// </summary>
        /// <param name="result">The matched result.</param>
        /// <returns>The value used by the event.</returns>
        [ScriptField("OpposingParticipantInstanceID")]
        internal static string ReadDuelOpposingParticipantInstanceID(DuelResult result) =>
            result.OpposingParticipant?.InstanceID;

        /// <summary>
        /// Projects the scripted EncounteredParticipantOwnerInstanceID value from the recorded result.
        /// </summary>
        /// <param name="result">The matched result.</param>
        /// <returns>The value used by the event.</returns>
        [ScriptField("EncounteredParticipantOwnerInstanceID")]
        internal static string ReadDuelEncounteredParticipantOwnerInstanceID(DuelResult result) =>
            result.EncounteredParticipant?.OwnerInstanceID;

        /// <summary>
        /// Projects the scripted OpposingParticipantOwnerInstanceID value from the recorded result.
        /// </summary>
        /// <param name="result">The matched result.</param>
        /// <returns>The value used by the event.</returns>
        [ScriptField("OpposingParticipantOwnerInstanceID")]
        internal static string ReadDuelOpposingParticipantOwnerInstanceID(DuelResult result) =>
            result.OpposingParticipant?.OwnerInstanceID;

        /// <summary>
        /// Projects the scripted FirstOfficerInstanceID value from the recorded result.
        /// </summary>
        /// <param name="result">The matched result.</param>
        /// <returns>The value used by the event.</returns>
        [ScriptField("FirstOfficerInstanceID")]
        internal static string ReadDuelFirstOfficerInstanceID(DuelResult result) =>
            result.EncounteredOfficer?.InstanceID;

        /// <summary>
        /// Projects the scripted SecondOfficerInstanceID value from the recorded result.
        /// </summary>
        /// <param name="result">The matched result.</param>
        /// <returns>The value used by the event.</returns>
        [ScriptField("SecondOfficerInstanceID")]
        internal static string ReadDuelSecondOfficerInstanceID(DuelResult result) =>
            result.OpposingOfficer?.InstanceID;

        /// <summary>
        /// Projects the scripted FirstOfficerOwnerInstanceID value from the recorded result.
        /// </summary>
        /// <param name="result">The matched result.</param>
        /// <returns>The value used by the event.</returns>
        [ScriptField("FirstOfficerOwnerInstanceID")]
        internal static string ReadDuelFirstOfficerOwnerInstanceID(DuelResult result) =>
            result.EncounteredOfficer?.OwnerInstanceID;

        /// <summary>
        /// Projects the scripted SecondOfficerOwnerInstanceID value from the recorded result.
        /// </summary>
        /// <param name="result">The matched result.</param>
        /// <returns>The value used by the event.</returns>
        [ScriptField("SecondOfficerOwnerInstanceID")]
        internal static string ReadDuelSecondOfficerOwnerInstanceID(DuelResult result) =>
            result.OpposingOfficer?.OwnerInstanceID;
    }

    /// <summary>
    /// Describes one stable value that a trigger may expose without reflecting over result objects.
    /// </summary>
    internal sealed class GameTriggerArgument
    {
        private readonly Func<GameResult, object> _resolve;

        // Argument Type.
        internal Type ValueType { get; }

        /// <summary>
        /// Initializes a new instance of the GameTriggerArgument class.
        /// </summary>
        /// <param name="valueType">The value type.</param>
        /// <param name="resolve">The resolve.</param>
        private GameTriggerArgument(Type valueType, Func<GameResult, object> resolve)
        {
            ValueType = valueType;
            _resolve = resolve;
        }

        /// <summary>
        /// Resolves the argument value from a matched simulation result.
        /// </summary>
        /// <param name="result">The matched simulation result.</param>
        /// <returns>The exposed argument value.</returns>
        internal object Resolve(GameResult result) => _resolve(result);

        /// <summary>
        /// Creates a strongly typed trigger-argument accessor.
        /// </summary>
        /// <typeparam name="TResult">The supported simulation-result type.</typeparam>
        /// <typeparam name="TValue">The exposed argument type.</typeparam>
        /// <param name="resolve">The function that resolves the argument value.</param>
        /// <returns>The trigger-argument accessor.</returns>
        internal static GameTriggerArgument Create<TResult, TValue>(Func<TResult, TValue> resolve)
            where TResult : GameResult =>
            new GameTriggerArgument(typeof(TValue), result => resolve((TResult)result));
    }

    /// <summary>
    /// Defines the stable arguments exposed by each supported trigger-result contract.
    /// </summary>
    internal static partial class GameTriggerArguments
    {
        private static readonly IReadOnlyDictionary<(Type, string), GameTriggerArgument> _all =
            Build();

        /// <summary>
        /// Copies the arguments declared for a simulation result type.
        /// </summary>
        /// <param name="resultType">The type of the triggering result.</param>
        /// <returns>The exported arguments for that trigger's result type.</returns>
        internal static IReadOnlyDictionary<string, Type> ForResult(Type resultType) =>
            _all.Where(entry => entry.Key.Item1 == resultType)
                .ToDictionary(
                    entry => entry.Key.Item2,
                    entry => entry.Value.ValueType,
                    StringComparer.Ordinal
                );

        /// <summary>
        /// Resolves a declared trigger argument.
        /// </summary>
        /// <param name="resultType">The simulation-result type.</param>
        /// <param name="argument">The authored argument name.</param>
        /// <returns>The declared trigger argument.</returns>
        internal static GameTriggerArgument Get(Type resultType, string argument)
        {
            if (
                string.IsNullOrWhiteSpace(argument)
                || !_all.TryGetValue((resultType, argument), out GameTriggerArgument value)
            )
                throw new InvalidOperationException(
                    $"Trigger result '{resultType?.Name}' does not expose argument '{argument}'."
                );
            return value;
        }

        /// <summary>
        /// Adds a strongly typed argument to the trigger contract.
        /// </summary>
        /// <typeparam name="TResult">The supported simulation-result type.</typeparam>
        /// <typeparam name="TValue">The exposed argument type.</typeparam>
        /// <param name="arguments">The trigger contract being built.</param>
        /// <param name="name">The authored argument name.</param>
        /// <param name="resolve">The function that resolves the argument value.</param>
        private static void Add<TResult, TValue>(
            IDictionary<(Type, string), GameTriggerArgument> arguments,
            string name,
            Func<TResult, TValue> resolve
        )
            where TResult : GameResult =>
            arguments.Add((typeof(TResult), name), GameTriggerArgument.Create(resolve));
    }
}
