using System;
using System.Collections.Generic;
using SeaPower;
using UnityEngine;

namespace MissileRoutePlanner
{
    internal enum GuidancePhase : byte
    {
        MidCourse = 0,
        TerminalSprint = 1,
        Finished = 2
    }

    internal struct MissileAgent
    {
        internal int AgentId;
        internal object NativeMissileRef;
        internal ActiveMissileRoute Route;
        internal double AxisBearingDeg;
        internal bool HasStandbyFlank;
        internal double FlankBearingDeg;
        internal double FlankRadiusNmi;
        internal float VMinKts;
        internal float VMaxKts;
        internal float MaxRangeNmi;
        internal GeoPosition LaunchGeo;
        internal GeoPosition LastObservedGeo;
        internal double DistanceFlownNmi;
        internal double TotOffsetSec;
        internal GeoPosition CachedEntryPoint;
        internal GeoPosition CachedFlankPoint;
        internal GeoPosition CachedDoglegPoint;
        internal bool HasDelayDogleg;
        internal sbyte DoglegSideSign;
        internal bool NeedsWaypointPush;
        internal GuidancePhase Phase;
    }

    internal interface IDynamicPackageAdapter
    {
        bool TryQueryPlayerTrack(object targetHandle, out GeoPosition pos, out double speedKnots, out double courseDeg);
        bool IsMissileAlive(object missileRef);
        GeoPosition GetMissileGeo(object missileRef);
        double GetMissileHeadingDeg(object missileRef);
        void ApplyRouteAndThrottle(
            ref MissileAgent agent,
            GeoPosition activeRingCenter,
            double ringRadiusNmi,
            double filteredVelNorthKts,
            double filteredVelEastKts,
            double consensusTotSec,
            double simTimeSec);
        void ReleaseMissileVisual(object missileRef);
    }

    internal sealed class LiveDynamicPackageAdapter : IDynamicPackageAdapter
    {
        internal static readonly LiveDynamicPackageAdapter Instance = new LiveDynamicPackageAdapter();

        private LiveDynamicPackageAdapter() { }

        public bool TryQueryPlayerTrack(object targetHandle, out GeoPosition pos, out double speedKnots, out double courseDeg)
        {
            pos = GeoPosition.zero;
            speedKnots = 0.0;
            courseDeg = 0.0;

            ObjectBase target = targetHandle as ObjectBase;
            if (target == null || target.IsDestroyed) return false;

            LandUnit land = target as LandUnit;
            if (land != null && !land._isMobile) return false;

            Taskforce tf = Globals._playerTaskforce;
            if (tf == null || tf.PlottingTable == null) return false;

            Vehicle track = tf.PlottingTable.VehicleForObject(target);
            if (track == null || !track.HasLiveTrack) return false;
            if (track.Position == null) return false;

            GeoPosition g = track.Position.Value;
            if (g.IsInvalid()) return false;

            pos = g;
            if (!RouteMath.ExtractVelocityKnotsAndCourse(track.UnityVelocityVector, out speedKnots, out courseDeg))
            {
                speedKnots = 0.0;
                courseDeg = 0.0;
            }
            return true;
        }

        public bool IsMissileAlive(object missileRef)
        {
            return RouteRegistry.IsMissileAliveSafe(missileRef as Missile);
        }

        public GeoPosition GetMissileGeo(object missileRef)
        {
            Missile m = missileRef as Missile;
            return m != null ? m._geoPosition : GeoPosition.zero;
        }

        public double GetMissileHeadingDeg(object missileRef)
        {
            Missile m = missileRef as Missile;
            if (m == null || m.transform == null) return 0.0;
            Vector3 fwd = m.transform.forward;
            if (Math.Abs(fwd.x) < 1e-5f && Math.Abs(fwd.z) < 1e-5f) return 0.0;
            return RouteMath.NormalizeBearingDeg(Math.Atan2(fwd.x, fwd.z) * (180.0 / Math.PI));
        }

        public void ApplyRouteAndThrottle(
            ref MissileAgent agent,
            GeoPosition activeRingCenter,
            double ringRadiusNmi,
            double filteredVelNorthKts,
            double filteredVelEastKts,
            double consensusTotSec,
            double simTimeSec)
        {
            ActiveMissileRoute route = agent.Route;
            Missile missile = agent.NativeMissileRef as Missile;
            if (route == null) return;

            ApplyRouteUpdateCore(
                ref agent,
                route,
                activeRingCenter,
                ringRadiusNmi,
                filteredVelNorthKts,
                filteredVelEastKts,
                consensusTotSec,
                simTimeSec);

            if (agent.Phase == GuidancePhase.TerminalSprint && missile != null && RouteRegistry.IsMissileAliveSafe(missile))
            {
                PushTerminalSprintToMissile(missile, route, activeRingCenter, filteredVelNorthKts, filteredVelEastKts, simTimeSec);
            }
        }

        internal static void ApplyRouteUpdateCore(
            ref MissileAgent agent,
            ActiveMissileRoute route,
            GeoPosition activeRingCenter,
            double ringRadiusNmi,
            double filteredVelNorthKts,
            double filteredVelEastKts,
            double consensusTotSec,
            double simTimeSec)
        {
            if (route == null) return;

            route.HasDynamicTargetGeo = true;
            route.DynamicTargetGeo = activeRingCenter;
            route.DynamicVelNorthKts = filteredVelNorthKts;
            route.DynamicVelEastKts = filteredVelEastKts;

            if (agent.Phase == GuidancePhase.TerminalSprint)
            {
                route.TerminalSprintLocked = true;
                if (route.CurrentIndex >= route.BranchStartIndex)
                {
                    route.CurrentIndex = route.Waypoints.Count;
                    route.Completed = true;
                    route.HasCachedVirtualTarget = false;
                }
                else
                {
                    // Still clearing a user-drawn trunk obstacle (e.g. island) when < 120s remained:
                    // drop only the post-trunk ring branch so once trunk clears it sprints directly to ActiveRingCenter.
                    int removeCount = route.Waypoints.Count - route.BranchStartIndex;
                    if (removeCount > 0) route.Waypoints.RemoveRange(route.BranchStartIndex, removeCount);
                }
                route.InvalidateRouteCaches();
                return;
            }

            if (route.Completed) return;

            double desiredTot = consensusTotSec + agent.TotOffsetSec;
            if (desiredTot > 0.0) route.TotArrivalTime = desiredTot;

            // Strictly preserve all user-drawn trunk waypoints (< BranchStartIndex) and already-passed waypoints (< CurrentIndex).
            int branchWriteStart = route.CurrentIndex > route.BranchStartIndex
                ? route.CurrentIndex
                : route.BranchStartIndex;
            if (branchWriteStart > route.Waypoints.Count) branchWriteStart = route.Waypoints.Count;

            int oldTail = route.Waypoints.Count - branchWriteStart;
            if (oldTail > 0) route.Waypoints.RemoveRange(branchWriteStart, oldTail);

            if (agent.HasDelayDogleg)
            {
                route.Waypoints.Add(agent.CachedDoglegPoint);
            }

            if (ringRadiusNmi > 0.01)
            {
                if (agent.HasStandbyFlank)
                {
                    GeoPosition checkRef = route.CurrentIndex < route.BranchStartIndex && route.BranchStartIndex > 0
                        ? route.Waypoints[route.BranchStartIndex - 1]
                        : agent.LastObservedGeo;
                    if (DynamicStrikePackage.SegmentEntersRingInterior(
                        checkRef, agent.CachedEntryPoint, activeRingCenter, ringRadiusNmi * 0.85))
                    {
                        route.Waypoints.Add(agent.CachedFlankPoint);
                    }
                }
                route.Waypoints.Add(agent.CachedEntryPoint);
            }

            route.InvalidateRouteCaches();
        }

        internal static void PushTerminalSprintToMissile(
            Missile missile,
            ActiveMissileRoute route,
            GeoPosition activeRingCenter,
            double filteredVelNorthKts,
            double filteredVelEastKts,
            double simTimeSec)
        {
            if (missile == null || route == null || !route.Completed) return;

            Vector3 aimUnity = activeRingCenter.ToUnity();
            Vector3 velUnity = new Vector3(
                (float)(filteredVelEastKts * RouteMath.KnotsToUnityPerSec),
                0f,
                (float)(filteredVelNorthKts * RouteMath.KnotsToUnityPerSec));

            missile.InitialTargetGeoPosition = activeRingCenter;
            missile._targetInterceptPosition = activeRingCenter;
            missile.AimPointGeoPosition = activeRingCenter;
            missile.EstimatedInterceptTargetGeoPosition = activeRingCenter;
            missile._currentKnownTargetPosition = aimUnity;
            missile._lastKnownTargetVelocity = velUnity;

            if (!route.HandoffDone)
            {
                route.HandoffDone = true;
                route.CompletedSimTime = simTimeSec;
                missile._lastWaypointPosition = missile._geoPosition;
                missile.CreateWaypoints();
            }
            if (route.LrasmAutoSelect)
            {
                LrasmCooperativeAllocator.NotifyTerminalSprintEntered(missile);
            }
        }

        public void ReleaseMissileVisual(object missileRef)
        {
            Missile m = missileRef as Missile;
            if (m == null) return;
            RouteRegistry.ReleaseDeadMissile(m);
        }
    }

    internal sealed class DynamicStrikePackage
    {
        internal const double UpdateIntervalSec = 12.0;
        internal const double TrackEmaAlpha = 0.35;
        internal const double DefaultDeadbandNmi = 0.8;
        internal const double DefaultMaxLeadSeconds = 150.0;
        internal const double CommitDistNmi = 2.0;
        internal const double CommitRemainingSec = 120.0;
        internal const double BehindBeamDotThreshold = 0.2;
        internal const double ElasticTotBufferSec = 3.0;
        internal const double MaxSingleUpdateSlipSec = 240.0;
        internal const double MaxTotalElasticSlipSec = 600.0;
        internal const double MaxFuelUsageFraction = 0.95;
        internal const double DoglegHysteresisNmi = 3.0;
        internal const int DefaultPushBudgetPerFrame = 16;

        internal readonly int PackageId;
        internal readonly object TargetHandle;
        internal readonly bool IsDatalinkCapable;
        internal readonly double RingRadiusNmi;
        internal double DeadbandNmi = DefaultDeadbandNmi;
        internal double MaxLeadSeconds = DefaultMaxLeadSeconds;

        internal GeoPosition FilteredPos;
        internal double FilteredVelNorthKts;
        internal double FilteredVelEastKts;
        internal bool HasFilteredTrack;
        internal GeoPosition ActiveRingCenter;
        internal double InitialConsensusTotSec;
        internal double ConsensusTotSec;

        internal MissileAgent[] Agents;
        internal int ActiveCount;

        internal int UpdateCyclesRun;
        internal int RingShiftCount;
        internal int TotalCommandsPushed;

        private readonly IDynamicPackageAdapter adapter;
        private double lastUpdateSimTime;
        private int pushCursor;
        private int nextAgentId = 1;

        internal DynamicStrikePackage(
            int packageId,
            object targetHandle,
            bool isDatalinkCapable,
            double ringRadiusNmi,
            GeoPosition initialRingCenter,
            GeoPosition initialLiveTargetPos,
            double initialSpeedKnots,
            double initialCourseDeg,
            double initialConsensusTotSec,
            double createdSimTimeSec,
            IDynamicPackageAdapter adapter)
        {
            PackageId = packageId;
            TargetHandle = targetHandle;
            IsDatalinkCapable = isDatalinkCapable;
            RingRadiusNmi = ringRadiusNmi > 0.0 ? ringRadiusNmi : 0.0;
            ActiveRingCenter = initialRingCenter;
            FilteredPos = initialLiveTargetPos;
            if (initialSpeedKnots >= 0.5)
            {
                double rad = initialCourseDeg * (Math.PI / 180.0);
                FilteredVelNorthKts = initialSpeedKnots * Math.Cos(rad);
                FilteredVelEastKts = initialSpeedKnots * Math.Sin(rad);
                HasFilteredTrack = true;
            }
            else
            {
                FilteredVelNorthKts = 0.0;
                FilteredVelEastKts = 0.0;
                HasFilteredTrack = !initialLiveTargetPos.IsInvalid();
            }
            InitialConsensusTotSec = initialConsensusTotSec > 0.0 ? initialConsensusTotSec : 0.0;
            ConsensusTotSec = InitialConsensusTotSec;
            lastUpdateSimTime = createdSimTimeSec;
            this.adapter = adapter ?? LiveDynamicPackageAdapter.Instance;
            Agents = new MissileAgent[64];
            ActiveCount = 0;
        }

        internal int RegisterAgent(
            object nativeMissileRef,
            ActiveMissileRoute route,
            double axisBearingDeg,
            bool hasStandbyFlank,
            double flankBearingDeg,
            double flankRadiusNmi,
            float vMaxKts,
            float maxRangeNmi,
            GeoPosition launchGeo,
            double totOffsetSec,
            bool startInTerminalSprint)
        {
            if (nativeMissileRef == null) return 0;

            if (ActiveCount >= Agents.Length)
            {
                var grown = new MissileAgent[Agents.Length * 2];
                Array.Copy(Agents, 0, grown, 0, ActiveCount);
                Agents = grown;
            }

            float clampedMax = vMaxKts > 1f ? vMaxKts : 500f;
            int id = nextAgentId++;
            GeoPosition initEntry = RingRadiusNmi > 0.01
                ? RouteMath.OffsetGeo(ActiveRingCenter, axisBearingDeg, RingRadiusNmi)
                : ActiveRingCenter;
            GeoPosition initFlank = hasStandbyFlank
                ? RouteMath.OffsetGeo(ActiveRingCenter, flankBearingDeg, flankRadiusNmi)
                : initEntry;

            Agents[ActiveCount++] = new MissileAgent
            {
                AgentId = id,
                NativeMissileRef = nativeMissileRef,
                Route = route,
                AxisBearingDeg = RouteMath.NormalizeBearingDeg(axisBearingDeg),
                HasStandbyFlank = hasStandbyFlank,
                FlankBearingDeg = RouteMath.NormalizeBearingDeg(flankBearingDeg),
                FlankRadiusNmi = flankRadiusNmi,
                VMinKts = clampedMax * RouteMath.TotMinSpeedFraction,
                VMaxKts = clampedMax,
                MaxRangeNmi = maxRangeNmi,
                LaunchGeo = launchGeo,
                LastObservedGeo = launchGeo,
                DistanceFlownNmi = 0.0,
                TotOffsetSec = totOffsetSec,
                CachedEntryPoint = startInTerminalSprint ? ActiveRingCenter : initEntry,
                CachedFlankPoint = initFlank,
                CachedDoglegPoint = GeoPosition.zero,
                HasDelayDogleg = false,
                DoglegSideSign = 0,
                NeedsWaypointPush = false,
                Phase = startInTerminalSprint ? GuidancePhase.TerminalSprint : GuidancePhase.MidCourse
            };

            if (route != null)
            {
                route.DynamicPackageId = PackageId;
                route.HasDynamicTargetGeo = true;
                route.DynamicTargetGeo = ActiveRingCenter;
                route.DynamicVelNorthKts = FilteredVelNorthKts;
                route.DynamicVelEastKts = FilteredVelEastKts;
                if (startInTerminalSprint) route.TerminalSprintLocked = true;
            }
            return id;
        }

        internal void Tick(double simTimeSec, float simDeltaSec, int pushBudgetPerFrame)
        {
            if (ActiveCount == 0 || simDeltaSec <= 0f) return;
            if (pushBudgetPerFrame <= 0) pushBudgetPerFrame = DefaultPushBudgetPerFrame;

            // 1. Prune destroyed / inactive / finished missiles via O(1) swap-back to eliminate ghost lines.
            PruneInactiveAgents();
            if (ActiveCount == 0) return;

            // 2. Low-frequency package update (every 12s of simulation time; respects x0 pause & x10 accel).
            if (IsDatalinkCapable && (simTimeSec - lastUpdateSimTime) >= UpdateIntervalSec)
            {
                lastUpdateSimTime = simTimeSec;
                UpdateCyclesRun++;
                TryUpdateRingAndConsensus(simTimeSec);
            }

            // 3. Time-sliced waypoint & throttle push into engine entities (<= 16/frame).
            FlushPendingCommands(pushBudgetPerFrame, simTimeSec);
        }

        internal void ForceUpdateForTests(double simTimeSec)
        {
            if (ActiveCount == 0) return;
            PruneInactiveAgents();
            if (ActiveCount == 0) return;
            lastUpdateSimTime = simTimeSec;
            UpdateCyclesRun++;
            if (IsDatalinkCapable) TryUpdateRingAndConsensus(simTimeSec);
        }

        internal static bool SegmentEntersRingInterior(
            GeoPosition from,
            GeoPosition to,
            GeoPosition center,
            double clearanceRadiusNmi)
        {
            if (clearanceRadiusNmi <= 0.1 || from.IsInvalid() || to.IsInvalid() || center.IsInvalid())
                return false;
            double cosLat = Math.Cos(center.Latitude * (Math.PI / 180.0));
            double ax = (from.Longitude - center.Longitude) * 60.0 * cosLat;
            double ay = (from.Latitude - center.Latitude) * 60.0;
            double bx = (to.Longitude - center.Longitude) * 60.0 * cosLat;
            double by = (to.Latitude - center.Latitude) * 60.0;
            double vx = bx - ax;
            double vy = by - ay;
            double lenSq = vx * vx + vy * vy;
            if (lenSq < 0.01) return false;
            double t = -(ax * vx + ay * vy) / lenSq;
            if (t <= 0.02 || t >= 0.98) return false;
            double px = ax + t * vx;
            double py = ay + t * vy;
            return (px * px + py * py) < (clearanceRadiusNmi * clearanceRadiusNmi);
        }

        private void TryUpdateRingAndConsensus(double simTimeSec)
        {
            bool anyMidCourse = false;
            for (int i = 0; i < ActiveCount; i++)
            {
                if (Agents[i].Phase == GuidancePhase.MidCourse) { anyMidCourse = true; break; }
            }
            if (!anyMidCourse) return;

            // Fog of War Gate: strictly requires a live blue-side sensor track.
            // If all blue sensors lose the target, freeze on Hold Last Good (do NOT extrapolate into empty ocean).
            GeoPosition rawPos;
            double rawSpeedKts;
            double rawCourseDeg;
            if (!adapter.TryQueryPlayerTrack(TargetHandle, out rawPos, out rawSpeedKts, out rawCourseDeg))
                return;

            double rawVN = 0.0;
            double rawVE = 0.0;
            if (rawSpeedKts >= 0.5)
            {
                double rad = rawCourseDeg * (Math.PI / 180.0);
                rawVN = rawSpeedKts * Math.Cos(rad);
                rawVE = rawSpeedKts * Math.Sin(rad);
            }

            if (!HasFilteredTrack)
            {
                FilteredPos = rawPos;
                FilteredVelNorthKts = rawVN;
                FilteredVelEastKts = rawVE;
                HasFilteredTrack = true;
            }
            else
            {
                double dLat = rawPos.Latitude - FilteredPos.Latitude;
                double dLon = rawPos.Longitude - FilteredPos.Longitude;
                if (dLon > 180.0) dLon -= 360.0;
                if (dLon < -180.0) dLon += 360.0;
                double newLon = FilteredPos.Longitude + TrackEmaAlpha * dLon;
                if (newLon > 180.0) newLon -= 360.0;
                if (newLon < -180.0) newLon += 360.0;
                FilteredPos = new GeoPosition(
                    FilteredPos.Latitude + TrackEmaAlpha * dLat,
                    newLon,
                    0.0);
                FilteredVelNorthKts += TrackEmaAlpha * (rawVN - FilteredVelNorthKts);
                FilteredVelEastKts += TrackEmaAlpha * (rawVE - FilteredVelEastKts);
            }

            double filtSpeedKts = Math.Sqrt(
                FilteredVelNorthKts * FilteredVelNorthKts +
                FilteredVelEastKts * FilteredVelEastKts);
            double filtCourseDeg = filtSpeedKts >= 0.5
                ? RouteMath.NormalizeBearingDeg(Math.Atan2(FilteredVelEastKts, FilteredVelNorthKts) * (180.0 / Math.PI))
                : 0.0;

            double tRem = ConsensusTotSec > simTimeSec ? (ConsensusTotSec - simTimeSec) : 0.0;
            double leadSec = tRem < MaxLeadSeconds ? tRem : MaxLeadSeconds;
            double leadNmi = filtSpeedKts * (leadSec / 3600.0);
            if (leadNmi > RouteMath.MaxLeadDistanceNmi) leadNmi = RouteMath.MaxLeadDistanceNmi;

            GeoPosition proposedCenter = (filtSpeedKts >= 0.5 && leadNmi >= 0.02)
                ? RouteMath.OffsetGeo(FilteredPos, filtCourseDeg, leadNmi)
                : FilteredPos;

            double centerShiftNmi = RouteMath.SafeHaversineNmi(ActiveRingCenter, proposedCenter);
            if (centerShiftNmi < DeadbandNmi)
            {
                // Still check Commit Line even if the target didn't move past deadband.
                CheckCommitLineOnly(simTimeSec);
                return;
            }

            ActiveRingCenter = proposedCenter;
            RingShiftCount++;
            RecomputeElasticTot(simTimeSec);
        }

        private void CheckCommitLineOnly(double simTimeSec)
        {
            for (int i = 0; i < ActiveCount; i++)
            {
                if (Agents[i].Phase != GuidancePhase.MidCourse) continue;
                ActiveMissileRoute route = Agents[i].Route;
                if (route != null && route.Completed)
                {
                    TransitionToTerminalSprint(i);
                    continue;
                }

                GeoPosition pos = UpdateAgentObservedPosition(i);
                bool pastTrunk = route == null || route.CurrentIndex >= route.BranchStartIndex;
                double distToEntry = ComputeDistanceToPointNmi(pos, route, Agents[i].CachedEntryPoint);
                double agentRemSec = (ConsensusTotSec + Agents[i].TotOffsetSec) - simTimeSec;

                if ((pastTrunk && distToEntry < CommitDistNmi) ||
                    (ConsensusTotSec > 0.0 && agentRemSec < CommitRemainingSec))
                {
                    TransitionToTerminalSprint(i);
                }
            }
        }

        private GeoPosition UpdateAgentObservedPosition(int index)
        {
            GeoPosition pos = adapter.GetMissileGeo(Agents[index].NativeMissileRef);
            if (!pos.IsInvalid())
            {
                if (!Agents[index].LastObservedGeo.IsInvalid())
                {
                    double stepNm = RouteMath.SafeHaversineNmi(Agents[index].LastObservedGeo, pos);
                    if (stepNm < 100.0) Agents[index].DistanceFlownNmi += stepNm;
                }
                Agents[index].LastObservedGeo = pos;
            }
            return pos;
        }

        private void TransitionToTerminalSprint(int index)
        {
            Agents[index].Phase = GuidancePhase.TerminalSprint;
            Agents[index].CachedEntryPoint = ActiveRingCenter;
            Agents[index].HasDelayDogleg = false;
            Agents[index].NeedsWaypointPush = true;
        }

        private static double ComputeTrunkRemainingNmi(GeoPosition pos, ActiveMissileRoute route, out GeoPosition legStart)
        {
            legStart = pos;
            if (route == null || route.CurrentIndex >= route.BranchStartIndex || route.BranchStartIndex <= 0)
                return 0.0;

            double sum = 0.0;
            GeoPosition prev = pos;
            int end = route.BranchStartIndex < route.Waypoints.Count ? route.BranchStartIndex : route.Waypoints.Count;
            for (int w = route.CurrentIndex; w < end; w++)
            {
                sum += RouteMath.SafeHaversineNmi(prev, route.Waypoints[w]);
                prev = route.Waypoints[w];
            }
            legStart = prev;
            return sum;
        }

        private static double ComputeDistanceToPointNmi(GeoPosition pos, ActiveMissileRoute route, GeoPosition targetPoint)
        {
            GeoPosition legStart;
            double trunkNm = ComputeTrunkRemainingNmi(pos, route, out legStart);
            return trunkNm + RouteMath.SafeHaversineNmi(legStart, targetPoint);
        }

        private void RecomputeElasticTot(double simTimeSec)
        {
            double requiredMaxBaseArrival = ConsensusTotSec;
            double singleUpdateCap = ConsensusTotSec > 0.0
                ? (ConsensusTotSec + MaxSingleUpdateSlipSec)
                : double.MaxValue;
            double totalCap = InitialConsensusTotSec > 0.0
                ? (InitialConsensusTotSec + MaxTotalElasticSlipSec)
                : double.MaxValue;
            double maxAllowedConsensus = singleUpdateCap < totalCap ? singleUpdateCap : totalCap;

            // Pass 1: Update entry points, apply Commit Line / behind-the-beam guards, and find slowest-missile constraint.
            for (int i = 0; i < ActiveCount; i++)
            {
                if (Agents[i].Phase != GuidancePhase.MidCourse) continue;

                ActiveMissileRoute route = Agents[i].Route;
                if (route != null && route.Completed)
                {
                    TransitionToTerminalSprint(i);
                    continue;
                }

                GeoPosition pos = UpdateAgentObservedPosition(i);
                double headingDeg = adapter.GetMissileHeadingDeg(Agents[i].NativeMissileRef);
                GeoPosition entry = RingRadiusNmi > 0.01
                    ? RouteMath.OffsetGeo(ActiveRingCenter, Agents[i].AxisBearingDeg, RingRadiusNmi)
                    : ActiveRingCenter;

                bool pastTrunk = route == null || route.CurrentIndex >= route.BranchStartIndex;
                GeoPosition legStart;
                double trunkNm = ComputeTrunkRemainingNmi(pos, route, out legStart);
                double directToEntryNm = RouteMath.SafeHaversineNmi(legStart, entry);
                double distToEntryNm = trunkNm + directToEntryNm;

                double bearingToEntry = RouteMath.BearingDeg(pos, entry);
                double headingDot = Math.Cos((headingDeg - bearingToEntry) * (Math.PI / 180.0));
                double agentRemSec = (ConsensusTotSec + Agents[i].TotOffsetSec) - simTimeSec;
                bool needsFlank = Agents[i].HasStandbyFlank &&
                    SegmentEntersRingInterior(legStart, entry, ActiveRingCenter, RingRadiusNmi * 0.85);
                double behindBeamHorizonNmi = Math.Max(RingRadiusNmi * 1.75, 25.0);

                // Commit Line (< 2 nm to ring entry OR < 120 s to TOT) or Behind-the-Beam guard (dot < 0.2 near ring).
                if ((pastTrunk && distToEntryNm < CommitDistNmi) ||
                    (ConsensusTotSec > 0.0 && agentRemSec < CommitRemainingSec) ||
                    (pastTrunk && RingRadiusNmi > 0.01 && !Agents[i].HasDelayDogleg && !needsFlank &&
                     distToEntryNm < behindBeamHorizonNmi && headingDot < BehindBeamDotThreshold))
                {
                    TransitionToTerminalSprint(i);
                    continue;
                }

                Agents[i].CachedEntryPoint = entry;
                double flankExtraNm = 0.0;
                if (needsFlank)
                {
                    GeoPosition flankPt = RouteMath.OffsetGeo(ActiveRingCenter, Agents[i].FlankBearingDeg, Agents[i].FlankRadiusNmi);
                    Agents[i].CachedFlankPoint = flankPt;
                    double viaFlank = RouteMath.SafeHaversineNmi(legStart, flankPt) +
                                      RouteMath.SafeHaversineNmi(flankPt, entry);
                    if (viaFlank > directToEntryNm) flankExtraNm = viaFlank - directToEntryNm;
                }

                double totalRemNm = distToEntryNm + flankExtraNm + RingRadiusNmi;
                double vMax = Math.Max(1.0, (double)Agents[i].VMaxKts);
                double minBaseArrival = simTimeSec + (totalRemNm / vMax) * 3600.0 + ElasticTotBufferSec - Agents[i].TotOffsetSec;
                if (minBaseArrival > maxAllowedConsensus) minBaseArrival = maxAllowedConsensus;
                if (minBaseArrival > requiredMaxBaseArrival) requiredMaxBaseArrival = minBaseArrival;
            }

            // Elastic TOT: only slip later (never pull earlier so fast missiles don't starve slow ones).
            if (requiredMaxBaseArrival > ConsensusTotSec)
                ConsensusTotSec = requiredMaxBaseArrival;

            // Pass 2: Assign throttle or closed-form O(1) outward delay dogleg for missiles that got too close.
            for (int i = 0; i < ActiveCount; i++)
            {
                if (Agents[i].Phase != GuidancePhase.MidCourse) continue;

                ActiveMissileRoute route = Agents[i].Route;
                GeoPosition pos = Agents[i].LastObservedGeo;
                GeoPosition legStart;
                double trunkNm = ComputeTrunkRemainingNmi(pos, route, out legStart);
                GeoPosition entry = Agents[i].CachedEntryPoint;
                double distDirectNm = RouteMath.SafeHaversineNmi(legStart, entry);
                double preEntryNm = trunkNm + distDirectNm;

                double vMax = Math.Max(1.0, (double)Agents[i].VMaxKts);
                double vMin = Math.Max(1.0, (double)Agents[i].VMinKts);
                double tRemSec = (ConsensusTotSec + Agents[i].TotOffsetSec) - simTimeSec;
                double finalLegSec = (RingRadiusNmi / vMax) * 3600.0;
                double timeToEntryHrs = Math.Max(0.001, (tRemSec - finalLegSec) / 3600.0);

                double reqSpeedKts = preEntryNm / timeToEntryHrs;
                if (ConsensusTotSec > 0.0 && reqSpeedKts < vMin && distDirectNm > 1.0)
                {
                    // Throttle saturated at 85% min cruise speed: burn excess time via O(1) closed-form lateral offset.
                    double targetLegNm = (vMin * timeToEntryHrs) - trunkNm;

                    // 95% max-range fuel safety guard.
                    if (Agents[i].MaxRangeNmi > 1.0f)
                    {
                        double estFlown = Agents[i].DistanceFlownNmi;
                        double straightFlown = RouteMath.SafeHaversineNmi(Agents[i].LaunchGeo, pos);
                        if (straightFlown > estFlown) estFlown = straightFlown;
                        double maxRemBudget = Math.Max(0.0, Agents[i].MaxRangeNmi * MaxFuelUsageFraction - estFlown);
                        double maxAllowedLeg = Math.Max(distDirectNm, maxRemBudget - trunkNm - RingRadiusNmi);
                        if (targetLegNm > maxAllowedLeg) targetLegNm = maxAllowedLeg;
                    }

                    if (targetLegNm > distDirectNm + 0.5)
                    {
                        double offsetNm = 0.5 * Math.Sqrt(targetLegNm * targetLegNm - distDirectNm * distDirectNm);
                        double maxLateral = Math.Max(distDirectNm * 1.25, 25.0);
                        if (offsetNm > maxLateral) offsetNm = maxLateral;

                        double legBrg = RouteMath.BearingDeg(legStart, entry);
                        GeoPosition mid = RouteMath.OffsetGeo(legStart, legBrg, distDirectNm * 0.5);
                        GeoPosition candLeft = RouteMath.OffsetGeo(mid, RouteMath.NormalizeBearingDeg(legBrg - 90.0), offsetNm);
                        GeoPosition candRight = RouteMath.OffsetGeo(mid, RouteMath.NormalizeBearingDeg(legBrg + 90.0), offsetNm);

                        double distLeftCenter = RouteMath.SafeHaversineNmi(candLeft, ActiveRingCenter);
                        double distRightCenter = RouteMath.SafeHaversineNmi(candRight, ActiveRingCenter);

                        if (Agents[i].DoglegSideSign == 0)
                        {
                            Agents[i].DoglegSideSign = (distLeftCenter >= distRightCenter) ? (sbyte)-1 : (sbyte)1;
                        }
                        else if (Agents[i].DoglegSideSign < 0 && distRightCenter > distLeftCenter + DoglegHysteresisNmi)
                        {
                            Agents[i].DoglegSideSign = 1;
                        }
                        else if (Agents[i].DoglegSideSign > 0 && distLeftCenter > distRightCenter + DoglegHysteresisNmi)
                        {
                            Agents[i].DoglegSideSign = -1;
                        }

                        Agents[i].CachedDoglegPoint = Agents[i].DoglegSideSign < 0 ? candLeft : candRight;
                        Agents[i].HasDelayDogleg = true;
                    }
                    else
                    {
                        Agents[i].HasDelayDogleg = false;
                    }
                }
                else
                {
                    Agents[i].HasDelayDogleg = false;
                }

                Agents[i].NeedsWaypointPush = true;
            }
        }

        internal int FlushPendingCommands(int budget, double simTimeSec)
        {
            if (ActiveCount == 0 || budget <= 0) return 0;
            int pushed = 0;
            int checkedCount = 0;
            while (pushed < budget && checkedCount < ActiveCount)
            {
                if (pushCursor >= ActiveCount) pushCursor = 0;
                int idx = pushCursor++;
                checkedCount++;

                if (!Agents[idx].NeedsWaypointPush) continue;

                adapter.ApplyRouteAndThrottle(
                    ref Agents[idx],
                    ActiveRingCenter,
                    RingRadiusNmi,
                    FilteredVelNorthKts,
                    FilteredVelEastKts,
                    ConsensusTotSec,
                    simTimeSec);
                Agents[idx].NeedsWaypointPush = false;
                pushed++;
                TotalCommandsPushed++;
            }
            return pushed;
        }

        internal int PruneInactiveAgents()
        {
            int removed = 0;
            for (int i = ActiveCount - 1; i >= 0; i--)
            {
                if (!adapter.IsMissileAlive(Agents[i].NativeMissileRef) || Agents[i].Phase == GuidancePhase.Finished)
                {
                    adapter.ReleaseMissileVisual(Agents[i].NativeMissileRef);
                    int last = --ActiveCount;
                    if (i != last) Agents[i] = Agents[last];
                    Agents[last] = default(MissileAgent);
                    removed++;
                }
            }
            if (pushCursor >= ActiveCount) pushCursor = 0;
            return removed;
        }
    }

    internal static class DynamicPackageManager
    {
        private static readonly object Sync = new object();
        private static readonly List<DynamicStrikePackage> packages = new List<DynamicStrikePackage>();
        private static readonly Dictionary<int, DynamicStrikePackage> byId = new Dictionary<int, DynamicStrikePackage>();
        private static int nextPackageId = 1;

        internal static void ResetAll()
        {
            lock (Sync)
            {
                packages.Clear();
                byId.Clear();
                nextPackageId = 1;
            }
        }

        internal static int ActivePackageCount
        {
            get { lock (Sync) return packages.Count; }
        }

        internal static DynamicStrikePackage CreatePackage(
            object targetHandle,
            bool isDatalinkCapable,
            double ringRadiusNmi,
            GeoPosition initialRingCenter,
            GeoPosition initialLiveTargetPos,
            double initialSpeedKnots,
            double initialCourseDeg,
            double initialConsensusTotSec,
            double createdSimTimeSec,
            IDynamicPackageAdapter adapter)
        {
            lock (Sync)
            {
                int id = nextPackageId++;
                var pkg = new DynamicStrikePackage(
                    id,
                    targetHandle,
                    isDatalinkCapable,
                    ringRadiusNmi,
                    initialRingCenter,
                    initialLiveTargetPos,
                    initialSpeedKnots,
                    initialCourseDeg,
                    initialConsensusTotSec,
                    createdSimTimeSec,
                    adapter);
                packages.Add(pkg);
                byId[id] = pkg;
                return pkg;
            }
        }

        internal static DynamicStrikePackage GetOrRestorePackage(
            int savedPackageId,
            object targetHandle,
            bool isDatalinkCapable,
            double ringRadiusNmi,
            GeoPosition initialRingCenter,
            double initialConsensusTotSec,
            double simTimeSec,
            IDynamicPackageAdapter adapter)
        {
            if (savedPackageId <= 0) return null;
            lock (Sync)
            {
                DynamicStrikePackage existing;
                if (byId.TryGetValue(savedPackageId, out existing)) return existing;
                if (savedPackageId >= nextPackageId) nextPackageId = savedPackageId + 1;

                GeoPosition livePos = initialRingCenter;
                double spd = 0.0;
                double crs = 0.0;
                IDynamicPackageAdapter useAdapter = adapter ?? LiveDynamicPackageAdapter.Instance;
                GeoPosition trackedPos;
                if (useAdapter.TryQueryPlayerTrack(targetHandle, out trackedPos, out spd, out crs))
                    livePos = trackedPos;

                var pkg = new DynamicStrikePackage(
                    savedPackageId,
                    targetHandle,
                    isDatalinkCapable,
                    ringRadiusNmi,
                    initialRingCenter,
                    livePos,
                    spd,
                    crs,
                    initialConsensusTotSec,
                    simTimeSec,
                    useAdapter);
                packages.Add(pkg);
                byId[savedPackageId] = pkg;
                return pkg;
            }
        }

        internal static bool TryGetPackage(int packageId, out DynamicStrikePackage package)
        {
            lock (Sync)
            {
                return byId.TryGetValue(packageId, out package);
            }
        }

        internal static void RegisterMissile(
            int packageId,
            object nativeMissileRef,
            ActiveMissileRoute route,
            double axisBearingDeg,
            bool hasStandbyFlank,
            double flankBearingDeg,
            double flankRadiusNmi,
            float vMaxKts,
            float maxRangeNmi,
            GeoPosition launchGeo,
            double totOffsetSec,
            bool startInTerminalSprint)
        {
            if (packageId <= 0 || nativeMissileRef == null) return;
            lock (Sync)
            {
                DynamicStrikePackage pkg;
                if (!byId.TryGetValue(packageId, out pkg) || pkg == null) return;
                pkg.RegisterAgent(
                    nativeMissileRef,
                    route,
                    axisBearingDeg,
                    hasStandbyFlank,
                    flankBearingDeg,
                    flankRadiusNmi,
                    vMaxKts,
                    maxRangeNmi,
                    launchGeo,
                    totOffsetSec,
                    startInTerminalSprint);
            }
        }

        internal static void TickAll(double simTimeSec, float simDeltaSec, int totalPushBudgetPerFrame)
        {
            if (simDeltaSec <= 0f) return;
            lock (Sync)
            {
                if (packages.Count == 0) return;
                int remainingBudget = totalPushBudgetPerFrame > 0
                    ? totalPushBudgetPerFrame
                    : DynamicStrikePackage.DefaultPushBudgetPerFrame;

                for (int i = packages.Count - 1; i >= 0; i--)
                {
                    DynamicStrikePackage pkg = packages[i];
                    int beforePushed = pkg.TotalCommandsPushed;
                    int pkgBudget = remainingBudget > 0 ? remainingBudget : 1;
                    pkg.Tick(simTimeSec, simDeltaSec, pkgBudget);
                    int used = pkg.TotalCommandsPushed - beforePushed;
                    remainingBudget -= used;

                    // Keep packages alive while queued TOT launches may still join them,
                    // and prune empty packages only once TotScheduler has no pending waves.
                    if (pkg.ActiveCount == 0 && TotScheduler.PendingCount == 0)
                    {
                        byId.Remove(pkg.PackageId);
                        int last = packages.Count - 1;
                        if (i != last) packages[i] = packages[last];
                        packages.RemoveAt(last);
                    }
                }
            }
        }
    }
}
