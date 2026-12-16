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

    private Animation[] nativePlayers = Array.Empty<Animation>();
    private Camera[] nativeCameras = Array.Empty<Camera>();
    private Camera authoredCamera;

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
    /// Arranges controls for the features present in the selected GLB.
    /// </summary>
    /// <param name="card">The existing ship model card.</param>
    /// <param name="row">The first available row in the card.</param>
    /// <param name="gap">The standard control spacing.</param>
    /// <param name="visible">Whether the current page displays native controls.</param>
    /// <returns>The additional height needed for the controls.</returns>
    internal int LayoutNativeControls(ContentEditorCardView card, Rect row, int gap, bool visible)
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

        TMP_Dropdown[] controls = { variantDropdown, clipDropdown, cameraDropdown };
        List<TMP_Dropdown> shown = new(controls.Length);
        foreach (TMP_Dropdown control in controls)
        {
            if (control == null)
                continue;
            bool show = visible && control.options.Count > 1;
            control.gameObject.SetActive(show);
            if (show)
                shown.Add(control);
        }
        if (shown.Count == 0)
            return 0;

        const int minimumControlWidth = 146;
        int columns = Mathf.Clamp(
            Mathf.FloorToInt((row.width + gap) / (minimumControlWidth + gap)),
            1,
            shown.Count
        );
        float width = (row.width - (columns - 1) * gap) / columns;
        for (int index = 0; index < shown.Count; index++)
            card.SetChildRect(
                (RectTransform)shown[index].transform,
                new Rect(
                    row.x + index % columns * (width + gap),
                    row.y + index / columns * (row.height + gap),
                    width,
                    row.height
                )
            );
        return Mathf.CeilToInt(
            (Mathf.CeilToInt((float)shown.Count / columns)) * (row.height + gap)
        );
    }

    /// <summary>
    /// Populates preview controls from the model's own materials, clips and cameras.
    /// </summary>
    /// <param name="model">The newly loaded model instance.</param>
    private void LoadNativeControls(ContentModelInstance model)
    {
        nativePlayers = model.GetAnimations();
        nativeCameras = model.GetCameras();
        List<string> clips = new();
        foreach (Animation player in nativePlayers)
        {
            player.playAutomatically = false;
            player.Stop();
            foreach (AnimationState state in player)
                if (!clips.Contains(state.name))
                    clips.Add(state.name);
        }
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
        nativeCameras = Array.Empty<Camera>();
        nativePlayers = Array.Empty<Animation>();
        authoredCamera = null;
        variantDropdown?.ClearOptions();
        clipDropdown?.ClearOptions();
        cameraDropdown?.ClearOptions();
        if (camera != null)
        {
            camera.orthographic = true;
            camera.ResetProjectionMatrix();
        }
    }

    /// <summary>
    /// Applies the selected material variant to this preview.
    /// </summary>
    /// <param name="choice">The dropdown selection.</param>
    private void SelectVariant(int choice) => instance?.ApplyMaterialVariant(choice - 1);

    /// <summary>
    /// Plays a clip in the existing preview or stops authored animation.
    /// </summary>
    /// <param name="choice">The dropdown selection.</param>
    private void SelectClip(int choice)
    {
        string name = choice > 0 ? clipDropdown.options[choice].text : null;
        foreach (Animation player in nativePlayers)
        {
            if (player.isPlaying)
                foreach (AnimationState playing in player)
                    if (playing.enabled)
                        playing.clip.SampleAnimation(player.gameObject, 0);
            player.Stop();
            if (name != null && player[name] is { } state)
            {
                state.wrapMode = WrapMode.Loop;
                player.Play(name);
            }
        }
    }

    /// <summary>
    /// Switches between the existing orbit rig and an authored camera pose.
    /// </summary>
    /// <param name="choice">The dropdown selection.</param>
    private void SelectAuthoredCamera(int choice)
    {
        authoredCamera = choice > 0 ? nativeCameras[choice - 1] : null;
        if (authoredCamera != null)
        {
            UpdateAuthoredCamera();
            return;
        }
        camera.orthographic = true;
        camera.nearClipPlane = 0.01f;
        camera.farClipPlane = modelRadius * 5f + 2f;
        camera.aspect = (float)viewport.x / viewport.y;
        camera.transform.rotation = Quaternion.identity;
        camera.ResetProjectionMatrix();
        UpdateCameraZoom();
    }

    /// <summary>
    /// Tracks the authored camera from the only active preview camera.
    /// </summary>
    private void UpdateAuthoredCamera()
    {
        camera.transform.SetPositionAndRotation(
            authoredCamera.transform.position,
            authoredCamera.transform.rotation
        );
        camera.orthographic = authoredCamera.orthographic;
        camera.nearClipPlane = authoredCamera.nearClipPlane;
        camera.farClipPlane = authoredCamera.farClipPlane;
        camera.projectionMatrix = authoredCamera.projectionMatrix;
    }
}
