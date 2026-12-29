using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Rebellion.Util.Logging;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Samples one mechanical glTF skin in the advisor's own orthographic space.
/// The model stays outside the galaxy camera. Idle portraits reuse the last render.
/// </summary>
internal sealed class StrategyAdvisorModel : IDisposable
{
    private const int _maxJoints = 64;
    private const float _blendSeconds = 0.14f;
    private static readonly int _links = Shader.PropertyToID("_Links");
    private static readonly int _signals = Shader.PropertyToID("_Signals");
    private static readonly int _gate = Shader.PropertyToID("_Gate");
    private static readonly int _lacquer = Shader.PropertyToID("_Lacquer");
    private static readonly int _highlightGain = Shader.PropertyToID("_HighlightGain");
    private static readonly int _surface = Shader.PropertyToID("_AdvisorSurface");
    private static readonly int _mirror = Shader.PropertyToID("_AdvisorReflection");

    private readonly ContentModelInstance instance;
    private readonly Animation player;
    private readonly Dictionary<string, AnimationClip> clips = new(StringComparer.Ordinal);
    private readonly Transform[] joints;
    private readonly Transform indicator;
    private readonly Matrix4x4[] inverseBind;
    private readonly Matrix4x4[] transforms = new Matrix4x4[_maxJoints];
    private readonly Pose[] previous;
    private readonly Vector3[] previousScale;
    private readonly Mesh mesh;
    private readonly Material material;
    private readonly CommandBuffer commands;
    private readonly RenderTexture target;
    private readonly string idleClip;
    private AnimationClip clip;
    private float time;
    private float blendRemaining;
    private bool dirty;
    private bool disposed;

    public RenderTexture Portrait => target;

    /// <summary>
    /// Creates an isolated drawing surface for a loaded advisor.
    /// </summary>
    /// <param name="model">An instance owned by the portrait after construction.</param>
    /// <param name="width">Horizontal resolution of the HUD artwork.</param>
    /// <param name="height">Vertical resolution of the HUD artwork.</param>
    /// <param name="idle">The clip containing the resting pose.</param>
    private StrategyAdvisorModel(ContentModelInstance model, int width, int height, string idle)
    {
        instance = model ?? throw new ArgumentNullException(nameof(model));
        idleClip = idle;
        instance.SetVisible(false);
        Transform root = instance.ModelRoot;
        Transform deck = root.Find("Deck");
        indicator = root.Find("Indicator");
        SkinnedMeshRenderer skin = root.GetComponentInChildren<SkinnedMeshRenderer>(true);
        Animation[] players = instance.GetAnimations();
        if (deck == null || indicator == null || skin == null || players.Length != 1)
            throw new InvalidDataException(
                $"Advisor '{root.name}' needs a skin, clips, Deck and Indicator."
            );

        player = players[0];
        player.enabled = false;
        foreach (AnimationState state in player)
            clips.Add(state.name, state.clip);
        mesh = skin.sharedMesh;
        joints = skin.bones;
        if (mesh == null || mesh.subMeshCount != 1 || joints.Length is 0 or > _maxJoints)
            throw new InvalidDataException($"Unsupported advisor skin on '{root.name}'.");
        inverseBind = mesh.bindposes;
        if (
            inverseBind.Length != joints.Length
            || Array.Exists(joints, joint => joint == null || joint.parent != root)
        )
            throw new InvalidDataException(
                $"Advisor joints must be direct children of '{root.name}'."
            );

        previous = new Pose[joints.Length];
        previousScale = new Vector3[joints.Length];
        Shader shader = Shader.Find("Custom/AdvisorStage");
        if (!shader || !shader.isSupported)
            throw new InvalidOperationException("The advisor stage shader is unavailable.");
        if (width <= 0 || width > SystemInfo.maxTextureSize / 2)
            throw new ArgumentOutOfRangeException(nameof(width), "Invalid advisor portrait width.");
        if (height <= 0 || height > SystemInfo.maxTextureSize / 2)
            throw new ArgumentOutOfRangeException(
                nameof(height),
                "Invalid advisor portrait height."
            );

        target = new RenderTexture(width, height, 0, RenderTextureFormat.ARGB32)
        {
            name = root.name + " advisor portrait",
            hideFlags = HideFlags.HideAndDontSave,
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
            useMipMap = false,
            autoGenerateMips = false,
        };
        material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
        // Select the finish from the authored GLB root, independently of faction
        // and clip. Only the polished deck needs a finer reflection at the feet.
        bool polishedDeck = root.name == "Marshal";
        if (polishedDeck)
            material.SetFloat(_lacquer, 1f);
        else if (root.name == "Repair")
            material.SetFloat(_highlightGain, .85f);
        int mirrorDivisor = polishedDeck ? 2 : 4;
        Vector3 up = deck.localRotation * Vector3.up;
        material.SetVector(
            _gate,
            new Vector4((float)height / width, up.y, up.z, Vector3.Dot(deck.localPosition, up))
        );
        commands = new CommandBuffer { name = "Advisor " + root.name };
        commands.GetTemporaryRT(
            _mirror,
            Mathf.Max(1, width / mirrorDivisor),
            Mathf.Max(1, height / mirrorDivisor),
            24,
            FilterMode.Bilinear,
            RenderTextureFormat.ARGB32
        );
        commands.SetRenderTarget(_mirror);
        commands.ClearRenderTarget(true, true, Color.clear);
        commands.DrawMesh(mesh, Matrix4x4.identity, material, 0, 1);
        commands.GetTemporaryRT(
            _surface,
            width * 2,
            height * 2,
            24,
            FilterMode.Bilinear,
            RenderTextureFormat.ARGB32
        );
        commands.SetRenderTarget(_surface);
        commands.ClearRenderTarget(true, true, Color.clear);
        commands.Blit(_mirror, _surface, material, 2);
        commands.DrawMesh(mesh, Matrix4x4.identity, material, 0, 0);
        commands.ReleaseTemporaryRT(_mirror);
        commands.Blit(_surface, target, material, 3);
        commands.ReleaseTemporaryRT(_surface);
    }

    /// <summary>
    /// Loads one role independently so missing or incompatible artwork cannot disable its partner.
    /// </summary>
    /// <param name="theme">The requested faction's portrait settings.</param>
    /// <param name="droid">Whether to load the alert role.</param>
    /// <param name="cache">The pack's model cache.</param>
    /// <param name="assets">The pack's artwork.</param>
    /// <param name="parent">The owner of this instance.</param>
    /// <param name="cancellationToken">Cancels a departing presentation.</param>
    /// <returns>The prepared role, or null to keep using its image presentation.</returns>
    internal static async Task<StrategyAdvisorModel> TryLoadAsync(
        StrategyAdvisorTheme theme,
        bool droid,
        ContentModelCache cache,
        ContentAssets assets,
        Transform parent,
        CancellationToken cancellationToken
    )
    {
        try
        {
            return await LoadAsync(theme, droid, cache, assets, parent, cancellationToken);
        }
        catch (Exception exception)
            when (exception is not (OperationCanceledException or OutOfMemoryException))
        {
            cancellationToken.ThrowIfCancellationRequested();
            string path = droid ? theme?.DroidModelPath : theme?.ProtocolModelPath;
            GameLogger.Warning(
                $"Cannot load advisor model '{path}'. Using portrait artwork. {exception.Message}"
            );
            return null;
        }
    }

    /// <summary>
    /// Loads a role and samples its starting pose before it reaches the HUD.
    /// </summary>
    /// <param name="theme">The active faction's advisor settings.</param>
    /// <param name="droid">Whether to prepare the alert role.</param>
    /// <param name="cache">The active pack's shared model cache.</param>
    /// <param name="assets">The source of portrait dimensions and preview art.</param>
    /// <param name="parent">The view that owns the hidden model instance.</param>
    /// <param name="cancellationToken">Cancels a departing strategy presentation.</param>
    /// <returns>The prepared model, or null if the role uses image sequences.</returns>
    internal static async Task<StrategyAdvisorModel> LoadAsync(
        StrategyAdvisorTheme theme,
        bool droid,
        ContentModelCache cache,
        ContentAssets assets,
        Transform parent,
        CancellationToken cancellationToken
    )
    {
        string path = droid ? theme?.DroidModelPath : theme?.ProtocolModelPath;
        if (string.IsNullOrWhiteSpace(path))
            return null;

        cancellationToken.ThrowIfCancellationRequested();
        string idle = droid ? theme.DroidIdleAnimation : theme.ProtocolIdleAnimation;
        string previewPath = theme.GetFramePath(idle, 0, droid);
        Texture2D preview = assets.GetTexture(previewPath);
        if (preview == null)
            throw new InvalidDataException($"Missing advisor preview '{previewPath}'.");

        ContentModelInstance model = await cache.InstantiateAsync(path, parent, cancellationToken);
        StrategyAdvisorModel result = null;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            result = new StrategyAdvisorModel(
                model,
                preview.width,
                preview.height,
                theme.GetModelClip(idle, droid)
            );
            result.ShowIdle();
            return result;
        }
        catch
        {
            if (result == null)
                model.Dispose();
            else
                result.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Returns to the first idle pose without restarting an existing transition.
    /// </summary>
    internal void ShowIdle()
    {
        if (clip == null || clip.name != idleClip || time != 0f)
            Begin(idleClip);
        Sample(0f, 0f);
    }

    /// <summary>
    /// Completes a return to idle and restores a discarded render target on demand.
    /// </summary>
    /// <param name="delta">Elapsed unscaled presentation time.</param>
    internal void Settle(float delta)
    {
        if (!disposed && (delta > 0f || !target.IsCreated()))
            Sample(time, delta);
    }

    /// <summary>
    /// Checks clip availability without disturbing the pose or starting a transition.
    /// </summary>
    /// <param name="name">The embedded clip name.</param>
    /// <returns>Whether the current role can play this cue.</returns>
    internal bool HasClip(string name) =>
        !disposed
        && name != null
        && clips.TryGetValue(name, out AnimationClip value)
        && value != null;

    /// <summary>
    /// Starts a clip, keeping the outgoing mechanical pose for the transition.
    /// </summary>
    /// <param name="name">The animation to sample.</param>
    internal void Begin(string name)
    {
        if (!clips.TryGetValue(name, out AnimationClip next))
            throw new InvalidDataException($"Advisor clip '{name}' was not found.");
        if (clip != null)
        {
            for (int i = 0; i < joints.Length; ++i)
            {
                Transform joint = joints[i];
                previous[i] = new Pose(joint.localPosition, joint.localRotation);
                previousScale[i] = joint.localScale;
            }
            blendRemaining = _blendSeconds;
        }
        clip = next;
        time = 0;
        dirty = true;
    }

    /// <summary>
    /// Draws a changed sample and reuses the output for stationary or held poses.
    /// </summary>
    /// <param name="seconds">Unscaled time within the current clip.</param>
    /// <param name="delta">Elapsed presentation time available for blending.</param>
    internal void Sample(float seconds, float delta)
    {
        if (clip == null || disposed)
            return;
        float sample = Mathf.Clamp(seconds, 0f, clip.length);
        if (!dirty && sample == time && blendRemaining <= 0 && target.IsCreated())
            return;

        dirty = false;
        time = sample;
        clip.SampleAnimation(player.gameObject, time);
        blendRemaining = Mathf.Max(0, blendRemaining - delta);
        float blend = Mathf.SmoothStep(1f, 0f, blendRemaining / _blendSeconds);
        // A hidden UI canvas can have a zero scale. Use the model's direct links
        // to build the palette without inverting any parent canvas transforms.
        for (int i = 0; i < joints.Length; ++i)
        {
            Transform joint = joints[i];
            if (blendRemaining > 0)
            {
                joint.SetLocalPositionAndRotation(
                    Vector3.Lerp(previous[i].position, joint.localPosition, blend),
                    Quaternion.Slerp(previous[i].rotation, joint.localRotation, blend)
                );
                joint.localScale = Vector3.Lerp(previousScale[i], joint.localScale, blend);
            }
            transforms[i] =
                Matrix4x4.TRS(joint.localPosition, joint.localRotation, joint.localScale)
                * inverseBind[i];
        }
        Vector3 pulse = indicator.localPosition;
        material.SetVector(_signals, new Vector4(-pulse.x, pulse.y, pulse.z, 0));
        material.SetMatrixArray(_links, transforms);
        if (!target.IsCreated() && !target.Create())
            throw new InvalidOperationException("Could not create the advisor render target.");
        Graphics.ExecuteCommandBuffer(commands);
    }

    /// <summary>
    /// Releases the instance, drawing commands and GPU resources owned by the view.
    /// </summary>
    public void Dispose()
    {
        if (disposed)
            return;
        disposed = true;
        commands.Dispose();
        target.Release();
        Release(target);
        Release(material);
        instance.Dispose();
    }

    /// <summary>
    /// Destroys a private GPU resource in the player or the editor.
    /// </summary>
    /// <param name="resource">The resource to destroy.</param>
    private static void Release(UnityEngine.Object resource)
    {
        if (Application.isPlaying)
            UnityEngine.Object.Destroy(resource);
        else
            UnityEngine.Object.DestroyImmediate(resource);
    }
}
