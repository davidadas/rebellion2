using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Rebellion.Game.Combat;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;
using Rebellion.Tactical;
using UnityEngine;

namespace Rebellion.UI.SceneUI.TacticalCombat
{
    /// <summary>
    /// Formats the selected participant's requested orders, applied group routing, and system condition.
    /// </summary>
    public sealed class TacticalCombatInspection
    {
        private readonly TacticalCombatSession _session;
        private readonly Func<string, string> _getFighterLabel;
        private readonly UIContext _uiContext;
        private CombatUnit _inspectedUnit;
        private Texture2D[] _portraits;

        /// <summary>
        /// Retains the encounter that owns group membership and live movement support.
        /// </summary>
        /// <param name="session">The encounter whose right panel is being displayed.</param>
        /// <param name="getFighterLabel">The HUD label keyed by unit type.</param>
        /// <param name="uiContext">The campaign and artwork for the selected ship's personnel.</param>
        public TacticalCombatInspection(
            TacticalCombatSession session,
            Func<string, string> getFighterLabel = null,
            UIContext uiContext = null
        )
        {
            _session = session ?? throw new ArgumentNullException(nameof(session));
            _getFighterLabel = getFighterLabel;
            _uiContext = uiContext;
        }

        /// <summary>
        /// Reads one participant without substituting applied ownership for its requested assignment.
        /// </summary>
        /// <param name="unit">The inspected participant.</param>
        /// <returns>The current participant details and system images.</returns>
        public TacticalCombatInspectionData ReadUnit(CombatUnit unit)
        {
            TacticalCombatGroup requested = _session.GetRequestedGroup(unit);
            int tracked = 0;
            for (int slot = 0; slot < 8; slot++)
                if (
                    requested != null
                    && ReferenceEquals(
                        _session.GetObjectGroup(_session.PlayerSide, slot),
                        requested
                    )
                )
                {
                    tracked = slot + 1;
                    break;
                }
            string assignment =
                tracked == 0
                    ? GameText.Label("Task Force Unassigned")
                    : GameText.Label("Task Force # ")
                        + tracked.ToString(CultureInfo.InvariantCulture);
            bool friendly = unit.Side == _session.PlayerSide;
            string orders = GameText.Label("Orders Unavailable");
            string tactics = null;
            if (friendly)
            {
                orders = DescribeOrder(requested?.Order ?? TacticalCombatOrder.None, false);
                if (requested?.Order == TacticalCombatOrder.Withdraw && IsDisabled(unit))
                    orders = GameText.Label("Disabled");
                TacticalCombatGroup applied = _session.GetGroup(unit);
                if (applied?.Kind == TacticalCombatGroupKind.Command)
                {
                    if (applied.RequestedWaypoints.Count != 0)
                        orders = IsDisabled(unit)
                            ? GameText.Label("Disabled")
                            : GameText.Label("Navigating");
                    else if (applied.RequestedTargets.Count != 0)
                    {
                        if (applied.Order != TacticalCombatOrder.HoldFire)
                            orders = GameText.Label("Attacking");
                        orders += " " + applied.RequestedTargets[0].Unit?.LocalizedName();
                    }
                }
                tactics = DescribeTactics(requested?.RequestedFormation);
            }
            int hyperdrive = Level(unit.GetHyperdriveRatio());
            int movement = Level(_session.GetMovementRatio(unit));
            int tractor = Level(_session.GetTractorRatio(unit));
            int weapons = Level(_session.GetWeaponRechargeRatio(unit));
            int shields = Level(_session.GetShieldRechargeRatio(unit));
            return new TacticalCombatInspectionData(
                unit.Unit?.LocalizedName(),
                assignment,
                orders,
                tactics,
                null,
                unit.TypeID,
                shields,
                weapons,
                tractor,
                movement,
                hyperdrive,
                ReadPersonnel(unit)
            );
        }

        /// <summary>
        /// Resolves personnel on selection changes. The detached combat copy has no passengers.
        /// </summary>
        /// <param name="unit">The ship currently shown in the inspection panel.</param>
        /// <returns>Compact portraits in tactical registration order.</returns>
        private IReadOnlyList<Texture2D> ReadPersonnel(CombatUnit unit)
        {
            if (_inspectedUnit == unit)
                return _portraits;

            CapitalShip ship = _uiContext?.Game.GetSceneNodeByInstanceID<CapitalShip>(
                unit.InstanceID
            );
            _portraits =
                ship == null
                    ? Array.Empty<Texture2D>()
                    : ship.GetEmbarkedUnits<Officer>()
                        .Concat<ISceneNode>(ship.GetEmbarkedUnits<SpecialForces>())
                        .Concat(ship.GetEmbarkedUnits<Regiment>())
                        .Select(person =>
                            _uiContext.GetEntityTexture(person, small: true, smooth: true)
                        )
                        .ToArray();
            _inspectedUnit = unit;
            return _portraits;
        }

        /// <summary>
        /// Reads the category's requested type count and its applied surviving and complete fighter totals.
        /// </summary>
        /// <param name="group">The inspected fighter category.</param>
        /// <param name="category">The fixed zero-based category.</param>
        /// <returns>The category's details, retaining absent preview and count updates as null.</returns>
        public TacticalCombatInspectionData ReadFighters(TacticalCombatGroup group, int category)
        {
            string title = category switch
            {
                0 => GameText.Label("Red Group"),
                1 => GameText.Label("Blue Group"),
                2 => GameText.Label("Green Group"),
                3 => GameText.Label("Gold Group"),
                _ => string.Empty,
            };
            string orders = DescribeOrder(group.Order, true);
            if (group.RequestedWaypoints.Count != 0)
                orders = GameText.Label("Navigating");
            else if (group.RequestedTargets.Count != 0)
            {
                if (group.Order != TacticalCombatOrder.HoldFire)
                    orders = GameText.Label("Attacking");
                orders += " " + group.RequestedTargets[0].Unit?.LocalizedName();
            }
            CombatUnit selected = null;
            int selectedSlot = int.MaxValue;
            foreach (CombatUnit member in group.RequestedMembers)
            {
                if (member.Unit is not Starfighter fighter)
                    continue;
                int slot = fighter.FormationOrder ?? int.MaxValue;
                if (selected == null || slot < selectedSlot)
                {
                    selected = member;
                    selectedSlot = slot;
                }
            }
            string counts = null;
            if (selected != null)
            {
                uint matching = 0;
                uint current = 0;
                uint maximum = 0;
                foreach (CombatUnit member in group.RequestedMembers)
                    if (member.TypeID == selected.TypeID)
                        matching++;
                foreach (CombatUnit member in group.Members)
                {
                    float scale = member.MaximumHull / 8f;
                    maximum = unchecked(
                        maximum + Math.Max(1u, Truncate((double)member.MaximumHull / 8f))
                    );
                    current = unchecked(
                        current
                        + Math.Max(1u, Truncate((double)member.Hull * scale / member.MaximumHull))
                    );
                }
                counts = string.Concat(
                    _getFighterLabel?.Invoke(selected.TypeID)
                        ?? (selected.Unit?.LocalizedName() + ":"),
                    " ",
                    matching.ToString(CultureInfo.InvariantCulture),
                    " ",
                    current.ToString(CultureInfo.InvariantCulture),
                    "/",
                    maximum.ToString(CultureInfo.InvariantCulture)
                );
            }
            return new TacticalCombatInspectionData(
                title,
                null,
                orders,
                DescribeTactics(group.RequestedFormation),
                counts,
                selected?.TypeID,
                0,
                0,
                0,
                0,
                0
            );
        }

        /// <summary>
        /// Selects the status image from the unsigned truncated percentage without adding an upper clamp.
        /// </summary>
        /// <param name="ratio">The live system budget divided by its stored base.</param>
        /// <returns>The zero-based image in the five-state status sequence.</returns>
        public static int Level(double ratio)
        {
            uint percent = Truncate(ratio * 100);
            return percent > 74 ? 4
                : percent > 49 ? 3
                : percent > 24 ? 2
                : percent != 0 ? 1
                : 0;
        }

        /// <summary>
        /// Tests movement before the status text's single-precision comparison.
        /// </summary>
        /// <param name="unit">The inspected participant.</param>
        /// <returns>Whether the live movement is zero or unordered after its consumer's store.</returns>
        private bool IsDisabled(CombatUnit unit)
        {
            float movement = (float)_session.GetMovementBudget(unit);
            return movement == 0 || float.IsNaN(movement);
        }

        /// <summary>
        /// Resolves the requested order's authored display label.
        /// </summary>
        /// <param name="order">The requested group order.</param>
        /// <param name="fighter">Whether the fighter panel owns the recover label.</param>
        /// <returns>The corresponding order text.</returns>
        private static string DescribeOrder(TacticalCombatOrder order, bool fighter) =>
            order switch
            {
                TacticalCombatOrder.HoldFire => GameText.Label("Escort"),
                TacticalCombatOrder.Recover => fighter ? GameText.Label("Recover") : string.Empty,
                TacticalCombatOrder.Withdraw => GameText.Label("Withdraw"),
                TacticalCombatOrder.AttackFighters => GameText.Label("Attack Fighters"),
                TacticalCombatOrder.AttackCapitalShips => GameText.Label("Attack Capital Ships"),
                TacticalCombatOrder.AttackBattleStation => GameText.Label("Attack Death Star"),
                TacticalCombatOrder.LeftHook => GameText.Label("Left Hook"),
                TacticalCombatOrder.RightHook => GameText.Label("Right Hook"),
                TacticalCombatOrder.Hammer => GameText.Label("Hammer"),
                TacticalCombatOrder.Anvil => GameText.Label("Anvil"),
                _ => GameText.Label("No Orders"),
            };

        /// <summary>
        /// Formats the requested formation selector's tactical description.
        /// </summary>
        /// <param name="formation">The requested formation, when an owner exists.</param>
        /// <returns>The authored tactics line.</returns>
        private static string DescribeTactics(TacticalCombatFormationKind? formation) =>
            GameText.Label("Tactics: ")
            + (
                formation == TacticalCombatFormationKind.Surround
                    ? GameText.Label("Surround")
                    : GameText.Label("Stand Off")
            );

        /// <summary>
        /// Converts a truncated signed 64-bit result to its low unsigned word, including the invalid result.
        /// </summary>
        /// <param name="value">The retained arithmetic result.</param>
        /// <returns>The low 32 bits, or zero for the indefinite signed 64-bit conversion.</returns>
        private static uint Truncate(double value) =>
            double.IsNaN(value) || value < long.MinValue || value >= 9223372036854775808d
                ? 0
                : unchecked((uint)(long)value);
    }

    /// <summary>
    /// Carries one inspection update; null detail text leaves that panel's retained text untouched.
    /// </summary>
    public readonly struct TacticalCombatInspectionData
    {
        public string Name { get; }
        public string Assignment { get; }
        public string Orders { get; }
        public string Tactics { get; }
        public string FighterCounts { get; }
        public string PreviewTypeID { get; }
        public int Shields { get; }
        public int Weapons { get; }
        public int Tractor { get; }
        public int Movement { get; }
        public int Hyperdrive { get; }
        public IReadOnlyList<Texture2D> Personnel { get; }

        /// <summary>
        /// Captures formatted detail rows, optional preview changes, and five system image levels.
        /// </summary>
        /// <param name="name">The unit or category label.</param>
        /// <param name="assignment">The tracked task-force label, when updated.</param>
        /// <param name="orders">The order and optional first target label.</param>
        /// <param name="tactics">The tactics row, when updated.</param>
        /// <param name="fighterCounts">The fighter type and counts, when updated.</param>
        /// <param name="previewTypeID">The addressed type image, when updated.</param>
        /// <param name="shields">The shield-recharge image level.</param>
        /// <param name="weapons">The weapon-recharge image level.</param>
        /// <param name="tractor">The tractor-power image level.</param>
        /// <param name="movement">The engine image level.</param>
        /// <param name="hyperdrive">The hyperdrive image level.</param>
        /// <param name="personnel">Compact portraits of the ship's embarked personnel.</param>
        public TacticalCombatInspectionData(
            string name,
            string assignment,
            string orders,
            string tactics,
            string fighterCounts,
            string previewTypeID,
            int shields,
            int weapons,
            int tractor,
            int movement,
            int hyperdrive,
            IReadOnlyList<Texture2D> personnel = null
        )
        {
            Name = name;
            Assignment = assignment;
            Orders = orders;
            Tactics = tactics;
            FighterCounts = fighterCounts;
            PreviewTypeID = previewTypeID;
            Shields = shields;
            Weapons = weapons;
            Tractor = tractor;
            Movement = movement;
            Hyperdrive = hyperdrive;
            Personnel = personnel ?? Array.Empty<Texture2D>();
        }
    }
}
