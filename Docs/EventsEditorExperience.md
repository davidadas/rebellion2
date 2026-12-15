# Editing game events

Open **Game events** in a project and select an event. The canvas connects activation, bindings,
conditions, and actions. Drag cards to arrange the canvas, drag the background to pan, and use the
mouse wheel or zoom controls to change scale. **Fit** frames all visible cards clear of the
canvas controls.
Use **Expand all** and **Collapse all** beside the canvas controls to open or fold nested cards.

- Shift-click cards to add or remove them from the selection. Shift-drag from empty canvas
  space to select cards with a box. Drag any selected card to move the group together.
  On narrow windows, press and drag a card to move it, or click it to open the inspector.
- The left palette offers event bindings, conditions, and actions. Drag a block to preview the
  card at the current zoom and drop it onto the canvas to place it unconnected. Click the dot
  on the card to pick up a wire. The wire follows the pointer. The card beneath it turns green
  if it accepts the connection or red if it rejects it. Click a green card and choose a slot if
  it offers several. Clicking a red card keeps the wire attached to the pointer. Press
  **Escape** to cancel. Click a palette entry to add it directly. On narrow windows, use
  **Blocks** to open the palette.
- **Activation** is the first card. Move it on the canvas by itself or with a group. Choose its
  type from the dropdown in the right-hand inspector. For **Gameplay triggers**, add the results
  that can start the event.
  With a recurring schedule, enable **Run for each** to give each selected target its own
  schedule and name the target for use in conditions and actions.
- Select a card to edit its fields in the inspector. An **If** card accepts conditions and has
  separate **Then** and **Else** slots. Use the command beside a section heading to add a block
  or choose its source. Selecting a different source asks you to replace the current one.
- Select **Send a message** to edit its text, recipient, artwork, and sound. Use
  **Add paragraph** to append text under **Conditional text**. Add rules under **Show when**
  to control when that paragraph appears, and drag the grips to change the order. If a
  recipient binding is set, it supplies the receiving faction.
- Arrows show execution order and branch entry. Dashed links connect cards to their conditions
  and configuration. Select the parent card and drag the six-dot grips in its inspector to
  reorder its child blocks. Hover over a row to highlight its canvas card. Click the grip for
  **Move earlier** and **Move later**, or click the row to edit the block. Use **Back** to return
  to the list. The editor saves dragged canvas positions and unconnected cards with your local
  layout for the event.
- Click empty canvas space to open **Event details** for the event ID, category, activation limit,
  and the top-level bindings and actions. On narrow windows, use **Event details**.
  Reference fields offer named project content where available. **Edit ID** accepts identifiers
  supplied by the game or another event.

**General** shows the canvas and **Advanced** shows the event XML. Both tabs edit the same draft.
**Apply event** validates the draft and records one undoable project edit. Undo and **Discard**
restore both the event XML and any cards moved into or out of the draft by that edit.
Unconnected cards block Save, Validate, Play, Export, and Publish. Use the validation link to
find the card on the canvas. Save the project to write the accepted changes to the working pack.
