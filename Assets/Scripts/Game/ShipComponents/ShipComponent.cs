using System;
using System.Collections.Generic;
using System.Numerics;
using Rebellion.Util.Serialization;

namespace Rebellion.Game.ShipComponents
{
    /// <summary>
    /// Determines whether component damage is possible and how long it lasts.
    /// </summary>
    public enum ComponentDisableBehavior
    {
        Never,
        BattleOnly,
        UntilRepaired,
    }

    /// <summary>
    /// Base state shared by physical components installed on a ship.
    /// </summary>
    [PersistableObject]
    public abstract class ShipComponent
    {
        /// <summary>
        /// Identifies an individual part within the ship when addressed by combat or content.
        /// </summary>
        [PersistableAttribute]
        public string ComponentID { get; set; }

        public double Health { get; set; } = 100;

        /// <summary>
        /// Persisted health when the component differs from its authored full health.
        /// </summary>
        public double? CurrentHealth { get; set; }

        /// <summary>
        /// Overrides the damage policy of the unit that installs this part.
        /// </summary>
        public ComponentDisableBehavior? DisableBehavior { get; set; }

        public bool Targetable { get; set; }

        internal bool IsOperational => (CurrentHealth ?? Health) > 0;
        internal bool NeedsRepair => CurrentHealth is { } currentHealth && currentHealth < Health;

        /// <summary>
        /// The optional model node to which the component is attached. An omitted path uses the hull.
        /// </summary>
        public string ModelNodePath { get; set; }

        public string ModelPath { get; set; }
        public string DestroyedModelNodePath { get; set; }
        public CombatEffect DestructionEffect { get; set; }
        public string ExplosionOriginNodePath { get; set; }
        public ComponentBounds Bounds { get; set; }

        /// <summary>
        /// The optional unscaled position, with positive X to starboard and positive Z forward.
        /// </summary>
        public Vector3? Position { get; set; }

        /// <summary>
        /// Determines whether the part's combat state requires an explicit identity.
        /// </summary>
        /// <param name="componentType">The installed component type.</param>
        /// <returns>True when combat needs to address the part by ID.</returns>
        public static bool RequiresComponentID(Type componentType) =>
            componentType != typeof(DockingPort) && componentType != typeof(GravityWellGenerator);

        /// <summary>
        /// Gets the default policy for parts without an override.
        /// </summary>
        /// <param name="isStarfighter">Whether the part belongs to a fighter squadron.</param>
        /// <returns>The owning unit type's default behavior.</returns>
        public static ComponentDisableBehavior GetDefaultDisableBehavior(bool isStarfighter) =>
            isStarfighter ? ComponentDisableBehavior.Never : ComponentDisableBehavior.UntilRepaired;

        /// <summary>
        /// Resolves the part's damage policy using the owning unit's default when omitted.
        /// </summary>
        /// <param name="isStarfighter">Whether the part belongs to a fighter squadron.</param>
        /// <returns>The effective damage policy.</returns>
        internal ComponentDisableBehavior GetDisableBehavior(bool isStarfighter) =>
            DisableBehavior ?? GetDefaultDisableBehavior(isStarfighter);

        /// <summary>
        /// Checks whether battle damage may change this part's health.
        /// </summary>
        /// <param name="isStarfighter">Whether the part belongs to a fighter squadron.</param>
        /// <returns>True when the part has health and can take damage.</returns>
        internal bool CanBeDisabled(bool isStarfighter) =>
            Health > 0 && GetDisableBehavior(isStarfighter) != ComponentDisableBehavior.Never;

        /// <summary>
        /// Reads the damage that a part carries between battles.
        /// </summary>
        /// <param name="isStarfighter">Whether the part belongs to a fighter squadron.</param>
        /// <returns>The carried health override, or null for full health.</returns>
        internal double? GetCampaignHealth(bool isStarfighter) =>
            GetDisableBehavior(isStarfighter) == ComponentDisableBehavior.UntilRepaired
                ? CurrentHealth
                : null;

        /// <summary>
        /// Checks whether the part operates under its campaign damage policy.
        /// </summary>
        /// <param name="isStarfighter">Whether the part belongs to a fighter squadron.</param>
        /// <returns>True when the part has positive campaign health.</returns>
        internal bool IsOperationalInCampaign(bool isStarfighter) =>
            (GetCampaignHealth(isStarfighter) ?? Health) > 0;

        /// <summary>
        /// Checks whether damage carried into the campaign still needs repair.
        /// </summary>
        /// <param name="isStarfighter">Whether the part belongs to a fighter squadron.</param>
        /// <returns>True when remaining campaign health is below full health.</returns>
        internal bool NeedsCampaignRepair(bool isStarfighter) =>
            NeedsRepair
            && GetDisableBehavior(isStarfighter) == ComponentDisableBehavior.UntilRepaired;

        /// <summary>
        /// Copies state shared by every ship component.
        /// </summary>
        /// <param name="copy">The destination component.</param>
        protected void CopyComponentStateTo(ShipComponent copy)
        {
            copy.ComponentID = ComponentID;
            copy.Health = Health;
            copy.CurrentHealth = CurrentHealth;
            copy.DisableBehavior = DisableBehavior;
            copy.Targetable = Targetable;
            copy.ModelNodePath = ModelNodePath;
            copy.ModelPath = ModelPath;
            copy.DestroyedModelNodePath = DestroyedModelNodePath;
            copy.DestructionEffect = DestructionEffect?.CreateCopy();
            copy.ExplosionOriginNodePath = ExplosionOriginNodePath;
            copy.Bounds = Bounds?.CreateCopy();
            copy.Position = Position;
        }

        /// <summary>
        /// Creates an independent copy of the component.
        /// </summary>
        /// <returns>The copied component.</returns>
        public abstract ShipComponent CreateCopy();
    }

    /// <summary>
    /// Authored bounds in the component's local coordinates.
    /// </summary>
    [PersistableObject]
    public sealed class ComponentBounds
    {
        public Vector3 Center { get; set; }
        public Vector3 Size { get; set; }

        /// <summary>
        /// Copies the component bounds.
        /// </summary>
        /// <returns>The independent copy.</returns>
        internal ComponentBounds CreateCopy() => (ComponentBounds)MemberwiseClone();
    }

    /// <summary>
    /// Provides sublight movement and maneuvering.
    /// </summary>
    [PersistableObject]
    public sealed class SublightEngine : ShipComponent
    {
        [PersistableCollectionItem(Name = "Nozzle")]
        public List<ExhaustNozzle> ExhaustNozzles { get; set; }

        /// <summary>
        /// Creates an independent copy of this engine.
        /// </summary>
        /// <returns>The copied engine.</returns>
        public override ShipComponent CreateCopy()
        {
            SublightEngine copy = new SublightEngine
            {
                ExhaustNozzles = ExhaustNozzles?.ConvertAll(nozzle => nozzle.CreateCopy()),
            };
            CopyComponentStateTo(copy);
            return copy;
        }
    }

    /// <summary>
    /// A visual exhaust outlet on a sublight engine.
    /// </summary>
    [PersistableObject]
    public sealed class ExhaustNozzle
    {
        /// <summary>
        /// Path from the engine model root, or the ship model root for an integrated engine.
        /// The node's local positive Z axis points along the exhaust.
        /// </summary>
        [PersistableAttribute]
        public string ModelNodePath { get; set; }

        /// <summary>
        /// Width of the outlet in model units.
        /// </summary>
        [PersistableAttribute]
        public float Diameter { get; set; }

        public CombatEffect Effect { get; set; }

        /// <summary>
        /// Copies the exhaust nozzle.
        /// </summary>
        /// <returns>The independent copy.</returns>
        internal ExhaustNozzle CreateCopy() =>
            new()
            {
                ModelNodePath = ModelNodePath,
                Diameter = Diameter,
                Effect = Effect?.CreateCopy(),
            };
    }

    /// <summary>
    /// Provides hyperspace travel.
    /// </summary>
    [PersistableObject]
    public sealed class Hyperdrive : ShipComponent
    {
        public int Rating { get; set; }

        /// <summary>
        /// Creates an independent copy of this hyperdrive.
        /// </summary>
        /// <returns>The copied hyperdrive.</returns>
        public override ShipComponent CreateCopy()
        {
            Hyperdrive copy = new Hyperdrive { Rating = Rating };
            CopyComponentStateTo(copy);
            return copy;
        }
    }

    /// <summary>
    /// Produces and recharges a ship's shields.
    /// </summary>
    [PersistableObject]
    public sealed class ShieldGenerator : ShipComponent
    {
        public int? Capacity { get; set; }
        public int? RechargeRate { get; set; }

        /// <summary>
        /// Creates an independent copy of this shield generator.
        /// </summary>
        /// <returns>The copied shield generator.</returns>
        public override ShipComponent CreateCopy()
        {
            ShieldGenerator copy = new ShieldGenerator
            {
                Capacity = Capacity,
                RechargeRate = RechargeRate,
            };
            CopyComponentStateTo(copy);
            return copy;
        }
    }

    /// <summary>
    /// Houses starfighters aboard a ship. The component position locates the bay entrance.
    /// </summary>
    [PersistableObject]
    public sealed class StarfighterBay : ShipComponent
    {
        public int Capacity { get; set; }
        public double? LaunchDelaySeconds { get; set; }

        public List<FlightPath> LaunchPaths { get; set; }

        /// <summary>
        /// The landing routes. An omitted list uses the launch routes in reverse.
        /// </summary>
        public List<FlightPath> RecoveryPaths { get; set; }

        /// <summary>
        /// Creates an independent copy of this starfighter bay.
        /// </summary>
        /// <returns>The copied starfighter bay.</returns>
        public override ShipComponent CreateCopy()
        {
            StarfighterBay copy = new StarfighterBay
            {
                Capacity = Capacity,
                LaunchDelaySeconds = LaunchDelaySeconds,
                LaunchPaths = LaunchPaths?.ConvertAll(path => path.CreateCopy()),
                RecoveryPaths = RecoveryPaths?.ConvertAll(path => path.CreateCopy()),
            };
            CopyComponentStateTo(copy);
            return copy;
        }
    }

    /// <summary>
    /// Restrains nearby ships with a tractor beam.
    /// </summary>
    [PersistableObject]
    public sealed class TractorBeam : ShipComponent
    {
        public int Power { get; set; }
        public int Range { get; set; }

        /// <summary>
        /// Creates an independent copy of this tractor beam.
        /// </summary>
        /// <returns>The copied tractor beam.</returns>
        public override ShipComponent CreateCopy()
        {
            TractorBeam copy = new TractorBeam { Power = Power, Range = Range };
            CopyComponentStateTo(copy);
            return copy;
        }
    }

    /// <summary>
    /// Projects a gravity well that prevents hyperspace travel.
    /// </summary>
    [PersistableObject]
    public sealed class GravityWellGenerator : ShipComponent
    {
        /// <summary>
        /// Creates an independent copy of this gravity-well generator.
        /// </summary>
        /// <returns>The copied gravity-well generator.</returns>
        public override ShipComponent CreateCopy()
        {
            GravityWellGenerator copy = new GravityWellGenerator();
            CopyComponentStateTo(copy);
            return copy;
        }
    }
}
