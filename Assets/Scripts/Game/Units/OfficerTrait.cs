using System.Collections.Generic;
using Rebellion.Util.Serialization;

namespace Rebellion.Game.Units
{
    /// <summary>
    /// Defines the gameplay effects supplied by one content-authored officer trait.
    /// </summary>
    [PersistableObject(Name = "Trait")]
    public sealed class OfficerTraitDefinition
    {
        [PersistableAttribute]
        public string ID { get; set; }

        public string DisplayName { get; set; }

        public string Description { get; set; }

        public string DisplayImagePath { get; set; }

        public List<OfficerTraitModifier> Modifiers { get; set; } = new();
    }

    /// <summary>
    /// Identifies a value an officer trait can adjust.
    /// </summary>
    public enum OfficerTraitStat
    {
        None,
        Diplomacy,
        Espionage,
        Combat,
        Leadership,
        ShipResearch,
        TroopResearch,
        FacilityResearch,
        PersonnelTravelTime,
        HealingRate,
        EscapeChance,
        CaptureEvasionChance,
        OfficerMissionSuccessChance,
        MissionFoilChance,
    }

    /// <summary>
    /// Identifies who receives an officer trait modifier.
    /// </summary>
    public enum OfficerTraitModifierScope
    {
        Self,
        Group,
    }

    /// <summary>
    /// Defines a signed flat or percentage adjustment from an officer trait.
    /// </summary>
    [PersistableObject(Name = "Modifier")]
    public sealed class OfficerTraitModifier
    {
        [PersistableAttribute]
        public OfficerTraitStat Stat { get; set; }

        [PersistableAttribute]
        public int? Amount { get; set; }

        [PersistableAttribute]
        public int? Percent { get; set; }

        [PersistableAttribute]
        public OfficerTraitModifierScope Scope { get; set; }
    }

    /// <summary>
    /// Records one event-owned trait assignment on an officer.
    /// </summary>
    [PersistableObject]
    public sealed class OfficerTraitGrant
    {
        [PersistableAttribute]
        public string TraitID { get; set; }

        [PersistableAttribute]
        public string SourceID { get; set; }
    }
}
