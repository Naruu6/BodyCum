# BodyCum

![BodyCum title in white Gorvex lettering](docs/images/bodycum-cover.png)

BodyCum adds extra controls to **Status → Juices** in CharaStudio. Set the color, opacity, density, and brightness for each character, then pick which hair, accessories, and clothes get the effect.

## Downloads

Both editions are available in the [BodyCum release](https://github.com/Naruu6/BodyCum/releases/tag/v1.0.1).

| Game | Plugin version | Download | Source |
| --- | --- | --- | --- |
| Koikatsu (KK) | 1.0.3 | [KK_BodyCum.dll](https://github.com/Naruu6/BodyCum/releases/download/v1.0.1/KK_BodyCum.dll) | [KK source](https://github.com/Naruu6/BodyCum/archive/refs/tags/v1.0.3.zip) |
| Koikatsu Sunshine (KKS) | 1.0.2 | [KKS_BodyCum.dll](https://github.com/Naruu6/BodyCum/releases/download/v1.0.1/KKS_BodyCum.dll) | [KKS source](https://github.com/Naruu6/BodyCum/archive/refs/tags/kks-v1.0.2.zip) |

## Get started on Koikatsu (KK)

1. Close CharaStudio and download `KK_BodyCum.dll`.
2. Put it in `BepInEx/plugins` under your Koikatsu folder.
3. Open CharaStudio and select the character you want to edit.
4. Open **Status → Juices** and use **BodyCum** to turn the effect on or off for that character.

You'll need Windows, Direct3D 11, BepInEx 5, KKAPI 1.42.1 or later, and Extended Save. See the [installation guide](docs/INSTALL.md) for links and setup.

For Sunshine, follow the [KKS installation guide](https://github.com/Naruu6/BodyCum/blob/kks/docs/INSTALL.md).

## In Studio

![CharaStudio with Status selected, Juices open, and BodyCum switched on](docs/images/status-juices-on.png)

- Pick **Off**, **x1**, or **x2** for Belly, Tongue, Hair, Accessory, and Clothes. Hair, accessories, and clothes have slot, position, and size controls.
- The pattern follows accessories and clothes as they move. Save the scene to keep their placement.

## Source and credits

BodyCum is based on ManlyMarco's [Illusion_SkinEffects](https://github.com/ManlyMarco/Illusion_SkinEffects). The code is released under [GPL-3.0](LICENSE). See the [changelog](CHANGELOG.md), [build guide](docs/BUILD.md), and [third-party notices](THIRD-PARTY-NOTICES.md).
