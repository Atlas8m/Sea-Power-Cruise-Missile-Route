using System;
using System.Collections.Generic;
using SeaPower;

namespace MissileRoutePlanner
{
    internal sealed class PlannedAxisLaunch
    {
        internal readonly LauncherInfo Launcher;
        internal readonly AmmoOption Ammo;
        internal readonly int TargetIndex;
        internal readonly ObjectBase TargetObject;
        internal readonly GeoPosition TargetGeo;
        internal readonly string TargetLabel;
        internal readonly int AxisIndex;
        internal readonly int Salvo;
        internal readonly List<GeoPosition> FullWaypoints;
        internal int BranchStartIndex;
        internal readonly bool HasAnchorTarget;
        internal readonly GeoPosition AnchorTargetGeo;
        internal double RingRadiusNmi;
        internal double AxisBearingDeg;
        internal bool HasStandbyFlank;
        internal double FlankBearingDeg;
        internal double FlankRadiusNmi;
        internal GeoPosition LiveTargetGeo;
        internal double LiveTargetSpeedKnots;
        internal double LiveTargetCourseDeg;
        internal bool HasAirDogleg;
        internal GeoPosition DoglegPoint;
        internal double TotalRouteNmi;
        internal readonly double StraightNmi;
        internal double FlightSeconds;
        internal double DelaySeconds;
        internal double TotArrivalTime;
        internal double PerShotSpacingSeconds;
        internal bool LrasmAutoSelect;

        internal PlannedAxisLaunch(
            LauncherInfo launcher,
            AmmoOption ammo,
            int targetIndex,
            ObjectBase targetObject,
            GeoPosition targetGeo,
            string targetLabel,
            int axisIndex,
            int salvo,
            List<GeoPosition> fullWaypoints,
            double totalRouteNmi,
            double straightNmi,
            double flightSeconds)
            : this(launcher, ammo, targetIndex, targetObject, targetGeo, targetLabel,
                   axisIndex, salvo, fullWaypoints,
                   fullWaypoints != null ? fullWaypoints.Count : 0, false, GeoPosition.zero,
                   totalRouteNmi, straightNmi, flightSeconds)
        {
        }

        internal PlannedAxisLaunch(
            LauncherInfo launcher,
            AmmoOption ammo,
            int targetIndex,
            ObjectBase targetObject,
            GeoPosition targetGeo,
            string targetLabel,
            int axisIndex,
            int salvo,
            List<GeoPosition> fullWaypoints,
            int branchStartIndex,
            bool hasAnchorTarget,
            GeoPosition anchorTargetGeo,
            double totalRouteNmi,
            double straightNmi,
            double flightSeconds)
        {
            Launcher = launcher;
            Ammo = ammo;
            TargetIndex = targetIndex;
            TargetObject = targetObject;
            TargetGeo = targetGeo;
            TargetLabel = targetLabel;
            AxisIndex = axisIndex;
            Salvo = salvo;
            FullWaypoints = fullWaypoints;
            BranchStartIndex = branchStartIndex;
            HasAnchorTarget = hasAnchorTarget;
            AnchorTargetGeo = anchorTargetGeo;
            TotalRouteNmi = totalRouteNmi;
            StraightNmi = straightNmi;
            FlightSeconds = flightSeconds;
        }
    }

    internal sealed class TargetSubPlanInput
    {
        internal readonly int TargetIndex;
        internal readonly IList<BatchLaunchOrder> ShipOrders;
        internal readonly IList<GeoPosition> TrunkWaypoints;
        internal readonly IList<List<GeoPosition>> AxisBranches;
        internal readonly ObjectBase TargetObject;
        internal readonly GeoPosition TargetGeo;
        internal readonly string TargetLabel;
        internal readonly bool HasAnchorTarget;
        internal readonly GeoPosition AnchorTargetGeo;
        internal readonly double RingRadiusNmi;
        internal readonly GeoPosition LiveTargetGeo;
        internal readonly double LiveTargetSpeedKnots;
        internal readonly double LiveTargetCourseDeg;
        internal readonly bool LrasmAutoSelect;

        internal TargetSubPlanInput(
            int targetIndex,
            IList<BatchLaunchOrder> shipOrders,
            IList<GeoPosition> trunkWaypoints,
            IList<List<GeoPosition>> axisBranches,
            ObjectBase targetObject,
            GeoPosition targetGeo,
            string targetLabel)
            : this(targetIndex, shipOrders, trunkWaypoints, axisBranches, targetObject, targetGeo, targetLabel,
                   targetObject != null, targetGeo, 0.0, targetGeo, 0.0, 0.0, true)
        {
        }

        internal TargetSubPlanInput(
            int targetIndex,
            IList<BatchLaunchOrder> shipOrders,
            IList<GeoPosition> trunkWaypoints,
            IList<List<GeoPosition>> axisBranches,
            ObjectBase targetObject,
            GeoPosition targetGeo,
            string targetLabel,
            bool hasAnchorTarget,
            GeoPosition anchorTargetGeo)
            : this(targetIndex, shipOrders, trunkWaypoints, axisBranches, targetObject, targetGeo, targetLabel,
                   hasAnchorTarget, anchorTargetGeo, 0.0, targetGeo, 0.0, 0.0, true)
        {
        }

        internal TargetSubPlanInput(
            int targetIndex,
            IList<BatchLaunchOrder> shipOrders,
            IList<GeoPosition> trunkWaypoints,
            IList<List<GeoPosition>> axisBranches,
            ObjectBase targetObject,
            GeoPosition targetGeo,
            string targetLabel,
            bool hasAnchorTarget,
            GeoPosition anchorTargetGeo,
            double ringRadiusNmi,
            GeoPosition liveTargetGeo,
            double liveTargetSpeedKnots,
            double liveTargetCourseDeg)
            : this(targetIndex, shipOrders, trunkWaypoints, axisBranches, targetObject, targetGeo, targetLabel,
                   hasAnchorTarget, anchorTargetGeo, ringRadiusNmi, liveTargetGeo, liveTargetSpeedKnots, liveTargetCourseDeg, true)
        {
        }

        internal TargetSubPlanInput(
            int targetIndex,
            IList<BatchLaunchOrder> shipOrders,
            IList<GeoPosition> trunkWaypoints,
            IList<List<GeoPosition>> axisBranches,
            ObjectBase targetObject,
            GeoPosition targetGeo,
            string targetLabel,
            bool hasAnchorTarget,
            GeoPosition anchorTargetGeo,
            double ringRadiusNmi,
            GeoPosition liveTargetGeo,
            double liveTargetSpeedKnots,
            double liveTargetCourseDeg,
            bool lrasmAutoSelect)
        {
            TargetIndex = targetIndex;
            ShipOrders = shipOrders;
            TrunkWaypoints = trunkWaypoints;
            AxisBranches = axisBranches;
            TargetObject = targetObject;
            TargetGeo = targetGeo;
            TargetLabel = targetLabel;
            HasAnchorTarget = hasAnchorTarget;
            AnchorTargetGeo = anchorTargetGeo;
            RingRadiusNmi = ringRadiusNmi;
            LiveTargetGeo = liveTargetGeo;
            LiveTargetSpeedKnots = liveTargetSpeedKnots;
            LiveTargetCourseDeg = liveTargetCourseDeg;
            LrasmAutoSelect = lrasmAutoSelect;
        }
    }

    internal sealed class StrikeLaunchPlan
    {
        internal readonly List<PlannedAxisLaunch> Items = new List<PlannedAxisLaunch>();
        internal double SharedTotArrivalTime;
        internal double MaxFlightSeconds;
        internal double MaxDelaySeconds;
        internal double MinRouteNmi = double.MaxValue;
        internal double MaxRouteNmi;
        internal int DistinctTargetCount;
        internal double ImpactWindowSeconds;
        internal double TotSpacingSeconds;
        internal int AirDoglegCount;
    }

    internal static class MultiAxisPlanner
    {
        internal const int MaxAxes = 8;
        internal const double ImmediateReleaseThresholdSec = 3.0;
        internal const double DefaultIpRadiusNmi = 20.0;
        internal const double MinSectorArcDeg = 10.0;
        internal const double MaxSectorArcDeg = 360.0;
        internal const double DefaultSectorArcDeg = 360.0;
        internal const double SectorArcStepDeg = 10.0;
        internal const double SectorRotationStepDeg = 15.0;
        internal static readonly double[] SectorArcPresets = new double[] { 360.0, 180.0, 120.0, 90.0, 60.0, 30.0, 10.0 };
        internal const double TrunkCorridorStepNmi = 0.25;
        internal const double TrunkCorridorMaxHalfWidthNmi = 0.60;

        internal static double ClampSectorArcDeg(double deg)
        {
            if (double.IsNaN(deg) || double.IsInfinity(deg)) return DefaultSectorArcDeg;
            double rounded = Math.Round(deg);
            if (rounded < MinSectorArcDeg) return MinSectorArcDeg;
            if (rounded > MaxSectorArcDeg) return MaxSectorArcDeg;
            return rounded;
        }

        internal static double NormalizeSignedDeg(double deg)
        {
            if (double.IsNaN(deg) || double.IsInfinity(deg)) return 0.0;
            double r = deg % 360.0;
            if (r > 180.0) r -= 360.0;
            if (r <= -180.0) r += 360.0;
            if (Math.Abs(r) < 0.001) r = 0.0;
            return r;
        }

        internal static double[] GetAxisOffsetsDeg(int axisCount)
        {
            return GetAxisOffsetsDeg(axisCount, DefaultSectorArcDeg);
        }

        // Symmetric relative approach bearings around the sector center.
        // At 360 deg, distributes N axes uniformly around the full circle (step = 360 / N).
        // For 10..350 deg, spans [-arc/2, +arc/2] inclusive so missiles stay strictly inside the requested sector.
        internal static double[] GetAxisOffsetsDeg(int axisCount, double sectorArcDeg)
        {
            if (axisCount <= 1) return new double[] { 0.0 };
            if (axisCount > MaxAxes) axisCount = MaxAxes;

            double arc = ClampSectorArcDeg(sectorArcDeg);
            var offsets = new double[axisCount];
            if (arc >= 359.5)
            {
                double step = 360.0 / axisCount;
                double half = (axisCount - 1) * 0.5;
                for (int i = 0; i < axisCount; i++)
                    offsets[i] = (i - half) * step;
            }
            else
            {
                double step = arc / (axisCount - 1);
                double start = -arc * 0.5;
                for (int i = 0; i < axisCount; i++)
                    offsets[i] = start + i * step;
            }
            return offsets;
        }

        internal static GeoPosition ComputeCentroid(IList<GeoPosition> points)
        {
            if (points == null || points.Count == 0) return GeoPosition.zero;
            double sumLat = 0.0;
            double sumLon = 0.0;
            for (int i = 0; i < points.Count; i++)
            {
                sumLat += points[i].Latitude;
                sumLon += points[i].Longitude;
            }
            return new GeoPosition(sumLat / points.Count, sumLon / points.Count, 0.0);
        }

        internal static List<List<GeoPosition>> GenerateAxisBranches(
            GeoPosition entryPoint,
            GeoPosition targetGeo,
            int axisCount,
            double ipRadiusNmi)
        {
            return GenerateAxisBranches(entryPoint, targetGeo, axisCount, ipRadiusNmi, DefaultSectorArcDeg, 0.0);
        }

        // Generates up to 8 clean non-crossing terminal approach branches around targetGeo within [10..360 deg] sector,
        // optionally rotated by sectorRotationDeg relative to the incoming bearing from entryPoint.
        // Axes with |relOff| > 75 deg from incoming bearing receive an outer flanking standoff WP so missiles never overfly the target.
        internal static List<List<GeoPosition>> GenerateAxisBranches(
            GeoPosition entryPoint,
            GeoPosition targetGeo,
            int axisCount,
            double ipRadiusNmi,
            double sectorArcDeg,
            double sectorRotationDeg)
        {
            var branches = new List<List<GeoPosition>>();
            if (axisCount <= 1) return branches;
            if (axisCount > MaxAxes) axisCount = MaxAxes;

            double approachFrom = RouteMath.BearingDeg(targetGeo, entryPoint);
            double effectiveIp = ipRadiusNmi >= 2.0 ? ipRadiusNmi : DefaultIpRadiusNmi;
            double rot = NormalizeSignedDeg(sectorRotationDeg);

            double[] offsets = GetAxisOffsetsDeg(axisCount, sectorArcDeg);
            for (int i = 0; i < offsets.Length; i++)
            {
                double relOff = NormalizeSignedDeg(offsets[i] + rot);
                double absOff = Math.Abs(relOff);
                var branch = new List<GeoPosition>(2);
                if (absOff > 75.0)
                {
                    int side = (absOff > 179.5 && rot < 0.0) ? -1 : (relOff < 0.0 ? -1 : 1);
                    double flankOff;
                    double flankRadius;
                    if (absOff > 140.0)
                    {
                        // Deep rear flank (e.g. +/-144..180 deg): place standoff flank at +/-90 deg at 1.55x IP
                        // so both incoming and tangent legs clear the entire IP circle cleanly at any radius (5..30 nm).
                        flankOff = side * 90.0;
                        flankRadius = Math.Max(effectiveIp * 1.55, effectiveIp + 3.0);
                    }
                    else
                    {
                        flankOff = side * (absOff * 0.55);
                        flankRadius = Math.Max(effectiveIp * 1.45, effectiveIp + 2.5);
                    }
                    double flankBrg = RouteMath.NormalizeBearingDeg(approachFrom + flankOff);
                    branch.Add(RouteMath.OffsetGeo(targetGeo, flankBrg, flankRadius));
                }
                double ipBrg = RouteMath.NormalizeBearingDeg(approachFrom + relOff);
                branch.Add(RouteMath.OffsetGeo(targetGeo, ipBrg, effectiveIp));
                branches.Add(branch);
            }
            return branches;
        }

        // Fixed-point iterative moving-target intercept predictor (3 iterations converge to <0.01 nm for naval targets).
        // Centers the terminal surround ring on where a moving ship will be when the wave actually arrives.
        internal static GeoPosition SolveMovingTargetIntercept(
            GeoPosition currentTargetGeo,
            double targetSpeedKnots,
            double targetCourseDeg,
            IList<BatchLaunchOrder> shipOrders,
            IList<GeoPosition> trunkWaypoints,
            GeoPosition entryPoint,
            int axisCount,
            double ipRadiusNmi,
            double sectorArcDeg,
            double sectorRotationDeg,
            bool totSyncEnabled,
            out double leadDistanceNmi,
            out double predictedFlightSeconds)
        {
            return SolveMovingTargetIntercept(
                currentTargetGeo, targetSpeedKnots, targetCourseDeg,
                shipOrders, trunkWaypoints, entryPoint,
                axisCount, ipRadiusNmi, sectorArcDeg, sectorRotationDeg,
                totSyncEnabled, RouteMath.MaxLeadHorizonSeconds,
                out leadDistanceNmi, out predictedFlightSeconds);
        }

        internal static GeoPosition SolveMovingTargetIntercept(
            GeoPosition currentTargetGeo,
            double targetSpeedKnots,
            double targetCourseDeg,
            IList<BatchLaunchOrder> shipOrders,
            IList<GeoPosition> trunkWaypoints,
            GeoPosition entryPoint,
            int axisCount,
            double ipRadiusNmi,
            double sectorArcDeg,
            double sectorRotationDeg,
            bool totSyncEnabled,
            double maxLeadHorizonSeconds,
            out double leadDistanceNmi,
            out double predictedFlightSeconds)
        {
            leadDistanceNmi = 0.0;
            predictedFlightSeconds = 0.0;
            if (targetSpeedKnots < RouteMath.MinLeadSpeedKnots || shipOrders == null || shipOrders.Count == 0)
                return currentTargetGeo;

            GeoPosition predicted = currentTargetGeo;
            var singleInput = new TargetSubPlanInput[1];
            for (int iter = 0; iter < 3; iter++)
            {
                List<List<GeoPosition>> tmpBranches = axisCount > 1
                    ? GenerateAxisBranches(entryPoint, predicted, axisCount, ipRadiusNmi, sectorArcDeg, sectorRotationDeg)
                    : null;
                singleInput[0] = new TargetSubPlanInput(
                    0, shipOrders, trunkWaypoints, tmpBranches, null, predicted, string.Empty);
                // Air doglegs never increase MaxFlightSeconds (only shorter legs get doglegs),
                // so skip dogleg binary search during moving-target intercept iterations.
                StrikeLaunchPlan tmpPlan = BuildPackageLaunchPlanCore(singleInput, totSyncEnabled, 0.0, 0.0, false);
                if (tmpPlan.Items.Count == 0) break;

                double repSec;
                if (totSyncEnabled)
                {
                    repSec = tmpPlan.MaxFlightSeconds;
                }
                else
                {
                    double sum = 0.0;
                    for (int i = 0; i < tmpPlan.Items.Count; i++) sum += tmpPlan.Items[i].FlightSeconds;
                    repSec = sum / tmpPlan.Items.Count;
                }
                predictedFlightSeconds = repSec;
                predicted = RouteMath.PredictMovingTargetPosition(
                    currentTargetGeo, targetSpeedKnots, targetCourseDeg, repSec, maxLeadHorizonSeconds, out leadDistanceNmi);
            }
            return predicted;
        }

        // Single-target convenience wrapper (0s spacing default for callers that pass no spacing).
        internal static StrikeLaunchPlan BuildLaunchPlan(
            IList<BatchLaunchOrder> shipOrders,
            IList<GeoPosition> trunkWaypoints,
            IList<List<GeoPosition>> axisBranches,
            GeoPosition targetGeo,
            bool totSyncEnabled,
            double simNow)
        {
            return BuildLaunchPlan(shipOrders, trunkWaypoints, axisBranches, targetGeo, totSyncEnabled, 0.0, simNow);
        }

        internal static StrikeLaunchPlan BuildLaunchPlan(
            IList<BatchLaunchOrder> shipOrders,
            IList<GeoPosition> trunkWaypoints,
            IList<List<GeoPosition>> axisBranches,
            GeoPosition targetGeo,
            bool totSyncEnabled,
            double totSpacingSeconds,
            double simNow)
        {
            var inputs = new List<TargetSubPlanInput>(1);
            inputs.Add(new TargetSubPlanInput(
                0, shipOrders, trunkWaypoints, axisBranches, null, targetGeo, RouteDraft.FormatGeoLabel(targetGeo)));
            return BuildPackageLaunchPlan(inputs, totSyncEnabled, totSpacingSeconds, simNow);
        }

        internal static StrikeLaunchPlan BuildPackageLaunchPlan(
            IList<TargetSubPlanInput> targets,
            bool totSyncEnabled,
            double simNow)
        {
            return BuildPackageLaunchPlan(targets, totSyncEnabled, 0.0, simNow);
        }

        // Builds one unified TOT-synchronized strike plan across 1 or more independent targets, each with 1..8 axes.
        // When totSpacingSeconds > 0, interleaves opposite-side axes and spaces consecutive impacts by totSpacingSeconds
        // so missiles saturate defenses without bunching up or causing warhead fratricide.
        internal static StrikeLaunchPlan BuildPackageLaunchPlan(
            IList<TargetSubPlanInput> targets,
            bool totSyncEnabled,
            double totSpacingSeconds,
            double simNow)
        {
            return BuildPackageLaunchPlanCore(targets, totSyncEnabled, totSpacingSeconds, simNow, true);
        }

        internal static StrikeLaunchPlan BuildPackageLaunchPlanCore(
            IList<TargetSubPlanInput> targets,
            bool totSyncEnabled,
            double totSpacingSeconds,
            double simNow,
            bool allowAirDogleg)
        {
            var plan = new StrikeLaunchPlan();
            double spacing = totSpacingSeconds > 0.0 ? totSpacingSeconds : 0.0;
            plan.TotSpacingSeconds = spacing;
            if (targets == null || targets.Count == 0) return plan;

            var distinctTargets = new HashSet<int>();
            for (int t = 0; t < targets.Count; t++)
            {
                TargetSubPlanInput sub = targets[t];
                if (sub == null || sub.ShipOrders == null || sub.ShipOrders.Count == 0) continue;
                int beforeCount = plan.Items.Count;
                AppendTargetItems(sub, spacing > 0.0, plan);
                if (plan.Items.Count > beforeCount) distinctTargets.Add(sub.TargetIndex);
            }
            plan.DistinctTargetCount = distinctTargets.Count;
            if (plan.Items.Count == 0) return plan;

            if (totSyncEnabled)
            {
                // Order items to interleave opposite-side axes per target (0, half, 1, half+1, ...)
                // so consecutive impacts strike from opposite directions with maximum physical separation.
                var orderIdx = new List<int>(plan.Items.Count);
                for (int i = 0; i < plan.Items.Count; i++) orderIdx.Add(i);

                var maxAxisByTarget = new Dictionary<int, int>();
                for (int i = 0; i < plan.Items.Count; i++)
                {
                    int ti = plan.Items[i].TargetIndex;
                    int ax = plan.Items[i].AxisIndex;
                    int cur;
                    if (!maxAxisByTarget.TryGetValue(ti, out cur) || ax > cur) maxAxisByTarget[ti] = ax;
                }

                orderIdx.Sort(delegate(int ia, int ib)
                {
                    PlannedAxisLaunch a = plan.Items[ia];
                    PlannedAxisLaunch b = plan.Items[ib];
                    int axCountA = maxAxisByTarget[a.TargetIndex] + 1;
                    int axCountB = maxAxisByTarget[b.TargetIndex] + 1;
                    int rankA = InterleavedAxisRank(a.AxisIndex, axCountA);
                    int rankB = InterleavedAxisRank(b.AxisIndex, axCountB);
                    int cmp = rankA.CompareTo(rankB);
                    if (cmp != 0) return cmp;
                    cmp = a.TargetIndex.CompareTo(b.TargetIndex);
                    if (cmp != 0) return cmp;
                    return ia.CompareTo(ib);
                });

                // Assign per-target arrival offsets (different targets still impact simultaneously,
                // while missiles hitting the SAME target are cleanly spaced by `spacing` seconds!).
                var nextSlotByTarget = new Dictionary<int, int>();
                var arrivalOffset = new double[plan.Items.Count];
                double maxImpactOffset = 0.0;
                double minRequiredLaunch = double.MaxValue;

                for (int k = 0; k < orderIdx.Count; k++)
                {
                    int idx = orderIdx[k];
                    PlannedAxisLaunch item = plan.Items[idx];
                    int used;
                    nextSlotByTarget.TryGetValue(item.TargetIndex, out used);
                    arrivalOffset[idx] = used * spacing;
                    nextSlotByTarget[item.TargetIndex] = used + item.Salvo;

                    double lastShotOffset = (used + Math.Max(0, item.Salvo - 1)) * spacing;
                    if (lastShotOffset > maxImpactOffset) maxImpactOffset = lastShotOffset;

                    double reqLaunch = arrivalOffset[idx] - item.FlightSeconds;
                    if (reqLaunch < minRequiredLaunch) minRequiredLaunch = reqLaunch;
                }

                plan.ImpactWindowSeconds = maxImpactOffset;
                plan.SharedTotArrivalTime = simNow - minRequiredLaunch;

                for (int i = 0; i < plan.Items.Count; i++)
                {
                    PlannedAxisLaunch item = plan.Items[i];
                    double delay = (arrivalOffset[i] - item.FlightSeconds) - minRequiredLaunch;
                    if (delay <= ImmediateReleaseThresholdSec) delay = 0.0;
                    item.DelaySeconds = delay;
                    item.TotArrivalTime = simNow + arrivalOffset[i] - minRequiredLaunch;
                    item.PerShotSpacingSeconds = spacing;

                    // Zero-Wait Air Dogleg Sync: fast aircraft cannot hover waiting for TOT countdown.
                    // Absorb launch delay into a smooth lateral dogleg WP so all air flights pickle immediately and egress!
                    if (allowAirDogleg && item.Launcher != null && item.Launcher.IsAircraft && item.DelaySeconds > ImmediateReleaseThresholdSec)
                    {
                        int targetAxisCount = maxAxisByTarget.ContainsKey(item.TargetIndex) ? (maxAxisByTarget[item.TargetIndex] + 1) : 1;
                        if (TryApplyAirDoglegSync(item, arrivalOffset[i] - minRequiredLaunch, targetAxisCount))
                        {
                            plan.AirDoglegCount++;
                        }
                    }

                    if (item.DelaySeconds > plan.MaxDelaySeconds) plan.MaxDelaySeconds = item.DelaySeconds;
                }

                // Refresh min/max route & flight bounds after any air dogleg adjustments.
                plan.MinRouteNmi = double.MaxValue;
                plan.MaxRouteNmi = 0.0;
                plan.MaxFlightSeconds = 0.0;
                for (int i = 0; i < plan.Items.Count; i++)
                {
                    PlannedAxisLaunch it = plan.Items[i];
                    if (it.TotalRouteNmi < plan.MinRouteNmi) plan.MinRouteNmi = it.TotalRouteNmi;
                    if (it.TotalRouteNmi > plan.MaxRouteNmi) plan.MaxRouteNmi = it.TotalRouteNmi;
                    if (it.FlightSeconds > plan.MaxFlightSeconds) plan.MaxFlightSeconds = it.FlightSeconds;
                }
            }

            return plan;
        }

        // Inserts one lateral dogleg timing waypoint between aircraft launch position and its first route point
        // so the aircraft pickles at T=0 and the missile burns off excess TOT time in flight (never exceeding 96% MaxRange).
        private static bool TryApplyAirDoglegSync(PlannedAxisLaunch item, double desiredFlightSeconds, int axisCount)
        {
            if (item == null || item.Launcher == null || item.Ammo == null) return false;
            int maxWps = TomahawkCatalog.GetMaxWaypointsForAmmo(item.Ammo.AmmoId);
            if (item.FullWaypoints.Count >= maxWps) return false;
            if (item.Ammo.MaxVelocityKnots <= 1f) return false;

            double extraSec = desiredFlightSeconds - item.FlightSeconds;
            if (extraSec <= ImmediateReleaseThresholdSec) return false;

            double maxAllowedNmi = item.Ammo.MaxRangeNmi > 0f ? (item.Ammo.MaxRangeNmi * 0.96) : double.MaxValue;
            if (item.TotalRouteNmi >= maxAllowedNmi - 1.5) return false;

            GeoPosition start = item.Launcher.Position;
            GeoPosition nextPt = item.FullWaypoints.Count > 0 ? item.FullWaypoints[0] : item.TargetGeo;
            double legNmi = RouteMath.SafeHaversineNmi(start, nextPt);
            double legBrg = legNmi > 0.5 ? RouteMath.BearingDeg(start, nextPt) : RouteMath.BearingDeg(start, item.TargetGeo);
            GeoPosition mid = legNmi > 0.5 ? RouteMath.OffsetGeo(start, legBrg, legNmi * 0.5) : start;

            bool supportsThrottle = TomahawkCatalog.SupportsMidCourseThrottle(item.Ammo.AmmoId);
            double nomKt = supportsThrottle
                ? (item.Ammo.MaxVelocityKnots * RouteMath.TotNominalCruiseFraction)
                : item.Ammo.MaxVelocityKnots;
            double roughExtraNmi = Math.Min(nomKt * (extraSec / 3600.0), maxAllowedNmi - item.TotalRouteNmi);
            if (roughExtraNmi < 1.5) return false;

            double halfLeg = Math.Max(3.0, legNmi * 0.5);
            double pEstimate = Math.Sqrt(roughExtraNmi * (halfLeg + roughExtraNmi * 0.25));
            double pHi = Math.Max(pEstimate * 1.4, roughExtraNmi * 0.75 + 10.0);

            // Prefer outer/non-crossing side matching axis index; flip if preferred side bends closer to target.
            int prefSign = (axisCount > 1 && item.AxisIndex < (axisCount / 2)) ? -1 : 1;
            double leftBrg = RouteMath.NormalizeBearingDeg(legBrg - 90.0);
            double rightBrg = RouteMath.NormalizeBearingDeg(legBrg + 90.0);
            GeoPosition probeLeft = RouteMath.OffsetGeo(mid, leftBrg, Math.Min(pEstimate, 25.0));
            GeoPosition probeRight = RouteMath.OffsetGeo(mid, rightBrg, Math.Min(pEstimate, 25.0));
            double distLeftToTgt = RouteMath.SafeHaversineNmi(probeLeft, item.TargetGeo);
            double distRightToTgt = RouteMath.SafeHaversineNmi(probeRight, item.TargetGeo);
            double perpBrg;
            if (prefSign < 0)
                perpBrg = (distLeftToTgt + 5.0 < distRightToTgt) ? rightBrg : leftBrg;
            else
                perpBrg = (distRightToTgt + 5.0 < distLeftToTgt) ? leftBrg : rightBrg;

            // Binary search exact lateral offset p on the sphere so FlightSeconds matches desiredFlightSeconds within <0.5s
            // while strictly respecting maxAllowedNmi (96% max missile range).
            var trial = new List<GeoPosition>(item.FullWaypoints.Count + 1);
            trial.Add(mid);
            for (int i = 0; i < item.FullWaypoints.Count; i++) trial.Add(item.FullWaypoints[i]);

            double lo = 1.0;
            double hi = pHi;
            GeoPosition bestPt = RouteMath.OffsetGeo(mid, perpBrg, lo);
            double bestFlight = item.FlightSeconds;
            double bestRoute = item.TotalRouteNmi;
            bool foundValid = false;

            for (int iter = 0; iter < 12; iter++)
            {
                double midP = (lo + hi) * 0.5;
                GeoPosition cand = RouteMath.OffsetGeo(mid, perpBrg, midP);
                trial[0] = cand;
                double candRoute = RouteMath.ComputeTotalRouteNmi(start, trial, item.TargetGeo);
                double candFlight = RouteMath.EstimateTotFlightSeconds(start, trial, item.TargetGeo, item.Ammo.MaxVelocityKnots, supportsThrottle);

                if (candRoute > maxAllowedNmi)
                {
                    hi = midP;
                    continue;
                }

                if (!foundValid || Math.Abs(candFlight - desiredFlightSeconds) < Math.Abs(bestFlight - desiredFlightSeconds))
                {
                    bestPt = cand;
                    bestFlight = candFlight;
                    bestRoute = candRoute;
                    foundValid = true;
                }

                if (candFlight < desiredFlightSeconds) lo = midP;
                else hi = midP;
            }

            if (!foundValid || bestFlight <= item.FlightSeconds + 1.5) return false;

            item.FullWaypoints.Insert(0, bestPt);
            item.BranchStartIndex++;
            item.HasAirDogleg = true;
            item.DoglegPoint = bestPt;
            item.TotalRouteNmi = bestRoute;
            item.FlightSeconds = bestFlight;
            double remainingDelay = desiredFlightSeconds - bestFlight;
            item.DelaySeconds = remainingDelay <= ImmediateReleaseThresholdSec ? 0.0 : remainingDelay;
            return true;
        }

        // Maps axis index 0..K-1 into an opposite-side interleaved sequence so consecutive impacts alternate sides.
        // Example K=8: axes 0,4,1,5,2,6,3,7 get ranks 0,1,2,3,4,5,6,7.
        internal static int InterleavedAxisRank(int axisIndex, int axisCount)
        {
            if (axisCount <= 2) return axisIndex;
            int half = (axisCount + 1) / 2;
            if (axisIndex < half) return axisIndex * 2;
            return (axisIndex - half) * 2 + 1;
        }

        private static void AppendTargetItems(TargetSubPlanInput sub, bool applyCorridorSeparation, StrikeLaunchPlan plan)
        {
            int axisCount = (sub.AxisBranches != null && sub.AxisBranches.Count > 1) ? sub.AxisBranches.Count : 1;

            var origins = new List<GeoPosition>(sub.ShipOrders.Count);
            var sortedOrders = new List<BatchLaunchOrder>(sub.ShipOrders.Count);
            for (int i = 0; i < sub.ShipOrders.Count; i++)
            {
                BatchLaunchOrder ord = sub.ShipOrders[i];
                if (ord != null && ord.Launcher != null && ord.Ammo != null && ord.Salvo > 0)
                {
                    origins.Add(ord.Launcher.Position);
                    sortedOrders.Add(ord);
                }
            }
            if (sortedOrders.Count == 0) return;

            GeoPosition centroid = ComputeCentroid(origins);
            GeoPosition aimRef = (sub.TrunkWaypoints != null && sub.TrunkWaypoints.Count > 0)
                ? sub.TrunkWaypoints[0]
                : sub.TargetGeo;
            double forwardRad = RouteMath.BearingDeg(centroid, aimRef) * (Math.PI / 180.0);
            double rightEast = Math.Cos(forwardRad);
            double rightNorth = -Math.Sin(forwardRad);
            double cosLat = Math.Cos(centroid.Latitude * (Math.PI / 180.0));

            sortedOrders.Sort(delegate(BatchLaunchOrder a, BatchLaunchOrder b)
            {
                double ae = (a.Launcher.Position.Longitude - centroid.Longitude) * cosLat;
                double an = a.Launcher.Position.Latitude - centroid.Latitude;
                double be = (b.Launcher.Position.Longitude - centroid.Longitude) * cosLat;
                double bn = b.Launcher.Position.Latitude - centroid.Latitude;
                double aLat = ae * rightEast + an * rightNorth;
                double bLat = be * rightEast + bn * rightNorth;
                int cmp = aLat.CompareTo(bLat);
                if (cmp != 0) return cmp;
                return StringComparer.OrdinalIgnoreCase.Compare(a.Launcher.Name, b.Launcher.Name);
            });

            int totalMissiles = 0;
            for (int i = 0; i < sortedOrders.Count; i++) totalMissiles += sortedOrders[i].Salvo;
            if (totalMissiles <= 0) return;

            var slotOrder = new List<BatchLaunchOrder>(totalMissiles);
            for (int i = 0; i < sortedOrders.Count; i++)
            {
                for (int s = 0; s < sortedOrders[i].Salvo; s++) slotOrder.Add(sortedOrders[i]);
            }

            var grouped = new List<KeyValuePair<BatchLaunchOrder, KeyValuePair<int, int>>>();
            for (int m = 0; m < totalMissiles; m++)
            {
                int axisIdx = axisCount > 1 ? ((m * axisCount) / totalMissiles) : 0;
                BatchLaunchOrder ord = slotOrder[m];
                bool merged = false;
                for (int g = 0; g < grouped.Count; g++)
                {
                    if (ReferenceEquals(grouped[g].Key.Launcher.Key, ord.Launcher.Key) &&
                        StringComparer.OrdinalIgnoreCase.Equals(grouped[g].Key.Ammo.AmmoId, ord.Ammo.AmmoId) &&
                        grouped[g].Value.Key == axisIdx)
                    {
                        grouped[g] = new KeyValuePair<BatchLaunchOrder, KeyValuePair<int, int>>(
                            grouped[g].Key,
                            new KeyValuePair<int, int>(axisIdx, grouped[g].Value.Value + 1));
                        merged = true;
                        break;
                    }
                }
                if (!merged)
                {
                    grouped.Add(new KeyValuePair<BatchLaunchOrder, KeyValuePair<int, int>>(
                        ord,
                        new KeyValuePair<int, int>(axisIdx, 1)));
                }
            }

            for (int g = 0; g < grouped.Count; g++)
            {
                BatchLaunchOrder ord = grouped[g].Key;
                int axisIdx = grouped[g].Value.Key;
                int count = grouped[g].Value.Value;

                var fullWps = new List<GeoPosition>();
                if (sub.TrunkWaypoints != null && sub.TrunkWaypoints.Count > 0)
                {
                    // Gently separate parallel groups across a narrow +/-0.25..0.60 nm corridor along shared trunk WPs
                    // so missiles from different ships/axes never stack on the exact same air corridor point.
                    double lateralNm = 0.0;
                    if (applyCorridorSeparation && grouped.Count > 1)
                    {
                        double centered = g - (grouped.Count - 1) * 0.5;
                        lateralNm = centered * TrunkCorridorStepNmi;
                        if (lateralNm > TrunkCorridorMaxHalfWidthNmi) lateralNm = TrunkCorridorMaxHalfWidthNmi;
                        if (lateralNm < -TrunkCorridorMaxHalfWidthNmi) lateralNm = -TrunkCorridorMaxHalfWidthNmi;
                    }

                    for (int w = 0; w < sub.TrunkWaypoints.Count; w++)
                    {
                        GeoPosition wp = sub.TrunkWaypoints[w];
                        if (Math.Abs(lateralNm) > 0.01)
                        {
                            GeoPosition prevRef = w > 0 ? sub.TrunkWaypoints[w - 1] : centroid;
                            GeoPosition nextRef = (w + 1 < sub.TrunkWaypoints.Count) ? sub.TrunkWaypoints[w + 1] : sub.TargetGeo;
                            double legBrg = RouteMath.BearingDeg(prevRef, nextRef);
                            double perpBrg = RouteMath.NormalizeBearingDeg(legBrg + (lateralNm >= 0.0 ? 90.0 : -90.0));
                            wp = RouteMath.OffsetGeo(wp, perpBrg, Math.Abs(lateralNm));
                        }
                        fullWps.Add(wp);
                    }
                }
                int trunkCount = fullWps.Count;
                double ringRad = 0.0;
                double axisBrg = RouteMath.BearingDeg(sub.TargetGeo, ord.Launcher.Position);
                bool hasFlank = false;
                double flankBrg = 0.0;
                double flankRad = 0.0;
                if (axisCount > 1 && axisIdx >= 0 && axisIdx < sub.AxisBranches.Count && sub.AxisBranches[axisIdx] != null)
                {
                    List<GeoPosition> br = sub.AxisBranches[axisIdx];
                    for (int b = 0; b < br.Count; b++) fullWps.Add(br[b]);
                    if (br.Count > 0)
                    {
                        GeoPosition ip = br[br.Count - 1];
                        ringRad = sub.RingRadiusNmi > 0.01 ? sub.RingRadiusNmi : RouteMath.SafeHaversineNmi(sub.TargetGeo, ip);
                        axisBrg = RouteMath.BearingDeg(sub.TargetGeo, ip);
                        if (br.Count >= 2)
                        {
                            hasFlank = true;
                            flankBrg = RouteMath.BearingDeg(sub.TargetGeo, br[0]);
                            flankRad = RouteMath.SafeHaversineNmi(sub.TargetGeo, br[0]);
                        }
                    }
                }
                int branchStartIdx = (axisCount > 1 && fullWps.Count > trunkCount) ? trunkCount : fullWps.Count;

                double routeNmi = RouteMath.ComputeTotalRouteNmi(ord.Launcher.Position, fullWps, sub.TargetGeo);
                double straightNmi = RouteMath.SafeHaversineNmi(ord.Launcher.Position, sub.TargetGeo);
                bool supportsThrottle = TomahawkCatalog.SupportsMidCourseThrottle(ord.Ammo.AmmoId);
                double flightSec = RouteMath.EstimateTotFlightSeconds(
                    ord.Launcher.Position, fullWps, sub.TargetGeo, ord.Ammo.MaxVelocityKnots, supportsThrottle);

                if (routeNmi < plan.MinRouteNmi) plan.MinRouteNmi = routeNmi;
                if (routeNmi > plan.MaxRouteNmi) plan.MaxRouteNmi = routeNmi;
                if (flightSec > plan.MaxFlightSeconds) plan.MaxFlightSeconds = flightSec;

                var planned = new PlannedAxisLaunch(
                    ord.Launcher,
                    ord.Ammo,
                    sub.TargetIndex,
                    sub.TargetObject,
                    sub.TargetGeo,
                    sub.TargetLabel,
                    axisIdx,
                    count,
                    fullWps,
                    branchStartIdx,
                    sub.HasAnchorTarget,
                    sub.AnchorTargetGeo,
                    routeNmi,
                    straightNmi,
                    flightSec);
                planned.RingRadiusNmi = ringRad;
                planned.AxisBearingDeg = axisBrg;
                planned.HasStandbyFlank = hasFlank;
                planned.FlankBearingDeg = flankBrg;
                planned.FlankRadiusNmi = flankRad;
                planned.LiveTargetGeo = sub.LiveTargetGeo;
                planned.LiveTargetSpeedKnots = sub.LiveTargetSpeedKnots;
                planned.LiveTargetCourseDeg = sub.LiveTargetCourseDeg;
                planned.LrasmAutoSelect = sub.LrasmAutoSelect && TomahawkCatalog.IsLrasmAmmoId(ord.Ammo.AmmoId);
                plan.Items.Add(planned);
            }
        }
    }
}
