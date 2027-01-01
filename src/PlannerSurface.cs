using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using MapControl;
using Noesis;
using SeaPower;
using SeapowerUI;
using SeapowerUI.ViewModels;

namespace MissileRoutePlanner
{
    internal sealed class PickedContact
    {
        internal readonly ObjectBase TargetObject;
        internal readonly Vehicle Contact;
        internal readonly GeoPosition Position;
        internal readonly string DisplayName;

        internal PickedContact(ObjectBase targetObject, Vehicle contact, GeoPosition position, string displayName)
        {
            TargetObject = targetObject;
            Contact = contact;
            Position = position;
            DisplayName = displayName;
        }
    }

    internal interface IPlannerContext
    {
        object MapSelectedLauncherKey { get; }
        double CurrentSimTime { get; }
        float UiScale { get; set; }
        float PanelLeft { get; set; }
        float PanelBottom { get; set; }
        bool ShowActiveFlightRoutes { get; set; }
        IList<LauncherInfo> GetFriendlyLaunchers();
        bool ValidateTarget(object launcherKey, AmmoOption ammo, PickedContact contact, out string reason);
        PickedContact TryPickContact(Point viewPixel, ProjectGeoPoint project);
        bool TryGetTargetVelocity(ObjectBase targetObject, Vehicle contact, out double speedKnots, out double courseDeg);
        bool IssueStrikePlan(StrikeLaunchPlan plan, out string statusMessage);
        void CollectActiveMissiles(List<ActiveMissileOverlay> output);
    }

    internal sealed class LivePlannerContext : IPlannerContext
    {
        private readonly SceneMapViewModel sceneMap;
        private readonly Func<float> getScale;
        private readonly Action<float> setScale;
        private readonly Func<float> getLeft;
        private readonly Action<float> setLeft;
        private readonly Func<float> getBottom;
        private readonly Action<float> setBottom;
        private readonly Func<bool> getShowActive;
        private readonly Action<bool> setShowActive;
        private readonly List<KeyValuePair<Missile, ActiveMissileRoute>> scratchMissiles =
            new List<KeyValuePair<Missile, ActiveMissileRoute>>();
        private ObjectBase mapSelectedLauncher;

        internal LivePlannerContext(
            SceneMapViewModel sceneMap,
            Func<float> getScale,
            Action<float> setScale,
            Func<float> getLeft,
            Action<float> setLeft,
            Func<float> getBottom,
            Action<float> setBottom,
            Func<bool> getShowActive,
            Action<bool> setShowActive)
        {
            this.sceneMap = sceneMap;
            this.getScale = getScale;
            this.setScale = setScale;
            this.getLeft = getLeft;
            this.setLeft = setLeft;
            this.getBottom = getBottom;
            this.setBottom = setBottom;
            this.getShowActive = getShowActive;
            this.setShowActive = setShowActive;
        }

        internal void RefreshSelection()
        {
            RenderPosition render = RenderPosition.InstanceExists(false) ? RenderPosition.Instance : null;
            ObjectBase unit = render != null ? render.SelectedObject : null;
            if (TomahawkCatalog.IsSupportedLauncher(unit))
            {
                mapSelectedLauncher = unit;
            }
            else if (mapSelectedLauncher != null && !TomahawkCatalog.IsSupportedLauncher(mapSelectedLauncher))
            {
                mapSelectedLauncher = null;
            }
        }

        public object MapSelectedLauncherKey { get { return mapSelectedLauncher; } }
        public double CurrentSimTime { get { return GameTime.missionElapsedTime; } }

        public float UiScale
        {
            get { return getScale != null ? getScale() : 1.0f; }
            set { if (setScale != null) setScale(value); }
        }

        public float PanelLeft
        {
            get { return getLeft != null ? getLeft() : PlannerSurface.DefaultPanelLeft; }
            set { if (setLeft != null) setLeft(value); }
        }

        public float PanelBottom
        {
            get { return getBottom != null ? getBottom() : PlannerSurface.DefaultPanelBottom; }
            set { if (setBottom != null) setBottom(value); }
        }

        public bool ShowActiveFlightRoutes
        {
            get { return getShowActive != null ? getShowActive() : true; }
            set { if (setShowActive != null) setShowActive(value); }
        }

        public IList<LauncherInfo> GetFriendlyLaunchers()
        {
            return TomahawkCatalog.CollectFriendlyTomahawkLaunchers();
        }

        public bool ValidateTarget(object launcherKey, AmmoOption ammo, PickedContact contact, out string reason)
        {
            ObjectBase launcher = launcherKey as ObjectBase;
            return TomahawkCatalog.ValidateTarget(
                launcher,
                ammo,
                contact != null ? contact.TargetObject : null,
                out reason);
        }

        public PickedContact TryPickContact(Point viewPixel, ProjectGeoPoint project)
        {
            if (sceneMap == null || sceneMap.MapKnownUnits == null)
                return null;

            PickedContact best = null;
            float bestDistSq = 24f * 24f;
            var seen = new HashSet<ObjectBase>();

            ScanKnownUnits(sceneMap.MapKnownUnits.AllUnits, viewPixel, project, seen, ref best, ref bestDistSq);
            ScanKnownUnits(sceneMap.MapKnownUnits.Units, viewPixel, project, seen, ref best, ref bestDistSq);
            return best;
        }

        public bool TryGetTargetVelocity(ObjectBase targetObject, Vehicle contact, out double speedKnots, out double courseDeg)
        {
            speedKnots = 0.0;
            courseDeg = 0.0;
            if (targetObject == null || targetObject.IsDestroyed) return false;
            LandUnit land = targetObject as LandUnit;
            if (land != null && !land._isMobile) return false;

            UnityEngine.Vector3 vel = contact != null
                ? contact.UnityVelocityVector
                : targetObject.UnityVelocityVector;
            if (!RouteMath.ExtractVelocityKnotsAndCourse(vel, out speedKnots, out courseDeg)) return false;
            return speedKnots >= RouteMath.MinLeadSpeedKnots;
        }

        private static void ScanKnownUnits(
            IList<MapUnitViewModel> units,
            Point viewPixel,
            ProjectGeoPoint project,
            HashSet<ObjectBase> seen,
            ref PickedContact best,
            ref float bestDistSq)
        {
            if (units == null) return;
            for (int i = 0; i < units.Count; i++)
            {
                MapUnitViewModel vm = units[i];
                if (vm == null || vm.Dormant) continue;
                Vehicle veh = vm.Unit;
                if (veh == null) continue;
                ObjectBase obj = veh.BaseObject;
                if (obj == null || obj.IsDestroyed || obj.IsPlayerUnit || obj.isWeapon()) continue;
                if (!seen.Add(obj)) continue;

                // NOTE: Do NOT filter by vm.ScreenVisible (that tests the 3D world camera frustum, not the 2D map).
                GeoPosition pos = vm.Location;
                if (pos.IsInvalid() && veh.Position != null) pos = veh.Position.Value;
                if (pos.IsInvalid()) pos = obj._geoPosition;
                if (pos.IsInvalid()) continue;

                Point screen;
                if (!project(pos, out screen)) continue;
                float dx = screen.X - viewPixel.X;
                float dy = screen.Y - viewPixel.Y;
                float d2 = dx * dx + dy * dy;
                if (d2 <= bestDistSq)
                {
                    bestDistSq = d2;
                    string label = FormatContactLabel(vm, obj);
                    best = new PickedContact(obj, veh, pos, label);
                }
            }
        }

        private static string FormatContactLabel(MapUnitViewModel vm, ObjectBase obj)
        {
            if (vm != null && TomahawkCatalog.IsUsableLabel(vm.ContactInfoLine1))
                return vm.ContactInfoLine1.Trim();
            if (obj != null && TomahawkCatalog.IsUsableLabel(obj.DisplayNameShort))
                return obj.DisplayNameShort.Trim();
            return obj != null ? obj.name : "Target";
        }

        public bool IssueStrikePlan(StrikeLaunchPlan plan, out string statusMessage)
        {
            statusMessage = null;
            if (plan == null || plan.Items.Count == 0)
            {
                statusMessage = "Select launchers and set a target first.";
                return false;
            }

            double simNow = CurrentSimTime;
            int immediateMissiles = 0;
            int queuedMissiles = 0;
            int queuedWaves = 0;
            double earliestDelay = double.MaxValue;
            var launchedShips = new HashSet<object>();
            var hitTargets = new HashSet<int>();
            var distinctAmmos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string ammoDisplay = plan.Items[0].Ammo != null ? plan.Items[0].Ammo.DisplayName : "Tomahawk";
            string singleShipName = plan.Items[0].Launcher != null ? plan.Items[0].Launcher.Name : "Ship";
            string firstError = null;

            // Pre-create one DynamicStrikePackage per moving target that has at least one datalink-capable missile.
            var dynamicPackagesByTarget = new Dictionary<int, DynamicStrikePackage>();
            var baseTotByTarget = new Dictionary<int, double>();
            for (int i = 0; i < plan.Items.Count; i++)
            {
                PlannedAxisLaunch item = plan.Items[i];
                if (item == null || item.TargetObject == null || item.Ammo == null || !item.Ammo.HasMidCourseCorrection)
                    continue;
                LandUnit land = item.TargetObject as LandUnit;
                if (land != null && !land._isMobile) continue;
                double curMin;
                if (!baseTotByTarget.TryGetValue(item.TargetIndex, out curMin) ||
                    (item.TotArrivalTime > 0.0 && (curMin <= 0.0 || item.TotArrivalTime < curMin)))
                {
                    baseTotByTarget[item.TargetIndex] = item.TotArrivalTime;
                }
            }
            for (int i = 0; i < plan.Items.Count; i++)
            {
                PlannedAxisLaunch item = plan.Items[i];
                if (item == null || item.TargetObject == null || item.Ammo == null || !item.Ammo.HasMidCourseCorrection)
                    continue;
                if (!baseTotByTarget.ContainsKey(item.TargetIndex) || dynamicPackagesByTarget.ContainsKey(item.TargetIndex))
                    continue;
                GeoPosition initCenter = item.HasAnchorTarget && !item.AnchorTargetGeo.IsInvalid()
                    ? item.AnchorTargetGeo
                    : item.TargetGeo;
                GeoPosition initLive = !item.LiveTargetGeo.IsInvalid() ? item.LiveTargetGeo : initCenter;
                double baseTot = baseTotByTarget[item.TargetIndex];
                DynamicStrikePackage dynPkg = DynamicPackageManager.CreatePackage(
                    item.TargetObject,
                    true,
                    item.RingRadiusNmi,
                    initCenter,
                    initLive,
                    item.LiveTargetSpeedKnots,
                    item.LiveTargetCourseDeg,
                    baseTot,
                    simNow,
                    LiveDynamicPackageAdapter.Instance);
                dynamicPackagesByTarget[item.TargetIndex] = dynPkg;
            }

            for (int i = 0; i < plan.Items.Count; i++)
            {
                PlannedAxisLaunch item = plan.Items[i];
                ObjectBase launcher = item.Launcher != null ? item.Launcher.Key as ObjectBase : null;
                if (launcher == null || launcher.IsDestroyed || item.Ammo == null || item.Salvo <= 0)
                    continue;

                string validationError;
                if (!TomahawkCatalog.ValidateTarget(launcher, item.Ammo, item.TargetObject, out validationError))
                {
                    if (firstError == null) firstError = validationError;
                    continue;
                }

                ammoDisplay = item.Ammo.DisplayName;
                singleShipName = item.Launcher.Name;

                int itemPkgId = 0;
                double itemTotOffset = 0.0;
                DynamicStrikePackage dynPkg;
                if (item.Ammo.HasMidCourseCorrection && dynamicPackagesByTarget.TryGetValue(item.TargetIndex, out dynPkg))
                {
                    itemPkgId = dynPkg.PackageId;
                    double baseTot = baseTotByTarget[item.TargetIndex];
                    if (baseTot > 0.0 && item.TotArrivalTime > baseTot)
                        itemTotOffset = item.TotArrivalTime - baseTot;
                }

                if (item.DelaySeconds > MultiAxisPlanner.ImmediateReleaseThresholdSec)
                {
                    double releaseAt = simNow + item.DelaySeconds;
                    TotScheduler.Enqueue(new PendingTotLaunch(
                        item.Launcher.Key,
                        item.Launcher.Name,
                        item.Ammo.AmmoId,
                        item.Ammo.DisplayName,
                        item.TargetObject,
                        item.TargetGeo,
                        item.TargetLabel,
                        item.AxisIndex,
                        item.Salvo,
                        item.FullWaypoints,
                        releaseAt,
                        item.TotArrivalTime,
                        item.PerShotSpacingSeconds,
                        item.BranchStartIndex,
                        item.HasAnchorTarget,
                        item.AnchorTargetGeo,
                        itemPkgId,
                        item.AxisBearingDeg,
                        item.HasStandbyFlank,
                        item.FlankBearingDeg,
                        item.FlankRadiusNmi,
                        item.RingRadiusNmi,
                        itemTotOffset,
                        item.LrasmAutoSelect));
                    queuedMissiles += item.Salvo;
                    queuedWaves++;
                    launchedShips.Add(item.Launcher.Key);
                    hitTargets.Add(item.TargetIndex);
                    distinctAmmos.Add(item.Ammo.AmmoId);
                    if (item.DelaySeconds < earliestDelay) earliestDelay = item.DelaySeconds;

                    if (RouteGuidancePatches.VerboseLogging)
                    {
                        UnityEngine.Debug.Log(string.Format(
                            CultureInfo.InvariantCulture,
                            "[MissileRoute] Queued TOT (+{0:0.0}s) T{1}: {2} firing {3}x {4} (Axis #{5}, {6} WPs, TOT={7:0.0}s, Pkg={9}) -> {8}",
                            item.DelaySeconds,
                            item.TargetIndex + 1,
                            item.Launcher.Name,
                            item.Salvo,
                            item.Ammo.DisplayName,
                            item.AxisIndex + 1,
                            item.FullWaypoints.Count,
                            item.TotArrivalTime,
                            item.TargetLabel,
                            itemPkgId));
                    }
                }
                else
                {
                    EngageTask task = RouteGuidancePatches.IssueRoutedLaunch(
                        launcher,
                        item.Ammo.AmmoId,
                        item.TargetObject,
                        item.TargetGeo,
                        item.Salvo,
                        item.FullWaypoints,
                        item.TotArrivalTime,
                        item.PerShotSpacingSeconds,
                        item.BranchStartIndex,
                        item.HasAnchorTarget,
                        item.AnchorTargetGeo,
                        itemPkgId,
                        item.AxisBearingDeg,
                        item.HasStandbyFlank,
                        item.FlankBearingDeg,
                        item.FlankRadiusNmi,
                        item.RingRadiusNmi,
                        itemTotOffset,
                        item.LrasmAutoSelect);

                    if (task == null) continue;

                    immediateMissiles += item.Salvo;
                    launchedShips.Add(item.Launcher.Key);
                    hitTargets.Add(item.TargetIndex);
                    distinctAmmos.Add(item.Ammo.AmmoId);

                    if (RouteGuidancePatches.VerboseLogging)
                    {
                        UnityEngine.Debug.Log(string.Format(
                            CultureInfo.InvariantCulture,
                            "[MissileRoute] Launch uid={0} T{1}: {2} firing {3}x {4} ({5}, Axis #{6}, {7} WPs, TOT={8:0.0}s, Pkg={10}) -> {9}",
                            task._uid,
                            item.TargetIndex + 1,
                            item.Launcher.Name,
                            item.Salvo,
                            item.Ammo.DisplayName,
                            item.Ammo.AmmoId,
                            item.AxisIndex + 1,
                            item.FullWaypoints.Count,
                            item.TotArrivalTime,
                            item.TargetLabel,
                            itemPkgId));
                    }
                }
            }

            int totalOrdered = immediateMissiles + queuedMissiles;
            if (totalOrdered == 0)
            {
                statusMessage = !string.IsNullOrEmpty(firstError) ? firstError : "Could not create launch task.";
                return false;
            }

            string ammoText = distinctAmmos.Count > 1 ? "Mixed Strike" : ammoDisplay;
            if (queuedWaves > 0)
            {
                statusMessage = hitTargets.Count > 1
                    ? string.Format(
                        CultureInfo.InvariantCulture,
                        "TOT {0}T: {1}x now, {2}x queued (next {3}).",
                        hitTargets.Count, immediateMissiles, queuedMissiles, TotScheduler.FormatDuration(earliestDelay))
                    : string.Format(
                        CultureInfo.InvariantCulture,
                        "TOT strike: {0}x now, {1}x queued (next {2}).",
                        immediateMissiles, queuedMissiles, TotScheduler.FormatDuration(earliestDelay));
            }
            else if (hitTargets.Count > 1)
            {
                statusMessage = string.Format(
                    CultureInfo.InvariantCulture,
                    "Ordered {0}x {1} across {2} targets ({3} ships).",
                    totalOrdered, ammoText, hitTargets.Count, launchedShips.Count);
            }
            else if (launchedShips.Count == 1)
            {
                statusMessage = string.Format(
                    CultureInfo.InvariantCulture,
                    "Ordered {0}x {1} from {2}.",
                    totalOrdered, ammoText, singleShipName);
            }
            else
            {
                statusMessage = string.Format(
                    CultureInfo.InvariantCulture,
                    "Ordered {0}x {1} from {2} ships.",
                    totalOrdered, ammoText, launchedShips.Count);
            }
            return true;
        }

        public void CollectActiveMissiles(List<ActiveMissileOverlay> output)
        {
            output.Clear();
            RouteRegistry.CollectActiveMissiles(scratchMissiles);
            for (int i = 0; i < scratchMissiles.Count; i++)
            {
                Missile m = scratchMissiles[i].Key;
                ActiveMissileRoute r = scratchMissiles[i].Value;
                if (!RouteRegistry.IsMissileAliveSafe(m) || r == null || !r.HasActiveIntermediate) continue;
                GeoPosition mGeo = m._geoPosition;
                if (mGeo.IsInvalid()) continue;
                if (Math.Abs(mGeo.Latitude) < 1e-6 && Math.Abs(mGeo.Longitude) < 1e-6) continue;
                GeoPosition finalGeo = r.HasDynamicTargetGeo && !r.DynamicTargetGeo.IsInvalid()
                    ? r.DynamicTargetGeo
                    : m.GetMapTargetPosition(Globals._playerTaskforce);
                if (finalGeo.IsInvalid()) finalGeo = RouteGuidancePatches.ResolveFinalTargetGeo(m);
                output.Add(new ActiveMissileOverlay(mGeo, r.Waypoints, r.CurrentIndex, finalGeo));
            }
        }
    }

    internal sealed class PlannerSurface : IDisposable
    {
        internal const float DefaultPanelLeft = 6f;
        internal const float DefaultPanelBottom = 38f;
        private const int IdleRefreshIntervalMs = 200;
        internal const int ActiveRefreshFastMs = 250;
        internal const int ActiveRefreshMediumMs = 450;
        internal const int ActiveRefreshHeavyMs = 800;

        internal static int ComputeActiveRefreshIntervalMs(int activeMissileCount)
        {
            if (activeMissileCount > 120) return ActiveRefreshHeavyMs;
            if (activeMissileCount > 40) return ActiveRefreshMediumMs;
            return ActiveRefreshFastMs;
        }

        private enum Tool { Browse, Waypoints, Target }

        private sealed class LauncherAmmoEntry
        {
            internal readonly LauncherAmmoKey Key;
            internal readonly LauncherInfo Launcher;
            internal readonly AmmoOption Ammo;

            internal LauncherAmmoEntry(LauncherInfo launcher, AmmoOption ammo)
            {
                Launcher = launcher;
                Ammo = ammo;
                Key = new LauncherAmmoKey(launcher.Key, ammo.AmmoId);
            }
        }

        private sealed class LauncherRowUi
        {
            internal LauncherAmmoKey Key;
            internal Button ToggleBtn;
            internal Button MinusBtn;
            internal TextBlock SalvoText;
            internal Button PlusBtn;
            internal string LastLabel;
            internal string LastSalvo;
            internal int LastStateCode;
        }

        private sealed class SlotEval
        {
            internal bool HasTarget;
            internal bool HasReadyOrders;
            internal int ErrorCode; // 0=ok, 1=OVER, 2=MIN, 3=N/A, 4=WP>3
            internal string FirstTargetErr;
            internal int FirstWpCloseCount;
            internal int OverRangeItems;
            internal int UnderMinItems;
            internal int TargetErrItems;
            internal int OverWpItems;
            internal float MinCheckedMaxRangeNmi = float.MaxValue;
            internal readonly Dictionary<LauncherAmmoKey, int> EntryErrorCode = new Dictionary<LauncherAmmoKey, int>();
            internal readonly List<FeederLeg> Feeders = new List<FeederLeg>();
            internal TargetSubPlanInput SubPlanInput;
            internal StrikeLaunchPlan SlotPlan;
        }

        private static readonly float[] ScaleSteps = new float[]
        {
            0.75f, 0.85f, 1.00f, 1.15f, 1.25f, 1.40f, 1.50f, 1.65f, 1.75f
        };

        private readonly Brush selectedColor = new SolidColorBrush(Color.FromRgb(29, 112, 110));
        private readonly Brush readyTabColor = new SolidColorBrush(Color.FromRgb(42, 86, 88));
        private readonly Brush idleColor = new SolidColorBrush(Color.FromRgb(45, 66, 77));
        private readonly Brush rowCheckedColor = new SolidColorBrush(Color.FromRgb(26, 94, 93));
        private readonly Brush rowIdleColor = new SolidColorBrush(Color.FromRgb(32, 49, 58));
        private readonly Brush rowErrorColor = new SolidColorBrush(Color.FromRgb(126, 46, 46));
        private readonly Brush launchReadyColor = new SolidColorBrush(Color.FromRgb(32, 128, 92));
        private readonly Brush normalMetricsBrush = new SolidColorBrush(Color.FromRgb(138, 229, 214));
        private readonly Brush warningMetricsBrush = new SolidColorBrush(Color.FromRgb(245, 112, 102));
        private readonly Brush brightTextBrush = new SolidColorBrush(Color.FromRgb(242, 248, 247));
        private readonly Brush mutedTextBrush = new SolidColorBrush(Color.FromRgb(136, 160, 168));

        internal readonly MapBase Map;
        private readonly IPlannerContext context;
        private readonly Grid container;
        private readonly UIElement mapBranch;
        private readonly FrameworkElement panel;
        private readonly FrameworkElement headerDragBar;
        private readonly FrameworkElement dragHandle;
        private readonly FrameworkElement body;
        private readonly FrameworkElement scaleControls;
        private readonly FrameworkElement arcGroup;
        private readonly FrameworkElement dirGroup;
        private readonly ScaleTransform panelScaleTransform = new ScaleTransform(1.0f, 1.0f);
        private readonly ScrollViewer targetTabsScroll;
        private readonly Panel targetTabsPanel;
        private readonly TextBlock launcherName, ammoLabel, salvoLabel, axisCountLabel, targetInfo, routeMetrics, statusText;
        private readonly Button toggle, activeRoutesToggle, scaleDown, scaleReset, scaleUp, addTargetTab, removeTargetTab, ghostToggle;
        private readonly Button presetThis, presetFormation, presetAll, prevAmmo, nextAmmo;
        private readonly Button axis1, axisMinus, axisPlus, axis8, totToggle, ipRadius;
        private readonly Button arcMinus, arcValue, arcPlus, atrToggle, dirLeft, dirReset, dirRight;
        private readonly Button browse, addWp, pickTarget, undo, clear, cancelTot, launch;
        private readonly StackPanel launcherList;
        private readonly Style miniToolStyle;
        private readonly Style rowToggleStyle;
        private PlannerArtwork artwork;

        private readonly StrikePackage package;
        private IList<LauncherInfo> launchers = new List<LauncherInfo>();
        private readonly List<LauncherAmmoEntry> allEntries = new List<LauncherAmmoEntry>();
        private readonly List<AmmoOption> fleetAmmos = new List<AmmoOption>();
        private readonly List<AmmoOption> filterChoices = new List<AmmoOption>();
        private readonly List<LauncherRowUi> rowControls = new List<LauncherRowUi>();
        private readonly List<LauncherAmmoKey> renderedRowKeys = new List<LauncherAmmoKey>();
        private readonly List<Button> tabButtons = new List<Button>();
        private readonly List<FeederLeg> currentFeeders = new List<FeederLeg>();
        private readonly List<GhostDraftOverlay> ghostOverlays = new List<GhostDraftOverlay>();
        private readonly List<ActiveMissileOverlay> activeOverlays = new List<ActiveMissileOverlay>();
        private readonly Dictionary<LauncherAmmoKey, int> totalReservedByEntry = new Dictionary<LauncherAmmoKey, int>();

        private StrikeLaunchPlan lastPackagePlan;
        private SlotEval[] cachedEvals;
        private bool reservedTotalsValid;
        private object lastMapSelectedKey;
        private bool trunkOverRange;
        private Tool tool = Tool.Browse;
        private bool expanded;
        private bool pressing;
        private bool swallowRightUp;
        private Point pressPixel;
        private int draggedIndex = -1;
        private int hoveredIndex = -1;
        private int draggedAxis = -1;
        private int draggedBranchNode = -1;
        private int hoveredAxis = -1;
        private int hoveredBranchNode = -1;
        private GeoPosition? dragCursor;

        private bool draggingPanel;
        private Point panelDragStartMouse;
        private float panelDragStartLeft;
        private float panelDragStartBottom;
        private float appliedScale = 1.0f;
        private float appliedLeft = -1f;
        private float appliedBottom = -1f;
        private int lastBackgroundTickMs;
        private int lastActiveDrawMs;
        private int lastActiveCount;
        private bool lastSyncedShowActive = true;

        private string feedbackMessage;
        private bool dirty = true;
        private bool allSlotsDirty = true;
        private bool activeSlotDirty = true;
        private bool artworkDirty = true;
        private bool activeArtworkDirty = true;

        private StrikeTargetSlot ActiveSlot { get { return package.ActiveSlot; } }
        private RouteDraft ActiveDraft { get { return package.ActiveSlot.Draft; } }

        internal static PlannerSurface Attach(MapBase map, IPlannerContext context, string markup)
        {
            DependencyObject branch = map;
            for (DependencyObject parent = VisualTreeHelper.GetParent(branch); parent != null;
                 branch = parent, parent = VisualTreeHelper.GetParent(parent))
            {
                Grid grid = parent as Grid;
                UIElement element = branch as UIElement;
                if (grid == null || element == null || grid.Children.IndexOf(element) < 0) continue;
                var result = new PlannerSurface(map, grid, element, context, markup);
                try { result.Mount(); }
                catch { result.Dispose(); throw; }
                return result;
            }
            return null;
        }

        internal static string ReadMarkup()
        {
            using (Stream input = typeof(PlannerSurface).Assembly.GetManifestResourceStream("MissileRoutePlanner.Panel.xaml"))
            using (var reader = new StreamReader(input)) return reader.ReadToEnd();
        }

        private PlannerSurface(MapBase map, Grid container, UIElement branch, IPlannerContext context, string markup)
        {
            Map = map;
            this.container = container;
            mapBranch = branch;
            this.context = context;
            package = RouteRegistry.GetStrikePackage();

            panel = (FrameworkElement)GUI.ParseXaml(markup);
            panel.LayoutTransform = panelScaleTransform;
            headerDragBar = Part<FrameworkElement>("HeaderDragBar");
            dragHandle = Part<FrameworkElement>("DragHandle");
            body = Part<FrameworkElement>("Body");
            scaleControls = Part<FrameworkElement>("ScaleControls");
            arcGroup = Part<FrameworkElement>("ArcGroup");
            dirGroup = Part<FrameworkElement>("DirGroup");
            targetTabsScroll = Part<ScrollViewer>("TargetTabsScroll");
            targetTabsPanel = Part<Panel>("TargetTabs");
            launcherName = Part<TextBlock>("LauncherName");
            ammoLabel = Part<TextBlock>("AmmoLabel");
            salvoLabel = Part<TextBlock>("SalvoLabel");
            axisCountLabel = Part<TextBlock>("AxisCountLabel");
            targetInfo = Part<TextBlock>("TargetInfo");
            routeMetrics = Part<TextBlock>("RouteMetrics");
            statusText = Part<TextBlock>("StatusText");
            launcherList = Part<StackPanel>("LauncherList");
            toggle = Part<Button>("TogglePanel");
            activeRoutesToggle = Part<Button>("ActiveRoutesToggle");
            scaleDown = Part<Button>("ScaleDown");
            scaleReset = Part<Button>("ScaleReset");
            scaleUp = Part<Button>("ScaleUp");
            addTargetTab = Part<Button>("AddTargetTab");
            removeTargetTab = Part<Button>("RemoveTargetTab");
            ghostToggle = Part<Button>("GhostToggle");
            presetThis = Part<Button>("PresetThis");
            presetFormation = Part<Button>("PresetFormation");
            presetAll = Part<Button>("PresetAll");
            prevAmmo = Part<Button>("PrevAmmo");
            nextAmmo = Part<Button>("NextAmmo");
            axis1 = Part<Button>("Axis1");
            axisMinus = Part<Button>("AxisMinus");
            axisPlus = Part<Button>("AxisPlus");
            axis8 = Part<Button>("Axis8");
            totToggle = Part<Button>("TotToggle");
            ipRadius = Part<Button>("IpRadius");
            arcMinus = Part<Button>("ArcMinus");
            arcValue = Part<Button>("ArcValue");
            arcPlus = Part<Button>("ArcPlus");
            atrToggle = Part<Button>("AtrToggle");
            dirLeft = Part<Button>("DirLeft");
            dirReset = Part<Button>("DirReset");
            dirRight = Part<Button>("DirRight");
            browse = Part<Button>("Browse");
            addWp = Part<Button>("AddWp");
            pickTarget = Part<Button>("PickTarget");
            undo = Part<Button>("Undo");
            clear = Part<Button>("Clear");
            cancelTot = Part<Button>("CancelTot");
            launch = Part<Button>("Launch");

            miniToolStyle = panel.Resources["MiniTool"] as Style;
            rowToggleStyle = panel.Resources["RowToggle"] as Style;
        }

        private T Part<T>(string name) where T : class
        {
            T part = panel.FindName(name) as T;
            if (part == null) throw new InvalidDataException("Missing route planner control: " + name);
            return part;
        }

        private void Mount()
        {
            Grid.SetRow(panel, Grid.GetRow(mapBranch));
            Grid.SetColumn(panel, Grid.GetColumn(mapBranch));
            Grid.SetRowSpan(panel, Grid.GetRowSpan(mapBranch));
            Grid.SetColumnSpan(panel, Grid.GetColumnSpan(mapBranch));
            Panel.SetZIndex(panel, Panel.GetZIndex(mapBranch) + 1);
            container.Children.Insert(container.Children.IndexOf(mapBranch) + 1, panel);
            artwork = new PlannerArtwork(Map);
            package.ShowActiveFlightRoutes = context.ShowActiveFlightRoutes;
            lastSyncedShowActive = package.ShowActiveFlightRoutes;

            toggle.Click += OnToggle;
            activeRoutesToggle.Click += OnActiveRoutesToggle;
            scaleDown.Click += OnScaleDown;
            scaleReset.Click += OnScaleReset;
            scaleUp.Click += OnScaleUp;
            addTargetTab.Click += OnAddTargetTab;
            removeTargetTab.Click += OnRemoveTargetTab;
            ghostToggle.Click += OnGhostToggle;
            presetThis.Click += OnPresetThis;
            presetFormation.Click += OnPresetFormation;
            presetAll.Click += OnPresetAll;
            prevAmmo.Click += OnPrevAmmo;
            nextAmmo.Click += OnNextAmmo;
            axis1.Click += OnAxis1;
            axisMinus.Click += OnAxisMinus;
            axisPlus.Click += OnAxisPlus;
            axis8.Click += OnAxis8;
            totToggle.Click += OnTotToggle;
            ipRadius.Click += OnIpRadius;
            arcMinus.Click += OnArcMinus;
            arcValue.Click += OnArcValue;
            arcPlus.Click += OnArcPlus;
            atrToggle.Click += OnAtrToggle;
            dirLeft.Click += OnDirLeft;
            dirReset.Click += OnDirReset;
            dirRight.Click += OnDirRight;
            arcGroup.PreviewMouseWheel += OnArcWheel;
            dirGroup.PreviewMouseWheel += OnDirWheel;
            browse.Click += OnBrowse;
            addWp.Click += OnAddWp;
            pickTarget.Click += OnPickTarget;
            undo.Click += OnUndo;
            clear.Click += OnClear;
            cancelTot.Click += OnCancelTot;
            launch.Click += OnLaunch;

            dragHandle.MouseDown += OnPanelDragDown;
            headerDragBar.MouseDown += OnHeaderEmptyDragDown;
            container.PreviewMouseDown += OnPreviewMouseDown;
            container.PreviewMouseMove += OnMouseMove;
            container.PreviewMouseUp += OnPreviewMouseUp;
            container.PreviewKeyDown += OnKeyDown;
            Map.LostMouseCapture += OnCaptureLost;
            panel.LostMouseCapture += OnPanelCaptureLost;
            Map.ViewportChanged += OnViewportChanged;
            Map.SizeChanged += OnSizeChanged;
            RefreshPanel();
        }

        public void Dispose()
        {
            EndPress();
            EndPanelDrag(false);
            dragHandle.MouseDown -= OnPanelDragDown;
            headerDragBar.MouseDown -= OnHeaderEmptyDragDown;
            container.PreviewMouseDown -= OnPreviewMouseDown;
            container.PreviewMouseMove -= OnMouseMove;
            container.PreviewMouseUp -= OnPreviewMouseUp;
            container.PreviewKeyDown -= OnKeyDown;
            Map.LostMouseCapture -= OnCaptureLost;
            panel.LostMouseCapture -= OnPanelCaptureLost;
            Map.ViewportChanged -= OnViewportChanged;
            Map.SizeChanged -= OnSizeChanged;

            toggle.Click -= OnToggle;
            activeRoutesToggle.Click -= OnActiveRoutesToggle;
            scaleDown.Click -= OnScaleDown;
            scaleReset.Click -= OnScaleReset;
            scaleUp.Click -= OnScaleUp;
            addTargetTab.Click -= OnAddTargetTab;
            removeTargetTab.Click -= OnRemoveTargetTab;
            ghostToggle.Click -= OnGhostToggle;
            presetThis.Click -= OnPresetThis;
            presetFormation.Click -= OnPresetFormation;
            presetAll.Click -= OnPresetAll;
            prevAmmo.Click -= OnPrevAmmo;
            nextAmmo.Click -= OnNextAmmo;
            axis1.Click -= OnAxis1;
            axisMinus.Click -= OnAxisMinus;
            axisPlus.Click -= OnAxisPlus;
            axis8.Click -= OnAxis8;
            totToggle.Click -= OnTotToggle;
            ipRadius.Click -= OnIpRadius;
            arcMinus.Click -= OnArcMinus;
            arcValue.Click -= OnArcValue;
            arcPlus.Click -= OnArcPlus;
            atrToggle.Click -= OnAtrToggle;
            dirLeft.Click -= OnDirLeft;
            dirReset.Click -= OnDirReset;
            dirRight.Click -= OnDirRight;
            arcGroup.PreviewMouseWheel -= OnArcWheel;
            dirGroup.PreviewMouseWheel -= OnDirWheel;
            browse.Click -= OnBrowse;
            addWp.Click -= OnAddWp;
            pickTarget.Click -= OnPickTarget;
            undo.Click -= OnUndo;
            clear.Click -= OnClear;
            cancelTot.Click -= OnCancelTot;
            launch.Click -= OnLaunch;

            if (artwork != null) artwork.Detach();
            if (container.Children.IndexOf(panel) >= 0) container.Children.Remove(panel);
        }

        private void RedrawDraftArtwork()
        {
            artwork.DrawDraftOnly(
                currentFeeders,
                ActiveDraft,
                ghostOverlays,
                expanded,
                trunkOverRange,
                draggedIndex,
                hoveredIndex,
                draggedAxis,
                draggedBranchNode,
                hoveredAxis,
                hoveredBranchNode,
                dragCursor);
            artworkDirty = false;
        }

        private void RedrawActiveArtwork(int nowMs)
        {
            if (package.ShowActiveFlightRoutes)
            {
                context.CollectActiveMissiles(activeOverlays);
                lastActiveCount = activeOverlays.Count;
                artwork.DrawActiveFlightsOnly(activeOverlays, true);
            }
            else
            {
                activeOverlays.Clear();
                lastActiveCount = 0;
                artwork.DrawActiveFlightsOnly(activeOverlays, false);
            }
            activeArtworkDirty = false;
            lastActiveDrawMs = nowMs;
            lastSyncedShowActive = package.ShowActiveFlightRoutes;
        }

        internal void Tick()
        {
            int nowMs = System.Environment.TickCount;
            if (lastSyncedShowActive != package.ShowActiveFlightRoutes)
                activeArtworkDirty = true;
            bool mapSelectionChanged = !ReferenceEquals(context.MapSelectedLauncherKey, lastMapSelectedKey);
            bool backgroundDue = unchecked(nowMs - lastBackgroundTickMs) >= IdleRefreshIntervalMs;
            int activeIntervalMs = ComputeActiveRefreshIntervalMs(lastActiveCount);
            bool activeDue = package.ShowActiveFlightRoutes &&
                             (activeArtworkDirty || unchecked(nowMs - lastActiveDrawMs) >= activeIntervalMs);
            if (!package.ShowActiveFlightRoutes && activeArtworkDirty) activeDue = true;

            if (dirty)
            {
                SyncLaunchersAndSelection();
                allSlotsDirty = true;
                activeSlotDirty = true;
                RefreshPanel();
                RedrawActiveArtwork(nowMs);
                RedrawDraftArtwork();
                dirty = false;
                lastBackgroundTickMs = nowMs;
                return;
            }

            if (!expanded)
            {
                // Collapsed fast path: skip fleet/slot/UI recalculation unless map selection changed or a panel drag is active.
                if (mapSelectionChanged || draggingPanel)
                {
                    if (mapSelectionChanged) SyncLaunchersAndSelection();
                    RefreshPanel();
                    lastBackgroundTickMs = nowMs;
                }
                if (artworkDirty) RedrawDraftArtwork();
                if (activeDue) RedrawActiveArtwork(nowMs);
                return;
            }

            // Expanded path: throttle background fleet/slot refresh independently from active-missile overlay redraws
            // so dragging waypoints or viewing 200-360+ active missiles stays responsive.
            if (mapSelectionChanged || backgroundDue)
            {
                SyncLaunchersAndSelection();
                allSlotsDirty = true;
                activeSlotDirty = true;
                RefreshPanel();
                RedrawDraftArtwork();
                lastBackgroundTickMs = nowMs;
            }
            else if (artworkDirty)
            {
                RedrawDraftArtwork();
            }

            if (activeDue)
            {
                RedrawActiveArtwork(nowMs);
            }
        }

        private LauncherAmmoEntry FindEntry(LauncherAmmoKey key)
        {
            if (key == null) return null;
            for (int i = 0; i < allEntries.Count; i++)
            {
                if (allEntries[i].Key.Equals(key)) return allEntries[i];
            }
            return null;
        }

        private LauncherInfo FindLauncher(object shipKey)
        {
            if (shipKey == null || launchers == null) return null;
            for (int i = 0; i < launchers.Count; i++)
            {
                if (ReferenceEquals(launchers[i].Key, shipKey)) return launchers[i];
            }
            return null;
        }

        private AmmoOption FindFilterChoice(string filterId)
        {
            if (string.IsNullOrEmpty(filterId)) return null;
            for (int i = 0; i < filterChoices.Count; i++)
            {
                if (StringComparer.OrdinalIgnoreCase.Equals(filterChoices[i].AmmoId, filterId))
                    return filterChoices[i];
            }
            return null;
        }

        private int FindFilterIndex(string filterId)
        {
            if (string.IsNullOrEmpty(filterId)) return -1;
            for (int i = 0; i < filterChoices.Count; i++)
            {
                if (StringComparer.OrdinalIgnoreCase.Equals(filterChoices[i].AmmoId, filterId))
                    return i;
            }
            return -1;
        }

        private static bool IsAllMixFilter(string filterId)
        {
            return StringComparer.OrdinalIgnoreCase.Equals(filterId, StrikeTargetSlot.AllMixAmmoId);
        }

        private static bool MatchesFilter(string ammoId, string filterId)
        {
            if (IsAllMixFilter(filterId)) return true;
            return StringComparer.OrdinalIgnoreCase.Equals(ammoId, filterId);
        }

        private void EnsureReservedTotals()
        {
            if (!reservedTotalsValid)
            {
                package.BuildReservedTotals(totalReservedByEntry);
                reservedTotalsValid = true;
            }
        }

        private int GetFreeAmmoForSlot(int slotIndex, LauncherAmmoEntry entry)
        {
            if (entry == null || entry.Ammo == null || entry.Ammo.AvailableCount <= 0) return 0;
            EnsureReservedTotals();
            int total;
            totalReservedByEntry.TryGetValue(entry.Key, out total);
            int own = (slotIndex >= 0 && slotIndex < package.Slots.Count)
                ? package.Slots[slotIndex].GetRawReservedSalvo(entry.Key)
                : 0;
            int reserved = total - own;
            if (reserved < 0) reserved = 0;
            int free = entry.Ammo.AvailableCount - reserved;
            return free > 0 ? free : 0;
        }

        private static string ShortAmmoTag(string displayName)
        {
            if (string.IsNullOrWhiteSpace(displayName)) return "TLAM";
            string s = displayName.Trim();
            int spaceIdx = s.IndexOf(' ');
            if (spaceIdx > 0) s = s.Substring(0, spaceIdx);
            if (s.StartsWith("RGM-", StringComparison.OrdinalIgnoreCase)) return s.Substring(4);
            if (s.StartsWith("BGM-", StringComparison.OrdinalIgnoreCase)) return s.Substring(4);
            if (s.StartsWith("UGM-", StringComparison.OrdinalIgnoreCase)) return "U" + s.Substring(4);
            if (s.StartsWith("AGM-", StringComparison.OrdinalIgnoreCase)) return "A" + s.Substring(4);
            return s;
        }

        private void SyncLaunchersAndSelection()
        {
            launchers = context.GetFriendlyLaunchers() ?? new List<LauncherInfo>();

            allEntries.Clear();
            fleetAmmos.Clear();
            filterChoices.Clear();
            var byAmmoId = new Dictionary<string, AmmoOption>(StringComparer.OrdinalIgnoreCase);
            var totalsByAmmoId = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var activeEntryKeys = new HashSet<LauncherAmmoKey>();
            int grandTotalRounds = 0;
            float maxFleetRange = 0f;
            float minFleetRange = float.MaxValue;
            float maxFleetSpeed = 0f;
            bool allTargetReq = true;

            for (int i = 0; i < launchers.Count; i++)
            {
                LauncherInfo l = launchers[i];
                if (l == null || l.Key == null || l.Ammos == null) continue;
                for (int a = 0; a < l.Ammos.Count; a++)
                {
                    AmmoOption opt = l.Ammos[a];
                    if (opt == null || opt.AvailableCount <= 0) continue;
                    var entry = new LauncherAmmoEntry(l, opt);
                    allEntries.Add(entry);
                    activeEntryKeys.Add(entry.Key);

                    int prev;
                    totalsByAmmoId.TryGetValue(opt.AmmoId, out prev);
                    totalsByAmmoId[opt.AmmoId] = prev + opt.AvailableCount;
                    if (!byAmmoId.ContainsKey(opt.AmmoId)) byAmmoId[opt.AmmoId] = opt;

                    grandTotalRounds += opt.AvailableCount;
                    if (opt.MaxRangeNmi > maxFleetRange) maxFleetRange = opt.MaxRangeNmi;
                    if (opt.MinRangeNmi < minFleetRange) minFleetRange = opt.MinRangeNmi;
                    if (opt.MaxVelocityKnots > maxFleetSpeed) maxFleetSpeed = opt.MaxVelocityKnots;
                    if (!opt.TargetRequired) allTargetReq = false;
                }
            }

            foreach (KeyValuePair<string, AmmoOption> kv in byAmmoId)
            {
                AmmoOption canonical = kv.Value;
                fleetAmmos.Add(new AmmoOption(
                    canonical.AmmoId,
                    canonical.DisplayName,
                    totalsByAmmoId[kv.Key],
                    canonical.MaxRangeNmi,
                    canonical.MinRangeNmi,
                    canonical.MaxVelocityKnots,
                    canonical.TerminalApproachDistMiles,
                    canonical.TargetRequired,
                    canonical.Parameters));
            }
            fleetAmmos.Sort(delegate(AmmoOption a, AmmoOption b)
            {
                return StringComparer.OrdinalIgnoreCase.Compare(a.DisplayName, b.DisplayName);
            });

            if (fleetAmmos.Count > 1)
            {
                filterChoices.Add(new AmmoOption(
                    StrikeTargetSlot.AllMixAmmoId,
                    "All Mix",
                    grandTotalRounds,
                    maxFleetRange,
                    minFleetRange < float.MaxValue ? minFleetRange : 0f,
                    maxFleetSpeed,
                    0f,
                    allTargetReq,
                    null));
            }
            for (int i = 0; i < fleetAmmos.Count; i++) filterChoices.Add(fleetAmmos[i]);

            object mapKey = context.MapSelectedLauncherKey;
            bool mapChanged = !ReferenceEquals(mapKey, lastMapSelectedKey);
            if (mapChanged) lastMapSelectedKey = mapKey;
            reservedTotalsValid = false;

            for (int s = 0; s < package.Slots.Count; s++)
            {
                StrikeTargetSlot slot = package.Slots[s];
                bool isActive = (s == package.ActiveIndex);

                // Prune destroyed/depleted entries.
                if (slot.CheckedEntries.Count > 0)
                {
                    var dead = new List<LauncherAmmoKey>();
                    foreach (LauncherAmmoKey k in slot.CheckedEntries)
                    {
                        if (!activeEntryKeys.Contains(k)) dead.Add(k);
                    }
                    for (int i = 0; i < dead.Count; i++)
                    {
                        slot.CheckedEntries.Remove(dead[i]);
                        reservedTotalsValid = false;
                        dirty = true;
                    }
                }

                if (filterChoices.Count == 0)
                {
                    slot.SelectedAmmoId = null;
                    if (slot.CheckedEntries.Count > 0)
                    {
                        slot.CheckedEntries.Clear();
                        reservedTotalsValid = false;
                    }
                }
                else if (FindFilterChoice(slot.SelectedAmmoId) == null)
                {
                    slot.SelectedAmmoId = filterChoices[0].AmmoId;
                    dirty = true;
                }

                if (isActive && mapChanged && !slot.SelectionPinned)
                {
                    LauncherInfo mapShip = FindLauncher(mapKey);
                    if (mapShip != null)
                    {
                        slot.CheckedEntries.Clear();
                        reservedTotalsValid = false;
                        LauncherAmmoEntry picked = PickDefaultEntryForShip(s, mapShip, slot.SelectedAmmoId);
                        if (picked == null && mapShip.Ammos.Count > 0)
                        {
                            // Switch filter to All Mix (if available) or this ship's first variant so single-ship map tracking works smoothly.
                            slot.SelectedAmmoId = fleetAmmos.Count > 1 ? StrikeTargetSlot.AllMixAmmoId : mapShip.Ammos[0].AmmoId;
                            picked = PickDefaultEntryForShip(s, mapShip, slot.SelectedAmmoId);
                        }
                        if (picked != null)
                        {
                            slot.CheckedEntries.Add(picked.Key);
                            reservedTotalsValid = false;
                        }
                        feedbackMessage = null;
                        dirty = true;
                    }
                }

                slot.Draft.SelectedAmmoId = slot.SelectedAmmoId;

                if (isActive && !slot.SelectionPinned && slot.CheckedEntries.Count == 0 && !string.IsNullOrEmpty(slot.SelectedAmmoId))
                {
                    LauncherInfo mapShip = FindLauncher(mapKey);
                    if (mapShip != null)
                    {
                        LauncherAmmoEntry picked = PickDefaultEntryForShip(s, mapShip, slot.SelectedAmmoId);
                        if (picked != null)
                        {
                            slot.CheckedEntries.Add(picked.Key);
                            reservedTotalsValid = false;
                            dirty = true;
                        }
                    }
                }

                // Prune entries that do not match the active filter or have 0 free rounds, and clamp salvos.
                if (slot.CheckedEntries.Count > 0 && !string.IsNullOrEmpty(slot.SelectedAmmoId))
                {
                    var drop = new List<LauncherAmmoKey>();
                    foreach (LauncherAmmoKey k in slot.CheckedEntries)
                    {
                        LauncherAmmoEntry entry = FindEntry(k);
                        if (entry == null || !MatchesFilter(entry.Ammo.AmmoId, slot.SelectedAmmoId))
                        {
                            drop.Add(k);
                            continue;
                        }
                        int free = GetFreeAmmoForSlot(s, entry);
                        if (free <= 0) drop.Add(k);
                        else
                        {
                            int beforeSalvo = slot.GetRawReservedSalvo(k);
                            int afterSalvo = slot.GetSalvoFor(k, free);
                            if (afterSalvo != beforeSalvo) reservedTotalsValid = false;
                        }
                    }
                    for (int i = 0; i < drop.Count; i++)
                    {
                        slot.CheckedEntries.Remove(drop[i]);
                        reservedTotalsValid = false;
                        dirty = true;
                    }
                }
            }
        }

        private LauncherAmmoEntry PickDefaultEntryForShip(int slotIndex, LauncherInfo ship, string filterId)
        {
            if (ship == null) return null;
            for (int i = 0; i < allEntries.Count; i++)
            {
                LauncherAmmoEntry e = allEntries[i];
                if (!ReferenceEquals(e.Launcher.Key, ship.Key)) continue;
                if (!MatchesFilter(e.Ammo.AmmoId, filterId)) continue;
                if (GetFreeAmmoForSlot(slotIndex, e) > 0) return e;
            }
            return null;
        }

        private void SyncTargetTabs()
        {
            if (tabButtons.Count == package.Slots.Count) return;
            tabButtons.Clear();
            targetTabsPanel.Children.Clear();
            for (int i = 0; i < package.Slots.Count; i++)
            {
                int capturedIndex = i;
                var btn = new Button
                {
                    Content = string.Format(CultureInfo.InvariantCulture, "T{0}", i + 1),
                    Margin = new Thickness(0, 0, 2, 2),
                    Padding = new Thickness(4, 1, 4, 1)
                };
                if (miniToolStyle != null) btn.Style = miniToolStyle;
                btn.Click += delegate(object s, RoutedEventArgs e)
                {
                    OnSelectTargetTab(capturedIndex);
                    e.Handled = true;
                };
                targetTabsPanel.Children.Add(btn);
                tabButtons.Add(btn);
            }
        }

        private bool RowStructureChanged()
        {
            if (renderedRowKeys.Count != allEntries.Count) return true;
            for (int i = 0; i < allEntries.Count; i++)
            {
                if (!renderedRowKeys[i].Equals(allEntries[i].Key)) return true;
            }
            return false;
        }

        private void SyncLauncherRows()
        {
            if (!RowStructureChanged() && launcherList.Children.Count > 0) return;

            renderedRowKeys.Clear();
            rowControls.Clear();
            launcherList.Children.Clear();

            if (allEntries.Count == 0)
            {
                launcherList.Children.Add(new TextBlock
                {
                    Text = "No friendly strike ships/subs/aircraft available.",
                    Foreground = mutedTextBrush,
                    FontSize = 11,
                    Margin = new Thickness(4, 3, 4, 3)
                });
                return;
            }

            for (int i = 0; i < allEntries.Count; i++)
            {
                LauncherAmmoEntry entry = allEntries[i];
                renderedRowKeys.Add(entry.Key);
                LauncherAmmoKey capturedKey = entry.Key;

                var rowGrid = new Grid { Margin = new Thickness(0, 1, 0, 1) };
                rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28, GridUnitType.Pixel) });
                rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var toggleBtn = new Button
                {
                    Margin = new Thickness(0, 0, 3, 0),
                    HorizontalContentAlignment = HorizontalAlignment.Left
                };
                if (rowToggleStyle != null) toggleBtn.Style = rowToggleStyle;
                toggleBtn.Click += delegate(object s, RoutedEventArgs e)
                {
                    OnToggleEntry(capturedKey);
                    e.Handled = true;
                };
                Grid.SetColumn(toggleBtn, 0);

                var minusBtn = new Button
                {
                    Content = "-",
                    Margin = new Thickness(0, 0, 1, 0),
                    MinWidth = 18
                };
                if (miniToolStyle != null) minusBtn.Style = miniToolStyle;
                minusBtn.Click += delegate(object s, RoutedEventArgs e)
                {
                    OnAdjustEntrySalvo(capturedKey, -1);
                    e.Handled = true;
                };
                Grid.SetColumn(minusBtn, 1);

                var salvoTxt = new TextBlock
                {
                    FontSize = 11,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(salvoTxt, 2);

                var plusBtn = new Button
                {
                    Content = "+",
                    Margin = new Thickness(1, 0, 0, 0),
                    MinWidth = 18
                };
                if (miniToolStyle != null) plusBtn.Style = miniToolStyle;
                plusBtn.Click += delegate(object s, RoutedEventArgs e)
                {
                    OnAdjustEntrySalvo(capturedKey, 1);
                    e.Handled = true;
                };
                Grid.SetColumn(plusBtn, 3);

                rowGrid.Children.Add(toggleBtn);
                rowGrid.Children.Add(minusBtn);
                rowGrid.Children.Add(salvoTxt);
                rowGrid.Children.Add(plusBtn);
                launcherList.Children.Add(rowGrid);

                rowControls.Add(new LauncherRowUi
                {
                    Key = capturedKey,
                    ToggleBtn = toggleBtn,
                    MinusBtn = minusBtn,
                    SalvoText = salvoTxt,
                    PlusBtn = plusBtn,
                    LastStateCode = -1
                });
            }
        }

        private LauncherInfo GetFormationAnchor()
        {
            LauncherInfo mapShip = FindLauncher(context.MapSelectedLauncherKey);
            if (mapShip != null) return mapShip;
            StrikeTargetSlot slot = ActiveSlot;
            for (int i = 0; i < allEntries.Count; i++)
            {
                if (slot.CheckedEntries.Contains(allEntries[i].Key)) return allEntries[i].Launcher;
            }
            return launchers.Count > 0 ? launchers[0] : null;
        }

        private GeoPosition ResolveBranchEntryPoint(RouteDraft d, IList<BatchLaunchOrder> checkedOrders)
        {
            if (d != null && d.Waypoints.Count > 0)
                return d.Waypoints[d.Waypoints.Count - 1];
            if (checkedOrders != null && checkedOrders.Count > 0)
            {
                var pts = new List<GeoPosition>(checkedOrders.Count);
                for (int i = 0; i < checkedOrders.Count; i++) pts.Add(checkedOrders[i].Launcher.Position);
                return MultiAxisPlanner.ComputeCentroid(pts);
            }
            if (launchers != null && launchers.Count > 0)
            {
                var pts = new List<GeoPosition>(launchers.Count);
                for (int i = 0; i < launchers.Count; i++) pts.Add(launchers[i].Position);
                return MultiAxisPlanner.ComputeCentroid(pts);
            }
            return GeoPosition.zero;
        }

        private SlotEval EvaluateSlot(int slotIndex)
        {
            StrikeTargetSlot slot = package.Slots[slotIndex];
            RouteDraft d = slot.Draft;
            var eval = new SlotEval();

            GeoPosition targetGeo = GeoPosition.zero;
            eval.HasTarget = d != null && d.TryGetCurrentTargetGeo(out targetGeo);
            PickedContact targetContact = (eval.HasTarget && d.TargetObject != null)
                ? new PickedContact(d.TargetObject, d.TargetContact, targetGeo, d.TargetLabel)
                : null;

            var checkedOrders = new List<BatchLaunchOrder>();
            if (!string.IsNullOrEmpty(slot.SelectedAmmoId))
            {
                for (int i = 0; i < allEntries.Count; i++)
                {
                    LauncherAmmoEntry entry = allEntries[i];
                    if (!slot.CheckedEntries.Contains(entry.Key)) continue;
                    if (!MatchesFilter(entry.Ammo.AmmoId, slot.SelectedAmmoId)) continue;
                    int free = GetFreeAmmoForSlot(slotIndex, entry);
                    if (free <= 0) continue;
                    int salvo = slot.GetSalvoFor(entry.Key, free);
                    if (salvo > 0)
                    {
                        checkedOrders.Add(new BatchLaunchOrder(entry.Launcher, entry.Ammo, salvo));
                        if (entry.Ammo.MaxRangeNmi > 0f && entry.Ammo.MaxRangeNmi < eval.MinCheckedMaxRangeNmi)
                            eval.MinCheckedMaxRangeNmi = entry.Ammo.MaxRangeNmi;
                    }
                }
            }

            GeoPosition entryPoint = ResolveBranchEntryPoint(d, checkedOrders);
            GeoPosition aimTargetGeo = targetGeo;
            bool targetIsMobile = false;
            double tgtSpeedKt = 0.0;
            double tgtCourseDeg = 0.0;
            bool allCheckedDatalink = checkedOrders.Count > 0;
            for (int i = 0; i < checkedOrders.Count; i++)
            {
                if (checkedOrders[i].Ammo == null || !checkedOrders[i].Ammo.HasMidCourseCorrection)
                {
                    allCheckedDatalink = false;
                    break;
                }
            }
            if (d != null && eval.HasTarget)
            {
                if (context.TryGetTargetVelocity(d.TargetObject, d.TargetContact, out tgtSpeedKt, out tgtCourseDeg) &&
                    checkedOrders.Count > 0)
                {
                    double maxLeadSec = allCheckedDatalink
                        ? DynamicStrikePackage.DefaultMaxLeadSeconds
                        : RouteMath.MaxLeadHorizonSeconds;
                    double leadNmi, predSec;
                    aimTargetGeo = MultiAxisPlanner.SolveMovingTargetIntercept(
                        targetGeo,
                        tgtSpeedKt,
                        tgtCourseDeg,
                        checkedOrders,
                        d.Waypoints,
                        entryPoint,
                        d.AxisCount,
                        d.IpRadiusNmi,
                        d.SectorArcDeg,
                        d.SectorRotationDeg,
                        package.TotSyncEnabled,
                        maxLeadSec,
                        out leadNmi,
                        out predSec);
                    d.HasPredictedLead = leadNmi >= 0.5;
                    d.PredictedTargetGeo = aimTargetGeo;
                    d.PredictedLeadNmi = leadNmi;
                    d.TargetSpeedKnots = tgtSpeedKt;
                    d.TargetCourseDeg = tgtCourseDeg;
                    targetIsMobile = true;
                }
                else
                {
                    d.HasPredictedLead = false;
                    d.PredictedTargetGeo = targetGeo;
                    d.PredictedLeadNmi = 0.0;
                    d.TargetSpeedKnots = 0.0;
                    d.TargetCourseDeg = 0.0;
                    if (d.TargetObject != null)
                    {
                        LandUnit land = d.TargetObject as LandUnit;
                        targetIsMobile = land == null || land._isMobile;
                    }
                }
                d.EnsureAxisBranches(entryPoint, aimTargetGeo);
            }
            else if (d != null)
            {
                d.HasPredictedLead = false;
                d.PredictedLeadNmi = 0.0;
                d.EnsureAxisBranches(entryPoint);
            }

            if (eval.HasTarget && checkedOrders.Count > 0)
            {
                string targetLabel = !string.IsNullOrEmpty(d.TargetLabel) ? d.TargetLabel : RouteDraft.FormatGeoLabel(targetGeo);
                eval.SubPlanInput = new TargetSubPlanInput(
                    slotIndex,
                    checkedOrders,
                    d.Waypoints,
                    d.AxisBranches,
                    d.TargetObject,
                    aimTargetGeo,
                    targetLabel,
                    targetIsMobile,
                    aimTargetGeo,
                    d.AxisCount > 1 ? d.IpRadiusNmi : 0.0,
                    targetGeo,
                    tgtSpeedKt,
                    tgtCourseDeg,
                    d.LrasmAutoSelect);
                // Skip per-slot air dogleg binary searches here; the unified package build runs exact doglegs once.
                eval.SlotPlan = MultiAxisPlanner.BuildPackageLaunchPlanCore(
                    new TargetSubPlanInput[] { eval.SubPlanInput },
                    package.TotSyncEnabled,
                    package.TotSpacingSeconds,
                    context.CurrentSimTime,
                    false);
                eval.HasReadyOrders = eval.SlotPlan.Items.Count > 0;

                for (int i = 0; i < eval.SlotPlan.Items.Count; i++)
                {
                    PlannedAxisLaunch item = eval.SlotPlan.Items[i];
                    bool itemOver = item.Ammo.MaxRangeNmi > 0f && item.TotalRouteNmi > item.Ammo.MaxRangeNmi;
                    bool itemUnder = item.Ammo.MinRangeNmi > 0f && item.StraightNmi < item.Ammo.MinRangeNmi;
                    int ammoMaxWps = TomahawkCatalog.GetMaxWaypointsForAmmo(item.Ammo.AmmoId);
                    bool itemOverWp = item.FullWaypoints != null && item.FullWaypoints.Count > ammoMaxWps;
                    bool itemTargetBad = false;

                    string tErr;
                    if (d.TargetObject != null &&
                        !context.ValidateTarget(item.Launcher.Key, item.Ammo, targetContact, out tErr))
                    {
                        itemTargetBad = true;
                        if (eval.FirstTargetErr == null) eval.FirstTargetErr = tErr;
                    }
                    else if (d.TargetObject == null && item.Ammo.TargetRequired)
                    {
                        itemTargetBad = true;
                        if (eval.FirstTargetErr == null) eval.FirstTargetErr = item.Ammo.DisplayName + " requires a unit/land target.";
                    }

                    if (itemOver) eval.OverRangeItems++;
                    if (itemUnder) eval.UnderMinItems++;
                    if (itemTargetBad) eval.TargetErrItems++;
                    if (itemOverWp) eval.OverWpItems++;

                    int code = itemOver ? 1 : (itemUnder ? 2 : (itemTargetBad ? 3 : (itemOverWp ? 4 : 0)));
                    if (code > 0)
                    {
                        if (eval.ErrorCode == 0 || code < eval.ErrorCode) eval.ErrorCode = code;
                        var entryKey = new LauncherAmmoKey(item.Launcher.Key, item.Ammo.AmmoId);
                        int prev;
                        if (!eval.EntryErrorCode.TryGetValue(entryKey, out prev) || code < prev)
                            eval.EntryErrorCode[entryKey] = code;
                    }

                    if (item.FullWaypoints.Count > 0)
                    {
                        double firstLeg = RouteMath.SafeHaversineNmi(item.Launcher.Position, item.FullWaypoints[0]);
                        if (firstLeg < RouteMath.WarnFirstWpCloseNmi) eval.FirstWpCloseCount++;
                    }

                    eval.Feeders.Add(BuildFeederFromPlanItem(item, itemOver || itemUnder || itemTargetBad || itemOverWp));
                }
            }
            else if (checkedOrders.Count > 0)
            {
                for (int i = 0; i < checkedOrders.Count; i++)
                    eval.Feeders.Add(new FeederLeg(checkedOrders[i].Launcher.Position, false));
            }
            return eval;
        }

        private static FeederLeg BuildFeederFromPlanItem(PlannedAxisLaunch item, bool invalid)
        {
            GeoPosition dest;
            if (item.HasAirDogleg)
            {
                dest = item.FullWaypoints.Count > 1 ? item.FullWaypoints[1] : item.TargetGeo;
                return new FeederLeg(item.Launcher.Position, dest, invalid, item.AxisIndex, true, item.DoglegPoint);
            }
            dest = item.FullWaypoints.Count > 0 ? item.FullWaypoints[0] : item.TargetGeo;
            return new FeederLeg(item.Launcher.Position, dest, invalid, item.AxisIndex);
        }

        private static float ClampConfiguredScale(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return 1.0f;
            if (value < ScaleSteps[0]) return ScaleSteps[0];
            if (value > ScaleSteps[ScaleSteps.Length - 1]) return ScaleSteps[ScaleSteps.Length - 1];
            return value;
        }

        private float ComputeEffectiveScale(float preferred)
        {
            float scale = ClampConfiguredScale(preferred);
            if (!expanded) return scale;
            if (Map != null && Map.ActualWidth > 40f && Map.ActualHeight > 100f)
            {
                float maxW = (Map.ActualWidth - 16f) / 344f;
                float extraTabRow = package.Slots.Count > 6 ? 22f : 0f;
                float maxH = (Map.ActualHeight - 50f) / (306f + extraTabRow);
                float fit = Math.Min(maxW, maxH);
                if (fit < scale) scale = Math.Max(0.65f, fit);
            }
            return scale;
        }

        private void ClampPanelPosition(float rawLeft, float rawBottom, out float clampedLeft, out float clampedBottom)
        {
            if (float.IsNaN(rawLeft) || float.IsInfinity(rawLeft)) rawLeft = DefaultPanelLeft;
            if (float.IsNaN(rawBottom) || float.IsInfinity(rawBottom)) rawBottom = DefaultPanelBottom;
            clampedLeft = Math.Max(4f, rawLeft);
            clampedBottom = Math.Max(4f, rawBottom);

            if (Map != null && Map.ActualWidth > 40f && Map.ActualHeight > 40f)
            {
                float estW = expanded ? (342f * appliedScale) : (140f * appliedScale);
                float estH = expanded ? (304f * appliedScale) : (34f * appliedScale);
                float maxLeft = Math.Max(4f, Map.ActualWidth - estW - 4f);
                float maxBottom = Math.Max(4f, Map.ActualHeight - estH - 4f);
                if (clampedLeft > maxLeft) clampedLeft = maxLeft;
                if (clampedBottom > maxBottom) clampedBottom = maxBottom;
            }
        }

        private void ApplyPanelScaleAndPosition()
        {
            float preferred = ClampConfiguredScale(context.UiScale);
            float effective = ComputeEffectiveScale(preferred);
            if (Math.Abs(effective - appliedScale) > 0.005f)
            {
                appliedScale = effective;
                panelScaleTransform.ScaleX = effective;
                panelScaleTransform.ScaleY = effective;
            }

            int pct = (int)Math.Round(preferred * 100f);
            string label = string.Format(CultureInfo.InvariantCulture, "{0}%", pct);
            if ((scaleReset.Content as string) != label) scaleReset.Content = label;
            scaleDown.IsEnabled = preferred > ScaleSteps[0] + 0.01f;
            scaleUp.IsEnabled = preferred < ScaleSteps[ScaleSteps.Length - 1] - 0.01f;

            if (!draggingPanel)
            {
                float left, bottom;
                ClampPanelPosition(context.PanelLeft, context.PanelBottom, out left, out bottom);
                if (Math.Abs(left - appliedLeft) > 0.5f || Math.Abs(bottom - appliedBottom) > 0.5f)
                {
                    appliedLeft = left;
                    appliedBottom = bottom;
                    panel.Margin = new Thickness(left, 6, 6, bottom);
                }
            }
        }

        private void StepScale(int delta)
        {
            float current = ClampConfiguredScale(context.UiScale);
            int nearest = 0;
            float bestDiff = float.MaxValue;
            for (int i = 0; i < ScaleSteps.Length; i++)
            {
                float diff = Math.Abs(ScaleSteps[i] - current);
                if (diff < bestDiff)
                {
                    bestDiff = diff;
                    nearest = i;
                }
            }
            int next = nearest + delta;
            if (next < 0) next = 0;
            if (next >= ScaleSteps.Length) next = ScaleSteps.Length - 1;
            context.UiScale = ScaleSteps[next];
            feedbackMessage = string.Format(CultureInfo.InvariantCulture, "UI scale set to {0:0}%.", ScaleSteps[next] * 100f);
            artworkDirty = true;
            RefreshPanel();
        }

        private void OnScaleDown(object s, RoutedEventArgs e) { StepScale(-1); e.Handled = true; }
        private void OnScaleUp(object s, RoutedEventArgs e) { StepScale(1); e.Handled = true; }
        private void OnScaleReset(object s, RoutedEventArgs e)
        {
            context.UiScale = 1.0f;
            feedbackMessage = "UI scale reset to 100%.";
            artworkDirty = true;
            RefreshPanel();
            e.Handled = true;
        }

        private void OnPanelDragDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton == MouseButton.Right)
            {
                e.Handled = true;
                swallowRightUp = true;
                context.PanelLeft = DefaultPanelLeft;
                context.PanelBottom = DefaultPanelBottom;
                appliedLeft = -1f;
                appliedBottom = -1f;
                feedbackMessage = "Panel position reset to bottom-left.";
                artworkDirty = true;
                RefreshPanel();
                return;
            }
            if (e.ChangedButton != MouseButton.Left) return;
            BeginPanelDrag(e);
        }

        private void OnHeaderEmptyDragDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left || e.Handled) return;
            if (toggle.IsMouseOver || scaleControls.IsMouseOver) return;
            BeginPanelDrag(e);
        }

        private void BeginPanelDrag(MouseButtonEventArgs e)
        {
            e.Handled = true;
            if (!panel.CaptureMouse()) return;
            draggingPanel = true;
            panelDragStartMouse = e.GetPosition(container);
            float curLeft, curBottom;
            ClampPanelPosition(context.PanelLeft, context.PanelBottom, out curLeft, out curBottom);
            panelDragStartLeft = curLeft;
            panelDragStartBottom = curBottom;
        }

        private void EndPanelDrag(bool commit)
        {
            if (!draggingPanel) return;
            draggingPanel = false;
            if (panel.IsMouseCaptured) panel.ReleaseMouseCapture();
            if (commit && appliedLeft >= 0f && appliedBottom >= 0f)
            {
                context.PanelLeft = appliedLeft;
                context.PanelBottom = appliedBottom;
            }
        }

        private void OnPanelCaptureLost(object s, MouseEventArgs e) { EndPanelDrag(true); }

        private void RefreshPanel()
        {
            toggle.Content = expanded ? "Missile Route  -" : "Missile Route  +";
            body.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
            scaleControls.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
            ApplyPanelScaleAndPosition();
            if (!expanded) return;

            activeRoutesToggle.Content = package.ShowActiveFlightRoutes ? "Flt" : "Flt-";
            activeRoutesToggle.Background = package.ShowActiveFlightRoutes ? selectedColor : idleColor;

            SyncTargetTabs();
            SyncLauncherRows();

            int activeIdx = package.ActiveIndex;
            bool reuseAll = !allSlotsDirty && !activeSlotDirty &&
                            cachedEvals != null && cachedEvals.Length == package.Slots.Count;
            bool reuseInactive = !allSlotsDirty && activeSlotDirty &&
                                 cachedEvals != null && cachedEvals.Length == package.Slots.Count;

            if (!reuseAll)
            {
                reservedTotalsValid = false;
                EnsureReservedTotals();
            }

            SlotEval[] evals = (reuseAll || reuseInactive) ? cachedEvals : new SlotEval[package.Slots.Count];
            if (reuseInactive)
            {
                evals[activeIdx] = EvaluateSlot(activeIdx);
            }
            else if (!reuseAll)
            {
                for (int s = 0; s < package.Slots.Count; s++) evals[s] = EvaluateSlot(s);
            }
            cachedEvals = evals;

            var readySubPlans = new List<TargetSubPlanInput>();
            ghostOverlays.Clear();
            int packageReadyTargets = 0;
            int packageTotalSalvo = 0;
            int firstBrokenTab = -1;

            for (int s = 0; s < package.Slots.Count; s++)
            {
                if (evals[s].HasReadyOrders)
                {
                    if (evals[s].ErrorCode > 0)
                    {
                        if (firstBrokenTab < 0) firstBrokenTab = s;
                    }
                    else if (evals[s].SubPlanInput != null)
                    {
                        readySubPlans.Add(evals[s].SubPlanInput);
                        packageReadyTargets++;
                        for (int k = 0; k < evals[s].SlotPlan.Items.Count; k++)
                            packageTotalSalvo += evals[s].SlotPlan.Items[k].Salvo;
                    }
                }
            }

            if (!reuseAll)
            {
                lastPackagePlan = readySubPlans.Count > 0
                    ? MultiAxisPlanner.BuildPackageLaunchPlan(readySubPlans, package.TotSyncEnabled, package.TotSpacingSeconds, context.CurrentSimTime)
                    : null;
            }
            allSlotsDirty = false;
            activeSlotDirty = false;

            if (package.ShowGhostRoutes)
            {
                for (int s = 0; s < package.Slots.Count; s++)
                {
                    if (s != activeIdx && (evals[s].HasTarget || package.Slots[s].Draft.Waypoints.Count > 0))
                    {
                        List<FeederLeg> gFeeders = evals[s].Feeders;
                        if (lastPackagePlan != null && evals[s].ErrorCode == 0 && evals[s].HasReadyOrders)
                        {
                            var pkgFeeders = new List<FeederLeg>();
                            for (int k = 0; k < lastPackagePlan.Items.Count; k++)
                            {
                                if (lastPackagePlan.Items[k].TargetIndex == s)
                                    pkgFeeders.Add(BuildFeederFromPlanItem(lastPackagePlan.Items[k], false));
                            }
                            if (pkgFeeders.Count > 0) gFeeders = pkgFeeders;
                        }
                        ghostOverlays.Add(new GhostDraftOverlay(package.Slots[s].Draft, gFeeders));
                    }
                }
            }

            for (int s = 0; s < tabButtons.Count && s < evals.Length; s++)
            {
                Button tb = tabButtons[s];
                bool isActive = (s == activeIdx);
                bool hasErr = evals[s].ErrorCode > 0;
                bool isReady = evals[s].HasReadyOrders && !hasErr;
                string txt = string.Format(
                    CultureInfo.InvariantCulture,
                    "T{0}{1}",
                    s + 1,
                    hasErr ? "!" : (isReady ? "\u2022" : string.Empty));
                if ((tb.Content as string) != txt) tb.Content = txt;
                tb.Background = hasErr ? rowErrorColor : (isActive ? selectedColor : (isReady ? readyTabColor : idleColor));
            }
            addTargetTab.IsEnabled = package.Slots.Count < StrikePackage.MaxTargets;
            removeTargetTab.IsEnabled = package.Slots.Count > 1;

            StrikeTargetSlot slot = ActiveSlot;
            RouteDraft draft = slot.Draft;
            SlotEval activeEval = evals[activeIdx];
            AmmoOption activeFilter = FindFilterChoice(slot.SelectedAmmoId);
            bool hasFleetAmmo = activeFilter != null && draft != null;
            bool isAllMix = hasFleetAmmo && IsAllMixFilter(activeFilter.AmmoId);

            bool showGhosts = package.ShowGhostRoutes;
            string ghostLbl = showGhosts ? "AllT" : "1T";
            if ((ghostToggle.Content as string) != ghostLbl) ghostToggle.Content = ghostLbl;
            ghostToggle.Background = (showGhosts && package.Slots.Count > 1) ? selectedColor : idleColor;
            ghostToggle.IsEnabled = hasFleetAmmo;

            currentFeeders.Clear();
            if (lastPackagePlan != null && activeEval.ErrorCode == 0 && activeEval.HasReadyOrders)
            {
                for (int i = 0; i < lastPackagePlan.Items.Count; i++)
                {
                    if (lastPackagePlan.Items[i].TargetIndex == activeIdx)
                        currentFeeders.Add(BuildFeederFromPlanItem(lastPackagePlan.Items[i], false));
                }
            }
            if (currentFeeders.Count == 0)
            {
                for (int i = 0; i < activeEval.Feeders.Count; i++) currentFeeders.Add(activeEval.Feeders[i]);
            }

            int eligibleEntryCount = 0;
            int checkedEntryCount = 0;
            int activeSalvoTotal = 0;
            var checkedShipKeys = new HashSet<object>();
            var eligibleShipKeys = new HashSet<object>();
            string singleCheckedName = null;

            for (int i = 0; i < allEntries.Count && i < rowControls.Count; i++)
            {
                LauncherAmmoEntry entry = allEntries[i];
                LauncherRowUi row = rowControls[i];
                bool matchesFilter = hasFleetAmmo && MatchesFilter(entry.Ammo.AmmoId, activeFilter.AmmoId);
                int freeRounds = GetFreeAmmoForSlot(activeIdx, entry);
                bool canSelect = matchesFilter && freeRounds > 0;
                if (canSelect)
                {
                    eligibleEntryCount++;
                    eligibleShipKeys.Add(entry.Launcher.Key);
                }

                bool isChecked = canSelect && slot.CheckedEntries.Contains(entry.Key);
                int entrySalvo = isChecked ? slot.GetSalvoFor(entry.Key, freeRounds) : 0;
                if (isChecked)
                {
                    checkedEntryCount++;
                    activeSalvoTotal += entrySalvo;
                    checkedShipKeys.Add(entry.Launcher.Key);
                    singleCheckedName = entry.Launcher.Name;
                }

                int errCode = 0;
                if (isChecked) activeEval.EntryErrorCode.TryGetValue(entry.Key, out errCode);

                string badge = errCode == 1 ? " OVER" : (errCode == 2 ? " MIN" : (errCode == 3 ? " N/A" : (errCode == 4 ? " WP>3" : string.Empty)));
                string countText = freeRounds < entry.Ammo.AvailableCount
                    ? string.Format(CultureInfo.InvariantCulture, "{0}/{1}", freeRounds, entry.Ammo.AvailableCount)
                    : string.Format(CultureInfo.InvariantCulture, "{0}", freeRounds);
                string unitLabel = entry.Launcher.IsAircraft ? ("[Air] " + entry.Launcher.Name) : entry.Launcher.Name;

                string rowLabel;
                if (isAllMix)
                {
                    rowLabel = string.Format(
                        CultureInfo.InvariantCulture,
                        "{0} {1} \u00B7 {2} ({3}){4}",
                        isChecked ? "[x]" : "[ ]",
                        unitLabel,
                        ShortAmmoTag(entry.Ammo.DisplayName),
                        countText,
                        badge);
                }
                else if (matchesFilter)
                {
                    rowLabel = string.Format(
                        CultureInfo.InvariantCulture,
                        "{0} {1} ({2}){3}",
                        isChecked ? "[x]" : "[ ]",
                        unitLabel,
                        countText,
                        badge);
                }
                else
                {
                    rowLabel = string.Format(
                        CultureInfo.InvariantCulture,
                        "[ ] {0} ({1})",
                        unitLabel,
                        entry.Ammo.DisplayName);
                }

                string salvoStr = isChecked
                    ? string.Format(CultureInfo.InvariantCulture, "x{0}", entrySalvo)
                    : "--";
                int stateCode = !canSelect ? 0 : (!isChecked ? 1 : (errCode > 0 ? 3 : 2));

                if (row.LastLabel != rowLabel)
                {
                    row.ToggleBtn.Content = rowLabel;
                    row.LastLabel = rowLabel;
                }
                if (row.LastSalvo != salvoStr)
                {
                    row.SalvoText.Text = salvoStr;
                    row.LastSalvo = salvoStr;
                }
                if (row.LastStateCode != stateCode)
                {
                    row.ToggleBtn.IsEnabled = canSelect;
                    row.ToggleBtn.Background = stateCode == 3 ? rowErrorColor : (stateCode == 2 ? rowCheckedColor : rowIdleColor);
                    row.SalvoText.Foreground = isChecked ? brightTextBrush : mutedTextBrush;
                    row.LastStateCode = stateCode;
                }

                row.MinusBtn.IsEnabled = isChecked && entrySalvo > 1;
                row.PlusBtn.IsEnabled = isChecked && entrySalvo < freeRounds;
            }

            if (checkedShipKeys.Count == 1 && !string.IsNullOrEmpty(singleCheckedName))
                launcherName.Text = singleCheckedName;
            else if (checkedShipKeys.Count > 1)
                launcherName.Text = string.Format(CultureInfo.InvariantCulture, "{0}/{1} Ships Selected", checkedShipKeys.Count, eligibleShipKeys.Count);
            else if (launchers.Count > 0)
                launcherName.Text = string.Format(CultureInfo.InvariantCulture, "0/{0} Ships Selected", eligibleShipKeys.Count);
            else
                launcherName.Text = "No Missile Launchers";

            LauncherInfo anchor = GetFormationAnchor();
            presetThis.IsEnabled = FindLauncher(context.MapSelectedLauncherKey) != null || checkedEntryCount > 0;
            presetFormation.IsEnabled = anchor != null && anchor.FormationKey != null && eligibleEntryCount > 0;
            presetAll.IsEnabled = eligibleEntryCount > 0;

            presetThis.Background = !slot.SelectionPinned && checkedShipKeys.Count == 1 ? selectedColor : idleColor;
            presetAll.Background = slot.SelectionPinned && eligibleEntryCount > 0 && checkedEntryCount == eligibleEntryCount ? selectedColor : idleColor;
            presetFormation.Background = idleColor;

            prevAmmo.IsEnabled = filterChoices.Count > 1;
            nextAmmo.IsEnabled = filterChoices.Count > 1;
            if (hasFleetAmmo)
            {
                ammoLabel.Text = string.Format(CultureInfo.InvariantCulture, "{0} ({1})", activeFilter.DisplayName, activeFilter.AvailableCount);
                salvoLabel.Text = packageReadyTargets > 1
                    ? string.Format(CultureInfo.InvariantCulture, "T{0}: x{1} (All x{2})", activeIdx + 1, activeSalvoTotal, packageTotalSalvo)
                    : string.Format(CultureInfo.InvariantCulture, "Total x{0}", activeSalvoTotal);
            }
            else
            {
                ammoLabel.Text = "No supported missiles onboard";
                salvoLabel.Text = "Total x0";
            }

            int axes = draft != null ? draft.AxisCount : 1;
            axisCountLabel.Text = axes.ToString(CultureInfo.InvariantCulture);
            axis1.Background = axes == 1 ? selectedColor : idleColor;
            axis8.Background = axes == MultiAxisPlanner.MaxAxes ? selectedColor : idleColor;
            axis1.IsEnabled = hasFleetAmmo;
            axis8.IsEnabled = hasFleetAmmo;
            axisMinus.IsEnabled = hasFleetAmmo && axes > 1;
            axisPlus.IsEnabled = hasFleetAmmo && axes < MultiAxisPlanner.MaxAxes;

            bool totOn = package.TotSyncEnabled;
            totToggle.Content = !totOn
                ? "TOT Off"
                : string.Format(CultureInfo.InvariantCulture, "TOT {0:0}s", package.TotSpacingSeconds);
            totToggle.Background = totOn ? selectedColor : idleColor;
            totToggle.IsEnabled = hasFleetAmmo;

            ipRadius.Content = string.Format(CultureInfo.InvariantCulture, "{0:0}nm", draft != null ? draft.IpRadiusNmi : 20.0);
            ipRadius.IsEnabled = hasFleetAmmo && axes > 1;

            double sectorArc = draft != null ? draft.SectorArcDeg : MultiAxisPlanner.DefaultSectorArcDeg;
            double sectorRot = draft != null ? draft.SectorRotationDeg : 0.0;
            bool sectorEnabled = hasFleetAmmo && axes > 1;
            bool customArc = sectorArc < MultiAxisPlanner.MaxSectorArcDeg - 0.5;
            bool customRot = Math.Abs(sectorRot) >= 0.5;
            arcValue.Content = string.Format(CultureInfo.InvariantCulture, "{0:0}\u00B0", sectorArc);
            arcValue.Background = (sectorEnabled && customArc) ? selectedColor : idleColor;
            arcValue.IsEnabled = sectorEnabled;
            arcMinus.IsEnabled = sectorEnabled && sectorArc > MultiAxisPlanner.MinSectorArcDeg + 0.5;
            arcPlus.IsEnabled = sectorEnabled && sectorArc < MultiAxisPlanner.MaxSectorArcDeg - 0.5;

            dirReset.Content = customRot
                ? string.Format(CultureInfo.InvariantCulture, "{0:+0;-0;0}\u00B0", sectorRot)
                : "Auto";
            dirReset.Background = (sectorEnabled && customRot) ? selectedColor : idleColor;
            dirReset.IsEnabled = sectorEnabled;
            dirLeft.IsEnabled = sectorEnabled;
            dirRight.IsEnabled = sectorEnabled;

            bool hasLrasmInFleet = HasLrasmAvailableInFleet(slot);
            bool atrAuto = draft == null || draft.LrasmAutoSelect;
            atrToggle.Content = atrAuto ? "ATR Auto" : "ATR Focus";
            atrToggle.Background = (hasLrasmInFleet && atrAuto) ? selectedColor : idleColor;
            atrToggle.IsEnabled = hasLrasmInFleet;

            int effectiveMaxWps = GetEffectiveMaxWaypointsForActiveSlot();
            addWp.IsEnabled = hasFleetAmmo && draft.Waypoints.Count < effectiveMaxWps;
            pickTarget.IsEnabled = hasFleetAmmo;
            undo.IsEnabled = draft != null && draft.UndoStack.Count > 0;
            clear.IsEnabled = draft != null && (draft.Waypoints.Count > 0 || draft.HasTarget || draft.AxisBranches.Count > 0);

            browse.Background = tool == Tool.Browse ? selectedColor : idleColor;
            addWp.Background = tool == Tool.Waypoints ? selectedColor : idleColor;
            pickTarget.Background = tool == Tool.Target ? selectedColor : idleColor;

            bool canLaunch = false;
            string blockReason = null;
            trunkOverRange = false;

            if (!hasFleetAmmo)
            {
                targetInfo.Text = "Target: --";
                routeMetrics.Text = "Route: --";
                routeMetrics.Foreground = normalMetricsBrush;
            }
            else
            {
                GeoPosition activeTargetGeo = GeoPosition.zero;
                bool activeHasTarget = draft.TryGetCurrentTargetGeo(out activeTargetGeo);
                if (activeHasTarget)
                {
                    string prefix = draft.TargetObject != null ? "[Unit] " : "[Coord] ";
                    string label = !string.IsNullOrEmpty(draft.TargetLabel)
                        ? draft.TargetLabel
                        : RouteDraft.FormatGeoLabel(activeTargetGeo);
                    string leadTag = draft.HasPredictedLead
                        ? string.Format(CultureInfo.InvariantCulture, " \u00B7 Lead {0:0.0}nm", draft.PredictedLeadNmi)
                        : string.Empty;
                    targetInfo.Text = string.Format(CultureInfo.InvariantCulture, "T{0}: {1}{2}{3}", activeIdx + 1, prefix, label, leadTag);
                }
                else
                {
                    targetInfo.Text = string.Format(CultureInfo.InvariantCulture, "T{0}: Target not set", activeIdx + 1);
                }

                float displayMaxRange = activeEval.MinCheckedMaxRangeNmi < float.MaxValue
                    ? activeEval.MinCheckedMaxRangeNmi
                    : activeFilter.MaxRangeNmi;

                if (checkedEntryCount == 0 && packageReadyTargets == 0)
                {
                    routeMetrics.Text = string.Format(CultureInfo.InvariantCulture, "{0} WP \u00B7 Max {1:0} nm", draft.Waypoints.Count, displayMaxRange);
                    routeMetrics.Foreground = normalMetricsBrush;
                    blockReason = "Check ships above or press Form / All.";
                }
                else if (activeEval.HasReadyOrders && activeEval.SlotPlan != null)
                {
                    StrikeLaunchPlan sp = activeEval.SlotPlan;
                    int itemCount = sp.Items.Count;
                    double etaMin = sp.MaxFlightSeconds / 60.0;
                    trunkOverRange = activeEval.OverRangeItems > 0 && activeEval.OverRangeItems == itemCount;

                    if (activeEval.OverRangeItems > 0)
                    {
                        routeMetrics.Text = itemCount == 1
                            ? string.Format(CultureInfo.InvariantCulture, "OVER RANGE: {0:0.0} / {1:0} nm ({2} WP)", sp.MaxRouteNmi, displayMaxRange, draft.Waypoints.Count)
                            : string.Format(CultureInfo.InvariantCulture, "OVER RANGE: {0}/{1} legs (max {2:0.0} / {3:0} nm)", activeEval.OverRangeItems, itemCount, sp.MaxRouteNmi, displayMaxRange);
                        routeMetrics.Foreground = warningMetricsBrush;
                        blockReason = checkedEntryCount == 1 ? "Shorten route or reduce IP radius." : "Uncheck OVER rows or shorten route.";
                    }
                    else if (activeEval.UnderMinItems > 0)
                    {
                        routeMetrics.Text = string.Format(CultureInfo.InvariantCulture, "TOO CLOSE: {0}/{1} legs", activeEval.UnderMinItems, itemCount);
                        routeMetrics.Foreground = warningMetricsBrush;
                        blockReason = "Target is inside minimum launch range.";
                    }
                    else if (activeEval.TargetErrItems > 0)
                    {
                        routeMetrics.Text = string.Format(CultureInfo.InvariantCulture, "{0} WP \u00B7 {1:0.0} / {2:0} nm \u00B7 ~{3:0}m", draft.Waypoints.Count, sp.MaxRouteNmi, displayMaxRange, etaMin);
                        routeMetrics.Foreground = normalMetricsBrush;
                        blockReason = activeEval.FirstTargetErr;
                    }
                    else if (activeEval.OverWpItems > 0)
                    {
                        routeMetrics.Text = string.Format(CultureInfo.InvariantCulture, "WP LIMIT (>3): {0}/{1} Harpoon 1C legs", activeEval.OverWpItems, itemCount);
                        routeMetrics.Foreground = warningMetricsBrush;
                        blockReason = "Harpoon Block 1C (84D) supports max 3 total waypoints (reduce WPs or axes).";
                    }
                    else
                    {
                        StrikeLaunchPlan effPlan = lastPackagePlan ?? sp;
                        StrikeLaunchPlan routeSpan = packageReadyTargets > 1 ? sp : effPlan;
                        double effEtaMin = routeSpan.MaxFlightSeconds / 60.0;
                        double staggerSec = effPlan.MaxDelaySeconds;
                        int doglegs = effPlan.AirDoglegCount;
                        bool aircraftStillHolding = false;
                        for (int i = 0; i < effPlan.Items.Count; i++)
                        {
                            if (effPlan.Items[i].Launcher != null && effPlan.Items[i].Launcher.IsAircraft &&
                                effPlan.Items[i].DelaySeconds > 60.0)
                            {
                                aircraftStillHolding = true;
                                break;
                            }
                        }
                        string stagger = (totOn && staggerSec > MultiAxisPlanner.ImmediateReleaseThresholdSec)
                            ? (" \u00B7 TOT +" + TotScheduler.FormatDuration(staggerSec) + (doglegs > 0 ? " +Dogleg" : string.Empty))
                            : (doglegs > 0 ? " \u00B7 Dogleg Sync" : string.Empty);
                        if (packageReadyTargets > 1)
                        {
                            routeMetrics.Text = string.Format(
                                CultureInfo.InvariantCulture,
                                "Pkg {0}T \u00B7 {1}-Ax {2:0.0}-{3:0.0}nm{4}",
                                packageReadyTargets, axes, routeSpan.MinRouteNmi, routeSpan.MaxRouteNmi, stagger);
                        }
                        else if (axes > 1)
                        {
                            string sectorTag = string.Empty;
                            if (customArc && customRot)
                                sectorTag = string.Format(CultureInfo.InvariantCulture, " {0:0}\u00B0/{1:+0;-0;0}\u00B0", sectorArc, sectorRot);
                            else if (customArc)
                                sectorTag = string.Format(CultureInfo.InvariantCulture, " {0:0}\u00B0", sectorArc);
                            else if (customRot)
                                sectorTag = string.Format(CultureInfo.InvariantCulture, " {0:+0;-0;0}\u00B0", sectorRot);
                            routeMetrics.Text = string.Format(
                                CultureInfo.InvariantCulture,
                                "{0}-Axis{5} \u00B7 {1:0.0}-{2:0.0}/{3:0}nm{4}",
                                axes, routeSpan.MinRouteNmi, routeSpan.MaxRouteNmi, displayMaxRange, stagger, sectorTag);
                        }
                        else if (checkedEntryCount == 1)
                        {
                            routeMetrics.Text = string.Format(
                                CultureInfo.InvariantCulture,
                                "{0} WP \u00B7 {1:0.0} / {2:0} nm \u00B7 ~{3:0}m",
                                draft.Waypoints.Count, routeSpan.MaxRouteNmi, displayMaxRange, effEtaMin);
                        }
                        else
                        {
                            routeMetrics.Text = string.Format(
                                CultureInfo.InvariantCulture,
                                "{0} WP \u00B7 {1:0.0}-{2:0.0}/{3:0}nm{4}",
                                draft.Waypoints.Count, routeSpan.MinRouteNmi, routeSpan.MaxRouteNmi, displayMaxRange, stagger);
                        }
                        routeMetrics.Foreground = normalMetricsBrush;

                        if (firstBrokenTab >= 0)
                        {
                            blockReason = string.Format(CultureInfo.InvariantCulture, "Fix T{0} error before Launch All.", firstBrokenTab + 1);
                        }
                        else
                        {
                            canLaunch = packageTotalSalvo > 0;
                            if (axes > 1 && activeSalvoTotal < axes)
                                blockReason = string.Format(CultureInfo.InvariantCulture, "Note: x{0} covers {0} of {1} axes.", activeSalvoTotal, axes);
                            else if (aircraftStillHolding)
                                blockReason = "Note: Aircraft TOT hold >1m (range cap) \u2014 keep air group on course.";
                            else if (doglegs > 0)
                                blockReason = "Air Dogleg Sync: all aircraft pickle immediately.";
                            else if (activeEval.FirstWpCloseCount > 0)
                                blockReason = "Note: WP1 is under 3 nm from a launcher.";
                        }
                    }
                }
                else
                {
                    routeMetrics.Text = packageReadyTargets > 0
                        ? string.Format(CultureInfo.InvariantCulture, "Pkg {0}T ready ({1}x) \u00B7 T{2} incomplete", packageReadyTargets, packageTotalSalvo, activeIdx + 1)
                        : string.Format(CultureInfo.InvariantCulture, "{0} WP \u00B7 Max {1:0} nm", draft.Waypoints.Count, displayMaxRange);
                    routeMetrics.Foreground = normalMetricsBrush;
                    if (firstBrokenTab >= 0)
                        blockReason = string.Format(CultureInfo.InvariantCulture, "Fix T{0} error before Launch All.", firstBrokenTab + 1);
                    else if (packageReadyTargets > 0)
                        canLaunch = true;
                }
            }

            int pendingWaves = TotScheduler.PendingCount;
            if (pendingWaves > 0)
            {
                cancelTot.Visibility = Visibility.Visible;
                cancelTot.Content = string.Format(CultureInfo.InvariantCulture, "Cancel ({0})", TotScheduler.TotalPendingMissiles);
            }
            else
            {
                cancelTot.Visibility = Visibility.Collapsed;
            }

            launch.IsEnabled = canLaunch;
            launch.Background = canLaunch ? launchReadyColor : idleColor;
            if (packageReadyTargets > 1)
                launch.Content = string.Format(CultureInfo.InvariantCulture, "Launch All ({0})", packageTotalSalvo);
            else if (packageTotalSalvo > 0 && (checkedEntryCount > 1 || axes > 1 || package.Slots.Count > 1))
                launch.Content = string.Format(CultureInfo.InvariantCulture, "Launch ({0})", packageTotalSalvo);
            else
                launch.Content = "Launch";

            if (draggedIndex >= 0)
            {
                statusText.Text = string.Format(CultureInfo.InvariantCulture, "Moving WP #{0}...", draggedIndex + 1);
            }
            else if (draggedAxis >= 0)
            {
                statusText.Text = string.Format(CultureInfo.InvariantCulture, "Moving Axis #{0} node...", draggedAxis + 1);
            }
            else if (hoveredIndex >= 0 && draft != null && hoveredIndex < draft.Waypoints.Count)
            {
                statusText.Text = string.Format(CultureInfo.InvariantCulture, "WP #{0}: L-drag to move, R-click to delete.", hoveredIndex + 1);
            }
            else if (hoveredAxis >= 0)
            {
                statusText.Text = string.Format(CultureInfo.InvariantCulture, "Axis #{0} WP #{1}: L-drag to adjust flank.", hoveredAxis + 1, hoveredBranchNode + 1);
            }
            else if (pendingWaves > 0 && string.IsNullOrEmpty(feedbackMessage))
            {
                double nextIn = TotScheduler.GetNextReleaseInSeconds(context.CurrentSimTime);
                statusText.Text = string.Format(
                    CultureInfo.InvariantCulture,
                    "TOT queue: {0} wave{1} ({2}x) \u00B7 next {3}",
                    pendingWaves,
                    pendingWaves == 1 ? string.Empty : "s",
                    TotScheduler.TotalPendingMissiles,
                    TotScheduler.FormatDuration(nextIn));
            }
            else if (!string.IsNullOrEmpty(feedbackMessage))
            {
                statusText.Text = feedbackMessage;
            }
            else if (!string.IsNullOrEmpty(blockReason))
            {
                statusText.Text = blockReason;
            }
            else
            {
                switch (tool)
                {
                    case Tool.Waypoints:
                        statusText.Text = "L-click adds/inserts WP. Drag diamond to move, R-click deletes.";
                        break;
                    case Tool.Target:
                        statusText.Text = "Click a known contact or map coordinate to set target.";
                        break;
                    default:
                        statusText.Text = hasFleetAmmo
                            ? "All Mix combines TLAM/LRASM/NSM/SLAM-ER/Harpoon. +T adds up to 20 targets."
                            : "No friendly strike ships, subs, or airborne aircraft.";
                        break;
                }
            }
        }

        private void OnToggle(object s, RoutedEventArgs e)
        {
            expanded = !expanded;
            if (expanded)
            {
                SyncLaunchersAndSelection();
                allSlotsDirty = true;
                activeSlotDirty = true;
            }
            ClearHover();
            SetTool(Tool.Browse);
            e.Handled = true;
        }

        private void OnActiveRoutesToggle(object s, RoutedEventArgs e)
        {
            package.ShowActiveFlightRoutes = !package.ShowActiveFlightRoutes;
            context.ShowActiveFlightRoutes = package.ShowActiveFlightRoutes;
            feedbackMessage = package.ShowActiveFlightRoutes
                ? "Active missile route overlay ON (auto-lightweight at 96+)."
                : "Active missile route overlay OFF (native tactical lines remain).";
            activeArtworkDirty = true;
            RefreshPanel();
            e.Handled = true;
        }

        private void OnSelectTargetTab(int index)
        {
            if (index < 0 || index >= package.Slots.Count || index == package.ActiveIndex) return;
            package.ActiveIndex = index;
            ClearHover();
            EndPress();
            feedbackMessage = string.Format(CultureInfo.InvariantCulture, "Editing target tab T{0}.", index + 1);
            artworkDirty = true;
            RefreshPanel();
        }

        private void OnAddTargetTab(object s, RoutedEventArgs e)
        {
            if (package.AddSlot())
            {
                ClearHover();
                EndPress();
                feedbackMessage = string.Format(CultureInfo.InvariantCulture, "Added T{0}. Select launchers and Set Target.", package.ActiveIndex + 1);
                reservedTotalsValid = false;
                allSlotsDirty = true;
                activeSlotDirty = true;
                artworkDirty = true;
                RefreshPanel();
                targetTabsScroll.ScrollToBottom();
            }
            e.Handled = true;
        }

        private void OnRemoveTargetTab(object s, RoutedEventArgs e)
        {
            if (package.RemoveSlot(package.ActiveIndex))
            {
                ClearHover();
                EndPress();
                feedbackMessage = string.Format(CultureInfo.InvariantCulture, "Removed tab. Now editing T{0}.", package.ActiveIndex + 1);
                reservedTotalsValid = false;
                allSlotsDirty = true;
                activeSlotDirty = true;
                artworkDirty = true;
                RefreshPanel();
            }
            e.Handled = true;
        }

        private void OnGhostToggle(object s, RoutedEventArgs e)
        {
            package.ShowGhostRoutes = !package.ShowGhostRoutes;
            feedbackMessage = package.ShowGhostRoutes
                ? "Showing ghost routes for all targets."
                : "Showing active target route only (ghosts hidden).";
            artworkDirty = true;
            RefreshPanel();
            e.Handled = true;
        }

        private void OnAxisSelected(int count)
        {
            RouteDraft d = ActiveDraft;
            if (d == null) return;
            d.SetAxisCount(count);
            feedbackMessage = d.AxisCount > 1
                ? string.Format(CultureInfo.InvariantCulture, "{0}-Axis attack ready (drag branch nodes to adjust).", d.AxisCount)
                : "Single-axis route mode.";
            ClearHover();
            activeSlotDirty = true;
            artworkDirty = true;
            RefreshPanel();
        }

        private void OnAxis1(object s, RoutedEventArgs e) { OnAxisSelected(1); e.Handled = true; }
        private void OnAxisMinus(object s, RoutedEventArgs e) { OnAxisSelected(ActiveDraft.AxisCount - 1); e.Handled = true; }
        private void OnAxisPlus(object s, RoutedEventArgs e) { OnAxisSelected(ActiveDraft.AxisCount + 1); e.Handled = true; }
        private void OnAxis8(object s, RoutedEventArgs e) { OnAxisSelected(MultiAxisPlanner.MaxAxes); e.Handled = true; }

        private void OnTotToggle(object s, RoutedEventArgs e)
        {
            package.CycleTotMode();
            if (!package.TotSyncEnabled)
            {
                feedbackMessage = "TOT sync OFF (all waves launch immediately).";
            }
            else if (package.TotSpacingSeconds < 1.0)
            {
                feedbackMessage = "TOT 0s: tight simultaneous arrival.";
            }
            else
            {
                feedbackMessage = string.Format(
                    CultureInfo.InvariantCulture,
                    "TOT {0:0}s: opposite-side staggered arrival & corridor separation.",
                    package.TotSpacingSeconds);
            }
            allSlotsDirty = true;
            activeSlotDirty = true;
            artworkDirty = true;
            RefreshPanel();
            e.Handled = true;
        }

        private void OnIpRadius(object s, RoutedEventArgs e)
        {
            double r = ActiveDraft.CycleIpRadius();
            feedbackMessage = string.Format(CultureInfo.InvariantCulture, "Terminal IP ring set to {0:0} nm.", r);
            ClearHover();
            activeSlotDirty = true;
            artworkDirty = true;
            RefreshPanel();
            e.Handled = true;
        }

        private bool HasLrasmAvailableInFleet(StrikeTargetSlot slot)
        {
            if (launchers == null || launchers.Count == 0) return false;
            string filter = slot != null ? slot.SelectedAmmoId : StrikeTargetSlot.AllMixAmmoId;
            bool isAllMix = string.IsNullOrEmpty(filter) || filter == StrikeTargetSlot.AllMixAmmoId;
            if (!isAllMix && !TomahawkCatalog.IsLrasmAmmoId(filter)) return false;

            for (int i = 0; i < launchers.Count; i++)
            {
                LauncherInfo ship = launchers[i];
                if (ship == null || ship.Ammos == null) continue;
                for (int a = 0; a < ship.Ammos.Count; a++)
                {
                    if (ship.Ammos[a] != null && ship.Ammos[a].AvailableCount > 0 &&
                        TomahawkCatalog.IsLrasmAmmoId(ship.Ammos[a].AmmoId))
                        return true;
                }
            }
            return false;
        }

        private void OnAtrToggle(object s, RoutedEventArgs e)
        {
            RouteDraft d = ActiveDraft;
            if (d == null) return;
            d.LrasmAutoSelect = !d.LrasmAutoSelect;
            feedbackMessage = d.LrasmAutoSelect
                ? "LRASM ATR Auto: cooperative multi-target allocation (LRASM only)."
                : "LRASM ATR Focus: all LRASMs concentrate on the chosen target.";
            activeSlotDirty = true;
            RefreshPanel();
            e.Handled = true;
        }

        private void StepSectorArcUi(double deltaDeg)
        {
            RouteDraft d = ActiveDraft;
            if (d == null || d.AxisCount <= 1) return;
            if (d.StepSectorArc(deltaDeg))
            {
                feedbackMessage = string.Format(CultureInfo.InvariantCulture, "Attack sector arc set to {0:0}\u00B0.", d.SectorArcDeg);
                ClearHover();
                activeSlotDirty = true;
                artworkDirty = true;
                RefreshPanel();
            }
        }

        private void OnArcMinus(object s, RoutedEventArgs e)
        {
            StepSectorArcUi(-MultiAxisPlanner.SectorArcStepDeg);
            e.Handled = true;
        }

        private void OnArcPlus(object s, RoutedEventArgs e)
        {
            StepSectorArcUi(MultiAxisPlanner.SectorArcStepDeg);
            e.Handled = true;
        }

        private void OnArcValue(object s, RoutedEventArgs e)
        {
            RouteDraft d = ActiveDraft;
            if (d != null && d.AxisCount > 1)
            {
                double next = d.CycleSectorArcPreset();
                feedbackMessage = next >= 359.5
                    ? "Attack sector set to full 360\u00B0 surround."
                    : string.Format(CultureInfo.InvariantCulture, "Attack sector preset: {0:0}\u00B0 fan.", next);
                ClearHover();
                activeSlotDirty = true;
                artworkDirty = true;
                RefreshPanel();
            }
            e.Handled = true;
        }

        private void OnArcWheel(object s, MouseWheelEventArgs e)
        {
            RouteDraft d = ActiveDraft;
            if (!expanded || d == null || d.AxisCount <= 1 || filterChoices.Count == 0 || e.Delta == 0) return;
            StepSectorArcUi(e.Delta > 0 ? MultiAxisPlanner.SectorArcStepDeg : -MultiAxisPlanner.SectorArcStepDeg);
            e.Handled = true;
        }

        private void StepSectorRotationUi(double deltaDeg)
        {
            RouteDraft d = ActiveDraft;
            if (d == null || d.AxisCount <= 1) return;
            if (d.StepSectorRotation(deltaDeg))
            {
                feedbackMessage = Math.Abs(d.SectorRotationDeg) < 0.5
                    ? "Sector direction aligned to Auto (approach bearing)."
                    : string.Format(CultureInfo.InvariantCulture, "Sector rotated {0:+0;-0;0}\u00B0 from approach.", d.SectorRotationDeg);
                ClearHover();
                activeSlotDirty = true;
                artworkDirty = true;
                RefreshPanel();
            }
        }

        private void OnDirLeft(object s, RoutedEventArgs e)
        {
            StepSectorRotationUi(-MultiAxisPlanner.SectorRotationStepDeg);
            e.Handled = true;
        }

        private void OnDirRight(object s, RoutedEventArgs e)
        {
            StepSectorRotationUi(MultiAxisPlanner.SectorRotationStepDeg);
            e.Handled = true;
        }

        private void OnDirReset(object s, RoutedEventArgs e)
        {
            RouteDraft d = ActiveDraft;
            if (d != null && d.AxisCount > 1 && d.ResetSectorRotation())
            {
                feedbackMessage = "Sector direction reset to Auto (approach bearing).";
                ClearHover();
                activeSlotDirty = true;
                artworkDirty = true;
                RefreshPanel();
            }
            e.Handled = true;
        }

        private void OnDirWheel(object s, MouseWheelEventArgs e)
        {
            RouteDraft d = ActiveDraft;
            if (!expanded || d == null || d.AxisCount <= 1 || filterChoices.Count == 0 || e.Delta == 0) return;
            StepSectorRotationUi(e.Delta > 0 ? MultiAxisPlanner.SectorRotationStepDeg : -MultiAxisPlanner.SectorRotationStepDeg);
            e.Handled = true;
        }

        private void OnCancelTot(object s, RoutedEventArgs e)
        {
            int cancelled = TotScheduler.CancelAll();
            feedbackMessage = string.Format(
                CultureInfo.InvariantCulture,
                "Cancelled {0} pending TOT wave{1}.",
                cancelled,
                cancelled == 1 ? string.Empty : "s");
            artworkDirty = true;
            RefreshPanel();
            e.Handled = true;
        }

        private void OnToggleEntry(LauncherAmmoKey key)
        {
            StrikeTargetSlot slot = ActiveSlot;
            LauncherAmmoEntry entry = FindEntry(key);
            if (entry == null || string.IsNullOrEmpty(slot.SelectedAmmoId)) return;
            if (!MatchesFilter(entry.Ammo.AmmoId, slot.SelectedAmmoId)) return;
            int free = GetFreeAmmoForSlot(package.ActiveIndex, entry);
            if (free <= 0) return;

            slot.SelectionPinned = true;
            if (slot.CheckedEntries.Contains(key))
                slot.CheckedEntries.Remove(key);
            else
            {
                slot.CheckedEntries.Add(key);
                slot.GetSalvoFor(key, free);
            }
            feedbackMessage = null;
            reservedTotalsValid = false;
            allSlotsDirty = true;
            activeSlotDirty = true;
            artworkDirty = true;
            RefreshPanel();
        }

        private void OnAdjustEntrySalvo(LauncherAmmoKey key, int delta)
        {
            StrikeTargetSlot slot = ActiveSlot;
            LauncherAmmoEntry entry = FindEntry(key);
            if (entry == null || !slot.CheckedEntries.Contains(key)) return;
            int free = GetFreeAmmoForSlot(package.ActiveIndex, entry);
            if (free <= 0) return;

            slot.SelectionPinned = true;
            int current = slot.GetSalvoFor(key, free);
            int next = current + delta;
            if (next < 1) next = 1;
            if (next > free) next = free;
            slot.SalvoByEntry[key] = next;
            feedbackMessage = null;
            reservedTotalsValid = false;
            allSlotsDirty = true;
            activeSlotDirty = true;
            artworkDirty = true;
            RefreshPanel();
        }

        private bool IsEntryCompatibleWithCurrentTarget(LauncherAmmoEntry entry, RouteDraft d)
        {
            if (entry == null || d == null) return true;
            GeoPosition tGeo;
            if (!d.TryGetCurrentTargetGeo(out tGeo)) return true;
            PickedContact contact = d.TargetObject != null
                ? new PickedContact(d.TargetObject, d.TargetContact, tGeo, d.TargetLabel)
                : null;
            string reason;
            return context.ValidateTarget(entry.Launcher.Key, entry.Ammo, contact, out reason);
        }

        private void OnPresetThis(object s, RoutedEventArgs e)
        {
            StrikeTargetSlot slot = ActiveSlot;
            slot.SelectionPinned = false;
            LauncherInfo mapShip = FindLauncher(context.MapSelectedLauncherKey);
            if (mapShip == null) mapShip = GetFormationAnchor();
            slot.CheckedEntries.Clear();
            reservedTotalsValid = false;
            if (mapShip != null)
            {
                LauncherAmmoEntry picked = PickDefaultEntryForShip(package.ActiveIndex, mapShip, slot.SelectedAmmoId);
                if (picked == null && mapShip.Ammos.Count > 0)
                {
                    slot.SelectedAmmoId = fleetAmmos.Count > 1 ? StrikeTargetSlot.AllMixAmmoId : mapShip.Ammos[0].AmmoId;
                    picked = PickDefaultEntryForShip(package.ActiveIndex, mapShip, slot.SelectedAmmoId);
                }
                if (picked != null)
                {
                    slot.CheckedEntries.Add(picked.Key);
                    slot.GetSalvoFor(picked.Key, GetFreeAmmoForSlot(package.ActiveIndex, picked));
                }
            }
            feedbackMessage = null;
            reservedTotalsValid = false;
            allSlotsDirty = true;
            activeSlotDirty = true;
            artworkDirty = true;
            RefreshPanel();
            e.Handled = true;
        }

        private void OnPresetFormation(object s, RoutedEventArgs e)
        {
            StrikeTargetSlot slot = ActiveSlot;
            LauncherInfo anchor = GetFormationAnchor();
            AmmoOption filter = FindFilterChoice(slot.SelectedAmmoId);
            if (anchor == null || filter == null) { e.Handled = true; return; }
            if (anchor.FormationKey == null)
            {
                feedbackMessage = anchor.Name + " is not in a formation.";
                artworkDirty = true;
                RefreshPanel();
                e.Handled = true;
                return;
            }

            slot.SelectionPinned = true;
            slot.CheckedEntries.Clear();
            reservedTotalsValid = false;
            var ships = new HashSet<object>();
            bool filterByTarget = IsAllMixFilter(filter.AmmoId) && slot.Draft.HasTarget;
            for (int i = 0; i < allEntries.Count; i++)
            {
                LauncherAmmoEntry entry = allEntries[i];
                if (!ReferenceEquals(entry.Launcher.FormationKey, anchor.FormationKey)) continue;
                if (!MatchesFilter(entry.Ammo.AmmoId, filter.AmmoId)) continue;
                int free = GetFreeAmmoForSlot(package.ActiveIndex, entry);
                if (free <= 0) continue;
                if (filterByTarget && !IsEntryCompatibleWithCurrentTarget(entry, slot.Draft)) continue;
                slot.CheckedEntries.Add(entry.Key);
                slot.GetSalvoFor(entry.Key, free);
                ships.Add(entry.Launcher.Key);
            }
            feedbackMessage = string.Format(
                CultureInfo.InvariantCulture,
                "Selected {0} formation ship{1} ({2}).",
                ships.Count, ships.Count == 1 ? string.Empty : "s", filter.DisplayName);
            reservedTotalsValid = false;
            allSlotsDirty = true;
            activeSlotDirty = true;
            artworkDirty = true;
            RefreshPanel();
            e.Handled = true;
        }

        private void OnPresetAll(object s, RoutedEventArgs e)
        {
            StrikeTargetSlot slot = ActiveSlot;
            AmmoOption filter = FindFilterChoice(slot.SelectedAmmoId);
            if (filter == null) { e.Handled = true; return; }

            slot.SelectionPinned = true;
            slot.CheckedEntries.Clear();
            reservedTotalsValid = false;
            var ships = new HashSet<object>();
            bool filterByTarget = IsAllMixFilter(filter.AmmoId) && slot.Draft.HasTarget;
            for (int i = 0; i < allEntries.Count; i++)
            {
                LauncherAmmoEntry entry = allEntries[i];
                if (!MatchesFilter(entry.Ammo.AmmoId, filter.AmmoId)) continue;
                int free = GetFreeAmmoForSlot(package.ActiveIndex, entry);
                if (free <= 0) continue;
                if (filterByTarget && !IsEntryCompatibleWithCurrentTarget(entry, slot.Draft)) continue;
                slot.CheckedEntries.Add(entry.Key);
                slot.GetSalvoFor(entry.Key, free);
                ships.Add(entry.Launcher.Key);
            }
            feedbackMessage = string.Format(
                CultureInfo.InvariantCulture,
                "Selected all {0} ship{1} ({2}).",
                ships.Count, ships.Count == 1 ? string.Empty : "s", filter.DisplayName);
            reservedTotalsValid = false;
            allSlotsDirty = true;
            activeSlotDirty = true;
            artworkDirty = true;
            RefreshPanel();
            e.Handled = true;
        }

        private void SwitchAmmoDelta(int delta)
        {
            if (filterChoices.Count <= 1) return;
            StrikeTargetSlot slot = ActiveSlot;
            int idx = FindFilterIndex(slot.SelectedAmmoId);
            if (idx < 0) idx = 0;
            int nextIdx = (idx + delta + filterChoices.Count) % filterChoices.Count;
            slot.SelectedAmmoId = filterChoices[nextIdx].AmmoId;
            slot.Draft.SelectedAmmoId = slot.SelectedAmmoId;
            reservedTotalsValid = false;

            var drop = new List<LauncherAmmoKey>();
            foreach (LauncherAmmoKey k in slot.CheckedEntries)
            {
                LauncherAmmoEntry entry = FindEntry(k);
                if (entry == null || !MatchesFilter(entry.Ammo.AmmoId, slot.SelectedAmmoId))
                {
                    drop.Add(k);
                    continue;
                }
                int free = GetFreeAmmoForSlot(package.ActiveIndex, entry);
                if (free <= 0) drop.Add(k);
                else slot.GetSalvoFor(k, free);
            }
            for (int i = 0; i < drop.Count; i++) slot.CheckedEntries.Remove(drop[i]);
            reservedTotalsValid = false;

            if (slot.CheckedEntries.Count == 0)
            {
                LauncherInfo mapShip = FindLauncher(context.MapSelectedLauncherKey);
                LauncherAmmoEntry picked = PickDefaultEntryForShip(package.ActiveIndex, mapShip, slot.SelectedAmmoId);
                if (picked == null)
                {
                    for (int i = 0; i < allEntries.Count; i++)
                    {
                        if (MatchesFilter(allEntries[i].Ammo.AmmoId, slot.SelectedAmmoId) &&
                            GetFreeAmmoForSlot(package.ActiveIndex, allEntries[i]) > 0)
                        {
                            picked = allEntries[i];
                            break;
                        }
                    }
                }
                if (picked != null)
                {
                    slot.CheckedEntries.Add(picked.Key);
                    slot.GetSalvoFor(picked.Key, GetFreeAmmoForSlot(package.ActiveIndex, picked));
                }
            }

            feedbackMessage = null;
            reservedTotalsValid = false;
            allSlotsDirty = true;
            activeSlotDirty = true;
            artworkDirty = true;
            RefreshPanel();
        }

        private void OnPrevAmmo(object s, RoutedEventArgs e) { SwitchAmmoDelta(-1); e.Handled = true; }
        private void OnNextAmmo(object s, RoutedEventArgs e) { SwitchAmmoDelta(1); e.Handled = true; }

        private void OnBrowse(object s, RoutedEventArgs e) { SetTool(Tool.Browse); e.Handled = true; }
        private void OnAddWp(object s, RoutedEventArgs e) { feedbackMessage = null; SetTool(Tool.Waypoints); e.Handled = true; }
        private void OnPickTarget(object s, RoutedEventArgs e) { feedbackMessage = null; SetTool(Tool.Target); e.Handled = true; }

        private void OnUndo(object s, RoutedEventArgs e)
        {
            if (ActiveDraft != null && ActiveDraft.Undo())
            {
                feedbackMessage = null;
                ClearHover();
                EndPress();
                activeSlotDirty = true;
                artworkDirty = true;
                RefreshPanel();
            }
            e.Handled = true;
        }

        private void OnClear(object s, RoutedEventArgs e)
        {
            if (ActiveDraft != null && ActiveDraft.Clear())
            {
                feedbackMessage = null;
                ClearHover();
                EndPress();
                activeSlotDirty = true;
                artworkDirty = true;
                RefreshPanel();
            }
            e.Handled = true;
        }

        private void OnLaunch(object s, RoutedEventArgs e)
        {
            allSlotsDirty = true;
            activeSlotDirty = true;
            RefreshPanel();
            if (lastPackagePlan != null && lastPackagePlan.Items.Count > 0)
            {
                string message;
                bool ok = context.IssueStrikePlan(lastPackagePlan, out message);
                feedbackMessage = message;
                if (ok) SetTool(Tool.Browse);
                allSlotsDirty = true;
                activeSlotDirty = true;
                dirty = true;
                RefreshPanel();
            }
            e.Handled = true;
        }

        private int GetEffectiveMaxWaypointsForActiveSlot()
        {
            StrikeTargetSlot slot = ActiveSlot;
            if (slot == null) return RouteDraft.MaxWaypoints;
            if (!string.IsNullOrEmpty(slot.SelectedAmmoId) && !IsAllMixFilter(slot.SelectedAmmoId))
                return TomahawkCatalog.GetMaxWaypointsForAmmo(slot.SelectedAmmoId);

            int maxAcrossChecked = 0;
            foreach (LauncherAmmoKey key in slot.CheckedEntries)
            {
                int cap = TomahawkCatalog.GetMaxWaypointsForAmmo(key.AmmoId);
                if (cap > maxAcrossChecked) maxAcrossChecked = cap;
            }
            return maxAcrossChecked > 0 ? maxAcrossChecked : RouteDraft.MaxWaypoints;
        }

        private void ClearHover()
        {
            hoveredIndex = -1;
            hoveredAxis = -1;
            hoveredBranchNode = -1;
        }

        private void SetTool(Tool value)
        {
            EndPress();
            tool = value;
            artworkDirty = true;
            RefreshPanel();
        }

        private bool InsideMap(Point p)
        {
            return Map.IsVisible && p.X >= 0 && p.Y >= 0 && p.X < Map.ActualWidth && p.Y < Map.ActualHeight;
        }

        private bool PointerOnMap(MouseEventArgs e)
        {
            if (draggingPanel || !expanded || ActiveDraft == null || filterChoices.Count == 0 || e.Handled) return false;
            if (panel.IsMouseOver) return false;
            return Map.IsMouseOver && InsideMap(e.GetPosition(Map));
        }

        private void OnPreviewMouseDown(object sender, MouseButtonEventArgs e)
        {
            swallowRightUp = false;
            HandleMouseDown(e);
        }

        private void HandleMouseDown(MouseButtonEventArgs e)
        {
            if (!PointerOnMap(e)) return;
            RouteDraft draft = ActiveDraft;
            Point pixel = e.GetPosition(Map);
            int hitWp = PlannerArtwork.PickWaypoint(draft.Waypoints, pixel, artwork.Project);
            int hitAxis = -1;
            int hitBranchNode = -1;
            if (hitWp < 0 && draft.AxisBranches.Count > 1)
            {
                PlannerArtwork.PickBranchWaypoint(draft.AxisBranches, pixel, artwork.Project, out hitAxis, out hitBranchNode);
            }

            if (e.ChangedButton == MouseButton.Right)
            {
                if (hitWp >= 0 && (tool == Tool.Waypoints || tool == Tool.Browse))
                {
                    e.Handled = true;
                    swallowRightUp = true;
                    draft.RemoveWaypoint(hitWp);
                    ClearHover();
                    feedbackMessage = string.Format(CultureInfo.InvariantCulture, "Deleted WP #{0}.", hitWp + 1);
                    activeSlotDirty = true;
                    artworkDirty = true;
                    RefreshPanel();
                }
                return;
            }

            if (e.ChangedButton != MouseButton.Left) return;

            bool grabbingNode = hitWp >= 0 || hitAxis >= 0;
            bool editingMap = tool != Tool.Browse;
            if (!grabbingNode && !editingMap) return;

            e.Handled = true;
            GeoPosition geo;
            if (!Map.TryViewToGeoPosition(pixel, out geo) || !Map.CaptureMouse()) return;

            pressing = true;
            pressPixel = pixel;
            draggedIndex = hitWp;
            draggedAxis = hitAxis;
            draggedBranchNode = hitBranchNode;
            hoveredIndex = hitWp;
            hoveredAxis = hitAxis;
            hoveredBranchNode = hitBranchNode;
            if (draggedIndex >= 0) dragCursor = draft.Waypoints[draggedIndex];
            else if (draggedAxis >= 0) dragCursor = draft.AxisBranches[draggedAxis][draggedBranchNode];
            else dragCursor = geo;
            artworkDirty = true;
            RefreshPanel();
        }

        private void OnMouseMove(object sender, MouseEventArgs e)
        {
            if (draggingPanel)
            {
                Point cur = e.GetPosition(container);
                float dx = cur.X - panelDragStartMouse.X;
                float dy = cur.Y - panelDragStartMouse.Y;
                float nextLeft, nextBottom;
                ClampPanelPosition(panelDragStartLeft + dx, panelDragStartBottom - dy, out nextLeft, out nextBottom);
                appliedLeft = nextLeft;
                appliedBottom = nextBottom;
                panel.Margin = new Thickness(nextLeft, 6, 6, nextBottom);
                e.Handled = true;
                return;
            }

            Point pixel = e.GetPosition(Map);
            RouteDraft draft = ActiveDraft;
            if (!pressing)
            {
                int nextHover = -1;
                int nextAxis = -1;
                int nextNode = -1;
                if (expanded && draft != null && filterChoices.Count > 0 && !panel.IsMouseOver && Map.IsMouseOver && InsideMap(pixel))
                {
                    nextHover = PlannerArtwork.PickWaypoint(draft.Waypoints, pixel, artwork.Project);
                    if (nextHover < 0 && draft.AxisBranches.Count > 1)
                        PlannerArtwork.PickBranchWaypoint(draft.AxisBranches, pixel, artwork.Project, out nextAxis, out nextNode);
                }
                if (nextHover != hoveredIndex || nextAxis != hoveredAxis || nextNode != hoveredBranchNode)
                {
                    hoveredIndex = nextHover;
                    hoveredAxis = nextAxis;
                    hoveredBranchNode = nextNode;
                    artworkDirty = true;
                    RefreshPanel();
                }
                return;
            }

            GeoPosition geo;
            if (InsideMap(pixel) && Map.TryViewToGeoPosition(pixel, out geo))
            {
                dragCursor = geo;
                artworkDirty = true;
            }
            e.Handled = true;
        }

        private void OnPreviewMouseUp(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton == MouseButton.Right && swallowRightUp)
            {
                e.Handled = true;
                swallowRightUp = false;
                return;
            }
            if (draggingPanel && e.ChangedButton == MouseButton.Left)
            {
                e.Handled = true;
                EndPanelDrag(true);
                artworkDirty = true;
                RefreshPanel();
                return;
            }
            if (!pressing || e.ChangedButton != MouseButton.Left) return;
            e.Handled = true;
            try
            {
                RouteDraft draft = ActiveDraft;
                Point pixel = e.GetPosition(Map);
                GeoPosition geo;
                if (!InsideMap(pixel) || !Map.TryViewToGeoPosition(pixel, out geo)) return;
                float dx = pixel.X - pressPixel.X;
                float dy = pixel.Y - pressPixel.Y;
                bool moved = dx * dx + dy * dy >= 9f;

                if (draggedIndex >= 0)
                {
                    if (moved)
                    {
                        draft.MoveWaypoint(draggedIndex, geo);
                        feedbackMessage = string.Format(CultureInfo.InvariantCulture, "Moved WP #{0}.", draggedIndex + 1);
                        activeSlotDirty = true;
                    }
                    return;
                }

                if (draggedAxis >= 0)
                {
                    if (moved)
                    {
                        draft.MoveBranchWaypoint(draggedAxis, draggedBranchNode, geo);
                        feedbackMessage = string.Format(CultureInfo.InvariantCulture, "Adjusted Axis #{0} flank.", draggedAxis + 1);
                        activeSlotDirty = true;
                    }
                    return;
                }

                if (tool == Tool.Waypoints && !moved)
                {
                    int effectiveMaxWps = GetEffectiveMaxWaypointsForActiveSlot();
                    if (draft.Waypoints.Count >= effectiveMaxWps)
                    {
                        feedbackMessage = effectiveMaxWps < RouteDraft.MaxWaypoints
                            ? string.Format(CultureInfo.InvariantCulture, "Harpoon Block 1C (84D) max {0} waypoints reached.", effectiveMaxWps)
                            : "Maximum of 12 waypoints reached.";
                        return;
                    }

                    GeoPosition targetGeo;
                    GeoPosition? targetOpt = draft.TryGetCurrentTargetGeo(out targetGeo) ? (GeoPosition?)targetGeo : null;
                    int insertAt = PlannerArtwork.PickSegmentInsertIndex(
                        currentFeeders,
                        draft.Waypoints,
                        targetOpt,
                        pixel,
                        artwork.Project);

                    bool added = insertAt >= 0 ? draft.InsertWaypoint(insertAt, geo) : draft.AddWaypoint(geo);
                    if (!added)
                        feedbackMessage = "Maximum of 12 waypoints reached.";
                    else
                    {
                        activeSlotDirty = true;
                        feedbackMessage = insertAt >= 0
                            ? string.Format(CultureInfo.InvariantCulture, "Inserted WP #{0}.", insertAt + 1)
                            : null;
                    }
                }
                else if (tool == Tool.Target && !moved)
                {
                    ApplyTargetSelection(pixel, geo);
                    activeSlotDirty = true;
                }
            }
            finally
            {
                EndPress();
                RefreshPanel();
            }
        }

        private void ApplyTargetSelection(Point pixel, GeoPosition geo)
        {
            StrikeTargetSlot slot = ActiveSlot;
            RouteDraft draft = slot.Draft;
            if (draft == null || string.IsNullOrEmpty(slot.SelectedAmmoId)) return;

            // Collect candidate entries to validate (prefer checked entries; in All Mix allow target if ANY matching entry accepts it).
            var candidates = new List<LauncherAmmoEntry>();
            for (int i = 0; i < allEntries.Count; i++)
            {
                if (slot.CheckedEntries.Contains(allEntries[i].Key)) candidates.Add(allEntries[i]);
            }
            if (candidates.Count == 0)
            {
                for (int i = 0; i < allEntries.Count; i++)
                {
                    if (MatchesFilter(allEntries[i].Ammo.AmmoId, slot.SelectedAmmoId)) candidates.Add(allEntries[i]);
                }
            }
            if (candidates.Count == 0) return;

            PickedContact contact = context.TryPickContact(pixel, artwork.Project);
            string firstReason = null;
            bool anyValid = false;
            for (int i = 0; i < candidates.Count; i++)
            {
                string reason;
                if (context.ValidateTarget(candidates[i].Launcher.Key, candidates[i].Ammo, contact, out reason))
                {
                    anyValid = true;
                    break;
                }
                if (firstReason == null) firstReason = reason;
            }

            if (!anyValid)
            {
                feedbackMessage = firstReason ?? "No selected Tomahawk can engage this target.";
                return;
            }

            if (contact != null)
            {
                draft.SetUnitTarget(contact.TargetObject, contact.Contact, contact.Position, contact.DisplayName);
                feedbackMessage = string.Format(CultureInfo.InvariantCulture, "T{0} locked: {1}", package.ActiveIndex + 1, contact.DisplayName);
            }
            else
            {
                draft.SetGeoTarget(geo);
                feedbackMessage = string.Format(CultureInfo.InvariantCulture, "T{0} coordinate target set.", package.ActiveIndex + 1);
            }
        }

        private void EndPress()
        {
            bool captured = pressing;
            pressing = false;
            draggedIndex = -1;
            draggedAxis = -1;
            draggedBranchNode = -1;
            dragCursor = null;
            artworkDirty = true;
            if (captured)
            {
                if (container.IsMouseCaptured) container.ReleaseMouseCapture();
                if (Map.IsMouseCaptured) Map.ReleaseMouseCapture();
            }
        }

        private void OnCaptureLost(object s, MouseEventArgs e) { if (pressing) EndPress(); }

        private void OnKeyDown(object s, KeyEventArgs e)
        {
            if (e.Key == Key.Escape && tool != Tool.Browse)
            {
                SetTool(Tool.Browse);
                e.Handled = true;
            }
        }

        private void OnViewportChanged(object s, ViewportChangedEventArgs e)
        {
            artworkDirty = true;
            activeArtworkDirty = true;
        }
        private void OnSizeChanged(object s, SizeChangedEventArgs e)
        {
            dirty = true;
            activeArtworkDirty = true;
        }
    }
}
