using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using SeaPower;
using UnityEngine;

namespace MissileRoutePlanner
{
    internal static class RouteCodec
    {
        internal const string WaypointsKey = "MRP_Waypoints";
        internal const string IndexKey = "MRP_Index";
        internal const string TotKey = "MRP_TotTime";
        internal const string TotSpacingKey = "MRP_TotSpacing";
        internal const string BranchStartKey = "MRP_BranchStart";
        internal const string AnchorKey = "MRP_Anchor";
        internal const string PkgIdKey = "MRP_PkgId";
        internal const string AxisBrgKey = "MRP_AxisBrg";
        internal const string RingRadKey = "MRP_RingRad";
        internal const string TotOffKey = "MRP_TotOff";
        internal const string NoThrottleKey = "MRP_NoThrottle";
        internal const string TermSprintKey = "MRP_TermSprint";
        internal const string LrasmAtrKey = "MRP_LrasmAtr";

        internal static string EncodeSingleGeo(GeoPosition geo)
        {
            return geo.Latitude.ToString("R", CultureInfo.InvariantCulture) + "," +
                   geo.Longitude.ToString("R", CultureInfo.InvariantCulture);
        }

        internal static bool TryDecodeSingleGeo(string raw, out GeoPosition geo)
        {
            geo = GeoPosition.zero;
            List<GeoPosition> list = DecodeWaypoints(raw);
            if (list.Count == 0) return false;
            geo = list[0];
            return true;
        }

        internal static string EncodeWaypoints(IList<GeoPosition> waypoints)
        {
            if (waypoints == null || waypoints.Count == 0) return string.Empty;
            var sb = new StringBuilder(waypoints.Count * 28);
            for (int i = 0; i < waypoints.Count; i++)
            {
                if (i > 0) sb.Append(';');
                sb.Append(waypoints[i].Latitude.ToString("R", CultureInfo.InvariantCulture));
                sb.Append(',');
                sb.Append(waypoints[i].Longitude.ToString("R", CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }

        internal static List<GeoPosition> DecodeWaypoints(string raw)
        {
            var list = new List<GeoPosition>();
            if (string.IsNullOrWhiteSpace(raw)) return list;
            string[] parts = raw.Split(';');
            for (int i = 0; i < parts.Length; i++)
            {
                string part = parts[i].Trim();
                if (part.Length == 0) continue;
                string[] coords = part.Split(',');
                if (coords.Length < 2) continue;
                double lat, lon;
                if (double.TryParse(coords[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out lat) &&
                    double.TryParse(coords[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out lon) &&
                    !double.IsNaN(lat) && !double.IsInfinity(lat) &&
                    !double.IsNaN(lon) && !double.IsInfinity(lon))
                {
                    list.Add(new GeoPosition(lat, lon, 0.0));
                }
            }
            return list;
        }
    }

    internal sealed class TaskRouteBinding
    {
        private readonly object shotSync = new object();
        internal readonly List<GeoPosition> Waypoints;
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
        internal readonly bool SupportsMidCourseThrottle;
        internal readonly bool LrasmAutoSelect;
        private int launchedShots;

        internal TaskRouteBinding(IList<GeoPosition> waypoints, double totArrivalTime, double perShotSpacingSeconds)
            : this(waypoints, totArrivalTime, perShotSpacingSeconds,
                   waypoints != null ? waypoints.Count : 0, false, GeoPosition.zero,
                   0, 0.0, false, 0.0, 0.0, 0.0, 0.0, true, false)
        {
        }

        internal TaskRouteBinding(
            IList<GeoPosition> waypoints,
            double totArrivalTime,
            double perShotSpacingSeconds,
            int branchStartIndex,
            bool hasAnchorTarget,
            GeoPosition anchorTargetGeo)
            : this(waypoints, totArrivalTime, perShotSpacingSeconds, branchStartIndex, hasAnchorTarget, anchorTargetGeo,
                   0, 0.0, false, 0.0, 0.0, 0.0, 0.0, true, false)
        {
        }

        internal TaskRouteBinding(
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
            bool supportsMidCourseThrottle)
            : this(waypoints, totArrivalTime, perShotSpacingSeconds, branchStartIndex, hasAnchorTarget, anchorTargetGeo,
                   dynamicPackageId, axisBearingDeg, hasStandbyFlank, flankBearingDeg, flankRadiusNmi,
                   ringRadiusNmi, totOffsetFromPackageSec, supportsMidCourseThrottle, false)
        {
        }

        internal TaskRouteBinding(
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
            bool supportsMidCourseThrottle,
            bool lrasmAutoSelect)
        {
            int wpCount = waypoints != null ? waypoints.Count : 0;
            Waypoints = new List<GeoPosition>(wpCount);
            for (int i = 0; i < wpCount; i++) Waypoints.Add(waypoints[i]);
            TotArrivalTime = totArrivalTime;
            PerShotSpacingSeconds = perShotSpacingSeconds > 0.0 ? perShotSpacingSeconds : 0.0;
            BranchStartIndex = branchStartIndex < 0 ? 0 : (branchStartIndex > Waypoints.Count ? Waypoints.Count : branchStartIndex);
            HasAnchorTarget = hasAnchorTarget;
            AnchorTargetGeo = anchorTargetGeo;
            DynamicPackageId = dynamicPackageId;
            AxisBearingDeg = axisBearingDeg;
            HasStandbyFlank = hasStandbyFlank;
            FlankBearingDeg = flankBearingDeg;
            FlankRadiusNmi = flankRadiusNmi;
            RingRadiusNmi = ringRadiusNmi;
            TotOffsetFromPackageSec = totOffsetFromPackageSec;
            SupportsMidCourseThrottle = supportsMidCourseThrottle;
            LrasmAutoSelect = lrasmAutoSelect;
        }

        internal int TakeNextShotIndex()
        {
            lock (shotSync)
            {
                return launchedShots++;
            }
        }
    }

    internal sealed class ActiveMissileRoute
    {
        internal readonly List<GeoPosition> BaseWaypoints;
        internal readonly List<GeoPosition> Waypoints;
        internal readonly int BranchStartIndex;
        internal readonly bool HasAnchorTarget;
        internal readonly GeoPosition AnchorTargetGeo;
        internal int DynamicPackageId;
        internal double AxisBearingDeg;
        internal double RingRadiusNmi;
        internal double TotOffsetFromPackageSec;
        internal bool HasDynamicTargetGeo;
        internal GeoPosition DynamicTargetGeo;
        internal double DynamicVelNorthKts;
        internal double DynamicVelEastKts;
        internal bool SupportsMidCourseThrottle = true;
        internal bool TerminalSprintLocked;
        internal bool LrasmAutoSelect;
        internal double LastDynamicShiftSimTime;
        internal int CurrentIndex;
        internal GeoPosition PrevAnchor;
        internal bool Completed;
        internal bool HandoffDone;
        internal double CompletedSimTime = -1.0;
        internal bool HasCachedVirtualTarget;
        internal Vector3 CachedVirtualTargetUnity;
        internal double TotArrivalTime;
        internal double CachedTailNmi = -1.0;
        internal int CachedTailIndex = -1;
        internal GeoPosition CachedTailTargetGeo;
        internal double CachedTailSimTime = -100.0;
        internal float CachedTotDesiredKnots = -1f;
        internal double LastTotSpeedSimTime = -100.0;
        internal int LastTotSpeedIndex = -1;
        internal List<GeoPosition> DisplayPolylineScratch;

        internal void InvalidateRouteCaches()
        {
            CachedTailIndex = -1;
            CachedTailNmi = -1.0;
            CachedTailSimTime = -100.0;
            LastTotSpeedSimTime = -100.0;
            LastTotSpeedIndex = -1;
        }

        internal ActiveMissileRoute(IList<GeoPosition> waypoints, GeoPosition launchAnchor, int startIndex)
            : this(waypoints, launchAnchor, startIndex, 0.0, waypoints != null ? waypoints.Count : 0, false, GeoPosition.zero)
        {
        }

        internal ActiveMissileRoute(IList<GeoPosition> waypoints, GeoPosition launchAnchor, int startIndex, double totArrivalTime)
            : this(waypoints, launchAnchor, startIndex, totArrivalTime, waypoints != null ? waypoints.Count : 0, false, GeoPosition.zero)
        {
        }

        internal ActiveMissileRoute(
            IList<GeoPosition> waypoints,
            GeoPosition launchAnchor,
            int startIndex,
            double totArrivalTime,
            int branchStartIndex,
            bool hasAnchorTarget,
            GeoPosition anchorTargetGeo)
            : this(waypoints, launchAnchor, startIndex, totArrivalTime, branchStartIndex, hasAnchorTarget, anchorTargetGeo,
                   0, 0.0, 0.0, 0.0, true, false)
        {
        }

        internal ActiveMissileRoute(
            IList<GeoPosition> waypoints,
            GeoPosition launchAnchor,
            int startIndex,
            double totArrivalTime,
            int branchStartIndex,
            bool hasAnchorTarget,
            GeoPosition anchorTargetGeo,
            int dynamicPackageId,
            double axisBearingDeg,
            double ringRadiusNmi,
            double totOffsetFromPackageSec,
            bool supportsMidCourseThrottle,
            bool terminalSprintLocked)
            : this(waypoints, launchAnchor, startIndex, totArrivalTime, branchStartIndex, hasAnchorTarget, anchorTargetGeo,
                   dynamicPackageId, axisBearingDeg, ringRadiusNmi, totOffsetFromPackageSec,
                   supportsMidCourseThrottle, terminalSprintLocked, false)
        {
        }

        internal ActiveMissileRoute(
            IList<GeoPosition> waypoints,
            GeoPosition launchAnchor,
            int startIndex,
            double totArrivalTime,
            int branchStartIndex,
            bool hasAnchorTarget,
            GeoPosition anchorTargetGeo,
            int dynamicPackageId,
            double axisBearingDeg,
            double ringRadiusNmi,
            double totOffsetFromPackageSec,
            bool supportsMidCourseThrottle,
            bool terminalSprintLocked,
            bool lrasmAutoSelect)
        {
            int wpCount = waypoints != null ? waypoints.Count : 0;
            BaseWaypoints = new List<GeoPosition>(wpCount);
            Waypoints = new List<GeoPosition>(wpCount);
            for (int i = 0; i < wpCount; i++)
            {
                BaseWaypoints.Add(waypoints[i]);
                Waypoints.Add(waypoints[i]);
            }
            BranchStartIndex = branchStartIndex < 0 ? 0 : (branchStartIndex > Waypoints.Count ? Waypoints.Count : branchStartIndex);
            HasAnchorTarget = hasAnchorTarget;
            AnchorTargetGeo = anchorTargetGeo;
            DynamicPackageId = dynamicPackageId;
            AxisBearingDeg = axisBearingDeg;
            RingRadiusNmi = ringRadiusNmi;
            TotOffsetFromPackageSec = totOffsetFromPackageSec;
            SupportsMidCourseThrottle = supportsMidCourseThrottle;
            TerminalSprintLocked = terminalSprintLocked;
            LrasmAutoSelect = lrasmAutoSelect;
            LastDynamicShiftSimTime = -100.0;
            PrevAnchor = launchAnchor;
            CurrentIndex = startIndex < 0 ? 0 : startIndex;
            Completed = CurrentIndex >= Waypoints.Count;
            HandoffDone = Completed;
            TotArrivalTime = totArrivalTime > 0.0 ? totArrivalTime : 0.0;
        }

        internal bool HasActiveIntermediate
        {
            get { return !Completed && CurrentIndex >= 0 && CurrentIndex < Waypoints.Count; }
        }

        internal GeoPosition CurrentWaypoint
        {
            get { return Waypoints[CurrentIndex]; }
        }
    }

    internal sealed class DraftSnapshot
    {
        internal readonly List<GeoPosition> Waypoints;
        internal readonly bool HasTarget;
        internal readonly GeoPosition TargetGeo;
        internal readonly ObjectBase TargetObject;
        internal readonly Vehicle TargetContact;
        internal readonly string TargetLabel;
        internal readonly int AxisCount;
        internal readonly double IpRadiusNmi;
        internal readonly double SectorArcDeg;
        internal readonly double SectorRotationDeg;
        internal readonly bool BranchesCustomEdited;
        internal readonly List<List<GeoPosition>> AxisBranches;

        internal DraftSnapshot(
            IList<GeoPosition> waypoints,
            bool hasTarget,
            GeoPosition targetGeo,
            ObjectBase targetObject,
            Vehicle targetContact,
            string targetLabel,
            int axisCount,
            double ipRadiusNmi,
            double sectorArcDeg,
            double sectorRotationDeg,
            bool branchesCustomEdited,
            IList<List<GeoPosition>> axisBranches)
        {
            Waypoints = new List<GeoPosition>(waypoints.Count);
            for (int i = 0; i < waypoints.Count; i++) Waypoints.Add(waypoints[i]);
            HasTarget = hasTarget;
            TargetGeo = targetGeo;
            TargetObject = targetObject;
            TargetContact = targetContact;
            TargetLabel = targetLabel;
            AxisCount = axisCount;
            IpRadiusNmi = ipRadiusNmi;
            SectorArcDeg = sectorArcDeg;
            SectorRotationDeg = sectorRotationDeg;
            BranchesCustomEdited = branchesCustomEdited;
            AxisBranches = CloneBranches(axisBranches);
        }

        internal static List<List<GeoPosition>> CloneBranches(IList<List<GeoPosition>> src)
        {
            var copy = new List<List<GeoPosition>>();
            if (src == null) return copy;
            for (int i = 0; i < src.Count; i++)
            {
                var branch = new List<GeoPosition>();
                if (src[i] != null)
                {
                    for (int j = 0; j < src[i].Count; j++) branch.Add(src[i][j]);
                }
                copy.Add(branch);
            }
            return copy;
        }
    }

    internal sealed class RouteDraft
    {
        internal const int MaxWaypoints = 12;
        internal readonly List<GeoPosition> Waypoints = new List<GeoPosition>();
        internal readonly Stack<DraftSnapshot> UndoStack = new Stack<DraftSnapshot>();
        internal readonly List<List<GeoPosition>> AxisBranches = new List<List<GeoPosition>>();
        internal string SelectedAmmoId;
        internal int SalvoCount = 1;
        internal int AxisCount = 1;
        internal double IpRadiusNmi = MultiAxisPlanner.DefaultIpRadiusNmi;
        internal double SectorArcDeg = MultiAxisPlanner.DefaultSectorArcDeg;
        internal double SectorRotationDeg = 0.0;
        internal bool TotSyncEnabled = true;
        internal bool LrasmAutoSelect = true;
        internal bool BranchesCustomEdited;
        internal bool HasTarget;
        internal GeoPosition TargetGeo;
        internal ObjectBase TargetObject;
        internal Vehicle TargetContact;
        internal string TargetLabel;
        internal bool HasPredictedLead;
        internal GeoPosition PredictedTargetGeo;
        internal double PredictedLeadNmi;
        internal double TargetSpeedKnots;
        internal double TargetCourseDeg;

        internal bool TryGetCurrentTargetGeo(out GeoPosition geo)
        {
            if (!HasTarget)
            {
                geo = GeoPosition.zero;
                return false;
            }
            if (TargetObject != null)
            {
                if (TargetObject.IsDestroyed)
                {
                    geo = TargetGeo;
                    return false;
                }
                if (TargetContact != null && TargetContact.Position != null)
                {
                    GeoPosition contactPos = TargetContact.Position.Value;
                    if (!contactPos.IsInvalid())
                    {
                        TargetGeo = contactPos;
                        geo = contactPos;
                        return true;
                    }
                }
                TargetGeo = TargetObject._geoPosition;
                geo = TargetGeo;
                return true;
            }
            geo = TargetGeo;
            return true;
        }

        internal void EnsureAxisBranches(GeoPosition entryPoint)
        {
            GeoPosition targetGeo;
            if (!TryGetCurrentTargetGeo(out targetGeo))
            {
                AxisBranches.Clear();
                return;
            }
            EnsureAxisBranches(entryPoint, targetGeo);
        }

        internal void EnsureAxisBranches(GeoPosition entryPoint, GeoPosition aimTargetGeo)
        {
            if (AxisCount <= 1)
            {
                AxisBranches.Clear();
                BranchesCustomEdited = false;
                return;
            }
            if (!HasTarget)
            {
                AxisBranches.Clear();
                return;
            }
            if (BranchesCustomEdited && AxisBranches.Count == AxisCount) return;

            List<List<GeoPosition>> generated = MultiAxisPlanner.GenerateAxisBranches(
                entryPoint, aimTargetGeo, AxisCount, IpRadiusNmi, SectorArcDeg, SectorRotationDeg);
            AxisBranches.Clear();
            for (int i = 0; i < generated.Count; i++) AxisBranches.Add(generated[i]);
        }

        internal void PushUndo()
        {
            UndoStack.Push(new DraftSnapshot(
                Waypoints, HasTarget, TargetGeo, TargetObject, TargetContact, TargetLabel,
                AxisCount, IpRadiusNmi, SectorArcDeg, SectorRotationDeg, BranchesCustomEdited, AxisBranches));
        }

        internal bool SetAxisCount(int count)
        {
            if (count < 1) count = 1;
            if (count > MultiAxisPlanner.MaxAxes) count = MultiAxisPlanner.MaxAxes;
            if (AxisCount == count && !BranchesCustomEdited) return false;
            PushUndo();
            AxisCount = count;
            BranchesCustomEdited = false;
            if (count <= 1) AxisBranches.Clear();
            return true;
        }

        internal double CycleIpRadius()
        {
            PushUndo();
            if (IpRadiusNmi < 7.5) IpRadiusNmi = 10.0;
            else if (IpRadiusNmi < 12.5) IpRadiusNmi = 15.0;
            else if (IpRadiusNmi < 17.5) IpRadiusNmi = 20.0;
            else if (IpRadiusNmi < 25.0) IpRadiusNmi = 30.0;
            else IpRadiusNmi = 5.0;
            BranchesCustomEdited = false;
            return IpRadiusNmi;
        }

        internal bool StepSectorArc(double deltaDeg)
        {
            double next = MultiAxisPlanner.ClampSectorArcDeg(SectorArcDeg + deltaDeg);
            if (Math.Abs(next - SectorArcDeg) < 0.01 && !BranchesCustomEdited) return false;
            PushUndo();
            SectorArcDeg = next;
            BranchesCustomEdited = false;
            return true;
        }

        internal double CycleSectorArcPreset()
        {
            PushUndo();
            double[] presets = MultiAxisPlanner.SectorArcPresets;
            double next = presets[0];
            for (int i = 0; i < presets.Length; i++)
            {
                if (SectorArcDeg > presets[i] + 0.5)
                {
                    next = presets[i];
                    break;
                }
            }
            SectorArcDeg = next;
            BranchesCustomEdited = false;
            return SectorArcDeg;
        }

        internal bool StepSectorRotation(double deltaDeg)
        {
            double next = MultiAxisPlanner.NormalizeSignedDeg(SectorRotationDeg + deltaDeg);
            if (Math.Abs(next - SectorRotationDeg) < 0.01 && !BranchesCustomEdited) return false;
            PushUndo();
            SectorRotationDeg = next;
            BranchesCustomEdited = false;
            return true;
        }

        internal bool ResetSectorRotation()
        {
            if (Math.Abs(SectorRotationDeg) < 0.01 && !BranchesCustomEdited) return false;
            PushUndo();
            SectorRotationDeg = 0.0;
            BranchesCustomEdited = false;
            return true;
        }

        internal bool MoveBranchWaypoint(int axisIndex, int nodeIndex, GeoPosition pos)
        {
            if (axisIndex < 0 || axisIndex >= AxisBranches.Count) return false;
            List<GeoPosition> branch = AxisBranches[axisIndex];
            if (branch == null || nodeIndex < 0 || nodeIndex >= branch.Count) return false;
            PushUndo();
            branch[nodeIndex] = pos;
            BranchesCustomEdited = true;
            return true;
        }

        internal bool AddWaypoint(GeoPosition pos)
        {
            if (Waypoints.Count >= MaxWaypoints) return false;
            PushUndo();
            Waypoints.Add(pos);
            BranchesCustomEdited = false;
            return true;
        }

        internal bool InsertWaypoint(int index, GeoPosition pos)
        {
            if (Waypoints.Count >= MaxWaypoints) return false;
            if (index < 0) index = 0;
            if (index > Waypoints.Count) index = Waypoints.Count;
            PushUndo();
            Waypoints.Insert(index, pos);
            BranchesCustomEdited = false;
            return true;
        }

        internal bool MoveWaypoint(int index, GeoPosition pos)
        {
            if (index < 0 || index >= Waypoints.Count) return false;
            PushUndo();
            Waypoints[index] = pos;
            BranchesCustomEdited = false;
            return true;
        }

        internal bool RemoveWaypoint(int index)
        {
            if (index < 0 || index >= Waypoints.Count) return false;
            PushUndo();
            Waypoints.RemoveAt(index);
            BranchesCustomEdited = false;
            return true;
        }

        internal void SetUnitTarget(ObjectBase targetObject, Vehicle contact, GeoPosition pos, string label)
        {
            PushUndo();
            HasTarget = true;
            TargetObject = targetObject;
            TargetContact = contact;
            TargetGeo = pos;
            TargetLabel = label;
            BranchesCustomEdited = false;
        }

        internal void SetGeoTarget(GeoPosition pos)
        {
            PushUndo();
            HasTarget = true;
            TargetObject = null;
            TargetContact = null;
            TargetGeo = pos;
            TargetLabel = FormatGeoLabel(pos);
            BranchesCustomEdited = false;
        }

        internal bool Clear()
        {
            if (Waypoints.Count == 0 && !HasTarget && AxisBranches.Count == 0) return false;
            PushUndo();
            Waypoints.Clear();
            AxisBranches.Clear();
            BranchesCustomEdited = false;
            HasTarget = false;
            TargetObject = null;
            TargetContact = null;
            TargetGeo = GeoPosition.zero;
            TargetLabel = null;
            HasPredictedLead = false;
            PredictedTargetGeo = GeoPosition.zero;
            PredictedLeadNmi = 0.0;
            TargetSpeedKnots = 0.0;
            TargetCourseDeg = 0.0;
            return true;
        }

        internal bool Undo()
        {
            if (UndoStack.Count == 0) return false;
            DraftSnapshot snap = UndoStack.Pop();
            Waypoints.Clear();
            for (int i = 0; i < snap.Waypoints.Count; i++) Waypoints.Add(snap.Waypoints[i]);
            HasTarget = snap.HasTarget;
            TargetGeo = snap.TargetGeo;
            TargetObject = snap.TargetObject;
            TargetContact = snap.TargetContact;
            TargetLabel = snap.TargetLabel;
            AxisCount = snap.AxisCount;
            IpRadiusNmi = snap.IpRadiusNmi;
            SectorArcDeg = snap.SectorArcDeg;
            SectorRotationDeg = snap.SectorRotationDeg;
            BranchesCustomEdited = snap.BranchesCustomEdited;
            AxisBranches.Clear();
            List<List<GeoPosition>> restored = DraftSnapshot.CloneBranches(snap.AxisBranches);
            for (int i = 0; i < restored.Count; i++) AxisBranches.Add(restored[i]);
            return true;
        }

        internal static string FormatGeoLabel(GeoPosition pos)
        {
            string ns = pos.Latitude >= 0.0 ? "N" : "S";
            string ew = pos.Longitude >= 0.0 ? "E" : "W";
            return string.Format(
                CultureInfo.InvariantCulture,
                "{0:0.00}\u00B0{1}, {2:0.00}\u00B0{3}",
                Math.Abs(pos.Latitude), ns, Math.Abs(pos.Longitude), ew);
        }
    }

    internal sealed class LauncherAmmoKey : IEquatable<LauncherAmmoKey>
    {
        internal readonly object ShipKey;
        internal readonly string AmmoId;

        internal LauncherAmmoKey(object shipKey, string ammoId)
        {
            ShipKey = shipKey;
            AmmoId = ammoId ?? string.Empty;
        }

        public bool Equals(LauncherAmmoKey other)
        {
            if (ReferenceEquals(other, null)) return false;
            return ReferenceEquals(ShipKey, other.ShipKey) &&
                   StringComparer.OrdinalIgnoreCase.Equals(AmmoId, other.AmmoId);
        }

        public override bool Equals(object obj)
        {
            return Equals(obj as LauncherAmmoKey);
        }

        public override int GetHashCode()
        {
            int h1 = ShipKey != null ? RuntimeHelpers.GetHashCode(ShipKey) : 0;
            int h2 = StringComparer.OrdinalIgnoreCase.GetHashCode(AmmoId);
            return (h1 * 397) ^ h2;
        }
    }

    internal sealed class StrikeTargetSlot
    {
        internal const string AllMixAmmoId = "*";

        internal readonly RouteDraft Draft = new RouteDraft();
        internal readonly HashSet<LauncherAmmoKey> CheckedEntries = new HashSet<LauncherAmmoKey>();
        internal readonly Dictionary<LauncherAmmoKey, int> SalvoByEntry = new Dictionary<LauncherAmmoKey, int>();
        internal string SelectedAmmoId = AllMixAmmoId;
        internal bool SelectionPinned;

        internal int GetSalvoFor(LauncherAmmoKey key, int maxAvailable)
        {
            int val;
            if (!SalvoByEntry.TryGetValue(key, out val) || val < 1) val = 1;
            if (maxAvailable > 0 && val > maxAvailable) val = maxAvailable;
            SalvoByEntry[key] = val;
            return val;
        }

        internal int GetRawReservedSalvo(LauncherAmmoKey key)
        {
            if (key == null || !CheckedEntries.Contains(key)) return 0;
            int val;
            return (SalvoByEntry.TryGetValue(key, out val) && val > 0) ? val : 1;
        }
    }

    internal sealed class StrikePackage
    {
        internal const int MaxTargets = 20;
        internal readonly List<StrikeTargetSlot> Slots = new List<StrikeTargetSlot>();
        internal int ActiveIndex;
        internal bool TotSyncEnabled = true;
        internal double TotSpacingSeconds = 4.0;
        internal bool ShowGhostRoutes = true;
        internal bool ShowActiveFlightRoutes = true;

        internal void CycleTotMode()
        {
            if (TotSyncEnabled && TotSpacingSeconds >= 2.0 && TotSpacingSeconds < 6.0)
            {
                TotSpacingSeconds = 8.0;
            }
            else if (TotSyncEnabled && TotSpacingSeconds >= 6.0)
            {
                TotSpacingSeconds = 0.0;
            }
            else if (TotSyncEnabled && TotSpacingSeconds < 2.0)
            {
                TotSyncEnabled = false;
                TotSpacingSeconds = 4.0;
            }
            else
            {
                TotSyncEnabled = true;
                TotSpacingSeconds = 4.0;
            }
        }

        internal StrikePackage()
        {
            Slots.Add(new StrikeTargetSlot());
            ActiveIndex = 0;
        }

        internal StrikeTargetSlot ActiveSlot
        {
            get
            {
                if (Slots.Count == 0) Slots.Add(new StrikeTargetSlot());
                if (ActiveIndex < 0) ActiveIndex = 0;
                if (ActiveIndex >= Slots.Count) ActiveIndex = Slots.Count - 1;
                return Slots[ActiveIndex];
            }
        }

        internal bool AddSlot()
        {
            if (Slots.Count >= MaxTargets) return false;
            StrikeTargetSlot prev = ActiveSlot;
            var next = new StrikeTargetSlot
            {
                SelectedAmmoId = prev != null ? prev.SelectedAmmoId : StrikeTargetSlot.AllMixAmmoId,
                SelectionPinned = true
            };
            if (prev != null)
            {
                next.Draft.AxisCount = prev.Draft.AxisCount;
                next.Draft.IpRadiusNmi = prev.Draft.IpRadiusNmi;
                next.Draft.SectorArcDeg = prev.Draft.SectorArcDeg;
                next.Draft.SectorRotationDeg = prev.Draft.SectorRotationDeg;
                next.Draft.LrasmAutoSelect = prev.Draft.LrasmAutoSelect;
            }
            Slots.Add(next);
            ActiveIndex = Slots.Count - 1;
            return true;
        }

        internal bool RemoveSlot(int index)
        {
            if (Slots.Count <= 1 || index < 0 || index >= Slots.Count) return false;
            Slots.RemoveAt(index);
            if (ActiveIndex >= Slots.Count) ActiveIndex = Slots.Count - 1;
            return true;
        }

        internal void BuildReservedTotals(Dictionary<LauncherAmmoKey, int> totals)
        {
            totals.Clear();
            for (int i = 0; i < Slots.Count; i++)
            {
                StrikeTargetSlot s = Slots[i];
                foreach (LauncherAmmoKey key in s.CheckedEntries)
                {
                    int salvo;
                    if (!s.SalvoByEntry.TryGetValue(key, out salvo) || salvo <= 0) salvo = 1;
                    int prev;
                    totals.TryGetValue(key, out prev);
                    totals[key] = prev + salvo;
                }
            }
        }

        internal int GetReservedAmmoOnOtherSlots(int excludeSlotIndex, object shipKey, string ammoId)
        {
            if (shipKey == null || string.IsNullOrEmpty(ammoId)) return 0;
            var lookup = new LauncherAmmoKey(shipKey, ammoId);
            int sum = 0;
            for (int i = 0; i < Slots.Count; i++)
            {
                if (i == excludeSlotIndex) continue;
                StrikeTargetSlot s = Slots[i];
                if (!s.CheckedEntries.Contains(lookup)) continue;
                int salvo;
                if (s.SalvoByEntry.TryGetValue(lookup, out salvo) && salvo > 0) sum += salvo;
                else sum += 1;
            }
            return sum;
        }
    }

    internal static class RouteRegistry
    {
        private static readonly object Sync = new object();
        private static ConditionalWeakTable<EngageTask, TaskRouteBinding> taskRoutes =
            new ConditionalWeakTable<EngageTask, TaskRouteBinding>();
        private static readonly Dictionary<int, TaskRouteBinding> taskRoutesByUid =
            new Dictionary<int, TaskRouteBinding>();
        private static volatile ConditionalWeakTable<Missile, ActiveMissileRoute> missileRoutes =
            new ConditionalWeakTable<Missile, ActiveMissileRoute>();
        private static volatile int hasAnyMissileRoutes;
        private static readonly List<WeakReference> activeMissileRefs = new List<WeakReference>();
        private static readonly Dictionary<object, RouteDraft> draftsByUnit = new Dictionary<object, RouteDraft>();
        private static StrikePackage strikePackage = new StrikePackage();

        internal static void ResetAll()
        {
            lock (Sync)
            {
                taskRoutes = new ConditionalWeakTable<EngageTask, TaskRouteBinding>();
                taskRoutesByUid.Clear();
                missileRoutes = new ConditionalWeakTable<Missile, ActiveMissileRoute>();
                hasAnyMissileRoutes = 0;
                activeMissileRefs.Clear();
                draftsByUnit.Clear();
                strikePackage = new StrikePackage();
            }
        }

        internal static StrikePackage GetStrikePackage()
        {
            lock (Sync)
            {
                if (strikePackage == null) strikePackage = new StrikePackage();
                return strikePackage;
            }
        }

        internal static RouteDraft GetSharedDraft()
        {
            return GetStrikePackage().ActiveSlot.Draft;
        }

        internal static RouteDraft GetOrCreateDraft(object launcherKey)
        {
            if (launcherKey == null) return null;
            lock (Sync)
            {
                RouteDraft draft;
                if (!draftsByUnit.TryGetValue(launcherKey, out draft))
                {
                    draft = new RouteDraft();
                    draftsByUnit.Add(launcherKey, draft);
                }
                return draft;
            }
        }

        internal static void BindTaskRoute(EngageTask task, IList<GeoPosition> waypoints)
        {
            BindTaskRoute(task, waypoints, 0.0, 0.0);
        }

        internal static void BindTaskRoute(EngageTask task, IList<GeoPosition> waypoints, double totArrivalTime)
        {
            BindTaskRoute(task, waypoints, totArrivalTime, 0.0);
        }

        internal static void BindTaskRoute(EngageTask task, IList<GeoPosition> waypoints, double totArrivalTime, double perShotSpacingSeconds)
        {
            BindTaskRoute(task, waypoints, totArrivalTime, perShotSpacingSeconds,
                waypoints != null ? waypoints.Count : 0, false, GeoPosition.zero);
        }

        internal static void BindTaskRoute(
            EngageTask task,
            IList<GeoPosition> waypoints,
            double totArrivalTime,
            double perShotSpacingSeconds,
            int branchStartIndex,
            bool hasAnchorTarget,
            GeoPosition anchorTargetGeo)
        {
            BindTaskRoute(task, waypoints, totArrivalTime, perShotSpacingSeconds,
                branchStartIndex, hasAnchorTarget, anchorTargetGeo,
                0, 0.0, false, 0.0, 0.0, 0.0, 0.0, true);
        }

        internal static void BindTaskRoute(
            EngageTask task,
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
            bool supportsMidCourseThrottle)
        {
            BindTaskRoute(
                task, waypoints, totArrivalTime, perShotSpacingSeconds, branchStartIndex, hasAnchorTarget, anchorTargetGeo,
                dynamicPackageId, axisBearingDeg, hasStandbyFlank, flankBearingDeg, flankRadiusNmi,
                ringRadiusNmi, totOffsetFromPackageSec, supportsMidCourseThrottle, false);
        }

        internal static void BindTaskRoute(
            EngageTask task,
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
            bool supportsMidCourseThrottle,
            bool lrasmAutoSelect)
        {
            if (task == null || ((waypoints == null || waypoints.Count == 0) && !lrasmAutoSelect)) return;
            var binding = new TaskRouteBinding(
                waypoints, totArrivalTime, perShotSpacingSeconds, branchStartIndex, hasAnchorTarget, anchorTargetGeo,
                dynamicPackageId, axisBearingDeg, hasStandbyFlank, flankBearingDeg, flankRadiusNmi,
                ringRadiusNmi, totOffsetFromPackageSec, supportsMidCourseThrottle, lrasmAutoSelect);
            lock (Sync)
            {
                taskRoutes.Remove(task);
                taskRoutes.Add(task, binding);
                if (task._uid > 0) taskRoutesByUid[task._uid] = binding;
            }
        }

        internal static bool TryGetTaskBinding(EngageTask task, out TaskRouteBinding binding)
        {
            binding = null;
            if (task == null) return false;
            lock (Sync)
            {
                if (taskRoutes.TryGetValue(task, out binding) && binding != null &&
                    (binding.Waypoints.Count > 0 || binding.LrasmAutoSelect))
                    return true;
                if (task._uid > 0 && taskRoutesByUid.TryGetValue(task._uid, out binding) &&
                    binding != null && (binding.Waypoints.Count > 0 || binding.LrasmAutoSelect))
                {
                    taskRoutes.Remove(task);
                    taskRoutes.Add(task, binding);
                    return true;
                }
            }
            return false;
        }

        internal static bool TryGetTaskRoute(EngageTask task, out List<GeoPosition> waypoints)
        {
            TaskRouteBinding binding;
            if (TryGetTaskBinding(task, out binding) && binding.Waypoints.Count > 0)
            {
                waypoints = binding.Waypoints;
                return true;
            }
            waypoints = null;
            return false;
        }

        internal static void BindMissileRoute(Missile missile, IList<GeoPosition> waypoints, GeoPosition launchAnchor, int startIndex)
        {
            BindMissileRoute(missile, waypoints, launchAnchor, startIndex, 0.0);
        }

        internal static void BindMissileRoute(Missile missile, IList<GeoPosition> waypoints, GeoPosition launchAnchor, int startIndex, double totArrivalTime)
        {
            BindMissileRoute(missile, waypoints, launchAnchor, startIndex, totArrivalTime,
                waypoints != null ? waypoints.Count : 0, false, GeoPosition.zero);
        }

        internal static ActiveMissileRoute BindMissileRoute(
            Missile missile,
            IList<GeoPosition> waypoints,
            GeoPosition launchAnchor,
            int startIndex,
            double totArrivalTime,
            int branchStartIndex,
            bool hasAnchorTarget,
            GeoPosition anchorTargetGeo)
        {
            return BindMissileRoute(
                missile, waypoints, launchAnchor, startIndex, totArrivalTime,
                branchStartIndex, hasAnchorTarget, anchorTargetGeo,
                0, 0.0, 0.0, 0.0, true, false);
        }

        internal static ActiveMissileRoute BindMissileRoute(
            Missile missile,
            IList<GeoPosition> waypoints,
            GeoPosition launchAnchor,
            int startIndex,
            double totArrivalTime,
            int branchStartIndex,
            bool hasAnchorTarget,
            GeoPosition anchorTargetGeo,
            int dynamicPackageId,
            double axisBearingDeg,
            double ringRadiusNmi,
            double totOffsetFromPackageSec,
            bool supportsMidCourseThrottle,
            bool terminalSprintLocked)
        {
            return BindMissileRoute(
                missile, waypoints, launchAnchor, startIndex, totArrivalTime,
                branchStartIndex, hasAnchorTarget, anchorTargetGeo,
                dynamicPackageId, axisBearingDeg, ringRadiusNmi, totOffsetFromPackageSec,
                supportsMidCourseThrottle, terminalSprintLocked, false);
        }

        internal static ActiveMissileRoute BindMissileRoute(
            Missile missile,
            IList<GeoPosition> waypoints,
            GeoPosition launchAnchor,
            int startIndex,
            double totArrivalTime,
            int branchStartIndex,
            bool hasAnchorTarget,
            GeoPosition anchorTargetGeo,
            int dynamicPackageId,
            double axisBearingDeg,
            double ringRadiusNmi,
            double totOffsetFromPackageSec,
            bool supportsMidCourseThrottle,
            bool terminalSprintLocked,
            bool lrasmAutoSelect)
        {
            if (missile == null || ((waypoints == null || waypoints.Count == 0) && !lrasmAutoSelect)) return null;
            var route = new ActiveMissileRoute(
                waypoints, launchAnchor, startIndex, totArrivalTime, branchStartIndex, hasAnchorTarget, anchorTargetGeo,
                dynamicPackageId, axisBearingDeg, ringRadiusNmi, totOffsetFromPackageSec,
                supportsMidCourseThrottle, terminalSprintLocked, lrasmAutoSelect);
            lock (Sync)
            {
                ConditionalWeakTable<Missile, ActiveMissileRoute> table = missileRoutes;
                table.Remove(missile);
                table.Add(missile, route);
                hasAnyMissileRoutes = 1;
                if (!route.Completed)
                {
                    PruneDeadRefsUnlocked();
                    bool exists = false;
                    for (int i = 0; i < activeMissileRefs.Count; i++)
                    {
                        if (ReferenceEquals(activeMissileRefs[i].Target, missile))
                        {
                            exists = true;
                            break;
                        }
                    }
                    if (!exists) activeMissileRefs.Add(new WeakReference(missile));
                }
            }
            return route;
        }

        internal static bool IsMissileAliveSafe(Missile m)
        {
            if (m == null || m.IsDestroyed) return false;
            try
            {
                return m.isActiveAndEnabled;
            }
            catch
            {
                // Offline headless unit tests instantiate uninitialized Missile stubs without Unity's native engine.
                return true;
            }
        }

        internal static void ReleaseDeadMissile(Missile missile)
        {
            if (missile == null || hasAnyMissileRoutes == 0) return;
            lock (Sync)
            {
                ActiveMissileRoute r;
                if (missileRoutes.TryGetValue(missile, out r) && r != null)
                {
                    r.Completed = true;
                    r.HasCachedVirtualTarget = false;
                    if (r.DisplayPolylineScratch != null) r.DisplayPolylineScratch.Clear();
                }
                missileRoutes.Remove(missile);
                for (int i = activeMissileRefs.Count - 1; i >= 0; i--)
                {
                    object target = activeMissileRefs[i].Target;
                    if (target == null || ReferenceEquals(target, missile))
                    {
                        int last = activeMissileRefs.Count - 1;
                        if (i != last) activeMissileRefs[i] = activeMissileRefs[last];
                        activeMissileRefs.RemoveAt(last);
                    }
                }
            }
        }

        internal static bool TryGetMissileRoute(Missile missile, out ActiveMissileRoute route)
        {
            route = null;
            if (missile == null || hasAnyMissileRoutes == 0) return false;
            ConditionalWeakTable<Missile, ActiveMissileRoute> table = missileRoutes;
            return table != null && table.TryGetValue(missile, out route) && route != null;
        }

        internal static int ActiveMissileRefCount
        {
            get
            {
                if (hasAnyMissileRoutes == 0) return 0;
                lock (Sync) return activeMissileRefs.Count;
            }
        }

        internal static void CollectActiveMissiles(List<KeyValuePair<Missile, ActiveMissileRoute>> output)
        {
            output.Clear();
            lock (Sync)
            {
                for (int i = activeMissileRefs.Count - 1; i >= 0; i--)
                {
                    Missile m = activeMissileRefs[i].Target as Missile;
                    ActiveMissileRoute r;
                    if (!IsMissileAliveSafe(m) || !missileRoutes.TryGetValue(m, out r) || r == null || !r.HasActiveIntermediate)
                    {
                        int last = activeMissileRefs.Count - 1;
                        if (i != last) activeMissileRefs[i] = activeMissileRefs[last];
                        activeMissileRefs.RemoveAt(last);
                        continue;
                    }
                    output.Add(new KeyValuePair<Missile, ActiveMissileRoute>(m, r));
                }
            }
        }

        private static void PruneDeadRefsUnlocked()
        {
            for (int i = activeMissileRefs.Count - 1; i >= 0; i--)
            {
                Missile m = activeMissileRefs[i].Target as Missile;
                ActiveMissileRoute r;
                if (!IsMissileAliveSafe(m) || !missileRoutes.TryGetValue(m, out r) || r == null || r.Completed)
                {
                    int last = activeMissileRefs.Count - 1;
                    if (i != last) activeMissileRefs[i] = activeMissileRefs[last];
                    activeMissileRefs.RemoveAt(last);
                }
            }
        }
    }
}
