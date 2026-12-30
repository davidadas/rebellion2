# Artwork and models

Use **Full mode** in the [Content Pack Editor](Index.md#creating-a-mod) to see all categories.

## Main menu

Open **Interfaces > Main menu**. The preview starts paused. Select **Play** to see it animate.
Drag a highlighted control to move it or double-click its artwork to open the image or model
field. Drag the outline of a selection frame to position it independently of its icon.

The faction medallions use GLB models. Replacement artwork for Load Game, Multiplayer, and
Exit uses still images. Under **Advanced**, set offsets to zero to restore default positions.

## Shared interfaces

Choose a window under **Interfaces**. Drag a control in the preview or select it and use
the arrow keys or WASD to move it.

| To edit | Open |
| --- | --- |
| Search and results across Finder modes | **Finder window** |
| Build dialog or planet inventory | **Construction window** or **Facilities window** |
| Galaxy map filters | **Galactic information display** |
| Continue and Abort buttons | **Messages window > Mission response** |
| Swap, Close, and the sector background | **Planet sector window > Shared layout** |
| Sector icons and overlays | **Planet sector window > Faction artwork** |
| Shared headers and dialogs | **Planet window header** or **Confirmation window** |

In **Strategy screen**, use the wheel, trackpad, or zoom buttons to zoom. Drag with the hand
cursor to pan. Hold Alt (Option on Mac) and drag to move a custom galaxy background.
**Fit to view** restores the full scene.

## Faction themes and map markers

- Set **Faction icon** under **Identity** for the editor, save lists, and custom game presets.
- Under **Colors**, set the primary color, menu text, and interface tints. **Use primary color**
  links a tint to the palette. **Reset colors** restores inherited or default colors.
- Open **Galaxy > Map markers** for stars, unexplored planets, and headquarters badges.
- Open **Missions** for mission and research artwork.

## Cutscenes

Open **Cutscenes** to edit the startup videos or a faction's videos. Each entry shows a still
from the assigned video. Use **Replace** to choose a new video and the preview dropdown to play
it fullscreen at a supported resolution. Click during playback to return to the editor.

## Unit artwork

In **Artwork**, the **Messages and encyclopedia** section holds the two 1800 × 900 images.
Choose **Use message image** or **Use encyclopedia image** to share one file between them.
**Generate cuts** uses the source image's actual dimensions to prevent upscaling.
Uncheck any cut you want to keep before choosing **Save cuts**.
For capital ships and starfighters, full-size display art can also be framed at native scale
on an encyclopedia canvas with the configured unit or faction background.
Message and encyclopedia images can also supply gameplay cuts.

## Planet artwork

The content editor's planet **General** page offers a thumbnail picker for the sector-map image.
The planet's **Encyclopedia** page has a separate picker for article artwork. Each picker lists
images already used for that purpose, including inherited images. **Add image…** copies an external
file into `Pack/Shared/Planets/` so other planets can use it.
**Replace shared image…** asks for confirmation before updating every planet using that file.
For inherited artwork, the replacement is written into the mod, leaving the base pack untouched.

## Artwork layers

In the travel or damage artwork editor, choose an output size and click **Add image…**.
PNG and JPEG files become independent layers you can move, scale, hide, and reorder.
When you save the artwork, the editor copies the source image into the pack and saves the layer
with that output so you can edit it again later.

Image pickers reopen in the last folder you imported from. On Windows and macOS, you can
also drag a PNG or JPEG onto an image slot or onto the artwork canvas to add a layer.

## Tactical ship models

Open the ship's **Model** tab to preview its GLB. If the model includes material variants,
animations, or cameras, the preview offers those choices. Set **Material variant** and
**Animation clip** by name for battle. Leave them empty for the default materials and resting pose.

The renderer supports HDR emissive strength, anisotropy, sheen, iridescence, index of
refraction, specular controls, clearcoat, and transmission with volume and dispersion.
Clearcoat uses the base surface normal. The **Bloom** graphics setting controls visible glow.

### Detail levels

For embedded levels of detail, set only `ModelPath`. For separate scenes or fighter sprites,
use **Model > Detail levels**. List levels from highest to lowest detail. The first has no
cutoff. Each later `MaxScreenHeight` is a positive fraction of viewport height, smaller than
the previous cutoff. In this example, Middle is used at 15% or less and Far at 4% or less.

```xml
<LevelOfDetails>
  <LevelOfDetail><Scene>Near</Scene></LevelOfDetail>
  <LevelOfDetail><Scene>Middle</Scene><MaxScreenHeight>0.15</MaxScreenHeight></LevelOfDetail>
  <LevelOfDetail><Scene>Far</Scene><MaxScreenHeight>0.04</MaxScreenHeight></LevelOfDetail>
</LevelOfDetails>
```

Use scene names that contain mesh geometry. For fighter sprites, supply `SpritePaths` with
one `Path` per squadron color in display order. A matching scene takes priority over sprites.
An entry with neither uses the default GLB scene. Reduced detail skips the highest level
when the model has at least two.
