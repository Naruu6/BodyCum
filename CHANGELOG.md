# Changelog

## 1.0.4

- Hair accessory patterns now stay in place after character swaps and scene reloads.

## 1.0.3

- Semen effects applied to accessories are now retained when switching outfits or characters and appear immediately upon loading.

## 1.0.2

- Fixed missing effects on arms and legs with certain skin shaders.

## 1.0.1

- Restored clear body effects on xukmi Skin Plus, Skin Plus Reflect, Skin Plus Tess, and Skin Plus Tess Reflect. The effect keeps the selected color and strengthens the centers of the marks. It follows the skin shader's active clothing cutouts.
- Fixed flickering on xukmi's Skin Plus Tess and Skin Plus Tess Reflect by matching the effect to the tessellated skin.
- Existing emission and outfit cutouts still work. Tested both shaders with Vanilla Plus 1.7.2, including tessellation smoothing, displacement, and FK pose changes.

## 1.0.0

### Rendering refactor

- Split camera rendering, skin effects, and temporary material overrides into separate components. Named the shader flags so the code is easier to follow.
- Checked in CharaStudio that scenes saved with the previous build reopen with the same effect settings and placement, and that the effects look the same after an FK pose change.

### Scene loading update

- Hair accessory effects appear on the first rendered frame after a Studio scene loads. Older scenes with no saved placement calculate it on that frame, and scenes with a saved placement reuse it.
- Tested scene reloads with and without saved placement in CharaStudio. The recorded placement stayed stable after the effect first appeared.

### Initial release

- Overlapping strands on hair accessories get a small sideways shift so the pattern stays close to the original frontal placement.
- Hair effects appear after their placement settles. If the scene has a saved placement for the same mesh, BodyCum uses it again.
- Clothing settings follow the slot when you change outfits. Stock underwear uses its original cutout mask. While the F1 master switch is on, BodyCum handles the clothing effect.
- Regular hair, accessories, and clothes each have **Off**, **x1**, and **x2**. Slot selections, position, and size are saved for each character.

CharaStudio tests covered character loading, card swaps, and saved placement with two long-hair accessories.

The plugin ID is `koikatsu.bodycum`. The plugin version is `1.0.0` and the DLL file version is `1.0.0.0`.
