#if UNITY_EDITOR
using System;
using System.IO;
using NUnit.Framework;
using Rebellion.Util.IO;

namespace Rebellion.Tests.Util.IO
{
    [TestFixture]
    public sealed class EosBuildConfigurationTests
    {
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
            WriteConfiguration(EosBuildConfiguration.ProductFileName, "{}");
            WriteConfiguration("eos_windows_config.json", "{}");

            Assert.DoesNotThrow(() =>
                EosBuildConfiguration.Validate(_directory, "eos_windows_config.json")
            );
        }

        [Test]
        public void Validate_MissingProductConfiguration_ThrowsWithMissingFileName()
        {
            WriteConfiguration("eos_windows_config.json", "{}");

            FileNotFoundException exception = Assert.Throws<FileNotFoundException>(() =>
                EosBuildConfiguration.Validate(_directory, "eos_windows_config.json")
            );

            StringAssert.Contains(EosBuildConfiguration.ProductFileName, exception.Message);
        }

        [Test]
        public void Validate_MissingPlatformConfiguration_ThrowsWithMissingFileName()
        {
            WriteConfiguration(EosBuildConfiguration.ProductFileName, "{}");

            FileNotFoundException exception = Assert.Throws<FileNotFoundException>(() =>
                EosBuildConfiguration.Validate(_directory, "eos_linux_config.json")
            );

            StringAssert.Contains("eos_linux_config.json", exception.Message);
        }

        [Test]
        public void Validate_WhitespaceConfiguration_ReportsFileAsEmpty()
        {
            WriteConfiguration(EosBuildConfiguration.ProductFileName, "  \r\n");
            WriteConfiguration("eos_windows_config.json", "{}");

            FileNotFoundException exception = Assert.Throws<FileNotFoundException>(() =>
                EosBuildConfiguration.Validate(_directory, "eos_windows_config.json")
            );

            StringAssert.Contains(EosBuildConfiguration.ProductFileName, exception.Message);
        }

        private void WriteConfiguration(string fileName, string contents)
        {
            File.WriteAllText(Path.Combine(_directory, fileName), contents);
        }
    }
}
#endif
