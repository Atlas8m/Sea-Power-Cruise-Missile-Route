using System;
using System.Collections.Generic;
using SeaPower;
using UnityEngine;

namespace MissileRoutePlanner
{
    internal static class RouteMath
    {
        // Sea Power world unit conversion verified from Seapower-Scripts:
        // 1 knot = 0.0076554087 Unity units/s => 1 nmi = 0.0076554087 * 3600 = 27.55947132 Unity units.
        internal const float KnotsToUnityPerSec = 0.0076554087f;
        internal const float NmiToUnity = 27.55947132f;
        internal const float MinSwitchRadiusNmi = 0.25f;
        internal const float MaxSwitchRadiusCapNmi = 2.5f;
        internal const float MinCruiseFloorMarginNmi = 6.0f;
        internal const float MinCruiseFloorAbsoluteNmi = 18.0f;
        internal const float WarnFirstWpCloseNmi = 3.0f;
        internal const double EarthRadiusNmi = 3440.065;
        internal const float TotNominalCruiseFraction = 0.96f;
        internal const float TotMinSpeedFraction = 0.85f;
        internal const double TotLaunchBoostPadSec = 12.0;
        internal const double MinLeadSpeedKnots = 1.5;
        internal const double MaxLeadHorizonSeconds = 3600.0;
        internal const double MaxLeadDistanceNmi = 60.0;
        internal const double MaxDynamicIpShiftNmi = 25.0;

        internal static double ComputeTotalRouteNmi(
            GeoPosition start,
            IList<GeoPosition> waypoints,
            GeoPosition end)
        {
            double total = 0.0;
            GeoPosition prev = start;
            if (waypoints != null)
            {
                for (int i = 0; i < waypoints.Count; i++)
                {
                    total += SafeHaversineNmi(prev, waypoints[i]);
                    prev = waypoints[i];
                }
            }
            total += SafeHaversineNmi(prev, end);
            return total;
        }

        internal static double ComputeRemainingRouteNmi(
            GeoPosition currentPos,
            IList<GeoPosition> waypoints,
            int currentIndex,
            GeoPosition finalTarget)
        {
            double total = 0.0;
            GeoPosition prev = currentPos;
            if (waypoints != null)
            {
                for (int i = Math.Max(0, currentIndex); i < waypoints.Count; i++)
                {
                    total += SafeHaversineNmi(prev, waypoints[i]);
                    prev = waypoints[i];
                }
            }
            total += SafeHaversineNmi(prev, finalTarget);
            return total;
        }

        internal static double SafeHaversineNmi(GeoPosition a, GeoPosition b)
        {
            double d = GeoPosition.HaversineDistanceNmi(a, b);
            if (double.IsNaN(d) || double.IsInfinity(d) || d < 0.0) return 0.0;
            return d;
        }

        internal static float FlatDistance(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x;
            float dz = a.z - b.z;
            return (float)Math.Sqrt((double)dx * dx + (double)dz * dz);
        }

        internal static float ComputeTurnRadiusUnity(float speedUnity, float maxTurnRateDeg, float maxTurnG)
        {
            if (speedUnity <= 0.0001f) return 0.0f;
            // Constants verified from SeaPower.Missile.MinTurnRadiusUnity (avoiding its maxTurnG<=0 float.MaxValue bug).
            const float UnityToMeters = 67.200066f;
            const float MetersToUnity = 0.0148809375f;
            float speedMps = speedUnity * UnityToMeters;
            float turnRad = Math.Max(0.5f, maxTurnRateDeg) * ((float)Math.PI / 180.0f);
            float rRateMeters = speedMps / turnRad;
            float rGMeters = maxTurnG > 0.01f ? (speedMps * speedMps) / (maxTurnG * 9.8f) : 0.0f;
            return Math.Max(rRateMeters, rGMeters) * MetersToUnity;
        }

        internal static float ComputeSwitchRadiusUnity(
            float speedUnity,
            float maxTurnRateDeg,
            float maxTurnG,
            Vector3 prevAnchor,
            Vector3 currentWp,
            Vector3 nextTarget)
        {
            float turnRadius = ComputeTurnRadiusUnity(speedUnity, maxTurnRateDeg, maxTurnG);
            float legLength = FlatDistance(prevAnchor, currentWp);

            Vector3 inDir = new Vector3(currentWp.x - prevAnchor.x, 0f, currentWp.z - prevAnchor.z);
            Vector3 outDir = new Vector3(nextTarget.x - currentWp.x, 0f, nextTarget.z - currentWp.z);
            float inMag = inDir.magnitude;
            float outMag = outDir.magnitude;

            float lead = Math.Max(MinSwitchRadiusNmi * NmiToUnity, turnRadius * 0.9f);
            if (inMag > 0.001f && outMag > 0.001f)
            {
                float dot = Mathf.Clamp(Vector3.Dot(inDir / inMag, outDir / outMag), -1f, 1f);
                // Turn deflection angle in radians (0 = straight, pi = 180 deg U-turn).
                float deflection = (float)Math.Acos(dot);
                float clampedHalf = Math.Min(deflection * 0.5f, 72f * (float)Math.PI / 180f);
                float tanLead = turnRadius * (float)Math.Tan(clampedHalf);
                if (tanLead > lead) lead = tanLead;
            }

            float absoluteCap = Math.Max(MaxSwitchRadiusCapNmi * NmiToUnity, turnRadius * 2.5f);
            if (lead > absoluteCap) lead = absoluteCap;
            if (legLength > 0.01f)
            {
                float legCap = Math.Max(MinSwitchRadiusNmi * NmiToUnity, legLength * 0.45f);
                if (lead > legCap) lead = legCap;
            }
            return lead;
        }

        internal static bool ShouldAdvanceWaypoint(
            Vector3 missilePos,
            Vector3 prevAnchor,
            Vector3 currentWp,
            Vector3 nextTarget,
            float switchRadiusUnity,
            bool allowOvershootPlane)
        {
            float distToWp = FlatDistance(missilePos, currentWp);
            if (distToWp <= switchRadiusUnity) return true;
            if (!allowOvershootPlane) return false;

            // Half-plane pass guard: prevents a fast missile from orbiting if it crosses beside the WP.
            Vector3 seg = new Vector3(currentWp.x - prevAnchor.x, 0f, currentWp.z - prevAnchor.z);
            float segLen = seg.magnitude;
            if (segLen < 0.001f) return false;

            Vector3 segDir = seg / segLen;
            Vector3 relFromWp = new Vector3(missilePos.x - currentWp.x, 0f, missilePos.z - currentWp.z);
            float alongPastWp = Vector3.Dot(relFromWp, segDir);
            if (alongPastWp <= 0f) return false;

            // Only treat as passed when reasonably near the waypoint corridor (within 4x switch radius or 5 nmi).
            float corridorLimit = Math.Max(switchRadiusUnity * 4.0f, 5.0f * NmiToUnity);
            return distToWp <= corridorLimit;
        }

        internal static float ComputeSafeCruiseFloorUnity(AmmunitionParameters ap)
        {
            float floor = MinCruiseFloorAbsoluteNmi * NmiToUnity;
            if (ap == null) return floor;
            float margin = MinCruiseFloorMarginNmi * NmiToUnity;
            float candidates = Math.Max(ap._terminalApproachDist, ap._finalFlightPhaseDistToTargetUnity);
            candidates = Math.Max(candidates, ap._seekerActiveRange);
            candidates = Math.Max(candidates, ap._seekerPassiveRange);
            if (candidates + margin > floor) floor = candidates + margin;
            return floor;
        }

        internal static Vector3 ComputeVirtualTargetUnity(
            Vector3 missilePos,
            Vector3 missileForward,
            Vector3 currentWpPos,
            float remainingRouteDistUnity,
            float safeCruiseFloorUnity,
            float referenceY)
        {
            Vector3 toWp = new Vector3(currentWpPos.x - missilePos.x, 0f, currentWpPos.z - missilePos.z);
            float mag = toWp.magnitude;
            Vector3 dir;
            if (mag > 0.0001f)
            {
                dir = toWp / mag;
            }
            else
            {
                Vector3 fwdFlat = new Vector3(missileForward.x, 0f, missileForward.z);
                float fwdMag = fwdFlat.magnitude;
                dir = fwdMag > 0.0001f ? (fwdFlat / fwdMag) : Vector3.forward;
            }

            float projectedDistance = Math.Max(remainingRouteDistUnity, safeCruiseFloorUnity);
            if (float.IsNaN(projectedDistance) || float.IsInfinity(projectedDistance) || projectedDistance < 1.0f)
                projectedDistance = MinCruiseFloorAbsoluteNmi * NmiToUnity;

            return new Vector3(
                missilePos.x + dir.x * projectedDistance,
                referenceY,
                missilePos.z + dir.z * projectedDistance);
        }

        internal static double EstimateFlightMinutes(double routeNmi, float speedKnots)
        {
            if (routeNmi <= 0.0 || speedKnots <= 1.0f) return 0.0;
            return (routeNmi / speedKnots) * 60.0;
        }

        internal static double NormalizeBearingDeg(double deg)
        {
            double r = deg % 360.0;
            return r < 0.0 ? r + 360.0 : r;
        }

        internal static double BearingDeg(GeoPosition from, GeoPosition to)
        {
            const double DegToRad = Math.PI / 180.0;
            const double RadToDeg = 180.0 / Math.PI;
            double lat1 = from.Latitude * DegToRad;
            double lat2 = to.Latitude * DegToRad;
            double dLon = (to.Longitude - from.Longitude) * DegToRad;
            double y = Math.Sin(dLon) * Math.Cos(lat2);
            double x = Math.Cos(lat1) * Math.Sin(lat2) - Math.Sin(lat1) * Math.Cos(lat2) * Math.Cos(dLon);
            if (Math.Abs(x) < 1e-12 && Math.Abs(y) < 1e-12) return 0.0;
            return NormalizeBearingDeg(Math.Atan2(y, x) * RadToDeg);
        }

        internal static GeoPosition OffsetGeo(GeoPosition origin, double bearingDeg, double distanceNmi)
        {
            if (distanceNmi <= 1e-6) return origin;
            const double DegToRad = Math.PI / 180.0;
            const double RadToDeg = 180.0 / Math.PI;
            double lat1 = origin.Latitude * DegToRad;
            double lon1 = origin.Longitude * DegToRad;
            double brg = bearingDeg * DegToRad;
            double angDist = distanceNmi / EarthRadiusNmi;

            double sinLat1 = Math.Sin(lat1);
            double cosLat1 = Math.Cos(lat1);
            double sinDist = Math.Sin(angDist);
            double cosDist = Math.Cos(angDist);

            double sinLat2 = sinLat1 * cosDist + cosLat1 * sinDist * Math.Cos(brg);
            if (sinLat2 > 1.0) sinLat2 = 1.0;
            if (sinLat2 < -1.0) sinLat2 = -1.0;
            double lat2 = Math.Asin(sinLat2);
            double lon2 = lon1 + Math.Atan2(
                Math.Sin(brg) * sinDist * cosLat1,
                cosDist - sinLat1 * sinLat2);

            double lonDeg = lon2 * RadToDeg;
            while (lonDeg > 180.0) lonDeg -= 360.0;
            while (lonDeg < -180.0) lonDeg += 360.0;
            return new GeoPosition(lat2 * RadToDeg, lonDeg, 0.0);
        }

        internal static bool ExtractVelocityKnotsAndCourse(
            Vector3 unityVelocity,
            out double speedKnots,
            out double courseDeg)
        {
            speedKnots = 0.0;
            courseDeg = 0.0;
            if (float.IsNaN(unityVelocity.x) || float.IsInfinity(unityVelocity.x) ||
                float.IsNaN(unityVelocity.z) || float.IsInfinity(unityVelocity.z))
                return false;

            double flatUnity = Math.Sqrt((double)unityVelocity.x * unityVelocity.x + (double)unityVelocity.z * unityVelocity.z);
            double kts = flatUnity / KnotsToUnityPerSec;
            if (kts < 0.5 || double.IsNaN(kts) || double.IsInfinity(kts)) return false;
            speedKnots = kts;
            courseDeg = NormalizeBearingDeg(Math.Atan2(unityVelocity.x, unityVelocity.z) * (180.0 / Math.PI));
            return true;
        }

        internal static GeoPosition PredictMovingTargetPosition(
            GeoPosition currentTargetGeo,
            double targetSpeedKnots,
            double targetCourseDeg,
            double flightSeconds,
            out double leadDistanceNmi)
        {
            return PredictMovingTargetPosition(
                currentTargetGeo, targetSpeedKnots, targetCourseDeg, flightSeconds,
                MaxLeadHorizonSeconds, out leadDistanceNmi);
        }

        internal static GeoPosition PredictMovingTargetPosition(
            GeoPosition currentTargetGeo,
            double targetSpeedKnots,
            double targetCourseDeg,
            double flightSeconds,
            double maxLeadHorizonSeconds,
            out double leadDistanceNmi)
        {
            leadDistanceNmi = 0.0;
            if (targetSpeedKnots < MinLeadSpeedKnots || flightSeconds <= 1.0 ||
                double.IsNaN(targetSpeedKnots) || double.IsInfinity(targetSpeedKnots) ||
                double.IsNaN(flightSeconds) || double.IsInfinity(flightSeconds))
            {
                return currentTargetGeo;
            }

            double horizon = maxLeadHorizonSeconds > 1.0 ? maxLeadHorizonSeconds : MaxLeadHorizonSeconds;
            double clampedSec = Math.Min(flightSeconds, horizon);
            double dist = targetSpeedKnots * (clampedSec / 3600.0);
            if (dist > MaxLeadDistanceNmi) dist = MaxLeadDistanceNmi;
            if (dist < 0.05) return currentTargetGeo;

            leadDistanceNmi = dist;
            return OffsetGeo(currentTargetGeo, targetCourseDeg, dist);
        }

        internal static double EstimateTotFlightSeconds(
            GeoPosition start,
            IList<GeoPosition> waypoints,
            GeoPosition target,
            float maxVelocityKnots)
        {
            return EstimateTotFlightSeconds(start, waypoints, target, maxVelocityKnots, true);
        }

        internal static double EstimateTotFlightSeconds(
            GeoPosition start,
            IList<GeoPosition> waypoints,
            GeoPosition target,
            float maxVelocityKnots,
            bool supportsMidCourseThrottle)
        {
            if (maxVelocityKnots <= 1.0f) return 0.0;
            if (waypoints == null || waypoints.Count == 0)
            {
                double directNmi = SafeHaversineNmi(start, target);
                return (directNmi / maxVelocityKnots) * 3600.0 + TotLaunchBoostPadSec;
            }

            double preIpNmi = 0.0;
            GeoPosition prev = start;
            for (int i = 0; i < waypoints.Count; i++)
            {
                preIpNmi += SafeHaversineNmi(prev, waypoints[i]);
                prev = waypoints[i];
            }
            double finalLegNmi = SafeHaversineNmi(waypoints[waypoints.Count - 1], target);
            double nomCruiseKt = supportsMidCourseThrottle
                ? (maxVelocityKnots * TotNominalCruiseFraction)
                : maxVelocityKnots;
            return (preIpNmi / nomCruiseKt + finalLegNmi / maxVelocityKnots) * 3600.0 + TotLaunchBoostPadSec;
        }

        internal static float ComputeTotCruiseSpeedKnots(
            GeoPosition missileGeo,
            IList<GeoPosition> waypoints,
            int currentIndex,
            GeoPosition finalTarget,
            double totArrivalTime,
            double simNow,
            float maxVelocityKnots)
        {
            if (maxVelocityKnots <= 1.0f || totArrivalTime <= 0.0 || waypoints == null || waypoints.Count == 0)
                return maxVelocityKnots;

            double timeLeftTotal = totArrivalTime - simNow;
            if (timeLeftTotal <= 2.0) return maxVelocityKnots;

            int idx = Math.Max(0, currentIndex);
            if (idx >= waypoints.Count) return maxVelocityKnots;

            double preIpNmi = 0.0;
            GeoPosition prev = missileGeo;
            for (int i = idx; i < waypoints.Count; i++)
            {
                preIpNmi += SafeHaversineNmi(prev, waypoints[i]);
                prev = waypoints[i];
            }
            double finalLegNmi = SafeHaversineNmi(waypoints[waypoints.Count - 1], finalTarget);
            double finalLegSec = (finalLegNmi / maxVelocityKnots) * 3600.0;
            double timeToIp = timeLeftTotal - finalLegSec;

            double desiredKt;
            if (preIpNmi >= 1.5 && timeToIp > 2.0)
            {
                desiredKt = (preIpNmi * 3600.0) / timeToIp;
            }
            else if (timeToIp <= 2.0)
            {
                desiredKt = maxVelocityKnots;
            }
            else
            {
                desiredKt = ((preIpNmi + finalLegNmi) * 3600.0) / timeLeftTotal;
            }

            float minKt = maxVelocityKnots * TotMinSpeedFraction;
            if (double.IsNaN(desiredKt) || double.IsInfinity(desiredKt)) return maxVelocityKnots;
            if (desiredKt < minKt) return minKt;
            if (desiredKt > maxVelocityKnots) return maxVelocityKnots;
            return (float)desiredKt;
        }
    }
}
