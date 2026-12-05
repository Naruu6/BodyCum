[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$GamePath,
    [string]$CompilerPath,
    [string]$OutputDirectory = (Join-Path $PSScriptRoot 'bin')
)

$ErrorActionPreference = 'Stop'
$GamePath = (Resolve-Path -LiteralPath $GamePath).Path
$managed = Join-Path $GamePath 'CharaStudio_Data\Managed'
$core = Join-Path $GamePath 'BepInEx\core'
$plugins = Join-Path $GamePath 'BepInEx\plugins'
$source = Join-Path $PSScriptRoot 'BodyCum'
$resources = Join-Path $source 'Resources'
$manifest = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'resource-hashes.json') -Raw | ConvertFrom-Json

if (!$CompilerPath) {
    $null = Get-Command dotnet -ErrorAction Stop
    $sdk = dotnet --list-sdks | Select-Object -Last 1
    if ($sdk -notmatch '^(\S+)\s+\[(.+)\]$') {
        throw 'Install a .NET SDK, or pass -CompilerPath to a Roslyn csc.exe or csc.dll.'
    }
    $CompilerPath = Join-Path $Matches[2] ($Matches[1] + '\Roslyn\bincore\csc.dll')
}
$CompilerPath = (Resolve-Path -LiteralPath $CompilerPath).Path

function Find-InstalledAssembly([string]$Name, [string]$RelativePath) {
    $preferred = Join-Path $plugins $RelativePath
    if (Test-Path -LiteralPath $preferred -PathType Leaf) { return $preferred }
    $copies = @(Get-ChildItem -LiteralPath $plugins -Filter $Name -File -Recurse)
    if ($copies.Count -ne 1) { throw "Expected one installed copy of $Name in BepInEx\plugins." }
    return $copies[0].FullName
}

$references = @(
    'mscorlib.dll', 'System.dll', 'System.Core.dll', 'System.IO.Compression.dll',
    'Assembly-CSharp.dll', 'Assembly-CSharp-firstpass.dll', 'UnityEngine.dll', 'UnityEngine.CoreModule.dll',
    'UnityEngine.UI.dll', 'UnityEngine.UIModule.dll', 'UnityEngine.IMGUIModule.dll',
    'UnityEngine.AssetBundleModule.dll', 'UnityEngine.AnimationModule.dll', 'UnityEngine.PhysicsModule.dll',
    'UnityEngine.InputLegacyModule.dll', 'UnityEngine.ImageConversionModule.dll', 'UnityEngine.TextRenderingModule.dll' |
        ForEach-Object { Join-Path $managed $_ }
)
$references += (Join-Path $core 'BepInEx.dll'), (Join-Path $core '0Harmony.dll')
$references += (Find-InstalledAssembly 'KKSAPI.dll' 'KKSAPI.dll'),
    (Find-InstalledAssembly 'KKS_ExtensibleSaveFormat.dll' 'KKS_BepisPlugins\KKS_ExtensibleSaveFormat.dll')

$output = New-Item -ItemType Directory -Path $OutputDirectory -Force
$dll = Join-Path $output.FullName 'KKS_BodyCum.dll'
$arguments = @('/noconfig', '/nologo', '/nostdlib+', '/target:library', '/optimize+', "/out:$dll")
$arguments += $references | ForEach-Object { '/reference:' + (Resolve-Path -LiteralPath $_).Path }
$arguments += $manifest.resources | ForEach-Object {
    $path = Join-Path $resources $_.name
    if (!(Test-Path -LiteralPath $path -PathType Leaf)) {
        throw "Missing $($_.name). Import the resources from the matching KKS release with Import-LocalResources.ps1."
    }
    '/resource:' + $path + ',BodyCum.Resources.' + $_.name
}
$arguments += Get-ChildItem -LiteralPath $source -Filter '*.cs' -File | Sort-Object Name | ForEach-Object FullName

if ([IO.Path]::GetExtension($CompilerPath) -eq '.dll') {
    & dotnet $CompilerPath @arguments 2>&1 | Where-Object { $_ -notmatch '\bwarning CS1701:' }
} else {
    & $CompilerPath @arguments 2>&1 | Where-Object { $_ -notmatch '\bwarning CS1701:' }
}
if ($LASTEXITCODE -ne 0) { throw "KKS BodyCum compilation failed (exit $LASTEXITCODE)." }
Get-FileHash -LiteralPath $dll -Algorithm SHA256
