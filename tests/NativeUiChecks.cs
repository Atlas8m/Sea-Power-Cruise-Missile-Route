using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using MapControl;
using Noesis;
using SeaPower;

// Drives Noesis' real event router with Sea Power's real MapBase and packaged PlannerPanel.xaml
// in an isolated process without launching Steam or touching the live game installation.
internal sealed class NativeUiChecks
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern bool SetDllDirectory(string path);

    private const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic |
                                       BindingFlags.Instance | BindingFlags.Static;

    private readonly Grid root = new Grid();
    private MapBase map;
    private View view;
    private FrameworkElement panel;
    private object surface;
    private double time;
    private int nativeMapClicks, nativeWheelEvents, thumbDragEvents, leakedRightUps;
    private Action onPass;

    internal static void Run(Assembly plugin, string nativeDir, Action onPass)
    {
        if (!SetDllDirectory(nativeDir)) throw new InvalidOperationException("Cannot locate native Noesis.");
        GUI.DisableSocketInit();
        GUI.Init();
        new NativeUiChecks { onPass = onPass }.Exercise(plugin);
    }

    private void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException("FAILED: " + message);
        onPass();
        Console.WriteLine("PASS " + message);
    }

    private static object Call(object target, string name, params object[] args)
    {
        return target.GetType().GetMethod(name, Flags).Invoke(target, args);
    }

    private void Frame()
    {
        // Force immediate refresh in headless step tests so idle throttle never delays assertion checks.
        surface.GetType().GetField("dirty", Flags).SetValue(surface, true);
        Call(surface, "Tick");
        view.Update(time += 0.05);
    }

    private void Click(int x, int y, MouseButton btn = MouseButton.Left)
    {
        view.MouseMove(x, y);
        view.MouseButtonDown(x, y, btn);
        view.MouseButtonUp(x, y, btn);
        Frame();
    }

    private void ClickElement(UIElement element, MouseButton btn = MouseButton.Left)
    {
        var fe = (FrameworkElement)element;
        Point center = fe.TranslatePoint(new Point(fe.ActualWidth / 2, fe.ActualHeight / 2), root);
        Click((int)Math.Round(center.X), (int)Math.Round(center.Y), btn);
    }

    private void Button(string name)
    {
        ClickElement((Button)panel.FindName(name));
    }

    private void WheelElement(UIElement element, int wheelRotation)
    {
        var fe = (FrameworkElement)element;
        Point center = fe.TranslatePoint(new Point(fe.ActualWidth / 2, fe.ActualHeight / 2), root);
        int x = (int)Math.Round(center.X);
        int y = (int)Math.Round(center.Y);
        view.MouseMove(x, y);
        view.MouseWheel(x, y, wheelRotation);
        Frame();
    }

    private void Drag(int x, int y, int endX, int endY)
    {
        view.MouseMove(x, y);
        view.MouseButtonDown(x, y, MouseButton.Left);
        view.MouseMove((x + endX) / 2, (y + endY) / 2);
        view.MouseMove(endX, endY);
        view.MouseButtonUp(endX, endY, MouseButton.Left);
        Frame();
    }

    private bool AtPixel(GeoPosition location, int x, int y)
    {
        Point p;
        return map.TryLocationToView(location, out p) && Math.Abs(p.X - x) < 2.0 && Math.Abs(p.Y - y) < 2.0;
    }

    private object FindRowUi(Type surfaceType, object shipKey, string ammoId = null)
    {
        var rows = (System.Collections.IList)surfaceType.GetField("rowControls", Flags).GetValue(surface);
        for (int i = 0; i < rows.Count; i++)
        {
            object row = rows[i];
            object entryKey = row.GetType().GetField("Key", Flags).GetValue(row);
            object sk = entryKey.GetType().GetField("ShipKey", Flags).GetValue(entryKey);
            string aid = (string)entryKey.GetType().GetField("AmmoId", Flags).GetValue(entryKey);
            if (ReferenceEquals(sk, shipKey) && (ammoId == null || StringComparer.OrdinalIgnoreCase.Equals(aid, ammoId)))
                return row;
        }
        throw new InvalidOperationException("Missing launcher row UI for ammoId=" + ammoId);
    }

    private void ClickRowButton(Type surfaceType, object shipKey, string fieldName, string ammoId = null)
    {
        object row = FindRowUi(surfaceType, shipKey, ammoId);
        var btn = (Button)row.GetType().GetField(fieldName, Flags).GetValue(row);
        ClickElement(btn);
    }

    private string ReadRowLabel(Type surfaceType, object shipKey, string ammoId = null)
    {
        object row = FindRowUi(surfaceType, shipKey, ammoId);
        var btn = (Button)row.GetType().GetField("ToggleBtn", Flags).GetValue(row);
        return btn.Content as string ?? string.Empty;
    }

    private string ReadRowSalvo(Type surfaceType, object shipKey, string ammoId = null)
    {
        object row = FindRowUi(surfaceType, shipKey, ammoId);
        var tb = (TextBlock)row.GetType().GetField("SalvoText", Flags).GetValue(row);
        return tb.Text ?? string.Empty;
    }

    private object GetActiveDraft(Type surfaceType)
    {
        return surfaceType.GetProperty("ActiveDraft", Flags).GetValue(surface, null);
    }

    private void Exercise(Assembly plugin)
    {
        Type registryType = plugin.GetType("MissileRoutePlanner.RouteRegistry", true);
        Type schedType = plugin.GetType("MissileRoutePlanner.TotScheduler", true);
        Type pendingType = plugin.GetType("MissileRoutePlanner.PendingTotLaunch", true);
        registryType.GetMethod("ResetAll", Flags).Invoke(null, null);
        schedType.GetMethod("CancelAll", Flags).Invoke(null, null);

        Type ifaceType = plugin.GetType("MissileRoutePlanner.IPlannerContext", true);
        Type ammoOptionType = plugin.GetType("MissileRoutePlanner.AmmoOption", true);
        Type launcherInfoType = plugin.GetType("MissileRoutePlanner.LauncherInfo", true);
        Type planType = plugin.GetType("MissileRoutePlanner.StrikeLaunchPlan", true);
        Type plannedItemType = plugin.GetType("MissileRoutePlanner.PlannedAxisLaunch", true);
        Type pickedContactType = plugin.GetType("MissileRoutePlanner.PickedContact", true);
        Type activeOverlayType = plugin.GetType("MissileRoutePlanner.ActiveMissileOverlay", true);
        Type surfaceType = plugin.GetType("MissileRoutePlanner.PlannerSurface", true);

        var proxy = TestContextProxy.Create(
            ifaceType, ammoOptionType, launcherInfoType, planType, plannedItemType,
            pickedContactType, activeOverlayType, schedType, pendingType);

        map = new MapBase { Background = new SolidColorBrush(Color.FromRgb(45, 60, 75)) };
        var panThumb = new Thumb
        {
            Opacity = 0.01f,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch
        };
        panThumb.DragStarted += delegate { thumbDragEvents++; };
        panThumb.DragDelta += delegate { thumbDragEvents++; };
        map.Children.Add(panThumb);
        root.Children.Add(map);
        view = GUI.CreateView(root);
        view.SetSize(960, 640);
        view.Activate();
        view.Update(0);
        map.Center = new Location(30.0, 15.5);
        map.ZoomLevel = 7;

        string markup = (string)surfaceType.GetMethod("ReadMarkup", Flags).Invoke(null, null);
        surface = surfaceType.GetMethod("Attach", Flags).Invoke(null, new object[] { map, proxy.ProxyInstance, markup });
        Check(surface != null, "PlannerSurface attaches to native MapBase");

        panel = (FrameworkElement)root.Children[1];
        map.PreviewMouseDown += delegate { nativeMapClicks++; };
        map.PreviewMouseRightButtonUp += delegate { leakedRightUps++; };
        map.PreviewMouseWheel += delegate { nativeWheelEvents++; };

        object formSag = new object();
        object shipPreble = new object();
        object shipLucas = new object();
        object shipLakeErie = new object();
        object shipFarWilbur = new object();
        object subVirginia = new object();
        object airB1B = new object();

        // Realistic mixed-variant fleet: Lake Erie has RGM-109E-5, Lucas & Preble have RGM-109M, Preble also has RGM-109C,
        // Virginia has UGM-109E, and airborne B-1B carries AGM-158C LRASM!
        proxy.AddLauncher(shipLakeErie, "CG-70 Lake Erie", formSag, false, false, new GeoPosition(29.75, 14.72, 0), new[]
        {
            proxy.MakeAmmo("usn_rgm_109e5", "RGM-109E-5", 10, 950f, 15f, 500f, 6f, false)
        });
        proxy.AddLauncher(shipLucas, "DDG-125 Jack H. Lucas", formSag, false, false, new GeoPosition(29.85, 14.84, 0), new[]
        {
            proxy.MakeAmmo("usn_rgm_109e", "RGM-109M", 6, 950f, 15f, 500f, 6f, false)
        });
        proxy.AddLauncher(shipPreble, "DDG-88 Preble", formSag, false, false, new GeoPosition(29.80, 14.80, 0), new[]
        {
            proxy.MakeAmmo("usn_rgm_109e", "RGM-109M", 8, 950f, 15f, 500f, 6f, false),
            proxy.MakeAmmo("usn_rgm-109c", "RGM-109C", 4, 675f, 20f, 470f, 2f, true)
        });
        proxy.AddLauncher(shipFarWilbur, "DDG-54 Curtis Wilbur", null, false, false, new GeoPosition(12.00, 14.80, 0), new[]
        {
            proxy.MakeAmmo("usn_rgm_109e5", "RGM-109E-5", 4, 950f, 15f, 500f, 6f, false)
        });
        proxy.AddLauncher(subVirginia, "SSN-774 Virginia", null, true, false, new GeoPosition(29.80, 14.80, 0), new[]
        {
            proxy.MakeAmmo("usn_ugm_109e", "UGM-109E", 4, 50f, 5f, 500f, 6f, false)
        });
        proxy.AddLauncher(airB1B, "B-1B Lancer", null, false, true, new GeoPosition(29.82, 14.78, 0), new[]
        {
            proxy.MakeAmmo("usn_agm_158c", "AGM-158C LRASM", 4, 564f, 20f, 580f, 19f, false)
        });
        proxy.SetMapSelected(shipPreble);
        Frame();

        // 0. Default snug bottom-left position (Left=6, Bottom=38) + renamed "Missile Route  +" button + DragHandle drag & right-click reset!
        var toggleBtn = (Button)panel.FindName("TogglePanel");
        Check(Math.Abs(panel.Margin.Left - 6f) < 1f && Math.Abs(panel.Margin.Bottom - 38f) < 1f &&
              (string)toggleBtn.Content == "Missile Route  +",
            "collapsed panel defaults to bottom-left corner with renamed 'Missile Route  +' label");

        var grip = (FrameworkElement)panel.FindName("DragHandle");
        Point gripPt = grip.TranslatePoint(new Point(grip.ActualWidth / 2, grip.ActualHeight / 2), root);
        int gX = (int)Math.Round(gripPt.X);
        int gY = (int)Math.Round(gripPt.Y);
        Drag(gX, gY, gX + 120, gY - 90);
        Check(proxy.PanelLeft > 110f && proxy.PanelBottom > 110f && nativeMapClicks == 0,
            "dragging :: handle moves panel freely without leaking clicks (Left=" + proxy.PanelLeft.ToString("0") + ", Bottom=" + proxy.PanelBottom.ToString("0") + ")");

        ClickElement(grip, MouseButton.Right);
        Check(Math.Abs(proxy.PanelLeft - 6f) < 1f && Math.Abs(proxy.PanelBottom - 38f) < 1f,
            "right-clicking :: handle snaps panel back to snug bottom-left corner");

        // 1. Expand panel: defaults to All Mix when multiple strike variants exist and updates toggle label to "Missile Route  -"!
        Button("TogglePanel");
        Check(((FrameworkElement)panel.FindName("Body")).Visibility == Visibility.Visible &&
              (string)toggleBtn.Content == "Missile Route  -" &&
              ((TextBlock)panel.FindName("LauncherName")).Text == "DDG-88 Preble" &&
              ((TextBlock)panel.FindName("AmmoLabel")).Text.StartsWith("All Mix"),
              "panel opens with 'Missile Route  -' label in All Mix mode displaying selected ship name");

        // UI scaling checks (100% -> 125% -> compact auto-clamp -> 100% -> 85% -> 100%).
        Point br100 = panel.TranslatePoint(new Point(panel.ActualWidth, panel.ActualHeight), root);
        Point tl100 = panel.TranslatePoint(new Point(0, 0), root);
        float w100 = br100.X - tl100.X;
        float h100 = br100.Y - tl100.Y;

        Button("ScaleUp");
        Button("ScaleUp");
        Point br125 = panel.TranslatePoint(new Point(panel.ActualWidth, panel.ActualHeight), root);
        Point tl125 = panel.TranslatePoint(new Point(0, 0), root);
        float w125 = br125.X - tl125.X;
        float h125 = br125.Y - tl125.Y;
        Check(Math.Abs(proxy.UiScale - 1.25f) < 0.01f &&
              (string)((Button)panel.FindName("ScaleReset")).Content == "125%" &&
              w125 > w100 * 1.20f && h125 > h100 * 1.20f,
              "A+ scales panel cleanly to 125% (" + w100.ToString("0") + "x" + h100.ToString("0") + " -> " + w125.ToString("0") + "x" + h125.ToString("0") + ")");

        view.SetSize(380, 340);
        Frame();
        Point brFit = panel.TranslatePoint(new Point(panel.ActualWidth, panel.ActualHeight), root);
        Point tlFit = panel.TranslatePoint(new Point(0, 0), root);
        Check(Math.Abs(proxy.UiScale - 1.25f) < 0.01f &&
              (brFit.X - tlFit.X) < map.ActualWidth && (brFit.Y - tlFit.Y) < map.ActualHeight,
              "compact 380x340 map auto-clamps oversized 125% UI while preserving saved 125% preference");

        view.SetSize(960, 640);
        Frame();
        Button("ScaleReset");
        Check(Math.Abs(proxy.UiScale - 1.0f) < 0.01f &&
              (string)((Button)panel.FindName("ScaleReset")).Content == "100%",
              "clicking scale percentage resets panel back to 100%");

        Button("ScaleDown");
        Point br85 = panel.TranslatePoint(new Point(panel.ActualWidth, panel.ActualHeight), root);
        Point tl85 = panel.TranslatePoint(new Point(0, 0), root);
        Check(Math.Abs(proxy.UiScale - 0.85f) < 0.01f && (br85.X - tl85.X) < w100 * 0.90f,
              "A- shrinks panel cleanly to 85%");
        Button("ScaleReset");

        view.SetSize(380, 340);
        Frame();
        var clearBtn = (Button)panel.FindName("Clear");
        Point clearEnd = clearBtn.TranslatePoint(new Point(clearBtn.ActualWidth, clearBtn.ActualHeight), panel);
        Check(clearEnd.X <= panel.ActualWidth + 1 && panel.ActualWidth < map.ActualWidth && panel.ActualHeight < map.ActualHeight,
            "English route planner toolbar with target tabs and 8-axis row fits compact 380x340 map");

        var scroll = (FrameworkElement)panel.FindName("LauncherScroll");
        object prebleRow = FindRowUi(surfaceType, shipPreble, "usn_rgm_109e");
        var preblePlus = (Button)prebleRow.GetType().GetField("PlusBtn", Flags).GetValue(prebleRow);
        Point plusRight = preblePlus.TranslatePoint(new Point(preblePlus.ActualWidth, 0), scroll);
        Check(scroll.ActualWidth - plusRight.X >= 20.0,
            "launcher row '+' button clears overlay scrollbar right gutter (>=20px)");

        view.SetSize(960, 640);
        Frame();

        // 2. Browse mode preserves native map clicks.
        Click(560, 240);
        Check(nativeMapClicks == 1, "Browse mode preserves native map clicks");

        // 3. Add 3 waypoints, drag WP2, hover hint, Browse-mode drag, right-click delete, Undo, leg insertion.
        Button("AddWp");
        Click(460, 290);
        Click(560, 230);
        Click(660, 260);
        object draft = GetActiveDraft(surfaceType);
        var wps = (List<GeoPosition>)draft.GetType().GetField("Waypoints", Flags).GetValue(draft);
        Check(wps.Count == 3 && AtPixel(wps[1], 560, 230) && nativeMapClicks == 1,
            "3 map clicks add 3 waypoints without leaking to native map");

        int thumbBeforeDrag = thumbDragEvents;
        Drag(560, 230, 585, 195);
        Check(wps.Count == 3 && AtPixel(wps[1], 585, 195) && thumbDragEvents == thumbBeforeDrag,
            "dragging a waypoint diamond updates its coordinate without Thumb panning the map");

        view.MouseMove(585, 195);
        Frame();
        Check(((TextBlock)panel.FindName("StatusText")).Text.Contains("WP #2"),
            "hovering an intermediate waypoint highlights it with an edit hint");

        Button("Browse");
        Drag(585, 195, 595, 210);
        Check(wps.Count == 3 && AtPixel(wps[1], 595, 210) && thumbDragEvents == thumbBeforeDrag,
            "intermediate waypoint can be dragged directly even in Browse mode");

        Click(660, 260, MouseButton.Right);
        Check(wps.Count == 2 && leakedRightUps == 0,
            "right-clicking a waypoint diamond deletes it without leaking right-up to native map");

        Button("Undo");
        Check(wps.Count == 3 && AtPixel(wps[2], 660, 260), "Undo restores right-click deleted waypoint");

        Button("AddWp");
        int midX = (460 + 595) / 2;
        int midY = (290 + 210) / 2;
        Click(midX, midY);
        Check(wps.Count == 4 && AtPixel(wps[1], midX, midY),
            "clicking on an existing route leg inserts a new intermediate waypoint in place");
        Button("Undo");
        Check(wps.Count == 3, "Undo removes the inserted intermediate waypoint");

        Drag(595, 210, 585, 195);

        // 4. Zoom wheel passes through, zoom reprojects, dragging works after zoom.
        view.MouseWheel(620, 260, 120);
        Check(nativeWheelEvents == 1, "mouse wheel zoom remains available while editing");
        map.ZoomLevel += 1;
        Frame();
        Point zoomedWp1;
        Check(map.TryLocationToView(wps[1], out zoomedWp1) && !AtPixel(wps[1], 585, 195),
            "map zoom reprojects existing waypoints");
        Drag((int)Math.Round(zoomedWp1.X), (int)Math.Round(zoomedWp1.Y),
             (int)Math.Round(zoomedWp1.X) + 18, (int)Math.Round(zoomedWp1.Y) + 12);
        Check(AtPixel(wps[1], (int)Math.Round(zoomedWp1.X) + 18, (int)Math.Round(zoomedWp1.Y) + 12),
            "dragging a waypoint works accurately after zooming");

        map.ZoomLevel -= 1;
        Frame();

        // 5. Contact snap and coordinate target + TargetRequired enforcement.
        proxy.SetMockContact(new GeoPosition(30.20, 16.05, 0), "RFS Kirov");
        Point kirovPx;
        Check(map.TryLocationToView(new GeoPosition(30.20, 16.05, 0), out kirovPx), "mock enemy contact projects into view");
        Button("PickTarget");
        Click((int)Math.Round(kirovPx.X), (int)Math.Round(kirovPx.Y));
        Check(((TextBlock)panel.FindName("TargetInfo")).Text.Contains("RFS Kirov") &&
              ((Button)panel.FindName("Launch")).IsEnabled,
              "clicking a known enemy contact snaps to that target and enables Launch");
        proxy.SetMockContact(null, null);

        Button("PickTarget");
        Click(730, 220);
        Check(((TextBlock)panel.FindName("TargetInfo")).Text.Contains("[Coord]") &&
              ((Button)panel.FindName("Launch")).IsEnabled,
              "setting coordinate target enables Launch for TargetRequired=false variant");

        // Switch filter to RGM-109C (TargetRequired=true) -> disables Launch for coordinate-only target while keeping 3 WPs!
        for (int tries = 0; tries < 6 && !((TextBlock)panel.FindName("AmmoLabel")).Text.Contains("RGM-109C"); tries++)
            Button("NextAmmo");
        Check(((TextBlock)panel.FindName("AmmoLabel")).Text.Contains("RGM-109C") &&
              !((Button)panel.FindName("Launch")).IsEnabled && wps.Count == 3,
              "switching filter to TargetRequired=true RGM-109C disables Launch for coordinate target and preserves route");

        // Switch back to All Mix!
        for (int tries = 0; tries < 6 && !((TextBlock)panel.FindName("AmmoLabel")).Text.StartsWith("All Mix"); tries++)
            Button("PrevAmmo");
        Check(((TextBlock)panel.FindName("AmmoLabel")).Text.StartsWith("All Mix"),
            "switched back to All Mix mode");

        // 6. MIXED-VARIANT BATCH SELECTION: Form in All Mix checks Lake Erie (RGM-109E-5) + Lucas (RGM-109M) + Preble (RGM-109M)
        //    simultaneously while automatically skipping coordinate-incompatible Preble (RGM-109C)!
        Button("PresetFormation");
        Check(ReadRowLabel(surfaceType, shipLakeErie, "usn_rgm_109e5").StartsWith("[x]") &&
              ReadRowLabel(surfaceType, shipLucas, "usn_rgm_109e").StartsWith("[x]") &&
              ReadRowLabel(surfaceType, shipPreble, "usn_rgm_109e").StartsWith("[x]") &&
              ReadRowLabel(surfaceType, shipPreble, "usn_rgm-109c").StartsWith("[ ]") &&
              ((Button)panel.FindName("Launch")).IsEnabled,
              "Form in All Mix selects mixed RGM-109E-5 + RGM-109M formation ships together and skips incompatible RGM-109C");

        // Adjust salvos across mixed variants: Lake Erie E-5 x2, Lucas M x2, Preble M x3 = Total x7!
        ClickRowButton(surfaceType, shipLakeErie, "PlusBtn", "usn_rgm_109e5");
        ClickRowButton(surfaceType, shipLucas, "PlusBtn", "usn_rgm_109e");
        ClickRowButton(surfaceType, shipPreble, "PlusBtn", "usn_rgm_109e");
        ClickRowButton(surfaceType, shipPreble, "PlusBtn", "usn_rgm_109e");
        Check(ReadRowSalvo(surfaceType, shipLakeErie, "usn_rgm_109e5") == "x2" &&
              ReadRowSalvo(surfaceType, shipLucas, "usn_rgm_109e") == "x2" &&
              ReadRowSalvo(surfaceType, shipPreble, "usn_rgm_109e") == "x3" &&
              ((TextBlock)panel.FindName("SalvoLabel")).Text == "Total x7",
              "mixed-variant per-row salvo sets Lake Erie E-5 x2, Lucas M x2, Preble M x3 (Total x7)");

        proxy.SetMapSelected(shipFarWilbur);
        Frame();
        Check(((TextBlock)panel.FindName("SalvoLabel")).Text == "Total x7",
              "pinned mixed-variant batch selection survives changing the map-selected ship");

        // 7. 8-AXIS UI + branch drag + Undo!
        object art = surfaceType.GetField("artwork", Flags).GetValue(surface);
        var branchPaths = (Path[])art.GetType().GetField("branchPaths", Flags).GetValue(art);
        Button("Axis8");
        bool allEightDrawn = branchPaths.Length == 8;
        for (int b = 0; b < 8; b++) if (branchPaths[b].Data.Bounds.Width <= 2) allEightDrawn = false;
        Check(allEightDrawn &&
              ((TextBlock)panel.FindName("AxisCountLabel")).Text == "8" &&
              ((TextBlock)panel.FindName("RouteMetrics")).Text.Contains("8-Axis"),
              "Axis8 renders all 8 color-coded terminal branches around target");

        Button("AxisMinus"); // 7
        Button("AxisMinus"); // 6
        Button("AxisMinus"); // 5
        Button("AxisMinus"); // 4
        Check(((TextBlock)panel.FindName("AxisCountLabel")).Text == "4" &&
              ((TextBlock)panel.FindName("RouteMetrics")).Text.Contains("4-Axis"),
              "AxisMinus steps cleanly 8 -> 4 axes");

        var branchesRef = (List<List<GeoPosition>>)draft.GetType().GetField("AxisBranches", Flags).GetValue(draft);
        var tgtGeoField = (GeoPosition)draft.GetType().GetField("TargetGeo", Flags).GetValue(draft);
        Func<double> MeasureFirstIp = delegate
        {
            List<GeoPosition> br0 = branchesRef[0];
            return GeoPosition.HaversineDistanceNmi(tgtGeoField, br0[br0.Count - 1]);
        };

        double rInit20 = MeasureFirstIp();
        Button("IpRadius");
        string ip30 = (string)((Button)panel.FindName("IpRadius")).Content;
        double r30 = MeasureFirstIp();
        Button("IpRadius");
        string ip5 = (string)((Button)panel.FindName("IpRadius")).Content;
        double r5 = MeasureFirstIp();
        Button("IpRadius");
        string ip10 = (string)((Button)panel.FindName("IpRadius")).Content;
        double r10 = MeasureFirstIp();
        Button("IpRadius");
        string ip15 = (string)((Button)panel.FindName("IpRadius")).Content;
        double r15 = MeasureFirstIp();
        Button("IpRadius");
        string ip20 = (string)((Button)panel.FindName("IpRadius")).Content;
        double r20 = MeasureFirstIp();
        Check(ip30 == "30nm" && ip5 == "5nm" && ip10 == "10nm" && ip15 == "15nm" && ip20 == "20nm" &&
              Math.Abs(r5 - 5.0) < 0.3 && Math.Abs(r10 - 10.0) < 0.3 && Math.Abs(r15 - 15.0) < 0.3 &&
              Math.Abs(r20 - 20.0) < 0.3 && Math.Abs(r30 - 30.0) < 0.3 && Math.Abs(rInit20 - 20.0) < 0.3,
            "IpRadius cycles 20->30->5->10->15->20nm and resizes actual branch ring (" +
            r5.ToString("0.0") + "/" + r10.ToString("0.0") + "/" + r15.ToString("0.0") + "/" +
            r20.ToString("0.0") + "/" + r30.ToString("0.0") + " nm)");

        // 7b. Sector Arc (10..360 deg) presets, +/-10 deg, mouse wheel, and Dir rotation (+/-15 deg, wheel, Auto reset, Undo)!
        var arcBtn = (Button)panel.FindName("ArcValue");
        var arcMinusBtn = (Button)panel.FindName("ArcMinus");
        var arcPlusBtn = (Button)panel.FindName("ArcPlus");
        var dirBtn = (Button)panel.FindName("DirReset");
        var arcGrp = (FrameworkElement)panel.FindName("ArcGroup");
        var dirGrp = (FrameworkElement)panel.FindName("DirGroup");
        Check((string)arcBtn.Content == "360\u00B0" && !arcPlusBtn.IsEnabled && arcMinusBtn.IsEnabled &&
              (string)dirBtn.Content == "Auto",
            "Sector controls default to 360 deg (ArcPlus capped) and Dir Auto");

        Button("ArcValue"); string a180 = (string)arcBtn.Content;
        Button("ArcValue"); string a120 = (string)arcBtn.Content;
        Button("ArcValue"); string a90 = (string)arcBtn.Content;
        Button("ArcValue"); string a60 = (string)arcBtn.Content;
        Button("ArcValue"); string a30 = (string)arcBtn.Content;
        Button("ArcValue"); string a10 = (string)arcBtn.Content;
        bool cappedAt10 = !arcMinusBtn.IsEnabled && arcPlusBtn.IsEnabled;
        Button("ArcValue"); string a360 = (string)arcBtn.Content;
        Check(a180 == "180\u00B0" && a120 == "120\u00B0" && a90 == "90\u00B0" && a60 == "60\u00B0" &&
              a30 == "30\u00B0" && a10 == "10\u00B0" && cappedAt10 && a360 == "360\u00B0",
            "ArcValue cycles presets 360->180->120->90->60->30->10->360 deg with clean 10-deg lower clamp");

        Button("ArcValue"); // 180
        Button("ArcValue"); // 120
        Button("ArcMinus"); // 110
        int wheelsBefore = nativeWheelEvents;
        WheelElement(arcGrp, 120); // 110 -> 120 via wheel without leaking to map!
        Check((string)arcBtn.Content == "120\u00B0" && nativeWheelEvents == wheelsBefore &&
              branchesRef.Count == 4 && branchesRef.TrueForAll(b => b.Count == 1),
            "ArcMinus and ArcGroup mouse wheel step 10 deg without leaking map zoom and generate direct 120-deg fan");

        GeoPosition ipBeforeRot = branchesRef[0][branchesRef[0].Count - 1];
        Button("DirRight"); // +15
        WheelElement(dirGrp, 120); // +30 via wheel
        GeoPosition ipAfterRot = branchesRef[0][branchesRef[0].Count - 1];
        bool rotMoved = GeoPosition.HaversineDistanceNmi(ipBeforeRot, ipAfterRot) > 5.0;
        Check((string)dirBtn.Content == "+30\u00B0" && nativeWheelEvents == wheelsBefore && rotMoved,
            "DirRight and DirGroup mouse wheel rotate sector +30 deg without leaking map zoom");

        Button("Undo"); // +30 -> +15
        Check((string)dirBtn.Content == "+15\u00B0", "Undo reverts sector rotation cleanly (+30 -> +15 deg)");
        Button("DirReset"); // Auto
        Check((string)dirBtn.Content == "Auto", "DirReset snaps sector direction back to Auto");
        // Return T1 to 360 deg before branch drag test so Axis #2 matches prior branch geometry expectations.
        Button("ArcValue"); // 90
        Button("ArcValue"); // 60
        Button("ArcValue"); // 30
        Button("ArcValue"); // 10
        Button("ArcValue"); // 360

        var branches = (List<List<GeoPosition>>)draft.GetType().GetField("AxisBranches", Flags).GetValue(draft);
        GeoPosition origBranchNode = branches[1][0];
        Point brPx;
        Check(map.TryLocationToView(origBranchNode, out brPx), "Axis #2 branch diamond projects into view");
        Drag((int)Math.Round(brPx.X), (int)Math.Round(brPx.Y),
             (int)Math.Round(brPx.X) + 22, (int)Math.Round(brPx.Y) - 16);
        Check(AtPixel(branches[1][0], (int)Math.Round(brPx.X) + 22, (int)Math.Round(brPx.Y) - 16),
              "dragging a multi-axis branch diamond updates that flank coordinate");
        Button("Undo");
        Check(Math.Abs(branches[1][0].Latitude - origBranchNode.Latitude) < 0.0001 &&
              Math.Abs(branches[1][0].Longitude - origBranchNode.Longitude) < 0.0001,
              "Undo restores dragged multi-axis branch node");

        // 8. MULTI-TARGET INDEPENDENT STRIKE PACKAGE (T1 + T2) WITH MIXED AMMO RESERVATION!
        Button("AddTargetTab"); // creates T2!
        Check(ReadRowLabel(surfaceType, shipLakeErie, "usn_rgm_109e5").Contains("(8/10)") &&
              ReadRowLabel(surfaceType, shipPreble, "usn_rgm_109e").Contains("(5/8)") &&
              ReadRowLabel(surfaceType, shipLucas, "usn_rgm_109e").Contains("(4/6)"),
              "T2 reflects cross-tab per-(Ship,Ammo) reservation from T1 (Lake Erie E-5 8/10, Preble M 5/8, Lucas M 4/6)");

        ClickRowButton(surfaceType, shipLakeErie, "ToggleBtn", "usn_rgm_109e5");
        ClickRowButton(surfaceType, shipLakeErie, "PlusBtn", "usn_rgm_109e5");
        ClickRowButton(surfaceType, shipPreble, "ToggleBtn", "usn_rgm_109e");
        ClickRowButton(surfaceType, shipPreble, "PlusBtn", "usn_rgm_109e");
        Button("Axis1");
        Button("AxisPlus"); // 2-Axis for T2
        Button("ArcValue"); // T2 -> 180 deg
        Button("ArcValue"); // T2 -> 120 deg
        Button("DirLeft");  // T2 -> -15 deg
        Check((string)arcBtn.Content == "120\u00B0" && (string)dirBtn.Content == "-15\u00B0",
            "T2 edits its own independent sector arc (120 deg) and direction (-15 deg)");
        Button("PickTarget");
        Click(430, 175);

        var ghostPath = (Path)art.GetType().GetField("ghostRoutePath", Flags).GetValue(art);
        Check(ghostPath.Data.Bounds.Width > 30 &&
              ((string)((Button)panel.FindName("Launch")).Content) == "Launch All (11)" &&
              ((TextBlock)panel.FindName("RouteMetrics")).Text.Contains("Pkg 2T"),
              "Multi-target T1+T2 draws ghost overlay for T1 and shows Launch All (11) across Pkg 2T");

        // Launch All (11) -> dispatches BOTH usn_rgm_109e5 AND usn_rgm_109e across BOTH targets T1 & T2!
        Button("Launch");
        int pendingAfterPkg = (int)schedType.GetProperty("PendingCount", Flags).GetValue(null, null);
        var cancelBtn = (Button)panel.FindName("CancelTot");
        Check(proxy.LastDistinctTargetCount == 2 && proxy.LastTotalSalvo == 11 &&
              proxy.LastAmmoIds.Contains("usn_rgm_109e5") && proxy.LastAmmoIds.Contains("usn_rgm_109e") &&
              pendingAfterPkg > 0 && cancelBtn.Visibility == Visibility.Visible,
              "Launch All dispatches mixed RGM-109E-5 + RGM-109M across both T1 and T2 on one unified TOT schedule");

        Button("CancelTot");
        Check((int)schedType.GetProperty("PendingCount", Flags).GetValue(null, null) == 0 &&
              cancelBtn.Visibility == Visibility.Collapsed,
              "Cancel TOT clears all queued multi-target waves and hides Cancel button");

        // Verify TOT mode button cycles cleanly: TOT 4s -> TOT 8s -> TOT 0s -> TOT Off -> TOT 4s!
        string tDefault = (string)((Button)panel.FindName("TotToggle")).Content;
        Button("TotToggle");
        string t8 = (string)((Button)panel.FindName("TotToggle")).Content;
        Button("TotToggle");
        string t0 = (string)((Button)panel.FindName("TotToggle")).Content;
        Button("TotToggle");
        string tOff = (string)((Button)panel.FindName("TotToggle")).Content;
        Button("TotToggle");
        string tBack = (string)((Button)panel.FindName("TotToggle")).Content;
        Check(tDefault == "TOT 4s" && t8 == "TOT 8s" && t0 == "TOT 0s" && tOff == "TOT Off" && tBack == "TOT 4s",
            "TOT button cycles cleanly TOT 4s -> TOT 8s -> TOT 0s -> TOT Off -> TOT 4s");

        // 8b. Ghost overlay toggle (AllT <-> 1T) cleanly hides & restores inactive target ghost lines!
        var ghostToggleBtn = (Button)panel.FindName("GhostToggle");
        Check((string)ghostToggleBtn.Content == "AllT" && ghostPath.Data.Bounds.Width > 30,
            "GhostToggle defaults to AllT showing inactive target ghost routes");
        Button("GhostToggle");
        bool ghostHidden = ghostPath.Data.Bounds.IsEmpty || (ghostPath.Data.Bounds.Width <= 0.01f && ghostPath.Data.Bounds.Height <= 0.01f);
        Check((string)ghostToggleBtn.Content == "1T" && ghostHidden,
            "clicking GhostToggle switches to 1T and hides all inactive target ghost routes (label=" +
            ghostToggleBtn.Content + ", w=" + ghostPath.Data.Bounds.Width.ToString("0.0") + ")");
        Button("GhostToggle");
        Check((string)ghostToggleBtn.Content == "AllT" && ghostPath.Data.Bounds.Width > 30,
            "clicking GhostToggle again switches back to AllT and restores ghost routes");

        // 9. Verify 20 simultaneous target tabs (T1..T20), bounded scroll height, chunked ghost paths, and compact fit!
        for (int add = 0; add < 18; add++) Button("AddTargetTab"); // T2 -> T20!
        var tabBtns = (System.Collections.IList)surfaceType.GetField("tabButtons", Flags).GetValue(surface);
        var tabScroll = (FrameworkElement)panel.FindName("TargetTabsScroll");
        Check(tabBtns.Count == 20 && !((Button)panel.FindName("AddTargetTab")).IsEnabled && tabScroll.ActualHeight <= 46.0f,
            "StrikePackage supports up to 20 simultaneous target tabs (T1..T20) in a height-capped scroll bar (" + tabScroll.ActualHeight.ToString("0") + "px)");

        // Populate 14 inactive tabs with 4-axis geo targets to verify multi-chunk frozen ghost rendering (<=6 ghosts/chunk)!
        object pkgObj = surfaceType.GetField("package", Flags).GetValue(surface);
        var slotsList = (System.Collections.IList)pkgObj.GetType().GetField("Slots", Flags).GetValue(pkgObj);
        for (int s = 2; s < 16; s++)
        {
            object dSlot = slotsList[s].GetType().GetField("Draft", Flags).GetValue(slotsList[s]);
            dSlot.GetType().GetMethod("SetGeoTarget", Flags).Invoke(dSlot, new object[] { new GeoPosition(30.05 + (s % 5) * 0.08, 15.1 + (s / 5) * 0.25, 0) });
            dSlot.GetType().GetMethod("SetAxisCount", Flags).Invoke(dSlot, new object[] { 4 });
        }
        Frame();
        var ghostChunks = (List<Path>)art.GetType().GetField("ghostRouteChunks", Flags).GetValue(art);
        bool ghostChunksOk = ghostChunks.Count >= 3;
        for (int c = 0; c < 3 && ghostChunksOk; c++)
        {
            if (ghostChunks[c].Visibility != Visibility.Visible || ghostChunks[c].Data == null || !ghostChunks[c].Data.IsFrozen)
                ghostChunksOk = false;
        }
        Check(ghostChunksOk, "16 inactive targets chunk into >=3 dedicated frozen ghost StreamGeometries (<=6 targets/chunk)");

        // Verify GhostToggle hides & collapses excess ghost chunks cleanly under 20-tab load.
        Button("GhostToggle"); // 1T
        bool ghostCollapsed = ghostChunks[0].Data.Bounds.IsEmpty || (ghostChunks[0].Data.Bounds.Width <= 0.01f && ghostChunks[0].Data.Bounds.Height <= 0.01f);
        for (int c = 1; c < ghostChunks.Count && ghostCollapsed; c++)
            if (ghostChunks[c].Visibility != Visibility.Collapsed || ghostChunks[c].Data != null) ghostCollapsed = false;
        Check(ghostCollapsed, "GhostToggle 1T collapses all excess ghost chunks under 20-tab load");
        Button("GhostToggle"); // back to AllT

        // Verify compact 380x340 map STILL fits cleanly with all 20 target tabs open!
        view.SetSize(380, 340);
        Frame();
        Check(panel.ActualWidth < map.ActualWidth && panel.ActualHeight < map.ActualHeight,
            "20-target panel fits cleanly inside compact 380x340 map without overflowing");
        view.SetSize(960, 640);
        Frame();

        // Remove T20..T2 cleanly back to T1.
        for (int rem = 0; rem < 19; rem++) Button("RemoveTargetTab");
        Button("Axis1");
        Check(tabBtns.Count == 1 && ((TextBlock)panel.FindName("TargetInfo")).Text.StartsWith("T1:"),
            "removing tabs T20..T2 cleanly returns to editing T1");

        // 10. All preset in All Mix checks far-away Curtis Wilbur OVER + submarine Virginia OVER (50nm range) -> blocks Launch!
        Button("PresetAll");
        var overPath = (Path)art.GetType().GetField("draftOverRange", Flags).GetValue(art);
        Check(ReadRowLabel(surfaceType, shipFarWilbur, "usn_rgm_109e5").Contains("OVER") &&
              !((Button)panel.FindName("Launch")).IsEnabled &&
              overPath.Data.Bounds.Height > 20,
              "All preset in All Mix flags out-of-range ships OVER, renders red feeder, and blocks Launch");

        // Switch filter to UGM-109E (submarine Virginia, 50 nm range) -> preserves T1's 3 WPs and flags OVER RANGE.
        Button("PrevAmmo"); // All Mix -> UGM-109E
        Check(((TextBlock)panel.FindName("AmmoLabel")).Text.Contains("UGM-109E") &&
              ((TextBlock)panel.FindName("LauncherName")).Text == "SSN-774 Virginia" &&
              wps.Count == 3 && !((Button)panel.FindName("Launch")).IsEnabled,
              "filtering to submarine UGM-109E preserves route, auto-selects submarine, and checks its range");

        // 10b. Verify airborne [Air] B-1B Lancer with AGM-158C LRASM + moving-ship lead prediction in live Noesis UI!
        Button("NextAmmo"); // back to All Mix
        Check(ReadRowLabel(surfaceType, airB1B, "usn_agm_158c").Contains("[Air] B-1B Lancer") &&
              ReadRowLabel(surfaceType, airB1B, "usn_agm_158c").Contains("A158C"),
              "All Mix lists airborne aircraft with [Air] tag and A158C ammo label");

        proxy.SetMapSelected(airB1B);
        Button("PresetThis");
        proxy.SetMockTargetVelocity(25.0, 90.0);
        Button("AxisPlus"); // 2-Axis on moving target
        Frame();
        var leadPath = (Path)art.GetType().GetField("leadTargetPath", Flags).GetValue(art);
        bool hasLeadUi = (bool)draft.GetType().GetField("HasPredictedLead", Flags).GetValue(draft);
        double uiLeadNmi = (double)draft.GetType().GetField("PredictedLeadNmi", Flags).GetValue(draft);
        Check(((TextBlock)panel.FindName("LauncherName")).Text == "B-1B Lancer" &&
              ((Button)panel.FindName("Launch")).IsEnabled &&
              hasLeadUi && uiLeadNmi > 1.5 &&
              ((TextBlock)panel.FindName("TargetInfo")).Text.Contains("Lead") &&
              leadPath.Data.Bounds.Width > 5,
              "airborne B-1B AGM-158C targets moving ship with live lead prediction (" + uiLeadNmi.ToString("0.0") + " nm) and lead vector overlay");

        // Verify single B-1B firing 4x AGM-158C across 4 axes uses Zero-Wait Air Dogleg Sync in live UI!
        proxy.SetMockTargetVelocity(0.0, 0.0);
        Button("AxisPlus"); // 3
        Button("AxisPlus"); // 4
        // Increase B-1B salvo to x4 via slot dictionary (since row 7 is below headless ScrollViewer clip) and refresh.
        var slotObj = surfaceType.GetProperty("ActiveSlot", Flags).GetValue(surface, null);
        var checkedSet = (System.Collections.IEnumerable)slotObj.GetType().GetField("CheckedEntries", Flags).GetValue(slotObj);
        object b1EntryKey = null;
        foreach (object k in checkedSet) { b1EntryKey = k; break; }
        var salvoDict = (System.Collections.IDictionary)slotObj.GetType().GetField("SalvoByEntry", Flags).GetValue(slotObj);
        salvoDict[b1EntryKey] = 4;
        Frame();
        object pkgAir = surfaceType.GetField("lastPackagePlan", Flags).GetValue(surface);
        int uiDoglegs = (int)pkgAir.GetType().GetField("AirDoglegCount", Flags).GetValue(pkgAir);
        double uiAirDelay = (double)pkgAir.GetType().GetField("MaxDelaySeconds", Flags).GetValue(pkgAir);
        Check(uiDoglegs > 0 && uiAirDelay < 0.1 &&
              ((TextBlock)panel.FindName("RouteMetrics")).Text.Contains("Dogleg Sync"),
              "4-axis B-1B salvo activates Zero-Wait Air Dogleg Sync in UI (doglegs=" + uiDoglegs + ", delay=0s)");

        // Verify LRASM-exclusive ATR Auto / ATR Focus toggle on UI panel and launch plan propagation!
        var atrBtn = (Button)panel.FindName("AtrToggle");
        var pkgAirItems = (System.Collections.IList)pkgAir.GetType().GetField("Items", Flags).GetValue(pkgAir);
        bool firstAirAtrDefault = (bool)pkgAirItems[0].GetType().GetField("LrasmAutoSelect", Flags).GetValue(pkgAirItems[0]);
        Check(atrBtn.IsEnabled && (string)atrBtn.Content == "ATR Auto" && firstAirAtrDefault,
            "AtrToggle is enabled for LRASM, defaults to ATR Auto, and sets LrasmAutoSelect=true on LRASM launch items");
        Button("AtrToggle");
        Frame();
        object pkgAirFocus = surfaceType.GetField("lastPackagePlan", Flags).GetValue(surface);
        var pkgAirFocusItems = (System.Collections.IList)pkgAirFocus.GetType().GetField("Items", Flags).GetValue(pkgAirFocus);
        bool firstAirAtrFocus = (bool)pkgAirFocusItems[0].GetType().GetField("LrasmAutoSelect", Flags).GetValue(pkgAirFocusItems[0]);
        Check((string)atrBtn.Content == "ATR Focus" && !firstAirAtrFocus,
            "clicking AtrToggle switches LRASM to ATR Focus (LrasmAutoSelect=false)");
        Button("AtrToggle"); // restore ATR Auto
        Button("Axis1");

        // 10c. Verify Harpoon Block 1C (RGM-84D, 80 nm range) realistic 3-waypoint cap in live Noesis UI!
        object shipHarpoon = new object();
        GeoPosition harpoonStart = new GeoPosition(30.00, 15.30, 0);
        proxy.AddLauncher(shipHarpoon, "FFG-7 Oliver Hazard Perry", null, false, false, harpoonStart, new[]
        {
            proxy.MakeAmmo("usn_rgm_84d", "RGM-84D Harpoon", 4, 80f, 3.5f, 540f, 8f, false)
        });
        Button("AddTargetTab"); // T2: clean short-range route within 80 nm
        for (int tries = 0; tries < 10 && !((TextBlock)panel.FindName("AmmoLabel")).Text.Contains("RGM-84D"); tries++)
            Button("NextAmmo");
        Check(!atrBtn.IsEnabled, "AtrToggle disables cleanly when filtered to non-LRASM missile (RGM-84D)");
        // Click 3 tight waypoints (~10 nm apart) and a target ~35 nm East of FFG-7 (well inside 80 nm range).
        Point hPx;
        Check(map.TryLocationToView(harpoonStart, out hPx), "FFG-7 Harpoon launcher projects into view");
        int hx = (int)Math.Round(hPx.X);
        int hy = (int)Math.Round(hPx.Y);
        Button("AddWp");
        Click(hx + 18, hy - 10);
        Click(hx + 36, hy - 16);
        Click(hx + 54, hy - 10);
        var addWpBtn = (Button)panel.FindName("AddWp");
        object draftT2 = GetActiveDraft(surfaceType);
        var wpsT2 = (List<GeoPosition>)draftT2.GetType().GetField("Waypoints", Flags).GetValue(draftT2);
        Check(((TextBlock)panel.FindName("AmmoLabel")).Text.Contains("RGM-84D") &&
              wpsT2.Count == 3 && !addWpBtn.IsEnabled,
            "Harpoon Block 1C (RGM-84D) accepts 3 waypoints and disables AddWp at 3-WP hardware limit");
        // Set target ~35 nm East (valid inside 80 nm with 3 WPs -> Launch enabled!).
        Button("PickTarget");
        Click(hx + 72, hy);
        Check(((Button)panel.FindName("Launch")).IsEnabled,
            "Harpoon Block 1C (RGM-84D) with 3 trunk WPs inside 80 nm enables Launch");
        // Now enable 2-Axis at 5 nm IP -> 3 trunk + 2 branch = 5 WPs > 3 while still inside 80 nm -> flags WP>3 & blocks Launch!
        Button("AxisPlus"); // 2-Axis
        while ((string)((Button)panel.FindName("IpRadius")).Content != "5nm") Button("IpRadius");
        Check(!((Button)panel.FindName("Launch")).IsEnabled &&
              ReadRowLabel(surfaceType, shipHarpoon, "usn_rgm_84d").Contains("WP>3") &&
              ((TextBlock)panel.FindName("RouteMetrics")).Text.Contains("WP LIMIT (>3)"),
            "Harpoon Block 1C (RGM-84D) flags WP>3 and blocks Launch when trunk+branch exceeds 3 waypoints");
        Button("RemoveTargetTab"); // back to T1 cleanly

        // 11. This preset restores single-ship tracking and renders active missile overlay.
        proxy.SetActiveMissileOverlay(new GeoPosition(30.0, 15.0, 0),
            new List<GeoPosition> { new GeoPosition(30.2, 15.4, 0) },
            new GeoPosition(30.1, 15.9, 0));
        proxy.SetMapSelected(shipPreble);
        Button("PresetThis");
        Frame();
        var activePath = (Path)art.GetType().GetField("activeFlightPath", Flags).GetValue(art);
        Check(((TextBlock)panel.FindName("LauncherName")).Text == "DDG-88 Preble" &&
              wps.Count == 3 && activePath.Data.Bounds.Width > 20,
              "This preset restores single-ship tracking, preserves shared route, and renders active missile overlay");

        // 11b. Moderate 60-missile wave uses full dual-pass chunks (outline + fill, dedicated frozen non-shared geometries).
        proxy.SetManyActiveMissileOverlays(60);
        Frame();
        var outlineChunks = (List<Path>)art.GetType().GetField("activeOutlineChunks", Flags).GetValue(art);
        var pathChunks = (List<Path>)art.GetType().GetField("activePathChunks", Flags).GetValue(art);
        bool modLight = (bool)art.GetType().GetField("LastActiveUsedLightweightMode", Flags).GetValue(art);
        bool chunksOk = !modLight && pathChunks.Count >= 3 && outlineChunks.Count == pathChunks.Count;
        for (int c = 0; c < 3 && chunksOk; c++)
        {
            if (pathChunks[c].Visibility != Visibility.Visible || outlineChunks[c].Visibility != Visibility.Visible) chunksOk = false;
            if (pathChunks[c].Data == null || outlineChunks[c].Data == null) chunksOk = false;
            if (ReferenceEquals(pathChunks[c].Data, outlineChunks[c].Data)) chunksOk = false;
            if (!pathChunks[c].Data.IsFrozen || !outlineChunks[c].Data.IsFrozen) chunksOk = false;
        }
        Check(chunksOk, "60 active missiles render in full dual-pass frozen chunks (<=24 missiles/chunk)");

        // 11c. Massive 360-missile wave (10x heavy B-1B LRASM salvo) switches to lightweight pass + downstream leg dedup!
        proxy.SetManyActiveMissileOverlays(360);
        Frame();
        bool heavyLight = (bool)art.GetType().GetField("LastActiveUsedLightweightMode", Flags).GetValue(art);
        int heavySegs = (int)art.GetType().GetField("LastActiveRenderedSegments", Flags).GetValue(art);
        bool heavyOk = heavyLight && pathChunks.Count >= 15 && heavySegs > 200 && heavySegs < 500;
        for (int c = 0; c < 15 && heavyOk; c++)
        {
            if (pathChunks[c].Visibility != Visibility.Visible || pathChunks[c].Data == null || !pathChunks[c].Data.IsFrozen)
                heavyOk = false;
            if (outlineChunks[c].Visibility != Visibility.Collapsed || outlineChunks[c].Data != null)
                heavyOk = false;
        }
        Check(heavyOk, "360 active missiles auto-switch to lightweight pass (15 frozen chunks, outlines off, deduped to " + heavySegs + " segs)");

        // 11d. Flt toggle disables active-missile overlay cleanly and collapsed panel skips fleet & active polling!
        Button("ActiveRoutesToggle");
        var fltBtn = (Button)panel.FindName("ActiveRoutesToggle");
        int segsOff = (int)art.GetType().GetField("LastActiveRenderedSegments", Flags).GetValue(art);
        Check(!proxy.ShowActiveFlightRoutes && (fltBtn.Content as string) == "Flt-" && segsOff == 0,
            "Flt toggle disables active-missile overlay (Flt-, 0 rendered segments)");

        // Collapse panel and run multiple non-dirty ticks: must skip GetFriendlyLaunchers AND CollectActiveMissiles!
        Button("TogglePanel");
        int launchersBefore = proxy.GetFriendlyLaunchersCalls;
        int activeBefore = proxy.CollectActiveMissilesCalls;
        for (int f = 0; f < 5; f++)
        {
            Call(surface, "Tick");
            view.Update(time += 0.05);
        }
        Check(proxy.GetFriendlyLaunchersCalls == launchersBefore && proxy.CollectActiveMissilesCalls == activeBefore,
            "collapsed panel with Flt- runs zero fleet scans and zero active-missile redraws");

        // Re-expand and toggle Flt back ON: restores 360-missile lightweight overlay cleanly.
        Button("TogglePanel");
        Button("ActiveRoutesToggle");
        int segsRestored = (int)art.GetType().GetField("LastActiveRenderedSegments", Flags).GetValue(art);
        Check(proxy.ShowActiveFlightRoutes && (fltBtn.Content as string) == "Flt" && segsRestored > 200,
            "toggling Flt back ON restores 360-missile overlay (" + segsRestored + " segs)");

        proxy.ClearActiveMissileOverlays();
        Frame();
        bool collapsedOk = pathChunks[0].Visibility == Visibility.Visible && pathChunks[0].Data != null;
        for (int c = 1; c < pathChunks.Count && collapsedOk; c++)
        {
            if (pathChunks[c].Visibility != Visibility.Collapsed || pathChunks[c].Data != null) collapsedOk = false;
        }
        Check(collapsedOk, "clearing active missiles collapses excess chunks cleanly");

        // 12. Dispose and reattach cleanly.
        ((IDisposable)surface).Dispose();
        surface = surfaceType.GetMethod("Attach", Flags).Invoke(null, new object[] { map, proxy.ProxyInstance, markup });
        Frame();
        Check(surface != null, "PlannerSurface disposes and reattaches cleanly");
        ((IDisposable)surface).Dispose();
        view.Deactivate();
    }

    public class TestContextProxy : DispatchProxy
    {
        private Type ammoOptionType;
        private Type launcherInfoType;
        private Type planType;
        private Type plannedItemType;
        private Type pickedContactType;
        private Type activeOverlayType;
        private Type schedType;
        private Type pendingType;
        private object mapSelectedKey;
        private readonly List<object> launcherInfos = new List<object>();
        private readonly List<object> activeOverlays = new List<object>();
        private GeoPosition? mockContactGeo;
        private string mockContactName;
        private double mockTargetSpeedKt;
        private double mockTargetCourseDeg;

        internal double SimTime = 100.0;
        internal float UiScale = 1.0f;
        internal float PanelLeft = 6f;
        internal float PanelBottom = 38f;
        internal bool ShowActiveFlightRoutes = true;
        internal int GetFriendlyLaunchersCalls;
        internal int CollectActiveMissilesCalls;
        internal int LaunchCalls;
        internal int LastItemCount;
        internal int LastDistinctTargetCount;
        internal int LastTotalSalvo;
        internal int LastImmediateMissiles;
        internal int LastQueuedMissiles;
        internal readonly HashSet<string> LastAmmoIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        internal object ProxyInstance;

        internal static TestContextProxy Create(
            Type iface,
            Type ammoOptionType,
            Type launcherInfoType,
            Type planType,
            Type plannedItemType,
            Type pickedContactType,
            Type activeOverlayType,
            Type schedType,
            Type pendingType)
        {
            MethodInfo genericCreate = typeof(DispatchProxy).GetMethod("Create", Type.EmptyTypes)
                .MakeGenericMethod(iface, typeof(TestContextProxy));
            object instance = genericCreate.Invoke(null, null);
            var proxy = (TestContextProxy)instance;
            proxy.ProxyInstance = instance;
            proxy.ammoOptionType = ammoOptionType;
            proxy.launcherInfoType = launcherInfoType;
            proxy.planType = planType;
            proxy.plannedItemType = plannedItemType;
            proxy.pickedContactType = pickedContactType;
            proxy.activeOverlayType = activeOverlayType;
            proxy.schedType = schedType;
            proxy.pendingType = pendingType;
            return proxy;
        }

        internal void SetMockContact(GeoPosition? geo, string name)
        {
            mockContactGeo = geo;
            mockContactName = name;
        }

        internal void SetMockTargetVelocity(double speedKnots, double courseDeg)
        {
            mockTargetSpeedKt = speedKnots;
            mockTargetCourseDeg = courseDeg;
        }

        internal object MakeAmmo(string id, string display, int count, float maxNm, float minNm, float speedKt, float termNm, bool targetReq)
        {
            return Activator.CreateInstance(ammoOptionType, Flags, null,
                new object[] { id, display, count, maxNm, minNm, speedKt, termNm, targetReq, null }, null);
        }

        internal void AddLauncher(object key, string name, object formationKey, bool isSubmarine, bool isAircraft, GeoPosition geo, object[] ammos)
        {
            Type listType = typeof(List<>).MakeGenericType(ammoOptionType);
            object ammoList = Activator.CreateInstance(listType);
            MethodInfo add = listType.GetMethod("Add");
            for (int i = 0; i < ammos.Length; i++) add.Invoke(ammoList, new object[] { ammos[i] });

            object info = Activator.CreateInstance(launcherInfoType, Flags, null,
                new object[] { key, name, formationKey, isSubmarine, isAircraft, geo, ammoList }, null);
            launcherInfos.Add(info);
        }

        internal void SetMapSelected(object key) { mapSelectedKey = key; }

        internal void SetActiveMissileOverlay(GeoPosition pos, List<GeoPosition> rem, GeoPosition finalGeo)
        {
            activeOverlays.Clear();
            activeOverlays.Add(Activator.CreateInstance(activeOverlayType, Flags, null,
                new object[] { pos, rem, finalGeo }, null));
        }

        internal void SetManyActiveMissileOverlays(int count)
        {
            activeOverlays.Clear();
            for (int i = 0; i < count; i++)
            {
                double latOff = (i % 20) * 0.04;
                double lonOff = (i / 20) * 0.05;
                var rem = new List<GeoPosition>
                {
                    new GeoPosition(30.2 + (i % 8) * 0.05, 15.4 + (i % 4) * 0.05, 0),
                    new GeoPosition(30.3 + (i % 8) * 0.05, 15.6 + (i % 4) * 0.05, 0)
                };
                // Mix on-screen and off-screen missiles to exercise viewport clipping + diamond deduplication.
                double startLat = (i % 17 == 0) ? 45.0 : (29.8 + latOff);
                activeOverlays.Add(Activator.CreateInstance(activeOverlayType, Flags, null,
                    new object[] { new GeoPosition(startLat, 14.8 + lonOff, 0), rem, new GeoPosition(30.4, 16.0, 0) }, null));
            }
        }

        internal void ClearActiveMissileOverlays()
        {
            activeOverlays.Clear();
        }

        protected override object Invoke(MethodInfo targetMethod, object[] args)
        {
            switch (targetMethod.Name)
            {
                case "get_MapSelectedLauncherKey": return mapSelectedKey;
                case "get_CurrentSimTime": return SimTime;
                case "get_UiScale": return UiScale;
                case "set_UiScale": UiScale = (float)args[0]; return null;
                case "get_PanelLeft": return PanelLeft;
                case "set_PanelLeft": PanelLeft = (float)args[0]; return null;
                case "get_PanelBottom": return PanelBottom;
                case "set_PanelBottom": PanelBottom = (float)args[0]; return null;
                case "get_ShowActiveFlightRoutes": return ShowActiveFlightRoutes;
                case "set_ShowActiveFlightRoutes": ShowActiveFlightRoutes = (bool)args[0]; return null;
                case "GetFriendlyLaunchers":
                {
                    GetFriendlyLaunchersCalls++;
                    Type listType = typeof(List<>).MakeGenericType(launcherInfoType);
                    object list = Activator.CreateInstance(listType);
                    MethodInfo add = listType.GetMethod("Add");
                    for (int i = 0; i < launcherInfos.Count; i++) add.Invoke(list, new object[] { launcherInfos[i] });
                    return list;
                }
                case "ValidateTarget":
                {
                    object ammo = args[1];
                    object contact = args[2];
                    bool req = (bool)ammoOptionType.GetField("TargetRequired", Flags).GetValue(ammo);
                    if (contact == null && req)
                    {
                        args[3] = "Requires a unit target.";
                        return false;
                    }
                    args[3] = null;
                    return true;
                }
                case "TryPickContact":
                {
                    if (!mockContactGeo.HasValue) return null;
                    Point pointer = (Point)args[0];
                    Delegate proj = (Delegate)args[1];
                    object[] pArgs = new object[] { mockContactGeo.Value, default(Point) };
                    bool ok = (bool)proj.DynamicInvoke(pArgs);
                    if (!ok) return null;
                    Point screen = (Point)pArgs[1];
                    float dx = screen.X - pointer.X;
                    float dy = screen.Y - pointer.Y;
                    if (dx * dx + dy * dy > 24f * 24f) return null;
                    return Activator.CreateInstance(pickedContactType, Flags, null,
                        new object[] { null, null, mockContactGeo.Value, mockContactName }, null);
                }
                case "TryGetTargetVelocity":
                {
                    if (mockTargetSpeedKt >= 1.5)
                    {
                        args[2] = mockTargetSpeedKt;
                        args[3] = mockTargetCourseDeg;
                        return true;
                    }
                    args[2] = 0.0;
                    args[3] = 0.0;
                    return false;
                }
                case "IssueStrikePlan":
                {
                    object plan = args[0];
                    var items = (System.Collections.IList)planType.GetField("Items", Flags).GetValue(plan);
                    LaunchCalls++;
                    LastItemCount = items.Count;
                    LastDistinctTargetCount = (int)planType.GetField("DistinctTargetCount", Flags).GetValue(plan);
                    LastTotalSalvo = 0;
                    LastImmediateMissiles = 0;
                    LastQueuedMissiles = 0;
                    LastAmmoIds.Clear();

                    string display = "Tomahawk";
                    MethodInfo enq = schedType.GetMethod("Enqueue", Flags);
                    for (int i = 0; i < items.Count; i++)
                    {
                        object item = items[i];
                        object launcher = plannedItemType.GetField("Launcher", Flags).GetValue(item);
                        object key = launcherInfoType.GetField("Key", Flags).GetValue(launcher);
                        string name = (string)launcherInfoType.GetField("Name", Flags).GetValue(launcher);
                        object ammo = plannedItemType.GetField("Ammo", Flags).GetValue(item);
                        int salvo = (int)plannedItemType.GetField("Salvo", Flags).GetValue(item);
                        int axisIdx = (int)plannedItemType.GetField("AxisIndex", Flags).GetValue(item);
                        double delay = (double)plannedItemType.GetField("DelaySeconds", Flags).GetValue(item);
                        double tot = (double)plannedItemType.GetField("TotArrivalTime", Flags).GetValue(item);
                        var wps = (List<GeoPosition>)plannedItemType.GetField("FullWaypoints", Flags).GetValue(item);
                        var tGeo = (GeoPosition)plannedItemType.GetField("TargetGeo", Flags).GetValue(item);
                        string tLbl = (string)plannedItemType.GetField("TargetLabel", Flags).GetValue(item);

                        string aid = (string)ammoOptionType.GetField("AmmoId", Flags).GetValue(ammo);
                        display = (string)ammoOptionType.GetField("DisplayName", Flags).GetValue(ammo);
                        LastAmmoIds.Add(aid);
                        LastTotalSalvo += salvo;

                        if (delay > 3.0)
                        {
                            LastQueuedMissiles += salvo;
                            object p = Activator.CreateInstance(pendingType, Flags, null, new object[]
                            {
                                key, name, aid, display, null, tGeo, tLbl,
                                axisIdx, salvo, wps, SimTime + delay, tot, 4.0
                            }, null);
                            enq.Invoke(null, new object[] { p });
                        }
                        else
                        {
                            LastImmediateMissiles += salvo;
                        }
                    }
                    args[1] = LastQueuedMissiles > 0
                        ? ("TOT " + LastDistinctTargetCount + "T: " + LastImmediateMissiles + "x now, " + LastQueuedMissiles + "x queued.")
                        : ("Ordered " + LastTotalSalvo + "x " + display + ".");
                    return true;
                }
                case "CollectActiveMissiles":
                {
                    CollectActiveMissilesCalls++;
                    var list = (System.Collections.IList)args[0];
                    list.Clear();
                    for (int i = 0; i < activeOverlays.Count; i++) list.Add(activeOverlays[i]);
                    return null;
                }
                default:
                    throw new NotSupportedException("Unexpected IPlannerContext call: " + targetMethod.Name);
            }
        }
    }
}
