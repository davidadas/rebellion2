using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using UnityEngine;
using UnityEngine.UI;

public sealed partial class ContentEditorFormView
{
    private const string _windowArtwork = "Application/Strategy/UI/Windows/ui_strategyview_";
    private const string _shellArtwork = "Application/Strategy/UI/Shell/ui_strategyview_";

    private sealed class BuiltInButton
    {
        public string Window { get; }
        public string Control { get; }
        public string Caption { get; }
        public string Normal { get; }
        public string Pressed { get; }
        public string Disabled { get; }

        /// <summary>
        /// Describes the installed artwork used by a button in a gameplay window.
        /// </summary>
        /// <param name="window">The gameplay prefab name.</param>
        /// <param name="control">The image name within the prefab.</param>
        /// <param name="caption">The inspector option label.</param>
        /// <param name="normal">The released-state image address.</param>
        /// <param name="pressed">The optional pressed-state image address.</param>
        /// <param name="disabled">The optional disabled-state image address.</param>
        public BuiltInButton(
            string window,
            string control,
            string caption,
            string normal,
            string pressed,
            string disabled
        )
        {
            Window = window;
            Control = control;
            Caption = caption;
            Normal = normal;
            Pressed = pressed;
            Disabled = disabled;
        }
    }

    private sealed class ButtonArtworkControl
    {
        public BuiltInButton Button { get; }
        public RawImage[] Images { get; }
        public ContentPackEditorField[] Fields { get; }
        public ContentPackEditorField[] Element { get; }
        public ContentPackEditorField[] Region { get; }

        /// <summary>
        /// Connects one built-in button to the current preview and inspector.
        /// </summary>
        /// <param name="button">The button's installed artwork.</param>
        /// <param name="images">The images in the authored preview.</param>
        /// <param name="fields">The shared artwork fields.</param>
        /// <param name="element">The complete inspector item, including any placement fields.</param>
        /// <param name="region">The optional editable control rectangle.</param>
        public ButtonArtworkControl(
            BuiltInButton button,
            RawImage[] images,
            ContentPackEditorField[] fields,
            ContentPackEditorField[] element,
            ContentPackEditorField[] region
        )
        {
            Button = button;
            Images = images;
            Fields = fields;
            Element = element;
            Region = region;
        }
    }

    private static readonly BuiltInButton[] _builtInButtons =
    {
        new(
            "ConstructionWindow",
            "CloseButtonImage",
            "Close",
            _shellArtwork + "window_close_button",
            _shellArtwork + "window_close_button_pressed",
            null
        ),
        new(
            "ConstructionWindow",
            "IncrementButtonImage",
            "Increase quantity",
            _windowArtwork + "construction_increment_button",
            _windowArtwork + "construction_increment_button_pressed",
            null
        ),
        new(
            "ConstructionWindow",
            "DecrementButtonImage",
            "Decrease quantity",
            _windowArtwork + "construction_decrement_button",
            _windowArtwork + "construction_decrement_button_pressed",
            null
        ),
        new(
            "ConstructionWindow",
            "DropdownButtonImage",
            "Open item list",
            _windowArtwork + "construction_open_button",
            _windowArtwork + "construction_open_button_pressed",
            null
        ),
        new(
            "ConstructionWindow",
            "InfoButtonImage",
            "Info",
            _windowArtwork + "construction_info_button",
            _windowArtwork + "construction_info_button_pressed",
            null
        ),
        new(
            "ConstructionWindow",
            "OkButtonImage",
            "OK",
            _windowArtwork + "construction_ok_button",
            _windowArtwork + "construction_ok_button_pressed",
            _windowArtwork + "construction_ok_button_disabled"
        ),
        new(
            "ConstructionWindow",
            "CancelButtonImage",
            "Cancel",
            _windowArtwork + "construction_cancel_button",
            _windowArtwork + "construction_cancel_button_pressed",
            null
        ),
        new(
            "MissionCreateWindow",
            "CloseButtonImage",
            "Close",
            _shellArtwork + "window_close_button",
            _shellArtwork + "window_close_button_pressed",
            null
        ),
        new(
            "MissionCreateWindow",
            "DropdownButtonImage",
            "Open mission list",
            _windowArtwork + "construction_open_button",
            _windowArtwork + "construction_open_button_pressed",
            null
        ),
        new(
            "MissionCreateWindow",
            "InfoButtonImage",
            "Info",
            _windowArtwork + "construction_info_button",
            _windowArtwork + "construction_info_button_pressed",
            null
        ),
        new(
            "MissionCreateWindow",
            "OkButtonImage",
            "OK",
            _windowArtwork + "construction_ok_button",
            _windowArtwork + "construction_ok_button_pressed",
            _windowArtwork + "construction_ok_button_disabled"
        ),
        new(
            "MissionCreateWindow",
            "CancelButtonImage",
            "Cancel",
            _windowArtwork + "construction_cancel_button",
            _windowArtwork + "construction_cancel_button_pressed",
            null
        ),
        new(
            "MissionCreateWindow",
            "MoveLeftButtonImage",
            "Move left",
            _windowArtwork + "missioncreate_move_left_button",
            _windowArtwork + "missioncreate_move_left_button_pressed",
            null
        ),
        new(
            "MissionCreateWindow",
            "MoveRightButtonImage",
            "Move right",
            _windowArtwork + "missioncreate_move_right_button",
            _windowArtwork + "missioncreate_move_right_button_pressed",
            null
        ),
        new(
            "MessagesWindow",
            "DetailNextButtonImage",
            "Next",
            _windowArtwork + "messages_window_next_button_up",
            _windowArtwork + "messages_window_next_button_pressed",
            _windowArtwork + "messages_window_next_button_disabled"
        ),
        new(
            "MessagesWindow",
            "DetailPreviousButtonImage",
            "Previous",
            _windowArtwork + "messages_window_previous_button_up",
            _windowArtwork + "messages_window_previous_button_pressed",
            _windowArtwork + "messages_window_previous_button_disabled"
        ),
        new(
            "MessagesWindow",
            "MissionContinueButton",
            "Continue mission",
            _windowArtwork + "messages_window_mission_continue_button_up",
            _windowArtwork + "messages_window_mission_continue_button_pressed",
            null
        ),
        new(
            "MessagesWindow",
            "MissionAbortButton",
            "Abort mission",
            _windowArtwork + "messages_window_mission_abort_button_up",
            _windowArtwork + "messages_window_mission_abort_button_pressed",
            null
        ),
        new(
            "EncyclopediaDetailWindow",
            "DetailPreviousButtonImage",
            "Previous",
            _windowArtwork + "encyclopedia_window_previous_button_up",
            null,
            _windowArtwork + "encyclopedia_window_previous_button_disabled"
        ),
        new(
            "EncyclopediaDetailWindow",
            "DetailNextButtonImage",
            "Next",
            _windowArtwork + "encyclopedia_window_next_button_up",
            null,
            _windowArtwork + "encyclopedia_window_next_button_disabled"
        ),
        new(
            "AdvisorReportWindow",
            "CloseButtonImage",
            "Close",
            _windowArtwork + "status_close_button",
            _windowArtwork + "status_close_button_pressed",
            null
        ),
        new(
            "SectorPreview",
            "CloseButtonImage",
            "Close",
            _shellArtwork + "window_close_button",
            _shellArtwork + "window_close_button_pressed",
            null
        ),
        new(
            "StatusWindow",
            "ManufacturingSourceButtonImage",
            "Producer link",
            _windowArtwork + "open_location_button",
            _windowArtwork + "open_location_button_pressed",
            null
        ),
        new(
            "FacilityWindow",
            "DestinationLinkImage",
            "Destination link",
            _windowArtwork + "open_location_button",
            _windowArtwork + "open_location_button_pressed",
            null
        ),
        new(
            "ConfirmDialogWindow",
            "ConfirmButtonImage",
            "OK",
            _windowArtwork + "confirm_ok_button",
            _windowArtwork + "confirm_ok_button_pressed",
            null
        ),
        new(
            "ConfirmDialogWindow",
            "CancelButtonImage",
            "Cancel",
            _windowArtwork + "confirm_cancel_button",
            _windowArtwork + "confirm_cancel_button_pressed",
            null
        ),
    };

    private readonly List<ButtonArtworkControl> buttonArtworkControls = new();

    /// <summary>
    /// Joins the shared button states to the existing layout or artwork element.
    /// </summary>
    /// <param name="category">The interface currently being edited.</param>
    private void PrepareBuiltInButtonArtwork(string category)
    {
        buttonArtworkControls.Clear();
        var manifest = GetInterfaceLayerManifest();
        if (manifest == null)
            return;
        IEnumerable<string> windows = artworkWindowPreview.GetWindowNames(category);
        if (category == ContentEditorContentSections.PlanetSectorCategory)
            windows = new[] { "SectorPreview" };
        if (category == ContentEditorArtworkWindowPreview.ConfirmationCategory)
            windows = windows.Where(name => name == interfaceWindowName);
        var list =
            manifest.Element.Element(nameof(ContentPackDefinition.ButtonArtwork))
            ?? new XElement(nameof(ContentPackDefinition.ButtonArtwork));
        foreach (
            var buttons in _builtInButtons
                .Where(button => windows.Contains(button.Window))
                .GroupBy(button => button.Window)
        )
        {
            Transform window =
                buttons.Key == "SectorPreview"
                    ? artworkSectorPreview.transform
                    : artworkWindowPreview.transform.Find(buttons.Key);
            if (window == null)
                continue;
            var imagesByName = window
                .GetComponentsInChildren<RawImage>(true)
                .Where(image =>
                    !ContentEditorArtworkWindowPreview.IsListDetail(image.transform, window)
                )
                .ToLookup(image => image.name);
            foreach (BuiltInButton button in buttons)
                PrepareButtonArtwork(
                    button,
                    imagesByName[button.Control].ToArray(),
                    manifest,
                    list
                );
        }
    }

    /// <summary>
    /// Uses the existing inspector element when the button already has placement fields.
    /// </summary>
    /// <param name="button">The button to expose.</param>
    /// <param name="images">The artwork in the authored window.</param>
    /// <param name="manifest">The working pack manifest.</param>
    /// <param name="list">The shared image overrides.</param>
    private void PrepareButtonArtwork(
        BuiltInButton button,
        RawImage[] images,
        ContentPackEditorRecord manifest,
        XElement list
    )
    {
        if (images.Length == 0)
            return;
        var region = interfaceRegions.FirstOrDefault(item =>
            images.Any(image => item.Artwork == image || item.Control == image.rectTransform)
        );
        var shared = interfaceSharedControls.FirstOrDefault(item =>
            images.Contains(item.Image as RawImage)
        );
        ContentPackEditorField[] artwork = new[]
        {
            (Address: button.Normal, Label: "Normal image"),
            (Address: button.Pressed, Label: "Pressed image"),
            (Address: button.Disabled, Label: "Disabled image"),
        }
            .Where(state => state.Address != null)
            .Select(state => CreateButtonArtworkField(manifest, list, state.Address, state.Label))
            .ToArray();
        var positioning = region.Fields ?? shared?.Fields;
        int index =
            positioning == null
                ? -1
                : Array.FindIndex(
                    interfaceElements,
                    fields => fields.Any(candidate => SameField(candidate, positioning[0]))
                );
        var element = index < 0 ? artwork : interfaceElements[index].Concat(artwork).ToArray();
        if (index >= 0)
            interfaceElements[index] = element;
        else
            interfaceElements = interfaceElements.Append(element).ToArray();
        buttonArtworkControls.Add(new(button, images, artwork, element, region.Fields));
    }

    /// <summary>
    /// Creates one image field with its installed asset as the default.
    /// </summary>
    /// <param name="manifest">The working pack manifest.</param>
    /// <param name="list">The shared image overrides.</param>
    /// <param name="address">The built-in address used as the override key.</param>
    /// <param name="caption">The state shown in the picker.</param>
    /// <returns>The editable image field for this state.</returns>
    private static ContentPackEditorField CreateButtonArtworkField(
        ContentPackEditorRecord manifest,
        XElement list,
        string address,
        string caption
    )
    {
        string kind = nameof(ButtonArtworkOverride);
        string key = nameof(ButtonArtworkOverride.ID);
        XElement entry =
            list.Elements(kind).FirstOrDefault(item => (string)item.Element(key) == address)
            ?? new XElement(kind, new XElement(key, address));
        return ContentPackEditorField.CreateOptional(
            manifest,
            entry,
            nameof(ButtonArtworkOverride.ImagePath),
            typeof(string),
            caption,
            attachOwner: () =>
            {
                if (list.Parent == null)
                    manifest.Element.Add(list);
                if (entry.Parent == null)
                    list.Add(entry);
            },
            containerTypeOverride: typeof(ButtonArtworkOverride)
        );
    }

    /// <summary>
    /// Gets the built-in address for a shared button state.
    /// </summary>
    /// <param name="field">The state being displayed.</param>
    /// <returns>The installed image address, or null for other fields.</returns>
    private static string GetButtonArtworkAddress(ContentPackEditorField field) =>
        field.Container?.Name == nameof(ButtonArtworkOverride)
            ? (string)field.Container.Element(nameof(ButtonArtworkOverride.ID))
            : null;

    /// <summary>
    /// Finds the panel that displays the selected button.
    /// </summary>
    /// <param name="button">The selected button.</param>
    /// <param name="panel">The panel otherwise selected by the inspector.</param>
    /// <returns>The panel displaying the button, when available.</returns>
    private string GetBuiltInButtonPanel(BuiltInButton button, string panel)
    {
        if (button.Control is "MissionContinueButton" or "MissionAbortButton")
            return ContentEditorArtworkWindowPreview.MissionResponsePanelName;
        if (
            ContentEditorArtworkWindowPreview.GetPreviewWindowName(panel) == button.Window
            && panel != ContentEditorArtworkWindowPreview.MessagesIndexPanelName
        )
            return panel;
        return GetInterfacePanels().FirstOrDefault(candidate => candidate == button.Window)
            ?? panel;
    }

    /// <summary>
    /// Applies the selected state and binds the actual preview button to its existing inspector.
    /// </summary>
    private void BindBuiltInButtonArtwork()
    {
        foreach (ButtonArtworkControl control in buttonArtworkControls)
        {
            if (!control.Images.Any(image => image.gameObject.activeInHierarchy))
                continue;
            var normalField = control.Fields[0];
            var pressedField = control.Fields.FirstOrDefault(field =>
                GetButtonArtworkAddress(field) == control.Button.Pressed
            );
            var disabledField = control.Fields.FirstOrDefault(field =>
                GetButtonArtworkAddress(field) == control.Button.Disabled
            );
            bool disabled =
                interfacePreviewState == (int)ContentEditorArtworkPreviewState.Disabled
                && disabledField != null;
            var current = disabled ? disabledField : normalField;
            Texture2D normal =
                ResolveArtworkTexture(current)
                ?? assets.GetTexture(GetButtonArtworkAddress(current));
            Texture2D pressed =
                disabled || pressedField == null
                    ? null
                    : ResolveArtworkTexture(pressedField)
                        ?? assets.GetTexture(control.Button.Pressed);
            foreach (
                RawImage image in control.Images.Where(image => image.gameObject.activeInHierarchy)
            )
            {
                image.texture = normal ?? image.texture;
                if (image.TryGetComponent(out RawImagePressVisual visual))
                    visual.SetTextures(
                        image.texture,
                        pressed ?? (disabled ? null : visual.PressedTexture)
                    );
                var placement = GetInterfaceSharedControl(control.Element)?.Placement;
                artworkWindowPreview.BindArtwork(
                    image,
                    current,
                    pressedField,
                    assets,
                    pressed,
                    placement == null ? null : new[] { placement }
                );
                if (control.Region is { } region)
                {
                    image
                        .GetComponent<ContentEditorArtworkEditTarget>()
                        .BindControlPlacement(
                            new ContentEditorArtworkPlacement(region[0], region[1]),
                            OpenWindowArtwork,
                            new ContentEditorArtworkPlacement(region[2], region[3])
                        );
                }
            }
        }
    }
}
