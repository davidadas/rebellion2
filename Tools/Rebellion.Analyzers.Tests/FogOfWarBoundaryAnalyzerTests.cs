using System.Collections.Immutable;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using NUnit.Framework;

namespace Rebellion.Analyzers.Tests
{
    [TestFixture]
    public sealed class FogOfWarBoundaryAnalyzerTests
    {
        private const string _assessment = "Assets/Scripts/AI/Strategic/AIAssessment.cs";
        private const string _controller =
            @"C:\project\Assets\Scripts\UI\Missions\MissionCreateWindowController.cs";
        private const string _support = """
            using System;
            using Rebellion.Game.Factions;
            using Rebellion.Game.Galaxy;
            using Rebellion.Game.Missions;

            namespace Rebellion.Game
            {
                public class GameRoot
                {
                    public int CurrentTick => 0;
                    public Planet Galaxy => null;
                    public object[] NodesByInstanceID;
                    public Planet GetGalaxyMap() => null;
                    public T[] GetSceneNodesByType<T>() => null;
                    public T[] GetRegisteredSceneNodesByType<T>(bool includeDisabled = false) => null;
                    public object[] GetSceneNodesByInstanceIDs(string[] ids) => null;
                    public T[] GetSceneNodesByOwnerInstanceID<T>(string id) => null;
                    public T GetSceneNodeByInstanceID<T>(string id) => default;
                    public Faction GetFactionByOwnerInstanceID(string id) => null;
                    public Faction[] GetFactions() => null;
                    public object[] GetUnrecruitedOfficers() => null;
                    public object[] GetUnrecruitedOfficers(string id) => null;
                }
            }
            namespace Rebellion.SceneGraph
            {
                public class BaseSceneNode
                {
                    public object[] GetChildren(bool recursive = false, bool includeDisabled = false) => null;
                }
            }
            namespace Rebellion.Game.Galaxy
            {
                public class Planet : Rebellion.SceneGraph.BaseSceneNode
                {
                    public int GetPopularSupport(string id) => 0;
                    public string SpaceCombatImagePath => null;
                    public bool CanAcceptChild(object child) => true;
                }
            }
            namespace Rebellion.Game.Units
            {
                public class Fleet { public object Movement => null; }
            }
            namespace Rebellion.Game.Factions
            {
                public class Faction { public T[] GetOwnedUnitsByType<T>() => null; }
            }
            namespace Rebellion.Game.Missions
            {
                public class Mission
                {
                    public double GetObjectiveSuccessProbability(object participants, GameRoot game,
                        Planet observedPlanet = null, object observedTarget = null) => 0;
                    public double GetDisplayedObjectiveSuccessProbability(object participants, GameRoot game,
                        Planet observedPlanet = null) => 0;
                }
            }
            namespace Rebellion.Gameplay
            {
                public class MissionQueries
                {
                    public double GetDisplayedMissionOdds(object context, Func<string, Planet> getObservedPlanet = null,
                        bool includePersonnelLoss = true) => 0;
                    public double GetMissionOdds(object context, Func<object[]> observedDetectorSource) => 0;
                    public double GetOperationalMissionOdds(object context) => 0;
                    public double GetOperationalMissionOdds(object context, Func<object[]> observedDetectorSource) => 0;
                    public double GetObjectiveSuccessProbability(Mission mission, object participants) => 0;
                }
            }
            """;

        [TestCase(
            "foreach (var node in game.Galaxy.GetChildren(recursive: true, includeDisabled: true)) { }"
        )]
        [TestCase("var live = game?.GetGalaxyMap();")]
        [TestCase("var index = game.NodesByInstanceID;")]
        [TestCase("var alias = game; var ships = alias.GetSceneNodesByType<object>();")]
        [TestCase("var nodes = game?.GetRegisteredSceneNodesByType<object>(true);")]
        [TestCase("Func<object[]> query = game.GetSceneNodesByType<object>;")]
        [TestCase("var result = game.GetSceneNodesByInstanceIDs(null);")]
        [TestCase("var result = game.GetSceneNodesByOwnerInstanceID<object>(id);")]
        [TestCase("var result = game.GetUnrecruitedOfficers();")]
        [TestCase(
            "var owner = game.GetFactionByOwnerInstanceID(id); var ships = owner.GetOwnedUnitsByType<object>();"
        )]
        [TestCase("foreach (var owner in game.GetFactions()) owner.GetOwnedUnitsByType<object>();")]
        [TestCase(
            "var p = game.GetSceneNodeByInstanceID<Planet>(id); var alias = p; alias?.GetChildren();"
        )]
        [TestCase("game?.GetSceneNodeByInstanceID<Planet>(id)?.GetChildren();")]
        [TestCase(
            "var later = known; if (id != null) later = game.GetSceneNodeByInstanceID<Planet>(id); later.GetChildren();"
        )]
        [TestCase("var support = game.GetSceneNodeByInstanceID<Planet>(id).GetPopularSupport(id);")]
        [TestCase(
            "var fleet = game.GetSceneNodeByInstanceID<Rebellion.Game.Units.Fleet>(id); var movement = fleet.Movement;"
        )]
        [TestCase(
            "var ships = game.GetFactions().SelectMany(f => f.GetOwnedUnitsByType<object>());"
        )]
        [TestCase("game.GetSceneNodeByInstanceID<Planet>(id).CanAcceptChild(request);")]
        public async Task Discovery_LiveWorld_ReportsInBothLayersAsync(string code)
        {
            foreach (string path in new[] { _assessment, _controller })
            {
                var diagnostics = await AnalyzeAsync(code, path);
                Assert.AreEqual(
                    FogOfWarBoundaryAnalyzer.DiscoveryDiagnosticId,
                    diagnostics.Single().Id
                );
            }
        }

        [TestCase("mission.GetObjectiveSuccessProbability(request, game);")]
        [TestCase("mission.GetObjectiveSuccessProbability(request, game, observedTarget: known);")]
        [TestCase("mission.GetDisplayedObjectiveSuccessProbability(request, game, default);")]
        [TestCase(
            "mission.GetObjectiveSuccessProbability(request, game, id == null ? null : known);"
        )]
        [TestCase("queries.GetDisplayedMissionOdds(request, includePersonnelLoss: false);")]
        [TestCase("queries?.GetDisplayedMissionOdds(request, getObservedPlanet: null!);")]
        [TestCase("queries.GetMissionOdds(request, null!);")]
        [TestCase("queries.GetOperationalMissionOdds(request);")]
        [TestCase("queries.GetOperationalMissionOdds(request, default);")]
        [TestCase("queries.GetObjectiveSuccessProbability(mission, request);")]
        [TestCase("Func<object, double> estimate = queries.GetOperationalMissionOdds;")]
        [TestCase(
            "queries.GetDisplayedMissionOdds(request, x => game.GetSceneNodeByInstanceID<Planet>(x));"
        )]
        [TestCase(
            "Func<string, Planet> get = game.GetSceneNodeByInstanceID<Planet>; queries.GetDisplayedMissionOdds(request, get);"
        )]
        [TestCase(
            "var live = game.GetSceneNodeByInstanceID<Planet>(id); mission.GetObjectiveSuccessProbability(request, game, live);"
        )]
        public async Task Estimates_WithoutFactionIntelligence_RequireObservationsAsync(string code)
        {
            foreach (string path in new[] { _assessment, _controller })
            {
                var diagnostics = await AnalyzeAsync(code, path);
                Assert.AreEqual(FogOfWarBoundaryAnalyzer.OddsDiagnosticId, diagnostics.Single().Id);
            }
        }

        [TestCase(_assessment)]
        [TestCase(_controller)]
        public async Task Observations_OwnershipAndIdentityChecks_AreAllowedAsync(string path)
        {
            var diagnostics = await AnalyzeAsync(
                """
                known.GetChildren();
                known.GetPopularSupport(id);
                var artwork = game.GetSceneNodeByInstanceID<Planet>(id).SpaceCombatImagePath;
                game.GetSceneNodeByInstanceID<Planet>(id)?.CanAcceptChild(new Rebellion.Game.Units.Fleet());
                known?.GetChildren()?.ToString();
                faction.GetOwnedUnitsByType<object>();
                game.GetUnrecruitedOfficers(id);
                var registered = ReferenceEquals(game.GetSceneNodeByInstanceID<Planet>(id), known);
                var name = nameof(game.Galaxy);
                var tick = game.CurrentTick;
                queries.GetDisplayedMissionOdds(includePersonnelLoss: false, getObservedPlanet: lookup, context: request);
                mission.GetObjectiveSuccessProbability(request, game, known);
                queries.GetMissionOdds(request, () => known.GetChildren());
                queries.GetOperationalMissionOdds(request, () => known.GetChildren());
                new GameRoot().GetDisplayedMissionOdds();
                """,
                path
            );
            Assert.IsEmpty(diagnostics);
        }

        [TestCase("Assets/Scripts/Gameplay/Missions/MissionQueries.cs")]
        [TestCase("Assets/Tests/AI/PlannerTests.cs")]
        [TestCase("Assets/Scripts/UIHelpers/Other.cs")]
        public async Task Discovery_OutsidePlayerFacingLayers_AllowsLiveReadsAsync(string path)
        {
            Assert.IsEmpty(
                await AnalyzeAsync("queries.GetDisplayedMissionOdds(game.Galaxy);", path)
            );
        }

        /// <summary>
        /// Compiles the consumer against a separate model tree and runs the fog boundary checks.
        /// </summary>
        /// <param name="code">Statements in the consumer.</param>
        /// <param name="path">The path of the consumer tree.</param>
        /// <returns>The diagnostics emitted by the analyzer.</returns>
        private static async Task<ImmutableArray<Diagnostic>> AnalyzeAsync(string code, string path)
        {
            string source = $$"""
                using System;
                using System.Linq;
                using Root = Rebellion.Game.GameRoot;
                using Rebellion.Game.Galaxy;
                using Rebellion.Game.Missions;
                using Rebellion.Game.Factions;
                using Rebellion.Gameplay;
                class GameRoot { public void GetDisplayedMissionOdds() { } }
                class Consumer
                {
                    void Run(Root game, Faction faction, Planet known, Mission mission, MissionQueries queries,
                        object request, string id, Func<string, Planet> lookup)
                    {
                        {{code}}
                    }
                }
                """;
            var compilation = CSharpCompilation.Create(
                "AnalyzerTests",
                new[]
                {
                    CSharpSyntaxTree.ParseText(source, path: path),
                    CSharpSyntaxTree.ParseText(_support),
                },
                new[]
                {
                    MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
                    MetadataReference.CreateFromFile(typeof(Enumerable).Assembly.Location),
                    MetadataReference.CreateFromFile(
                        System.Reflection.Assembly.Load("System.Runtime").Location
                    ),
                },
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
            );
            Assert.IsEmpty(
                compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error)
            );
            var analyzers = ImmutableArray.Create<DiagnosticAnalyzer>(
                new FogOfWarBoundaryAnalyzer()
            );
            return await compilation.WithAnalyzers(analyzers).GetAnalyzerDiagnosticsAsync();
        }
    }
}
