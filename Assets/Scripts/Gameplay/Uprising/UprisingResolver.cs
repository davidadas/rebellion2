using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Missions;
using Rebellion.Util.Mathematics;
using Rebellion.Util.Random;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Rolls uprising consequences and support shifts from the current planetary state.
    /// </summary>
    internal sealed class UprisingResolver
    {
        private readonly GameRoot _game;
        private readonly IRandomNumberProvider _provider;

        /// <summary>
        /// Rolls uprising consequences and support shifts from the current planetary state.
        /// </summary>
        /// <param name="game">The active campaign.</param>
        /// <param name="provider">The campaign random number provider.</param>
        public UprisingResolver(GameRoot game, IRandomNumberProvider provider)
        {
            _game = game ?? throw new ArgumentNullException(nameof(game));
            _provider = provider ?? throw new ArgumentNullException(nameof(provider));
        }

        /// <summary>
        /// Rolls the popular-support shift caused by a subdue-uprising attempt.
        /// </summary>
        /// <param name="mission">The subdue-uprising mission.</param>
        /// <param name="planet">The target planet.</param>
        /// <returns>The support shift for the planet's current ownership state.</returns>
        internal int RollSubdueSupportShift(SubdueUprisingMission mission, Planet planet)
        {
            GameConfig.UprisingConfig config = _game.Config.Uprising;
            if (planet.OwnerInstanceID == mission.OwnerInstanceID)
            {
                return config.SubdueOwnedSupportBase
                    + _provider.NextInt(0, config.SubdueOwnedSupportRange + 1);
            }

            if (string.IsNullOrEmpty(planet.OwnerInstanceID))
            {
                return config.SubdueNeutralSupportBase
                    + _provider.NextInt(0, config.SubdueNeutralSupportRange + 1);
            }

            return 0;
        }

        /// <summary>
        /// Resolves uprising outcome using dice rolls and consequence table lookups.
        /// </summary>
        /// <param name="planet">The planet in uprising.</param>
        /// <param name="faction">The controlling faction.</param>
        /// <returns>The primary and secondary consequences in application order.</returns>
        internal (int Effect, int Severity) ResolveIncident(Planet planet, Faction faction)
        {
            int supportForController = planet.GetPopularSupport(faction.InstanceID);
            int controllerTroopCount = GarrisonRules.CountControllingRegiments(planet, faction);
            GameConfig.UprisingConfig config = _game.Config.Uprising;

            int rollA = _provider.NextInt(0, config.DiceRange + 1) + config.DiceAddend;
            int rollB = _provider.NextInt(0, config.DiceRange + 1) + config.DiceAddend;

            int missionAdjustment = CalculateUprisingMissionAdjustment(planet, config);

            int combinedScore = IntegerMath.SaturateToInt(
                (long)rollA
                    + rollB
                    + planet.GetUprisingIncidentBaseScore(
                        faction,
                        _game.Config.AI.Garrison,
                        supportForController,
                        controllerTroopCount,
                        missionAdjustment,
                        planet.GetUprisingSuppression(config)
                    )
            );

            int effect = ProbabilityTable.Lookup(config.PrimaryConsequenceTable, combinedScore);
            int severity =
                config.PrimaryConsequenceTable.Count > 0
                    ? ProbabilityTable.Lookup(config.SecondaryConsequenceTable, combinedScore)
                    : 0;
            return (effect, severity);
        }

        /// <summary>
        /// Calculates the net incident adjustment from active uprising missions.
        /// </summary>
        /// <param name="planet">The planet whose missions are evaluated.</param>
        /// <param name="config">The uprising configuration.</param>
        /// <returns>The signed mission adjustment.</returns>
        private int CalculateUprisingMissionAdjustment(
            Planet planet,
            GameConfig.UprisingConfig config
        )
        {
            int adjustment = 0;
            foreach (Mission mission in GetActiveUprisingMissions(planet))
            {
                int missionAdjustment =
                    mission.GetAverageLeadership() / config.MissionLeadershipDivisor;

                if (mission is InciteUprisingMission)
                    adjustment += missionAdjustment;
                else if (mission is SubdueUprisingMission)
                    adjustment -= missionAdjustment;
            }

            return adjustment;
        }

        /// <summary>
        /// Returns initiated uprising missions whose participants have reached a planet.
        /// </summary>
        /// <param name="planet">The planet whose missions are inspected.</param>
        /// <returns>The active incite and subdue uprising missions.</returns>
        private IEnumerable<Mission> GetActiveUprisingMissions(Planet planet)
        {
            return _game
                .GetSceneNodesByType<Mission>()
                .Where(mission =>
                    mission.GetParentOfType<Planet>() == planet
                    && mission.HasInitiated
                    && !mission.IsWaitingForParticipants()
                    && (mission is InciteUprisingMission || mission is SubdueUprisingMission)
                );
        }

        /// <summary>
        /// Returns whether a planet has an active incite-uprising mission.
        /// </summary>
        /// <param name="planet">The planet to inspect.</param>
        /// <returns>True when an active incite-uprising mission is present.</returns>
        internal bool HasActiveInciteMission(Planet planet)
        {
            return GetActiveUprisingMissions(planet)
                .Any(mission => mission is InciteUprisingMission);
        }
    }
}
