# Rendering resources

BodyCum reads the body mask from the installed game while Studio is running. The DLL also ships with the following resources.

| Resource | Where it comes from |
| --- | --- |
| `BaseLiquidExtension.bundle` | Pattern, normal map, and mask from Base Liquid Extension v1.1 by ymgpt |
| `CustomJuiceColor.KkutsTessProjection.bundle` | KKUTS tessellation programs with the BodyCum skin projection shader |
| `CustomJuiceColor.bundle` | Modified native Koikatsu skin shader data |
| `CustomJuiceColor.KKUTS_Tess.bundle` | Modified tessellation shader data from the installed KKUTS 2.5.1B archive |
| `CustomJuiceColor.Hair.bundle` | BodyCum projection HLSL packaged with the Unity 5.6 shader serialization template |
| CustomJuiceColor.KksSkin.bundle | BodyCum skin projection HLSL with an equal-depth pass for native Sunshine skin, serialized using the Unity 5.6 template |
| `CustomJuiceColor.Skin.bundle` | BodyCum skin projection HLSL packaged with the Unity 5.6 shader serialization template |
| `CustomJuiceColor.BustBake.bundle` | BodyCum pattern remapping HLSL packaged with the Unity 5.6 shader serialization template |
| `CustomJuiceColor.XukmiTess.bundle` | The vertex, hull, and domain programs shared by [xukmi's Skin Plus Tess and Skin Plus Tess Reflect](https://github.com/xukmi/KKShadersPlus), packaged from Vanilla Plus 1.7.2 with BodyCum's skin overlay pixel program. The MIT license is included with the DLL. |
| `KKShadersPlus-LICENSE.txt` | [MIT license for xukmi's KKShadersPlus](https://github.com/xukmi/KKShadersPlus/blob/main/LICENSE) |
| `HairDirectionRegions.png` | BodyCum lookup image for two rotated regions of the body mask |

The game and KKUTS shader data carry their own terms. Redistribution permission for the modified bundles has yet to be verified.

See [resource-hashes.json](../resource-hashes.json) for file sizes and checksums, or the [build guide](BUILD.md) for the local build steps.
