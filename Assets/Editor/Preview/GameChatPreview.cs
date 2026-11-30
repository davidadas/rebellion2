using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Opens normal gameplay to inspect the chat overlay in context.
/// </summary>
public static class GameChatPreview
{
    /// <summary>
    /// Rebuilds the strategy UI and opens a single-player launch in Unity.
    /// </summary>
    [MenuItem("Rebellion/Preview/Gameplay chat")]
    public static void Open()
    {
        UIBuilderMenu.BuildStrategy();
        EditorSceneManager.OpenScene("Assets/Scenes/MainMenu.unity");
        EditorApplication.delayCall += () => EditorApplication.isPlaying = true;
    }

    /// <summary>
    /// Adds a clearly labeled local message to inspect the incoming-chat notification.
    /// </summary>
    [MenuItem("Rebellion/Preview/Incoming chat")]
    public static void ReceiveMessage() =>
        Object.FindFirstObjectByType<GameChatView>().AddMessage("Preview player", "Are you ready?");

    /// <summary>
    /// Enables the local message preview only when gameplay chat is active.
    /// </summary>
    /// <returns>True when the running game exposes its chat controls.</returns>
    [MenuItem("Rebellion/Preview/Incoming chat", true)]
    private static bool CanReceiveMessage() =>
        EditorApplication.isPlaying && Object.FindFirstObjectByType<GameChatView>() != null;
}
