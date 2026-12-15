using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Retains reversible text edits while an author is editing a shared input control.
/// </summary>
[RequireComponent(typeof(MenuInputField))]
public sealed class TextInputHistory : MonoBehaviour
{
    private readonly Stack<State> undo = new Stack<State>();
    private readonly Stack<State> redo = new Stack<State>();
    private MenuInputField input;
    private State current;
    private bool restoring;
    private bool tracking;
    private float lastChange;
    private int lastDelta;
    private bool lastWordEdit;
    private bool bound;
    private int insertionDepth;
    private State insertionStart;

    public bool CanUndo => undo.Count > 0;
    public bool CanRedo => redo.Count > 0;

    /// <summary>
    /// Observes text changes without committing incomplete values to the content model.
    /// </summary>
    private void Awake()
    {
        ClearHistory();
    }

    /// <summary>
    /// Connects once when a runtime or edit-mode view first binds this input.
    /// </summary>
    private void BindControls()
    {
        if (bound)
            return;
        input = GetComponent<MenuInputField>();
        input.onSelect.AddListener(BeginEditing);
        input.onValueChanged.AddListener(Record);
        input.TextInsertionStarted += BeginInsertion;
        input.TextInsertionCompleted += CompleteInsertion;
        bound = true;
    }

    /// <summary>
    /// Detaches the input listeners when its owning view is destroyed.
    /// </summary>
    private void OnDestroy()
    {
        if (!bound)
            return;
        input.onSelect.RemoveListener(BeginEditing);
        input.onValueChanged.RemoveListener(Record);
        input.TextInsertionStarted -= BeginInsertion;
        input.TextInsertionCompleted -= CompleteInsertion;
    }

    /// <summary>
    /// Resumes an uncommitted draft or starts a session for a newly bound value.
    /// </summary>
    /// <param name="text">The input's selected text value.</param>
    private void BeginEditing(string text)
    {
        if (current.Text != text)
            ClearHistory();
        current = Capture();
        lastDelta = 0;
        lastWordEdit = false;
        tracking = true;
    }

    /// <summary>
    /// Resets a pooled control after the form binds it to another authored value.
    /// </summary>
    public void ClearHistory()
    {
        BindControls();
        undo.Clear();
        redo.Clear();
        current = Capture();
        lastDelta = 0;
        lastWordEdit = false;
        tracking = input.isFocused;
        insertionDepth = 0;
    }

    /// <summary>
    /// Records paste, deletion, or a contiguous typing group as a reversible text change.
    /// </summary>
    /// <param name="text">The new input value.</param>
    private void Record(string text)
    {
        if (restoring || !tracking || insertionDepth > 0 || text == current.Text)
            return;
        int delta = text.Length - current.Text.Length;
        bool wordEdit = IsWordEdit(current.Text, text);
        bool typing =
            Math.Abs(delta) == 1
            && wordEdit
            && lastWordEdit
            && delta == lastDelta
            && Time.unscaledTime - lastChange < 0.75f
            && current.Anchor == current.Focus
            && input.selectionStringFocusPosition == current.Focus + delta;
        if (!typing)
            undo.Push(current);
        redo.Clear();
        current = Capture();
        lastChange = Time.unscaledTime;
        lastDelta = delta;
        lastWordEdit = wordEdit;
    }

    /// <summary>
    /// Keeps spaces and line breaks as undo boundaries instead of merging an entire XML draft.
    /// </summary>
    /// <param name="before">The preceding text.</param>
    /// <param name="after">The edited text.</param>
    /// <returns>Whether this change inserts or deletes one non-whitespace character.</returns>
    private static bool IsWordEdit(string before, string after)
    {
        if (Math.Abs(after.Length - before.Length) != 1)
            return false;
        int index = 0;
        while (index < Math.Min(before.Length, after.Length) && before[index] == after[index])
            index++;
        string longer = before.Length > after.Length ? before : after;
        string shorter = before.Length > after.Length ? after : before;
        return !char.IsWhiteSpace(longer[index])
            && longer.AsSpan(index + 1).SequenceEqual(shorter.AsSpan(index));
    }

    /// <summary>
    /// Captures the selection before one complete native string insertion.
    /// </summary>
    private void BeginInsertion()
    {
        if (insertionDepth++ == 0)
            insertionStart = Capture();
    }

    /// <summary>
    /// Records a complete paste once, independently of its character count or frame timing.
    /// </summary>
    private void CompleteInsertion()
    {
        if (insertionDepth == 0 || --insertionDepth != 0 || !tracking || restoring)
            return;
        State after = Capture();
        if (after.Text == insertionStart.Text)
            return;
        undo.Push(insertionStart);
        redo.Clear();
        current = after;
        lastDelta = 0;
        lastWordEdit = false;
    }

    /// <summary>
    /// Records one authoring operation supplied by a companion editor.
    /// </summary>
    /// <param name="text">The complete replacement text.</param>
    /// <param name="undoEdit">Restores companion state when undoing the replacement.</param>
    /// <param name="redoEdit">Restores companion state when redoing the replacement.</param>
    public void Replace(string text, Action undoEdit = null, Action redoEdit = null)
    {
        BindControls();
        if (text == input.text && undoEdit == null && redoEdit == null)
            return;
        undo.Push(Capture(undoEdit, redoEdit));
        redo.Clear();
        input.SetTextWithoutNotify(text);
        current = Capture();
        lastDelta = 0;
        lastWordEdit = false;
        input.onValueChanged.Invoke(text);
    }

    /// <summary>
    /// Restores companion state before the owning view discards an entire draft.
    /// </summary>
    public void RevertCompanionEdits()
    {
        foreach (State state in undo)
            state.RestoreEdit?.Invoke();
    }

    /// <summary>
    /// Restores the preceding text change without altering unrelated document edits.
    /// </summary>
    /// <returns>Whether a text change was undone.</returns>
    public bool Undo() => Restore(undo, redo);

    /// <summary>
    /// Uses the accepted value when a rejected draft has no recorded typing history.
    /// </summary>
    /// <param name="accepted">The last value accepted by the owning form.</param>
    /// <returns>Whether the draft was undone.</returns>
    public bool Undo(string accepted)
    {
        BindControls();
        if (!CanUndo && accepted != input.text)
            undo.Push(new State(accepted, accepted.Length, accepted.Length));
        return Undo();
    }

    /// <summary>
    /// Reapplies the most recently undone text change.
    /// </summary>
    /// <returns>Whether a text change was reapplied.</returns>
    public bool Redo() => Restore(redo, undo);

    /// <summary>
    /// Moves one text state between stacks and notifies ordinary input consumers.
    /// </summary>
    /// <param name="source">The states to restore.</param>
    /// <param name="destination">The states available for the opposite operation.</param>
    /// <returns>Whether a state was restored.</returns>
    private bool Restore(Stack<State> source, Stack<State> destination)
    {
        if (source.Count == 0)
            return false;
        State state = source.Pop();
        destination.Push(Capture(state.ReverseEdit, state.RestoreEdit));
        restoring = true;
        try
        {
            input.SetTextWithoutNotify(state.Text);
            input.selectionStringAnchorPosition = Mathf.Clamp(state.Anchor, 0, state.Text.Length);
            input.selectionStringFocusPosition = Mathf.Clamp(state.Focus, 0, state.Text.Length);
            state.RestoreEdit?.Invoke();
            input.onValueChanged.Invoke(state.Text);
            current = new State(state.Text, state.Anchor, state.Focus);
            lastDelta = 0;
            lastWordEdit = false;
        }
        finally
        {
            restoring = false;
        }
        return true;
    }

    /// <summary>
    /// Captures the text and selection of the bound input.
    /// </summary>
    /// <param name="restoreEdit">The companion operation when restoring this state.</param>
    /// <param name="reverseEdit">The companion operation when leaving this state again.</param>
    /// <returns>The current editable text state.</returns>
    private State Capture(Action restoreEdit = null, Action reverseEdit = null) =>
        new State(
            input.text,
            input.selectionStringAnchorPosition,
            input.selectionStringFocusPosition,
            restoreEdit,
            reverseEdit
        );

    /// <summary>
    /// Holds the text and selection restored by one history operation.
    /// </summary>
    private readonly struct State
    {
        internal string Text { get; }
        internal int Anchor { get; }
        internal int Focus { get; }
        internal Action RestoreEdit { get; }
        internal Action ReverseEdit { get; }

        /// <summary>
        /// Captures one input value and its selection.
        /// </summary>
        /// <param name="text">The input text.</param>
        /// <param name="anchor">The selection anchor.</param>
        /// <param name="focus">The selection focus.</param>
        /// <param name="restoreEdit">The companion operation when restoring this state.</param>
        /// <param name="reverseEdit">The operation that reverses the companion edit.</param>
        internal State(
            string text,
            int anchor,
            int focus,
            Action restoreEdit = null,
            Action reverseEdit = null
        )
        {
            Text = text;
            Anchor = anchor;
            Focus = focus;
            RestoreEdit = restoreEdit;
            ReverseEdit = reverseEdit;
        }
    }
}
