param(
    [string]$OutputDirectory,
    [string]$GameRoot
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Common.ps1')

$repoRoot = Get-RepoRoot
$srcDir = Join-Path $repoRoot 'src'
if (!$OutputDirectory) {
    $OutputDirectory = Join-Path $repoRoot 'dist\build'
}

$resolvedGameRoot = Get-SeaPowerGameRoot $GameRoot
$managed = Join-Path $resolvedGameRoot 'Sea Power_Data\Managed'
$bepCore = Join-Path $resolvedGameRoot 'BepInEx\core'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'

if (!(Test-Path -LiteralPath $compiler)) {
    throw "Missing .NET Framework C# compiler: $compiler"
}
if (!(Test-Path -LiteralPath (Join-Path $bepCore 'BepInEx.dll'))) {
    throw "Missing BepInEx in game directory: $bepCore (install Keel or BepInEx 5 first)."
}

$references = @(
    (Join-Path $bepCore 'BepInEx.dll'),
    (Join-Path $bepCore '0Harmony.dll')
)
$references += @(
    'netstandard',
    'UnityEngine',
    'UnityEngine.CoreModule',
    'UnityEngine.ParticleSystemModule',
    'Unity.Mathematics',
    'UniRx',
    'Noesis.NoesisGUI',
    'Seapower-Scripts'
) | ForEach-Object { Join-Path $managed ($_ + '.dll') }

$output = Join-Path $OutputDirectory 'MissileRoute.dll'
New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null

$argsList = @(
    '/nologo',
    '/target:library',
    '/langversion:5',
    '/optimize+',
    '/codepage:65001',
    "/out:$output"
)
$argsList += $references | ForEach-Object { "/reference:$_" }
$argsList += '/resource:' + (Join-Path $srcDir 'PlannerPanel.xaml') + ',MissileRoutePlanner.Panel.xaml'
$argsList += Get-ChildItem -LiteralPath $srcDir -Filter '*.cs' -File | Sort-Object Name | ForEach-Object FullName

& $compiler @argsList
if ($LASTEXITCODE -ne 0) { throw "C# compiler exited with $LASTEXITCODE." }

$item = Get-Item -LiteralPath $output
Write-Output ("Built: {0} ({1} bytes, SHA-256: {2})" -f $item.FullName, $item.Length, (Get-FileSha256 $item.FullName))
