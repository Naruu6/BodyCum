# Building KKS BodyCum

Use PowerShell 7, a .NET SDK with Roslyn, and a Koikatsu Sunshine installation with the [runtime dependencies](INSTALL.md).

1. Download [KKS_BodyCum.dll](https://github.com/Naruu6/BodyCum/releases/download/v1.0.1/KKS_BodyCum.dll) for this source version.
2. Import the DLL's rendering resources and build from the repository root.

```powershell
pwsh -File .\Import-LocalResources.ps1 -PluginPath 'C:\Downloads\KKS_BodyCum.dll'
pwsh -File .\Build-BodyCum.ps1 -GamePath 'C:\KoikatsuSunshine'
```

The result is `bin/KKS_BodyCum.dll`. The importer verifies the downloaded DLL and each resource against [resource-hashes.json](../resource-hashes.json). A local build can have a different DLL checksum.

To select a compiler explicitly, pass `-CompilerPath` with a Roslyn `csc.dll` or `csc.exe`. The shader sources are in [ShaderBuild](../ShaderBuild). See [Rendering resources](ASSET-PROVENANCE.md) for the bundled assets.
