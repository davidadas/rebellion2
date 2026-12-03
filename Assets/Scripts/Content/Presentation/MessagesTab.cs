using System;

/// <summary>
/// Identifies a semantic tab in the authored Messages window order.
/// </summary>
public enum MessagesTab
{
    All = 0,
    Support = 1,
    Fleet = 2,
    Mission = 3,
    Resource = 4,
    Manufacturing = 5,
    Defense = 6,
    Conflict = 7,
    Story = 8,
    Advice = 9,

    [Obsolete("Use Story for campaign reports. Player chat uses the gameplay chat panel.")]
    Chat = Story,
}
