param(
    [string]$OutputDirectory,
    [string]$PreviewImage,
    [string]$Plugin,
    [string]$GameRoot
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Common.ps1')

$repoRoot = Get-RepoRoot
if (!$Plugin) {
    $buildDir = Join-Path $repoRoot 'dist\build'
    & (Join-Path $PSScriptRoot 'Build.ps1') -OutputDirectory $buildDir -GameRoot $GameRoot
    if ($LASTEXITCODE -ne 0) { throw "Build failed with exit code $LASTEXITCODE." }
    $Plugin = Join-Path $buildDir 'MissileRoute.dll'
}
$dll = (Resolve-Path -LiteralPath $Plugin).Path

if (!$OutputDirectory) {
    $OutputDirectory = Join-Path $repoRoot 'dist\Workshop\MissileRoute'
}
if (Test-Path -LiteralPath $OutputDirectory) {
    Remove-Item -LiteralPath $OutputDirectory -Recurse -Force
}
New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null

$dllSha = Get-FileSha256 $dll
$dstDll = Join-Path $OutputDirectory 'MissileRoute.dll'
Copy-Item -LiteralPath $dll -Destination $dstDll -Force

$infoContent = @"
[Language_en]
Name=Missile Route
Description=Tactical multi-waypoint route planning, closed-loop moving-fleet tracking, realistic Harpoon tiers, and synchronized multi-axis Time-on-Target (TOT) for ship-, submarine-, and air-launched standoff cruise missiles. Click "Missile Route +" on the tactical map to plan up to 20 targets, 8 attack axes (10-360 deg sector), and dynamic datalink salvos. Requires Keel (or Anchor Chain): enable both in Mods and fully restart the game.

[Compatibility]
GreaterThanEqualToVersion=0.9.0
LessThanVersion=0.10.0
"@
[IO.File]::WriteAllText((Join-Path $OutputDirectory '_info.ini'), ($infoContent -replace "`r?`n", "`r`n"), [Text.UTF8Encoding]::new($false))

Copy-Item -LiteralPath (Join-Path $repoRoot 'LICENSE') -Destination (Join-Path $OutputDirectory 'LICENSE.txt') -Force
Copy-Item -LiteralPath (Join-Path $repoRoot 'CHANGELOG.md') -Destination (Join-Path $OutputDirectory 'CHANGELOG.md') -Force

$sumsContent = "$dllSha  MissileRoute.dll`r`n"
[IO.File]::WriteAllText((Join-Path $OutputDirectory 'SHA256SUMS.txt'), $sumsContent, [Text.UTF8Encoding]::new($false))

if ($PreviewImage) {
    if (!(Test-Path -LiteralPath $PreviewImage)) { throw "Preview image not found: $PreviewImage" }
    $ext = [IO.Path]::GetExtension($PreviewImage).ToLowerInvariant()
    if ($ext -ne '.jpg' -and $ext -ne '.jpeg' -and $ext -ne '.png') {
        throw "Preview image must be .jpg or .png (got $ext)."
    }
    Copy-Item -LiteralPath $PreviewImage -Destination (Join-Path $OutputDirectory ('preview' + $ext)) -Force
}

$actualSha = Get-FileSha256 $dstDll
if ($actualSha -ne $dllSha) { throw 'Staged DLL SHA-256 mismatch.' }

$stagedFiles = Get-ChildItem -LiteralPath $OutputDirectory -File | Sort-Object Name
Write-Output "Staged Steam Workshop folder: $OutputDirectory"
foreach ($f in $stagedFiles) {
    Write-Output ("  {0,-20} {1,10} bytes" -f $f.Name, $f.Length)
}
Write-Output ("MissileRoute.dll SHA-256: " + $actualSha)
if (!$PreviewImage) {
    Write-Output 'NOTE: Add preview.jpg (1280x720, <1 MB) before uploading to Steam Workshop.'
}
