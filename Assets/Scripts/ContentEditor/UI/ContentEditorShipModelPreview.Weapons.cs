using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Rebellion.Game.ShipComponents;
using Rebellion.Tactical.Rendering;
using UnityEngine;
using Object = UnityEngine.Object;

public sealed partial class ContentEditorShipModelPreview
{
    [SerializeField]
    private Shader weaponPreviewShader;

    private Transform previewBillboard;
    private Mesh billboardMesh;
    private Material billboardMaterial;
    private TacticalCombatEffects weaponPreview;
    private CancellationTokenSource pendingWeaponPreview;

    internal bool HasModel => instance != null;

    /// <summary>
    /// Draws the stationary ship or squadron art in the weapon preview camera.
    /// </summary>
    /// <param name="address">The image in the working content pack.</param>
    /// <param name="scale">The billboard width in combat units.</param>
    private void ShowPreviewBillboard(string address, float scale)
    {
        Texture2D image = source.GetTexture(address);
        if (image == null)
            throw new InvalidOperationException(
                "The image could not be opened. Check the file or use Import."
            );

        modelMount = new GameObject("Preview billboard", typeof(MeshFilter), typeof(MeshRenderer));
        modelMount.layer = camera.gameObject.layer;
        previewBillboard = modelMount.transform;
        previewBillboard.SetParent(camera.transform.parent, false);
        previewBillboard.localScale = Vector3.one * scale;
        billboardMesh = TacticalCombatEffectAnimation.CreateSpriteQuad("Preview billboard");
        billboardMaterial = new Material(weaponPreviewShader) { mainTexture = image };
        modelMount.GetComponent<MeshFilter>().sharedMesh = billboardMesh;
        modelMount.GetComponent<MeshRenderer>().sharedMaterial = billboardMaterial;
        modelCenter = previewBillboard.position;
        modelRadius = scale * Mathf.Sqrt(0.5f);
        placementViewExtents = Vector2.one * (scale * 0.5f);
        camera.transform.rotation = Quaternion.identity;
        camera.farClipPlane = modelRadius * 5f + 2f;
        zoom = 1;
        CreateTexture();
        camera.enabled = true;
    }

    /// <summary>
    /// Releases the materials and mesh created for the current billboard.
    /// </summary>
    private void ClearPreviewBillboard()
    {
        if (previewBillboard == null)
            return;
        if (Application.isPlaying)
        {
            Object.Destroy(billboardMesh);
            Object.Destroy(billboardMaterial);
        }
        else
        {
            Object.DestroyImmediate(billboardMesh);
            Object.DestroyImmediate(billboardMaterial);
        }
        previewBillboard = null;
        billboardMesh = null;
        billboardMaterial = null;
    }

    /// <summary>
    /// Loads and plays one discharge using the working content pack's assets.
    /// </summary>
    /// <param name="superlaser">The station settings, when previewing the superlaser.</param>
    /// <param name="factionIndex">The faction's default projectile color index.</param>
    /// <param name="playSound">Plays the loaded firing sound.</param>
    /// <param name="reportError">Displays asset errors in the inspector.</param>
    /// <returns>The task that loads and starts the shot.</returns>
    internal async Task PreviewWeaponAsync(
        Superlaser superlaser,
        int factionIndex,
        Action<AudioClip> playSound,
        Action<string> reportError
    )
    {
        WeaponBank bank = SelectedMount?.Banks?.ElementAtOrDefault(selectedWeaponBank);
        if (modelMount == null || (superlaser == null && bank == null))
            return;

        StopWeaponPreview();
        if (framingCombatMap)
            RestoreShipView();
        using var request = new CancellationTokenSource();
        pendingWeaponPreview = request;
        ContentAssets assets = source;
        Transform rig = camera.transform.parent;
        TacticalCombatEffects effects = new(rig, weaponPreviewShader, camera.gameObject.layer);
        try
        {
            IReadOnlyList<string> sounds = superlaser?.FiringSoundPaths ?? bank?.FiringSoundPaths;
            string sound = sounds?.FirstOrDefault(path => !string.IsNullOrWhiteSpace(path));
            AudioClip clip = sound == null ? null : await assets.LoadAudioAsync(sound);
            request.Token.ThrowIfCancellationRequested();
            if (superlaser?.FiringEffect is { } animation)
            {
                cache ??= new ContentModelCache(assets);
                await effects.PrepareFiringEffectAsync(animation, assets, cache, request.Token);
                request.Token.ThrowIfCancellationRequested();
            }

            Vector3 origin =
                superlaser == null
                    ? GetWeaponMuzzle(SelectedMount)
                    : GetSuperlaserMuzzle(superlaser);
            Vector3 muzzle = camera.WorldToViewportPoint(origin);
            Vector3 destination = GetPreviewTarget(origin, muzzle, superlaser != null);
            if (superlaser == null)
                effects.ShowProjectile(
                    bank,
                    rig.InverseTransformPoint(origin),
                    rig.InverseTransformPoint(destination),
                    factionIndex
                );
            else
                effects.ShowBeam(
                    rig.InverseTransformPoint(origin),
                    rig.InverseTransformPoint(destination),
                    superlaser.Beam,
                    camera,
                    previewBillboard != null ? previewBillboard.localScale.x : 1
                );
            weaponPreview = effects;
            effects = null;
            if (clip != null)
                playSound(clip);
        }
        catch (OperationCanceledException) { }
        catch (Exception exception)
        {
            if (!request.IsCancellationRequested)
                reportError($"Weapon preview could not play. {exception.Message}");
        }
        finally
        {
            effects?.Dispose();
            if (ReferenceEquals(pendingWeaponPreview, request))
                pendingWeaponPreview = null;
        }
    }

    /// <summary>
    /// Places the demonstration target where the shot is visible in the viewport.
    /// </summary>
    /// <param name="origin">The muzzle in world coordinates.</param>
    /// <param name="muzzle">The muzzle projected through the preview camera.</param>
    /// <param name="superlaser">Whether to aim from the station's dish.</param>
    /// <returns>The destination in world coordinates.</returns>
    private Vector3 GetPreviewTarget(Vector3 origin, Vector3 muzzle, bool superlaser)
    {
        Vector3 end = new(
            superlaser || muzzle.x >= 0.5f ? 0.06f : 0.94f,
            Mathf.Clamp(muzzle.y + 0.12f, 0.1f, 0.9f),
            muzzle.z
        );
        if (!superlaser && previewBillboard == null && SelectedMount is { } mount)
        {
            Vector3 forward = modelMount.transform.TransformDirection(
                ArcDirection(mount.FacingDegrees, 0)
            );
            Vector2 heading = camera.WorldToViewportPoint(origin + forward * modelRadius) - muzzle;
            if (heading.sqrMagnitude > 1e-5f)
            {
                Vector2 projected = (Vector2)muzzle + heading.normalized;
                end.x = Mathf.Clamp(projected.x, 0.06f, 0.94f);
                end.y = Mathf.Clamp(projected.y, 0.1f, 0.9f);
            }
        }
        return camera.ViewportToWorldPoint(end);
    }

    /// <summary>
    /// Resolves the first modeled muzzle or the hardpoint's position.
    /// </summary>
    /// <param name="mount">The selected hardpoint.</param>
    /// <returns>The emitter in world coordinates.</returns>
    private Vector3 GetWeaponMuzzle(Hardpoint mount)
    {
        if (previewBillboard != null)
            return previewBillboard.TransformPoint(new Vector3(0, 0, -0.01f));
        Transform root = componentModels.TryGetValue(selectedHardpoint, out var component)
            ? component.Model.ModelRoot
            : ContentModelInstance.FindNode(instance?.ModelRoot, mount.ModelNodePath)
                ?? instance?.ModelRoot;
        Transform muzzle = mount
            .Muzzles?.Select(path => ContentModelInstance.FindNode(root, path))
            .FirstOrDefault(node => node != null);
        return muzzle != null
            ? muzzle.position
            : GetComponentWorldPosition(ComponentPosition(selectedHardpoint).GetValueOrDefault());
    }

    /// <summary>
    /// Projects the authored point onto the completed station image.
    /// </summary>
    /// <param name="superlaser">The station's authored shot settings.</param>
    /// <returns>The emitter in world coordinates.</returns>
    private Vector3 GetSuperlaserMuzzle(Superlaser superlaser)
    {
        if (previewBillboard == null)
            return modelCenter;
        BillboardPosition point = superlaser.BillboardPosition
            is { X: >= 0 and <= 1, Y: >= 0 and <= 1 } authored
            ? authored
            : null;
        return previewBillboard.TransformPoint(
            new Vector3((point?.X ?? 0.5f) - 0.5f, (point?.Y ?? 0.5f) - 0.5f, -0.001f)
        );
    }

    /// <summary>
    /// Advances playback after the inspector has updated.
    /// </summary>
    private void LateUpdate()
    {
        if (weaponPreview == null)
            return;
        weaponPreview.Advance(Time.unscaledDeltaTime);
        if (!weaponPreview.IsPlaying)
            StopWeaponPreview();
    }

    /// <summary>
    /// Ends playback when the viewer is hidden.
    /// </summary>
    private void OnDisable() => StopWeaponPreview();

    /// <summary>
    /// Cancels effect loading and releases the displayed discharge.
    /// </summary>
    private void StopWeaponPreview()
    {
        pendingWeaponPreview?.Cancel();
        pendingWeaponPreview = null;
        weaponPreview?.Dispose();
        weaponPreview = null;
    }
}
