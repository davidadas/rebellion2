using UnityEditor;
using UnityEditor.SceneManagement;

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
}
