# Building KKS BodyCum

Use PowerShell 7, a .NET SDK with Roslyn, and a Koikatsu Sunshine installation with the [runtime dependencies](INSTALL.md).

1. Download [KKS_BodyCum.dll](https://github.com/Naruu6/BodyCum/releases/latest/download/KKS_BodyCum.dll) for this source version.
2. Import the DLL's rendering resources and build from the repository root.

```powershell
pwsh -File .\Import-LocalResources.ps1 -PluginPath 'C:\Downloads\KKS_BodyCum.dll'
pwsh -File .\Build-BodyCum.ps1 -GamePath 'C:\KoikatsuSunshine'
```

The result is `bin/KKS_BodyCum.dll`. The importer verifies the downloaded DLL and each resource against [resource-hashes.json](../resource-hashes.json). A local build can have a different DLL checksum.

To select a compiler explicitly, pass `-CompilerPath` with a Roslyn `csc.dll` or `csc.exe`. The shader sources are in [ShaderBuild](../ShaderBuild). See [Rendering resources](ASSET-PROVENANCE.md) for the bundled assets.

## Release checklist

1. Confirm the version for each edition. Set it in `BodyCum/BodyCumPlugin.cs` and update the English changelog and README.
2. Build each DLL from its release branch, update `resource-hashes.json`, and test a clean resource import and rebuild. Compare the compiled code and embedded resources with the files selected for release.
3. Review the staged changes for credentials, personal data, local paths, and third-party assets. Use a GitHub noreply address for the commit.
4. Tag the matching commits with `vX.Y.Z` for KK and `kks-vX.Y.Z` for KKS. Update the shared release with both DLLs, version numbers, source links, and patch notes.
5. Download both DLLs and both tagged source archives from the public links. Verify their versions and checksums against the release files.
