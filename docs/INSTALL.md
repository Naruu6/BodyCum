# Installing BodyCum

BodyCum runs in Koikatsu CharaStudio on Windows with Direct3D 11. Install [BepInEx 5](https://github.com/BepInEx/BepInEx/releases), the Koikatsu version of [KKAPI 1.42.1 or later](https://github.com/IllusionMods/IllusionModdingAPI/releases), and Extended Save from the [Koikatsu BepisPlugins package](https://github.com/IllusionMods/BepisPlugins/releases).

## Install or update

1. Close CharaStudio.
2. Download [KK_BodyCum.dll](https://github.com/Naruu6/BodyCum/releases/download/v1.0.1/KK_BodyCum.dll). If you're updating, move your old BodyCum DLL outside the plugins folder as a backup.
3. Put `KK_BodyCum.dll` in `BepInEx/plugins` under your Koikatsu folder and launch CharaStudio.

BodyCum works alongside the original [SkinEffects](https://github.com/ManlyMarco/Illusion_SkinEffects). If your copy of `KK_SkinEffects.dll` already has BodyCum's controls built in, restore the original SkinEffects DLL first.

## Use the controls

1. Select the character you want to edit in the CharaStudio **Workspace**.

   ![A character selected in the CharaStudio Workspace](images/workspace-character-selected.png)

2. Open **Status → Juices**.
3. Turn on **BodyCum** for that character.

   ![CharaStudio with Status selected, Juices open, and the green BodyCum ON indicator](images/status-juices-on.png)

- Use **Juice color**, **Opacity**, **Density**, and **Brightness** to adjust the effect.
- **Belly** and **Tongue** each have an amount setting. For **Hair**, **Accessory**, and **Clothes**, choose a slot, pick a level, and adjust **X**, **Y**, and **Size** to place the pattern. **All ON** and **All OFF** select or clear eligible slots together.

**All ON** also covers empty accessory slots. If you turn a slot off, it stays off when you change characters or outfits, even if you equip a different accessory there. Save the scene to keep that choice. Pressing **All ON** again clears individual exceptions.

Character settings and surface placements are saved with the scene.

When you open a saved scene, the effect appears as soon as the hair accessory can be rendered. When you add or change a character, the hair effect may take a moment to appear. Custom meshes with unusual UVs or transparency may look different.

