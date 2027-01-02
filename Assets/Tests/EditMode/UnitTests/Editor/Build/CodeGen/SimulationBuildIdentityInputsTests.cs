using System;
using System.IO;
using Newtonsoft.Json;
using NUnit.Framework;

namespace Rebellion.Tests.Editor.Build.CodeGen
{
    [TestFixture]
    public sealed class SimulationBuildIdentityInputsTests
    {
        private string _projectDirectory;

        /// <summary>
        /// Creates the isolated project inputs used by each digest comparison.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _projectDirectory = Path.Combine(
                Path.GetTempPath(),
                nameof(SimulationBuildIdentityInputsTests) + Guid.NewGuid().ToString("N")
            );
            WriteInitialInputs(_projectDirectory);
        }

        /// <summary>
        /// Removes the temporary project created by this fixture.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_projectDirectory))
                Directory.Delete(_projectDirectory, true);
        }

        [Test]
        public void ComputeIdentity_UtilityAssemblyDefinitionChanges_ChangesDigest()
        {
            string before = SimulationBuildIdentityInputs.ComputeIdentity(_projectDirectory);
            WriteInput(
                _projectDirectory,
                "Assets/Scripts/Util/Rebellion.Util.asmdef",
                "{\"name\":\"Rebellion.Util\",\"noEngineReferences\":true}"
            );

            Assert.AreNotEqual(
                before,
                SimulationBuildIdentityInputs.ComputeIdentity(_projectDirectory)
            );
        }

        [Test]
        public void ComputeIdentity_NestedModeAssemblyAdded_ChangesDigest()
        {
            string before = SimulationBuildIdentityInputs.ComputeIdentity(_projectDirectory);
            WriteInput(
                _projectDirectory,
                "Assets/Scripts/Tactical/Core/Rebellion.Tactical.Core.asmdef",
                "{\"name\":\"Rebellion.Tactical.Core\"}"
            );

            Assert.AreNotEqual(
                before,
                SimulationBuildIdentityInputs.ComputeIdentity(_projectDirectory)
            );
        }

        [Test]
        public void ComputeIdentity_InputAssemblyDefinitionChanges_ChangesDigest()
        {
            string before = SimulationBuildIdentityInputs.ComputeIdentity(_projectDirectory);
            WriteInput(
                _projectDirectory,
                "Assets/Input/InputActions.asmdef",
                "{\"name\":\"Rebellion.InputActions\",\"allowUnsafeCode\":true}"
            );

            Assert.AreNotEqual(
                before,
                SimulationBuildIdentityInputs.ComputeIdentity(_projectDirectory)
            );
        }

        [Test]
        public void ComputeIdentity_NonCompilationFileAdded_PreservesDigest()
        {
            string before = SimulationBuildIdentityInputs.ComputeIdentity(_projectDirectory);
            WriteInput(_projectDirectory, "Assets/Scripts/Notes.txt", "Developer notes");

            Assert.AreEqual(
                before,
                SimulationBuildIdentityInputs.ComputeIdentity(_projectDirectory)
            );
        }

        [Test]
        public void ComputeIdentity_DifferentProjectRoots_ProducesSameDigest()
        {
            string otherProject = Path.Combine(_projectDirectory, "OtherProject");
            WriteInitialInputs(otherProject);

            Assert.AreEqual(
                SimulationBuildIdentityInputs.ComputeIdentity(_projectDirectory),
                SimulationBuildIdentityInputs.ComputeIdentity(otherProject)
            );
        }

        [Test]
        public void ComputeIdentity_LineEndingChanges_PreservesDigest()
        {
            string before = SimulationBuildIdentityInputs.ComputeIdentity(_projectDirectory);
            WriteInput(_projectDirectory, "Assets/Scripts/Example.cs", "class Example {}\r\n");

            Assert.AreEqual(
                before,
                SimulationBuildIdentityInputs.ComputeIdentity(_projectDirectory)
            );
        }

        [Test]
        public void ComputeIdentity_LinuxBuildInstallsCompilerPackages_PreservesDigest()
        {
            WriteInput(
                _projectDirectory,
                "Packages/manifest.json",
                @"{""dependencies"":{
                    ""com.unity.sdk.linux-x86_64"":""1.1.0"",
                    ""com.unity.toolchain.macos-arm64-linux"":""1.1.0"",
                    ""com.unity.inputsystem"":""1.20.1""
                }}"
            );
            WriteInput(
                _projectDirectory,
                "Packages/packages-lock.json",
                @"{""dependencies"":{
                    ""com.unity.inputsystem"":{""version"":""1.20.1"",""depth"":0},
                    ""com.unity.mathematics"":{""version"":""1.3.2""},
                    ""com.unity.sdk.linux-x86_64"":{""version"":""1.1.0""},
                    ""com.unity.toolchain.macos-arm64-linux"":{""version"":""1.1.0""},
                    ""com.unity.sysroot.base"":{""version"":""1.1.0""}
                }}"
            );
            string before = SimulationBuildIdentityInputs.ComputeIdentity(_projectDirectory);

            WriteInput(
                _projectDirectory,
                "Packages/manifest.json",
                @"{""dependencies"":{
                    ""com.unity.inputsystem"":""1.20.1"",
                    ""com.unity.sdk.linux-arm64"":""1.1.1"",
                    ""com.unity.sdk.linux-x86_64"":""1.1.1"",
                    ""com.unity.toolchain.linux-x86_64-linux"":""1.1.1""
                }}"
            );
            WriteInput(
                _projectDirectory,
                "Packages/packages-lock.json",
                @"{""dependencies"":{
                    ""com.unity.sdk.linux-arm64"":{""version"":""1.1.1""},
                    ""com.unity.sdk.linux-x86_64"":{""version"":""1.1.1""},
                    ""com.unity.sysroot.base"":{""version"":""1.1.1""},
                    ""com.unity.toolchain.linux-x86_64-linux"":{""version"":""1.1.1""},
                    ""com.unity.mathematics"":{""version"":""1.3.2""},
                    ""com.unity.inputsystem"":{""depth"":0,""version"":""1.20.1""}
                }}"
            );

            Assert.AreEqual(
                before,
                SimulationBuildIdentityInputs.ComputeIdentity(_projectDirectory)
            );
        }

        [TestCase(
            "Packages/manifest.json",
            @"{""dependencies"":{""com.unity.inputsystem"":""1.0.0""}}"
        )]
        [TestCase(
            "Packages/packages-lock.json",
            @"{""dependencies"":{""com.unity.mathematics"":{""version"":""1.0.0""}}}"
        )]
        [TestCase(
            "Packages/manifest.json",
            @"{""dependencies"":{""com.unity.sdk.linux-x86_64.extra"":""1.0.0""}}"
        )]
        public void ComputeIdentity_RuntimeDependencyChanges_ChangesDigest(
            string path,
            string original
        )
        {
            WriteInput(_projectDirectory, path, original);
            string before = SimulationBuildIdentityInputs.ComputeIdentity(_projectDirectory);
            WriteInput(_projectDirectory, path, original.Replace("1.0.0", "1.1.0"));

            Assert.AreNotEqual(
                before,
                SimulationBuildIdentityInputs.ComputeIdentity(_projectDirectory)
            );
        }

        [TestCase(@"{""dependencies"":{},""dependencies"":{}}")]
        [TestCase("{}{}")]
        public void ComputeIdentity_AmbiguousPackageDocument_RejectsInput(string contents)
        {
            WriteInput(_projectDirectory, "Packages/manifest.json", contents);

            Assert.Throws<JsonReaderException>(() =>
                SimulationBuildIdentityInputs.ComputeIdentity(_projectDirectory)
            );
        }

        [Test]
        public void ComputeIdentity_RegistryOrderChanges_ChangesDigest()
        {
            const string path = "Packages/manifest.json";
            WriteInput(
                _projectDirectory,
                path,
                @"{""scopedRegistries"":[{""name"":""a""},{""name"":""b""}]}"
            );
            string before = SimulationBuildIdentityInputs.ComputeIdentity(_projectDirectory);
            WriteInput(
                _projectDirectory,
                path,
                @"{""scopedRegistries"":[{""name"":""b""},{""name"":""a""}]}"
            );

            Assert.AreNotEqual(
                before,
                SimulationBuildIdentityInputs.ComputeIdentity(_projectDirectory)
            );
        }

        /// <summary>
        /// Writes the minimum source and dependency inputs for an isolated project.
        /// </summary>
        /// <param name="projectDirectory">The isolated project's directory.</param>
        private static void WriteInitialInputs(string projectDirectory)
        {
            WriteInput(projectDirectory, "Assets/Scripts/Example.cs", "class Example {}\n");
            WriteInput(
                projectDirectory,
                "Assets/Scripts/Game/Rebellion.Game.asmdef",
                "{\"name\":\"Rebellion.Game\"}"
            );
            WriteInput(
                projectDirectory,
                "Assets/Scripts/Util/Rebellion.Util.asmdef",
                "{\"name\":\"Rebellion.Util\",\"noEngineReferences\":false}"
            );
            WriteInput(projectDirectory, "Packages/manifest.json", "{}");
            WriteInput(
                projectDirectory,
                "Assets/Input/InputActions.asmdef",
                "{\"name\":\"Rebellion.InputActions\"}"
            );
            WriteInput(
                projectDirectory,
                "Assets/Input/PlayerInputActions.cs",
                "class PlayerInputActions {}\n"
            );
            WriteInput(projectDirectory, "Packages/packages-lock.json", "{}");
            WriteInput(projectDirectory, "ProjectSettings/ProjectVersion.txt", "Unity version");
        }

        /// <summary>
        /// Writes one project input without depending on the process working directory.
        /// </summary>
        /// <param name="projectDirectory">The isolated project's directory.</param>
        /// <param name="relativePath">The input path relative to the project.</param>
        /// <param name="contents">The input's contents.</param>
        private static void WriteInput(
            string projectDirectory,
            string relativePath,
            string contents
        )
        {
            string path = Path.Combine(projectDirectory, relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, contents);
        }
    }
}
