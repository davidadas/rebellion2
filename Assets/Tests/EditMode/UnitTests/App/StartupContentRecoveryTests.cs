using System;
using System.IO;
using NUnit.Framework;
using UnityEngine;

namespace Rebellion.Tests.App
{
    [TestFixture]
    public sealed class StartupContentRecoveryTests
    {
        private string _root;

        /// <summary>
        /// Creates an isolated installation directory for each case.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
        }

        /// <summary>
        /// Deletes the isolated installation created for the test.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            Directory.Delete(_root, true);
        }

        [TestCase("catalog.xml", true)]
        [TestCase("pack.xml", false)]
        public void IsMissingCatalog_MissingDefinition_UsesTheFileName(string name, bool expected)
        {
            string path = Path.Combine(_root, "Content", name);
            var error = Assert.Throws<FileNotFoundException>(() =>
                ContentDefinitionSerializer.Deserialize<ContentCatalogDefinition>(path)
            );

            Assert.AreEqual(expected, StartupContentRecovery.IsMissingCatalog(error));
        }

        [Test]
        public void FindLauncher_WindowsDirectLaunch_UsesTheAdjacentExecutable()
        {
            string launcher = Path.Combine(_root, "rebellion2-launcher.exe");
            File.WriteAllText(launcher, string.Empty);

            Assert.AreEqual(
                launcher,
                StartupContentRecovery.FindLauncher(
                    Path.Combine(_root, "Rebellion2_Data"),
                    RuntimePlatform.WindowsPlayer,
                    Array.Empty<string>()
                )
            );
        }

        [Test]
        public void FindLauncher_MacDirectLaunch_UsesTheHostBundleExecutable()
        {
            string contents = Path.Combine(_root, "Rebellion 2.app", "Contents");
            string data = Path.Combine(contents, "Resources", "Rebellion2 Game.app", "Contents");
            string launcher = Path.Combine(contents, "MacOS", "rebellion2-launcher");
            Directory.CreateDirectory(data);
            Directory.CreateDirectory(Path.GetDirectoryName(launcher));
            File.WriteAllText(launcher, string.Empty);

            Assert.AreEqual(
                launcher,
                StartupContentRecovery.FindLauncher(
                    data,
                    RuntimePlatform.OSXPlayer,
                    Array.Empty<string>()
                )
            );
        }

        [Test]
        public void FindLauncher_PlayerLauncherSupplied_UsesThatExecutable()
        {
            string launcher = Path.Combine(_root, "Rebellion 2.AppImage");
            File.WriteAllText(launcher, string.Empty);

            Assert.AreEqual(
                launcher,
                StartupContentRecovery.FindLauncher(
                    Path.Combine(_root, "Rebellion2_Data"),
                    RuntimePlatform.LinuxPlayer,
                    new[] { "-playerLauncher", launcher }
                )
            );
        }
    }
}
