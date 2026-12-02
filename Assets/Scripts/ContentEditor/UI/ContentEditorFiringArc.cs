using System;
using System.Collections.Generic;
using System.Globalization;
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

    private IReadOnlyList<FiringArcSector> arcs = Array.Empty<FiringArcSector>();
    private Action<IReadOnlyList<FiringArcSector>> submit;
    private Action<IReadOnlyList<FiringArcSector>, int> preview;
    private int selected;
    private bool authored;
    private bool showOptions;
    private int SummaryTop => arcs.Count > 1 ? 70 : 33;
    internal int Height => SummaryTop + (showOptions ? 140 : 24);
    internal event Action LayoutChanged;

    private void Awake()
    {
        options?.onClick.AddListener(ToggleOptions);
        region?.onValueChanged.AddListener(SelectRegion);
        foreach (TMP_InputField input in AngleInputs())
        {
            if (input == null)
                continue;
            input.onValueChanged.AddListener(value => PreviewAngle(input, value));
            input.onEndEdit.AddListener(value => EditAngle(input, value));
        }
        addFire?.onClick.AddListener(() => AddArc(FiringArcMode.Fire));
        addBlock?.onClick.AddListener(() => AddArc(FiringArcMode.Blocked));
        remove?.onClick.AddListener(RemoveSelected);
        reset?.onClick.AddListener(() => submit?.Invoke(null));
    }

    /// <summary>
    /// Binds the selected gun and the existing undoable edit operation.
    /// </summary>
    internal void Bind(
        Hardpoint mount,
        bool newMount,
        Action<IReadOnlyList<FiringArcSector>> apply,
        Action<IReadOnlyList<FiringArcSector>, int> show
    )
    {
        authored = mount.HasCustomFiringArc;
        arcs = mount.FiringArc is { Count: > 0 }
            ? mount.FiringArc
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
            remove.interactable = authored;
        if (reset != null)
            reset.interactable = authored;
        FitOptions();
        Show(arcs);
    }

    private void ToggleOptions()
    {
        Commit();
        showOptions = !showOptions;
        FitOptions();
        LayoutChanged?.Invoke();
    }

    private void FitOptions()
    {
        if (summary == null || details == null)
            return;
        Place(summary.rectTransform, SummaryTop, 22);
        Place(details, SummaryTop + 26, 110);
        details.gameObject.SetActive(showOptions);
        optionsLabel.text = showOptions ? "Hide options" : "Options";

        static void Place(RectTransform element, int top, int height)
        {
            element.offsetMin = new Vector2(element.offsetMin.x, -top - height);
            element.offsetMax = new Vector2(element.offsetMax.x, -top);
        }
    }

    /// <summary>
    /// Updates the full coverage during a drag and writes a single edit on release.
    /// </summary>
    internal void EditFromModel(FiringArcSector coverage, bool complete)
    {
        if (arcs.Count == 0)
            return;
        if (coverage == null)
        {
            Show(arcs);
            return;
        }

        List<FiringArcSector> edited = ReplaceSelected(coverage);
        if (complete)
        {
            Show(arcs);
            submit?.Invoke(edited);
        }
        else
            Show(edited);
    }

    private List<FiringArcSector> ReplaceSelected(FiringArcSector coverage)
    {
        List<FiringArcSector> edited = new(arcs);
        edited[selected] = coverage;
        return edited;
    }

    internal void SelectRegion(int index)
    {
        if ((uint)index >= (uint)arcs.Count)
            return;
        selected = index;
        Show(arcs);
    }

    internal void Commit()
    {
        if (!isActiveAndEnabled)
            return;
        foreach (TMP_InputField input in AngleInputs())
            if (input != null && input.isFocused)
                input.DeactivateInputField();
    }

    private IEnumerable<TMP_InputField> AngleInputs()
    {
        yield return bearing;
        yield return width;
        yield return bottom;
        yield return top;
    }

    private void PreviewAngle(TMP_InputField input, string value)
    {
        if (arcs.Count == 0)
            return;
        FiringArcSector changed = ReadAngleEdit(input, value);
        preview?.Invoke(changed == null ? arcs : ReplaceSelected(changed), selected);
    }

    private void EditAngle(TMP_InputField input, string value)
    {
        if (arcs.Count == 0)
            return;
        EditFromModel(ReadAngleEdit(input, value), complete: true);
    }

    private FiringArcSector ReadAngleEdit(TMP_InputField input, string value)
    {
        FiringArcSector current = arcs[selected];
        float before =
            input == bearing ? Center(current)
            : input == width ? current.SweepDegrees
            : input == bottom ? current.MinElevationDegrees
            : current.MaxElevationDegrees;
        if (
            value == FormatAngle(before)
            || !float.TryParse(
                value,
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out float angle
            )
            || !float.IsFinite(angle)
        )
            return null;

        FiringArcSector changed = new()
        {
            StartDegrees = current.StartDegrees,
            SweepDegrees = current.SweepDegrees,
            MinElevationDegrees = current.MinElevationDegrees,
            MaxElevationDegrees = current.MaxElevationDegrees,
            Mode = current.Mode,
        };
        if (input == bearing)
            changed.StartDegrees = Mathf.Repeat(angle - changed.SweepDegrees / 2, 360);
        else if (input == width)
        {
            changed.SweepDegrees = Mathf.Clamp(angle, 1, 360);
            changed.StartDegrees = Mathf.Repeat(Center(current) - changed.SweepDegrees / 2, 360);
        }
        else if (input == bottom)
            changed.MinElevationDegrees = Mathf.Clamp(angle, -90, current.MaxElevationDegrees);
        else
            changed.MaxElevationDegrees = Mathf.Clamp(angle, current.MinElevationDegrees, 90);
        if (
            Mathf.DeltaAngle(changed.StartDegrees, current.StartDegrees) == 0
            && changed.SweepDegrees == current.SweepDegrees
            && changed.MinElevationDegrees == current.MinElevationDegrees
            && changed.MaxElevationDegrees == current.MaxElevationDegrees
        )
            return null;
        return changed;
    }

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
        selected = edited.Count - 1;
        submit?.Invoke(edited);
    }

    private void RemoveSelected()
    {
        List<FiringArcSector> edited = new(arcs);
        edited.RemoveAt(selected);
        selected = Mathf.Max(0, Mathf.Min(selected, edited.Count - 1));
        submit?.Invoke(edited.Count == 0 ? null : edited);
    }

    private void Show(IReadOnlyList<FiringArcSector> regions)
    {
        FiringArcSector arc = regions[selected];
        bearing?.SetTextWithoutNotify(FormatAngle(Center(arc)));
        width?.SetTextWithoutNotify(FormatAngle(arc.SweepDegrees));
        bottom?.SetTextWithoutNotify(FormatAngle(arc.MinElevationDegrees));
        top?.SetTextWithoutNotify(FormatAngle(arc.MaxElevationDegrees));
        if (summary != null)
            summary.text =
                $"{(authored ? "" : "Stock  \u00b7  ")}{arc.SweepDegrees:0.#}\u00b0 wide  \u00b7  {arc.MinElevationDegrees:0.#}\u00b0 to {arc.MaxElevationDegrees:0.#}\u00b0 up/down";
        preview?.Invoke(regions, selected);
    }

    private static float Center(FiringArcSector arc) =>
        Mathf.DeltaAngle(0, arc.StartDegrees + arc.SweepDegrees / 2);

    private static string FormatAngle(float value) =>
        value.ToString("0.###", CultureInfo.InvariantCulture);
}
