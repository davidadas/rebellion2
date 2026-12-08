# Editing game events

Open **Game events** in a project and select an event. The canvas connects activation, bindings,
conditions, and actions. Drag cards to arrange the canvas, drag the background to pan, and use the
mouse wheel or zoom controls to change scale. **Fit** frames the graph.

- Shift-click cards to add or remove them from the selection. Shift-drag from empty canvas
  space to select cards with a box. Drag any selected card to move the group together.
- The left palette offers event bindings, conditions, and actions. Drag a block to preview the
  card at the current zoom and drop it onto the canvas to place it unconnected. Click the dot
  on the card to pick up a wire. The wire follows the pointer. The card beneath it turns green
  if it accepts the connection or red if it rejects it. Click a green card and choose a slot if
  it offers several. Clicking a red card keeps the wire attached to the pointer. Press
  **Escape** to cancel. Click a palette entry to add it directly. On narrow windows, use
  **Blocks** to open the palette.
- **Activation** is the first card. Choose its type from the dropdown in the right-hand
  inspector. For **Gameplay triggers**, add the results that can start the event.
  With a recurring schedule, enable **Run for each** to give each selected target its own
  schedule and name the target for use in conditions and actions.
- Select a card to edit its fields in the inspector. An **If** card accepts conditions and has
  separate **Then** and **Else** slots. Open a slot in the inspector to add a block or choose
  its source. Selecting a different source asks you to replace the current one.
- Arrows show execution order and branch entry. Dashed links connect cards to their conditions
  and configuration. Use **Move up** and **Move down** to change authored order. The editor
  saves dragged positions and unconnected cards with your local layout for the event.
- **Event settings** holds the event ID, category, and activation limit. Reference fields offer
  named project content where available. **Edit ID** accepts identifiers supplied by the game or
  another event.

**Canvas** and **XML** edit the same draft. **Apply event** validates the draft and records one
undoable project edit. **Discard** restores the accepted configuration after confirmation. Save
the project to write the accepted changes to the working pack.
