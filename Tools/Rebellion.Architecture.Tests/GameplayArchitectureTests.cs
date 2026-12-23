using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using ArchUnitNET.Fluent;
using ArchUnitNET.Loader;
using ArchUnitNET.NUnit;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Results;
using Rebellion.Multiplayer;
using Rebellion.Multiplayer.Tactical;
using Rebellion.Tactical.Rendering;
using Rebellion.UI.SceneUI.TacticalCombat;
using Rebellion.Util.Random;
using static ArchUnitNET.Fluent.ArchRuleDefinition;

namespace Rebellion.Architecture.Tests
{
    [TestFixture]
    public sealed class GameplayArchitectureTests
    {
        private const string _runtimePattern = "^Rebellion\\.(?:Systems|Gameplay)(?:\\.|$)";
        private const string _presentationPattern =
            "^(?:Rebellion\\.(?:UI|Multiplayer)(?:\\..*)?|Rebellion\\.Tactical\\.Rendering(?:\\..*)?|[^.<][^.]*)$";
        private static readonly ArchUnitNET.Domain.Architecture _architecture =
            ProductionArchitecture.Load();

        [Test]
        public void GameplayRuntime_Dependencies_ExcludePresentationTransportAndUnqualifiedServices()
        {
            CreateGameplayRule(_runtimePattern).Check(_architecture);
        }

        [Test]
        public void GameplayQueries_Dependencies_ExcludeCommandsAndSimulationEffects()
        {
            Types()
                .That()
                .HaveFullNameMatching(
                    @"^Rebellion\.Gameplay\.(?:.*Queries|MovementRules|MovementTravelTime|MovementDestinations|SpaceCombatLeadership|MissionDetection|MissionEncounterCalculator|PersonnelMovementEncounterCalculator)$"
                )
                .Should()
                .NotDependOnAny(
                    Types()
                        .That()
                        .HaveFullNameMatching(
                            @"^Rebellion\.(?:Gameplay\.(?:.*Commands|.*TickProcessor|.*Observer|GameResultBus|GameResultPipeline)|Util\.Random\.IRandomNumberProvider)$"
                        )
                )
                .Check(_architecture);
        }

        [Test]
        public void GameplayCommands_Dependencies_ExcludeObserverAndTickLifecycles()
        {
            Types()
                .That()
                .HaveFullNameMatching(
                    @"^Rebellion\.Gameplay\.(?:.*Commands|MovementTransit|MovementArrivals|MovementEvacuation|MissionMovement|SpaceCombatEncounterResolver|SpaceCombatFighterRecovery|SpaceCombatLossApplier|SpaceCombatResultApplier|TacticalCombatResultImporter|TacticalCombatResultBinder|Scripting\.Scripted.*Actions)$"
                )
                .Should()
                .NotDependOnAny(
                    Types()
                        .That()
                        .HaveFullNameMatching(
                            @"^Rebellion\.Gameplay\.(?:IResultObserver|ITickProcessor)$"
                        )
                )
                .Check(_architecture);
        }

        [TestCase("SpaceCombatCommands")]
        [TestCase("PlanetaryControlCommands")]
        public void CampaignCommands_PublicMethods_DoNotHandUnpublishedEventsToCallers(string name)
        {
            System.Type commands = Assembly
                .Load("Rebellion.Gameplay")
                .GetType("Rebellion.Gameplay." + name, throwOnError: true);
            var exposed = commands
                .GetMethods(
                    BindingFlags.Public
                        | BindingFlags.Instance
                        | BindingFlags.Static
                        | BindingFlags.DeclaredOnly
                )
                .Where(method =>
                    method
                        .GetParameters()
                        .Where(parameter => parameter.ParameterType.IsByRef)
                        .Select(parameter => parameter.ParameterType.GetElementType())
                        .Append(method.ReturnType)
                        .Any(typeof(IEnumerable<GameResult>).IsAssignableFrom)
                )
                .Select(method => method.Name);
            Assert.That(exposed, Is.Empty);
        }

        [TestCase(typeof(OptionsMenuController))]
        public void GameplayBoundary_GlobalUiType_IsCovered(System.Type presentationType)
        {
            Assert.That(presentationType.Namespace, Is.Null.Or.Empty);
            Assert.That(Regex.IsMatch(presentationType.FullName, _presentationPattern), Is.True);
        }

        [TestCase(typeof(TacticalCombatController))]
        [TestCase(typeof(TacticalCombatRenderer))]
        [TestCase(typeof(TacticalCombatHudPanel))]
        [TestCase(typeof(TacticalCombatReplicaPlayback))]
        public void GameplayBoundary_TacticalImplementation_IsCovered(
            System.Type implementationType
        )
        {
            Assert.That(Regex.IsMatch(implementationType.FullName, _presentationPattern), Is.True);
        }

        [Test]
        public void GameplayBoundary_GlobalUiDependency_RejectsArchitecture()
        {
            var architecture = new ArchLoader()
                .LoadAssemblies(
                    typeof(GameRoot).Assembly,
                    typeof(TacticalCombatHudState).Assembly,
                    typeof(GameplayUiDependency).Assembly
                )
                .Build();
            string sourcePattern = "^" + Regex.Escape(typeof(GameplayUiDependency).FullName) + "$";

            Exception failure = Assert.Catch(() =>
                CreateGameplayRule(sourcePattern).Check(architecture)
            );

            Assert.That(failure.Message, Does.Contain(nameof(GameplayUiDependency)));
            Assert.That(failure.Message, Does.Contain(nameof(TacticalCombatHudState)));
        }

        [Test]
        public void GameplayBoundary_MultiplayerPlaybackDependency_RejectsArchitecture()
        {
            var architecture = new ArchLoader()
                .LoadAssemblies(
                    typeof(GameRoot).Assembly,
                    typeof(TacticalCombatReplicaPlayback).Assembly,
                    typeof(GameplayTransportDependency).Assembly
                )
                .Build();
            string sourcePattern =
                "^" + Regex.Escape(typeof(GameplayTransportDependency).FullName) + "$";

            Exception failure = Assert.Catch(() =>
                CreateGameplayRule(sourcePattern).Check(architecture)
            );

            Assert.That(failure.Message, Does.Contain(nameof(GameplayTransportDependency)));
            Assert.That(failure.Message, Does.Contain("TacticalCombatReplicaPlayback"));
        }

        private static IArchRule CreateGameplayRule(string sourcePattern)
        {
            // Runtime services use qualified domain names. The existing unqualified content
            // catalog is their sole data boundary; all other global types remain outside gameplay.
            // Excluding names beginning with '<' leaves compiler-generated implementation types alone.
            return Types()
                .That()
                .HaveFullNameMatching(sourcePattern)
                .Should()
                .NotDependOnAny(
                    Types()
                        .That()
                        .HaveFullNameMatching(_presentationPattern)
                        .And()
                        .DoNotHaveFullName(nameof(GameDataCatalog))
                );
        }
    }

    internal sealed class GameplayUiDependency
    {
        public TacticalCombatHudState View { get; set; }
    }

    internal sealed class GameplayTransportDependency
    {
        public TacticalCombatReplicaPlayback Playback { get; set; }
    }
}
