using System;
using TMPro;
using UnityEngine.EventSystems;

/// <summary>
/// Exposes complete native text insertions while preserving TMP input behavior.
/// </summary>
public sealed class MenuInputField : TMP_InputField
{
    public event Action TextInsertionStarted;
    public event Action TextInsertionCompleted;

    /// <summary>
    /// Gets or sets whether delayed focus requires this input to remain selected.
    /// </summary>
    public bool RequireSelectionForFocus { get; set; }

    /// <summary>
    /// Honors required selection ownership and hides the empty-field prompt during editing.
    /// </summary>
    protected override void LateUpdate()
    {
        if (
            RequireSelectionForFocus
            && EventSystem.current?.currentSelectedGameObject != gameObject
        )
        {
            if (isFocused)
                DeactivateInputField();
            return;
        }
        base.LateUpdate();
        if (isFocused && placeholder?.enabled == true)
            placeholder.enabled = false;
    }

    /// <summary>
    /// Bounds a paste or other string insertion that TMP reports one character at a time.
    /// </summary>
    /// <param name="text">The complete text supplied by the input operation.</param>
    protected override void Append(string text)
    {
        try
        {
            TextInsertionStarted?.Invoke();
            base.Append(text);
        }
        finally
        {
            TextInsertionCompleted?.Invoke();
        }
    }
}
