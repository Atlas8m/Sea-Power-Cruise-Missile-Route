using System;
using System.Collections.Generic;
using MapControl;
using Noesis;
using SeaPower;

namespace MissileRoutePlanner
{
    internal delegate bool ProjectGeoPoint(GeoPosition location, out Point pixel);

    internal struct FeederLeg
    {
        internal readonly GeoPosition Origin;
        internal readonly GeoPosition Destination;
        internal readonly bool HasExplicitDestination;
        internal readonly bool Invalid;
        internal readonly int AxisIndex;
        internal readonly bool HasDogleg;
        internal readonly GeoPosition DoglegPoint;

        internal FeederLeg(GeoPosition origin, bool invalid)
        {
            Origin = origin;
            Destination = GeoPosition.zero;
            HasExplicitDestination = false;
            Invalid = invalid;
            AxisIndex = -1;
            HasDogleg = false;
            DoglegPoint = GeoPosition.zero;
        }

        internal FeederLeg(GeoPosition origin, GeoPosition destination, bool invalid, int axisIndex)
            : this(origin, destination, invalid, axisIndex, false, GeoPosition.zero)
        {
        }

        internal FeederLeg(
            GeoPosition origin,
            GeoPosition destination,
            bool invalid,
            int axisIndex,
            bool hasDogleg,
            GeoPosition doglegPoint)
        {
            Origin = origin;
            Destination = destination;
            HasExplicitDestination = true;
            Invalid = invalid;
            AxisIndex = axisIndex;
            HasDogleg = hasDogleg;
            DoglegPoint = doglegPoint;
        }
    }

    internal sealed class GhostDraftOverlay
    {
        internal readonly RouteDraft Draft;
        internal readonly List<FeederLeg> Feeders;

        internal GhostDraftOverlay(RouteDraft draft, List<FeederLeg> feeders)
        {
            Draft = draft;
            Feeders = feeders;
        }
    }

    internal sealed class ActiveMissileOverlay
    {
        internal readonly GeoPosition MissilePosition;
        internal readonly IList<GeoPosition> Waypoints;
        internal readonly int StartIndex;
        internal readonly GeoPosition FinalTarget;

        internal ActiveMissileOverlay(GeoPosition missilePosition, List<GeoPosition> remainingWaypoints, GeoPosition finalTarget)
            : this(missilePosition, remainingWaypoints, 0, finalTarget)
        {
        }

        internal ActiveMissileOverlay(GeoPosition missilePosition, IList<GeoPosition> waypoints, int startIndex, GeoPosition finalTarget)
        {
            MissilePosition = missilePosition;
            Waypoints = waypoints;
            StartIndex = startIndex < 0 ? 0 : startIndex;
            FinalTarget = finalTarget;
        }

        internal int RemainingCount
        {
            get
            {
                if (Waypoints == null || StartIndex >= Waypoints.Count) return 0;
                return Waypoints.Count - StartIndex;
            }
        }

        internal GeoPosition GetRemainingWaypoint(int offset)
        {
            return Waypoints[StartIndex + offset];
        }
    }

    internal sealed class PlannerArtwork
    {
        internal const float WaypointHitRadiusPx = 16f;
        internal const float SegmentHitRadiusPx = 9f;
        internal const int MaxMissilesPerChunk = 24;
        internal const int LightweightActiveThreshold = 96;
        internal const int MaxGhostTargetsPerChunk = 6;
        private const float ViewportClipMargin = 64f;

        private struct StrokeCursor
        {
            internal bool HasPrev;
            internal Point PrevRaw;
            internal bool PenDown;
            internal Point LastClipped;
        }

        private readonly MapBase map;
        private readonly Grid layer = new Grid { IsHitTestVisible = false, ClipToBounds = true };
        private readonly Grid activeOutlineLayer = new Grid { IsHitTestVisible = false };
        private readonly Grid activePathLayer = new Grid { IsHitTestVisible = false };
        private readonly Path activeFlightOutline = MakePath(35, 58, 66, 3.2f);
        private readonly Path activeFlightPath = MakePath(248, 179, 86, 1.6f);
        private readonly List<Path> activeOutlineChunks = new List<Path>();
        private readonly List<Path> activePathChunks = new List<Path>();
        private readonly HashSet<long> drawnActiveDiamonds = new HashSet<long>();
        private readonly HashSet<long> drawnActiveSegments = new HashSet<long>();
        private readonly List<ActiveMissileOverlay> validActiveScratch = new List<ActiveMissileOverlay>();
        private bool activeCleared;
        private bool draftCleared;
        internal int LastActiveRenderedSegments;
        internal bool LastActiveUsedLightweightMode;

        private readonly Grid ghostRouteLayer = new Grid { IsHitTestVisible = false };
        private readonly Path ghostRoutePath = MakePath(112, 152, 162, 1.5f);
        private readonly List<Path> ghostRouteChunks = new List<Path>();
        private readonly Path ghostTargetPath = MakePath(180, 152, 108, 1.5f);
        private readonly Path draftFeederOutline = MakePath(18, 34, 42, 3.4f);
        private readonly Path draftFeeder = MakePath(70, 192, 178, 1.8f);
        private readonly Path draftOutline = MakePath(18, 34, 42, 4.2f);
        private readonly Path draftPath = MakePath(91, 226, 208, 2.4f);
        private readonly Path branchOutline = MakePath(18, 34, 42, 3.8f);
        private readonly Path[] branchPaths = new Path[]
        {
            MakePath(91, 226, 208, 2.2f),  // Axis 1: Cyan
            MakePath(245, 184, 86, 2.2f),  // Axis 2: Amber
            MakePath(224, 133, 232, 2.2f), // Axis 3: Orchid
            MakePath(140, 224, 108, 2.2f), // Axis 4: Lime
            MakePath(110, 184, 250, 2.2f), // Axis 5: Sky Blue
            MakePath(248, 138, 114, 2.2f), // Axis 6: Coral
            MakePath(244, 232, 108, 2.2f), // Axis 7: Lemon
            MakePath(168, 156, 248, 2.2f)  // Axis 8: Periwinkle
        };
        private readonly Path draftOverRange = MakePath(236, 94, 86, 2.6f);
        private readonly Path highlightNode = MakePath(255, 245, 190, 2.6f);
        private readonly Path leadTargetPath = MakePath(252, 206, 112, 1.6f);
        private readonly Path targetCross = MakePath(252, 183, 94, 2.2f);
        internal readonly ProjectGeoPoint Project;

        internal PlannerArtwork(MapBase map)
        {
            this.map = map;
            Project = map.TryLocationToView;

            activeOutlineChunks.Add(activeFlightOutline);
            activePathChunks.Add(activeFlightPath);
            activeOutlineLayer.Children.Add(activeFlightOutline);
            activePathLayer.Children.Add(activeFlightPath);
            ghostRouteChunks.Add(ghostRoutePath);
            ghostRouteLayer.Children.Add(ghostRoutePath);

            layer.Children.Add(activeOutlineLayer);
            layer.Children.Add(activePathLayer);
            layer.Children.Add(ghostRouteLayer);
            layer.Children.Add(ghostTargetPath);
            layer.Children.Add(draftFeederOutline);
            layer.Children.Add(draftFeeder);
            layer.Children.Add(branchOutline);
            for (int i = 0; i < branchPaths.Length; i++) layer.Children.Add(branchPaths[i]);
            layer.Children.Add(draftOutline);
            layer.Children.Add(draftPath);
            layer.Children.Add(draftOverRange);
            layer.Children.Add(highlightNode);
            layer.Children.Add(leadTargetPath);
            layer.Children.Add(targetCross);
            Panel.SetZIndex(layer, 2010);
            map.Children.Add(layer);
        }

        internal void Detach()
        {
            map.Children.Remove(layer);
        }

        private static Path MakePath(byte r, byte g, byte b, float width)
        {
            var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
            if (brush.CanFreeze) brush.Freeze();
            return new Path
            {
                Stroke = brush,
                StrokeThickness = width,
                StrokeLineJoin = PenLineJoin.Bevel,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                Stretch = Stretch.None,
                IsHitTestVisible = false
            };
        }

        private static StreamGeometry MakeEmptyFrozenGeometry()
        {
            var g = new StreamGeometry();
            if (g.CanFreeze) g.Freeze();
            return g;
        }

        private static void FreezeGeometry(StreamGeometry g)
        {
            if (g != null && g.CanFreeze) g.Freeze();
        }

        private void EnsureActiveChunkCount(int needed)
        {
            if (needed < 1) needed = 1;
            while (activePathChunks.Count < needed)
            {
                Path outline = MakePath(35, 58, 66, 3.2f);
                Path fill = MakePath(248, 179, 86, 1.6f);
                activeOutlineChunks.Add(outline);
                activePathChunks.Add(fill);
                activeOutlineLayer.Children.Add(outline);
                activePathLayer.Children.Add(fill);
            }
        }

        private void EnsureGhostChunkCount(int needed)
        {
            if (needed < 1) needed = 1;
            while (ghostRouteChunks.Count < needed)
            {
                Path chunk = MakePath(112, 152, 162, 1.5f);
                ghostRouteChunks.Add(chunk);
                ghostRouteLayer.Children.Add(chunk);
            }
        }

        internal static int PickWaypoint(IList<GeoPosition> points, Point pointer, ProjectGeoPoint project)
        {
            if (points == null || points.Count == 0) return -1;
            int closest = -1;
            float limit = WaypointHitRadiusPx * WaypointHitRadiusPx;
            for (int i = 0; i < points.Count; i++)
            {
                Point pixel;
                if (!project(points[i], out pixel)) continue;
                float dx = pixel.X - pointer.X;
                float dy = pixel.Y - pointer.Y;
                float d2 = dx * dx + dy * dy;
                if (d2 <= limit)
                {
                    closest = i;
                    limit = d2;
                }
            }
            return closest;
        }

        internal static bool PickBranchWaypoint(
            IList<List<GeoPosition>> branches,
            Point pointer,
            ProjectGeoPoint project,
            out int axisIndex,
            out int nodeIndex)
        {
            axisIndex = -1;
            nodeIndex = -1;
            if (branches == null || branches.Count <= 1) return false;
            float limit = WaypointHitRadiusPx * WaypointHitRadiusPx;
            for (int a = 0; a < branches.Count; a++)
            {
                List<GeoPosition> br = branches[a];
                if (br == null) continue;
                for (int n = 0; n < br.Count; n++)
                {
                    Point pixel;
                    if (!project(br[n], out pixel)) continue;
                    float dx = pixel.X - pointer.X;
                    float dy = pixel.Y - pointer.Y;
                    float d2 = dx * dx + dy * dy;
                    if (d2 <= limit)
                    {
                        limit = d2;
                        axisIndex = a;
                        nodeIndex = n;
                    }
                }
            }
            return axisIndex >= 0;
        }

        internal static int PickSegmentInsertIndex(
            GeoPosition? launcherPos,
            IList<GeoPosition> waypoints,
            GeoPosition? targetPos,
            Point pointer,
            ProjectGeoPoint project)
        {
            IList<FeederLeg> feeders = launcherPos.HasValue
                ? (IList<FeederLeg>)new FeederLeg[] { new FeederLeg(launcherPos.Value, false) }
                : null;
            return PickSegmentInsertIndex(feeders, waypoints, targetPos, pointer, project);
        }

        internal static int PickSegmentInsertIndex(
            IList<FeederLeg> feeders,
            IList<GeoPosition> waypoints,
            GeoPosition? targetPos,
            Point pointer,
            ProjectGeoPoint project)
        {
            if (waypoints == null || waypoints.Count == 0) return -1;
            float bestDistSq = SegmentHitRadiusPx * SegmentHitRadiusPx;
            int bestInsertIndex = -1;

            if (feeders != null)
            {
                for (int f = 0; f < feeders.Count; f++)
                {
                    float d2 = PointToSegmentDistSq(feeders[f].Origin, waypoints[0], pointer, project);
                    if (d2 <= bestDistSq)
                    {
                        bestDistSq = d2;
                        bestInsertIndex = 0;
                    }
                }
            }

            for (int i = 0; i < waypoints.Count - 1; i++)
            {
                float d2 = PointToSegmentDistSq(waypoints[i], waypoints[i + 1], pointer, project);
                if (d2 <= bestDistSq)
                {
                    bestDistSq = d2;
                    bestInsertIndex = i + 1;
                }
            }

            if (targetPos.HasValue)
            {
                float d2 = PointToSegmentDistSq(waypoints[waypoints.Count - 1], targetPos.Value, pointer, project);
                if (d2 <= bestDistSq)
                {
                    bestDistSq = d2;
                    bestInsertIndex = waypoints.Count;
                }
            }

            return bestInsertIndex;
        }

        private static float PointToSegmentDistSq(
            GeoPosition a,
            GeoPosition b,
            Point p,
            ProjectGeoPoint project)
        {
            Point pa, pb;
            if (!project(a, out pa) || !project(b, out pb)) return float.MaxValue;
            float vx = pb.X - pa.X;
            float vy = pb.Y - pa.Y;
            float lenSq = vx * vx + vy * vy;
            if (lenSq < 16f) return float.MaxValue;

            float t = ((p.X - pa.X) * vx + (p.Y - pa.Y) * vy) / lenSq;
            if (t <= 0.08f || t >= 0.92f) return float.MaxValue;
            float cx = pa.X + t * vx;
            float cy = pa.Y + t * vy;
            float dx = p.X - cx;
            float dy = p.Y - cy;
            return dx * dx + dy * dy;
        }

        internal void Draw(
            IList<FeederLeg> feeders,
            RouteDraft draft,
            IList<GhostDraftOverlay> ghostDrafts,
            bool showDraft,
            bool trunkOverRange,
            int draggedIndex,
            int hoveredIndex,
            int draggedAxis,
            int draggedBranchNode,
            int hoveredAxis,
            int hoveredBranchNode,
            GeoPosition? dragPos,
            IList<ActiveMissileOverlay> activeMissiles)
        {
            DrawActiveFlightsOnly(activeMissiles, true);
            DrawDraftOnly(
                feeders,
                draft,
                ghostDrafts,
                showDraft,
                trunkOverRange,
                draggedIndex,
                hoveredIndex,
                draggedAxis,
                draggedBranchNode,
                hoveredAxis,
                hoveredBranchNode,
                dragPos);
        }

        internal void DrawDraftOnly(
            IList<FeederLeg> feeders,
            RouteDraft draft,
            IList<GhostDraftOverlay> ghostDrafts,
            bool showDraft,
            bool trunkOverRange,
            int draggedIndex,
            int hoveredIndex,
            int draggedAxis,
            int draggedBranchNode,
            int hoveredAxis,
            int hoveredBranchNode,
            GeoPosition? dragPos)
        {
            bool hasDraftContent = showDraft && draft != null && (draft.Waypoints.Count > 0 || draft.HasTarget);
            bool hasGhostContent = showDraft && ghostDrafts != null && ghostDrafts.Count > 0;
            if (!hasDraftContent && !hasGhostContent)
            {
                if (draftCleared) return;
                ClearDraftLayers();
                draftCleared = true;
                return;
            }
            draftCleared = false;
            DrawGhostOverlays(ghostDrafts, showDraft);

            var feederOutlineGeom = new StreamGeometry();
            var feederGeom = new StreamGeometry();
            var draftOutlineGeom = new StreamGeometry();
            var draftGeom = new StreamGeometry();
            var branchOutlineGeom = new StreamGeometry();
            var branchGeoms = new StreamGeometry[branchPaths.Length];
            var branchPens = new StreamGeometryContext[branchPaths.Length];
            for (int i = 0; i < branchPaths.Length; i++)
            {
                branchGeoms[i] = new StreamGeometry();
                branchPens[i] = branchGeoms[i].Open();
            }
            var overRangeGeom = new StreamGeometry();
            var highlightGeom = new StreamGeometry();
            var leadTargetGeom = new StreamGeometry();
            var targetGeom = new StreamGeometry();

            try
            {
                using (var feederOutlinePen = feederOutlineGeom.Open())
                using (var feederPen = feederGeom.Open())
                using (var draftOutlinePen = draftOutlineGeom.Open())
                using (var draftPen = draftGeom.Open())
                using (var brOutlinePen = branchOutlineGeom.Open())
                using (var overPen = overRangeGeom.Open())
                using (var hiPen = highlightGeom.Open())
                using (var leadPen = leadTargetGeom.Open())
                using (var targetPen = targetGeom.Open())
                {
                    // Render active target tab in full color.
                    if (showDraft && draft != null && (draft.Waypoints.Count > 0 || draft.HasTarget))
                    {
                        GeoPosition targetPos;
                        bool hasTarget = draft.TryGetCurrentTargetGeo(out targetPos);
                        bool hasLead = hasTarget && draft.HasPredictedLead && draft.PredictedLeadNmi >= 0.5;
                        GeoPosition aimPos = hasLead ? draft.PredictedTargetGeo : targetPos;
                        bool hasBranches = hasTarget && draft.AxisBranches.Count > 1;

                        GeoPosition? firstTrunkAnchor = null;
                        if (draft.Waypoints.Count > 0)
                            firstTrunkAnchor = (draggedIndex == 0 && dragPos.HasValue) ? dragPos.Value : draft.Waypoints[0];
                        else if (hasTarget)
                            firstTrunkAnchor = aimPos;

                        if (feeders != null)
                        {
                            for (int f = 0; f < feeders.Count; f++)
                            {
                                GeoPosition dest;
                                if (feeders[f].HasExplicitDestination)
                                {
                                    dest = feeders[f].Destination;
                                    if (draggedAxis >= 0 && draggedAxis == feeders[f].AxisIndex &&
                                        draggedBranchNode == 0 && draft.Waypoints.Count == 0 && dragPos.HasValue)
                                    {
                                        dest = dragPos.Value;
                                    }
                                    else if (draggedIndex == 0 && draft.Waypoints.Count > 0 && dragPos.HasValue)
                                    {
                                        dest = dragPos.Value;
                                    }
                                }
                                else if (firstTrunkAnchor.HasValue)
                                {
                                    dest = firstTrunkAnchor.Value;
                                }
                                else
                                {
                                    continue;
                                }

                                var fc = new StrokeCursor();
                                if (feeders[f].Invalid)
                                {
                                    AdvanceStroke(feederOutlinePen, overPen, feeders[f].Origin, ref fc);
                                    if (feeders[f].HasDogleg) AdvanceStroke(feederOutlinePen, overPen, feeders[f].DoglegPoint, ref fc);
                                    AdvanceStroke(feederOutlinePen, overPen, dest, ref fc);
                                }
                                else
                                {
                                    AdvanceStroke(feederOutlinePen, feederPen, feeders[f].Origin, ref fc);
                                    if (feeders[f].HasDogleg)
                                    {
                                        AdvanceStroke(feederOutlinePen, feederPen, feeders[f].DoglegPoint, ref fc);
                                        Diamond(feederOutlinePen, feederPen, feeders[f].DoglegPoint, 4.0f);
                                    }
                                    AdvanceStroke(feederOutlinePen, feederPen, dest, ref fc);
                                }
                            }
                        }

                        StreamGeometryContext trunkPen = trunkOverRange ? overPen : draftPen;
                        var trunkCur = new StrokeCursor();
                        GeoPosition? lastTrunkPt = null;
                        for (int i = 0; i < draft.Waypoints.Count; i++)
                        {
                            GeoPosition pt = (i == draggedIndex && dragPos.HasValue) ? dragPos.Value : draft.Waypoints[i];
                            AdvanceStroke(draftOutlinePen, trunkPen, pt, ref trunkCur);
                            lastTrunkPt = pt;
                        }

                        if (hasTarget && !hasBranches && draft.Waypoints.Count > 0)
                        {
                            AdvanceStroke(draftOutlinePen, trunkPen, aimPos, ref trunkCur);
                        }

                        if (hasBranches)
                        {
                            for (int a = 0; a < draft.AxisBranches.Count; a++)
                            {
                                List<GeoPosition> br = draft.AxisBranches[a];
                                if (br == null || br.Count == 0) continue;
                                StreamGeometryContext bPen = branchPens[a % branchPens.Length];
                                var bc = new StrokeCursor();

                                if (lastTrunkPt.HasValue)
                                {
                                    AdvanceStroke(brOutlinePen, bPen, lastTrunkPt.Value, ref bc);
                                }

                                for (int n = 0; n < br.Count; n++)
                                {
                                    GeoPosition pt = (a == draggedAxis && n == draggedBranchNode && dragPos.HasValue)
                                        ? dragPos.Value
                                        : br[n];
                                    AdvanceStroke(brOutlinePen, bPen, pt, ref bc);
                                }
                                AdvanceStroke(brOutlinePen, bPen, aimPos, ref bc);

                                for (int n = 0; n < br.Count; n++)
                                {
                                    GeoPosition pt = (a == draggedAxis && n == draggedBranchNode && dragPos.HasValue)
                                        ? dragPos.Value
                                        : br[n];
                                    bool active = (a == draggedAxis && n == draggedBranchNode) ||
                                        (draggedIndex < 0 && draggedAxis < 0 && a == hoveredAxis && n == hoveredBranchNode);
                                    Diamond(brOutlinePen, bPen, pt, active ? 6.6f : 4.8f);
                                    if (active) Diamond(hiPen, null, pt, 8.2f);
                                }
                            }
                        }

                        if (hasTarget)
                        {
                            if (hasLead)
                            {
                                var lc = new StrokeCursor();
                                AdvanceStroke(leadPen, null, targetPos, ref lc);
                                AdvanceStroke(leadPen, null, aimPos, ref lc);
                                Diamond(leadPen, null, targetPos, 4.5f);
                            }
                            Crosshair(targetPen, aimPos, 7.0f);
                        }

                        for (int i = 0; i < draft.Waypoints.Count; i++)
                        {
                            GeoPosition pt = (i == draggedIndex && dragPos.HasValue) ? dragPos.Value : draft.Waypoints[i];
                            bool active = (i == draggedIndex) ||
                                (draggedIndex < 0 && draggedAxis < 0 && i == hoveredIndex);
                            Diamond(draftOutlinePen, trunkPen, pt, active ? 6.8f : 5.2f);
                            if (active) Diamond(hiPen, null, pt, 8.2f);
                        }
                    }
                }
            }
            finally
            {
                for (int i = 0; i < branchPens.Length; i++) branchPens[i].Dispose();
            }

            FreezeGeometry(feederOutlineGeom);
            FreezeGeometry(feederGeom);
            FreezeGeometry(branchOutlineGeom);
            for (int i = 0; i < branchGeoms.Length; i++) FreezeGeometry(branchGeoms[i]);
            FreezeGeometry(draftOutlineGeom);
            FreezeGeometry(draftGeom);
            FreezeGeometry(overRangeGeom);
            FreezeGeometry(highlightGeom);
            FreezeGeometry(leadTargetGeom);
            FreezeGeometry(targetGeom);

            draftFeederOutline.Data = feederOutlineGeom;
            draftFeeder.Data = feederGeom;
            branchOutline.Data = branchOutlineGeom;
            for (int i = 0; i < branchPaths.Length; i++) branchPaths[i].Data = branchGeoms[i];
            draftOutline.Data = draftOutlineGeom;
            draftPath.Data = draftGeom;
            draftOverRange.Data = overRangeGeom;
            highlightNode.Data = highlightGeom;
            leadTargetPath.Data = leadTargetGeom;
            targetCross.Data = targetGeom;
        }

        private void ClearDraftLayers()
        {
            StreamGeometry empty = MakeEmptyFrozenGeometry();
            ghostRouteChunks[0].Data = empty;
            ghostRouteChunks[0].Visibility = Visibility.Visible;
            for (int c = 1; c < ghostRouteChunks.Count; c++)
            {
                ghostRouteChunks[c].Data = null;
                ghostRouteChunks[c].Visibility = Visibility.Collapsed;
            }
            ghostTargetPath.Data = empty;
            draftFeederOutline.Data = empty;
            draftFeeder.Data = empty;
            branchOutline.Data = empty;
            for (int i = 0; i < branchPaths.Length; i++) branchPaths[i].Data = empty;
            draftOutline.Data = empty;
            draftPath.Data = empty;
            draftOverRange.Data = empty;
            highlightNode.Data = empty;
            leadTargetPath.Data = empty;
            targetCross.Data = empty;
        }

        private void DrawGhostOverlays(IList<GhostDraftOverlay> ghostDrafts, bool showDraft)
        {
            if (!showDraft || ghostDrafts == null || ghostDrafts.Count == 0)
            {
                ghostRouteChunks[0].Data = MakeEmptyFrozenGeometry();
                ghostRouteChunks[0].Visibility = Visibility.Visible;
                for (int c = 1; c < ghostRouteChunks.Count; c++)
                {
                    ghostRouteChunks[c].Data = null;
                    ghostRouteChunks[c].Visibility = Visibility.Collapsed;
                }
                ghostTargetPath.Data = MakeEmptyFrozenGeometry();
                return;
            }

            // Chunk inactive target ghosts into <= 6 targets per dedicated frozen StreamGeometry
            // so even 19 inactive 8-axis targets never stress NoesisGUI's single-geometry tessellator.
            int chunkCount = (ghostDrafts.Count + MaxGhostTargetsPerChunk - 1) / MaxGhostTargetsPerChunk;
            EnsureGhostChunkCount(chunkCount);

            var ghostTargetGeom = new StreamGeometry();
            using (var ghostTargetPen = ghostTargetGeom.Open())
            {
                for (int c = 0; c < chunkCount; c++)
                {
                    int start = c * MaxGhostTargetsPerChunk;
                    int end = Math.Min(start + MaxGhostTargetsPerChunk, ghostDrafts.Count);
                    var chunkGeom = new StreamGeometry();
                    using (var ghostPen = chunkGeom.Open())
                    {
                        for (int g = start; g < end; g++)
                        {
                            GhostDraftOverlay go = ghostDrafts[g];
                            if (go == null || go.Draft == null) continue;
                            RouteDraft gd = go.Draft;
                            GeoPosition gt;
                            bool gHasTarget = gd.TryGetCurrentTargetGeo(out gt);
                            if (!gHasTarget && gd.Waypoints.Count == 0) continue;

                            if (go.Feeders != null)
                            {
                                for (int f = 0; f < go.Feeders.Count; f++)
                                {
                                    FeederLeg fl = go.Feeders[f];
                                    if (!fl.HasExplicitDestination) continue;
                                    var fc = new StrokeCursor();
                                    AdvanceStroke(ghostPen, null, fl.Origin, ref fc);
                                    if (fl.HasDogleg) AdvanceStroke(ghostPen, null, fl.DoglegPoint, ref fc);
                                    AdvanceStroke(ghostPen, null, fl.Destination, ref fc);
                                }
                            }

                            var tc = new StrokeCursor();
                            GeoPosition? gLast = null;
                            for (int i = 0; i < gd.Waypoints.Count; i++)
                            {
                                AdvanceStroke(ghostPen, null, gd.Waypoints[i], ref tc);
                                gLast = gd.Waypoints[i];
                            }

                            GeoPosition aimGt = (gHasTarget && gd.HasPredictedLead) ? gd.PredictedTargetGeo : gt;
                            if (gHasTarget && gd.AxisBranches.Count > 1)
                            {
                                for (int a = 0; a < gd.AxisBranches.Count; a++)
                                {
                                    List<GeoPosition> br = gd.AxisBranches[a];
                                    if (br == null || br.Count == 0) continue;
                                    var bc = new StrokeCursor();
                                    if (gLast.HasValue) AdvanceStroke(ghostPen, null, gLast.Value, ref bc);
                                    for (int n = 0; n < br.Count; n++) AdvanceStroke(ghostPen, null, br[n], ref bc);
                                    AdvanceStroke(ghostPen, null, aimGt, ref bc);
                                }
                            }
                            else if (gHasTarget && gd.Waypoints.Count > 0)
                            {
                                AdvanceStroke(ghostPen, null, aimGt, ref tc);
                            }

                            if (gHasTarget) Crosshair(ghostTargetPen, aimGt, 5.5f);
                        }
                    }
                    FreezeGeometry(chunkGeom);
                    ghostRouteChunks[c].Data = chunkGeom;
                    ghostRouteChunks[c].Visibility = Visibility.Visible;
                }
            }

            FreezeGeometry(ghostTargetGeom);
            ghostTargetPath.Data = ghostTargetGeom;
            for (int c = chunkCount; c < ghostRouteChunks.Count; c++)
            {
                ghostRouteChunks[c].Data = null;
                ghostRouteChunks[c].Visibility = Visibility.Collapsed;
            }
        }

        internal void DrawActiveFlightsOnly(IList<ActiveMissileOverlay> activeMissiles, bool showActiveFlights)
        {
            validActiveScratch.Clear();
            if (showActiveFlights && activeMissiles != null)
            {
                for (int i = 0; i < activeMissiles.Count; i++)
                {
                    ActiveMissileOverlay ov = activeMissiles[i];
                    if (ov != null && ov.RemainingCount > 0)
                        validActiveScratch.Add(ov);
                }
            }

            if (validActiveScratch.Count == 0)
            {
                LastActiveRenderedSegments = 0;
                LastActiveUsedLightweightMode = false;
                if (activeCleared) return;
                StreamGeometry empty = MakeEmptyFrozenGeometry();
                activeOutlineChunks[0].Data = empty;
                activePathChunks[0].Data = empty;
                activeOutlineChunks[0].Visibility = Visibility.Visible;
                activePathChunks[0].Visibility = Visibility.Visible;
                for (int c = 1; c < activePathChunks.Count; c++)
                {
                    activeOutlineChunks[c].Data = null;
                    activePathChunks[c].Data = null;
                    activeOutlineChunks[c].Visibility = Visibility.Collapsed;
                    activePathChunks[c].Visibility = Visibility.Collapsed;
                }
                activeCleared = true;
                return;
            }

            activeCleared = false;
            bool lightweight = validActiveScratch.Count >= LightweightActiveThreshold;
            LastActiveUsedLightweightMode = lightweight;

            // Chunk active flights into <= 24 missiles per StreamGeometry (each with its own dedicated frozen geometry)
            // so massive 150-360+ missile waves never hit NoesisGUI's single-geometry tessellation/index limits.
            // At 96+ active missiles, skip the dark outline pass (halving tessellation & geometry count)
            // and deduplicate shared downstream waypoint legs on screen so 360-missile waves draw ~85% fewer segments.
            int chunkCount = (validActiveScratch.Count + MaxMissilesPerChunk - 1) / MaxMissilesPerChunk;
            EnsureActiveChunkCount(chunkCount);
            drawnActiveDiamonds.Clear();
            drawnActiveSegments.Clear();
            int renderedSegments = 0;

            for (int c = 0; c < chunkCount; c++)
            {
                int start = c * MaxMissilesPerChunk;
                int end = Math.Min(start + MaxMissilesPerChunk, validActiveScratch.Count);

                StreamGeometry outlineGeom = lightweight ? null : new StreamGeometry();
                var pathGeom = new StreamGeometry();
                StreamGeometryContext outlinePen = outlineGeom != null ? outlineGeom.Open() : null;
                try
                {
                    using (var pathPen = pathGeom.Open())
                    {
                        for (int m = start; m < end; m++)
                        {
                            ActiveMissileOverlay ov = validActiveScratch[m];
                            int remCount = ov.RemainingCount;
                            Point prevRaw;
                            bool hasPrev = Project(ov.MissilePosition, out prevRaw) && IsFinite(prevRaw);

                            for (int i = 0; i <= remCount; i++)
                            {
                                GeoPosition nextGeo = i < remCount ? ov.GetRemainingWaypoint(i) : ov.FinalTarget;
                                Point nextRaw;
                                bool hasNext = Project(nextGeo, out nextRaw) && IsFinite(nextRaw);

                                if (hasPrev && hasNext)
                                {
                                    Point ca, cb;
                                    if (TryClipSegment(prevRaw, nextRaw, out ca, out cb))
                                    {
                                        float segDx = cb.X - ca.X;
                                        float segDy = cb.Y - ca.Y;
                                        if (segDx * segDx + segDy * segDy >= 0.04f)
                                        {
                                            // Always draw each missile's live leg (i == 0: missile -> next WP);
                                            // deduplicate shared downstream legs (i > 0: WP -> WP -> target) in screen space.
                                            bool drawSeg = true;
                                            if (i > 0)
                                            {
                                                long segKey = QuantizeSegmentKey(ca, cb);
                                                drawSeg = drawnActiveSegments.Add(segKey);
                                            }
                                            if (drawSeg)
                                            {
                                                if (outlinePen != null)
                                                {
                                                    outlinePen.BeginFigure(ca, false, false);
                                                    outlinePen.LineTo(cb, true, false);
                                                }
                                                pathPen.BeginFigure(ca, false, false);
                                                pathPen.LineTo(cb, true, false);
                                                renderedSegments++;
                                            }
                                        }
                                    }
                                }

                                if (i < remCount && hasNext && IsPointNearViewport(nextRaw, 12f))
                                {
                                    long qx = (long)(int)Math.Round(nextRaw.X * 0.25f);
                                    long qy = (long)(int)Math.Round(nextRaw.Y * 0.25f);
                                    long bucket = (qx << 32) ^ (qy & 0xffffffffL);
                                    if (drawnActiveDiamonds.Add(bucket))
                                    {
                                        DiamondAtPoint(outlinePen, pathPen, nextRaw, 4.0f);
                                    }
                                }

                                prevRaw = nextRaw;
                                hasPrev = hasNext;
                            }
                        }
                    }
                }
                finally
                {
                    if (outlinePen != null) outlinePen.Dispose();
                }

                if (outlineGeom != null)
                {
                    FreezeGeometry(outlineGeom);
                    activeOutlineChunks[c].Data = outlineGeom;
                    activeOutlineChunks[c].Visibility = Visibility.Visible;
                }
                else
                {
                    activeOutlineChunks[c].Data = null;
                    activeOutlineChunks[c].Visibility = Visibility.Collapsed;
                }

                FreezeGeometry(pathGeom);
                activePathChunks[c].Data = pathGeom;
                activePathChunks[c].Visibility = Visibility.Visible;
            }

            LastActiveRenderedSegments = renderedSegments;

            for (int c = chunkCount; c < activePathChunks.Count; c++)
            {
                activeOutlineChunks[c].Data = null;
                activePathChunks[c].Data = null;
                activeOutlineChunks[c].Visibility = Visibility.Collapsed;
                activePathChunks[c].Visibility = Visibility.Collapsed;
            }
        }

        private static long QuantizeSegmentKey(Point a, Point b)
        {
            // Quantize clipped screen coordinates onto a 2px grid and pack into a 64-bit key (16 bits per coord).
            ulong ax = (ushort)(int)Math.Round(a.X * 0.5f);
            ulong ay = (ushort)(int)Math.Round(a.Y * 0.5f);
            ulong bx = (ushort)(int)Math.Round(b.X * 0.5f);
            ulong by = (ushort)(int)Math.Round(b.Y * 0.5f);
            return (long)((ax << 48) | (ay << 32) | (bx << 16) | by);
        }

        private static bool IsFinite(Point p)
        {
            return !float.IsNaN(p.X) && !float.IsInfinity(p.X) &&
                   !float.IsNaN(p.Y) && !float.IsInfinity(p.Y);
        }

        private bool IsPointNearViewport(Point p, float pad)
        {
            if (!IsFinite(p)) return false;
            float w = map != null ? map.ActualWidth : 0f;
            float h = map != null ? map.ActualHeight : 0f;
            if (w <= 2f || h <= 2f) return true;
            return p.X >= -pad && p.X <= w + pad && p.Y >= -pad && p.Y <= h + pad;
        }

        private static bool ClipTest(float p, float q, ref float t0, ref float t1)
        {
            if (Math.Abs(p) < 1e-6f) return q >= 0f;
            float r = q / p;
            if (p < 0f)
            {
                if (r > t1) return false;
                if (r > t0) t0 = r;
            }
            else
            {
                if (r < t0) return false;
                if (r < t1) t1 = r;
            }
            return true;
        }

        private bool TryClipSegment(Point p0, Point p1, out Point c0, out Point c1)
        {
            c0 = p0;
            c1 = p1;
            if (!IsFinite(p0) || !IsFinite(p1)) return false;
            float w = map != null ? map.ActualWidth : 0f;
            float h = map != null ? map.ActualHeight : 0f;
            if (w <= 2f || h <= 2f) return true;

            float minX = -ViewportClipMargin;
            float minY = -ViewportClipMargin;
            float maxX = w + ViewportClipMargin;
            float maxY = h + ViewportClipMargin;

            float dx = p1.X - p0.X;
            float dy = p1.Y - p0.Y;
            float t0 = 0f;
            float t1 = 1f;

            if (!ClipTest(-dx, p0.X - minX, ref t0, ref t1)) return false;
            if (!ClipTest(dx, maxX - p0.X, ref t0, ref t1)) return false;
            if (!ClipTest(-dy, p0.Y - minY, ref t0, ref t1)) return false;
            if (!ClipTest(dy, maxY - p0.Y, ref t0, ref t1)) return false;

            c0 = new Point(p0.X + t0 * dx, p0.Y + t0 * dy);
            c1 = new Point(p0.X + t1 * dx, p0.Y + t1 * dy);
            return true;
        }

        private void AdvanceStroke(StreamGeometryContext penA, StreamGeometryContext penB, GeoPosition location, ref StrokeCursor cur)
        {
            Point raw;
            if (!Project(location, out raw) || !IsFinite(raw))
            {
                cur.HasPrev = false;
                cur.PenDown = false;
                return;
            }
            if (!cur.HasPrev)
            {
                cur.HasPrev = true;
                cur.PrevRaw = raw;
                cur.PenDown = false;
                return;
            }

            Point ca, cb;
            if (!TryClipSegment(cur.PrevRaw, raw, out ca, out cb))
            {
                cur.PrevRaw = raw;
                cur.PenDown = false;
                return;
            }

            float segDx = cb.X - ca.X;
            float segDy = cb.Y - ca.Y;
            if (segDx * segDx + segDy * segDy < 0.04f)
            {
                cur.PrevRaw = raw;
                return;
            }

            bool startNew = !cur.PenDown ||
                Math.Abs(ca.X - cur.LastClipped.X) > 0.5f ||
                Math.Abs(ca.Y - cur.LastClipped.Y) > 0.5f;
            if (penA != null)
            {
                if (startNew) penA.BeginFigure(ca, false, false);
                penA.LineTo(cb, true, false);
            }
            if (penB != null)
            {
                if (startNew) penB.BeginFigure(ca, false, false);
                penB.LineTo(cb, true, false);
            }
            cur.LastClipped = cb;
            cur.PenDown = Math.Abs(cb.X - raw.X) <= 0.5f && Math.Abs(cb.Y - raw.Y) <= 0.5f;
            cur.PrevRaw = raw;
        }

        private void Diamond(StreamGeometryContext penA, StreamGeometryContext penB, GeoPosition location, float radius)
        {
            Point point;
            if (!Project(location, out point) || !IsPointNearViewport(point, radius + 12f)) return;
            DiamondAtPoint(penA, penB, point, radius);
        }

        private static void DiamondAtPoint(StreamGeometryContext penA, StreamGeometryContext penB, Point point, float radius)
        {
            if (penA != null)
            {
                penA.BeginFigure(new Point(point.X, point.Y - radius), false, true);
                penA.LineTo(new Point(point.X + radius, point.Y), true, false);
                penA.LineTo(new Point(point.X, point.Y + radius), true, false);
                penA.LineTo(new Point(point.X - radius, point.Y), true, false);
            }
            if (penB != null)
            {
                penB.BeginFigure(new Point(point.X, point.Y - radius), false, true);
                penB.LineTo(new Point(point.X + radius, point.Y), true, false);
                penB.LineTo(new Point(point.X, point.Y + radius), true, false);
                penB.LineTo(new Point(point.X - radius, point.Y), true, false);
            }
        }

        private void Crosshair(StreamGeometryContext pen, GeoPosition location, float radius)
        {
            Point point;
            if (!Project(location, out point) || !IsPointNearViewport(point, radius + 12f)) return;
            pen.BeginFigure(new Point(point.X - radius, point.Y), false, false);
            pen.LineTo(new Point(point.X + radius, point.Y), true, false);
            pen.BeginFigure(new Point(point.X, point.Y - radius), false, false);
            pen.LineTo(new Point(point.X, point.Y + radius), true, false);
            DiamondAtPoint(pen, null, point, radius * 0.7f);
        }
    }
}
