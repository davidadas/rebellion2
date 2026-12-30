# Editing game events

Open **Game events** in a gameplay mod or game pack and select an event. **General** shows
the canvas and **Advanced** shows the XML. Both edit the same draft.

## Choosing when the event runs

Select the **Activation** card and choose its type in the inspector. Use a
[schedule](Schedules.md) to run on campaign time. For a recurring schedule, **Run for each**
gives each selected target its own schedule and a name you can use in conditions and actions.
Choose **Gameplay triggers** to [react to a result](../Triggers.md) instead.

Click empty space or open **Event details** to edit the ID, category, activation limit,
bindings, and actions. Use **Edit ID** for identifiers supplied by the game or another event.

## Connecting cards

1. Click a block in the palette to add it directly, or drag it onto the canvas to place it
   unconnected. On narrow windows, open the palette with **Blocks**.
2. Click the dot on an unconnected card to start a wire. A green card accepts the connection.
   A red card rejects it. Click a green card, then choose a slot if prompted. Press **Escape**
   to cancel.
3. Select a card to edit it in the inspector. For example, an **If** card has conditions and
   separate **Then** and **Else** slots.

Arrows show execution order and branches. Dashed lines connect conditions and settings.
To change execution order, select the parent card and drag the grips in its inspector.
You can also click a grip and choose **Move earlier** or **Move later**.

## Editing a message

Select **Send a message** to edit its text, recipient, artwork, and sound. A recipient binding
supplies the receiving faction. Under **Conditional text**, choose **Add paragraph**, then
add rules under **Show when**. Drag the grips to reorder paragraphs.

## Arranging the canvas

- Drag the background to pan. Use the mouse wheel or zoom controls to change scale.
  **Fit** brings all cards into view.
- Shift-click cards or Shift-drag a selection box from empty space. Drag a selected card to
  move the group. Moving cards on the canvas only changes your local layout.
- Use **Expand all** or **Collapse all** to show or hide nested cards.

## Saving changes

**Apply event** validates the draft and adds one undoable change to your project.
**Discard** restores the draft. Connect or remove any loose cards before saving. The validation
link takes you to the card. Choose **File > Save**, then [test the event](Testing.md).
