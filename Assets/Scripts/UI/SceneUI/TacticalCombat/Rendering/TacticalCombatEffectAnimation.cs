using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Rebellion.Game.ShipComponents;
using UnityEngine;

namespace Rebellion.Tactical.Rendering
{
    /// <summary>
    /// Prepares the reusable sprite frames or playable model for an authored combat effect.
    /// </summary>
    internal sealed class TacticalCombatEffectAnimation : IDisposable
    {
        private readonly string _modelPath;
        private readonly float _size;
        private ContentModelInstance _model;
        private GameObject _template;

        public Mesh Mesh { get; }
        public Material[] Frames { get; } = Array.Empty<Material>();
        public float? DurationSeconds { get; private set; }
        public bool HasModel => _template != null;
        internal bool IsDrawable => HasModel || Frames.Length != 0;

        /// <summary>
        /// Captures one shared animation's frames and image-anchored quad.
        /// </summary>
        /// <param name="definition">The authored frames and drawing geometry.</param>
        /// <param name="shader">The tactical unlit shader.</param>
        /// <param name="assets">The addressed texture source.</param>
        public TacticalCombatEffectAnimation(
            CombatEffect definition,
            Shader shader,
            ContentAssets assets
        )
        {
            _modelPath = string.IsNullOrWhiteSpace(definition.ModelPath)
                ? null
                : definition.ModelPath;
            _size = definition.Size;
            DurationSeconds = definition.DurationSeconds;
            if (_modelPath != null)
                return;

            if (definition.FramePaths is not { Count: > 0 } framePaths)
                return;

            Texture2D[] textures = new Texture2D[framePaths.Count];
            for (int index = 0; index < textures.Length; index++)
            {
                string path = framePaths[index];
                try
                {
                    textures[index] = assets.GetTexture(path);
                }
                catch (Exception exception)
                    when (exception is ArgumentException or InvalidDataException)
                {
                    Debug.LogWarning(
                        $"Could not load tactical effect frame '{path}'. {exception.Message}"
                    );
                    return;
                }

                if (textures[index] == null)
                {
                    Debug.LogWarning($"Could not load tactical effect frame '{path}'.");
                    return;
                }
            }

            Mesh = CreateSpriteQuad(
                "Tactical effect",
                definition.OriginX,
                definition.OriginY,
                definition.Size
            );
            Frames = new Material[textures.Length];
            try
            {
                for (int index = 0; index < Frames.Length; index++)
                    Frames[index] = new Material(shader) { mainTexture = textures[index] };
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        /// <summary>
        /// Creates the quad used for ship billboards and sprite effects.
        /// </summary>
        /// <param name="name">The mesh name.</param>
        /// <param name="x">The horizontal pivot from the left edge.</param>
        /// <param name="y">The vertical pivot from the bottom edge.</param>
        /// <param name="size">The width and height of the quad.</param>
        /// <returns>The mesh owned by the caller.</returns>
        internal static Mesh CreateSpriteQuad(
            string name,
            float x = 0.5f,
            float y = 0.5f,
            float size = 1
        )
        {
            Mesh mesh = new Mesh
            {
                name = name,
                vertices = new[]
                {
                    new Vector3(-x, -y, 0) * size,
                    new Vector3(1 - x, -y, 0) * size,
                    new Vector3(-x, 1 - y, 0) * size,
                    new Vector3(1 - x, 1 - y, 0) * size,
                },
                uv = new[] { Vector2.zero, Vector2.right, Vector2.up, Vector2.one },
                triangles = new[] { 0, 2, 1, 2, 3, 1 },
            };
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>
        /// Loads one model effect into an inactive template.
        /// </summary>
        /// <param name="models">The shared model cache.</param>
        /// <param name="parent">The battle effect hierarchy.</param>
        /// <param name="cancellationToken">Cancels model preparation.</param>
        /// <param name="layer">The layer seen by the camera displaying the effect.</param>
        /// <returns>The template preparation task.</returns>
        public async Task PrepareModelAsync(
            ContentModelCache models,
            Transform parent,
            CancellationToken cancellationToken,
            int layer = PresentationLayers.TacticalCombat
        )
        {
            if (_modelPath == null)
                return;
            _template = new GameObject("Tactical effect model template");
            _template.transform.SetParent(parent, false);
            _template.SetActive(false);
            _template.transform.localScale = Vector3.one * (_size > 0 ? _size : 1);
            try
            {
                _model = await models.InstantiateAsync(
                    _modelPath,
                    _template.transform,
                    cancellationToken
                );
            }
            catch (Exception exception)
                when (exception
                        is IOException
                            or InvalidDataException
                            or UnauthorizedAccessException
                            or ArgumentException
                            or InvalidOperationException
                            and not ObjectDisposedException
                )
            {
                cancellationToken.ThrowIfCancellationRequested();
                Debug.LogWarning(
                    $"Could not load tactical effect model '{_modelPath}'. {exception.Message}"
                );
                UnityEngine.Object.Destroy(_template);
                _template = null;
                return;
            }
            float longestClip = 0;
            foreach (Transform node in _template.GetComponentsInChildren<Transform>(true))
                node.gameObject.layer = layer;
            foreach (
                UnityEngine.Animation player in _template.GetComponentsInChildren<UnityEngine.Animation>(
                    true
                )
            )
            foreach (AnimationState clip in player)
                longestClip = Mathf.Max(longestClip, clip.length);
            DurationSeconds ??= longestClip > 0 ? longestClip : 1;
        }

        /// <summary>
        /// Creates a playable instance of the prepared model effect.
        /// </summary>
        /// <param name="parent">The effect pose owner.</param>
        /// <param name="loop">Whether the model animation repeats.</param>
        /// <returns>The effect hierarchy owned by the displayed instance.</returns>
        public GameObject InstantiateModel(Transform parent, bool loop)
        {
            GameObject instance = UnityEngine.Object.Instantiate(_template, parent, false);
            instance.SetActive(true);
            foreach (
                UnityEngine.Animation player in instance.GetComponentsInChildren<UnityEngine.Animation>()
            )
            {
                if (loop)
                    player.wrapMode = WrapMode.Loop;
                player.Play();
            }
            return instance;
        }

        /// <summary>
        /// Releases this sequence's shared materials and mesh.
        /// </summary>
        public void Dispose()
        {
            _model?.Dispose();
            UnityEngine.Object.Destroy(_template);
            UnityEngine.Object.Destroy(Mesh);
            foreach (Material frame in Frames)
                UnityEngine.Object.Destroy(frame);
        }
    }
}
