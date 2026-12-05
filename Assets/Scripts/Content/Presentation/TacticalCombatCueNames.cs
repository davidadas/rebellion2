using System;
using System.Collections.Generic;

namespace Rebellion.Content
{
    /// <summary>
    /// Binds authored audio names to encounter events used by the playback queue.
    /// </summary>
    internal static class TacticalCombatCueNames
    {
        internal const int FirstVoiceSlot = 32;
        internal const int LastVoiceSlot = 316;
        private const int _secondFactionStart = 154;
        private const int _secondFactionEnd = 285;
        private static readonly string[] _sounds =
        {
            "CapitalLaser",
            "HeavyWeapon",
            "CapitalIon",
            "AllianceFighterLaser",
            "EmpireFighterLaser",
            "FighterIon",
            "TractorEngaged",
            "TractorReleased",
            "TargetLocked",
            "SmallExplosion",
            "MediumExplosion",
            "LargeExplosion",
            "HeavyShieldHit",
            "LaserShieldHit",
            "IonShieldHit",
            null,
            null,
            "HeavyHullHit",
            "LaserHullHit",
            "IonHullHit",
            "Superlaser",
            "EmpireFighterSelection",
            "AllianceFighterSelection",
            "LargeCapitalShipSelection",
            "MediumCapitalShipSelection",
            "SmallCapitalShipSelection",
            null,
            "FighterLaunch",
            "FighterArrival",
            "FighterRetreat",
            "CapitalShipArrival",
            "CapitalShipRetreat",
        };
        private static readonly string[] _voices = CreateVoiceNames();

        /// <summary>
        /// Finds the playback slot for a sound used by a built-in encounter event.
        /// </summary>
        /// <param name="sound">The authored sound name.</param>
        /// <returns>The event's slot, or null for sounds called by name.</returns>
        internal static int? FindSoundSlot(string sound)
        {
            int index = sound == null ? -1 : Array.IndexOf(_sounds, sound);
            return index < 0 ? null : index;
        }

        /// <summary>
        /// Finds the voice line for an encounter event addressed to the selected faction.
        /// </summary>
        /// <param name="slot">The encounter event's voice slot.</param>
        /// <param name="factionIndex">The faction's index in this encounter.</param>
        /// <returns>The authored name, or null for a slot belonging to the other side.</returns>
        internal static string GetVoiceName(int slot, int factionIndex)
        {
            bool secondFaction = slot >= _secondFactionStart && slot <= _secondFactionEnd;
            return secondFaction == (factionIndex == 1) ? _voices[slot] : null;
        }

        /// <summary>
        /// Registers the voice names shared between the two sides and each side's own callouts.
        /// </summary>
        /// <returns>The voice names indexed by event slot.</returns>
        private static string[] CreateVoiceNames()
        {
            string[] names = new string[LastVoiceSlot + 1];
            AddShared(32, 154, "FleetReady", "ManeuverAcknowledged");
            AddShared(
                34,
                156,
                GetGroupNames("BeginningManeuver", taskForces: true, fighterGroups: true)
            );
            AddShared(46, 168, "ShipManeuverComplete");
            AddShared(
                47,
                169,
                GetGroupNames("ManeuverComplete", taskForces: true, fighterGroups: true)
            );
            AddShared(59, 181, "AttackAcknowledged");
            AddShared(
                60,
                182,
                GetGroupNames("EngagingTargets", taskForces: true, fighterGroups: true)
            );
            AddShared(72, 194, "ShipOrdersComplete");
            AddShared(
                73,
                195,
                GetGroupNames("RequestingOrders", taskForces: true, fighterGroups: true)
            );
            AddShared(85, 207, "ShipTargetDestroyed");
            AddShared(
                86,
                208,
                GetGroupNames("TargetDestroyed", taskForces: true, fighterGroups: true)
            );
            AddShared(98, 220, "ShipDestroyed");
            AddShared(99, 221, GetGroupNames("ShipLost", taskForces: true, fighterGroups: false));
            AddShared(
                107,
                229,
                GetGroupNames("TakingLosses", taskForces: false, fighterGroups: true)
            );
            Add(
                233,
                "RedGroupFightersLaunched",
                "BlueGroupFightersLaunched",
                "GreenGroupFightersLaunched",
                "GoldGroupFightersLaunched"
            );
            AddShared(
                111,
                237,
                GetGroupNames("AssumingFormation", taskForces: true, fighterGroups: false)
            );
            AddShared(119, 245, "MissionAcknowledged");
            AddShared(
                120,
                246,
                GetGroupNames("MissionAcknowledged", taskForces: true, fighterGroups: true)
            );
            AddShared(
                132,
                258,
                "CommandCapacityFull",
                "FighterPilotsEjecting",
                "CrewAbandoningShip"
            );
            AddShared(
                135,
                261,
                GetGroupNames("FightersRecovered", taskForces: false, fighterGroups: true)
            );
            AddShared(
                139,
                265,
                GetGroupNames("InsufficientDockingSpace", taskForces: false, fighterGroups: true)
            );
            AddShared(143, 269, "PreparingHyperspaceJump");
            Add(
                144,
                "DeathStarApproaching",
                "DeathStarFiringAtFleet",
                "DeathStarAttackOpportunity",
                "DeathStarShieldGeneratorDetected",
                "TooManyEnemyFightersForDeathStarAttack"
            );
            AddShared(149, 270, "ShipsUnableToEnterHyperspace");
            Add(
                271,
                "UnrecoveredFightersWillBeStranded",
                "InsufficientDockingSpaceFightersWillBeStranded",
                "DeathStarFiring",
                "DeathStarSuperlaserRecharging",
                "DeathStarSuperlaserReady",
                "DeathStarLineOfFireBlocked",
                "DeathStarUnderAttack",
                "DeathStarAttackBrokenOff",
                "DeathStarDestroyed"
            );
            AddShared(
                150,
                280,
                "WithdrawalComplete",
                "EnemyFleetWithdrawing",
                "EnemyFleetDestroyed",
                "FleetDestroyed"
            );
            Add(284, "InsufficientFightersToProtectDeathStar", "DeathStarAttackContinuing");
            Add(
                286,
                "AttackRunAllWingsReportIn",
                "AttackRunAttackSpeed",
                "AttackRunStayLow",
                "AttackRunExhaustPortLocked",
                "AttackRunSwitchToTargetingComputer",
                "AttackRunWatchYourBack",
                "AttackRunStabilizeRearDeflectors",
                "AttackRunEnemyOnYourTail",
                "AttackRunStayOnTarget",
                "AttackRunEject",
                "AttackRunExhaustPortNotVisible",
                "AttackRunTargetingComputerLocked",
                "AttackRunCannotShakePursuer",
                "AttackRunCannotManeuver",
                "AttackRunPilotHit"
            );
            Add(
                301,
                "BlueGroupDeathStarAttackApproach",
                "BlueGroupDeathStarAttackCommencing",
                "BlueGroupDeathStarAttackFailed",
                "BlueGroupDeathStarTargetDestroyed",
                "GreenGroupDeathStarAttackApproach",
                "GreenGroupDeathStarAttackCommencing",
                "GreenGroupDeathStarAttackFailed",
                "GreenGroupDeathStarDestroyed",
                "GoldGroupDeathStarAttackApproach",
                "GoldGroupDeathStarAttackCommencing",
                "GoldGroupDeathStarAttackFailed",
                "GoldGroupCallAnytime",
                "RedGroupDeathStarAttackApproach",
                "RedGroupDeathStarAttackCommencing",
                "RedGroupDeathStarAttackFailed",
                "RedGroupThatsHowItsDone"
            );
            return names;

            void Add(int start, params string[] group) =>
                Array.Copy(group, 0, names, start, group.Length);

            void AddShared(int first, int second, params string[] group)
            {
                Add(first, group);
                Add(second, group);
            }
        }

        /// <summary>
        /// Builds the names for an event reported by each selected class of battle group.
        /// </summary>
        /// <param name="eventName">The name of the event reported by each group.</param>
        /// <param name="taskForces">Whether to include the eight numbered task forces.</param>
        /// <param name="fighterGroups">Whether to include the four fighter groups.</param>
        /// <returns>The names in the encounter's registration order.</returns>
        private static string[] GetGroupNames(string eventName, bool taskForces, bool fighterGroups)
        {
            List<string> names = new();
            if (taskForces)
                for (int group = 1; group <= 8; group++)
                    names.Add($"TaskForce{group}{eventName}");
            if (fighterGroups)
                foreach (string color in new[] { "Red", "Blue", "Green", "Gold" })
                    names.Add($"{color}Group{eventName}");
            return names.ToArray();
        }
    }
}
