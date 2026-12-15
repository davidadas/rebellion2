using NUnit.Framework;
using UnityEngine;

namespace Rebellion.Tests
{
    /// <summary>
    /// Applies the shared test output settings to Play Mode tests.
    /// </summary>
    [SetUpFixture]
    public sealed class PlayModeTestSetup
    {
        private readonly QuietTestOutputSetup _output = new();

        /// <summary>
        /// Verifies runtime test execution before suppressing test output.
        /// </summary>
        [OneTimeSetUp]
        public void SetUp()
        {
            Assert.IsTrue(Application.isPlaying, "Runtime interaction tests require Play Mode.");
            _output.SuppressOutput();
        }

        /// <summary>
        /// Restores audio output and logging after the runtime fixtures complete.
        /// </summary>
        [OneTimeTearDown]
        public void TearDown()
        {
            _output.RestoreOutput();
        }
    }
}
