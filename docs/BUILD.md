# Building BodyCum

Run these commands from the repository root in [PowerShell 7](https://learn.microsoft.com/en-us/powershell/scripting/install/install-powershell-on-windows). You'll need Koikatsu CharaStudio, [the runtime dependencies](INSTALL.md), and a [.NET SDK](https://dotnet.microsoft.com/en-us/download).

## Build with the release resources

Get [KK_BodyCum.dll](https://github.com/Naruu6/BodyCum/releases/latest/download/KK_BodyCum.dll) for this source version. The importer checks the DLL and its embedded resources against [resource-hashes.json](../resource-hashes.json).

```powershell
pwsh -File .\Import-LocalResources.ps1 -PluginPath 'C:\Downloads\KK_BodyCum.dll'
pwsh -File .\Build-BodyCum.ps1 -GamePath 'C:\Koikatsu'
```

Look for the result at `bin/KK_BodyCum.dll`. Your local build can have a different checksum from the release file.

## Rebuild the shaders

Shader building uses the installed Koikatsu Unity 5.6.2f1 assets, nHaruka's KKUTS v2.3 zipmod, xukmi's Vanilla Plus v1.7.2 zipmod, SB3Utility v23.1.7, and the Windows .NET Framework compiler. Import the release resources first. The build uses `HairDirectionRegions.png` and `BaseLiquidExtension.bundle` from that step.

```powershell
pwsh -File .\Build-BodyCum.ps1 -GamePath 'C:\Koikatsu' `
  -Sb3UtilityPath 'C:\Tools\SB3Utility v23.1.7' `
  -KkutsZip 'C:\Koikatsu\mods\local-KKUTS-v2.3.zipmod' `
  -XukmiZip 'C:\Koikatsu\mods\local-Vanilla Plus v1.7.2.zipmod' `
  -RebuildShaders
```

If you omit the tool and zipmod paths, the script looks under `[MODDING] Tools` and `mods` in your Koikatsu folder. The [resource notes](ASSET-PROVENANCE.md) explain where each bundle comes from.

## Use a different compiler

Pass a Roslyn `csc.exe` or `csc.dll` to `-CompilerPath`. If you already have dnSpy v6.1.5, you can use its Roslyn libraries through the included adapter.

```powershell
pwsh -File .\Build-With-Installed-Roslyn.ps1 -GamePath 'C:\Koikatsu'
```

## Release checklist

1. Confirm the version for each edition. Set it in `BodyCum/BodyCumPlugin.cs` and update the English changelog and README.
2. Build each DLL from its release branch, update `resource-hashes.json`, and test a clean resource import and rebuild. Compare the compiled code and embedded resources with the files selected for release.
3. Review the staged changes for credentials, personal data, local paths, and third-party assets. Use a GitHub noreply address for the commit.
4. Tag the matching commits with `vX.Y.Z` for KK and `kks-vX.Y.Z` for KKS. Update the shared release with both DLLs, version numbers, source links, and patch notes.
5. Download both DLLs and both tagged source archives from the public links. Verify their versions and checksums against the release files.
