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
    Assert-GameMethod 'SeaPower.SeekerBase' 'CheckMemorizedTarget' @()
    Assert-GameMethod 'SeaPower.SeekerBase' 'isValidTarget' @('SeaPower.ObjectBase')
    Assert-GameMethod 'SeaPower.Taskforce' 'RelationshipTo' @('SeaPower.Taskforce')
    Assert-GameMethod 'SeaPower.Missile' 'ChangeToTerminalState' @()

    # Verify every Harmony patch handler's injected parameter names match the exact game method parameter names!
    function Assert-HarmonyParamNames([string]$gameTypeName, [string]$gameMethodName, [string[]]$gameParamTypes, [string]$patchMethodName) {
        $gt = $gameAsm.MainModule.GetType($gameTypeName)
        $gm = $gt.Methods | Where-Object {
            $_.Name -eq $gameMethodName -and $_.Parameters.Count -eq $gameParamTypes.Count -and
            $(
                $ok = $true
                for ($i = 0; $i -lt $gameParamTypes.Count; $i++) {
                    if ($_.Parameters[$i].ParameterType.FullName -ne $gameParamTypes[$i]) { $ok = $false; break }
                }
                $ok
            )
        } | Select-Object -First 1
        $pt = $pluginAsm.MainModule.GetType('MissileRoutePlanner.RouteGuidancePatches')
        $pm = $pt.Methods | Where-Object Name -eq $patchMethodName | Select-Object -First 1
        if (!$gm -or !$pm) { throw "Missing game/patch method for Harmony param check: $patchMethodName" }
        $gameParamNames = @($gm.Parameters | ForEach-Object Name)
        foreach ($p in $pm.Parameters) {
            if ($p.Name -match '^__') { continue }
            if ($gameParamNames -notcontains $p.Name) {
                throw "Harmony parameter mismatch in $patchMethodName : '$($p.Name)' not in $gameTypeName::$gameMethodName($($gameParamNames -join ', '))"
            }
        }
    }
    Assert-HarmonyParamNames 'SeaPower.Missile' 'Container_Launch' @('SeaPower.ObjectBase','UnityEngine.Vector3','UnityEngine.Vector3','SeaPower.WeaponSystem') 'OnMissileLaunched'
    Assert-HarmonyParamNames 'SeaPower.Missile/MaintainHeight' 'takeAction' @('SeaPower.Missile') 'BeforeMaintainHeight'
    Assert-HarmonyParamNames 'SeaPower.Missile/MaintainHeight' 'takeAction' @('SeaPower.Missile') 'AfterMaintainHeight'
    Assert-HarmonyParamNames 'SeaPower.Missile' 'changeState' @('SeaPower.Missile/State') 'BeforeChangeState'
    Assert-HarmonyParamNames 'SeapowerUI.ViewModels.WeaponContactViewModel' 'set_LineToTarget' @('System.Collections.Generic.List`1<SeaPower.GeoPosition>') 'BeforeSetLineToTarget'
    Assert-HarmonyParamNames 'SeaPower.Missile' 'SaveStateToFile' @('SeaPower.IniHandler','System.String','System.Boolean') 'AfterMissileSave'
    Assert-HarmonyParamNames 'SeaPower.Missile' 'LoadStateFromFile' @('SeaPower.IniHandler','System.String','System.Boolean') 'AfterMissileLoad'
    Assert-HarmonyParamNames 'SeaPower.EngageTask' 'SaveStateToFile' @('SeaPower.IniHandler','System.String') 'AfterEngageTaskSave'
    Assert-HarmonyParamNames 'SeaPower.EngageTask' 'CreateFromFile' @('SeaPower.IniHandler','System.String','SeaPower.ObjectBase') 'AfterEngageTaskLoad'
    Assert-HarmonyParamNames 'SeaPower.AmmunitionParameters' 'loadWeaponParameters' @('SeaPower.IniHandler') 'AfterLoadWeaponParameters'
    Assert-HarmonyParamNames 'SeaPower.SeekerBase' 'isValidTarget' @('SeaPower.ObjectBase') 'AfterSeekerIsValidTarget'
    Write-Output 'PASS all Harmony patch parameter names match Seapower-Scripts.dll signatures'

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

    # Verify LRASM cooperative ATR/WDL ABI & strict Fog-of-War static guard (never reads Globals._enemyTaskforce).
    $compType = $gameAsm.MainModule.GetType('SeaPower.Compartments')
    $obType = $gameAsm.MainModule.GetType('SeaPower.ObjectBase')
    $obpType = $gameAsm.MainModule.GetType('SeaPower.ObjectBaseParameters')
    $relType = $gameAsm.MainModule.GetType('SeaPower.RelationsState')
    $missileType = $gameAsm.MainModule.GetType('SeaPower.Missile')
    if (!($sbType.Fields | Where-Object Name -eq '_sensorEchoesInRange') -or
        !($sbType.Fields | Where-Object Name -eq '_lockedOnCountermeasure') -or
        !($sbType.Fields | Where-Object Name -eq '_firstLockedOnTarget') -or
        !($sbType.Fields | Where-Object Name -eq '_lockedOnTarget') -or
        !($compType.Fields | Where-Object Name -eq '_displacement') -or
        !($compType.Fields | Where-Object Name -eq '_isSinking') -or
        !($compType.Fields | Where-Object Name -eq '_capSized') -or
        !($compType.Properties | Where-Object Name -eq 'IntegrityPercentage') -or
        !($obType.Fields | Where-Object Name -eq '_obp') -or
        !($obpType.Properties | Where-Object Name -eq '_missilesToSaturateValue') -or
        !($obpType.Properties | Where-Object Name -eq '_isCivilian') -or
        !($obpType.Fields | Where-Object Name -eq '_unitRoles') -or
        !($tfType.Properties | Where-Object Name -eq 'Side') -or
        !($tfType.Properties | Where-Object Name -eq 'IsCivilian') -or
        !($relType) -or !($relType.Fields | Where-Object Name -eq 'Hostile') -or
        !($vehType.Properties | Where-Object Name -eq 'KnownUnityPosition') -or
        !($wbType.Fields | Where-Object Name -eq '_targetLost') -or
        !($wbType.Fields | Where-Object Name -eq '_targetLostTime') -or
        !($wbType.Properties | Where-Object Name -eq 'ConnectionLost') -or
        !($wbType.Properties | Where-Object Name -eq 'ConnectionLostForever') -or
        !($missileType.Fields | Where-Object Name -eq '<state>k__BackingField') -or
        !($ptType.Properties | Where-Object Name -eq 'Vehicles')) {
        throw 'Missing expected game ABI fields/properties for LRASM cooperative ATR/WDL target classification and BDA.'
    }
    Write-Output 'PASS game ABI verified: SeekerBase echoes/ECM/isValidTarget, Compartments sinking, RelationsState.Hostile, Vehicle.KnownUnityPosition, WeaponBase recovery & Missile.<state>'

    $liveWdlType = $pluginAsm.MainModule.GetType('MissileRoutePlanner.LiveLrasmWdlAdapter')
    $hostileCalls = Get-CalledMethods $liveWdlType 'IsHostileTaskforce'
    if ($hostileCalls -notcontains 'SeaPower.RelationsState SeaPower.Taskforce::RelationshipTo(SeaPower.Taskforce)') {
        throw 'LiveLrasmWdlAdapter.IsHostileTaskforce must evaluate Taskforce.RelationshipTo for multi-side [Sides] missions.'
    }
    Write-Output 'PASS LiveLrasmWdlAdapter.IsHostileTaskforce uses Taskforce.RelationshipTo (supports custom [Sides] missions)'

    $wdlCollectCalls = Get-CalledMethods $liveWdlType 'CollectDetectedTargets'
    $wdlCollectMethod = $liveWdlType.Methods | Where-Object Name -eq 'CollectDetectedTargets'
    $wdlCollectFields = $wdlCollectMethod.Body.Instructions.Operand | Where-Object { $_ -is [Mono.Cecil.FieldReference] } | ForEach-Object FullName
    if (($wdlCollectFields -notcontains 'System.Collections.Generic.List`1<SeaPower.SensorEcho> SeaPower.SeekerBase::_sensorEchoesInRange') -or
        ($wdlCollectCalls -notcontains 'System.Collections.ObjectModel.ObservableCollection`1<SeaPower.Vehicle> SeaPower.PlottingTable::get_Vehicles()') -or
        ($wdlCollectCalls -notcontains 'System.Boolean SeaPower.Vehicle::get_HasLiveTrack()') -or
        ($wdlCollectCalls -notcontains 'System.Nullable`1<UnityEngine.Vector3> SeaPower.Vehicle::get_KnownUnityPosition()') -or
        ($wdlCollectFields -contains 'SeaPower.Taskforce SeaPower.Globals::_enemyTaskforce')) {
        throw 'LiveLrasmWdlAdapter.CollectDetectedTargets must enforce Fog of War via seeker echoes and blue PlottingTable tracks only.'
    }
    Write-Output 'PASS LiveLrasmWdlAdapter enforces Fog of War via SeekerBase._sensorEchoesInRange & PlottingTable.Vehicles (HasLiveTrack / KnownUnityPosition) only'
} finally {
    $pluginAsm.Dispose()
    $gameAsm.Dispose()
}
