using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using Rebellion.Util.Serialization;

namespace Rebellion.Game.Units
{
    /// <summary>
    /// Defines the gameplay effects supplied by one content-authored officer trait.
    /// </summary>
    [PersistableObject(Name = "Trait")]
    public sealed class OfficerTraitDefinition
    {
        private List<OfficerTraitModifier> _modifiers = new();
        private OfficerTraitModifier _legacyLeadershipModifier;
        private OfficerTraitModifier _legacyTravelModifier;
        private bool _legacySharesPersonnelTravelTimeModifier;

        [PersistableAttribute]
        public string ID { get; set; }

        public string DisplayName { get; set; }

        public string Description { get; set; }

        public string DisplayImagePath { get; set; }

        /// <summary>
        /// Former identifiers resolved to this trait when loading existing references.
        /// </summary>
        [PersistableCollectionItem(Name = "ID")]
        public List<string> LegacyIDs { get; set; } = new();

        public List<OfficerTraitModifier> Modifiers
        {
            get => _modifiers;
            set
            {
                _modifiers = value ?? new();
                if (
                    _legacyLeadershipModifier != null
                    && !_modifiers.Contains(_legacyLeadershipModifier)
                )
                    _modifiers.Add(_legacyLeadershipModifier);
                if (_legacyTravelModifier != null && !_modifiers.Contains(_legacyTravelModifier))
                    _modifiers.Add(_legacyTravelModifier);
            }
        }

        [PersistableMember]
        [PersistableIgnore]
        [PersistableReadAlias("LeadershipBonusPercent", Deprecated = true)]
        [SuppressMessage(
            "Roslynator",
            "RCS1213",
            Justification = "Populated by the XML serializer when reading deprecated trait definitions."
        )]
        private int LegacyLeadershipBonusPercent
        {
            get => _legacyLeadershipModifier?.Percent ?? 0;
            set
            {
                if (_legacyLeadershipModifier != null)
                    _modifiers.Remove(_legacyLeadershipModifier);
                _legacyLeadershipModifier = new OfficerTraitModifier
                {
                    Stat = OfficerTraitStat.Leadership,
                    Percent = value,
                };
                _modifiers.Add(_legacyLeadershipModifier);
            }
        }

        [PersistableMember]
        [PersistableIgnore]
        [PersistableReadAlias("PersonnelTravelTimePercent", Deprecated = true)]
        [SuppressMessage(
            "Roslynator",
            "RCS1213",
            Justification = "Read by the XML serializer for deprecated trait definitions."
        )]
        private int LegacyPersonnelTravelTimePercent
        {
            get => 100 + (_legacyTravelModifier?.Percent ?? 0);
            set
            {
                if (_legacyTravelModifier != null)
                    _modifiers.Remove(_legacyTravelModifier);
                _legacyTravelModifier = new OfficerTraitModifier
                {
                    Stat = OfficerTraitStat.PersonnelTravelTime,
                    Percent = checked(value - 100),
                    Scope = _legacySharesPersonnelTravelTimeModifier
                        ? OfficerTraitModifierScope.Group
                        : OfficerTraitModifierScope.Self,
                };
                _modifiers.Add(_legacyTravelModifier);
            }
        }

        [PersistableMember]
        [PersistableIgnore]
        [PersistableReadAlias("SharesPersonnelTravelTimeModifier", Deprecated = true)]
        [SuppressMessage(
            "Roslynator",
            "RCS1213",
            Justification = "Read by the XML serializer for deprecated trait definitions."
        )]
        private bool LegacySharesPersonnelTravelTimeModifier
        {
            get => _legacySharesPersonnelTravelTimeModifier;
            set
            {
                _legacySharesPersonnelTravelTimeModifier = value;
                if (_legacyTravelModifier != null)
                {
                    _legacyTravelModifier.Scope = value
                        ? OfficerTraitModifierScope.Group
                        : OfficerTraitModifierScope.Self;
                }
            }
        }
    }

    /// <summary>
    /// Identifies an officer value that a trait can adjust.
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
        PrisonerEscapeChance,
        CaptureEvasionChance,
        MissionSuccessChance,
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
    /// Defines a signed flat or percentage adjustment to an officer value.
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
