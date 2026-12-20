using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Rebellion.Content;
using Rebellion.Game.Combat;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;
using Rebellion.UI;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using ShadowCastingMode = global::UnityEngine.Rendering.ShadowCastingMode;

namespace Rebellion.Tactical.Rendering
{
    public sealed partial class TacticalCombatRenderer
        : MonoBehaviour,
            ITacticalCombatArrivalPresentation
    {
        private const int _opposingFighterColor = 4;

        /// <summary>
        /// Checks whether the files needed to draw the encounter are installed.
        /// </summary>
        /// <param name="participants">The units admitted by the pending encounter.</param>
        /// <param name="models">Provides scene names for fighters with model and sprite detail levels.</param>
        /// <param name="assets">The currently installed pack and mod assets.</param>
        /// <returns>The first participant with missing artwork and its address, if authored.</returns>
        internal static (BaseSceneNode Participant, string Path)? FindMissingParticipantArtwork(
            IEnumerable<BaseSceneNode> participants,
            ContentModelCache models,
            ContentAssets assets
        )
        {
            HashSet<string> checkedModels = new(StringComparer.Ordinal);
            HashSet<string> checkedTextures = new(StringComparer.Ordinal);
            Dictionary<string, (IReadOnlyList<string> Names, int? DefaultIndex)?> modelScenes = new(
                StringComparer.Ordinal
            );
            foreach (BaseSceneNode participant in participants)
            {
                ShipModel model = GetShipModel(participant);
                string path = model?.ModelPath;
                try
                {
                    if (participant is CapitalShip { CanDestroyPlanets: true } station)
                    {
                        path = GetStationImagePath(
                            model,
                            station.ManufacturingStatus != ManufacturingStatus.Complete
                        );
                        if (checkedTextures.Add(path) && !assets.HasTextureFile(path))
                            return (participant, path);
                        continue;
                    }

                    bool hasModel = !string.IsNullOrWhiteSpace(path);
                    if (
                        hasModel
                        && checkedModels.Add(path)
                        && assets.ResolveFile(path, ".glb") == null
                    )
                        return (participant, path);

                    if (model?.LevelOfDetails is not { Count: > 0 })
                    {
                        if (!hasModel)
                            return (participant, null);
                        continue;
                    }

                    bool fighter = participant is Starfighter;
                    IReadOnlyList<string> names = null;
                    int? defaultScene = null;
                    if (hasModel)
                    {
                        if (!modelScenes.TryGetValue(path, out var metadata))
                        {
                            metadata = models.ReadSceneMetadata(path);
                            modelScenes.Add(path, metadata);
                        }
                        // Report unreadable models through the import and recovery path on click.
                        if (metadata is not { } scenes)
                            continue;
                        (names, defaultScene) = scenes;
                    }

                    foreach (
                        var detail in ShipModelArtwork.SelectDetails(
                            model,
                            fighter,
                            names,
                            defaultScene
                        )
                    )
                    {
                        if (detail.SceneIndex.HasValue)
                            continue;
                        if (detail.Sprites == null)
                            return (participant, null);
                        foreach (string sprite in detail.Sprites.Take(_opposingFighterColor + 1))
                        {
                            path = sprite;
                            if (checkedTextures.Add(path) && !assets.HasTextureFile(path))
                                return (participant, path);
                        }
                    }
                }
                catch (Exception exception)
                    when (exception
                            is ArgumentException
                                or IOException
                                or InvalidDataException
                                or UnauthorizedAccessException
                    )
                {
                    return (participant, path);
                }
            }
            return null;
        }

        /// <summary>
        /// Loads and validates each participant's artwork before the player commits to manual combat.
        /// </summary>
        /// <param name="participants">The units admitted by the pending encounter.</param>
        /// <param name="models">The shared cache used by the combat renderer.</param>
        /// <param name="assets">The installed pack and mod assets.</param>
        /// <param name="cancellationToken">Cancels entry when the strategy screen closes.</param>
        /// <returns>The preparation of the required artwork.</returns>
        internal static Task PreloadParticipantArtworkAsync(
            IEnumerable<BaseSceneNode> participants,
            ContentModelCache models,
            ContentAssets assets,
            CancellationToken cancellationToken
        )
        {
            HashSet<(string Path, int Scene)> checkedScenes = new();
            HashSet<string> checkedTextures = new(StringComparer.Ordinal);
            return Task.WhenAll(participants.Select(LoadArtworkAsync));

            async Task LoadArtworkAsync(BaseSceneNode participant)
            {
                cancellationToken.ThrowIfCancellationRequested();
                ShipModel model = GetShipModel(participant);
                string path = model?.ModelPath;
                try
                {
                    if (participant is CapitalShip { CanDestroyPlanets: true } station)
                    {
                        path = GetStationImagePath(
                            model,
                            station.ManufacturingStatus != ManufacturingStatus.Complete
                        );
                        CheckTexture(path);
                        return;
                    }

                    var details = await ShipModelArtwork.ResolveAsync(
                        model,
                        models,
                        participant is Starfighter,
                        cancellationToken
                    );
                    foreach (var detail in details)
                    {
                        if (detail.SceneIndex is int scene)
                        {
                            path = model.ModelPath;
                            if (
                                checkedScenes.Add((path, scene))
                                && !await models.PreloadSceneAsync(path, scene, cancellationToken)
                            )
                                throw new InvalidDataException(
                                    $"Scene {scene} has no mesh geometry."
                                );
                            continue;
                        }

                        if (detail.Sprites == null)
                            throw new InvalidDataException("The unit has no tactical artwork.");
                        foreach (string sprite in detail.Sprites.Take(_opposingFighterColor + 1))
                        {
                            path = sprite;
                            CheckTexture(path);
                        }
                    }
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    throw new ParticipantArtworkLoadException(participant, path, exception);
                }
            }

            void CheckTexture(string path)
            {
                if (checkedTextures.Add(path) && assets.GetTexture(path) == null)
                    throw new InvalidDataException("The image is missing or unreadable.");
            }
        }

        /// <summary>
        /// Gets the authored artwork for a tactical ship or squadron.
        /// </summary>
        /// <param name="unit">The campaign participant.</param>
        /// <returns>The artwork associated with that participant.</returns>
        private static ShipModel GetShipModel(BaseSceneNode unit) =>
            unit switch
            {
                CapitalShip ship => ship.Model,
                Starfighter fighter => fighter.Model,
                _ => null,
            };

        /// <summary>
        /// Gets the image used by the battle station at its current construction stage.
        /// </summary>
        /// <param name="model">The station's authored artwork.</param>
        /// <param name="underConstruction">Whether the station is unfinished.</param>
        /// <returns>The image address for that stage.</returns>
        private static string GetStationImagePath(ShipModel model, bool underConstruction) =>
            underConstruction ? model?.ConstructionBillboardImagePath : model?.BillboardImagePath;

        /// <summary>
        /// Draws the battle world's authored image at its scenery position.
        /// </summary>
        /// <param name="session">The deployed encounter.</param>
        /// <param name="planetImagePath">The planet's battle image address.</param>
        /// <param name="assets">The addressed content source.</param>
        private void PreparePlanet(
            TacticalCombatSession session,
            string planetImagePath,
            ContentAssets assets
        )
        {
            Vector3 position = GetSceneryPosition(session.BattleDepth, 2, 0.1f);
            Texture2D texture;
            try
            {
                texture = assets.GetTexture(planetImagePath);
            }
            catch (Exception exception)
                when (exception is ArgumentException or InvalidDataException)
            {
                Debug.LogWarning(
                    $"Could not load tactical planet image '{planetImagePath}'. {exception.Message}"
                );
                return;
            }

            if (texture == null)
            {
                Debug.LogWarning($"Could not load tactical planet image '{planetImagePath}'.");
                return;
            }

            GameObject planet = CreateBillboard();
            planet.name = "Planet";
            planet.transform.SetParent(_modelRoot, false);
            planet.transform.localPosition = position;
            planet.transform.localScale = Vector3.one * session.BattleDepth;
            Material material = new Material(_fighterShader) { mainTexture = texture };
            _fighterMaterials.Add(texture, material);
            planet.GetComponent<MeshRenderer>().sharedMaterial = material;
            SetLayer(planet.transform, PresentationLayers.TacticalCombat);
            _planet = planet.transform;
        }

        /// <summary>
        /// Places background scenery using the encounter-owned sequence and shared battle seed boundary.
        /// </summary>
        /// <param name="depth">The battle's deployment span.</param>
        /// <param name="horizontal">The horizontal position in multiples of the span.</param>
        /// <param name="spread">The vertical and depth spread in multiples of the span.</param>
        /// <returns>The encounter-local scenery position.</returns>
        private Vector3 GetSceneryPosition(float depth, float horizontal, float spread) =>
            ToUnity(_sceneryRandom.NextPosition(depth, horizontal, spread));

        /// <summary>
        /// Converts the viewport's near-plane half extent into the camera's vertical angle.
        /// </summary>
        private void UpdateFieldOfView()
        {
            float vertical = _field / Mathf.Max(_battleCamera.aspect, 1);
            _battleCamera.fieldOfView = 2 * Mathf.Atan(vertical) * Mathf.Rad2Deg;
        }

        /// <summary>
        /// Loads the artwork authored for each detail level and binds any installed turret models.
        /// </summary>
        /// <param name="visual">The participant's owned presentation.</param>
        /// <param name="models">The battle's shared model cache.</param>
        /// <param name="assets">The addressed content source.</param>
        /// <param name="cancellationToken">The encounter's presentation lifetime.</param>
        /// <returns>Whether the unit has model or sprite artwork.</returns>
        private async Task<bool> TryCreateShipArtworkAsync(
            Visual visual,
            ContentModelCache models,
            ContentAssets assets,
            CancellationToken cancellationToken
        )
        {
            ShipModel model = GetShipModel(visual.Unit.Unit);
            bool fighterArt = visual.Unit.IsFighter;
            var details = await ShipModelArtwork.ResolveAsync(
                model,
                models,
                fighterArt,
                cancellationToken
            );
            if (details[0] is (null, null))
                return false;

            visual.Levels = model.LevelOfDetails;
            visual.ModelDetails = new Transform[details.Length];
            Transform[] modelRoots = new Transform[details.Length];
            if (fighterArt)
                visual.FighterTextures = new Texture2D[details.Length];
            for (int level = 0; level < details.Length; level++)
            {
                var detail = details[level];
                if (detail.SceneIndex is not int sceneIndex)
                {
                    visual.FighterTextures[level] = LoadFighterSprite(
                        visual.Unit,
                        detail.Sprites,
                        assets
                    );
                    visual.Billboard ??= CreateFighterBillboard(visual);
                    continue;
                }

                int existing = -1;
                for (int previous = 0; previous < level; previous++)
                    if (details[previous].SceneIndex == sceneIndex)
                    {
                        existing = previous;
                        break;
                    }
                if (existing >= 0)
                {
                    visual.ModelDetails[level] = visual.ModelDetails[existing];
                    modelRoots[level] = modelRoots[existing];
                    BindTurrets(visual, level, modelRoots[level]);
                    continue;
                }

                GameObject root = new GameObject("Detail " + level);
                root.transform.SetParent(visual.Root.transform, false);
                root.transform.localScale = Vector3.one * model.Scale;
                ContentModelInstance instance;
                try
                {
                    instance = await models.InstantiateAsync(
                        model.ModelPath,
                        root.transform,
                        cancellationToken,
                        sceneIndex
                    );
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    throw new ParticipantArtworkLoadException(
                        visual.Unit.Unit,
                        model.ModelPath,
                        exception
                    );
                }
                _instances.Add(instance);
                if (!_highDetail)
                    LimitNativeDetail(instance);
                _needsHdrTarget |= instance.NeedsHdrTarget;
                if (instance.UsesTransmission)
                    _battleCamera.GetUniversalAdditionalCameraData().requiresColorOption =
                        CameraOverrideOption.On;
                if (!string.IsNullOrWhiteSpace(model.MaterialVariant))
                    for (int index = 0; index < instance.MaterialVariants.Count; index++)
                        if (instance.MaterialVariants[index] == model.MaterialVariant)
                        {
                            instance.ApplyMaterialVariant(index);
                            break;
                        }
                if (!string.IsNullOrWhiteSpace(model.AnimationClip))
                    foreach (Animation player in instance.GetAnimations())
                        if (player[model.AnimationClip] is { } state)
                        {
                            player.clip = state.clip;
                            player.playAutomatically = true;
                            state.wrapMode = WrapMode.Loop;
                            state.speed = 0f;
                            player.Play(model.AnimationClip);
                            visual.ModelAnimations ??= new List<AnimationState>();
                            visual.ModelAnimations.Add(state);
                        }
                visual.ModelDetails[level] = root.transform;
                modelRoots[level] = instance.ModelRoot;
                BindTurrets(visual, level, instance.ModelRoot);
            }
            if (
                details.Length > 1
                && ModelRendererBounds.TryGetBounds(
                    visual.ModelDetails[0] ?? visual.Billboard,
                    out Bounds bounds
                )
            )
            {
                Vector3 size = bounds.size;
                visual.DetailSize = Mathf.Max(size.x, Mathf.Max(size.y, size.z));
            }
            return true;
        }

        /// <summary>
        /// Excludes the highest native LOD while retaining the remaining screen-size transitions.
        /// </summary>
        /// <param name="model">The loaded battle model.</param>
        private static void LimitNativeDetail(ContentModelInstance model)
        {
            foreach (LODGroup group in model.GetDetailGroups())
            {
                LOD[] levels = group.GetLODs();
                if (levels.Length < 2)
                    continue;
                LOD[] reduced = levels[1..];
                HashSet<Renderer> retained = new(reduced.SelectMany(level => level.renderers));
                group.SetLODs(reduced);
                foreach (Renderer renderer in levels[0].renderers)
                    if (!retained.Contains(renderer))
                        renderer.forceRenderingOff = true;
            }
        }

        /// <summary>
        /// Draws the background inside the HDR battle target for transmissive and emissive artwork.
        /// </summary>
        /// <param name="texture">The selected battle starfield, if enabled.</param>
        /// <returns>Whether the battle camera owns the background.</returns>
        public bool TrySetShipBackdrop(Texture2D texture)
        {
            if (!_needsHdrTarget)
                return false;

            _battleCamera.clearFlags = CameraClearFlags.SolidColor;
            _battleCamera.backgroundColor = Color.black;
            if (texture != null)
            {
                _backdropMaterial ??= new Material(_backdrop.material);
                _backdropMaterial.mainTexture = texture;
                _backdrop.material = _backdropMaterial;
                _backdrop.enabled = true;
                _battleCamera.clearFlags = CameraClearFlags.Skybox;
            }
            return true;
        }

        /// <summary>
        /// Resolves a fighter sprite for the friendly group or opposing side.
        /// </summary>
        /// <param name="unit">The fighter whose group determines the image.</param>
        /// <param name="detail">The selected level's sprite choices.</param>
        /// <param name="assets">The addressed content source.</param>
        /// <returns>The fighter sprite.</returns>
        private Texture2D LoadFighterSprite(
            CombatUnit unit,
            IReadOnlyList<string> detail,
            ContentAssets assets
        )
        {
            int color = _opposingFighterColor;
            if (unit.Side == _session.PlayerSide)
            {
                TacticalCombatGroup requested = _session.GetRequestedGroup(unit);
                color = requested?.IsFighterGroup == true ? requested.FighterCategory : 0;
            }
            string path = detail[Math.Min(color, detail.Count - 1)];
            return assets.GetTexture(path)
                ?? throw new InvalidOperationException(
                    $"A fighter sprite is missing for '{unit.TypeID}': {path}"
                );
        }

        /// <summary>
        /// Prepares the billboard shared by a fighter's sprite levels.
        /// </summary>
        /// <param name="visual">The fighter presentation that owns the billboard.</param>
        /// <returns>The billboard transform.</returns>
        private Transform CreateFighterBillboard(Visual visual)
        {
            GameObject billboard = CreateBillboard();
            billboard.name = "Fighter";
            billboard.transform.SetParent(visual.Root.transform, false);
            billboard.transform.localScale = Vector3.one * 0.3f;
            visual.FighterRenderer = billboard.GetComponent<MeshRenderer>();
            visual.FighterRenderer.shadowCastingMode = ShadowCastingMode.Off;
            visual.FighterRenderer.receiveShadows = false;
            return billboard.transform;
        }

        /// <summary>
        /// Creates the station's complete or construction billboard using its shared tactical definition.
        /// </summary>
        /// <param name="visual">The owned station visual.</param>
        /// <param name="assets">The addressed texture source.</param>
        /// <param name="battleDepth">The encounter's deployment span.</param>
        private void CreateStation(Visual visual, ContentAssets assets, float battleDepth)
        {
            string path = GetStationImagePath(
                GetShipModel(visual.Unit.Unit),
                visual.Unit.Status == CombatUnitStatus.UnderConstruction
            );
            visual.StationPosition = GetSceneryPosition(battleDepth, -2, 0.2f);
            if (string.IsNullOrWhiteSpace(path))
            {
                CreatePlaceholderBillboard(visual, battleDepth * 0.1f);
                return;
            }
            Texture2D texture =
                assets.GetTexture(path)
                ?? throw new InvalidOperationException(
                    $"The station image is missing for '{visual.Unit.TypeID}'."
                );
            Material material = new Material(_fighterShader) { mainTexture = texture };
            _fighterMaterials.Add(texture, material);
            GameObject billboard = CreateBillboard();
            billboard.transform.SetParent(visual.Root.transform, false);
            billboard.transform.localScale = Vector3.one * (battleDepth * 0.5f);
            billboard.GetComponent<MeshRenderer>().sharedMaterial = material;
            visual.Billboard = billboard.transform;
        }

        /// <summary>
        /// Uses ship geometry for an on-screen contact when no capital-ship model is authored.
        /// </summary>
        /// <param name="visual">The owned ship visual.</param>
        private void CreateCapitalPlaceholder(Visual visual)
        {
            if (_contactMesh == null)
            {
                _contactMesh = new Mesh
                {
                    name = "Ship contact",
                    vertices = new[]
                    {
                        0.5f * Vector3.forward,
                        0.5f * Vector3.right,
                        0.5f * Vector3.back,
                        0.5f * Vector3.left,
                        0.5f * Vector3.up,
                        0.5f * Vector3.down,
                    },
                    triangles = new[]
                    {
                        4,
                        1,
                        0,
                        4,
                        2,
                        1,
                        4,
                        3,
                        2,
                        4,
                        0,
                        3,
                        5,
                        0,
                        1,
                        5,
                        1,
                        2,
                        5,
                        2,
                        3,
                        5,
                        3,
                        0,
                    },
                };
                _contactMesh.RecalculateBounds();
            }

            GameObject marker = new("Ship contact", typeof(MeshFilter), typeof(MeshRenderer));
            marker.GetComponent<MeshFilter>().sharedMesh = _contactMesh;
            marker.transform.SetParent(visual.Root.transform, false);
            Vector3 dimensions = ToUnity(visual.Unit.HullDimensions);
            if (dimensions.x <= 0 || dimensions.y <= 0 || dimensions.z <= 0)
                dimensions = new Vector3(
                    visual.Unit.CollisionRadius,
                    visual.Unit.HalfHeight * 2,
                    visual.Unit.CollisionRadius * 2
                );
            marker.transform.localScale = dimensions;
            marker.GetComponent<MeshRenderer>().sharedMaterial = GetPlaceholderMaterial();
            visual.ModelDetails = new[] { marker.transform };
        }

        /// <summary>
        /// Presents a visible contact for a fighter or station with no authored artwork.
        /// </summary>
        /// <param name="visual">The contact's owned visual.</param>
        /// <param name="scale">The billboard's width in scene units.</param>
        private void CreatePlaceholderBillboard(Visual visual, float scale)
        {
            GameObject billboard = CreateBillboard();
            billboard.name = "Contact";
            billboard.transform.SetParent(visual.Root.transform, false);
            billboard.transform.localScale = Vector3.one * scale;
            billboard.GetComponent<MeshRenderer>().sharedMaterial = GetPlaceholderMaterial();
            visual.Billboard = billboard.transform;
        }

        /// <summary>
        /// Reuses one unlit material for contacts without artwork.
        /// </summary>
        /// <returns>The screen-owned placeholder material.</returns>
        private Material GetPlaceholderMaterial()
        {
            Texture2D texture = Texture2D.whiteTexture;
            if (!_fighterMaterials.TryGetValue(texture, out Material material))
            {
                material = new Material(_fighterShader) { mainTexture = texture };
                _fighterMaterials.Add(texture, material);
            }
            return material;
        }

        /// <summary>
        /// Creates a render-only billboard from the screen's shared quad geometry.
        /// </summary>
        /// <returns>A billboard with a mesh filter and renderer.</returns>
        private GameObject CreateBillboard()
        {
            _billboardMesh ??= TacticalCombatEffectAnimation.CreateSpriteQuad("Tactical billboard");
            GameObject billboard = new GameObject(
                "Billboard",
                typeof(MeshFilter),
                typeof(MeshRenderer)
            );
            billboard.GetComponent<MeshFilter>().sharedMesh = _billboardMesh;
            return billboard;
        }

        /// <summary>
        /// Reports the participant whose required artwork failed during entry.
        /// </summary>
        internal sealed class ParticipantArtworkLoadException : InvalidOperationException
        {
            internal BaseSceneNode Participant { get; }

            /// <summary>
            /// Associates the failed asset and its diagnostic with the affected unit.
            /// </summary>
            /// <param name="participant">The affected unit.</param>
            /// <param name="path">The asset's content address.</param>
            /// <param name="innerException">The underlying load error.</param>
            internal ParticipantArtworkLoadException(
                BaseSceneNode participant,
                string path,
                Exception innerException
            )
                : base(
                    $"Could not load artwork '{path}' for {participant.GetDisplayName()}.",
                    innerException
                )
            {
                Participant = participant;
            }
        }
    }
}
