using System;
using System.Reflection;
using System.Runtime.ExceptionServices;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

public static class UIComponentTestHelper
{
    /// <summary>
    /// Executes instantiate prefab.
    /// </summary>
    /// <param name="prefabPath">The prefab path.</param>
    /// <returns>The result of instantiate prefab.</returns>
    public static GameObject InstantiatePrefab(string prefabPath)
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        if (prefab == null)
            throw new InvalidOperationException($"Missing test prefab at {prefabPath}.");

        return UnityEngine.Object.Instantiate(prefab);
    }

    /// <summary>
    /// Creates a test-owned subtree, including the model preview's separate camera rig.
    /// </summary>
    /// <param name="prefabPath">The prefab path.</param>
    /// <typeparam name="T">The component at the root of the subtree.</typeparam>
    /// <returns>The isolated component instance.</returns>
    public static T InstantiatePrefabComponent<T>(string prefabPath)
        where T : Component
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        T component = prefab == null ? null : prefab.GetComponentInChildren<T>(true);
        if (component == null)
            throw new InvalidOperationException(
                $"Missing {typeof(T).Name} test component in {prefabPath}."
            );

        T instance = UnityEngine.Object.Instantiate(component);
        if (instance.GetComponentInChildren<ContentEditorShipModelPreview>(true) is { } preview)
            BindPreviewCamera(preview, instance.transform);
        return instance;
    }

    /// <summary>
    /// Executes invoke lifecycle.
    /// </summary>
    /// <param name="component">The component.</param>
    /// <param name="methodName">The method name.</param>
    public static void InvokeLifecycle(Component component, string methodName)
    {
        if (component == null)
            throw new ArgumentNullException(nameof(component));

        MethodInfo method = component
            .GetType()
            .GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic);
        if (method == null)
            throw new MissingMethodException(component.GetType().FullName, methodName);

        try
        {
            method.Invoke(component, null);
        }
        catch (TargetInvocationException exception) when (exception.InnerException != null)
        {
            ExceptionDispatchInfo.Capture(exception.InnerException).Throw();
            throw;
        }
    }

    /// <summary>
    /// The editor's preview rig sits outside the canvas. Cloning just the view leaves a
    /// reference to the prefab camera, which the preview resets during initialization.
    /// </summary>
    /// <param name="preview">The instance that owns the camera binding.</param>
    /// <param name="parent">The fixture root that releases the camera and model together.</param>
    private static void BindPreviewCamera(ContentEditorShipModelPreview preview, Transform parent)
    {
        using SerializedObject serialized = new(preview);
        SerializedProperty reference = serialized.FindProperty("camera");
        if (
            reference.objectReferenceValue is not Camera source
            || !EditorUtility.IsPersistent(source)
        )
            return;

        Transform rig = UnityEngine.Object.Instantiate(source.transform.parent, parent, false);
        Camera camera = rig.GetComponentInChildren<Camera>(true);
        if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
            camera.gameObject.SetActive(false);
        reference.objectReferenceValue = camera;
        serialized.ApplyModifiedPropertiesWithoutUndo();
    }
}
