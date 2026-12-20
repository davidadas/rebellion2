using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;

public sealed partial class ContentEditorShipModelPreview
{
    [SerializeField]
    private TMP_Dropdown variantDropdown;

    [SerializeField]
    private TMP_Dropdown clipDropdown;

    [SerializeField]
    private TMP_Dropdown cameraDropdown;

    private Camera[] nativeCameras = Array.Empty<Camera>();
    private Camera authoredCamera;
    private float authoredCameraAspect;
    private Renderer[] authoredCameraRenderers = Array.Empty<Renderer>();
    private ContentModelInstance playback;

    /// <summary>
    /// Connects the shared dropdowns to the selected model's preview state.
    /// </summary>
    private void Awake()
    {
        variantDropdown?.onValueChanged.AddListener(SelectVariant);
        clipDropdown?.onValueChanged.AddListener(SelectClip);
        cameraDropdown?.onValueChanged.AddListener(SelectAuthoredCamera);
    }

    /// <summary>
    /// Returns the controls available for the current model card.
    /// </summary>
    /// <param name="visible">Whether the current page displays native model controls.</param>
    /// <returns>The visible dropdowns in display order.</returns>
    internal IEnumerable<TMP_Dropdown> ShowNativeControls(bool visible)
    {
        if (!visible)
        {
            if (authoredCamera != null)
            {
                cameraDropdown.SetValueWithoutNotify(0);
                SelectAuthoredCamera(0);
            }
            if (clipDropdown != null && clipDropdown.value != 0)
            {
                clipDropdown.SetValueWithoutNotify(0);
                SelectClip(0);
            }
        }

        foreach (TMP_Dropdown control in new[] { variantDropdown, clipDropdown, cameraDropdown })
        {
            if (control == null)
                continue;
            bool show = visible && control.options.Count > 1;
            control.gameObject.SetActive(show);
            if (show)
                yield return control;
        }
    }

    /// <summary>
    /// Populates preview controls from the model's own materials, clips and cameras.
    /// </summary>
    /// <param name="model">The newly loaded model instance.</param>
    private void LoadNativeControls(ContentModelInstance model)
    {
        nativeCameras = model.GetCameras();
        List<string> clips = new();
        foreach (Animation player in model.GetAnimations())
        foreach (AnimationState state in player)
            if (!clips.Contains(state.name))
                clips.Add(state.name);
        SetNativeOptions(variantDropdown, "Default material", model.MaterialVariants);
        SetNativeOptions(clipDropdown, "Animation off", clips);
        SetNativeOptions(cameraDropdown, "Orbit camera", nativeCameras.Select(view => view.name));
    }

    /// <summary>
    /// Updates a dropdown's default and authored choices.
    /// </summary>
    /// <param name="dropdown">The shared selection control.</param>
    /// <param name="defaultText">The choice that restores the default preview.</param>
    /// <param name="values">The authored choices in display order.</param>
    private static void SetNativeOptions(
        TMP_Dropdown dropdown,
        string defaultText,
        IEnumerable<string> values
    )
    {
        if (dropdown == null)
            return;
        dropdown.ClearOptions();
        dropdown.AddOptions(values.Prepend(defaultText).ToList());
        dropdown.SetValueWithoutNotify(0);
        dropdown.RefreshShownValue();
    }

    /// <summary>
    /// Clears work owned by the previous model and restores the default camera.
    /// </summary>
    private void ClearNativeControls()
    {
        StopClip();
        nativeCameras = Array.Empty<Camera>();
        authoredCamera = null;
        authoredCameraRenderers = Array.Empty<Renderer>();
        variantDropdown?.ClearOptions();
        clipDropdown?.ClearOptions();
        cameraDropdown?.ClearOptions();
        if (camera != null)
            ResetOrbitCamera();
    }

    /// <summary>
    /// Applies the selected material variant to this preview.
    /// </summary>
    /// <param name="choice">The dropdown selection.</param>
    private void SelectVariant(int choice)
    {
        instance?.ApplyMaterialVariant(choice - 1);
        playback?.ApplyMaterialVariant(choice - 1);
    }

    /// <summary>
    /// Applies the chosen preview level to embedded glTF detail groups.
    /// </summary>
    /// <param name="model">The model displayed in the viewport.</param>
    private void ApplyPreviewDetail(ContentModelInstance model)
    {
        foreach (LODGroup group in model.GetDetailGroups())
            group.ForceLOD(
                artwork?.LevelOfDetails is { Count: > 0 }
                    ? -1
                    : Mathf.Min(detailLevel, group.lodCount - 1)
            );
    }

    /// <summary>
    /// Plays a clip in the existing preview or stops authored animation.
    /// </summary>
    /// <param name="choice">The dropdown selection.</param>
    private void SelectClip(int choice)
    {
        StopClip();
        if (instance != null && choice > 0)
        {
            string name = clipDropdown.options[choice].text;
            playback = instance.DuplicateForPlayback();
            instance.SetVisible(false);
            ApplyPreviewDetail(playback);
            foreach (Animation player in playback.GetAnimations())
                if (player[name] is { } state)
                {
                    state.wrapMode = WrapMode.Loop;
                    player.Play(name);
                }
        }
        if (cameraDropdown && cameraDropdown.value > 0)
            SelectAuthoredCamera(cameraDropdown.value);
    }

    /// <summary>
    /// Discards animated properties and reveals the untouched model.
    /// </summary>
    private void StopClip()
    {
        if (playback == null)
            return;
        playback.Dispose();
        playback = null;
        instance?.SetVisible(true);
    }

    /// <summary>
    /// Switches between the existing orbit rig and an authored camera pose.
    /// </summary>
    /// <param name="choice">The dropdown selection.</param>
    private void SelectAuthoredCamera(int choice)
    {
        if (choice > 0)
        {
            authoredCamera = (playback?.GetCameras() ?? nativeCameras)[choice - 1];
            authoredCameraAspect = (playback ?? instance).GetCameraAspect(choice - 1);
            authoredCameraRenderers = float.IsPositiveInfinity(authoredCamera.farClipPlane)
                ? (playback ?? instance).ModelRoot.GetComponentsInChildren<Renderer>(true)
                : Array.Empty<Renderer>();
            UpdateAuthoredCamera();
            return;
        }
        authoredCamera = null;
        authoredCameraRenderers = Array.Empty<Renderer>();
        ResetOrbitCamera();
        UpdateCameraZoom();
    }

    /// <summary>
    /// Restores orbit projection and clipping before the next model is framed.
    /// </summary>
    private void ResetOrbitCamera()
    {
        camera.orthographic = true;
        camera.nearClipPlane = 0.01f;
        camera.farClipPlane = modelRadius * 5f + 2f;
        camera.aspect = (float)viewport.x / viewport.y;
        camera.transform.rotation = Quaternion.identity;
        camera.ResetProjectionMatrix();
    }

    /// <summary>
    /// Tracks the authored camera from the only active preview camera.
    /// </summary>
    private void UpdateAuthoredCamera()
    {
        camera.transform.SetPositionAndRotation(
            authoredCamera.transform.position,
            ContentModelInstance.GetAuthoredCameraRotation(authoredCamera)
        );
        camera.orthographic = authoredCamera.orthographic;
        float scale = Mathf.Abs(appliedModelScale ?? 1f);
        camera.nearClipPlane = authoredCamera.nearClipPlane * scale;
        float far = float.IsPositiveInfinity(authoredCamera.farClipPlane)
            ? Mathf.Max(
                camera.nearClipPlane,
                Vector3.Distance(camera.transform.position, modelCenter)
            ) + modelRadius
            : authoredCamera.farClipPlane * scale;
        foreach (Renderer renderer in authoredCameraRenderers)
        {
            if (!renderer.enabled || !renderer.gameObject.activeInHierarchy)
                continue;
            Bounds bounds = renderer.bounds;
            far = Mathf.Max(
                far,
                Vector3.Distance(camera.transform.position, bounds.center)
                    + bounds.extents.magnitude
                    + camera.nearClipPlane
            );
        }
        camera.farClipPlane = far;
        // Keep the entire authored view when its frame differs from the current viewport.
        float fit = Mathf.Max(1f, authoredCameraAspect / camera.aspect);
        if (camera.orthographic)
            camera.orthographicSize = authoredCamera.orthographicSize * fit * scale;
        else
            camera.fieldOfView =
                2f
                * Mathf.Atan(Mathf.Tan(authoredCamera.fieldOfView * Mathf.Deg2Rad * 0.5f) * fit)
                * Mathf.Rad2Deg;
        camera.ResetProjectionMatrix();
    }
}
