using System.Collections.Generic;
using Rebellion.Util.Serialization;

namespace Rebellion.Content
{
    /// <summary>
    /// Contains the shared background, system scenery, and effect art used by the combat renderer.
    /// </summary>
    [PersistableObject]
    public sealed class SpaceCombatPresentation
    {
        public string BackgroundImagePath { get; set; }
        public List<TacticalCombatEnvironmentDefinition> Environments { get; set; } = new();
        public List<TacticalCombatEffectDefinition> Effects { get; set; } = new();

        /// <summary>
        /// Offsets the four hyperspace animation variants for each unit type.
        /// </summary>
        public Dictionary<string, int> HyperspaceStaggers { get; set; } = new();
    }

    /// <summary>
    /// Identifies an authored tactical impact animation.
    /// </summary>
    public enum TacticalCombatEffectKind
    {
        ShieldHit,
        HullHit,
        IonShieldHit,
        IonHullHit,
        TorpedoHullHit,
        Destruction,
        TractorRestraint,
        GravityLock,
    }

    /// <summary>
    /// Provides animation frames, drawing size, and the image's normalized anchor.
    /// </summary>
    [PersistableObject(Name = "Effect")]
    public sealed class TacticalCombatEffectDefinition
    {
        [PersistableAttribute]
        public string EffectID { get; set; }

        public List<string> FramePaths { get; set; }
        public string ModelPath { get; set; }
        public float? DurationSeconds { get; set; }
        public float Size { get; set; }
        public float OriginX { get; set; }
        public float OriginY { get; set; }
    }

    /// <summary>
    /// Provides planet scenery and palette-dependent model textures for one planetary appearance.
    /// </summary>
    [PersistableObject]
    public sealed class TacticalCombatEnvironmentDefinition
    {
        public string PlanetIconPath { get; set; }
        public string PlanetImagePath { get; set; }
        public List<TacticalCombatTextureOverride> TextureOverrides { get; set; } = new();
    }

    /// <summary>
    /// Replaces one embedded model texture with its environment-specific palette variant.
    /// </summary>
    [PersistableObject]
    public sealed class TacticalCombatTextureOverride
    {
        public string TextureName { get; set; }
        public string ImagePath { get; set; }
    }
}
