using System;
using System.Linq;
using System.Xml.Linq;
using Rebellion.Game.ShipComponents;
using UnityEngine;
using ShipPosition = System.Numerics.Vector3;

public sealed partial class ContentEditorFormView
{
    private bool showBounds = true;

    /// <summary>
    /// Shows the hull or selected part's box and its exact numeric controls.
    /// </summary>
    /// <param name="part">The installed part, or null for the hull.</param>
    /// <param name="y">The top of the controls.</param>
    /// <param name="left">The left edge of the controls.</param>
    /// <param name="width">The available width.</param>
    /// <param name="fieldIndex">The next reusable field slot.</param>
    /// <param name="labelIndex">The next reusable heading slot.</param>
    /// <returns>The position below the bounds controls.</returns>
    private int RenderBounds(
        XElement part,
        int y,
        float left,
        float width,
        ref int fieldIndex,
        ref int labelIndex
    )
    {
        ContentPackEditorRecord ship = selectedRecord;
        XElement element = (part ?? ship.Element).Element(nameof(ShipComponent.Bounds));
        bool component = part != null;
        string heading = component ? "Component bounds" : "Hull bounds";
        modelPreview.ShowBounds(
            showBounds ? ContentEditorContentSections.ReadBounds(element) : null,
            component,
            Submit
        );
        y += PlaceLabel(
            heading,
            labelIndex++,
            left,
            y,
            width,
            true,
            "Drag the gold point to move the box. Red adjusts width, green adjusts height, and blue adjusts length."
        );
        if (element == null)
        {
            PlaceInspectorAction(
                "AddBounds",
                "Add bounds",
                left,
                y,
                ButtonWidth(),
                () =>
                {
                    showBounds = true;
                    Submit(
                        modelPreview.FitBounds(component)
                            ?? new ComponentBounds { Size = ShipPosition.One }
                    );
                }
            );
            return y + 44;
        }

        int buttonWidth = ButtonWidth();
        const int gap = 8;
        int buttonsPerRow = Mathf.Max(1, Mathf.FloorToInt((width + gap) / (buttonWidth + gap)));
        int actions = 0;
        bool available = modelPreview.CanShowBounds(component);
        if (available || !component && _retainedModelLayout.HullActions)
        {
            PlaceAction(
                "ShowBounds",
                showBounds ? "Hide box" : "Show box",
                available,
                () =>
                {
                    showBounds = !showBounds;
                    Refresh(rebind: false);
                }
            );
            PlaceAction(
                "FitBounds",
                "Fit to model",
                available,
                () =>
                {
                    ComponentBounds fitted = modelPreview.FitBounds(component);
                    if (fitted == null)
                    {
                        ReportValidationError(
                            "Choose a model for this part before fitting its bounds."
                        );
                        return;
                    }
                    showBounds = true;
                    Submit(fitted);
                }
            );
        }
        PlaceAction("ClearBounds", "Clear bounds", true, () => Submit(null));
        y += ((actions + buttonsPerRow - 1) / buttonsPerRow) * 40;

        int columns = width >= 290 ? 3 : 1;
        float cellWidth = (width - gap * (columns - 1)) / columns;
        foreach (
            var vector in ContentEditorContentSections
                .BoundsFields(ship, element)
                .GroupBy(field => field.SectionPath[0])
        )
        {
            bool center = vector.Key == nameof(ComponentBounds.Center);
            y += PlaceLabel(
                center ? "Center" : "Dimensions",
                labelIndex++,
                left,
                y,
                width,
                false,
                center
                        ? "Offset from the selected object's origin. X points right, Y points up, and Z points forward."
                    : component
                        ? "The box's full dimensions in model units. X is width, Y is height, and Z is length."
                    : "The box's full dimensions in combat units. X is width, Y is height, and Z is length."
            );
            int rowHeight = 0;
            int axis = 0;
            foreach (ContentPackEditorField field in vector)
            {
                rowHeight = Mathf.Max(
                    rowHeight,
                    PlaceField(
                        field,
                        fieldIndex++,
                        left + axis % columns * (cellWidth + gap),
                        y,
                        cellWidth,
                        labelWidth: 26,
                        height: 44,
                        compact: true
                    )
                );
                if (axis % columns == columns - 1)
                {
                    y += rowHeight;
                    rowHeight = 0;
                }
                axis++;
            }
            y += gap;
        }
        return y;

        int ButtonWidth() => Mathf.FloorToInt(Mathf.Min(120, width));

        void PlaceAction(string name, string caption, bool enabled, Action action)
        {
            PlaceInspectorAction(
                name,
                caption,
                left + actions % buttonsPerRow * (buttonWidth + gap),
                y + actions / buttonsPerRow * 40,
                buttonWidth,
                enabled ? action : null
            );
            actions++;
        }

        void Submit(ComponentBounds bounds) =>
            RequestNavigation(() =>
            {
                if (ship == selectedRecord && (part == null || part == selectedComponent))
                    ShipBoundsSubmitted?.Invoke(ship, part, bounds);
            });
    }
}
