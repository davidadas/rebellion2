#if UNITY_EDITOR
using System;
using System.IO;
using NUnit.Framework;
using Rebellion.Util.IO;
using UnityEditor;

namespace Rebellion.Tests.Util.IO
{
    [TestFixture]
    public sealed class EosBuildConfigurationTests
    {
        private const string _windowsFileName = "eos_windows_config.json";
        private const string _validProductConfiguration =
            "{\"ProductName\":\"Rebellion 2\","
            + "\"ProductId\":\"11111111-1111-1111-1111-111111111111\","
            + "\"ProductVersion\":\"1.0.0\"}";
        private const string _validPlatformConfiguration =
            "{\"deployment\":{"
            + "\"SandboxId\":{\"Value\":\"22222222-2222-2222-2222-222222222222\"},"
            + "\"DeploymentId\":\"33333333-3333-3333-3333-333333333333\"},"
            + "\"clientCredentials\":{\"ClientId\":\"client\",\"ClientSecret\":\"secret\"}}";
        private const string _validProductConfigurationWithFallbacks =
            "{\"ProductName\":\"Rebellion 2\","
            + "\"ProductId\":\"11111111-1111-1111-1111-111111111111\","
            + "\"ProductVersion\":\"1.0.0\","
            + "\"Clients\":[{\"Name\":\"default\",\"Value\":{"
            + "\"ClientId\":\"client\",\"ClientSecret\":\"secret\"}}],"
            + "\"Environments\":{\"Deployments\":[{\"Name\":\"default\",\"Value\":{"
            + "\"SandboxId\":{\"Value\":\"22222222-2222-2222-2222-222222222222\"},"
            + "\"DeploymentId\":\"33333333-3333-3333-3333-333333333333\"}}]}}";

        private string _directory;

        [SetUp]
        public void SetUp()
        {
            _directory = Path.Combine(
                Path.GetTempPath(),
                "rebellion-eos-build-" + Guid.NewGuid().ToString("N")
            );
            Directory.CreateDirectory(_directory);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_directory))
                Directory.Delete(_directory, true);
        }

        [Test]
        public void Validate_CompleteConfiguration_DoesNotThrow()
        {
            WriteValidConfiguration(_directory, _windowsFileName);

            Assert.DoesNotThrow(() => EosBuildConfiguration.Validate(_directory, _windowsFileName));
        }

        [Test]
        public void Validate_ProductFallbacksComplete_DoesNotThrow()
        {
            WriteConfiguration(
                _directory,
                EosBuildConfiguration.ProductFileName,
                _validProductConfigurationWithFallbacks
            );
            WriteConfiguration(_directory, _windowsFileName, "{}");

            Assert.DoesNotThrow(() => EosBuildConfiguration.Validate(_directory, _windowsFileName));
        }

        [Test]
        public void Validate_PreProductionSandboxId_DoesNotThrow()
        {
            WriteConfiguration(
                _directory,
                EosBuildConfiguration.ProductFileName,
                _validProductConfiguration
            );
            WriteConfiguration(
                _directory,
                _windowsFileName,
                _validPlatformConfiguration.Replace(
                    "22222222-2222-2222-2222-222222222222",
                    "p-123456789012345678901234567890"
                )
            );

            Assert.DoesNotThrow(() => EosBuildConfiguration.Validate(_directory, _windowsFileName));
        }

        [Test]
        public void Validate_NearMissPreProductionSandboxId_ReportsIncompleteDeployment()
        {
            WriteConfiguration(
                _directory,
                EosBuildConfiguration.ProductFileName,
                _validProductConfiguration
            );
            WriteConfiguration(
                _directory,
                _windowsFileName,
                _validPlatformConfiguration.Replace(
                    "22222222-2222-2222-2222-222222222222",
                    "p-12345678901234567890123456789"
                )
            );

            InvalidDataException exception = Assert.Throws<InvalidDataException>(() =>
                EosBuildConfiguration.Validate(_directory, _windowsFileName)
            );

            StringAssert.Contains("complete deployment", exception.Message);
        }

        [Test]
        public void Validate_MissingProductConfiguration_ThrowsWithMissingFileName()
        {
            WriteConfiguration(_directory, _windowsFileName, _validPlatformConfiguration);

            FileNotFoundException exception = Assert.Throws<FileNotFoundException>(() =>
                EosBuildConfiguration.Validate(_directory, _windowsFileName)
            );

            StringAssert.Contains(EosBuildConfiguration.ProductFileName, exception.FileName);
        }

        [Test]
        public void Validate_MissingPlatformConfiguration_ThrowsWithMissingFileName()
        {
            WriteConfiguration(
                _directory,
                EosBuildConfiguration.ProductFileName,
                _validProductConfiguration
            );

            FileNotFoundException exception = Assert.Throws<FileNotFoundException>(() =>
                EosBuildConfiguration.Validate(_directory, "eos_linux_config.json")
            );

            StringAssert.Contains("eos_linux_config.json", exception.FileName);
        }

        [Test]
        public void Validate_WhitespaceConfiguration_ThrowsInvalidDataException()
        {
            WriteConfiguration(_directory, EosBuildConfiguration.ProductFileName, "  \r\n");
            WriteConfiguration(_directory, _windowsFileName, _validPlatformConfiguration);

            InvalidDataException exception = Assert.Throws<InvalidDataException>(() =>
                EosBuildConfiguration.Validate(_directory, _windowsFileName)
            );

            StringAssert.Contains(EosBuildConfiguration.ProductFileName, exception.Message);
        }

        [Test]
        public void Validate_MalformedConfiguration_ThrowsInvalidDataException()
        {
            WriteConfiguration(_directory, EosBuildConfiguration.ProductFileName, "not json");
            WriteConfiguration(_directory, _windowsFileName, _validPlatformConfiguration);

            InvalidDataException exception = Assert.Throws<InvalidDataException>(() =>
                EosBuildConfiguration.Validate(_directory, _windowsFileName)
            );

            StringAssert.Contains("not a JSON object", exception.Message);
        }

        [Test]
        public void Validate_EmptyObjects_ReportsRequiredConfiguration()
        {
            WriteConfiguration(_directory, EosBuildConfiguration.ProductFileName, "{}");
            WriteConfiguration(_directory, _windowsFileName, "{}");

            InvalidDataException exception = Assert.Throws<InvalidDataException>(() =>
                EosBuildConfiguration.Validate(_directory, _windowsFileName)
            );

            StringAssert.Contains("ProductName", exception.Message);
            StringAssert.Contains("ProductId", exception.Message);
            StringAssert.Contains("ProductVersion", exception.Message);
            StringAssert.Contains("complete deployment", exception.Message);
            StringAssert.Contains("complete client credentials", exception.Message);
        }

        [Test]
        public void Validate_WrongFieldTypes_ReportsInvalidConfiguration()
        {
            WriteConfiguration(
                _directory,
                EosBuildConfiguration.ProductFileName,
                "{\"ProductName\":{},\"ProductId\":[],\"ProductVersion\":1}"
            );
            WriteConfiguration(
                _directory,
                _windowsFileName,
                "{\"deployment\":{\"SandboxId\":\"invalid\",\"DeploymentId\":{}},"
                    + "\"clientCredentials\":{\"ClientId\":[],\"ClientSecret\":1}}"
            );

            InvalidDataException exception = Assert.Throws<InvalidDataException>(() =>
                EosBuildConfiguration.Validate(_directory, _windowsFileName)
            );

            StringAssert.Contains("ProductName", exception.Message);
            StringAssert.Contains("complete deployment", exception.Message);
            StringAssert.Contains("complete client credentials", exception.Message);
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase(" ")]
        public void Validate_MissingDirectoryArgument_ThrowsArgumentException(string directory)
        {
            Assert.Throws<ArgumentException>(() =>
                EosBuildConfiguration.Validate(directory, _windowsFileName)
            );
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase(" ")]
        public void Validate_MissingPlatformFileNameArgument_ThrowsArgumentException(
            string platformFileName
        )
        {
            Assert.Throws<ArgumentException>(() =>
                EosBuildConfiguration.Validate(_directory, platformFileName)
            );
        }

        [Test]
        public void Validate_UnreadableConfiguration_ThrowsInvalidDataException()
        {
            WriteValidConfiguration(_directory, _windowsFileName);
            string productPath = Path.Combine(_directory, EosBuildConfiguration.ProductFileName);
            using FileStream locked = new(
                productPath,
                FileMode.Open,
                FileAccess.ReadWrite,
                FileShare.None
            );

            InvalidDataException exception = Assert.Throws<InvalidDataException>(() =>
                EosBuildConfiguration.Validate(_directory, _windowsFileName)
            );

            StringAssert.Contains("could not be read", exception.Message);
        }

        [TestCase(BuildTarget.StandaloneWindows, "eos_windows_config.json")]
        [TestCase(BuildTarget.StandaloneWindows64, "eos_windows_config.json")]
        [TestCase(BuildTarget.StandaloneLinux64, "eos_linux_config.json")]
        [TestCase(BuildTarget.StandaloneOSX, "eos_macos_config.json")]
        public void GetPlatformConfigurationFileName_SupportedTarget_ReturnsExpectedFileName(
            BuildTarget target,
            string expected
        )
        {
            Assert.AreEqual(
                expected,
                EosBuildConfiguration.GetPlatformConfigurationFileName(target)
            );
        }

        [Test]
        public void GetPlatformConfigurationFileName_UnsupportedTarget_ThrowsInvalidOperationException()
        {
            Assert.Throws<InvalidOperationException>(() =>
                EosBuildConfiguration.GetPlatformConfigurationFileName(BuildTarget.Android)
            );
        }

        [Test]
        public void ValidateBuiltPlayer_WindowsLayout_ValidatesCopiedConfiguration()
        {
            string outputPath = Path.Combine(_directory, "build", "Rebellion2.exe");
            string configurationDirectory = Path.Combine(
                _directory,
                "build",
                "Rebellion2_Data",
                "StreamingAssets",
                "EOS"
            );
            WriteValidConfiguration(configurationDirectory, _windowsFileName);

            Assert.DoesNotThrow(() =>
                EosBuildConfiguration.ValidateBuiltPlayer(
                    BuildTarget.StandaloneWindows64,
                    outputPath
                )
            );
        }

        [Test]
        public void ValidateBuiltPlayer_MacOSLayout_ValidatesCopiedConfiguration()
        {
            string outputPath = Path.Combine(_directory, "Rebellion2.app");
            string configurationDirectory = Path.Combine(
                outputPath,
                "Contents",
                "Resources",
                "Data",
                "StreamingAssets",
                "EOS"
            );
            WriteValidConfiguration(configurationDirectory, "eos_macos_config.json");

            Assert.DoesNotThrow(() =>
                EosBuildConfiguration.ValidateBuiltPlayer(BuildTarget.StandaloneOSX, outputPath)
            );
        }

        [Test]
        public void ValidateBuiltPlayer_MissingOutputPathArgument_ThrowsArgumentException()
        {
            Assert.Throws<ArgumentException>(() =>
                EosBuildConfiguration.ValidateBuiltPlayer(BuildTarget.StandaloneWindows64, " ")
            );
        }

        private static void WriteValidConfiguration(string directory, string platformFileName)
        {
            WriteConfiguration(
                directory,
                EosBuildConfiguration.ProductFileName,
                _validProductConfiguration
            );
            WriteConfiguration(directory, platformFileName, _validPlatformConfiguration);
        }

        private static void WriteConfiguration(string directory, string fileName, string contents)
        {
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, fileName), contents);
        }
    }
}
#endif
