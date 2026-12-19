using System.Collections.Generic;
using Rebellion.Content;
using Rebellion.Game.Combat;
using Rebellion.Game.Results;
using Rebellion.Game.ShipComponents;
using CommandKind = Rebellion.Game.Combat.ActiveBattle.CommandKind;

namespace Rebellion.Tactical
{
    public sealed partial class TacticalCombatSession
    {
        /// <summary>
        /// Queues the destruction report for the credited actor's applied group and current category.
        /// </summary>
        /// <param name="victim">The unit whose hull was lost.</param>
        /// <param name="attackerInstanceID">The firing unit's captured identity.</param>
        private void ReportDestruction(CombatUnit victim, string attackerInstanceID)
        {
            if (
                attackerInstanceID == null
                || !_unitsByID.TryGetValue(attackerInstanceID, out CombatUnit attacker)
            )
                return;
            if (_synchronizationAuthority)
                foreach (TacticalCombatSide side in _sides)
                    ReportFactionDestruction(victim, attacker, side.Side);
            else
                ReportFactionDestruction(victim, attacker, PlayerSide);
        }

        /// <summary>
        /// Selects one faction's existing kill, loss, category, and personnel cues from the same destruction.
        /// </summary>
        /// <param name="victim">The destroyed participant.</param>
        /// <param name="attacker">The credited firing participant.</param>
        /// <param name="side">The faction receiving its command report.</param>
        private void ReportFactionDestruction(
            CombatUnit victim,
            CombatUnit attacker,
            CombatSide side
        )
        {
            bool credited = attacker.Side == side;
            CombatUnit actor = credited ? attacker : victim;
            string cue = credited ? "ShipTargetDestroyed" : "ShipDestroyed";
            if (GetGroup(actor) is TacticalCombatGroup group)
            {
                if (actor.IsFighter)
                {
                    int category = GetReportFighterCategory(group, side);
                    if (category < 0)
                        return;
                    if (category < 4)
                        cue = TacticalCombatAudio.GetGroupVoiceCue(
                            credited ? "TargetDestroyed" : "TakingLosses",
                            category,
                            fighterGroup: true
                        );
                }
                else
                {
                    if (
                        !credited
                        && _personnelHostCounts.TryGetValue(victim.InstanceID, out int count)
                    )
                        for (int index = 0; index < count; index++)
                            EnqueueFactionVoice(side, "CrewAbandoningShip");
                    int category = GetReportObjectCategory(group, side);
                    if (category >= 0)
                        cue = TacticalCombatAudio.GetGroupVoiceCue(
                            credited ? "TargetDestroyed" : "ShipLost",
                            category,
                            fighterGroup: false
                        );
                }
            }
            EnqueueFactionVoice(side, cue);
        }

        /// <summary>
        /// Finds an applied capital group in the player's current command slots.
        /// </summary>
        /// <param name="group">The applied capital group.</param>
        /// <param name="side">The receiving faction's retained category owner.</param>
        /// <returns>The matching command slot, or minus one when it has no slot.</returns>
        private int GetReportObjectCategory(TacticalCombatGroup group, CombatSide side)
        {
            for (int category = 0; category < 8; category++)
                if (ReferenceEquals(_objectGroups[(int)side, category], group))
                    return category;
            return -1;
        }

        /// <summary>
        /// Resolves a fighter group's current slot or retained deployment category.
        /// </summary>
        /// <param name="group">The applied fighter group.</param>
        /// <param name="side">The receiving faction's retained category owner.</param>
        /// <returns>The resolved category, or minus one for an unavailable fighter group.</returns>
        private int GetReportFighterCategory(TacticalCombatGroup group, CombatSide side)
        {
            for (int category = 0; category < 4; category++)
                if (ReferenceEquals(_fighterGroups[(int)side, category], group))
                    return category;
            return group.IsFighterGroup ? group.FighterCategory : -1;
        }

        /// <summary>
        /// Checks the ordinary display states admitted by destruction and scuttling commands.
        /// Hull strength is evaluated separately by each command.
        /// </summary>
        /// <param name="unit">The registered encounter participant.</param>
        /// <returns>Whether the unit remains in an admitted display state.</returns>
        private static bool IsActiveDisplayObject(CombatUnit unit) =>
            unit?.IsActiveDisplayObject == true;

        /// <summary>
        /// Applies a queued system change and updates any affected tractor link.
        /// </summary>
        /// <param name="source">The unit receiving the system change.</param>
        /// <param name="change">The queued disruption, damage, or repair.</param>
        private void ApplySystemChange(CombatUnit source, TacticalSystemEvent change)
        {
            if (change.Kind == TacticalSystemEventKind.Disruption)
            {
                if (change.AttackDelay.HasValue && change.MovementDelay.HasValue)
                    source.ApplyDisruption(change.AttackDelay.Value, change.MovementDelay.Value);
                for (int arc = 0; arc < 4; arc++)
                    if ((change.DischargedArcMask & (1 << arc)) != 0)
                        source.ClearBattery((TacticalWeaponArc)arc);
            }
            else
            {
                bool withdrawingWithDrive =
                    change.System == TacticalShipSystem.Hyperdrive
                    && !change.IsRepair
                    && source.IsFighter
                    && source.IsTargetable
                    && GetSide(source.Side).IsWithdrawing
                    && GetRequestedGroup(source)?.Order == TacticalCombatOrder.Withdraw
                    && source.HasHyperdrive;
                TacticalCombatDamage.ApplyComponentEvent(source, change.System, change.IsRepair);
                if (withdrawingWithDrive && !source.HasHyperdrive)
                    SetOrder(
                        CreateGroup(new[] { source }, TacticalCombatGroupKind.Fighter),
                        TacticalCombatOrder.Recover
                    );
                if (
                    !change.IsRepair
                    && change.System == TacticalShipSystem.TractorBeam
                    && source.TractorTargetID != null
                    && TacticalCombatMotion.GetTractorContribution(
                        source,
                        GetUnit(source.TractorTargetID),
                        retained: true
                    ) == 0
                )
                    RequestTractorUnlock(source);
            }
            RefreshTractorContribution(source);
            SystemChanged?.Invoke(source, change);
        }

        /// <summary>
        /// Applies scuttling only to an active display object with ordered positive hull strength.
        /// </summary>
        /// <param name="unit">The unit addressed by the scuttling request.</param>
        private void Scuttle(CombatUnit unit)
        {
            if (!IsActiveDisplayObject(unit) || !(unit.Hull > 0))
                return;
            Audio.Enqueue(TacticalCombatAudio.GetExplosionSound(unit));
            DestructionEffectRequested?.Invoke(unit);
            Destroy(unit);
        }

        /// <summary>
        /// Applies destruction, carrier payload losses, reservation cleanup, and spatial removal.
        /// </summary>
        /// <param name="unit">The destroyed tactical unit.</param>
        private void Destroy(CombatUnit unit)
        {
            if (unit.Status == CombatUnitStatus.Destroyed)
                return;
            if (unit.IsBattleStation)
                BattleStation.Destroy();
            else
                unit.Destroy();
            unit.Status = CombatUnitStatus.Destroyed;
            _initiallyDockedFighters.Remove(unit);
            RequestTractorUnlock(unit);
            RemoveFromGroup(unit);
            _spatial.Update(unit);
            if (_carriers.TryGetValue(unit.InstanceID, out TacticalCombatCarrier carrier))
            {
                foreach (CombatUnit fighter in _units)
                    if (fighter.IsFighter && fighter.CarrierID == unit.InstanceID)
                    {
                        if (fighter.Status is CombatUnitStatus.Docked or CombatUnitStatus.Recovered)
                            Destroy(fighter);
                        else if (_recoveries.ContainsKey(fighter))
                            ReleaseRecovery(fighter);
                    }
                carrier.Clear();
            }
            else
            {
                ReleaseRecovery(unit);
                if (
                    unit.CarrierID != null
                    && _carriers.TryGetValue(unit.CarrierID, out TacticalCombatCarrier host)
                )
                    host.Detach(unit);
                unit.CarrierID = null;
            }
            RefreshTractorContribution(unit);
            UnitDestroyed?.Invoke(unit);
        }

        /// <summary>
        /// Requests a tractor lock or unlock while allowing only one unresolved tractor command per ship.
        /// </summary>
        /// <param name="unit">The tractor source.</param>
        /// <param name="target">The designated primary target.</param>
        private void RequestTractorTarget(CombatUnit unit, CombatUnit target)
        {
            if (
                unit.TractorCommandPending
                || unit.TractorPower == 0
                || float.IsNaN(unit.TractorPower)
            )
                return;
            bool inRange =
                target != null && TacticalCombatMotion.GetTractorContribution(unit, target) > 0;
            if (unit.TractorTargetID != null)
            {
                if (
                    inRange
                    && target.IsActiveDisplayObject
                    && target.InstanceID == unit.TractorTargetID
                )
                    return;
                RequestTractorUnlock(unit);
            }
            else if (inRange)
            {
                unit.TractorCommandPending = true;
                QueueCommand(new Command(CommandKind.TractorLock, unit, target));
            }
        }

        /// <summary>
        /// Queues the release of a retained tractor link.
        /// </summary>
        /// <param name="source">The unit applying the tractor beam.</param>
        private void RequestTractorUnlock(CombatUnit source)
        {
            if (source.TractorTargetID == null)
                return;
            source.TractorCommandPending = true;
            QueueCommand(
                new Command(CommandKind.TractorUnlock, source, GetUnit(source.TractorTargetID))
            );
        }

        /// <summary>
        /// Adds a retained tractor contributor after active-object command admission.
        /// </summary>
        /// <param name="source">The unit applying the tractor beam.</param>
        /// <param name="target">The unit whose movement chain retains the source.</param>
        private void ApplyTractorLock(CombatUnit source, CombatUnit target)
        {
            // A rejected lock leaves its original request pending.
            if (!IsActiveDisplayObject(source) || !IsActiveDisplayObject(target))
                return;
            source.TractorCommandPending = false;
            if (
                !_tractorSources.TryGetValue(target, out SortedDictionary<uint, CombatUnit> sources)
            )
            {
                sources = new();
                _tractorSources.Add(target, sources);
            }
            if (sources.Count == 0)
            {
                Audio.Enqueue(TacticalCombatSound.TractorEngaged);
                SetTractorSources(target, true);
            }
            source.TractorTargetID = target.InstanceID;
            sources.TryAdd(unchecked((uint)source.Index), source);
            target.TractorRestraint = GetTractorRestraint(target);
        }

        /// <summary>
        /// Removes an addressed contributor and announces every resulting empty tractor chain.
        /// </summary>
        /// <param name="source">The contributor addressed by the command.</param>
        /// <param name="target">The resolved target whose chain is updated.</param>
        private void ApplyTractorUnlock(CombatUnit source, CombatUnit target)
        {
            source.TractorCommandPending = false;
            source.TractorTargetID = null;
            if (target == null)
                return;
            bool populated = _tractorSources.TryGetValue(
                target,
                out SortedDictionary<uint, CombatUnit> sources
            );
            if (populated)
                sources.Remove(unchecked((uint)source.Index));
            if (!populated || sources.Count == 0)
            {
                Audio.Enqueue(TacticalCombatSound.TractorReleased);
                SetTractorSources(target, false);
            }
            target.TractorRestraint = GetTractorRestraint(target);
        }

        /// <summary>
        /// Stores and publishes the change to a unit's tractor restraint source chain.
        /// </summary>
        /// <param name="target">The unit whose restraint sources changed.</param>
        /// <param name="populated">Whether at least one tractor source remains.</param>
        internal void SetTractorSources(CombatUnit target, bool populated)
        {
            target.HasTractorSources = populated;
            TractorSourcesChanged?.Invoke(target, populated);
        }

        /// <summary>
        /// Adds retained tractor contributions in unsigned source-key order with a store after every addition.
        /// </summary>
        /// <param name="target">The unit whose retained tractor chain is read.</param>
        /// <returns>The rounded sum of its current contributors, without a health or participation filter.</returns>
        private float GetTractorRestraint(CombatUnit target)
        {
            if (_synchronizationReplica)
                return target.TractorRestraint;
            float restraint = 0;
            if (_tractorSources.TryGetValue(target, out SortedDictionary<uint, CombatUnit> sources))
                foreach (CombatUnit source in sources.Values)
                    restraint = (float)(
                        (double)restraint
                        + TacticalCombatMotion.GetTractorContribution(
                            source,
                            target,
                            retained: true
                        )
                    );
            return restraint;
        }

        /// <summary>
        /// Refreshes the one retained target affected by a contributor's hull or tractor-system mutation.
        /// </summary>
        /// <param name="source">The contributor whose current budget changed.</param>
        private void RefreshTractorContribution(CombatUnit source)
        {
            CombatUnit target = GetUnit(source.TractorTargetID);
            if (target != null)
                target.TractorRestraint = GetTractorRestraint(target);
        }

        /// <summary>
        /// Refreshes stored movement inputs after a retained lock or system mutation without changing link ownership.
        /// </summary>
        private void UpdateTractorRestraint()
        {
            foreach (CombatUnit unit in _units)
                unit.TractorRestraint = GetTractorRestraint(unit);
        }
    }
}
