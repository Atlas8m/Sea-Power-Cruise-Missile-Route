function Get-RepoRoot {
    Split-Path $PSScriptRoot -Parent
}

function Get-SeaPowerGameRoot([string]$Override) {
    if ($Override) {
        if (!(Test-Path -LiteralPath (Join-Path $Override 'Sea Power_Data\Managed\Seapower-Scripts.dll'))) {
            throw "Invalid Sea Power directory: $Override (missing Sea Power_Data\Managed\Seapower-Scripts.dll)."
        }
        return (Resolve-Path -LiteralPath $Override).Path
    }
    if ($env:SEA_POWER_GAME_ROOT) {
        return $env:SEA_POWER_GAME_ROOT
    }

    $candidates = New-Object System.Collections.Generic.List[string]
    try {
        $steamPath = (Get-ItemProperty -Path 'HKCU:\Software\Valve\Steam' -Name SteamPath -ErrorAction SilentlyContinue).SteamPath
        if ($steamPath) {
            $steamRoot = $steamPath -replace '/', '\'
            $candidates.Add((Join-Path $steamRoot 'steamapps\common\Sea Power'))
            $vdf = Join-Path $steamRoot 'steamapps\libraryfolders.vdf'
            if (Test-Path -LiteralPath $vdf) {
                $content = Get-Content -LiteralPath $vdf -Raw -ErrorAction SilentlyContinue
                foreach ($m in [regex]::Matches($content, '"path"\s+"([^"]+)"')) {
                    $lib = $m.Groups[1].Value -replace '\\\\', '\'
                    $candidates.Add((Join-Path $lib 'steamapps\common\Sea Power'))
                }
            }
        }
    } catch { }

    foreach ($fallback in @(
        'C:\Program Files (x86)\Steam\steamapps\common\Sea Power',
        'D:\SteamLibrary\steamapps\common\Sea Power',
        'E:\SteamLibrary\steamapps\common\Sea Power'
    )) {
        $candidates.Add($fallback)
    }

    foreach ($dir in ($candidates | Select-Object -Unique)) {
        if (Test-Path -LiteralPath (Join-Path $dir 'Sea Power_Data\Managed\Seapower-Scripts.dll')) {
            return $dir
        }
    }

    throw 'Could not locate Sea Power automatically. Set $env:SEA_POWER_GAME_ROOT or pass -GameRoot <path>.'
}

function Get-SeaPowerWorkshopRoot([string]$GameRoot) {
    if ($env:SEA_POWER_WORKSHOP_ROOT) {
        return $env:SEA_POWER_WORKSHOP_ROOT
    }
    if ($GameRoot) {
        $commonDir = Split-Path $GameRoot -Parent
        $steamAppsDir = Split-Path $commonDir -Parent
        $derived = Join-Path $steamAppsDir 'workshop\content\1286220'
        if (Test-Path -LiteralPath $derived) {
            return $derived
        }
    }
    return ''
}

function Get-FileSha256([string]$Path) {
    (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()
}
