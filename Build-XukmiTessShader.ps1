[CmdletBinding()]
param(
    [string]$GamePath = 'C:\Koikatsu',
    [string]$Sb3UtilityPath,
    [string]$XukmiZip,
    [string]$OutputPath = (Join-Path $PSScriptRoot 'BodyCum\Resources\CustomJuiceColor.XukmiTess.bundle')
)

$ErrorActionPreference = 'Stop'
if (!$Sb3UtilityPath) {
    $Sb3UtilityPath = Join-Path $GamePath '[MODDING] Tools\SB3Utility v23.1.7'
}
$Sb3UtilityPath = (Resolve-Path -LiteralPath $Sb3UtilityPath).Path
if (!$XukmiZip) {
    $installed = @(Get-ChildItem -LiteralPath (Join-Path $GamePath 'mods') -Filter '*Vanilla Plus v1.7.2.zipmod' -File -Recurse)
    if ($installed.Count -ne 1) { throw 'Pass the installed xukmi Vanilla Plus v1.7.2 archive with -XukmiZip.' }
    $XukmiZip = $installed[0].FullName
}
$build = Join-Path $PSScriptRoot 'obj\XukmiTessShader'
$tools = Join-Path $PSScriptRoot 'ShaderBuild'
New-Item -ItemType Directory -Path $build, (Split-Path -Parent ([IO.Path]::GetFullPath($OutputPath))) -Force | Out-Null
$pack = Join-Path $build 'PackXukmiTessShader.exe'
$inputBundle = Join-Path $build 'vanillaplus.unity3d'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = [IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $XukmiZip).Path)
try {
    $entry = $zip.GetEntry('abdata/chara/xukmi/shaders/vanillaplus.unity3d')
    if (!$entry) { throw 'The xukmi shader bundle is missing from the Vanilla Plus archive.' }
    [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $inputBundle, $true)
} finally {
    $zip.Dispose()
}
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$refs = 'SB3Utility.dll', 'LZ4.dll', 'plugins\UnityBase.dll', 'plugins\SB3UtilityPP.dll' |
    ForEach-Object { '/reference:' + (Resolve-Path -LiteralPath (Join-Path $Sb3UtilityPath $_)).Path }
$sources = 'Dxbc.cs', 'ShaderBundleWriter.cs', 'PackedShaderPrograms.cs', 'PackHairShader.cs', 'PackXukmiTessShader.cs' |
    ForEach-Object { Join-Path $tools $_ }
& $compiler /nologo /platform:x64 /optimize+ /main:PackXukmiTessShader "/out:$pack" @refs @sources
if ($LASTEXITCODE) { throw 'Could not compile the xukmi shader packer.' }
& $pack $Sb3UtilityPath $inputBundle (Join-Path $tools 'SkinJuiceProjection.hlsl') $OutputPath
if ($LASTEXITCODE) { throw 'Could not build the xukmi Tess projection bundle.' }
Get-FileHash -LiteralPath $OutputPath -Algorithm SHA256
