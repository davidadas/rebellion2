using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Missions;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.Gameplay;
using Rebellion.SceneGraph;
using Rebellion.Tactical;

namespace Rebellion.Tests.Gameplay
{
    [TestFixture]
    public sealed class GameplayPatchContractTests
    {
        [TestCaseSource(nameof(Targets))]
        public void PatchTarget_PublicGameplayMethod_PreservesSignatureAndCallBoundary(
            Type owner,
            string name,
            Type returnType,
            string argumentNames,
            Type[] parameterTypes
        )
        {
            Assert.AreEqual("Rebellion.Gameplay", owner.Assembly.GetName().Name);
            Assert.AreEqual("Rebellion.Gameplay", owner.Namespace);
            Assert.IsTrue(owner.IsPublic);
            MethodInfo method = owner.GetMethod(
                name,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly,
                null,
                parameterTypes,
                null
            );
            Assert.IsNotNull(method);
            Assert.IsFalse(method.IsGenericMethod);
            Assert.AreEqual(returnType, method.ReturnType);
            ParameterInfo[] parameters = method.GetParameters();
            CollectionAssert.AreEqual(parameterTypes, parameters.Select(p => p.ParameterType));
            Assert.AreEqual(argumentNames, string.Join(" ", parameters.Select(p => p.Name)));
            Assert.IsTrue(parameters.All(p => p.IsOut == p.ParameterType.IsByRef));
            Assert.IsTrue(
                method.GetMethodImplementationFlags().HasFlag(MethodImplAttributes.NoInlining)
            );
        }

        /// <summary>
        /// Lists the public gameplay methods checked for compatibility.
        /// </summary>
        /// <returns>The expected signatures, including argument names used by patches.</returns>
        private static IEnumerable<TestCaseData> Targets()
        {
            yield return Target(
                typeof(BombardmentCommands),
                "TryExecute",
                typeof(BombardmentResult),
                "attackingFleets targetPlanet type",
                typeof(IReadOnlyList<Fleet>),
                typeof(Planet),
                typeof(BombardmentType)
            );
            yield return Target(
                typeof(ManufacturingCommands),
                "SetManufacturingOrder",
                typeof(bool),
                "producer template destination count ownerInstanceId",
                typeof(Planet),
                typeof(IManufacturable),
                typeof(ISceneNode),
                typeof(int),
                typeof(string)
            );
            yield return Target(
                typeof(ManufacturingQueries),
                "CanSetManufacturingOrder",
                typeof(bool),
                "producer template destination count ownerInstanceId",
                typeof(Planet),
                typeof(IManufacturable),
                typeof(ISceneNode),
                typeof(int),
                typeof(string)
            );
            yield return Target(
                typeof(MissionCommands),
                "InitiateMission",
                typeof(bool),
                "context",
                typeof(MissionContext)
            );
            yield return Target(
                typeof(MissionCommands),
                "AbortMissions",
                typeof(bool),
                "missionInstanceIDs",
                typeof(IReadOnlyList<string>)
            );
            yield return Target(
                typeof(MissionQueries),
                "TryCreateMission",
                typeof(bool),
                "context mission",
                typeof(MissionContext),
                typeof(Mission).MakeByRefType()
            );
            yield return Target(
                typeof(MovementCommands),
                "TryRequestMove",
                typeof(bool),
                "items destination ownerInstanceId",
                typeof(IReadOnlyList<ISceneNode>),
                typeof(ContainerNode),
                typeof(string)
            );
            yield return Target(
                typeof(MovementCommands),
                "TrySetFleetWaypointRoute",
                typeof(bool),
                "items waypointPlanetIds ownerInstanceId",
                typeof(IReadOnlyList<ISceneNode>),
                typeof(IReadOnlyList<string>),
                typeof(string)
            );
            yield return Target(
                typeof(MovementCommands),
                "ClearFleetWaypoints",
                typeof(bool),
                "items ownerInstanceId",
                typeof(IReadOnlyList<ISceneNode>),
                typeof(string)
            );
            yield return Target(
                typeof(MovementQueries),
                "TryGetSelectionTransitTicks",
                typeof(bool),
                "items destination ownerInstanceId transitTicks",
                typeof(IReadOnlyList<ISceneNode>),
                typeof(ContainerNode),
                typeof(string),
                typeof(int).MakeByRefType()
            );
            yield return Target(
                typeof(PlanetaryAssaultCommands),
                "TryExecute",
                typeof(PlanetaryAssaultResult),
                "attackingFleets targetPlanet",
                typeof(IReadOnlyList<Fleet>),
                typeof(Planet)
            );
            yield return Target(
                typeof(PlanetaryAssaultResolver),
                "Resolve",
                typeof(PlanetaryAssaultResult),
                "attackingFleets defendingPlanet",
                typeof(IReadOnlyList<Fleet>),
                typeof(Planet)
            );
            yield return Target(
                typeof(SpaceCombatCommands),
                "BeginTacticalCombat",
                typeof(TacticalCombatSession),
                ""
            );
            yield return Target(
                typeof(SpaceCombatCommands),
                "TryGetPendingCombat",
                typeof(bool),
                "result",
                typeof(PendingCombatResult).MakeByRefType()
            );
        }

        /// <summary>
        /// Names one contract check after the method it protects.
        /// </summary>
        /// <param name="owner">The declaring type.</param>
        /// <param name="method">The patch target.</param>
        /// <param name="result">The expected return type.</param>
        /// <param name="names">The ordered argument names.</param>
        /// <param name="parameters">The expected argument types.</param>
        /// <returns>The named test case.</returns>
        private static TestCaseData Target(
            Type owner,
            string method,
            Type result,
            string names,
            params Type[] parameters
        )
        {
            return new TestCaseData(owner, method, result, names, parameters).SetName(
                $"PatchTarget_{owner.Name}_{method}"
            );
        }
    }
}
