using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Applies a pack's artwork and placement to the authored main-menu controls.
/// </summary>
public sealed class MainMenuArtwork : UIBehaviour
{
    internal const string CreditsPressedAddress =
        "Application/MainMenu/UI/ui_mainmenu_credits_icon_pressed";
    internal const string MultiplayerPressedAddress =
        "Application/MainMenu/UI/ui_mainmenu_multiplayer_icon_pressed";

    [SerializeField]
    private Control[] controls;

    [SerializeField]
    private RectTransform[] launchControls;

    [SerializeField]
    private Image cockpit;

    [SerializeField]
    private Animator cockpitLights;

    [SerializeField]
    private MainMenuLever galaxyLever;

    private readonly List<Graphic> hiddenGraphics = new();
    private MainMenuLayout layout;
    private bool applyLayoutPositions;

    public IReadOnlyList<Control> Controls => controls;

    /// <summary>
    /// Gets the stock pressed sprite for a menu button with a separate pressed image.
    /// </summary>
    /// <param name="id">The menu control identifier.</param>
    /// <returns>The sprite address, or null if the button has no separate sprite.</returns>
    public static string GetDefaultPressedAddress(string id) =>
        id switch
        {
            "CreditsButton" => CreditsPressedAddress,
            "MultiplayerButton" => MultiplayerPressedAddress,
            _ => null,
        };

    /// <summary>
    /// Records the editable targets shared by the game and its preview.
    /// </summary>
    /// <param name="targets">The authored menu controls in drawing order.</param>
    /// <param name="background">The cockpit texture containing the default galaxy artwork.</param>
    /// <param name="lighting">The indicator and light-strip animation on the stock panel.</param>
    /// <param name="selector">The size selector mounted in the stock panel.</param>
    /// <param name="factionButtons">The two launch buttons sharing the viewport.</param>
    public void Configure(
        Control[] targets,
        Image background,
        Animator lighting,
        MainMenuLever selector,
        RectTransform[] factionButtons = null
    )
    {
        controls = targets;
        cockpit = background;
        cockpitLights = lighting;
        galaxyLever = selector;
        launchControls = factionButtons;
    }

    /// <summary>
    /// Installs the authored model overrides before the model rigs begin loading.
    /// </summary>
    /// <param name="value">The pack's layout and artwork overrides.</param>
    /// <param name="applyLayoutPositions">Whether this component owns positions for the viewport.</param>
    public void Prepare(MainMenuLayout value, bool applyLayoutPositions = true)
    {
        layout = value;
        this.applyLayoutPositions = applyLayoutPositions;
        bool stockPanel = string.IsNullOrWhiteSpace(layout?.FindControl("Cockpit")?.ImagePath);
        cockpitLights.gameObject.SetActive(stockPanel);
        galaxyLever.SetVisible(stockPanel);
        galaxyLever.gameObject.SetActive(stockPanel);
        foreach (Control control in controls)
        {
            MainMenuControlLayout entry = layout?.FindControl(control.ID);
            if (control.Model != null && !string.IsNullOrWhiteSpace(entry?.ModelPath))
                control.Model.SetAddress(entry.ModelPath, normalize: true);
            if (control.BakedBacking != null || control.Target == cockpit.rectTransform)
                control.ConfigurePanel(stockPanel, !string.IsNullOrWhiteSpace(entry?.ImagePath));
        }
        ApplyPositions();
    }

    /// <summary>
    /// Clears the cockpit displays for flight without disturbing toggle groups or the levers.
    /// </summary>
    /// <param name="panel">The shared panel containing the faction buttons and menu controls.</param>
    internal void BlankScreens(Transform panel)
    {
        panel.GetComponentsInChildren(true, hiddenGraphics);
        hiddenGraphics.RemoveAll(graphic =>
            !graphic.enabled || graphic.GetComponentInParent<MainMenuLever>(true) != null
        );
        foreach (Graphic graphic in hiddenGraphics)
            graphic.enabled = false;
        foreach (Control control in controls)
            if (control.BakedBacking != null)
                control.SetBlanked(true);
    }

    /// <summary>
    /// Restores the visible controls and each galaxy display's configured artwork.
    /// </summary>
    internal void RestoreScreens()
    {
        foreach (Graphic graphic in hiddenGraphics)
            graphic.enabled = true;
        hiddenGraphics.Clear();
        foreach (Control control in controls)
            if (control.BakedBacking != null)
                control.SetBlanked(false);
    }

    /// <summary>
    /// Holds or resumes the cockpit lighting with the layout editor's playback controls.
    /// </summary>
    /// <param name="playing">Whether the light tracks should advance.</param>
    public void SetLightingPlayback(bool playing)
    {
        cockpitLights.speed = playing ? 1f : 0f;
    }

    /// <summary>
    /// Applies the configured images after the authored content has been loaded.
    /// </summary>
    /// <param name="assets">The active pack's content source.</param>
    public void ApplyImages(IContentAssetSource assets)
    {
        Texture2D cockpitTexture = cockpit.sprite.texture;
        foreach (Control control in controls)
        {
            MainMenuControlLayout entry = layout?.FindControl(control.ID);
            string path = entry?.ImagePath;
            if (control.BakedBacking != null)
            {
                RawImage graphic = (RawImage)control.Graphic;
                graphic.texture = cockpitTexture;
                if (!string.IsNullOrWhiteSpace(path))
                {
                    graphic.texture = ContentBindings.RequireTexture(assets, path);
                    graphic.uvRect = new Rect(0f, 0f, 1f, 1f);
                }
            }
            else if (!string.IsNullOrWhiteSpace(path))
            {
                if (control.Graphic is Image image)
                    image.sprite = ContentBindings.RequireSprite(assets, path);
                else if (control.Graphic is RawImage rawImage && control.Model == null)
                    rawImage.texture = ContentBindings.RequireTexture(assets, path);
            }
            else if (
                control.ID == "Starfield"
                && control.Graphic is RawImage { texture: Texture2D sky }
            )
            {
                // Preserve the small star cores when the cockpit scales between resolutions.
                sky.filterMode = FilterMode.Bilinear;
            }
            if (control.Selection != null && !string.IsNullOrWhiteSpace(entry?.SelectionImagePath))
                control.Selection.sprite = ContentBindings.RequireSprite(
                    assets,
                    entry.SelectionImagePath
                );
            if (
                GetDefaultPressedAddress(control.ID) is string defaultPressed
                && control.Target.TryGetComponent(out Button button)
            )
            {
                SpriteState state = button.spriteState;
                state.pressedSprite = string.IsNullOrWhiteSpace(entry?.PressedImagePath)
                    ? assets.GetSprite(defaultPressed)
                    : ContentBindings.RequireSprite(assets, entry.PressedImagePath);
                button.spriteState = state;
            }
        }
    }

    /// <summary>
    /// Recomputes the reference-pixel offsets if the actual menu viewport changes size.
    /// </summary>
    protected override void OnRectTransformDimensionsChange()
    {
        base.OnRectTransformDimensionsChange();
        ApplyPositions();
    }

    /// <summary>
    /// Proportions the layout to the current viewport and moves each corresponding hit area.
    /// </summary>
    private void ApplyPositions()
    {
        if (!applyLayoutPositions || layout == null)
            return;
        Vector2 size = ((RectTransform)transform).rect.size;
        Vector2 scale = new(
            size.x / MainMenuLayout.ReferenceWidth,
            size.y / MainMenuLayout.ReferenceHeight
        );
        foreach (Control control in controls)
        {
            MainMenuControlLayout entry = layout.FindControl(control.ID);
            control.Resize(entry?.Size?.Width * scale.x, entry?.Size?.Height * scale.y);
            if (control.Selection != null)
                UILayout.ApplySize(
                    control.Selection.rectTransform,
                    entry?.SelectionSize?.Width * scale.x,
                    entry?.SelectionSize?.Height * scale.y
                );
            if (entry == null)
                continue;
            control.Move(new Vector2(entry.X * scale.x, -entry.Y * scale.y));
            if (control.Selection != null)
                control.MoveSelection(
                    new Vector2(entry.SelectionX * scale.x, -entry.SelectionY * scale.y)
                );
        }
        if (launchControls != null)
            foreach (RectTransform launch in launchControls)
            {
                MainMenuControlSize bounds = layout.FindControl(launch.name)?.Size;
                UILayout.ApplySize(launch, bounds?.Width * scale.x, bounds?.Height * scale.y);
            }
    }

    /// <summary>
    /// Identifies a drawable menu item and the control that travels with it.
    /// </summary>
    [Serializable]
    public sealed class Control
    {
        [SerializeField]
        private RectTransform target;

        [SerializeField]
        private Graphic graphic;

        [SerializeField]
        private Image selection;

        [SerializeField]
        private Image bakedBacking;

        [SerializeField]
        private RectTransform _lightingOverlay;

        [SerializeField]
        private RectTransform _galaxyGroup;

        [SerializeField]
        private ContentModelBinding model;

        [SerializeField]
        private string caption;

        [SerializeField]
        private string artworkName;

        [SerializeField]
        private string selectionName;

        private Vector2? authoredPosition;
        private Vector2? authoredSelectionPosition;
        private Vector2 positionOffset;
        private bool customCockpit;
        private bool replacesBakedImage;
        private bool blanked;
        private bool resized;

        public string ID => target.name;
        public RectTransform Target => target;
        public Graphic Graphic => graphic;
        public Image Selection => selection;
        public Image BakedBacking => bakedBacking;
        public ContentModelBinding Model => model;
        public string Caption => caption;
        public string ArtworkName => artworkName;
        public string SelectionName => selectionName;
        public bool CanReplaceImage => model == null && graphic is Image or RawImage;
        public bool IsRenderedBackdrop =>
            model == null && graphic is RawImage { texture: RenderTexture };

        /// <summary>
        /// Associates a displayed item with the geometry and model that supply it.
        /// </summary>
        /// <param name="target">The control or layer to move.</param>
        /// <param name="graphic">The image on that control, when replaceable.</param>
        /// <param name="model">The model backing the item, when replaceable.</param>
        /// <param name="caption">The name displayed in the editor.</param>
        /// <param name="artworkName">The display name of the built-in artwork.</param>
        /// <param name="selectionName">The display name of the built-in selection overlay.</param>
        /// <param name="selection">The optional overlay used for this control's selected state.</param>
        /// <param name="bakedBacking">The original galaxy monitor backing, enabled when its art moves.</param>
        /// <param name="lightingOverlay">The panel lighting drawn above the interactive controls.</param>
        /// <param name="galaxyGroup">The interactive layer over the cockpit's galaxy screens.</param>
        public Control(
            RectTransform target,
            Graphic graphic,
            ContentModelBinding model,
            string caption,
            string artworkName,
            string selectionName,
            Image selection,
            Image bakedBacking,
            RectTransform lightingOverlay = null,
            RectTransform galaxyGroup = null
        )
        {
            this.target = target;
            this.graphic = graphic;
            this.model = model;
            this.caption = caption;
            this.artworkName = artworkName;
            this.selectionName = selectionName;
            this.selection = selection;
            this.bakedBacking = bakedBacking;
            _lightingOverlay = lightingOverlay;
            _galaxyGroup = galaxyGroup;
        }

        /// <summary>
        /// Places the item relative to its authored position.
        /// </summary>
        /// <param name="offset">The displacement in the owning canvas coordinates.</param>
        public void Move(Vector2 offset)
        {
            authoredPosition ??= target.anchoredPosition;
            positionOffset = offset;
            target.anchoredPosition = authoredPosition.Value + offset;
            if (_lightingOverlay != null)
                _lightingOverlay.anchoredPosition = target.anchoredPosition;
            AlignGalaxyScreens();
            UpdateBakedVisibility();
        }

        /// <summary>
        /// Places the selection overlay relative to its own authored position.
        /// </summary>
        /// <param name="offset">The displacement in the owning canvas coordinates.</param>
        public void MoveSelection(Vector2 offset)
        {
            RectTransform rect = selection.rectTransform;
            authoredSelectionPosition ??= rect.anchoredPosition;
            rect.anchoredPosition = authoredSelectionPosition.Value + offset;
        }

        /// <summary>
        /// Applies an optional size and exposes the independent artwork when the baked size changes.
        /// </summary>
        /// <param name="width">The optional width in current viewport units.</param>
        /// <param name="height">The optional height in current viewport units.</param>
        public void Resize(float? width, float? height)
        {
            UILayout.ApplySize(target, width, height);
            if (_lightingOverlay != null)
                _lightingOverlay.sizeDelta = target.sizeDelta;
            AlignGalaxyScreens();
            resized = width is > 0 || height is > 0;
            UpdateBakedVisibility();
        }

        /// <summary>
        /// Keeps the galaxy controls over the stock panel's embedded screens.
        /// </summary>
        /// <param name="stockPanel">Whether the cockpit uses the stock panel.</param>
        /// <param name="replaced">Whether the pack supplied its own galaxy image.</param>
        internal void ConfigurePanel(bool stockPanel, bool replaced)
        {
            customCockpit = !stockPanel;
            replacesBakedImage = replaced;
            AlignGalaxyScreens();
            UpdateBakedVisibility();
        }

        /// <summary>
        /// Maps the screen group to the cockpit while keeping its draw order in the controls layer.
        /// </summary>
        private void AlignGalaxyScreens()
        {
            if (_galaxyGroup == null)
                return;

            Vector2 origin = customCockpit ? Vector2.zero : target.offsetMin;
            Vector2 sizeDelta = customCockpit ? Vector2.zero : target.sizeDelta;
            _galaxyGroup.offsetMin = origin + Vector2.Scale(sizeDelta, _galaxyGroup.anchorMin);
            _galaxyGroup.offsetMax = origin + Vector2.Scale(sizeDelta, _galaxyGroup.anchorMax);
        }

        /// <summary>
        /// Keeps the fixed screen covered even if the layout changes during flight.
        /// </summary>
        /// <param name="value">Whether to hide both the embedded and replacement galaxy images.</param>
        internal void SetBlanked(bool value)
        {
            blanked = value;
            UpdateBakedVisibility();
        }

        /// <summary>
        /// Covers the embedded galaxy whenever it is blanked or displayed independently.
        /// </summary>
        private void UpdateBakedVisibility()
        {
            if (bakedBacking == null)
                return;
            bool showArtwork = replacesBakedImage || resized || positionOffset != Vector2.zero;
            bakedBacking.enabled = !customCockpit && (blanked || showArtwork);
            graphic.enabled = !blanked && showArtwork;
        }
    }
}
