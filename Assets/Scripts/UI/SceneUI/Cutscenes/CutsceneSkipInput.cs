/// <summary>
/// Selects which gestures dismiss a full-screen video.
/// </summary>
public enum CutsceneSkipInput
{
    // A single fresh press skips a startup video.
    AnyInput,

    // Attack runs only accept holds on Escape and the primary mouse button.
    EscapeOrPrimaryPointer,

    // Other movies accept a hold on Escape, Space or the primary mouse button.
    HoldToSkip,
}
