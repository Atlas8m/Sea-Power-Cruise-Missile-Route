using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using SeaPower;
using SeapowerUI.ViewModels;
using UnityEngine;

namespace MissileRoutePlanner
{
    internal static class RouteGuidancePatches
    {
        private const string HarmonyId = "com.atlas8m.seapower.missileroute";
        private static Harmony harmony;
        private static bool installed;

        internal static bool EnableRsaAirDatalinkCompat = true;
        internal static bool EnableRsaLrasmSearchAltCompat = true;
        internal static bool VerboseLogging = false;
        internal static bool BypassHoldForWdlRetask = false;

        private sealed class MaintainHeightState
        {
            internal bool Overridden;
            internal GeoPosition OriginalIntercept;
        }

        private sealed class ReturnTaskState
        {
            internal TaskRouteBinding Binding;
            internal EngageTask OriginalTask;
            internal bool BypassChanged;
            internal bool PreviousBypass;
        }

        private sealed class SpeedTrimState
        {
            internal bool Applied;
            internal bool OriginalInGroup;
            internal float OriginalGroupVelocity;
        }

        private sealed class InterceptAimState
        {
            internal bool Overridden;
            internal Vector3 OriginalTargetVelocity;
        }

        internal static bool Install(Action<string> logInfo, Action<string> logError)
        {
            if (installed) return true;
            harmony = new Harmony(HarmonyId);
            try
            {
                PatchMethod(
                    AccessTools.DeclaredMethod(typeof(Missile), "Container_Launch",
                        new Type[] { typeof(ObjectBase), typeof(Vector3), typeof(Vector3), typeof(WeaponSystem) }),
                    null,
                    new HarmonyMethod(typeof(RouteGuidancePatches), "OnMissileLaunched"),
                    null);

                PatchMethod(
                    AccessTools.DeclaredMethod(typeof(Missile), "OnFixedUpdate"),
                    new HarmonyMethod(typeof(RouteGuidancePatches), "BeforeMissileFixedUpdate"),
                    null,
                    null);

                PatchMethod(
                    AccessTools.DeclaredMethod(typeof(Missile), "PerformMoveForward",
                        new Type[] { typeof(Vector3) }),
                    new HarmonyMethod(typeof(RouteGuidancePatches), "BeforePerformMoveForward"),
                    null,
                    new HarmonyMethod(typeof(RouteGuidancePatches), "AfterPerformMoveForward"));

                var lowCalcPostfix = new HarmonyMethod(typeof(RouteGuidancePatches), "AfterCalcEstimatedTargetPosition");
                lowCalcPostfix.priority = Priority.Low;
                PatchMethod(
                    AccessTools.DeclaredMethod(typeof(Missile), "CalcEstimatedTargetPosition"),
                    null,
                    lowCalcPostfix,
                    null);

                var lowInterceptPrefix = new HarmonyMethod(typeof(RouteGuidancePatches), "BeforeCalculateInterceptAimPoint");
                lowInterceptPrefix.priority = Priority.Low;
                var lowInterceptFinalizer = new HarmonyMethod(typeof(RouteGuidancePatches), "AfterCalculateInterceptAimPoint");
                lowInterceptFinalizer.priority = Priority.Low;
                PatchMethod(
                    AccessTools.DeclaredMethod(typeof(Missile), "CalculateInterceptAimPoint"),
                    lowInterceptPrefix,
                    null,
                    lowInterceptFinalizer);

                Type maintainHeightType = typeof(Missile).GetNestedType("MaintainHeight", BindingFlags.Public | BindingFlags.NonPublic);
                if (maintainHeightType == null) throw new MissingMemberException("SeaPower.Missile+MaintainHeight");
                PatchMethod(
                    AccessTools.DeclaredMethod(maintainHeightType, "takeAction", new Type[] { typeof(Missile) }),
                    new HarmonyMethod(typeof(RouteGuidancePatches), "BeforeMaintainHeight"),
                    null,
                    new HarmonyMethod(typeof(RouteGuidancePatches), "AfterMaintainHeight"));

                Type missileStateType = typeof(Missile).GetNestedType("State", BindingFlags.Public | BindingFlags.NonPublic);
                if (missileStateType == null) throw new MissingMemberException("SeaPower.Missile+State");
                PatchMethod(
                    AccessTools.DeclaredMethod(typeof(Missile), "changeState", new Type[] { missileStateType }),
                    new HarmonyMethod(typeof(RouteGuidancePatches), "BeforeChangeState"),
                    null,
                    null);

                PatchMethod(
                    AccessTools.DeclaredMethod(typeof(Missile), "JoinOrCreateMissileGroup"),
                    new HarmonyMethod(typeof(RouteGuidancePatches), "BeforeJoinOrCreateMissileGroup"),
                    null,
                    null);

                PatchMethod(
                    AccessTools.DeclaredMethod(typeof(WeaponSystem), "ReturnEngageTask", new Type[] { typeof(bool) }),
                    new HarmonyMethod(typeof(RouteGuidancePatches), "BeforeReturnEngageTask"),
                    null,
                    new HarmonyMethod(typeof(RouteGuidancePatches), "AfterReturnEngageTask"));

                PatchMethod(
                    AccessTools.DeclaredMethod(typeof(WeaponContactViewModel), "set_LineToTarget",
                        new Type[] { typeof(List<GeoPosition>) }),
                    new HarmonyMethod(typeof(RouteGuidancePatches), "BeforeSetLineToTarget"),
                    null,
                    null);

                PatchMethod(
                    AccessTools.DeclaredMethod(typeof(Missile), "SaveStateToFile",
                        new Type[] { typeof(IniHandler), typeof(string), typeof(bool) }),
                    null,
                    new HarmonyMethod(typeof(RouteGuidancePatches), "AfterMissileSave"),
                    null);

                PatchMethod(
                    AccessTools.DeclaredMethod(typeof(Missile), "LoadStateFromFile",
                        new Type[] { typeof(IniHandler), typeof(string), typeof(bool) }),
                    null,
                    new HarmonyMethod(typeof(RouteGuidancePatches), "AfterMissileLoad"),
                    null);

                PatchMethod(
                    AccessTools.DeclaredMethod(typeof(EngageTask), "SaveStateToFile",
                        new Type[] { typeof(IniHandler), typeof(string) }),
                    null,
                    new HarmonyMethod(typeof(RouteGuidancePatches), "AfterEngageTaskSave"),
                    null);

                PatchMethod(
                    AccessTools.DeclaredMethod(typeof(EngageTask), "CreateFromFile",
                        new Type[] { typeof(IniHandler), typeof(string), typeof(ObjectBase) }),
                    null,
                    new HarmonyMethod(typeof(RouteGuidancePatches), "AfterEngageTaskLoad"),
                    null);

                PatchMethod(
                    AccessTools.DeclaredMethod(typeof(AmmunitionParameters), "loadWeaponParameters",
                        new Type[] { typeof(IniHandler) }),
                    null,
                    new HarmonyMethod(typeof(RouteGuidancePatches), "AfterLoadWeaponParameters"),
                    null);

                PatchMethod(
                    AccessTools.DeclaredMethod(typeof(SeekerBase), "CheckMemorizedTarget"),
                    null,
                    new HarmonyMethod(typeof(RouteGuidancePatches), "AfterCheckMemorizedTarget"),
                    null);

                PatchMethod(
                    AccessTools.DeclaredMethod(typeof(SeekerBase), "isValidTarget", new Type[] { typeof(ObjectBase) }),
                    null,
                    new HarmonyMethod(typeof(RouteGuidancePatches), "AfterSeekerIsValidTarget"),
                    null);

                installed = true;
                if (logInfo != null) logInfo("Missile Route guidance patches installed.");
                return true;
            }
            catch (Exception ex)
            {
                try { harmony.UnpatchSelf(); } catch { }
                harmony = null;
                installed = false;
                if (logError != null) logError("Missile Route failed to install Harmony patches: " + ex);
                return false;
            }
        }

        internal static void Uninstall()
        {
            if (harmony != null)
            {
                try { harmony.UnpatchSelf(); } catch { }
                harmony = null;
            }
            installed = false;
        }

        internal static bool IsRsaAirDatalinkCompatAmmoId(string ammoId)
        {
            if (string.IsNullOrEmpty(ammoId)) return false;
            string stem = System.IO.Path.GetFileNameWithoutExtension(ammoId.Trim());
            return StringComparer.OrdinalIgnoreCase.Equals(stem, "usn_agm_158c") ||
                   StringComparer.OrdinalIgnoreCase.Equals(stem, "usn_agm_84n");
        }

        internal static bool IsRsaLrasmSearchAltCompatAmmoId(string ammoId)
        {
            if (string.IsNullOrEmpty(ammoId)) return false;
            string stem = System.IO.Path.GetFileNameWithoutExtension(ammoId.Trim());
            return StringComparer.OrdinalIgnoreCase.Equals(stem, "usn_agm_158c") ||
                   StringComparer.OrdinalIgnoreCase.Equals(stem, "usn_rgm_158c");
        }

        // Runtime-only compatibility patch so Missile Route works seamlessly with unmodified RSA
        // without shipping or overwriting any third-party INI files and regardless of mod load order.
        internal static int ApplyRsaRuntimeCompatPatch(
            AmmunitionParameters ap,
            IniHandler ini,
            bool enableAirDatalink,
            bool enableLrasmSearchAlt)
        {
            if (ap == null || string.IsNullOrEmpty(ap._ammunitionFileName)) return 0;
            int appliedMask = 0;

            if (enableAirDatalink && IsRsaAirDatalinkCompatAmmoId(ap._ammunitionFileName))
            {
                if (ap._midCourseCorrection == null || ap._midCourseCorrection.IsNone)
                {
                    ap._midCourseCorrection = AmmunitionParameters.MidCourseCorrection.Datalink;
                    if (ap._guidanceType == AmmunitionParameters.GuidanceType.ActiveRadarHoming ||
                        ap._guidanceType == AmmunitionParameters.GuidanceType.TVHoming)
                    {
                        if (ini == null || !ini.doesKeyExist("Guidance", "SharedSensorLink"))
                            ap._sharedSensorLink = true;
                    }
                    ap._requiresGuidance = true;
                    appliedMask |= 1;
                }
            }

            if (enableLrasmSearchAlt && IsRsaLrasmSearchAltCompatAmmoId(ap._ammunitionFileName))
            {
                float skimAlt = ComputeSeaSkimMinAltUnity(ap);
                float maxRangeUnity = ap._maxLaunchRangeInMiles * RouteMath.NmiToUnity;
                if (skimAlt > 0f && ap._terrainFollowFlight &&
                    maxRangeUnity > 0f && ap._seaSkimmingStartDistToTargetUnity >= maxRangeUnity &&
                    ap._maxLoftAltUnity > skimAlt * 10f)
                {
                    ap._maxLoftAltUnity = skimAlt;
                    if (ap._currentMinFlightAltUnity > skimAlt)
                        ap._currentMinFlightAltUnity = skimAlt;
                    appliedMask |= 2;
                }
            }

            return appliedMask;
        }

        private static void AfterLoadWeaponParameters(AmmunitionParameters __instance, IniHandler ini)
        {
            ApplyRsaRuntimeCompatPatch(__instance, ini, EnableRsaAirDatalinkCompat, EnableRsaLrasmSearchAltCompat);
        }

        private static readonly FieldInfo SeekerAmmoField =
            typeof(SeekerBase).GetField("_ammoObject", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

        private static void AfterCheckMemorizedTarget(SeekerBase __instance)
        {
            if (__instance == null || LrasmCooperativeAllocator.ActiveCount == 0 || SeekerAmmoField == null) return;
            if (__instance._lockedOnCountermeasure != null) return;
            Missile missile = SeekerAmmoField.GetValue(__instance) as Missile;
            if (missile == null) return;
            LrasmCooperativeAllocator.EnforceAssignedTargetOnSeeker(missile, __instance, GameTime.missionElapsedTime);
        }

        private static void AfterSeekerIsValidTarget(SeekerBase __instance, ObjectBase targetObject, ref bool __result)
        {
            if (!__result || __instance == null || targetObject == null || LrasmCooperativeAllocator.ActiveCount == 0 || SeekerAmmoField == null)
                return;
            Missile missile = SeekerAmmoField.GetValue(__instance) as Missile;
            if (missile == null) return;
            if (LrasmCooperativeAllocator.ShouldRejectSeekerTarget(missile, targetObject))
            {
                __result = false;
            }
        }

        private static void PatchMethod(MethodBase target, HarmonyMethod prefix, HarmonyMethod postfix, HarmonyMethod finalizer)
        {
            if (target == null) throw new MissingMethodException("Missing target method for Missile Route Planner patch.");
            harmony.Patch(target, prefix: prefix, postfix: postfix, finalizer: finalizer);
        }

        internal static EngageTask IssueRoutedLaunch(
            ObjectBase launcher,
            string ammoId,
            ObjectBase targetObject,
            GeoPosition targetGeo,
            int shotsToFire,
            IList<GeoPosition> waypoints)
        {
            return IssueRoutedLaunch(launcher, ammoId, targetObject, targetGeo, shotsToFire, waypoints, 0.0, 0.0);
        }

        internal static EngageTask IssueRoutedLaunch(
            ObjectBase launcher,
            string ammoId,
            ObjectBase targetObject,
            GeoPosition targetGeo,
            int shotsToFire,
            IList<GeoPosition> waypoints,
            double totArrivalTime)
        {
            return IssueRoutedLaunch(launcher, ammoId, targetObject, targetGeo, shotsToFire, waypoints, totArrivalTime, 0.0);
        }

        internal static EngageTask IssueRoutedLaunch(
            ObjectBase launcher,
            string ammoId,
            ObjectBase targetObject,
            GeoPosition targetGeo,
            int shotsToFire,
            IList<GeoPosition> waypoints,
            double totArrivalTime,
            double perShotSpacingSeconds)
        {
            return IssueRoutedLaunch(
                launcher, ammoId, targetObject, targetGeo, shotsToFire, waypoints,
                totArrivalTime, perShotSpacingSeconds,
                waypoints != null ? waypoints.Count : 0, false, GeoPosition.zero);
        }

        internal static EngageTask IssueRoutedLaunch(
            ObjectBase launcher,
            string ammoId,
            ObjectBase targetObject,
            GeoPosition targetGeo,
            int shotsToFire,
            IList<GeoPosition> waypoints,
            double totArrivalTime,
            double perShotSpacingSeconds,
            int branchStartIndex,
            bool hasAnchorTarget,
            GeoPosition anchorTargetGeo)
        {
            return IssueRoutedLaunch(
                launcher, ammoId, targetObject, targetGeo, shotsToFire, waypoints,
                totArrivalTime, perShotSpacingSeconds, branchStartIndex, hasAnchorTarget, anchorTargetGeo,
                0, 0.0, false, 0.0, 0.0, 0.0, 0.0);
        }

        internal static EngageTask IssueRoutedLaunch(
            ObjectBase launcher,
            string ammoId,
            ObjectBase targetObject,
            GeoPosition targetGeo,
            int shotsToFire,
            IList<GeoPosition> waypoints,
            double totArrivalTime,
            double perShotSpacingSeconds,
            int branchStartIndex,
            bool hasAnchorTarget,
            GeoPosition anchorTargetGeo,
            int dynamicPackageId,
            double axisBearingDeg,
            bool hasStandbyFlank,
            double flankBearingDeg,
            double flankRadiusNmi,
            double ringRadiusNmi,
            double totOffsetFromPackageSec)
        {
            return IssueRoutedLaunch(
                launcher, ammoId, targetObject, targetGeo, shotsToFire, waypoints,
                totArrivalTime, perShotSpacingSeconds, branchStartIndex, hasAnchorTarget, anchorTargetGeo,
                dynamicPackageId, axisBearingDeg, hasStandbyFlank, flankBearingDeg,
                flankRadiusNmi, ringRadiusNmi, totOffsetFromPackageSec, false);
        }

        internal static EngageTask IssueRoutedLaunch(
            ObjectBase launcher,
            string ammoId,
            ObjectBase targetObject,
            GeoPosition targetGeo,
            int shotsToFire,
            IList<GeoPosition> waypoints,
            double totArrivalTime,
            double perShotSpacingSeconds,
            int branchStartIndex,
            bool hasAnchorTarget,
            GeoPosition anchorTargetGeo,
            int dynamicPackageId,
            double axisBearingDeg,
            bool hasStandbyFlank,
            double flankBearingDeg,
            double flankRadiusNmi,
            double ringRadiusNmi,
            double totOffsetFromPackageSec,
            bool lrasmAutoSelect)
        {
            if (launcher == null || string.IsNullOrEmpty(ammoId) || shotsToFire <= 0) return null;

            EngageTask created = AutoTotInterop.RunBypassingAutoTot<EngageTask>(delegate
            {
                if (targetObject != null)
                {
                    int priority = launcher.GetEngagePriority(targetObject);
                    return launcher.InsertEngageTask(ammoId, targetObject, Vector3.zero, shotsToFire, priority, false, false, false);
                }
                Vector3 unityPos = targetGeo.ToUnity();
                return launcher.InsertEngageTask(ammoId, null, unityPos, shotsToFire, 1000, false, false, false);
            });

            bool hasWaypoints = waypoints != null && waypoints.Count > 0;
            bool effectiveLrasmAuto = lrasmAutoSelect && TomahawkCatalog.IsLrasmAmmoId(ammoId);
            if (created != null && (hasWaypoints || effectiveLrasmAuto))
            {
                bool supportsThrottle = TomahawkCatalog.SupportsMidCourseThrottle(ammoId);
                RouteRegistry.BindTaskRoute(
                    created, waypoints, totArrivalTime, perShotSpacingSeconds,
                    branchStartIndex, hasAnchorTarget, anchorTargetGeo,
                    dynamicPackageId, axisBearingDeg, hasStandbyFlank, flankBearingDeg,
                    flankRadiusNmi, ringRadiusNmi, totOffsetFromPackageSec, supportsThrottle,
                    effectiveLrasmAuto);
            }
            return created;
        }

        private static void OnMissileLaunched(Missile __instance, WeaponSystem weaponSystem)
        {
            if (__instance == null || weaponSystem == null) return;
            EngageTask task = weaponSystem._takenEngageTask;
            TaskRouteBinding binding;
            if (task == null || !RouteRegistry.TryGetTaskBinding(task, out binding)) return;

            GeoPosition anchor = __instance._launchPosition;
            if (anchor.IsInvalid()) anchor = __instance._geoPosition;
            int shotIndex = binding.TakeNextShotIndex();
            double shotOffsetSec = binding.TotOffsetFromPackageSec + shotIndex * binding.PerShotSpacingSeconds;
            double missileTot = binding.TotArrivalTime > 0.0
                ? (binding.TotArrivalTime + shotIndex * binding.PerShotSpacingSeconds)
                : 0.0;

            bool datalinkMissile = binding.DynamicPackageId > 0 &&
                binding.Waypoints.Count > 0 &&
                TomahawkCatalog.HasMidCourseCorrection(__instance._ap);
            int pkgId = datalinkMissile ? binding.DynamicPackageId : 0;
            bool lrasmAuto = binding.LrasmAutoSelect &&
                __instance._ap != null &&
                TomahawkCatalog.IsLrasmAmmoId(__instance._ap._ammunitionFileName);

            ActiveMissileRoute route = RouteRegistry.BindMissileRoute(
                __instance,
                binding.Waypoints,
                anchor,
                0,
                missileTot,
                binding.BranchStartIndex,
                binding.HasAnchorTarget,
                binding.AnchorTargetGeo,
                pkgId,
                binding.AxisBearingDeg,
                binding.RingRadiusNmi,
                shotOffsetSec,
                binding.SupportsMidCourseThrottle,
                false,
                lrasmAuto);

            if (datalinkMissile && route != null)
            {
                AmmunitionParameters ap = __instance._ap;
                float vMax = ap != null && ap._maxVelocityInKnots > 1f ? ap._maxVelocityInKnots : 500f;
                float maxRange = ap != null ? ap._maxLaunchRangeInMiles : 0f;
                DynamicPackageManager.RegisterMissile(
                    pkgId,
                    __instance,
                    route,
                    binding.AxisBearingDeg,
                    binding.HasStandbyFlank,
                    binding.FlankBearingDeg,
                    binding.FlankRadiusNmi,
                    vMax,
                    maxRange,
                    anchor,
                    shotOffsetSec,
                    false);
            }

            if (lrasmAuto && route != null)
            {
                GeoPosition clusterGeo = binding.HasAnchorTarget && !binding.AnchorTargetGeo.IsInvalid()
                    ? binding.AnchorTargetGeo
                    : __instance.InitialTargetGeoPosition;
                LrasmCooperativeAllocator.RegisterMissile(
                    __instance,
                    route,
                    __instance.CurrentIntendedTargetObject,
                    clusterGeo);
            }
        }

        private static bool BeforeJoinOrCreateMissileGroup(Missile __instance)
        {
            if (__instance == null) return true;
            ActiveMissileRoute route;
            // Keep routed missiles out of stock MissileGroup without setting _wasInMissileGroup=true
            // (which MaintainHeight interprets as "MissileGroup.CashIn already activated the seeker").
            return !RouteRegistry.TryGetMissileRoute(__instance, out route);
        }

        private static void BeforeReturnEngageTask(WeaponSystem __instance, out ReturnTaskState __state)
        {
            __state = null;
            if (__instance == null || __instance._takenEngageTask == null) return;
            TaskRouteBinding binding;
            if (!RouteRegistry.TryGetTaskBinding(__instance._takenEngageTask, out binding)) return;
            bool prevBypass;
            bool changed = AutoTotInterop.TryPushAutoTotBypass(out prevBypass);
            __state = new ReturnTaskState
            {
                Binding = binding,
                OriginalTask = __instance._takenEngageTask,
                BypassChanged = changed,
                PreviousBypass = prevBypass
            };
        }

        private static void AfterReturnEngageTask(WeaponSystem __instance, ReturnTaskState __state)
        {
            if (__state == null) return;
            try
            {
                if (__instance == null) return;
                ObjectBase owner = __instance._baseObject;
                if (owner == null || owner._currentEngageTasks == null) return;

                int uid = __state.OriginalTask != null ? __state.OriginalTask._uid : 0;
                List<EngageTask> tasks = owner._currentEngageTasks;
                for (int i = tasks.Count - 1; i >= 0; i--)
                {
                    EngageTask candidate = tasks[i];
                    if (candidate == null) continue;
                    if (uid > 0 && candidate._uid == uid)
                    {
                        RouteRegistry.BindTaskRoute(
                            candidate,
                            __state.Binding.Waypoints,
                            __state.Binding.TotArrivalTime,
                            __state.Binding.PerShotSpacingSeconds,
                            __state.Binding.BranchStartIndex,
                            __state.Binding.HasAnchorTarget,
                            __state.Binding.AnchorTargetGeo,
                            __state.Binding.DynamicPackageId,
                            __state.Binding.AxisBearingDeg,
                            __state.Binding.HasStandbyFlank,
                            __state.Binding.FlankBearingDeg,
                            __state.Binding.FlankRadiusNmi,
                            __state.Binding.RingRadiusNmi,
                            __state.Binding.TotOffsetFromPackageSec,
                            __state.Binding.SupportsMidCourseThrottle,
                            __state.Binding.LrasmAutoSelect);
                        return;
                    }
                }
            }
            finally
            {
                AutoTotInterop.PopAutoTotBypass(__state.BypassChanged, __state.PreviousBypass);
            }
        }

        internal static GeoPosition ResolveFinalTargetGeo(Missile missile)
        {
            if (missile == null) return GeoPosition.zero;
            ActiveMissileRoute route;
            if (RouteRegistry.TryGetMissileRoute(missile, out route) && route != null)
            {
                if (route.HasDynamicTargetGeo && !route.DynamicTargetGeo.IsInvalid())
                    return route.DynamicTargetGeo;
                if (route.HasAnchorTarget && route.DynamicPackageId <= 0 && !route.AnchorTargetGeo.IsInvalid() &&
                    !TomahawkCatalog.HasMidCourseCorrection(missile._ap))
                    return route.AnchorTargetGeo;
            }
            ObjectBase target = missile.CurrentIntendedTargetObject;
            if (target != null && !target.IsDestroyed) return target._geoPosition;
            return missile.InitialTargetGeoPosition;
        }

        private static Vector3 NativeGeoToUnity(GeoPosition geo)
        {
            return geo.ToUnity();
        }

        internal static void StepRouteForMissile(
            Missile missile,
            ActiveMissileRoute route,
            Vector3 missilePos,
            Vector3 missileForward,
            GeoPosition missileGeo,
            GeoPosition finalTargetGeo,
            float speedUnity,
            double flightAgeSeconds)
        {
            StepRouteForMissile(
                missile, route, missilePos, missileForward, missileGeo, finalTargetGeo,
                speedUnity, flightAgeSeconds, GameTime.missionElapsedTime);
        }

        internal static void StepRouteForMissile(
            Missile missile,
            ActiveMissileRoute route,
            Vector3 missilePos,
            Vector3 missileForward,
            GeoPosition missileGeo,
            GeoPosition finalTargetGeo,
            float speedUnity,
            double flightAgeSeconds,
            double simNow)
        {
            AmmunitionParameters ap = missile != null ? missile._ap : null;
            bool justCompleted = StepRouteCoreAtTime(
                route,
                ap,
                missilePos,
                missileForward,
                missileGeo,
                finalTargetGeo,
                speedUnity,
                flightAgeSeconds,
                simNow,
                NativeGeoToUnity);

            if (justCompleted && !route.HandoffDone && missile != null)
            {
                route.TerminalSprintLocked = true;
                if (route.HasDynamicTargetGeo && !route.DynamicTargetGeo.IsInvalid())
                {
                    LiveDynamicPackageAdapter.PushTerminalSprintToMissile(
                        missile,
                        route,
                        route.DynamicTargetGeo,
                        route.DynamicVelNorthKts,
                        route.DynamicVelEastKts,
                        simNow);
                }
                else
                {
                    route.HandoffDone = true;
                    route.CompletedSimTime = simNow;
                    missile._lastWaypointPosition = missileGeo;
                    missile.CalcEstimatedTargetPosition();
                    GeoPosition handoffAim = new GeoPosition(missile._currentKnownTargetPosition);
                    if (!handoffAim.IsInvalid())
                    {
                        missile._targetInterceptPosition = handoffAim;
                        missile.AimPointGeoPosition = handoffAim;
                    }
                    missile.CreateWaypoints();
                }
                if (route.LrasmAutoSelect)
                {
                    LrasmCooperativeAllocator.NotifyTerminalSprintEntered(missile);
                }
            }
        }

        internal const double TailDistanceCacheIntervalSec = 0.5;
        internal const double TotSpeedCacheIntervalSec = 0.5;

        internal static bool StepRouteCore(
            ActiveMissileRoute route,
            AmmunitionParameters ap,
            Vector3 missilePos,
            Vector3 missileForward,
            GeoPosition missileGeo,
            GeoPosition finalTargetGeo,
            float speedUnity,
            double flightAgeSeconds,
            Func<GeoPosition, Vector3> geoToUnity)
        {
            return StepRouteCoreAtTime(
                route, ap, missilePos, missileForward, missileGeo, finalTargetGeo,
                speedUnity, flightAgeSeconds, flightAgeSeconds, geoToUnity);
        }

        internal static bool StepRouteCoreAtTime(
            ActiveMissileRoute route,
            AmmunitionParameters ap,
            Vector3 missilePos,
            Vector3 missileForward,
            GeoPosition missileGeo,
            GeoPosition finalTargetGeo,
            float speedUnity,
            double flightAgeSeconds,
            double simNow,
            Func<GeoPosition, Vector3> geoToUnity)
        {
            if (route == null || route.Completed) return false;
            Func<GeoPosition, Vector3> project = geoToUnity ?? NativeGeoToUnity;
            float initialPhase = ap != null ? ap._initialFlightPhaseDuration : 0f;
            float maxTurnRate = ap != null ? ap._maxTurnRateDegrees : 30f;
            float maxTurnG = ap != null ? ap._maxTurnG : 0f;

            bool canAdvance = flightAgeSeconds > initialPhase;
            bool allowOvershoot = flightAgeSeconds > initialPhase + 10.0;

            while (canAdvance && route.HasActiveIntermediate)
            {
                GeoPosition wpGeo = route.CurrentWaypoint;
                Vector3 wpUnity = project(wpGeo);
                Vector3 prevUnity = project(route.PrevAnchor);
                Vector3 nextUnity = (route.CurrentIndex + 1 < route.Waypoints.Count)
                    ? project(route.Waypoints[route.CurrentIndex + 1])
                    : project(finalTargetGeo);

                float switchRadius = RouteMath.ComputeSwitchRadiusUnity(
                    speedUnity, maxTurnRate, maxTurnG, prevUnity, wpUnity, nextUnity);

                if (RouteMath.ShouldAdvanceWaypoint(missilePos, prevUnity, wpUnity, nextUnity, switchRadius, allowOvershoot))
                {
                    route.PrevAnchor = wpGeo;
                    route.CurrentIndex++;
                    route.InvalidateRouteCaches();
                    if (route.CurrentIndex >= route.Waypoints.Count)
                    {
                        route.Completed = true;
                        route.HasCachedVirtualTarget = false;
                        return true;
                    }
                }
                else
                {
                    break;
                }
            }

            if (route.Completed) return false;

            GeoPosition activeWpGeo = route.CurrentWaypoint;
            Vector3 activeWpUnity = project(activeWpGeo);
            bool tailCacheValid =
                route.CachedTailIndex == route.CurrentIndex &&
                route.CachedTailNmi >= 0.0 &&
                (simNow - route.CachedTailSimTime) >= 0.0 &&
                (simNow - route.CachedTailSimTime) < TailDistanceCacheIntervalSec &&
                Math.Abs(finalTargetGeo.Latitude - route.CachedTailTargetGeo.Latitude) < 1e-4 &&
                Math.Abs(finalTargetGeo.Longitude - route.CachedTailTargetGeo.Longitude) < 1e-4;
            if (!tailCacheValid)
            {
                route.CachedTailNmi = RouteMath.ComputeRemainingRouteNmi(
                    activeWpGeo, route.Waypoints, route.CurrentIndex + 1, finalTargetGeo);
                route.CachedTailIndex = route.CurrentIndex;
                route.CachedTailTargetGeo = finalTargetGeo;
                route.CachedTailSimTime = simNow;
            }
            double firstLegNmi = RouteMath.FlatDistance(missilePos, activeWpUnity) / RouteMath.NmiToUnity;
            double remainingNmi = firstLegNmi + route.CachedTailNmi;
            float safeFloor = RouteMath.ComputeSafeCruiseFloorUnity(ap);
            float referenceY = project(finalTargetGeo).y;

            route.CachedVirtualTargetUnity = RouteMath.ComputeVirtualTargetUnity(
                missilePos,
                missileForward,
                activeWpUnity,
                (float)(remainingNmi * RouteMath.NmiToUnity),
                safeFloor,
                referenceY);
            route.HasCachedVirtualTarget = true;
            return false;
        }

        // Pure testable core for mid-course datalink terminal branch shifting.
        // Never moves trunk waypoints (< BranchStartIndex), never moves already-passed waypoints (< CurrentIndex),
        // and freezes the active waypoint once within 3 nm so the missile never chases a jittering IP.
        internal static bool ApplyDynamicBranchShiftCore(
            ActiveMissileRoute route,
            GeoPosition missileGeo,
            GeoPosition liveTargetGeo,
            Vector3 liveTargetVelocityUnity,
            float maxVelocityKnots,
            double simNow)
        {
            if (route == null || !route.HasActiveIntermediate || !route.HasAnchorTarget) return false;
            if (route.BranchStartIndex >= route.Waypoints.Count || route.BaseWaypoints.Count != route.Waypoints.Count) return false;
            if (simNow - route.LastDynamicShiftSimTime < 2.0) return false;
            route.LastDynamicShiftSimTime = simNow;

            double remSec;
            if (route.TotArrivalTime > simNow + 5.0)
            {
                remSec = route.TotArrivalTime - simNow;
            }
            else
            {
                var remList = new List<GeoPosition>(route.Waypoints.Count - route.CurrentIndex);
                for (int i = route.CurrentIndex; i < route.Waypoints.Count; i++) remList.Add(route.Waypoints[i]);
                remSec = RouteMath.EstimateTotFlightSeconds(missileGeo, remList, liveTargetGeo, maxVelocityKnots);
            }

            double speedKt, courseDeg, ignoredLead;
            GeoPosition updatedIntercept = RouteMath.ExtractVelocityKnotsAndCourse(liveTargetVelocityUnity, out speedKt, out courseDeg)
                ? RouteMath.PredictMovingTargetPosition(liveTargetGeo, speedKt, courseDeg, remSec, out ignoredLead)
                : liveTargetGeo;

            double rawShiftNmi = RouteMath.SafeHaversineNmi(route.AnchorTargetGeo, updatedIntercept);
            double clampedShiftNmi = Math.Min(rawShiftNmi, RouteMath.MaxDynamicIpShiftNmi);
            double shiftBrg = rawShiftNmi > 0.05 ? RouteMath.BearingDeg(route.AnchorTargetGeo, updatedIntercept) : 0.0;

            int firstMovable = Math.Max(route.CurrentIndex, route.BranchStartIndex);
            if (firstMovable == route.CurrentIndex && firstMovable < route.Waypoints.Count)
            {
                double distToCurrent = RouteMath.SafeHaversineNmi(missileGeo, route.Waypoints[firstMovable]);
                if (distToCurrent < 3.0) firstMovable++;
            }
            if (firstMovable >= route.Waypoints.Count) return false;

            bool movedAny = false;
            for (int w = firstMovable; w < route.Waypoints.Count; w++)
            {
                GeoPosition targetWp = clampedShiftNmi > 0.05
                    ? RouteMath.OffsetGeo(route.BaseWaypoints[w], shiftBrg, clampedShiftNmi)
                    : route.BaseWaypoints[w];
                if (RouteMath.SafeHaversineNmi(route.Waypoints[w], targetWp) > 0.05)
                {
                    route.Waypoints[w] = targetWp;
                    movedAny = true;
                }
            }
            if (movedAny) route.InvalidateRouteCaches();
            return movedAny;
        }

        private static void TryRefreshDynamicBranchWaypoints(Missile missile, ActiveMissileRoute route, double simNow)
        {
            if (missile == null || route == null || !route.HasActiveIntermediate || !route.HasAnchorTarget) return;
            if (route.BranchStartIndex >= route.Waypoints.Count) return;
            if (simNow - route.LastDynamicShiftSimTime < 2.0) return;

            // Strictly require real mid-course correction (RadioCommand / Datalink / SATCOM) AND active live guidance!
            // Non-datalink weapons (MCC == None, e.g. stock TASM & air-launched AGM-158C) never cheat mid-flight.
            AmmunitionParameters ap = missile._ap;
            if (!TomahawkCatalog.HasMidCourseCorrection(ap)) return;
            if (simNow - missile._lostGuidanceTime > 1.0) return;

            ObjectBase target = missile.CurrentIntendedTargetObject;
            if (target == null || target.IsDestroyed) return;
            LandUnit land = target as LandUnit;
            if (land != null && !land._isMobile) return;

            GeoPosition targetGeo = target._geoPosition;
            if (targetGeo.IsInvalid()) return;

            ApplyDynamicBranchShiftCore(
                route,
                missile._geoPosition,
                targetGeo,
                target.UnityVelocityVector,
                ap._maxVelocityInKnots,
                simNow);
        }

        private static void BeforeMissileFixedUpdate(Missile __instance)
        {
            if (__instance == null || !__instance.isLaunched() || __instance.IsDestroyed) return;
            ActiveMissileRoute route;
            if (!RouteRegistry.TryGetMissileRoute(__instance, out route) || route.Completed) return;

            double simNow = GameTime.missionElapsedTime;
            // Datalink missiles registered in a DynamicStrikePackage are updated on the low-frequency 12s package clock.
            if (route.DynamicPackageId <= 0)
            {
                TryRefreshDynamicBranchWaypoints(__instance, route, simNow);
            }

            double age = simNow - __instance._launchTime;
            GeoPosition finalGeo = ResolveFinalTargetGeo(__instance);
            StepRouteForMissile(
                __instance,
                route,
                __instance.transform.position,
                __instance.transform.forward,
                __instance._geoPosition,
                finalGeo,
                __instance._velocityInUnity,
                age,
                simNow);
        }

        internal static float ResolveTotCruiseSpeedKnots(
            ActiveMissileRoute route,
            GeoPosition missileGeo,
            GeoPosition finalGeo,
            double simNow,
            float maxVelocityKnots)
        {
            if (route == null || !route.HasActiveIntermediate || route.TotArrivalTime <= 0.0 ||
                !route.SupportsMidCourseThrottle || route.TerminalSprintLocked || maxVelocityKnots <= 1f)
                return maxVelocityKnots;

            bool cacheFresh =
                route.CachedTotDesiredKnots > 0f &&
                route.LastTotSpeedIndex == route.CurrentIndex &&
                (simNow - route.LastTotSpeedSimTime) >= 0.0 &&
                (simNow - route.LastTotSpeedSimTime) < TotSpeedCacheIntervalSec;
            if (cacheFresh) return route.CachedTotDesiredKnots;

            float desired = RouteMath.ComputeTotCruiseSpeedKnots(
                missileGeo,
                route.Waypoints,
                route.CurrentIndex,
                finalGeo,
                route.TotArrivalTime,
                simNow,
                maxVelocityKnots);
            route.CachedTotDesiredKnots = desired;
            route.LastTotSpeedSimTime = simNow;
            route.LastTotSpeedIndex = route.CurrentIndex;
            return desired;
        }

        private static void BeforePerformMoveForward(Missile __instance, out SpeedTrimState __state)
        {
            __state = null;
            if (__instance == null || !__instance.isLaunched() || __instance.IsDestroyed) return;
            AmmunitionParameters ap = __instance._ap;
            if (ap == null || ap.Kinematics != AmmunitionParameters.KinematicsLevel.None || ap._maxVelocityInKnots <= 1f)
                return;

            ActiveMissileRoute route;
            if (!RouteRegistry.TryGetMissileRoute(__instance, out route) ||
                !route.HasActiveIntermediate || route.TotArrivalTime <= 0.0 ||
                !route.SupportsMidCourseThrottle || route.TerminalSprintLocked)
                return;

            double simNow = GameTime.missionElapsedTime;
            double age = simNow - __instance._launchTime;
            if (age <= ap._initialFlightPhaseDuration + 15.0) return;

            GeoPosition finalGeo = ResolveFinalTargetGeo(__instance);
            float desiredKnots = ResolveTotCruiseSpeedKnots(
                route,
                __instance._geoPosition,
                finalGeo,
                simNow,
                ap._maxVelocityInKnots);

            if (desiredKnots < ap._maxVelocityInKnots - 0.5f)
            {
                __state = new SpeedTrimState
                {
                    Applied = true,
                    OriginalInGroup = __instance._inMissileGroup,
                    OriginalGroupVelocity = __instance._inGroupVelocityInKnots
                };
                __instance._inMissileGroup = true;
                __instance._inGroupVelocityInKnots = desiredKnots;
            }
        }

        private static void AfterPerformMoveForward(Missile __instance, SpeedTrimState __state)
        {
            if (__state != null && __state.Applied && __instance != null)
            {
                __instance._inMissileGroup = __state.OriginalInGroup;
                __instance._inGroupVelocityInKnots = __state.OriginalGroupVelocity;
            }
        }

        private static void AfterCalcEstimatedTargetPosition(Missile __instance)
        {
            // Only override _currentKnownTargetPosition here; NEVER wipe _lastKnownTargetVelocity
            // so MCC=None missiles (stock TASM, air-launched AGM-158C) retain their launch-time dead-reckoning velocity!
            if (__instance == null) return;
            ActiveMissileRoute route;
            if (!RouteRegistry.TryGetMissileRoute(__instance, out route) || !route.HasActiveIntermediate || !route.HasCachedVirtualTarget)
                return;
            if (AutoTotInterop.ShouldYieldForSatcomInit(__instance)) return;

            __instance._currentKnownTargetPosition = route.CachedVirtualTargetUnity;
        }

        private static void BeforeCalculateInterceptAimPoint(Missile __instance, out InterceptAimState __state)
        {
            __state = null;
            if (__instance == null) return;
            ActiveMissileRoute route;
            if (!RouteRegistry.TryGetMissileRoute(__instance, out route) || !route.HasActiveIntermediate || !route.HasCachedVirtualTarget)
                return;
            if (AutoTotInterop.ShouldYieldForSatcomInit(__instance)) return;

            __state = new InterceptAimState
            {
                Overridden = true,
                OriginalTargetVelocity = __instance._lastKnownTargetVelocity
            };
            __instance._currentKnownTargetPosition = route.CachedVirtualTargetUnity;
            __instance._lastKnownTargetVelocity = Vector3.zero;
        }

        private static void AfterCalculateInterceptAimPoint(Missile __instance, InterceptAimState __state)
        {
            if (__state != null && __state.Overridden && __instance != null)
            {
                __instance._lastKnownTargetVelocity = __state.OriginalTargetVelocity;
            }
        }

        private static void BeforeMaintainHeight(Missile missile, out MaintainHeightState __state)
        {
            __state = null;
            if (missile == null) return;
            ActiveMissileRoute route;
            if (!RouteRegistry.TryGetMissileRoute(missile, out route) || !route.HasActiveIntermediate || !route.HasCachedVirtualTarget)
                return;
            if (AutoTotInterop.ShouldYieldForSatcomInit(missile)) return;

            __state = new MaintainHeightState
            {
                Overridden = true,
                OriginalIntercept = missile._targetInterceptPosition
            };
            missile._targetInterceptPosition = new GeoPosition(route.CachedVirtualTargetUnity);
        }

        private static void AfterMaintainHeight(Missile missile, MaintainHeightState __state)
        {
            if (__state != null && __state.Overridden && missile != null)
            {
                missile._targetInterceptPosition = __state.OriginalIntercept;
            }
        }

        internal static float ComputeHorizontalYawErrorDeg(Vector3 forward, Vector3 fromPos, Vector3 toPos)
        {
            float fx = forward.x;
            float fz = forward.z;
            float dx = toPos.x - fromPos.x;
            float dz = toPos.z - fromPos.z;
            double fMag = Math.Sqrt((double)fx * fx + (double)fz * fz);
            double dMag = Math.Sqrt((double)dx * dx + (double)dz * dz);
            if (fMag < 1e-5 || dMag < 1e-5) return 0f;
            double dot = ((double)fx * dx + (double)fz * dz) / (fMag * dMag);
            if (dot > 1.0) dot = 1.0;
            if (dot < -1.0) dot = -1.0;
            return (float)(Math.Acos(dot) * (180.0 / Math.PI));
        }

        internal static bool ShouldHoldPostHandoffStateChange(
            string stateName,
            double elapsedSinceHandoffSec,
            float yawErrorDeg,
            float distToAimNmi,
            float maxTurnRateDeg,
            float seekerFovDeg,
            bool hasGuidedSeeker,
            bool seekerIsActive,
            double seekerActiveAgeSec,
            bool hasSeekerEcho)
        {
            bool isEnterSearch = string.Equals(stateName, "EnterSearchMode", StringComparison.Ordinal);
            bool isTerminal = string.Equals(stateName, "TerminalApproach", StringComparison.Ordinal);
            if (!isEnterSearch && !isTerminal) return false;

            if (hasSeekerEcho) return false;
            if (distToAimNmi <= 1.5f) return false;

            // Always give a freshly-activated seeker a brief 0.5s scan dwell in MaintainHeight
            // before EnterSearchMode gives up and drops into PerformSnakeSearch (even when the IP
            // was further out than TerminalApproachDist).
            if (isEnterSearch && hasGuidedSeeker && seekerIsActive &&
                seekerActiveAgeSec >= 0.0 && seekerActiveAgeSec < 0.5)
            {
                return true;
            }

            if (elapsedSinceHandoffSec < 0.0) return false;

            double effectiveTurnRate = Math.Max(10.0, (double)maxTurnRateDeg);
            double maxAlignSec = Math.Min(12.0, (180.0 / effectiveTurnRate) + 1.5);
            if (elapsedSinceHandoffSec >= maxAlignSec) return false;

            if (isEnterSearch)
            {
                float alignTolDeg = seekerFovDeg > 1.0f
                    ? Math.Min(Math.Max(seekerFovDeg * 0.4f, 5.0f), 15.0f)
                    : 10.0f;
                if (yawErrorDeg > alignTolDeg) return true;
                if (hasGuidedSeeker && !seekerIsActive) return true;
                return false;
            }

            // Hold TerminalApproach briefly only while severely off-axis so slow-turning missiles
            // complete their IP turn before TerminalApproach's 5s yaw-loss self-destruct check.
            return yawErrorDeg > 25.0f;
        }

        internal static float ComputeSeaSkimMinAltUnity(AmmunitionParameters ap)
        {
            if (ap == null) return 0f;
            float best = float.MaxValue;
            if (ap._seaSkimmingAltUnity > 0f && ap._seaSkimmingAltUnity < best)
                best = ap._seaSkimmingAltUnity;
            if (ap._finalFlightPhaseAltUnity > 0f && ap._finalFlightPhaseAltUnity < best)
                best = ap._finalFlightPhaseAltUnity;
            if (ap._terminalAltUnity > 0f && ap._terminalAltUnity < best)
                best = ap._terminalAltUnity;
            return best < float.MaxValue ? best : 0f;
        }

        internal static bool ApplySearchAltitudeFloor(AmmunitionParameters ap)
        {
            if (ap == null || ap.IsSharedMaster) return false;
            float minAlt = ComputeSeaSkimMinAltUnity(ap);
            if (minAlt > 0f && ap._currentMinFlightAltUnity > minAlt)
            {
                ap._currentMinFlightAltUnity = minAlt;
                return true;
            }
            return false;
        }

        private static bool BeforeChangeState(Missile __instance, object state)
        {
            if (__instance == null || state == null) return true;
            ActiveMissileRoute route;
            if (!RouteRegistry.TryGetMissileRoute(__instance, out route))
                return true;

            string stateName = state.GetType().Name;
            if (route.HasActiveIntermediate)
            {
                if (stateName == "TerminalApproach" || stateName == "EnterSearchMode")
                    return false;
                return true;
            }

            if (stateName == "EnterSearchMode" || stateName == "TerminalApproach")
            {
                if (BypassHoldForWdlRetask && stateName == "TerminalApproach")
                    return true;

                double simNow = GameTime.missionElapsedTime;
                double elapsed = route.CompletedSimTime >= 0.0 ? (simNow - route.CompletedSimTime) : -1.0;
                // When LRASM WDL just retasked a missile in MaintainHeight, give it the same short turn-in
                // alignment hold before MaintainHeight drops into EnterSearchMode -> PerformSnakeSearch.
                double wdlAge;
                if (stateName == "EnterSearchMode" &&
                    route.LrasmAutoSelect &&
                    LrasmCooperativeAllocator.TryGetRecentAssignmentAge(__instance, simNow, out wdlAge))
                {
                    if (elapsed < 0.0 || wdlAge < elapsed) elapsed = wdlAge;
                }
                Vector3 missilePos = __instance.transform.position;
                Vector3 aimPos = __instance._currentKnownTargetPosition;
                float yawErr = ComputeHorizontalYawErrorDeg(__instance.transform.forward, missilePos, aimPos);
                float distNmi = RouteMath.FlatDistance(missilePos, aimPos) / RouteMath.NmiToUnity;

                AmmunitionParameters ap = __instance._ap;
                float maxTurnRate = ap != null ? ap._maxTurnRateDegrees : 30f;
                float seekerFov = ap != null ? ap._seekerFOV : 0f;
                SeekerBase seeker = __instance._seeker;
                bool hasGuidedSeeker = seeker != null && seeker._guidanceType != AmmunitionParameters.GuidanceType.None;
                bool seekerActive = seeker != null && seeker.isActive();
                double seekerAge = seekerActive ? (simNow - seeker._activationTime) : 0.0;
                bool hasEcho = seeker != null && seeker._strongestSensorEcho != null;

                if (ShouldHoldPostHandoffStateChange(
                    stateName, elapsed, yawErr, distNmi, maxTurnRate, seekerFov,
                    hasGuidedSeeker, seekerActive, seekerAge, hasEcho))
                {
                    return false;
                }
            }

            if (stateName == "EnterSearchMode" || stateName == "PerformSnakeSearch")
            {
                // Lower per-missile _currentMinFlightAltUnity from MaxLoftAlt (e.g. 3000 ft on LRASM)
                // to SeaSkimmingAlt/FinalFlightPhaseAlt (20 ft) so PerformSnakeSearch -> maintainHeight
                // never yanks a sea-skimming missile up to 3000+ ft into SAM fire.
                ApplySearchAltitudeFloor(__instance._ap);

                // Defensive guard: never allow a guided routed missile into search mode with seeker off.
                if (__instance._seeker != null &&
                    __instance._seeker._guidanceType != AmmunitionParameters.GuidanceType.None &&
                    !__instance._seeker.isActive())
                {
                    __instance._seeker.setActive(true);
                }
            }

            return true;
        }

        internal static List<GeoPosition> BuildDisplayPolyline(List<GeoPosition> original, ActiveMissileRoute route)
        {
            if (original == null || original.Count < 2 || route == null || !route.HasActiveIntermediate)
                return original;
            int remaining = route.Waypoints.Count - route.CurrentIndex;
            var poly = new List<GeoPosition>(remaining + 2);
            poly.Add(original[0]);
            for (int i = route.CurrentIndex; i < route.Waypoints.Count; i++)
                poly.Add(route.Waypoints[i]);
            poly.Add(original[original.Count - 1]);
            return poly;
        }

        internal static List<GeoPosition> BuildDisplayPolylineReuse(List<GeoPosition> original, ActiveMissileRoute route)
        {
            if (original == null || original.Count < 2 || route == null || !route.HasActiveIntermediate)
                return original;
            int needed = (route.Waypoints.Count - route.CurrentIndex) + 2;
            List<GeoPosition> poly = route.DisplayPolylineScratch;
            if (poly == null)
            {
                poly = new List<GeoPosition>(needed);
                route.DisplayPolylineScratch = poly;
            }
            else
            {
                poly.Clear();
                if (poly.Capacity < needed) poly.Capacity = needed;
            }
            poly.Add(original[0]);
            for (int i = route.CurrentIndex; i < route.Waypoints.Count; i++)
                poly.Add(route.Waypoints[i]);
            poly.Add(original[original.Count - 1]);
            return poly;
        }

        private static void BeforeSetLineToTarget(WeaponContactViewModel __instance, ref List<GeoPosition> value)
        {
            if (__instance == null || value == null || value.Count < 2) return;
            Missile missile = __instance.WeaponBase as Missile;
            if (missile == null) return;
            ActiveMissileRoute route;
            if (!RouteRegistry.TryGetMissileRoute(missile, out route))
                return;
            if (!RouteRegistry.IsMissileAliveSafe(missile) || !route.HasActiveIntermediate)
            {
                if (route.DisplayPolylineScratch != null) route.DisplayPolylineScratch.Clear();
                return;
            }

            // Never mutate the game's pooled 2-element Swapping list; reuse per-route scratch polyline instead.
            // Verified from Seapower-Scripts: WeaponContactViewModel.set_LineToTarget copies vertices into _attackLine.
            value = BuildDisplayPolylineReuse(value, route);
        }

        private static void AfterMissileSave(Missile __instance, IniHandler ini, string sectionName, bool isCampaignStateSave)
        {
            if (isCampaignStateSave || __instance == null || ini == null) return;
            ActiveMissileRoute route;
            if (!RouteRegistry.TryGetMissileRoute(__instance, out route)) return;
            if (!route.HasActiveIntermediate && !route.LrasmAutoSelect) return;

            ini.writeValue(sectionName, RouteCodec.WaypointsKey, RouteCodec.EncodeWaypoints(route.Waypoints));
            ini.writeValue(sectionName, RouteCodec.IndexKey, route.CurrentIndex);
            if (route.TotArrivalTime > 0.0) ini.writeValue(sectionName, RouteCodec.TotKey, route.TotArrivalTime);
            if (!route.SupportsMidCourseThrottle) ini.writeValue(sectionName, RouteCodec.NoThrottleKey, 1);
            if (route.TerminalSprintLocked) ini.writeValue(sectionName, RouteCodec.TermSprintKey, 1);
            if (route.LrasmAutoSelect) ini.writeValue(sectionName, RouteCodec.LrasmAtrKey, 1);
            if (route.HasAnchorTarget || route.DynamicPackageId > 0)
            {
                ini.writeValue(sectionName, RouteCodec.BranchStartKey, route.BranchStartIndex);
                GeoPosition anchorToSave = route.HasDynamicTargetGeo ? route.DynamicTargetGeo : route.AnchorTargetGeo;
                ini.writeValue(sectionName, RouteCodec.AnchorKey, RouteCodec.EncodeSingleGeo(anchorToSave));
            }
            if (route.DynamicPackageId > 0)
            {
                ini.writeValue(sectionName, RouteCodec.PkgIdKey, route.DynamicPackageId);
                ini.writeValue(sectionName, RouteCodec.AxisBrgKey, route.AxisBearingDeg);
                ini.writeValue(sectionName, RouteCodec.RingRadKey, route.RingRadiusNmi);
                if (route.TotOffsetFromPackageSec > 0.0)
                    ini.writeValue(sectionName, RouteCodec.TotOffKey, route.TotOffsetFromPackageSec);
            }
        }

        private static void AfterMissileLoad(Missile __instance, IniHandler ini, string sectionName, bool isCampaignStateSave)
        {
            if (isCampaignStateSave || __instance == null || ini == null) return;
            if (!ini.doesKeyExist(sectionName, RouteCodec.WaypointsKey)) return;

            string encoded = ini.readValue(sectionName, RouteCodec.WaypointsKey, string.Empty, true);
            List<GeoPosition> waypoints = RouteCodec.DecodeWaypoints(encoded);
            bool savedLrasmAtr = ini.doesKeyExist(sectionName, RouteCodec.LrasmAtrKey) &&
                ini.readValue(sectionName, RouteCodec.LrasmAtrKey, 0, true) != 0;
            if (waypoints.Count == 0 && !savedLrasmAtr) return;

            int index = ini.readValue(sectionName, RouteCodec.IndexKey, 0, true);
            if (index < 0) index = 0;
            if (index >= waypoints.Count && !savedLrasmAtr) return;

            double totTime = ini.doesKeyExist(sectionName, RouteCodec.TotKey)
                ? ini.readValue(sectionName, RouteCodec.TotKey, 0.0, true)
                : 0.0;
            int branchStart = ini.doesKeyExist(sectionName, RouteCodec.BranchStartKey)
                ? ini.readValue(sectionName, RouteCodec.BranchStartKey, waypoints.Count, true)
                : waypoints.Count;
            GeoPosition anchorTarget = GeoPosition.zero;
            bool hasAnchor = ini.doesKeyExist(sectionName, RouteCodec.AnchorKey) &&
                RouteCodec.TryDecodeSingleGeo(ini.readValue(sectionName, RouteCodec.AnchorKey, string.Empty, true), out anchorTarget);
            bool supportsThrottle = !(ini.doesKeyExist(sectionName, RouteCodec.NoThrottleKey) &&
                ini.readValue(sectionName, RouteCodec.NoThrottleKey, 0, true) != 0);
            bool termSprint = ini.doesKeyExist(sectionName, RouteCodec.TermSprintKey) &&
                ini.readValue(sectionName, RouteCodec.TermSprintKey, 0, true) != 0;
            int pkgId = ini.doesKeyExist(sectionName, RouteCodec.PkgIdKey)
                ? ini.readValue(sectionName, RouteCodec.PkgIdKey, 0, true)
                : 0;
            double axisBrg = ini.doesKeyExist(sectionName, RouteCodec.AxisBrgKey)
                ? ini.readValue(sectionName, RouteCodec.AxisBrgKey, 0.0, true)
                : 0.0;
            double ringRad = ini.doesKeyExist(sectionName, RouteCodec.RingRadKey)
                ? ini.readValue(sectionName, RouteCodec.RingRadKey, 0.0, true)
                : 0.0;
            double totOff = ini.doesKeyExist(sectionName, RouteCodec.TotOffKey)
                ? ini.readValue(sectionName, RouteCodec.TotOffKey, 0.0, true)
                : 0.0;

            GeoPosition anchor = index > 0 && index <= waypoints.Count ? waypoints[index - 1] : __instance._launchPosition;
            if (anchor.IsInvalid()) anchor = __instance._geoPosition;

            bool datalinkMissile = pkgId > 0 && TomahawkCatalog.HasMidCourseCorrection(__instance._ap);
            bool lrasmAuto = savedLrasmAtr &&
                __instance._ap != null &&
                TomahawkCatalog.IsLrasmAmmoId(__instance._ap._ammunitionFileName);
            ActiveMissileRoute route = RouteRegistry.BindMissileRoute(
                __instance, waypoints, anchor, index, totTime, branchStart, hasAnchor, anchorTarget,
                datalinkMissile ? pkgId : 0, axisBrg, ringRad, totOff, supportsThrottle, termSprint, lrasmAuto);

            if (datalinkMissile && route != null)
            {
                ObjectBase tgt = __instance.CurrentIntendedTargetObject;
                if (tgt != null && !tgt.IsDestroyed)
                {
                    GeoPosition initCenter = hasAnchor ? anchorTarget : __instance.InitialTargetGeoPosition;
                    double baseTot = totTime > totOff ? (totTime - totOff) : totTime;
                    DynamicPackageManager.GetOrRestorePackage(
                        pkgId, tgt, true, ringRad, initCenter, baseTot, GameTime.missionElapsedTime,
                        LiveDynamicPackageAdapter.Instance);
                    AmmunitionParameters ap = __instance._ap;
                    float vMax = ap != null && ap._maxVelocityInKnots > 1f ? ap._maxVelocityInKnots : 500f;
                    float maxRange = ap != null ? ap._maxLaunchRangeInMiles : 0f;
                    DynamicPackageManager.RegisterMissile(
                        pkgId, __instance, route, axisBrg, false, 0.0, 0.0, vMax, maxRange, anchor, totOff, termSprint);
                }
            }

            if (lrasmAuto && route != null)
            {
                GeoPosition clusterGeo = hasAnchor ? anchorTarget : __instance.InitialTargetGeoPosition;
                LrasmCooperativeAllocator.RegisterMissile(
                    __instance, route, __instance.CurrentIntendedTargetObject, clusterGeo);
            }
        }

        private static void AfterEngageTaskSave(EngageTask __instance, IniHandler ini, string sectionName)
        {
            if (__instance == null || ini == null) return;
            TaskRouteBinding binding;
            if (!RouteRegistry.TryGetTaskBinding(__instance, out binding)) return;
            ini.writeValue(sectionName, RouteCodec.WaypointsKey, RouteCodec.EncodeWaypoints(binding.Waypoints));
            if (binding.TotArrivalTime > 0.0) ini.writeValue(sectionName, RouteCodec.TotKey, binding.TotArrivalTime);
            if (binding.PerShotSpacingSeconds > 0.0) ini.writeValue(sectionName, RouteCodec.TotSpacingKey, binding.PerShotSpacingSeconds);
            if (!binding.SupportsMidCourseThrottle) ini.writeValue(sectionName, RouteCodec.NoThrottleKey, 1);
            if (binding.LrasmAutoSelect) ini.writeValue(sectionName, RouteCodec.LrasmAtrKey, 1);
            if (binding.HasAnchorTarget || binding.DynamicPackageId > 0)
            {
                ini.writeValue(sectionName, RouteCodec.BranchStartKey, binding.BranchStartIndex);
                ini.writeValue(sectionName, RouteCodec.AnchorKey, RouteCodec.EncodeSingleGeo(binding.AnchorTargetGeo));
            }
            if (binding.DynamicPackageId > 0)
            {
                ini.writeValue(sectionName, RouteCodec.PkgIdKey, binding.DynamicPackageId);
                ini.writeValue(sectionName, RouteCodec.AxisBrgKey, binding.AxisBearingDeg);
                ini.writeValue(sectionName, RouteCodec.RingRadKey, binding.RingRadiusNmi);
                if (binding.TotOffsetFromPackageSec > 0.0)
                    ini.writeValue(sectionName, RouteCodec.TotOffKey, binding.TotOffsetFromPackageSec);
            }
        }

        private static void AfterEngageTaskLoad(IniHandler ini, string sectionName, EngageTask __result)
        {
            if (__result == null || ini == null) return;
            if (!ini.doesKeyExist(sectionName, RouteCodec.WaypointsKey)) return;
            string encoded = ini.readValue(sectionName, RouteCodec.WaypointsKey, string.Empty, true);
            List<GeoPosition> waypoints = RouteCodec.DecodeWaypoints(encoded);
            double totTime = ini.doesKeyExist(sectionName, RouteCodec.TotKey)
                ? ini.readValue(sectionName, RouteCodec.TotKey, 0.0, true)
                : 0.0;
            double spacing = ini.doesKeyExist(sectionName, RouteCodec.TotSpacingKey)
                ? ini.readValue(sectionName, RouteCodec.TotSpacingKey, 0.0, true)
                : 0.0;
            int branchStart = ini.doesKeyExist(sectionName, RouteCodec.BranchStartKey)
                ? ini.readValue(sectionName, RouteCodec.BranchStartKey, waypoints.Count, true)
                : waypoints.Count;
            GeoPosition anchorTarget = GeoPosition.zero;
            bool hasAnchor = ini.doesKeyExist(sectionName, RouteCodec.AnchorKey) &&
                RouteCodec.TryDecodeSingleGeo(ini.readValue(sectionName, RouteCodec.AnchorKey, string.Empty, true), out anchorTarget);
            bool supportsThrottle = !(ini.doesKeyExist(sectionName, RouteCodec.NoThrottleKey) &&
                ini.readValue(sectionName, RouteCodec.NoThrottleKey, 0, true) != 0);
            bool lrasmAuto = ini.doesKeyExist(sectionName, RouteCodec.LrasmAtrKey) &&
                ini.readValue(sectionName, RouteCodec.LrasmAtrKey, 0, true) != 0;
            int pkgId = ini.doesKeyExist(sectionName, RouteCodec.PkgIdKey)
                ? ini.readValue(sectionName, RouteCodec.PkgIdKey, 0, true)
                : 0;
            double axisBrg = ini.doesKeyExist(sectionName, RouteCodec.AxisBrgKey)
                ? ini.readValue(sectionName, RouteCodec.AxisBrgKey, 0.0, true)
                : 0.0;
            double ringRad = ini.doesKeyExist(sectionName, RouteCodec.RingRadKey)
                ? ini.readValue(sectionName, RouteCodec.RingRadKey, 0.0, true)
                : 0.0;
            double totOff = ini.doesKeyExist(sectionName, RouteCodec.TotOffKey)
                ? ini.readValue(sectionName, RouteCodec.TotOffKey, 0.0, true)
                : 0.0;
            if (waypoints.Count > 0 || lrasmAuto)
            {
                RouteRegistry.BindTaskRoute(
                    __result, waypoints, totTime, spacing, branchStart, hasAnchor, anchorTarget,
                    pkgId, axisBrg, false, 0.0, 0.0, ringRad, totOff, supportsThrottle, lrasmAuto);
            }
        }
    }
}
