param(
    [string]$Plugin,
    [string]$GameRoot
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Common.ps1')

$repoRoot = Get-RepoRoot
$resolvedGameRoot = Get-SeaPowerGameRoot $GameRoot
$workshopRoot = Get-SeaPowerWorkshopRoot $resolvedGameRoot
$managed = Join-Path $resolvedGameRoot 'Sea Power_Data\Managed'
$core = Join-Path $resolvedGameRoot 'BepInEx\core'
$nativePlugins = Join-Path $resolvedGameRoot 'Sea Power_Data\Plugins\x86_64'
$stockAmmo = Join-Path $resolvedGameRoot 'Sea Power_Data\StreamingAssets\original\ammunition'
$rsaAmmo = if ($workshopRoot) { Join-Path $workshopRoot '3413868677\ammunition' } else { '' }
$autoTotDll = if ($workshopRoot) { Join-Path $workshopRoot '3789793270\AutoTOT.dll' } else { '' }
$satcomDll = if ($workshopRoot) { Join-Path $workshopRoot '3784474738\SATCOM.dll' } else { '' }

$tempDir = Join-Path $repoRoot 'temp\test-artifacts'
New-Item -ItemType Directory -Path $tempDir -Force | Out-Null

if (!$Plugin) {
    $buildDir = Join-Path $repoRoot 'temp\test-build'
    & (Join-Path $PSScriptRoot 'Build.ps1') -OutputDirectory $buildDir -GameRoot $resolvedGameRoot
    if ($LASTEXITCODE -ne 0) { throw "Build failed with exit code $LASTEXITCODE." }
    $Plugin = Join-Path $buildDir 'MissileRoute.dll'
}
$pluginPath = (Resolve-Path -LiteralPath $Plugin).Path

$project = Join-Path $repoRoot 'tests\RoutePlannerChecks.csproj'
& dotnet build $project --artifacts-path $tempDir --configuration Release "-p:GameManaged=$managed" "-p:BepCore=$core" --nologo --verbosity quiet
if ($LASTEXITCODE -ne 0) { throw "Test compiler exited with $LASTEXITCODE." }

$runner = Join-Path $tempDir 'bin\RoutePlannerChecks\release\RoutePlannerChecks.dll'
& dotnet $runner $pluginPath $managed $core $nativePlugins $stockAmmo $rsaAmmo $autoTotDll $satcomDll
if ($LASTEXITCODE -ne 0) { throw "Route planner checks exited with $LASTEXITCODE." }

# Static Mono.Cecil ABI & Fog-of-War verification against installed Seapower-Scripts.dll.
Add-Type -LiteralPath (Join-Path $core 'Mono.Cecil.dll')
$gameAsm = [Mono.Cecil.AssemblyDefinition]::ReadAssembly((Join-Path $managed 'Seapower-Scripts.dll'))
$pluginAsm = [Mono.Cecil.AssemblyDefinition]::ReadAssembly($pluginPath)
try {
    function Assert-GameMethod([string]$typeName, [string]$methodName, [string[]]$paramTypes) {
        $t = $gameAsm.MainModule.GetType($typeName)
        if (!$t) { throw "Missing game type: $typeName" }
        $match = $t.Methods | Where-Object {
            $_.Name -eq $methodName -and $_.Parameters.Count -eq $paramTypes.Count -and
            $(
                $ok = $true
                for ($i = 0; $i -lt $paramTypes.Count; $i++) {
                    if ($_.Parameters[$i].ParameterType.FullName -ne $paramTypes[$i]) { $ok = $false; break }
                }
                $ok
            )
        }
        if (!$match) { throw "Missing game method signature: $typeName::$methodName($($paramTypes -join ', '))" }
        Write-Output "PASS game signature verified: $typeName::$methodName"
    }

    Assert-GameMethod 'SeaPower.Missile' 'Container_Launch' @('SeaPower.ObjectBase','UnityEngine.Vector3','UnityEngine.Vector3','SeaPower.WeaponSystem')
    Assert-GameMethod 'SeaPower.Missile' 'OnFixedUpdate' @()
    Assert-GameMethod 'SeaPower.Missile' 'PerformMoveForward' @('UnityEngine.Vector3')
    Assert-GameMethod 'SeaPower.Missile' 'CalcEstimatedTargetPosition' @()
    Assert-GameMethod 'SeaPower.Missile' 'CalculateInterceptAimPoint' @()
    Assert-GameMethod 'SeaPower.Missile/MaintainHeight' 'takeAction' @('SeaPower.Missile')
    Assert-GameMethod 'SeaPower.Missile' 'changeState' @('SeaPower.Missile/State')
    Assert-GameMethod 'SeaPower.Missile' 'JoinOrCreateMissileGroup' @()
    Assert-GameMethod 'SeaPower.WeaponSystem' 'ReturnEngageTask' @('System.Boolean')
    Assert-GameMethod 'SeapowerUI.ViewModels.WeaponContactViewModel' 'set_LineToTarget' @('System.Collections.Generic.List`1<SeaPower.GeoPosition>')
    Assert-GameMethod 'SeaPower.Missile' 'SaveStateToFile' @('SeaPower.IniHandler','System.String','System.Boolean')
    Assert-GameMethod 'SeaPower.Missile' 'LoadStateFromFile' @('SeaPower.IniHandler','System.String','System.Boolean')
    Assert-GameMethod 'SeaPower.EngageTask' 'SaveStateToFile' @('SeaPower.IniHandler','System.String')
    Assert-GameMethod 'SeaPower.EngageTask' 'CreateFromFile' @('SeaPower.IniHandler','System.String','SeaPower.ObjectBase')
    Assert-GameMethod 'SeaPower.AmmunitionParameters' 'loadWeaponParameters' @('SeaPower.IniHandler')

    function Get-CalledMethods($type, [string]$name) {
        $m = $type.Methods | Where-Object Name -eq $name
        $m.Body.Instructions.Operand | Where-Object { $_ -is [Mono.Cecil.MethodReference] } | ForEach-Object FullName
    }
    $mapType = $gameAsm.MainModule.GetType('SeapowerUI.ViewModels.SceneMapViewModel')
    $selectionType = $gameAsm.MainModule.GetType('SeaPower.RenderPosition')
    $ctxType = $pluginAsm.MainModule.GetType('MissileRoutePlanner.LivePlannerContext')
    $nativeUpdate = Get-CalledMethods $mapType 'Update'
    $nativeAlias = Get-CalledMethods $selectionType 'getSelectedObject'
    $pluginRefresh = Get-CalledMethods $ctxType 'RefreshSelection'
    $prop = 'SeaPower.ObjectBase SeaPower.RenderPosition::get_SelectedObject()'
    if (($nativeUpdate -notcontains 'SeaPower.ObjectBase SeaPower.RenderPosition::getSelectedObject()') -or
        ($nativeAlias -notcontains $prop) -or ($pluginRefresh -notcontains $prop)) {
        throw 'Selection property mismatch between tactical map and Missile Route.'
    }
    Write-Output 'PASS selection reads the same RenderPosition.SelectedObject property as the tactical map'

    $catalogType = $pluginAsm.MainModule.GetType('MissileRoutePlanner.TomahawkCatalog')
    $collectCalls = Get-CalledMethods $catalogType 'CollectAvailableTomahawks'
    if (($collectCalls -notcontains 'UniRx.ReactiveDictionary`2<System.String,System.Int32> SeaPower.ObjectBase::get_AmmunitionAmountDictionary()') -or
        ($collectCalls -contains 'System.Collections.Generic.Dictionary`2<System.String,System.Int32> SeaPower.ObjectBase::GetAllAvailableAmmo()')) {
        throw 'TomahawkCatalog must read AmmunitionAmountDictionary (ammo file IDs), not GetAllAvailableAmmo.'
    }
    Write-Output 'PASS TomahawkCatalog reads AmmunitionAmountDictionary keyed by real ammo file IDs'

    $scanCalls = Get-CalledMethods $ctxType 'ScanKnownUnits'
    if ($scanCalls -contains 'System.Boolean SeapowerUI.MapUnitViewModel::get_ScreenVisible()') {
        throw 'LivePlannerContext must not filter 2D tactical map contacts by 3D camera ScreenVisible.'
    }
    Write-Output 'PASS LivePlannerContext picks 2D tactical map contacts without 3D ScreenVisible filtering'

    $fleetMethod = $catalogType.Methods | Where-Object Name -eq 'CollectFriendlyTomahawkLaunchers'
    $fleetFields = $fleetMethod.Body.Instructions.Operand | Where-Object { $_ -is [Mono.Cecil.FieldReference] } | ForEach-Object FullName
    if (($fleetFields -notcontains 'SeaPower.Taskforce SeaPower.Globals::_playerTaskforce') -or
        ($fleetFields -notcontains 'System.Collections.Generic.List`1<SeaPower.ObjectBase> SeaPower.Taskforce::_taskforceVessels') -or
        ($fleetFields -notcontains 'System.Collections.Generic.List`1<SeaPower.ObjectBase> SeaPower.Taskforce::_taskforceSubmarines') -or
        ($fleetFields -notcontains 'System.Collections.Generic.List`1<SeaPower.ObjectBase> SeaPower.Taskforce::_taskforceAircraft')) {
        throw 'TomahawkCatalog.CollectFriendlyTomahawkLaunchers must enumerate Globals._playerTaskforce vessels, submarines, and aircraft.'
    }
    Write-Output 'PASS TomahawkCatalog enumerates friendly vessels, submarines, and aircraft from Globals._playerTaskforce'

    $patchesType = $pluginAsm.MainModule.GetType('MissileRoutePlanner.RouteGuidancePatches')
    $afterCalc = $patchesType.Methods | Where-Object Name -eq 'AfterCalcEstimatedTargetPosition'
    $afterCalcWrites = $afterCalc.Body.Instructions | Where-Object { $_.OpCode.Name -eq 'stfld' } | ForEach-Object { $_.Operand.FullName }
    if ($afterCalcWrites -contains 'UnityEngine.Vector3 SeaPower.Missile::_lastKnownTargetVelocity') {
        throw 'AfterCalcEstimatedTargetPosition must not overwrite Missile::_lastKnownTargetVelocity.'
    }
    Write-Output 'PASS AfterCalcEstimatedTargetPosition preserves Missile::_lastKnownTargetVelocity for MCC=None dead-reckoning'

    $onLaunched = $patchesType.Methods | Where-Object Name -eq 'OnMissileLaunched'
    $onLaunchedWrites = $onLaunched.Body.Instructions | Where-Object { $_.OpCode.Name -eq 'stfld' } | ForEach-Object { $_.Operand.FullName }
    if ($onLaunchedWrites -contains 'System.Boolean SeaPower.Missile::_wasInMissileGroup') {
        throw 'OnMissileLaunched must not set Missile::_wasInMissileGroup; block Missile::JoinOrCreateMissileGroup via Harmony prefix instead.'
    }
    Write-Output 'PASS OnMissileLaunched does not clobber Missile::_wasInMissileGroup (AGM-158C seeker activation preserved)'

    $acType = $gameAsm.MainModule.GetType('SeaPower.Aircraft')
    $wbType = $gameAsm.MainModule.GetType('SeaPower.WeaponBase')
    $mccType = $gameAsm.MainModule.GetType('SeaPower.AmmunitionParameters/MidCourseCorrection')
    $apType = $gameAsm.MainModule.GetType('SeaPower.AmmunitionParameters')
    $sbType = $gameAsm.MainModule.GetType('SeaPower.SeekerBase')
    $tfType = $gameAsm.MainModule.GetType('SeaPower.Taskforce')
    $ptType = $gameAsm.MainModule.GetType('SeaPower.PlottingTable')
    $vehType = $gameAsm.MainModule.GetType('SeaPower.Vehicle')
    if (!($acType.Fields | Where-Object Name -eq '_isInFlight') -or
        !($wbType.Fields | Where-Object Name -eq '_lostGuidanceTime') -or
        !($wbType.Properties | Where-Object Name -eq 'InitialTargetGeoPosition') -or
        !($wbType.Properties | Where-Object Name -eq 'AimPointGeoPosition') -or
        !($wbType.Properties | Where-Object Name -eq 'EstimatedInterceptTargetGeoPosition') -or
        !($mccType.Methods | Where-Object Name -eq 'get_IsNone') -or
        !($mccType.Fields | Where-Object Name -eq 'Datalink') -or
        !($apType.Fields | Where-Object Name -eq '_ammunitionFileName') -or
        !($apType.Fields | Where-Object Name -eq '_sharedSensorLink') -or
        !($apType.Fields | Where-Object Name -eq '_requiresGuidance') -or
        !($apType.Fields | Where-Object Name -eq '_seaSkimmingStartDistToTargetUnity') -or
        !($apType.Fields | Where-Object Name -eq '_currentMinFlightAltUnity') -or
        !($apType.Properties | Where-Object Name -eq 'IsSharedMaster') -or
        !($sbType.Fields | Where-Object Name -eq '_activationTime') -or
        !($sbType.Fields | Where-Object Name -eq '_strongestSensorEcho') -or
        !($tfType.Fields | Where-Object Name -eq 'PlottingTable') -or
        !($ptType.Methods | Where-Object Name -eq 'VehicleForObject') -or
        !($vehType.Methods | Where-Object Name -eq 'get_HasLiveTrack') -or
        !($vehType.Properties | Where-Object Name -eq 'Position') -or
        !($vehType.Properties | Where-Object Name -eq 'UnityVelocityVector')) {
        throw 'Missing expected game ABI fields/methods for aircraft flight state, seeker activation, search altitude floor, or blue-side PlottingTable FoW track.'
    }
    Write-Output 'PASS game ABI verified: Aircraft, WeaponBase, MidCourseCorrection, SeekerBase, AmmunitionParameters, Taskforce.PlottingTable & Vehicle.HasLiveTrack'

    $liveDynType = $pluginAsm.MainModule.GetType('MissileRoutePlanner.LiveDynamicPackageAdapter')
    $trackCalls = Get-CalledMethods $liveDynType 'TryQueryPlayerTrack'
    $trackMethod = $liveDynType.Methods | Where-Object Name -eq 'TryQueryPlayerTrack'
    $trackFields = $trackMethod.Body.Instructions.Operand | Where-Object { $_ -is [Mono.Cecil.FieldReference] } | ForEach-Object FullName
    if (($trackCalls -notcontains 'SeaPower.Vehicle SeaPower.PlottingTable::VehicleForObject(SeaPower.ObjectBase)') -or
        ($trackCalls -notcontains 'System.Boolean SeaPower.Vehicle::get_HasLiveTrack()') -or
        ($trackFields -contains 'SeaPower.GeoPosition SeaPower.ObjectBase::_geoPosition')) {
        throw 'LiveDynamicPackageAdapter.TryQueryPlayerTrack must enforce blue-side Fog of War via PlottingTable.VehicleForObject and Vehicle.HasLiveTrack.'
    }
    Write-Output 'PASS LiveDynamicPackageAdapter enforces blue-side Fog of War via PlottingTable.VehicleForObject & Vehicle.HasLiveTrack'
} finally {
    $pluginAsm.Dispose()
    $gameAsm.Dispose()
}
