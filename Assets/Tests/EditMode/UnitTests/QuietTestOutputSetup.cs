using NUnit.Framework;
using Rebellion.Util.Logging;
using UnityEditor;

/// <summary>
/// Silences the editor's audio output and routine gameplay logs during test runs.
/// </summary>
[SetUpFixture]
public sealed class QuietTestOutputSetup
{
    private (GameLogger.LogLevel MinimumLevel, bool AudioMuted)? _originalOutput;

    /// <summary>
    /// Saves the current settings before muting the editor's master audio output.
    /// </summary>
    [OneTimeSetUp]
    public void SuppressOutput()
    {
        _originalOutput = (GameLogger.MinimumLevel, EditorUtility.audioMasterMute);
        EditorUtility.audioMasterMute = true;
        GameLogger.SetMinimumLevel(GameLogger.LogLevel.Error);
    }

    /// <summary>
    /// Restores the mute and logging settings that were active before the test run.
    /// </summary>
    [OneTimeTearDown]
    public void RestoreOutput()
    {
        if (_originalOutput is not { } original)
            return;

        EditorUtility.audioMasterMute = original.AudioMuted;
        GameLogger.SetMinimumLevel(original.MinimumLevel);
        _originalOutput = null;
    }
}
