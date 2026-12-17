# KKS BodyCum changelog

## 1.0.3

- Hair accessory patterns now stay in place after character swaps and scene reloads.

## 1.0.2

- Semen effects applied to accessories are now retained when switching outfits or characters and appear immediately upon loading.

## 1

- Uses Sunshine's own Juices textures and aligns the pattern with both arms as in the Koikatsu reference.
- Runs on a Sunshine-only installation with the usual plugin dependencies.
- Matches the original Koikatsu reference's white color, opacity, and density for the default effect.
- Brings face highlights closer to the Koikatsu reference.
- Rebuilds the reference repeat layout for regular hair and accessories from Sunshine's own texture.
- Excludes visible eye geometry from the face effect, including when eye materials draw earlier.
- Restores the original flank pattern and Belly coverage.
- Shows hair and accessory effects on the first renderable frame after activation.
- Retains Sunshine's arm, shin, and ankle coverage.

## 1.0.1

- Fixed missing Juices coverage on arms, shins, and ankles across supported Sunshine skin shaders.

## 1.0.0

- First Koikatsu Sunshine CharaStudio release. Open Status → Juices to use BodyCum.
- The stock Sunshine skin effect follows the skin depth so that it respects clothing cutouts.
- Supports the BepInEx and KKSAPI setup in the Sunshine R13 installation used for testing. Checked scene reloads, FK, and character scaling in Studio.
- Setting body-effect opacity to zero restores the original skin rendering.
