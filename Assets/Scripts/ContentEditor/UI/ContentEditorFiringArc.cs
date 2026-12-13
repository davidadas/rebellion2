using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Rebellion.Game.ShipComponents;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Selects and edits the regions displayed on the ship.
/// </summary>
internal sealed class ContentEditorFiringArc : MonoBehaviour
{
    [SerializeField]
    private TMP_Text heading;

    [SerializeField]
    private Button options;

    [SerializeField]
    private TMP_Text optionsLabel;

    [SerializeField]
    private RectTransform details;

    [SerializeField]
    private TMP_Text summary;

    [SerializeField]
    private TMP_Dropdown region;

    [SerializeField]
    private TMP_InputField bearing;

    [SerializeField]
    private TMP_InputField width;

    [SerializeField]
    private TMP_InputField bottom;

    [SerializeField]
    private TMP_InputField top;

    [SerializeField]
    private Button addFire;

    [SerializeField]
    private Button addBlock;

    [SerializeField]
    private Button remove;

    [SerializeField]
    private Button reset;

    [SerializeField]
    private Button fullElevation;

    private IReadOnlyList<FiringArcSector> arcs = Array.Empty<FiringArcSector>();
    private Func<IReadOnlyList<FiringArcSector>, bool> submit;
    private Action<IReadOnlyList<FiringArcSector>, int> preview;
    private int selected;
    private bool authored;
    private bool showOptions;
    private bool submitting;
    private bool showingDraftError;
    internal event Action LayoutChanged;
    internal event Action<Action> NavigationRequested;
    internal bool HasDraft
    {
        get
        {
            if (!isActiveAndEnabled || arcs.Count == 0)
                return false;
            FiringArcSector current = arcs[selected];
            return ReadAngleDraft(current, out string error) != current || error != null;
        }
    }

    /// <summary>
    /// Connects the firing-arc controls to the selected region.
    /// </summary>
    private void Awake()
    {
        options?.onClick.AddListener(() => RequestNavigation(ToggleOptions));
        region?.onValueChanged.AddListener(RequestRegion);
        foreach (TMP_InputField input in AngleInputs())
        {
            if (input == null)
                continue;
            input.onValueChanged.AddListener(_ => PreviewAngles());
            input.onEndEdit.AddListener(_ => Commit());
        }
        addFire?.onClick.AddListener(() => RequestNavigation(() => AddArc(FiringArcMode.Fire)));
        addBlock?.onClick.AddListener(() => RequestNavigation(() => AddArc(FiringArcMode.Blocked)));
        remove?.onClick.AddListener(() => RequestNavigation(RemoveSelected));
        reset?.onClick.AddListener(() => RequestNavigation(RestoreOriginal));
        fullElevation?.onClick.AddListener(() => RequestNavigation(SetFullElevation));
    }

    /// <summary>
    /// Binds the selected gun and the existing undoable edit operation.
    /// </summary>
    /// <param name="mount">The hardpoint being edited.</param>
    /// <param name="newMount">Whether the selected mount has changed.</param>
    /// <param name="apply">The operation that reports whether the form accepted an arc edit.</param>
    /// <param name="show">The action that displays the regions and active selection.</param>
    internal void Bind(
        Hardpoint mount,
        bool newMount,
        Func<IReadOnlyList<FiringArcSector>, bool> apply,
        Action<IReadOnlyList<FiringArcSector>, int> show
    )
    {
        bool preserveDraft = !newMount && !submitting && HasDraft;
        authored = mount.HasCustomFiringArc;
        arcs = mount.FiringArcs is { Count: > 0 }
            ? mount.FiringArcs
            : new[] { mount.CreateStandardFiringArc() };
        submit = apply;
        preview = show;
        selected = newMount ? 0 : Mathf.Clamp(selected, 0, arcs.Count - 1);

        if (region != null)
        {
            List<string> labels = new(arcs.Count);
            for (int index = 0; index < arcs.Count; index++)
            {
                string kind = arcs[index].Mode switch
                {
                    FiringArcMode.Fire => "Firing arc",
                    FiringArcMode.TraverseOnly => "Traverse only",
                    _ => "Blocked arc",
                };
                labels.Add(authored ? $"{index + 1}. {kind}" : "Stock firing arc");
            }
            region.ClearOptions();
            region.AddOptions(labels);
            region.SetValueWithoutNotify(selected);
            region.gameObject.SetActive(arcs.Count > 1);
        }
        if (remove != null)
            remove.gameObject.SetActive(arcs.Count > 1);
        if (reset != null)
            reset.gameObject.SetActive(authored);
        UpdateAngleControls();
        Show(arcs, preserveDraft);
        if (preserveDraft)
            PreviewAngles();
    }

    /// <summary>
    /// Shows or hides the numeric editing controls.
    /// </summary>
    private void ToggleOptions()
    {
        showOptions = !showOptions;
        UpdateAngleControls();
        LayoutChanged?.Invoke();
    }

    /// <summary>
    /// Updates the form height to fit the visible arc controls.
    /// </summary>
    private void UpdateAngleControls()
    {
        if (details != null)
            details.gameObject.SetActive(showOptions);
        if (optionsLabel != null)
            optionsLabel.text = showOptions ? "Hide angles" : "Show angles";
    }

    /// <summary>
    /// Fits the angle inputs and commands to the inspector width.
    /// </summary>
    /// <param name="availableWidth">The width available inside the inspector.</param>
    /// <returns>The height occupied by the firing arc editor.</returns>
    internal int Layout(float availableWidth)
    {
        const int gap = 8;
        const int controlHeight = 34;
        int width = Mathf.Max(1, Mathf.FloorToInt(availableWidth));
        int disclosureWidth =
            Mathf.CeilToInt(
                Mathf.Max(
                    optionsLabel.GetPreferredValues("Show angles").x,
                    optionsLabel.GetPreferredValues("Hide angles").x
                )
            ) + 22;
        bool inline = disclosureWidth + heading.GetPreferredValues().x + gap + 22 <= width;
        int y = 0;
        UILayout.SetSourceRect(
            heading.rectTransform,
            0,
            y,
            inline ? width - disclosureWidth - gap : width,
            controlHeight
        );
        if (!inline)
            y += controlHeight;
        UILayout.SetSourceRect(
            (RectTransform)options.transform,
            inline ? width - disclosureWidth : 0,
            y,
            inline ? disclosureWidth : width,
            controlHeight
        );
        y += controlHeight + gap;
        if (region.gameObject.activeSelf)
        {
            UILayout.SetSourceRect((RectTransform)region.transform, 0, y, width, controlHeight);
            y += controlHeight + gap;
        }

        int summaryHeight = width < 320 ? 44 : 26;
        UILayout.SetSourceRect(summary.rectTransform, 0, y, width, summaryHeight);
        y += summaryHeight + gap;
        if (showOptions)
        {
            const int cellHeight = 55;
            int columns = width >= 208 ? 2 : 1;
            int cellWidth = (width - gap * (columns - 1)) / columns;
            int index = 0;
            foreach (TMP_InputField input in AngleInputs())
            {
                int column = index % columns;
                int row = index / columns;
                UILayout.SetSourceRect(
                    (RectTransform)input.transform.parent,
                    column * (cellWidth + gap),
                    row * (cellHeight + gap),
                    cellWidth,
                    cellHeight
                );
                index++;
            }
            int height = ((index + columns - 1) / columns) * (cellHeight + gap) - gap;
            UILayout.SetSourceRect(details, 0, y, width, height);
            y += height + gap;
        }
        y = PlaceButtons(y, addFire, addBlock);
        y = PlaceButtons(y, remove, reset, fullElevation);
        return y - gap;

        int PlaceButtons(int top, params Button[] actions)
        {
            Button[] visible = actions.Where(button => button.gameObject.activeSelf).ToArray();
            if (visible.Length == 0)
                return top;
            int minimumWidth =
                Mathf.CeilToInt(
                    visible.Max(button =>
                        button.GetComponentInChildren<TMP_Text>().GetPreferredValues().x
                    )
                ) + 22;
            int columns = Mathf.Clamp((width + gap) / (minimumWidth + gap), 1, visible.Length);
            for (int start = 0; start < visible.Length; start += columns)
            {
                int count = Math.Min(columns, visible.Length - start);
                int buttonWidth = (width - gap * (count - 1)) / count;
                for (int column = 0; column < count; column++)
                    UILayout.SetSourceRect(
                        (RectTransform)visible[start + column].transform,
                        column * (buttonWidth + gap),
                        top,
                        buttonWidth,
                        controlHeight
                    );
                top += controlHeight + gap;
            }
            return top;
        }
    }

    /// <summary>
    /// Updates the full coverage during a drag and writes a single edit on release.
    /// </summary>
    /// <param name="coverage">The edited coverage for the selected region.</param>
    /// <param name="complete">Whether to commit the gesture.</param>
    internal void EditFromModel(FiringArcSector coverage, bool complete)
    {
        if (arcs.Count == 0 || submitting)
            return;
        if (complete || coverage == null)
        {
            if (HasDraft)
                PreviewAngles();
            else
                Show(arcs);
        }
        if (coverage != null)
        {
            if (complete)
                RequestNavigation(() => SubmitCoverage(ReplaceSelected(coverage), selected));
            else if (!HasDraft)
                Show(ReplaceSelected(coverage), preserveDraft: true);
            else
                preview?.Invoke(ReplaceSelected(coverage), selected);
        }
    }

    /// <summary>
    /// Copies the arc list with the current region replaced.
    /// </summary>
    /// <param name="coverage">The edited coverage for the selected region.</param>
    /// <returns>The edited list of regions.</returns>
    private List<FiringArcSector> ReplaceSelected(FiringArcSector coverage)
    {
        List<FiringArcSector> edited = new(arcs);
        edited[selected] = coverage;
        return edited;
    }

    /// <summary>
    /// Keeps the current region selected until the new selection is accepted.
    /// </summary>
    /// <param name="index">The region requested by the picker.</param>
    private void RequestRegion(int index)
    {
        region.SetValueWithoutNotify(selected);
        RequestNavigation(() => SelectRegion(index));
    }

    /// <summary>
    /// Resolves pending angles through the inspector navigation flow.
    /// </summary>
    /// <param name="change">The action to run when the draft is accepted or discarded.</param>
    private void RequestNavigation(Action change)
    {
        if (NavigationRequested != null)
            NavigationRequested(change);
        else if (Commit())
            change();
    }

    /// <summary>
    /// Highlights one firing region and updates the controls.
    /// </summary>
    /// <param name="index">The zero-based selection index.</param>
    internal void SelectRegion(int index)
    {
        if ((uint)index >= (uint)arcs.Count)
            return;
        selected = index;
        region?.SetValueWithoutNotify(selected);
        Show(arcs);
    }

    /// <summary>
    /// Applies angle text that is still being edited before saving or changing selection.
    /// </summary>
    /// <returns>Whether the pending arc edit was accepted.</returns>
    internal bool Commit() => ApplyAngleDraft(discardRejected: false);

    /// <summary>
    /// Applies valid angle edits and restores the accepted values of rejected inputs.
    /// </summary>
    internal void DiscardRejectedDraft()
    {
        if (!HasDraft || !ApplyAngleDraft(discardRejected: true))
            return;
        foreach (TMP_InputField input in AngleInputs())
            input?.GetComponent<TextInputHistory>()?.ClearHistory();
    }

    /// <summary>
    /// Applies a combined edit to the selected arc through the existing project operation.
    /// </summary>
    /// <param name="discardRejected">Whether to restore rejected angles and apply the rest.</param>
    /// <returns>Whether the remaining draft was accepted.</returns>
    private bool ApplyAngleDraft(bool discardRejected)
    {
        if (!isActiveAndEnabled || arcs.Count == 0 || submitting)
            return true;
        FiringArcSector current = arcs[selected];
        FiringArcSector edited = ReadAngleDraft(current, out string error);
        if (error != null && !discardRejected)
        {
            if (summary != null)
            {
                summary.text = error;
                showingDraftError = true;
            }
            return false;
        }
        if (edited != current)
            return SubmitCoverage(ReplaceSelected(edited), selected);
        if (
            showingDraftError
            || AngleInputs()
                .Any(input =>
                    input?.isActiveAndEnabled == true
                    && input.text != FormatAngle(GetAngle(current, input))
                )
        )
            Show(arcs);
        return true;
    }

    /// <summary>
    /// Applies coverage and selects the requested region after the document accepts the edit.
    /// </summary>
    /// <param name="coverage">The edited regions, or null for the standard firing arc.</param>
    /// <param name="nextSelection">The region to select after applying the edit.</param>
    /// <returns>Whether the document accepted the edit.</returns>
    private bool SubmitCoverage(IReadOnlyList<FiringArcSector> coverage, int nextSelection)
    {
        if (submitting || submit == null)
            return false;
        submitting = true;
        try
        {
            if (!submit(coverage))
                return false;
            SelectRegion(nextSelection);
            return true;
        }
        finally
        {
            submitting = false;
        }
    }

    /// <summary>
    /// Lists the numeric inputs for the selected region.
    /// </summary>
    /// <returns>The angle input controls.</returns>
    private IEnumerable<TMP_InputField> AngleInputs()
    {
        yield return bearing;
        yield return width;
        yield return bottom;
        yield return top;
    }

    /// <summary>
    /// Updates the preview with the usable values of the current draft.
    /// </summary>
    private void PreviewAngles()
    {
        if (arcs.Count == 0)
            return;
        FiringArcSector current = arcs[selected];
        FiringArcSector edited = ReadAngleDraft(current, out _);
        preview?.Invoke(edited == current ? arcs : ReplaceSelected(edited), selected);
    }

    /// <summary>
    /// Reads the independent angles and validates the two elevation limits together.
    /// </summary>
    /// <param name="current">The accepted region.</param>
    /// <param name="error">The rejected input, if any.</param>
    /// <returns>The region with the valid edits applied.</returns>
    private FiringArcSector ReadAngleDraft(FiringArcSector current, out string error)
    {
        bool validNumbers = true;
        float center = Center(current);
        float nextCenter = Read(bearing, center);
        float sweep = Read(width, current.SweepDegrees, 1, 360);
        float lower = Read(bottom, current.MinElevationDegrees, -90, 90);
        float upper = Read(top, current.MaxElevationDegrees, -90, 90);
        error = validNumbers ? null : "Enter a number for each angle.";
        if (
            lower > upper
            && (lower != current.MinElevationDegrees || upper != current.MaxElevationDegrees)
        )
        {
            lower = current.MinElevationDegrees;
            upper = current.MaxElevationDegrees;
            error ??= "Bottom must be at or below Top.";
        }

        float start =
            nextCenter == center && sweep == current.SweepDegrees
                ? current.StartDegrees
                : Mathf.Repeat(nextCenter - sweep / 2, 360);
        if (
            Mathf.DeltaAngle(start, current.StartDegrees) == 0
            && sweep == current.SweepDegrees
            && lower == current.MinElevationDegrees
            && upper == current.MaxElevationDegrees
        )
            return current;
        return new FiringArcSector
        {
            StartDegrees = start,
            SweepDegrees = sweep,
            MinElevationDegrees = lower,
            MaxElevationDegrees = upper,
            Mode = current.Mode,
        };

        float Read(
            TMP_InputField input,
            float accepted,
            float minimum = float.MinValue,
            float maximum = float.MaxValue
        )
        {
            string displayed = FormatAngle(accepted);
            if (input?.isActiveAndEnabled != true || input.text == displayed)
                return accepted;
            if (
                !float.TryParse(
                    input.text,
                    NumberStyles.Float,
                    CultureInfo.InvariantCulture,
                    out float angle
                ) || !float.IsFinite(angle)
            )
            {
                validNumbers = false;
                return accepted;
            }
            // Keep the authored precision when the input only changes how the shown value is written.
            if (angle == float.Parse(displayed, CultureInfo.InvariantCulture))
                return accepted;
            return Mathf.Clamp(angle, minimum, maximum);
        }
    }

    /// <summary>
    /// Reads the authored angle displayed by the given field.
    /// </summary>
    /// <param name="arc">The region to read.</param>
    /// <param name="input">The field whose angle is needed.</param>
    /// <returns>The angle in degrees.</returns>
    private float GetAngle(FiringArcSector arc, TMP_InputField input) =>
        input == bearing ? Center(arc)
        : input == width ? arc.SweepDegrees
        : input == bottom ? arc.MinElevationDegrees
        : arc.MaxElevationDegrees;

    /// <summary>
    /// Adds a region of the selected mode to the mount.
    /// </summary>
    /// <param name="mode">The allowed activity in the new firing region.</param>
    private void AddArc(FiringArcMode mode)
    {
        FiringArcSector current = arcs[selected];
        bool blocks = mode == FiringArcMode.Blocked;
        float center = Center(current) + (blocks ? 0 : 90);
        float elevation = Mathf.Clamp(
            (current.MinElevationDegrees + current.MaxElevationDegrees) / 2,
            -75,
            75
        );
        float halfWidth = blocks ? Mathf.Clamp(current.SweepDegrees / 4, 0.5f, 15) : 30;
        List<FiringArcSector> edited = new(arcs)
        {
            new()
            {
                StartDegrees = Mathf.Repeat(center - halfWidth, 360),
                SweepDegrees = 2 * halfWidth,
                MinElevationDegrees = elevation - 15,
                MaxElevationDegrees = elevation + 15,
                Mode = mode,
            },
        };
        SubmitCoverage(edited, edited.Count - 1);
    }

    /// <summary>
    /// Removes the selected region from the mount.
    /// </summary>
    private void RemoveSelected()
    {
        List<FiringArcSector> edited = new(arcs);
        edited.RemoveAt(selected);
        SubmitCoverage(edited, Mathf.Max(0, Mathf.Min(selected, edited.Count - 1)));
    }

    /// <summary>
    /// Restores the mount's standard coverage.
    /// </summary>
    private void RestoreOriginal() => SubmitCoverage(null, 0);

    /// <summary>
    /// Extends the selected region to both vertical limits.
    /// </summary>
    private void SetFullElevation()
    {
        FiringArcSector arc = arcs[selected];
        SubmitCoverage(
            ReplaceSelected(
                new FiringArcSector
                {
                    StartDegrees = arc.StartDegrees,
                    SweepDegrees = arc.SweepDegrees,
                    Mode = arc.Mode,
                }
            ),
            selected
        );
    }

    /// <summary>
    /// Refreshes the selected region in the form and preview.
    /// </summary>
    /// <param name="regions">The mount's authored firing regions.</param>
    /// <param name="preserveDraft">Whether to keep the current angle field text.</param>
    private void Show(IReadOnlyList<FiringArcSector> regions, bool preserveDraft = false)
    {
        FiringArcSector arc = regions[selected];
        if (!preserveDraft)
        {
            showingDraftError = false;
            foreach (TMP_InputField input in AngleInputs())
                input?.SetTextWithoutNotify(FormatAngle(GetAngle(arc, input)));
        }
        bool unlimited = arc.MinElevationDegrees == -90f && arc.MaxElevationDegrees == 90f;
        if (fullElevation != null)
            fullElevation.interactable = !unlimited && ReferenceEquals(arcs, regions);
        if (summary != null && !showingDraftError)
        {
            string label = arc.Mode switch
            {
                FiringArcMode.Blocked => "Blocked  ·  ",
                FiringArcMode.TraverseOnly => "Traverse only  ·  ",
                _ => !authored && ReferenceEquals(arcs, regions) ? "Original  ·  " : "",
            };
            string height = unlimited
                ? "Full elevation"
                : $"{arc.MinElevationDegrees:0.#}° to {arc.MaxElevationDegrees:+0.#;-0.#;0}°";
            summary.text = $"{label}{arc.SweepDegrees:0.#}° sweep  ·  {height}";
        }
        preview?.Invoke(regions, selected);
    }

    /// <summary>
    /// Computes the midpoint of the region's horizontal coverage.
    /// </summary>
    /// <param name="arc">The region being displayed or edited.</param>
    /// <returns>The midpoint bearing in degrees.</returns>
    private static float Center(FiringArcSector arc) =>
        Mathf.DeltaAngle(0, arc.StartDegrees + arc.SweepDegrees / 2);

    /// <summary>
    /// Formats a degree value for editing.
    /// </summary>
    /// <param name="value">The proposed numeric text.</param>
    /// <returns>The culture-invariant angle text.</returns>
    private static string FormatAngle(float value) =>
        value.ToString("0.###", CultureInfo.InvariantCulture);
}
