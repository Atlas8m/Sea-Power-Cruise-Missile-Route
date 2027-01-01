using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using SeaPower;
using UnityEngine;

namespace MissileRoutePlanner
{
    internal struct LrasmCandidateTarget
    {
        internal object TargetHandle;
        internal GeoPosition Position;
        internal Vector3 VelocityUnity;
        internal double PriorityWeight;
        internal int AssignedCount;
    }

    internal interface ILrasmWdlAdapter
    {
        bool IsMissileAlive(object missileRef);
        bool IsSeekerActive(object missileRef);
        bool IsSpoofedByCountermeasure(object missileRef);
        bool IsCurrentIntendedTargetDead(object missileRef);
        GeoPosition GetMissileGeo(object missileRef);
        double GetMissileHeadingDeg(object missileRef);
        bool IsTargetValidLiveWarship(object targetHandle, object playerExplicitTarget);
        double ComputeTargetWeight(object targetHandle);
        void CollectDetectedTargets(
            IList<object> activeMissileRefs,
            IList<GeoPosition> clusterCenters,
            IList<object> explicitTargets,
            double maxClusterRadiusNmi,
            List<LrasmCandidateTarget> output);
        void PushTargetAssignment(
            object missileRef,
            object targetHandle,
            GeoPosition targetGeo,
            Vector3 targetVelocityUnity,
            double simNow);
        void ClearDeadTarget(object missileRef, GeoPosition clusterCenter);
    }

    internal sealed class LiveLrasmWdlAdapter : ILrasmWdlAdapter
    {
        internal static readonly LiveLrasmWdlAdapter Instance = new LiveLrasmWdlAdapter();

        private static readonly FieldInfo MissileStateBackingField =
            typeof(Missile).GetField("<state>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic);

        private readonly HashSet<ObjectBase> seenTargets = new HashSet<ObjectBase>();

        private LiveLrasmWdlAdapter() { }

        internal static string GetMissileStateName(Missile missile)
        {
            if (missile == null || MissileStateBackingField == null) return null;
            object st = MissileStateBackingField.GetValue(missile);
            return st != null ? st.GetType().Name : null;
        }

        public bool IsMissileAlive(object missileRef)
        {
            return RouteRegistry.IsMissileAliveSafe(missileRef as Missile);
        }

        public bool IsSeekerActive(object missileRef)
        {
            Missile m = missileRef as Missile;
            return m != null && m._seeker != null && m._seeker.isActive();
        }

        public bool IsSpoofedByCountermeasure(object missileRef)
        {
            Missile m = missileRef as Missile;
            if (m == null || m._seeker == null) return false;
            return m._seeker._lockedOnCountermeasure != null;
        }

        public bool IsCurrentIntendedTargetDead(object missileRef)
        {
            Missile m = missileRef as Missile;
            if (m == null) return false;
            ObjectBase intended = m.CurrentIntendedTargetObject;
            return intended != null && IsShipSinkingOrCapsized(intended);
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

        public bool IsTargetValidLiveWarship(object targetHandle, object playerExplicitTarget)
        {
            return IsLiveEnemySurfaceWarship(targetHandle as ObjectBase, ReferenceEquals(targetHandle, playerExplicitTarget));
        }

        internal static bool IsShipSinkingOrCapsized(ObjectBase obj)
        {
            if (obj == null || obj.IsDestroyed) return true;
            Compartments comp = obj.Compartments;
            if (comp == null) return false;
            return comp._isSinking || comp._capSized;
        }

        internal static bool IsHostileTaskforce(Taskforce playerTf, Taskforce targetTf)
        {
            if (targetTf == null) return false;
            if (playerTf != null)
            {
                if (ReferenceEquals(playerTf, targetTf)) return false;
                return playerTf.RelationshipTo(targetTf) == RelationsState.Hostile;
            }
            return targetTf.Side == Taskforce.TfType.Enemy;
        }

        internal static bool IsLiveEnemySurfaceWarship(ObjectBase obj, bool allowExplicitCivilian)
        {
            if (obj == null || obj.IsDestroyed) return false;

            // Surface ships or surfaced submarines only (exclude aircraft, helicopters, chaff, decoys, missiles, land).
            bool isSurfaceUnit = obj is Vessel;
            if (!isSurfaceUnit)
            {
                Submarine sub = obj as Submarine;
                if (sub == null || sub.isSubmerged()) return false;
            }

            Taskforce tf = obj._taskforce;
            if (!IsHostileTaskforce(Globals._playerTaskforce, tf)) return false;

            if (!allowExplicitCivilian)
            {
                if (tf.IsCivilian) return false;
                ObjectBaseParameters obp = obj._obp;
                if (obp != null && obp._isCivilian) return false;
            }

            if (IsShipSinkingOrCapsized(obj)) return false;
            return true;
        }

        public double ComputeTargetWeight(object targetHandle)
        {
            ObjectBase obj = targetHandle as ObjectBase;
            if (obj == null) return 1.0;

            float missilesToSat = 0f;
            float displacement = 0f;
            float integrityPct = 100f;
            bool isCarrier = false;
            bool isAaw = false;

            ObjectBaseParameters obp = obj._obp;
            if (obp != null)
            {
                missilesToSat = obp._missilesToSaturateValue;
                if (obp._unitRoles != null)
                {
                    for (int i = 0; i < obp._unitRoles.Count; i++)
                    {
                        string role = obp._unitRoles[i].ToString();
                        if (role.IndexOf("Carrier", StringComparison.OrdinalIgnoreCase) >= 0) isCarrier = true;
                        else if (role.IndexOf("AAW", StringComparison.OrdinalIgnoreCase) >= 0) isAaw = true;
                    }
                }
            }

            Compartments comp = obj.Compartments;
            if (comp != null)
            {
                displacement = comp._displacement;
                if (comp.IntegrityPercentage > 0f && comp.IntegrityPercentage <= 100f)
                    integrityPct = comp.IntegrityPercentage;
            }

            return ComputePriorityWeightCore(missilesToSat, displacement, isCarrier, isAaw, integrityPct);
        }

        internal static double ComputePriorityWeightCore(
            float missilesToSaturate,
            float displacementTons,
            bool isCarrierRole,
            bool isAawRole,
            float integrityPct)
        {
            double baseWeight;
            if (missilesToSaturate > 0.5f)
            {
                baseWeight = missilesToSaturate;
                if (baseWeight < 1.0) baseWeight = 1.0;
                if (baseWeight > 32.0) baseWeight = 32.0;
            }
            else if (displacementTons >= 30000f) baseWeight = 16.0;
            else if (displacementTons >= 12000f) baseWeight = 14.0;
            else if (displacementTons >= 6000f) baseWeight = 10.0;
            else if (displacementTons >= 2500f) baseWeight = 5.0;
            else baseWeight = 2.0;

            double roleMult = 1.0;
            if (isCarrierRole || displacementTons >= 25000f) roleMult = 1.6;
            else if (displacementTons >= 10000f || isAawRole) roleMult = 1.25;
            else if (displacementTons > 0f && displacementTons < 1500f) roleMult = 0.55;

            double clampedIntegrity = integrityPct;
            if (clampedIntegrity < 10.0) clampedIntegrity = 10.0;
            if (clampedIntegrity > 100.0) clampedIntegrity = 100.0;
            double damageScale = 0.45 + 0.55 * (clampedIntegrity / 100.0);

            double weight = baseWeight * roleMult * damageScale;
            return weight < 0.5 ? 0.5 : weight;
        }

        private static bool IsExplicitTarget(ObjectBase candidate, IList<object> explicitTargets)
        {
            if (candidate == null || explicitTargets == null) return false;
            for (int i = 0; i < explicitTargets.Count; i++)
            {
                if (ReferenceEquals(explicitTargets[i], candidate)) return true;
            }
            return false;
        }

        private static bool IsWithinAnyCluster(GeoPosition pos, IList<GeoPosition> clusterCenters, double maxRadiusNmi)
        {
            if (pos.IsInvalid() || clusterCenters == null || clusterCenters.Count == 0) return false;
            for (int i = 0; i < clusterCenters.Count; i++)
            {
                if (clusterCenters[i].IsInvalid()) continue;
                if (RouteMath.SafeHaversineNmi(clusterCenters[i], pos) <= maxRadiusNmi)
                    return true;
            }
            return false;
        }

        public void CollectDetectedTargets(
            IList<object> activeMissileRefs,
            IList<GeoPosition> clusterCenters,
            IList<object> explicitTargets,
            double maxClusterRadiusNmi,
            List<LrasmCandidateTarget> output)
        {
            output.Clear();
            seenTargets.Clear();

            // Source 1: Onboard seeker echoes (active Ku-band radar + passive ESM) across all cooperative LRASMs.
            // Pure Fog-of-War: only targets physically detected by at least one LRASM in the salvo.
            if (activeMissileRefs != null)
            {
                for (int i = 0; i < activeMissileRefs.Count; i++)
                {
                    Missile m = activeMissileRefs[i] as Missile;
                    if (m == null || m._seeker == null) continue;
                    List<SensorEcho> echoes = m._seeker._sensorEchoesInRange;
                    if (echoes == null || echoes.Count == 0) continue;

                    for (int e = 0; e < echoes.Count; e++)
                    {
                        SensorEcho echo = echoes[e];
                        if (echo == null) continue;
                        ObjectBase obj = echo._objectBase;
                        if (obj == null || seenTargets.Contains(obj)) continue;
                        bool isExplicit = IsExplicitTarget(obj, explicitTargets);
                        if (!IsLiveEnemySurfaceWarship(obj, isExplicit)) continue;

                        GeoPosition pos = obj._geoPosition;
                        if (pos.IsInvalid()) continue;
                        if (!IsWithinAnyCluster(pos, clusterCenters, maxClusterRadiusNmi)) continue;

                        seenTargets.Add(obj);
                        output.Add(new LrasmCandidateTarget
                        {
                            TargetHandle = obj,
                            Position = pos,
                            VelocityUnity = obj.UnityVelocityVector,
                            PriorityWeight = ComputeTargetWeight(obj),
                            AssignedCount = 0
                        });
                    }
                }
            }

            // Source 2: Live blue-side PlottingTable tracks within the engagement zone for datalink-enabled LRASMs.
            // Strictly enforces Fog-of-War via PlottingTable.Vehicles + HasLiveTrack/DetectedPosition (never reads enemy taskforce).
            Taskforce playerTf = Globals._playerTaskforce;
            PlottingTable table = playerTf != null ? playerTf.PlottingTable : null;
            if (table != null && table.Vehicles != null)
            {
                var vehicles = table.Vehicles;
                for (int i = 0; i < vehicles.Count; i++)
                {
                    Vehicle veh = vehicles[i];
                    if (veh == null || veh.Position == null) continue;
                    // Include both live tracks and plotted blue contacts (e.g. passive sonar "(S)" red diamonds
                    // whose KnownUnityPosition estimate is active on the player's PlottingTable between sweeps).
                    if (!veh.HasLiveTrack && !veh.KnownUnityPosition.HasValue) continue;
                    ObjectBase obj = veh.BaseObject;
                    if (obj == null || seenTargets.Contains(obj)) continue;

                    bool isExplicit = IsExplicitTarget(obj, explicitTargets);
                    if (!IsLiveEnemySurfaceWarship(obj, isExplicit)) continue;

                    GeoPosition pos = veh.Position.Value;
                    if (pos.IsInvalid()) continue;
                    if (!IsWithinAnyCluster(pos, clusterCenters, maxClusterRadiusNmi)) continue;

                    seenTargets.Add(obj);
                    output.Add(new LrasmCandidateTarget
                    {
                        TargetHandle = obj,
                        Position = pos,
                        VelocityUnity = veh.UnityVelocityVector,
                        PriorityWeight = ComputeTargetWeight(obj),
                        AssignedCount = 0
                    });
                }
            }
        }

        public void PushTargetAssignment(
            object missileRef,
            object targetHandle,
            GeoPosition targetGeo,
            Vector3 targetVelocityUnity,
            double simNow)
        {
            Missile missile = missileRef as Missile;
            ObjectBase target = targetHandle as ObjectBase;
            if (missile == null || target == null || missile.IsDestroyed || IsShipSinkingOrCapsized(target)) return;
            if (missile._seeker != null && missile._seeker._lockedOnCountermeasure != null) return;

            ObjectBase prevTarget = missile.CurrentIntendedTargetObject;
            bool switchingTarget = !ReferenceEquals(prevTarget, target);
            bool prevWasDead = prevTarget != null && IsShipSinkingOrCapsized(prevTarget);
            bool wasTargetLost = missile._targetLost;

            Vector3 aimUnity = targetGeo.ToUnity();
            missile.CurrentIntendedTargetObject = target;
            missile.InitialTargetGeoPosition = targetGeo;
            missile._targetInterceptPosition = targetGeo;
            missile.AimPointGeoPosition = targetGeo;
            missile.EstimatedInterceptTargetGeoPosition = targetGeo;
            missile._currentKnownTargetPosition = aimUnity;
            missile._lastKnownTargetVelocity = targetVelocityUnity;
            // Stamp fresh WDL guidance timestamp so CalcEstimatedTargetPosition never extrapolates
            // target velocity over 15+ minutes since launch!
            missile._lostGuidanceTime = simNow;
            missile._targetLost = false;
            missile._targetLostTime = 0.0;

            // Recover from PassedTarget / dead-target connection loss when WDL redirects a datalink-capable LRASM.
            if (TomahawkCatalog.HasMidCourseCorrection(missile._ap) && (prevWasDead || switchingTarget))
            {
                if (missile.ConnectionLostForever != null && missile.ConnectionLostForever.Value)
                    missile.ConnectionLostForever.Value = false;
                if (missile.ConnectionLost != null && missile.ConnectionLost.Value)
                    missile.ConnectionLost.Value = false;
            }

            SeekerBase seeker = missile._seeker;
            if (seeker != null)
            {
                if (!seeker.isActive() && seeker._guidanceType != AmmunitionParameters.GuidanceType.None)
                    seeker.setActive(true);
                if (seeker._firstLockedOnTarget != null && !ReferenceEquals(seeker._firstLockedOnTarget, target))
                    seeker._firstLockedOnTarget = null;
                if (seeker._lockedOnTarget != null && !ReferenceEquals(seeker._lockedOnTarget, target))
                    seeker._lockedOnTarget = null;
                if (seeker._strongestSensorEcho != null && !ReferenceEquals(seeker._strongestSensorEcho._objectBase, target))
                    seeker._strongestSensorEcho = null;
            }

            // Re-enter TerminalApproach cleanly if the missile had entered snake search, EnterSearchMode,
            // or was already in TerminalApproach on a dead/previous ship, resetting _terminalStartTime (5s grace)
            // and clearing stale _interceptionData.
            string stName = GetMissileStateName(missile);
            bool reenterTerminal =
                string.Equals(stName, "PerformSnakeSearch", StringComparison.Ordinal) ||
                string.Equals(stName, "EnterSearchMode", StringComparison.Ordinal) ||
                (string.Equals(stName, "TerminalApproach", StringComparison.Ordinal) && (switchingTarget || wasTargetLost));

            if (reenterTerminal)
            {
                bool prevBypass = RouteGuidancePatches.BypassHoldForWdlRetask;
                try
                {
                    RouteGuidancePatches.BypassHoldForWdlRetask = true;
                    missile.ChangeToTerminalState();
                }
                finally
                {
                    RouteGuidancePatches.BypassHoldForWdlRetask = prevBypass;
                }
            }

            // Refresh guidance waypoints and tactical map green attack line immediately.
            missile.CreateWaypoints();
        }

        public void ClearDeadTarget(object missileRef, GeoPosition clusterCenter)
        {
            Missile missile = missileRef as Missile;
            if (missile == null || missile.IsDestroyed) return;
            if (missile._seeker != null && missile._seeker._lockedOnCountermeasure != null) return;

            ObjectBase deadObj = missile.CurrentIntendedTargetObject;
            missile.CurrentIntendedTargetObject = null;

            SeekerBase seeker = missile._seeker;
            if (seeker != null)
            {
                if (seeker._strongestSensorEcho != null && IsShipSinkingOrCapsized(seeker._strongestSensorEcho._objectBase))
                    seeker._strongestSensorEcho = null;
                if (seeker._lockedOnTarget != null && IsShipSinkingOrCapsized(seeker._lockedOnTarget))
                    seeker._lockedOnTarget = null;
                if (seeker._firstLockedOnTarget != null && IsShipSinkingOrCapsized(seeker._firstLockedOnTarget))
                    seeker._firstLockedOnTarget = null;
            }

            // Steer past the dead hulk instead of physically flying straight through its coordinates.
            GeoPosition mPos = missile._geoPosition;
            if (!mPos.IsInvalid())
            {
                double hdg = GetMissileHeadingDeg(missile);
                double searchBrg = hdg;
                if (deadObj != null && !deadObj._geoPosition.IsInvalid())
                {
                    double brgToDead = RouteMath.BearingDeg(mPos, deadObj._geoPosition);
                    double signedDiff = MultiAxisPlanner.NormalizeSignedDeg(brgToDead - hdg);
                    if (Math.Abs(signedDiff) < 12.0)
                    {
                        // Nudge 20 deg away from the sinking hull (toward cluster side if known).
                        double nudgeDir = 20.0;
                        if (!clusterCenter.IsInvalid())
                        {
                            double brgToCluster = RouteMath.BearingDeg(mPos, clusterCenter);
                            double clusterDiff = MultiAxisPlanner.NormalizeSignedDeg(brgToCluster - hdg);
                            if (clusterDiff < 0.0) nudgeDir = -20.0;
                        }
                        else if (signedDiff > 0.0)
                        {
                            nudgeDir = -20.0;
                        }
                        searchBrg = RouteMath.NormalizeBearingDeg(hdg + nudgeDir);
                    }
                }

                GeoPosition flyPastGeo = RouteMath.OffsetGeo(mPos, searchBrg, 15.0);
                Vector3 flyPastUnity = flyPastGeo.ToUnity();
                missile.InitialTargetGeoPosition = flyPastGeo;
                missile._targetInterceptPosition = flyPastGeo;
                missile.AimPointGeoPosition = flyPastGeo;
                missile.EstimatedInterceptTargetGeoPosition = flyPastGeo;
                missile._currentKnownTargetPosition = flyPastUnity;
                missile._lastKnownTargetVelocity = Vector3.zero;
                missile.CreateWaypoints();
            }
        }
    }

    internal static class LrasmCooperativeAllocator
    {
        internal const double UpdateIntervalSec = 1.5;
        internal const double ImmediatePassMinGapSec = 0.25;
        internal const double ClusterRadiusNmi = 35.0;
        internal const double MaxEngageDistNmi = 42.0;
        internal const double CommitImpactLockDistNmi = 2.5;
        internal const double MinRebalanceDistNmi = 4.5;
        internal const double ReassignHysteresisSec = 4.0;
        internal const double RebalanceRatioThreshold = 1.25;
        internal const double SeekerTurnInGraceSec = 12.0;
        internal const double PreferredMaxYawDeg = 60.0;
        internal const double FallbackMaxYawDeg = 85.0;
        internal const double KeepAssignmentMaxYawDeg = 65.0;
        internal const double RebalanceAltMaxYawDeg = 60.0;
        internal const double PrimaryTargetBonus = 1.15;
        internal const double ZeroLoadTieBreak = 0.08;

        private struct WdlAgent
        {
            internal object MissileRef;
            internal ActiveMissileRoute Route;
            internal object InitialTargetRef;
            internal GeoPosition FallbackClusterGeo;
            internal object AssignedTargetRef;
            internal double AssignedAtSimTime;
            internal bool TerminalActive;
        }

        private static readonly object Sync = new object();
        private static WdlAgent[] agents = new WdlAgent[64];
        private static volatile int activeCount;
        private static readonly Dictionary<object, int> indexByMissile = new Dictionary<object, int>();

        private static readonly List<object> scratchTerminalMissiles = new List<object>(64);
        private static readonly List<int> scratchTerminalIndices = new List<int>(64);
        private static readonly List<GeoPosition> scratchClusters = new List<GeoPosition>(64);
        private static readonly List<object> scratchExplicitTargets = new List<object>(64);
        private static readonly List<LrasmCandidateTarget> scratchCandidates = new List<LrasmCandidateTarget>(32);
        private static readonly List<int> scratchUnassigned = new List<int>(64);
        private static readonly Dictionary<object, int> scratchCandidateIdx = new Dictionary<object, int>(32);
        private static readonly List<int> scratchRetained = new List<int>(64);
        private static readonly List<int> scratchRetainedCand = new List<int>(64);

        private static double lastTickSimTime = -100.0;
        private static bool immediatePassPending;
        private static int totalAssignmentsPushed;

        internal static int ActiveCount
        {
            get { return activeCount; }
        }

        internal static int TotalAssignmentsPushed
        {
            get { lock (Sync) return totalAssignmentsPushed; }
        }

        internal static void ResetAll()
        {
            lock (Sync)
            {
                Array.Clear(agents, 0, activeCount);
                activeCount = 0;
                indexByMissile.Clear();
                lastTickSimTime = -100.0;
                immediatePassPending = false;
                totalAssignmentsPushed = 0;
            }
        }

        internal static void RegisterMissile(
            object missileRef,
            ActiveMissileRoute route,
            object initialTargetRef,
            GeoPosition fallbackClusterGeo)
        {
            if (missileRef == null) return;
            lock (Sync)
            {
                bool hasWaypoints = route != null && route.Waypoints.Count > 0;
                bool alreadyTerminal = hasWaypoints && (route.Completed || route.TerminalSprintLocked);

                int existingIdx;
                if (indexByMissile.TryGetValue(missileRef, out existingIdx))
                {
                    agents[existingIdx].Route = route;
                    agents[existingIdx].InitialTargetRef = initialTargetRef;
                    agents[existingIdx].FallbackClusterGeo = fallbackClusterGeo;
                    if (alreadyTerminal)
                    {
                        agents[existingIdx].TerminalActive = true;
                        immediatePassPending = true;
                    }
                    return;
                }

                if (activeCount >= agents.Length)
                {
                    var grown = new WdlAgent[agents.Length * 2];
                    Array.Copy(agents, 0, grown, 0, activeCount);
                    agents = grown;
                }

                int idx = activeCount++;
                agents[idx] = new WdlAgent
                {
                    MissileRef = missileRef,
                    Route = route,
                    InitialTargetRef = initialTargetRef,
                    FallbackClusterGeo = fallbackClusterGeo,
                    AssignedTargetRef = null,
                    AssignedAtSimTime = -100.0,
                    TerminalActive = alreadyTerminal
                };
                indexByMissile[missileRef] = idx;
                if (alreadyTerminal) immediatePassPending = true;
            }
        }

        internal static void NotifyTerminalSprintEntered(object missileRef)
        {
            if (missileRef == null || activeCount == 0) return;
            lock (Sync)
            {
                int idx;
                if (indexByMissile.TryGetValue(missileRef, out idx))
                {
                    agents[idx].TerminalActive = true;
                    immediatePassPending = true;
                }
            }
        }

        internal static bool TryGetAssignedTarget(object missileRef, out object targetRef)
        {
            targetRef = null;
            if (missileRef == null || activeCount == 0) return false;
            lock (Sync)
            {
                int idx;
                if (indexByMissile.TryGetValue(missileRef, out idx))
                {
                    targetRef = agents[idx].AssignedTargetRef;
                    return targetRef != null;
                }
            }
            return false;
        }

        internal static bool TryGetRecentAssignmentAge(object missileRef, double simNow, out double ageSec)
        {
            ageSec = -1.0;
            if (missileRef == null || activeCount == 0) return false;
            lock (Sync)
            {
                int idx;
                if (indexByMissile.TryGetValue(missileRef, out idx) && agents[idx].AssignedTargetRef != null)
                {
                    double age = simNow - agents[idx].AssignedAtSimTime;
                    if (age >= 0.0)
                    {
                        ageSec = age;
                        return true;
                    }
                }
            }
            return false;
        }

        // Pure decision core for SeekerBase.isValidTarget postfix (unit-tested offline).
        internal static bool ShouldRejectSeekerTargetCore(
            bool isRegisteredAutoLrasm,
            bool isCountermeasure,
            bool isDestroyedOrSinking,
            bool isSurfaceUnit,
            bool isLiveHostileWarship)
        {
            if (!isRegisteredAutoLrasm) return false;
            // Preserve 100% of native chaff / countermeasure spoofing!
            if (isCountermeasure) return false;
            if (isDestroyedOrSinking) return true;
            // Prevent ATR-Auto LRASM seekers from locking onto friendly or neutral/civilian ships.
            if (isSurfaceUnit && !isLiveHostileWarship) return true;
            return false;
        }

        // Harmony Postfix hook on SeekerBase.isValidTarget(ObjectBase):
        // Sea Power's native SeekerBase.isValidTarget checks _hasControl (which stays true while a dead
        // ship is sinking for 2-5 min as a black square on the map) and never checks IsDestroyed/_isSinking!
        // Rejecting dead/sinking/capsized hulls and non-hostile ships here physically stops ATR-Auto LRASMs
        // from ever acquiring radar/ESM echoes on already-destroyed wrecks while preserving chaff/ECM.
        internal static bool ShouldRejectSeekerTarget(Missile missile, ObjectBase target)
        {
            if (missile == null || target == null || activeCount == 0) return false;

            object initialTarget = null;
            bool registered = false;
            lock (Sync)
            {
                int idx;
                if (indexByMissile.TryGetValue(missile, out idx))
                {
                    registered = true;
                    initialTarget = agents[idx].InitialTargetRef;
                }
            }
            if (!registered) return false;

            bool isCountermeasure =
                target._type == ObjectBase.ObjectType.Chaff ||
                target._type == ObjectBase.ObjectType.Noisemaker ||
                target._type == ObjectBase.ObjectType.Decoy;
            if (isCountermeasure) return false;

            bool isDeadOrSinking = LiveLrasmWdlAdapter.IsShipSinkingOrCapsized(target);
            bool isSurfaceUnit = (target is Vessel) || (target is Submarine);
            bool isLiveHostile = isSurfaceUnit && !isDeadOrSinking &&
                LiveLrasmWdlAdapter.IsLiveEnemySurfaceWarship(target, ReferenceEquals(target, initialTarget));

            return ShouldRejectSeekerTargetCore(true, false, isDeadOrSinking, isSurfaceUnit, isLiveHostile);
        }

        // Harmony Postfix hook on SeekerBase.CheckMemorizedTarget:
        // 1. Unconditionally strips destroyed/sinking/capsized echoes and triggers immediate WDL reallocation.
        // 2. Keeps an ATR-Auto LRASM locked onto its WDL-allocated warship while preserving native chaff spoofing
        //    and falling back cleanly after SeekerTurnInGraceSec if the assigned ship is occluded.
        internal static bool EnforceAssignedTargetOnSeeker(Missile missile, SeekerBase seeker, double simNow)
        {
            if (missile == null || seeker == null || activeCount == 0) return false;
            if (seeker._lockedOnCountermeasure != null) return false;

            bool registered = false;
            ObjectBase assigned = null;
            double assignedAt = -100.0;
            lock (Sync)
            {
                int idx;
                if (indexByMissile.TryGetValue(missile, out idx))
                {
                    registered = true;
                    assigned = agents[idx].AssignedTargetRef as ObjectBase;
                    assignedAt = agents[idx].AssignedAtSimTime;
                }
            }
            if (!registered) return false;

            // Unconditionally strip any already-destroyed / sinking / capsized ship echoes.
            bool strippedDead = false;
            if (seeker._strongestSensorEcho != null &&
                LiveLrasmWdlAdapter.IsShipSinkingOrCapsized(seeker._strongestSensorEcho._objectBase))
            {
                seeker._strongestSensorEcho = null;
                seeker._lockedOnTarget = null;
                strippedDead = true;
            }
            if (seeker._lockedOnTarget != null &&
                LiveLrasmWdlAdapter.IsShipSinkingOrCapsized(seeker._lockedOnTarget))
            {
                seeker._lockedOnTarget = null;
                strippedDead = true;
            }
            if (seeker._firstLockedOnTarget != null &&
                LiveLrasmWdlAdapter.IsShipSinkingOrCapsized(seeker._firstLockedOnTarget))
            {
                seeker._firstLockedOnTarget = null;
                strippedDead = true;
            }

            bool assignedDead = assigned != null && LiveLrasmWdlAdapter.IsShipSinkingOrCapsized(assigned);
            bool intendedDead = missile.CurrentIntendedTargetObject != null &&
                LiveLrasmWdlAdapter.IsShipSinkingOrCapsized(missile.CurrentIntendedTargetObject);

            if (strippedDead || assignedDead || intendedDead)
            {
                lock (Sync)
                {
                    int idx;
                    if (indexByMissile.TryGetValue(missile, out idx))
                    {
                        if (assignedDead) agents[idx].AssignedTargetRef = null;
                        agents[idx].TerminalActive = true;
                    }
                    immediatePassPending = true;
                }
                if (assignedDead || assigned == null) return strippedDead;
            }

            if (assigned == null) return false;

            List<SensorEcho> echoes = seeker._sensorEchoesInRange;
            if (echoes != null)
            {
                for (int i = 0; i < echoes.Count; i++)
                {
                    SensorEcho echo = echoes[i];
                    if (echo != null && ReferenceEquals(echo._objectBase, assigned))
                    {
                        seeker._strongestSensorEcho = echo;
                        seeker._lockedOnTarget = assigned;
                        seeker._firstLockedOnTarget = assigned;
                        return true;
                    }
                }
            }

            // Target not in seeker cone yet (still slewing nose onto WDL assignment):
            // Suppress locking onto an unrelated/crowded ship during the short turn-in grace window.
            double sinceAssign = simNow - assignedAt;
            if (sinceAssign >= 0.0 && sinceAssign < SeekerTurnInGraceSec)
            {
                if (seeker._strongestSensorEcho != null &&
                    !ReferenceEquals(seeker._strongestSensorEcho._objectBase, assigned))
                {
                    seeker._strongestSensorEcho = null;
                    seeker._lockedOnTarget = null;
                    return true;
                }
            }
            return false;
        }

        internal static int Tick(double simNow, float simDeltaSec, ILrasmWdlAdapter adapter)
        {
            if (activeCount == 0 || simDeltaSec <= 0f) return 0;
            ILrasmWdlAdapter useAdapter = adapter ?? LiveLrasmWdlAdapter.Instance;

            lock (Sync)
            {
                if (activeCount == 0) return 0;

                double elapsed = simNow - lastTickSimTime;
                bool duePeriodic = elapsed >= UpdateIntervalSec;
                bool dueImmediate = immediatePassPending && elapsed >= ImmediatePassMinGapSec;
                if (!duePeriodic && !dueImmediate) return 0;

                lastTickSimTime = simNow;
                immediatePassPending = false;
                return RunAllocationPassUnlocked(simNow, useAdapter);
            }
        }

        internal static int ForceTickForTests(double simNow, ILrasmWdlAdapter adapter)
        {
            ILrasmWdlAdapter useAdapter = adapter ?? LiveLrasmWdlAdapter.Instance;
            lock (Sync)
            {
                lastTickSimTime = simNow;
                immediatePassPending = false;
                return RunAllocationPassUnlocked(simNow, useAdapter);
            }
        }

        private static void RemoveAgentSwapBackUnlocked(int index)
        {
            object removedKey = agents[index].MissileRef;
            if (removedKey != null) indexByMissile.Remove(removedKey);

            int last = --activeCount;
            if (index != last)
            {
                agents[index] = agents[last];
                if (agents[index].MissileRef != null)
                    indexByMissile[agents[index].MissileRef] = index;
            }
            agents[last] = default(WdlAgent);
        }

        private static GeoPosition ResolveClusterCenter(ref WdlAgent agent)
        {
            ActiveMissileRoute r = agent.Route;
            if (r != null)
            {
                if (r.HasDynamicTargetGeo && !r.DynamicTargetGeo.IsInvalid())
                    return r.DynamicTargetGeo;
                if (r.HasAnchorTarget && !r.AnchorTargetGeo.IsInvalid())
                    return r.AnchorTargetGeo;
            }
            return agent.FallbackClusterGeo;
        }

        private static double HeadingErrorDeg(double missileHeadingDeg, GeoPosition from, GeoPosition to)
        {
            double brg = RouteMath.BearingDeg(from, to);
            double diff = Math.Abs(MultiAxisPlanner.NormalizeSignedDeg(brg - missileHeadingDeg));
            return diff;
        }

        private static int RunAllocationPassUnlocked(double simNow, ILrasmWdlAdapter adapter)
        {
            // 1. Prune dead missiles via O(1) swap-back and collect terminal-phase cooperative agents.
            scratchTerminalMissiles.Clear();
            scratchTerminalIndices.Clear();
            scratchClusters.Clear();
            scratchExplicitTargets.Clear();

            for (int i = activeCount - 1; i >= 0; i--)
            {
                if (!adapter.IsMissileAlive(agents[i].MissileRef))
                {
                    RemoveAgentSwapBackUnlocked(i);
                    continue;
                }

                ActiveMissileRoute r = agents[i].Route;
                GeoPosition cc = ResolveClusterCenter(ref agents[i]);
                if (!agents[i].TerminalActive)
                {
                    bool hasWaypoints = r != null && r.Waypoints.Count > 0;
                    if (hasWaypoints)
                    {
                        if (r.Completed || r.TerminalSprintLocked)
                            agents[i].TerminalActive = true;
                    }
                    else
                    {
                        // 0-WP direct launch (or unit-test agent with null route): wait until seeker activates
                        // or missile enters the terminal engagement envelope (<= MaxEngageDistNmi from cluster).
                        if (adapter.IsSeekerActive(agents[i].MissileRef) || cc.IsInvalid())
                        {
                            agents[i].TerminalActive = true;
                        }
                        else
                        {
                            GeoPosition mPosCheck = adapter.GetMissileGeo(agents[i].MissileRef);
                            if (!mPosCheck.IsInvalid() && RouteMath.SafeHaversineNmi(mPosCheck, cc) <= MaxEngageDistNmi)
                                agents[i].TerminalActive = true;
                        }
                    }
                }

                if (agents[i].TerminalActive)
                {
                    scratchTerminalIndices.Add(i);
                    scratchTerminalMissiles.Add(agents[i].MissileRef);
                    if (!cc.IsInvalid()) scratchClusters.Add(cc);
                    if (agents[i].InitialTargetRef != null) scratchExplicitTargets.Add(agents[i].InitialTargetRef);
                }
            }

            if (scratchTerminalIndices.Count == 0) return 0;

            // Keep deterministic order (lowest agent index first) since loop walked backwards.
            scratchTerminalIndices.Reverse();

            // 2. Collect detected live enemy surface warships via onboard LRASM seekers + live blue tracks.
            scratchCandidates.Clear();
            scratchCandidateIdx.Clear();
            adapter.CollectDetectedTargets(
                scratchTerminalMissiles,
                scratchClusters,
                scratchExplicitTargets,
                ClusterRadiusNmi,
                scratchCandidates);

            if (scratchCandidates.Count == 0)
            {
                // Even when zero live warships remain in range, strip dead/sinking intended targets
                // so trailing LRASMs break off instead of slamming into already-sunk black-square wrecks.
                for (int t = 0; t < scratchTerminalIndices.Count; t++)
                {
                    int idx = scratchTerminalIndices[t];
                    if (adapter.IsSpoofedByCountermeasure(agents[idx].MissileRef)) continue;
                    agents[idx].AssignedTargetRef = null;
                    if (adapter.IsCurrentIntendedTargetDead(agents[idx].MissileRef))
                    {
                        adapter.ClearDeadTarget(agents[idx].MissileRef, ResolveClusterCenter(ref agents[idx]));
                    }
                }
                return 0;
            }

            for (int c = 0; c < scratchCandidates.Count; c++)
            {
                if (scratchCandidates[c].TargetHandle != null &&
                    !scratchCandidateIdx.ContainsKey(scratchCandidates[c].TargetHandle))
                {
                    scratchCandidateIdx[scratchCandidates[c].TargetHandle] = c;
                }
            }

            // 3. Pass 1: Validate existing assignments; count locked-in (<2.5 nm) and retained assignments.
            scratchUnassigned.Clear();
            scratchRetained.Clear();
            scratchRetainedCand.Clear();

            for (int t = 0; t < scratchTerminalIndices.Count; t++)
            {
                int idx = scratchTerminalIndices[t];
                if (adapter.IsSpoofedByCountermeasure(agents[idx].MissileRef))
                    continue;

                GeoPosition mPos = adapter.GetMissileGeo(agents[idx].MissileRef);
                if (mPos.IsInvalid()) continue;
                double mHdg = adapter.GetMissileHeadingDeg(agents[idx].MissileRef);

                object curTarget = agents[idx].AssignedTargetRef;
                int curCandIdx;
                if (curTarget != null &&
                    scratchCandidateIdx.TryGetValue(curTarget, out curCandIdx) &&
                    adapter.IsTargetValidLiveWarship(curTarget, agents[idx].InitialTargetRef))
                {
                    LrasmCandidateTarget cand = scratchCandidates[curCandIdx];
                    double distNm = RouteMath.SafeHaversineNmi(mPos, cand.Position);
                    double yawErr = HeadingErrorDeg(mHdg, mPos, cand.Position);

                    if (distNm <= CommitImpactLockDistNmi)
                    {
                        // Committed for terminal impact: never yank away at the last moment.
                        cand.AssignedCount++;
                        scratchCandidates[curCandIdx] = cand;
                        continue;
                    }

                    if (distNm <= MaxEngageDistNmi && yawErr <= KeepAssignmentMaxYawDeg)
                    {
                        cand.AssignedCount++;
                        scratchCandidates[curCandIdx] = cand;
                        scratchRetained.Add(idx);
                        scratchRetainedCand.Add(curCandIdx);
                        continue;
                    }
                }

                // Unassigned, or previous target sank / died / fell behind beam: queue for fresh WDL allocation.
                agents[idx].AssignedTargetRef = null;
                scratchUnassigned.Add(idx);
            }

            // 4. Pass 2: Smooth anti-pile-on rebalancing if one ship is over-saturated while another detected
            //    warship ahead of a missile is under-allocated (guarded by distance + 4s hysteresis).
            if (scratchCandidates.Count > 1 && scratchRetained.Count > 0)
            {
                for (int r = 0; r < scratchRetained.Count; r++)
                {
                    int idx = scratchRetained[r];
                    int curC = scratchRetainedCand[r];
                    if ((simNow - agents[idx].AssignedAtSimTime) < ReassignHysteresisSec) continue;

                    GeoPosition mPos = adapter.GetMissileGeo(agents[idx].MissileRef);
                    if (mPos.IsInvalid()) continue;
                    LrasmCandidateTarget curCand = scratchCandidates[curC];
                    double curDist = RouteMath.SafeHaversineNmi(mPos, curCand.Position);
                    if (curDist <= MinRebalanceDistNmi) continue;

                    double mHdg = adapter.GetMissileHeadingDeg(agents[idx].MissileRef);
                    GeoPosition clusterCenter = ResolveClusterCenter(ref agents[idx]);
                    double curEffW = EffectiveWeight(curCand.PriorityWeight, curCand.TargetHandle, agents[idx].InitialTargetRef);
                    double curLoadWithoutMe = (curCand.AssignedCount - 1) / curEffW;

                    bool betterExists = false;
                    for (int c = 0; c < scratchCandidates.Count; c++)
                    {
                        if (c == curC) continue;
                        LrasmCandidateTarget alt = scratchCandidates[c];
                        if (!clusterCenter.IsInvalid() &&
                            RouteMath.SafeHaversineNmi(clusterCenter, alt.Position) > ClusterRadiusNmi)
                            continue;
                        double altDist = RouteMath.SafeHaversineNmi(mPos, alt.Position);
                        if (altDist > MaxEngageDistNmi) continue;
                        if (HeadingErrorDeg(mHdg, mPos, alt.Position) > RebalanceAltMaxYawDeg) continue;

                        double altEffW = EffectiveWeight(alt.PriorityWeight, alt.TargetHandle, agents[idx].InitialTargetRef);
                        double altLoadWithMe = (alt.AssignedCount + ZeroLoadTieBreak) / altEffW;
                        if (curLoadWithoutMe > altLoadWithMe * RebalanceRatioThreshold)
                        {
                            betterExists = true;
                            break;
                        }
                    }

                    if (betterExists)
                    {
                        curCand.AssignedCount--;
                        scratchCandidates[curC] = curCand;
                        agents[idx].AssignedTargetRef = null;
                        scratchUnassigned.Add(idx);
                    }
                }
            }

            // 5. Pass 3: Geometry-aware weighted assignment for all unassigned terminal LRASMs.
            int pushed = 0;
            for (int u = 0; u < scratchUnassigned.Count; u++)
            {
                int idx = scratchUnassigned[u];
                GeoPosition mPos = adapter.GetMissileGeo(agents[idx].MissileRef);
                if (mPos.IsInvalid()) continue;
                double mHdg = adapter.GetMissileHeadingDeg(agents[idx].MissileRef);
                GeoPosition clusterCenter = ResolveClusterCenter(ref agents[idx]);

                int bestCand = FindBestCandidate(mPos, mHdg, clusterCenter, agents[idx].InitialTargetRef, PreferredMaxYawDeg);
                if (bestCand < 0)
                    bestCand = FindBestCandidate(mPos, mHdg, clusterCenter, agents[idx].InitialTargetRef, FallbackMaxYawDeg);
                if (bestCand < 0)
                {
                    // No live warship ahead within 85 deg: still break off if still pointing at a dead hulk!
                    if (adapter.IsCurrentIntendedTargetDead(agents[idx].MissileRef))
                        adapter.ClearDeadTarget(agents[idx].MissileRef, clusterCenter);
                    continue;
                }

                LrasmCandidateTarget chosen = scratchCandidates[bestCand];
                chosen.AssignedCount++;
                scratchCandidates[bestCand] = chosen;

                agents[idx].AssignedTargetRef = chosen.TargetHandle;
                agents[idx].AssignedAtSimTime = simNow;
                adapter.PushTargetAssignment(agents[idx].MissileRef, chosen.TargetHandle, chosen.Position, chosen.VelocityUnity, simNow);
                pushed++;
                totalAssignmentsPushed++;
            }

            if (pushed > 0 && RouteGuidancePatches.VerboseLogging)
            {
                UnityEngine.Debug.Log(string.Format(
                    CultureInfo.InvariantCulture,
                    "[MissileRoute] LRASM WDL allocated {0} missile(s) across {1} detected enemy warship(s).",
                    pushed,
                    scratchCandidates.Count));
            }
            return pushed;
        }

        private static double EffectiveWeight(double baseWeight, object targetHandle, object initialTargetRef)
        {
            double w = baseWeight > 0.5 ? baseWeight : 0.5;
            if (initialTargetRef != null && ReferenceEquals(targetHandle, initialTargetRef))
                w *= PrimaryTargetBonus;
            return w;
        }

        private static int FindBestCandidate(
            GeoPosition missilePos,
            double missileHeadingDeg,
            GeoPosition clusterCenter,
            object initialTargetRef,
            double maxYawDeg)
        {
            int bestIdx = -1;
            double bestCost = double.MaxValue;

            for (int c = 0; c < scratchCandidates.Count; c++)
            {
                LrasmCandidateTarget cand = scratchCandidates[c];
                if (cand.TargetHandle == null || cand.Position.IsInvalid()) continue;
                if (!clusterCenter.IsInvalid() &&
                    RouteMath.SafeHaversineNmi(clusterCenter, cand.Position) > ClusterRadiusNmi)
                    continue;

                double distNm = RouteMath.SafeHaversineNmi(missilePos, cand.Position);
                if (distNm > MaxEngageDistNmi) continue;

                double yawErr = HeadingErrorDeg(missileHeadingDeg, missilePos, cand.Position);
                if (yawErr > maxYawDeg) continue;

                double effWeight = EffectiveWeight(cand.PriorityWeight, cand.TargetHandle, initialTargetRef);
                double fillRatio = (cand.AssignedCount + ZeroLoadTieBreak) / effWeight;
                double angleFactor = 1.0 + 0.008 * yawErr;
                double distPenalty = 0.01 * distNm;
                double cost = fillRatio * angleFactor + distPenalty;

                if (cost < bestCost)
                {
                    bestCost = cost;
                    bestIdx = c;
                }
            }
            return bestIdx;
        }
    }
}
