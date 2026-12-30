using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game.Combat;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using CommandKind = Rebellion.Game.Combat.ActiveBattle.CommandKind;

namespace Rebellion.Tactical
{
    public sealed partial class TacticalCombatSession
    {
        private bool _checkRemainingWeapons;

        /// <summary>
        /// Rechecks a shared encounter after a loss once the last impacts and system changes settle.
        /// </summary>
        private void CheckTrappedForces()
        {
            if (
                !_checkRemainingWeapons
                || BattleStation != null
                || _sides[0].IsWithdrawing
                || _sides[1].IsWithdrawing
            )
                return;
            if (_weaponCommands.Count != 0)
                return;
            foreach (var bucket in _commands.Values)
            foreach (var command in bucket)
                if (
                    command.Kind
                    is CommandKind.Hit
                        or CommandKind.Fire
                        or CommandKind.FireWeapon
                        or CommandKind.System
                        or CommandKind.Destroy
                )
                    return;

            _checkRemainingWeapons = false;
            bool attackerRoute = HasWithdrawalRoute(GetSide(CombatSide.Attacker));
            bool defenderRoute = HasWithdrawalRoute(GetSide(CombatSide.Defender));
            bool attacker = false,
                defender = false;
            foreach (CombatUnit unit in _registeredMobileUnits)
            {
                if (!unit.IsAlive || unit.Status == CombatUnitStatus.Withdrawn)
                    continue;
                if (
                    TacticalCombatDamage.CanRepairComponent(unit)
                    || (unit.Side == CombatSide.Attacker ? attackerRoute : defenderRoute)
                        && unit.HasHyperdrive
                )
                    return;
                if (unit.IsEngaged)
                {
                    attacker |= unit.Side == CombatSide.Attacker;
                    defender |= unit.Side == CombatSide.Defender;
                }
            }
            if (
                !attacker
                || !defender
                || TacticalCombatFireControl.CanDamageHulls(
                    _registeredMobileUnits
                        .Where(unit => unit.IsAlive && unit.Status != CombatUnitStatus.Withdrawn)
                        .Select(unit => (unit.Unit, unit.Side))
                )
            )
                return;

            // Trapped, unarmed forces have no surviving side, as in campaign resolution.
            foreach (CombatUnit unit in _registeredMobileUnits)
                Scuttle(unit);
        }

        /// <summary>
        /// Starts the terminal assessment once active movement and object counting find an inactive faction.
        /// </summary>
        private void CheckCompletion()
        {
            if (_completionStarted)
                return;
            CheckTrappedForces();
            TacticalCombatForceAssessment first = CaptureForceAssessment(_sides[0]);
            TacticalCombatForceAssessment second = CaptureForceAssessment(_sides[1]);
            TacticalCombatForceAssessment alliance = _sides[0].FactionIndex == 0 ? first : second;
            TacticalCombatForceAssessment empire = _sides[0].FactionIndex == 1 ? first : second;
            if (
                !_ending.TryBegin(
                    alliance,
                    empire,
                    BattleStation?.IsOperational == true,
                    BattleStation?.HasDeparted == true
                )
            )
                return;
            if (_synchronizationAuthority)
            {
                CombatSide remote =
                    PlayerSide == CombatSide.Attacker ? CombatSide.Defender : CombatSide.Attacker;
                AnnounceEnding(remote);
            }
            AnnounceEnding(PlayerSide);
            AssignSurvivors();
            _completionStarted = true;
            bool attacker =
                first.ActiveCount != 0
                || BattleStation?.Unit.Side == CombatSide.Attacker && BattleStation.IsOperational;
            bool defender =
                second.ActiveCount != 0
                || BattleStation?.Unit.Side == CombatSide.Defender && BattleStation.IsOperational;
            Winner =
                attacker == defender ? SpaceCombatCompletedResult.BattleOutcome.Draw
                : attacker ? SpaceCombatCompletedResult.BattleOutcome.Attacker
                : SpaceCombatCompletedResult.BattleOutcome.Defender;
            _outcomes[0] = GetEndingOutcome(CombatSide.Attacker, attacker);
            _outcomes[1] = GetEndingOutcome(CombatSide.Defender, defender);
        }

        /// <summary>
        /// Requests the terminal cue for the indicated faction.
        /// </summary>
        /// <param name="recipient">The faction side receiving the terminal notification.</param>
        private void AnnounceEnding(CombatSide recipient)
        {
            string cue = _ending.GetTerminalVoice(GetSide(recipient).FactionIndex);
            if (cue != null)
                EnqueueFactionVoice(recipient, cue);
        }

        /// <summary>
        /// Counts active-root members separately from ordinary roster participation and completed departures.
        /// </summary>
        /// <param name="side">The faction whose withdrawal and object facts are captured.</param>
        /// <returns>The immutable terminal assessment.</returns>
        private TacticalCombatForceAssessment CaptureForceAssessment(TacticalCombatSide side)
        {
            int active = 0;
            bool stillActive = false;
            bool departed = false;
            foreach (CombatUnit unit in _units)
            {
                if (unit.Side != side.Side || unit.IsBattleStation)
                    continue;
                if (unit.IsEngaged)
                    active++;
                stillActive |=
                    unit.Status
                        is CombatUnitStatus.Active
                            or CombatUnitStatus.PreparingHyperspace
                            or CombatUnitStatus.EnteringHyperspace
                            or CombatUnitStatus.AwaitingWithdrawal;
                departed |= unit.Status == CombatUnitStatus.Withdrawn;
            }
            int withdrawalState = side.WithdrawalPhase.HasValue
                ? (int)side.WithdrawalPhase.Value
                : 0;
            return new TacticalCombatForceAssessment(
                active,
                withdrawalState,
                stillActive,
                departed
            );
        }

        /// <summary>
        /// Gets the resolved side outcome captured when active combat ended.
        /// </summary>
        /// <param name="side">The requested encounter side.</param>
        /// <returns>The side's resolved participation outcome.</returns>
        public SpaceCombatCompletedResult.SideOutcome GetOutcome(CombatSide side) =>
            _outcomes[(int)side];

        /// <summary>
        /// Captures final losses, component damage, recovery assignments, and actual departures without mutating campaign units.
        /// </summary>
        /// <returns>The completed encounter's unit outcomes.</returns>
        public SpaceCombatCompletedResult CaptureResult()
        {
            if (!IsComplete)
                throw new InvalidOperationException("The tactical encounter has not completed.");

            SpaceCombatCompletedResult result = new()
            {
                Winner = Winner,
                AttackerOutcome = _outcomes[0],
                DefenderOutcome = _outcomes[1],
                IterationsCompleted = unchecked((int)(_scheduler?.Progress ?? 0)),
            };
            foreach (CombatUnit unit in _units)
            {
                if (HasDeparted(unit))
                {
                    result.WithdrawnUnits.Add(unit.Unit);
                    result.WithdrawnUnitInstanceIDs.Add(unit.InstanceID);
                }

                if (unit.Unit is CapitalShip ship)
                {
                    ComponentDamageResult[] components = ship.GetInstalledComponents()
                        .Where(part =>
                            !string.IsNullOrWhiteSpace(part.ComponentID)
                            && (part.Health > 0 || part.CurrentHealth.HasValue)
                        )
                        .Select(part => new ComponentDamageResult
                        {
                            ComponentID = part.ComponentID,
                            CurrentHealth = part.CurrentHealth ?? part.Health,
                        })
                        .ToArray();
                    result.ShipDamage.Add(
                        new ShipDamageResult
                        {
                            Ship = ship,
                            ShipInstanceID = unit.InstanceID,
                            HullBefore = (int)unit.InitialHull,
                            HullAfter = GetCapitalResultHull(unit),
                            ComponentDamage = components.Length == 0 ? null : components,
                        }
                    );
                }
                else if (unit.Unit is Starfighter fighter)
                {
                    CombatUnit carrier = unit.Status
                        is CombatUnitStatus.Docked
                            or CombatUnitStatus.Recovered
                        ? GetUnit(unit.CarrierID)
                        : null;
                    result.FighterLosses.Add(
                        new FighterLossResult
                        {
                            Fighter = fighter,
                            FighterInstanceID = unit.InstanceID,
                            SquadsBefore = unit.InitialSquadronSize,
                            SquadsAfter = GetFighterResultCount(unit),
                        }
                    );
                    result.FighterRecovery.Add(
                        new FighterRecoveryResult
                        {
                            Fighter = fighter,
                            FighterInstanceID = unit.InstanceID,
                            Carrier = carrier?.Unit as CapitalShip,
                            CarrierInstanceID =
                                carrier?.Unit is CapitalShip ? carrier.InstanceID : null,
                            DepartedIndependently = _departed.Contains(unit),
                        }
                    );
                }
            }
            return result;
        }

        /// <summary>
        /// Captures hull for campaign import, retaining at least one point for a non-destroyed ordinary ship.
        /// Battle stations export their separate stored hull pool directly.
        /// </summary>
        /// <param name="unit">The capital ship whose final tactical state is being captured.</param>
        /// <returns>The truncated hull count carried into the campaign result.</returns>
        private static int GetCapitalResultHull(CombatUnit unit)
        {
            float hull = unit.Hull;
            if (unit.IsBattleStation)
                return TruncateResultCount(hull);
            if (unit.Status == CombatUnitStatus.Destroyed)
                return 0;
            return TruncateResultCount(hull < 1 ? 1 : hull);
        }

        /// <summary>
        /// Captures squadron strength from the retained participation state and final hull pool.
        /// </summary>
        /// <param name="unit">The fighter squadron whose final tactical state is being captured.</param>
        /// <returns>Zero for a destroyed squadron, or its truncated count with a zero count replaced by one.</returns>
        private static int GetFighterResultCount(CombatUnit unit)
        {
            if (unit.Status == CombatUnitStatus.Destroyed)
                return 0;
            int count = TruncateResultCount((double)unit.Hull / 8);
            return count == 0 ? 1 : count;
        }

        /// <summary>
        /// Truncates a final pool through a signed 64-bit count before retaining its low 32 bits.
        /// Nonfinite and out-of-range values carry a zero low word.
        /// </summary>
        /// <param name="value">The final hull or squadron count before integer conversion.</param>
        /// <returns>The low 32 bits of the truncated count.</returns>
        private static int TruncateResultCount(double value)
        {
            if (
                double.IsNaN(value)
                || value < -9223372036854775808d
                || value >= 9223372036854775808d
            )
                return 0;
            return unchecked((int)(long)value);
        }

        /// <summary>
        /// Checks whether a unit or its recovered carrier completed departure.
        /// </summary>
        /// <param name="unit">The surviving encounter unit.</param>
        /// <returns>Whether its final campaign location must follow a departure route.</returns>
        public bool HasDeparted(CombatUnit unit)
        {
            if (_departed.Contains(unit))
                return true;

            CombatUnit carrier =
                unit.IsFighter
                && unit.Status is CombatUnitStatus.Docked or CombatUnitStatus.Recovered
                    ? GetUnit(unit.CarrierID)
                    : null;
            return carrier != null && _departed.Contains(carrier);
        }

        /// <summary>
        /// Captures whether an inactive side departed or lost all active forces.
        /// </summary>
        /// <param name="side">The resolved side.</param>
        /// <param name="active">Whether active units remain.</param>
        /// <returns>The resolved side outcome.</returns>
        private SpaceCombatCompletedResult.SideOutcome GetEndingOutcome(
            CombatSide side,
            bool active
        )
        {
            if (active)
                return SpaceCombatCompletedResult.SideOutcome.Active;
            foreach (CombatUnit unit in _departed)
                if (unit.Side == side)
                    return SpaceCombatCompletedResult.SideOutcome.Withdrawn;
            return SpaceCombatCompletedResult.SideOutcome.Destroyed;
        }

        /// <summary>
        /// Assigns retained fighters to ordinary carriers in registration order, then to the eligible station.
        /// </summary>
        private void AssignSurvivors()
        {
            _directCommandsSuspended = true;
            List<CombatUnit> fighters = new();
            int[] spareBerths = new int[2];
            foreach (CombatUnit unit in _registeredMobileUnits)
            {
                if (!unit.IsFighter)
                {
                    if (CanReceiveSurvivors(unit))
                        spareBerths[(int)unit.Side] += Math.Max(
                            0,
                            ((CapitalShip)unit.Unit).StarfighterCapacity
                                - _carriers[unit.InstanceID].CampaignReservations
                        );
                }
                else if (
                    unit.IsActiveDisplayObject
                    || unit.Status
                        is CombatUnitStatus.Docked
                            or CombatUnitStatus.Recovered
                            or CombatUnitStatus.Withdrawn
                )
                {
                    fighters.Add(unit);
                    spareBerths[(int)unit.Side]--;
                }
            }
            // Preserve normal reassignment order unless a side has fewer berths than survivors.
            foreach (
                CombatUnit fighter in fighters.OrderBy(unit =>
                    spareBerths[(int)unit.Side] < 0 && unit.HasHyperdrive
                )
            )
            {
                bool attached = false;
                foreach (CombatUnit carrier in _registeredMobileUnits)
                {
                    if (
                        carrier.Side == fighter.Side
                        && CanReceiveSurvivors(carrier)
                        && TryAssignSurvivor(fighter, _carriers[carrier.InstanceID])
                    )
                    {
                        attached = true;
                        break;
                    }
                }
                if (
                    !attached
                    && GetSide(fighter.Side).FactionIndex == 1
                    && BattleStation != null
                    && (BattleStation.IsOperational || BattleStation.HasDeparted)
                )
                    TryAssignSurvivor(fighter, _carriers[BattleStation.Unit.InstanceID]);
            }
        }

        /// <summary>
        /// Checks whether a mobile carrier can receive survivors at the end of combat.
        /// </summary>
        /// <param name="carrier">The candidate in the surviving roster.</param>
        /// <returns>Whether the carrier survived in combat or departed.</returns>
        private static bool CanReceiveSurvivors(CombatUnit carrier) =>
            !carrier.IsFighter
            && (
                carrier.IsActiveDisplayObject
                || carrier.Status
                    is CombatUnitStatus.EnteringHyperspace
                        or CombatUnitStatus.AwaitingWithdrawal
                        or CombatUnitStatus.Withdrawn
            );

        /// <summary>
        /// Commits a survivor's new berth and releases any prior carrier or reservation.
        /// </summary>
        /// <param name="fighter">The surviving squadron.</param>
        /// <param name="carrier">The carrier being considered for the survivor.</param>
        /// <returns>Whether the new carrier admitted the squadron.</returns>
        private bool TryAssignSurvivor(CombatUnit fighter, TacticalCombatCarrier carrier)
        {
            string previousCarrierID = fighter.CarrierID;
            if (!carrier.AttachSurvivor(fighter))
                return false;

            if (_recoveries.Remove(fighter, out var recovery) && recovery.Carrier != carrier)
                recovery.Carrier.Detach(fighter);
            if (
                previousCarrierID != null
                && previousCarrierID != carrier.Unit.InstanceID
                && _carriers.TryGetValue(previousCarrierID, out var previous)
                && previous != recovery?.Carrier
            )
                previous.Detach(fighter);
            return true;
        }

        /// <summary>
        /// Exposes the final result after the end-of-combat presentation delay.
        /// </summary>
        private void Complete()
        {
            if (IsComplete)
                return;
            ApplyPendingComponentChanges();
            IsComplete = true;
            Completed?.Invoke();
        }
    }
}
