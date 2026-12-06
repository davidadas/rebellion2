# Events editor experience

Making authored game events approachable without hand-writing XML. The event scripting DSL is
large (schedules, ~25 triggers, ~26 conditionals, ~37 actions, selectors, bindings), and today the
only authoring surface is a raw XML text area — which is why the editor goes unused.

## What is built

All logic lives in `Assets/Scripts/ContentEditor/EventScript/` and is framework-agnostic, so it was
verified outside Unity against the real types and the shipped `game-events.xml`.

- **`EventScriptCatalog`** — reflects the scripting type hierarchy into a palette of blocks
  (triggers, conditionals, actions, selectors, schedules), each with its editable fields, serialized
  names, value kinds, and enum options. New scripting subtypes appear automatically; nothing is
  hard-coded.
- **`EventScriptNaming`** — turns serialized identifiers into author-friendly labels
  (`PlanetInstanceID` → "Planet instance ID", `UnitInstanceIDs` → "Unit instance IDs") and groups
  blocks into palette categories.
- **`EventScriptOutline`** — renders any event as an indented, plain-English outline so authors see
  what an event does without reading XML. Verified against all 29 events in the Classic pack.
- **`EventScriptAuthoring`** — creates and mutates the serialized elements (set/clear fields, add
  child blocks with on-demand containers, remove with container pruning, reorder) so a UI can
  produce correct XML from palette choices. All element operations verified.

## What is integrated

Both pieces are wired entirely inside `ContentEditorXmlView` (the existing `ShowEventConfiguration`
dispatch already routes events here, so the 4,000-line host view is untouched):

- **Palette (`EventScriptPaletteView`)** — when an event is opened, a runtime-built palette appears
  on the left: grouped, plain-English building blocks (When it runs / triggers / conditions /
  actions). Clicking one inserts the correct structure into the draft via `EventScriptInsertion`, so
  authors assemble events without knowing element names or nesting. The view builds itself from
  standard controls, so **no prefab authoring is required**.
- **Live outline** — the draft is continuously described in plain English through an **optional**
  `outline` label reference. Everything compiles and behaves as before when it is unassigned; the
  outline simply lights up once a `TMP_Text` is assigned.

The palette edits the shared XML draft and applies through the view's existing apply pipeline, so the
proven save path is unchanged.

## Remaining Unity steps (require the editor — I cannot compile uGUI or run Unity here)

1. **Compile — done:** the ContentPackEditor assembly compiles cleanly (verified via a Unity
   6000.4.12f1 batch build: 0 errors, `ContentPackEditorAssembly.dll` built and written to
   `Library/ScriptAssemblies`). Remaining is the on-screen smoke test — open a pack, select a
   `GameEvent`, and confirm the palette renders and inserting a block updates the XML.
2. **Layout tuning:** the palette anchors a 264px left column and insets the XML field to match;
   exact sizing/placement may want adjustment in the prefab.
3. **Light up the outline (optional):** add a read-only `TMP_Text` beside the XML and assign it to
   the `outline` field on `ContentEditorXmlView`.
4. **Deeper authoring (future):** per-field catalog-backed dropdowns (units/factions/planets/traits)
   and in-place reorder/remove, built on the already-verified `EventScriptCatalog` +
   `EventScriptAuthoring`, to remove XML value entry entirely.

## Example outline (verified output)

```
Event: LUKE_VISITS_YODA  (Story)
Runs: once, a random 300–400 ticks after start
Only if:
  • Is active (node instance id: LUKE_SKYWALKER)
  • Not
    • Any
      • Has parent (unit instance id: LUKE_SKYWALKER, parent instance id: JABBAS_PALACE)
      • Is captured (officer instance id: LUKE_SKYWALKER)
Then:
  • Create off map location (instance id: DAGOBAH, display name: Dagobah)
  • Send units (unit instance id: LUKE_SKYWALKER, destination instance id: DAGOBAH)
  • Send message (recipient faction instance id: FNALL1, "Luke Goes to Dagobah")
```
