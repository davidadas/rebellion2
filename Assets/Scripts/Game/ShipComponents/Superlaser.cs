using System.Collections.Generic;
using Rebellion.Util.Serialization;

namespace Rebellion.Game.ShipComponents
{
    /// <summary>
    /// The presentation of a ship's commanded superlaser strike.
    /// </summary>
    [PersistableObject]
    public sealed class Superlaser
    {
        public BillboardPosition BillboardPosition { get; set; }

        [PersistableCollectionItem(Name = "Path")]
        public List<string> FiringSoundPaths { get; set; }

        public CombatEffect FiringEffect { get; set; }
        public BeamEffect Beam { get; set; }

        /// <summary>
        /// Copies the effect assets with the ship that owns them.
        /// </summary>
        /// <returns>The independent presentation settings.</returns>
        internal Superlaser CreateCopy() =>
            new()
            {
                BillboardPosition = BillboardPosition?.CreateCopy(),
                FiringSoundPaths = FiringSoundPaths == null ? null : new(FiringSoundPaths),
                FiringEffect = FiringEffect?.CreateCopy(),
                Beam = Beam?.CreateCopy(),
            };
    }

    /// <summary>
    /// A point on a billboard, normalized from its lower-left corner.
    /// </summary>
    [PersistableObject]
    public sealed class BillboardPosition
    {
        [PersistableAttribute]
        public float X { get; set; }

        [PersistableAttribute]
        public float Y { get; set; }

        /// <summary>
        /// Copies the position independently of its owner.
        /// </summary>
        /// <returns>The copied position.</returns>
        internal BillboardPosition CreateCopy() => (BillboardPosition)MemberwiseClone();
    }

    /// <summary>
    /// The appearance of a beam drawn between its origin and its target.
    /// </summary>
    [PersistableObject]
    public sealed class BeamEffect
    {
        public string ColorHex { get; set; }
        public float Width { get; set; }

        /// <summary>
        /// Copies the beam's visual settings.
        /// </summary>
        /// <returns>The independent beam settings.</returns>
        internal BeamEffect CreateCopy() => (BeamEffect)MemberwiseClone();
    }
}
