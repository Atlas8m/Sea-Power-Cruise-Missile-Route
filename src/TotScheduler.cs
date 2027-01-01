using System;
using System.Collections.Generic;
using System.Globalization;
using SeaPower;

namespace MissileRoutePlanner
{
    internal sealed class PendingTotLaunch
    {
        internal readonly object LauncherKey;
        internal readonly string LauncherName;
        internal readonly string AmmoId;
        internal readonly string AmmoDisplayName;
        internal readonly ObjectBase TargetObject;
        internal readonly GeoPosition FallbackTargetGeo;
        internal readonly string TargetLabel;
        internal readonly int AxisIndex;
        internal readonly int Salvo;
        internal readonly List<GeoPosition> FullWaypoints;
        internal readonly double ReleaseTime;
        internal readonly double TotArrivalTime;
        internal readonly double PerShotSpacingSeconds;
        internal readonly int BranchStartIndex;
        internal readonly bool HasAnchorTarget;
        internal readonly GeoPosition AnchorTargetGeo;
        internal readonly int DynamicPackageId;
        internal readonly double AxisBearingDeg;
        internal readonly bool HasStandbyFlank;
        internal readonly double FlankBearingDeg;
        internal readonly double FlankRadiusNmi;
        internal readonly double RingRadiusNmi;
        internal readonly double TotOffsetFromPackageSec;
        internal readonly bool LrasmAutoSelect;

        internal PendingTotLaunch(
            object launcherKey,
            string launcherName,
            string ammoId,
            string ammoDisplayName,
            ObjectBase targetObject,
            GeoPosition fallbackTargetGeo,
            string targetLabel,
            int axisIndex,
            int salvo,
            IList<GeoPosition> fullWaypoints,
            double releaseTime,
            double totArrivalTime)
            : this(launcherKey, launcherName, ammoId, ammoDisplayName, targetObject, fallbackTargetGeo, targetLabel,
                   axisIndex, salvo, fullWaypoints, releaseTime, totArrivalTime, 0.0,
                   fullWaypoints != null ? fullWaypoints.Count : 0, false, GeoPosition.zero,
                   0, 0.0, false, 0.0, 0.0, 0.0, 0.0, false)
        {
        }

        internal PendingTotLaunch(
            object launcherKey,
            string launcherName,
            string ammoId,
            string ammoDisplayName,
            ObjectBase targetObject,
            GeoPosition fallbackTargetGeo,
            string targetLabel,
            int axisIndex,
            int salvo,
            IList<GeoPosition> fullWaypoints,
            double releaseTime,
            double totArrivalTime,
            double perShotSpacingSeconds)
            : this(launcherKey, launcherName, ammoId, ammoDisplayName, targetObject, fallbackTargetGeo, targetLabel,
                   axisIndex, salvo, fullWaypoints, releaseTime, totArrivalTime, perShotSpacingSeconds,
                   fullWaypoints != null ? fullWaypoints.Count : 0, false, GeoPosition.zero,
                   0, 0.0, false, 0.0, 0.0, 0.0, 0.0, false)
        {
        }

        internal PendingTotLaunch(
            object launcherKey,
            string launcherName,
            string ammoId,
            string ammoDisplayName,
            ObjectBase targetObject,
            GeoPosition fallbackTargetGeo,
            string targetLabel,
            int axisIndex,
            int salvo,
            IList<GeoPosition> fullWaypoints,
            double releaseTime,
            double totArrivalTime,
            double perShotSpacingSeconds,
            int branchStartIndex,
            bool hasAnchorTarget,
            GeoPosition anchorTargetGeo)
            : this(launcherKey, launcherName, ammoId, ammoDisplayName, targetObject, fallbackTargetGeo, targetLabel,
                   axisIndex, salvo, fullWaypoints, releaseTime, totArrivalTime, perShotSpacingSeconds,
                   branchStartIndex, hasAnchorTarget, anchorTargetGeo,
                   0, 0.0, false, 0.0, 0.0, 0.0, 0.0, false)
        {
        }

        internal PendingTotLaunch(
            object launcherKey,
            string launcherName,
            string ammoId,
            string ammoDisplayName,
            ObjectBase targetObject,
            GeoPosition fallbackTargetGeo,
            string targetLabel,
            int axisIndex,
            int salvo,
            IList<GeoPosition> fullWaypoints,
            double releaseTime,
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
            : this(launcherKey, launcherName, ammoId, ammoDisplayName, targetObject, fallbackTargetGeo, targetLabel,
                   axisIndex, salvo, fullWaypoints, releaseTime, totArrivalTime, perShotSpacingSeconds,
                   branchStartIndex, hasAnchorTarget, anchorTargetGeo,
                   dynamicPackageId, axisBearingDeg, hasStandbyFlank, flankBearingDeg, flankRadiusNmi,
                   ringRadiusNmi, totOffsetFromPackageSec, false)
        {
        }

        internal PendingTotLaunch(
            object launcherKey,
            string launcherName,
            string ammoId,
            string ammoDisplayName,
            ObjectBase targetObject,
            GeoPosition fallbackTargetGeo,
            string targetLabel,
            int axisIndex,
            int salvo,
            IList<GeoPosition> fullWaypoints,
            double releaseTime,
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
            LauncherKey = launcherKey;
            LauncherName = launcherName;
            AmmoId = ammoId;
            AmmoDisplayName = ammoDisplayName;
            TargetObject = targetObject;
            FallbackTargetGeo = fallbackTargetGeo;
            TargetLabel = targetLabel;
            AxisIndex = axisIndex;
            Salvo = salvo;
            FullWaypoints = new List<GeoPosition>(fullWaypoints != null ? fullWaypoints.Count : 0);
            if (fullWaypoints != null)
            {
                for (int i = 0; i < fullWaypoints.Count; i++) FullWaypoints.Add(fullWaypoints[i]);
            }
            ReleaseTime = releaseTime;
            TotArrivalTime = totArrivalTime;
            PerShotSpacingSeconds = perShotSpacingSeconds > 0.0 ? perShotSpacingSeconds : 0.0;
            BranchStartIndex = branchStartIndex < 0 ? 0 : (branchStartIndex > FullWaypoints.Count ? FullWaypoints.Count : branchStartIndex);
            HasAnchorTarget = hasAnchorTarget;
            AnchorTargetGeo = anchorTargetGeo;
            DynamicPackageId = dynamicPackageId;
            AxisBearingDeg = axisBearingDeg;
            HasStandbyFlank = hasStandbyFlank;
            FlankBearingDeg = flankBearingDeg;
            FlankRadiusNmi = flankRadiusNmi;
            RingRadiusNmi = ringRadiusNmi;
            TotOffsetFromPackageSec = totOffsetFromPackageSec;
            LrasmAutoSelect = lrasmAutoSelect;
        }
    }

    internal static class TotScheduler
    {
        private static readonly object Sync = new object();
        private static readonly List<PendingTotLaunch> pending = new List<PendingTotLaunch>();

        internal static int PendingCount
        {
            get { lock (Sync) { return pending.Count; } }
        }

        internal static int TotalPendingMissiles
        {
            get
            {
                lock (Sync)
                {
                    int total = 0;
                    for (int i = 0; i < pending.Count; i++) total += pending[i].Salvo;
                    return total;
                }
            }
        }

        internal static double GetNextReleaseInSeconds(double simNow)
        {
            lock (Sync)
            {
                if (pending.Count == 0) return -1.0;
                double earliest = double.MaxValue;
                for (int i = 0; i < pending.Count; i++)
                {
                    if (pending[i].ReleaseTime < earliest) earliest = pending[i].ReleaseTime;
                }
                double delta = earliest - simNow;
                return delta > 0.0 ? delta : 0.0;
            }
        }

        internal static void Enqueue(PendingTotLaunch item)
        {
            if (item == null) return;
            lock (Sync)
            {
                pending.Add(item);
            }
        }

        internal static int CancelAll()
        {
            lock (Sync)
            {
                int count = pending.Count;
                pending.Clear();
                return count;
            }
        }

        internal static int Tick(double simNow, Action<PendingTotLaunch> releaseCallback)
        {
            List<PendingTotLaunch> due = null;
            lock (Sync)
            {
                for (int i = pending.Count - 1; i >= 0; i--)
                {
                    if (simNow >= pending[i].ReleaseTime)
                    {
                        if (due == null) due = new List<PendingTotLaunch>();
                        due.Add(pending[i]);
                        pending.RemoveAt(i);
                    }
                }
            }

            if (due == null || due.Count == 0) return 0;

            // Fire in chronological release order.
            due.Sort(delegate(PendingTotLaunch a, PendingTotLaunch b)
            {
                return a.ReleaseTime.CompareTo(b.ReleaseTime);
            });

            int released = 0;
            for (int i = 0; i < due.Count; i++)
            {
                try
                {
                    if (releaseCallback != null) releaseCallback(due[i]);
                    released++;
                }
                catch (Exception ex)
                {
                    UnityEngine.Debug.LogWarning("[MissileRoute] TOT scheduled release failed: " + ex.Message);
                }
            }
            return released;
        }

        internal static void ReleaseLiveItem(PendingTotLaunch item)
        {
            if (item == null) return;
            ObjectBase launcher = item.LauncherKey as ObjectBase;
            Aircraft ac = launcher as Aircraft;
            if (launcher == null || launcher.IsDestroyed || (ac != null && (!ac._isInFlight || ac.IsLanding)))
            {
                if (RouteGuidancePatches.VerboseLogging)
                {
                    UnityEngine.Debug.Log(string.Format(
                        CultureInfo.InvariantCulture,
                        "[MissileRoute] Skipped TOT release for {0}: launcher unavailable.",
                        item.LauncherName));
                }
                return;
            }

            ObjectBase targetObj = item.TargetObject;
            GeoPosition targetGeo = item.FallbackTargetGeo;
            if (targetObj != null)
            {
                if (targetObj.IsDestroyed)
                {
                    if (RouteGuidancePatches.VerboseLogging)
                    {
                        UnityEngine.Debug.Log(string.Format(
                            CultureInfo.InvariantCulture,
                            "[MissileRoute] Skipped TOT release for {0}: target already destroyed.",
                            item.LauncherName));
                    }
                    return;
                }
                if (!targetObj._geoPosition.IsInvalid()) targetGeo = targetObj._geoPosition;
            }

            EngageTask task = RouteGuidancePatches.IssueRoutedLaunch(
                launcher,
                item.AmmoId,
                targetObj,
                targetGeo,
                item.Salvo,
                item.FullWaypoints,
                item.TotArrivalTime,
                item.PerShotSpacingSeconds,
                item.BranchStartIndex,
                item.HasAnchorTarget,
                item.AnchorTargetGeo,
                item.DynamicPackageId,
                item.AxisBearingDeg,
                item.HasStandbyFlank,
                item.FlankBearingDeg,
                item.FlankRadiusNmi,
                item.RingRadiusNmi,
                item.TotOffsetFromPackageSec,
                item.LrasmAutoSelect);

            if (task != null && RouteGuidancePatches.VerboseLogging)
            {
                UnityEngine.Debug.Log(string.Format(
                    CultureInfo.InvariantCulture,
                    "[MissileRoute] TOT released task uid={0}: {1} firing {2}x {3} (Axis #{4}, {5} WPs, TOT={6:0.0}s)",
                    task._uid,
                    item.LauncherName,
                    item.Salvo,
                    item.AmmoDisplayName,
                    item.AxisIndex + 1,
                    item.FullWaypoints.Count,
                    item.TotArrivalTime));
            }
        }

        internal static string FormatDuration(double seconds)
        {
            if (seconds < 0.0) seconds = 0.0;
            int total = (int)Math.Round(seconds);
            int mins = total / 60;
            int secs = total % 60;
            return string.Format(CultureInfo.InvariantCulture, "{0}:{1:00}", mins, secs);
        }
    }
}
