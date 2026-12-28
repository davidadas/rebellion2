using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Results;
using Rebellion.Game.Units;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Selects officers and calculates the command bonuses for a force.
    /// </summary>
    internal static class SpaceCombatLeadership
    {
        /// <summary>
        /// Selects the tactical command officers for one side of a space battle.
        /// The best Leadership-rated fleet Admiral commands capital ships; the best Combat-rated
        /// Commander across the system and participating fleets commands starfighters.
        /// </summary>
        /// <param name="fleets">The side's participating fleets in encounter order.</param>
        /// <param name="planet">The system where combat occurs.</param>
        /// <param name="ownerInstanceId">The side's faction instance identifier.</param>
        /// <returns>The selected officers' effective ratings.</returns>
        internal static SpaceCombatCommandModifiers GetCommandModifiers(
            IReadOnlyList<Fleet> fleets,
            Planet planet,
            string ownerInstanceId
        )
        {
            return CreateCommandModifiers(GetCommandOfficers(fleets, planet, ownerInstanceId));
        }

        /// <summary>
        /// Selects the ranking officers who command one side of a space battle.
        /// </summary>
        /// <param name="fleets">The side's participating fleets in encounter order.</param>
        /// <param name="planet">The system where combat occurs.</param>
        /// <param name="ownerInstanceId">The side's faction instance identifier.</param>
        /// <returns>The selected Admiral and Commander.</returns>
        internal static (Officer Admiral, Officer Commander) GetCommandOfficers(
            IReadOnlyList<Fleet> fleets,
            Planet planet,
            string ownerInstanceId
        )
        {
            List<Officer> fleetOfficers = (fleets ?? Array.Empty<Fleet>())
                .SelectMany(SpaceCombatQueries.GetActiveCapitalShips)
                .SelectMany(ship => ship.GetEmbarkedUnits<Officer>())
                .ToList();
            return GetCommandOfficers(fleetOfficers, planet, ownerInstanceId);
        }

        /// <summary>
        /// Computes command ratings from officers aboard a projected departing force.
        /// </summary>
        /// <param name="officers">The officers who will be aboard after transfers.</param>
        /// <param name="ownerInstanceId">The controlling faction.</param>
        /// <returns>The selected officers' effective ratings.</returns>
        internal static SpaceCombatCommandModifiers GetDepartingCommandModifiers(
            IReadOnlyList<Officer> officers,
            string ownerInstanceId
        ) => CreateCommandModifiers(GetCommandOfficers(officers, null, ownerInstanceId));

        /// <summary>
        /// Selects command officers from the supplied fleet and planet personnel.
        /// </summary>
        /// <param name="fleetOfficers">The fleet's officer candidates in ship order.</param>
        /// <param name="planet">The encounter planet, if its officers are eligible.</param>
        /// <param name="ownerInstanceId">The controlling faction.</param>
        /// <returns>The selected Admiral and Commander.</returns>
        private static (Officer Admiral, Officer Commander) GetCommandOfficers(
            IReadOnlyList<Officer> fleetOfficers,
            Planet planet,
            string ownerInstanceId
        )
        {
            Officer admiral = SelectBestCommandOfficer(
                fleetOfficers,
                OfficerRank.Admiral,
                SkillRating.Leadership,
                ownerInstanceId
            );

            IEnumerable<Officer> commanderCandidates = (
                planet?.GetStationedUnits<Officer>() ?? Enumerable.Empty<Officer>()
            ).Concat(fleetOfficers);
            Officer commander = SelectBestCommandOfficer(
                commanderCandidates,
                OfficerRank.Commander,
                SkillRating.Combat,
                ownerInstanceId
            );
            return (admiral, commander);
        }

        /// <summary>
        /// Converts selected command officers to the ratings consumed by tactical resolution.
        /// </summary>
        /// <param name="officers">The selected Admiral and Commander.</param>
        /// <returns>The tactical command modifiers.</returns>
        internal static SpaceCombatCommandModifiers CreateCommandModifiers(
            (Officer Admiral, Officer Commander) officers
        )
        {
            return new SpaceCombatCommandModifiers(
                officers.Admiral?.GetEffectiveRating(SkillRating.Leadership) ?? 0,
                officers.Commander?.GetParent() is CapitalShip
                    ? officers.Commander.GetEffectiveRating(SkillRating.Combat)
                    : 0,
                officers.Admiral?.GetParent() as CapitalShip,
                officers.Commander?.GetParent() as CapitalShip
            );
        }

        /// <summary>
        /// Adds selected command officers that are not already carried by a reported fleet.
        /// </summary>
        /// <param name="units">The side's detached combat snapshots.</param>
        /// <param name="officers">The selected Admiral and Commander.</param>
        internal static void IncludeCommandOfficers(
            ICollection<CombatUnitSnapshot> units,
            (Officer Admiral, Officer Commander) officers
        )
        {
            HashSet<string> includedIds = units
                .Where(unit => unit?.Unit != null)
                .Select(unit => unit.Unit.GetInstanceID())
                .Where(instanceId => !string.IsNullOrEmpty(instanceId))
                .ToHashSet(StringComparer.Ordinal);
            foreach (Officer officer in new[] { officers.Admiral, officers.Commander })
            {
                if (officer == null || !includedIds.Add(officer.GetInstanceID()))
                    continue;

                units.Add(new CombatUnitSnapshot(officer));
            }
        }

        /// <summary>
        /// Returns the first eligible officer with the highest requested effective rating.
        /// </summary>
        /// <param name="officers">The stable-order candidates to inspect.</param>
        /// <param name="rank">The required command rank.</param>
        /// <param name="rating">The rating used to compare eligible officers.</param>
        /// <param name="ownerInstanceId">The required faction instance identifier.</param>
        /// <returns>The selected officer, or null when no candidate is eligible.</returns>
        private static Officer SelectBestCommandOfficer(
            IEnumerable<Officer> officers,
            OfficerRank rank,
            SkillRating rating,
            string ownerInstanceId
        )
        {
            Officer selected = null;
            int selectedRating = int.MinValue;
            foreach (Officer candidate in officers ?? Enumerable.Empty<Officer>())
            {
                if (
                    candidate == null
                    || candidate.CurrentRank != rank
                    || candidate.GetOwnerInstanceID() != ownerInstanceId
                    || candidate.IsKilled
                    || candidate.IsCaptured
                    || candidate.IsRetired
                    || candidate.Movement != null
                    || candidate.IsOnMission()
                )
                    continue;

                int candidateRating = candidate.GetEffectiveRating(rating);
                if (candidateRating <= selectedRating)
                    continue;

                selected = candidate;
                selectedRating = candidateRating;
            }
            return selected;
        }
    }
}
