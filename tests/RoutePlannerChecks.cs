using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using MapControl;
using Noesis;
using SeaPower;
using UnityEngine;

internal static class RoutePlannerChecks
{
    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Static |
        BindingFlags.Public | BindingFlags.NonPublic;

    private static MapProjection projection;
    private static ViewTransform viewport;
    private static int passed;

    public static int Main(string[] args)
    {
        // args: 0=pluginPath, 1=managedDir, 2=bepCoreDir, 3=nativePluginsDir, 4=stockAmmoDir, 5=rsaAmmoDir, 6=autoTotDll, 7=satcomDll
        AppDomain.CurrentDomain.AssemblyResolve += delegate(object sender, ResolveEventArgs missing)
        {
            string name = new AssemblyName(missing.Name).Name + ".dll";
            foreach (string directory in new[] { args[1], args[2] })
            {
                string path = System.IO.Path.Combine(directory, name);
                if (File.Exists(path)) return Assembly.LoadFrom(path);
            }
            return null;
        };

        try
        {
            Assembly plugin = Assembly.LoadFrom(args[0]);
            RunCoreChecks(plugin, args);
            NativeUiChecks.Run(plugin, args[3], IncrementPass);
            Console.WriteLine("TOTAL PASSED: " + passed);
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.GetBaseException());
            return 1;
        }
    }

    private static void IncrementPass() { passed++; }

    private static void Check(bool ok, string label)
    {
        if (!ok) throw new InvalidOperationException("FAILED: " + label);
        passed++;
        Console.WriteLine("PASS " + label);
    }

    private static object Call(Type t, object instance, string method, params object[] args)
    {
        return t.GetMethod(method, Members).Invoke(instance, args);
    }

    private static bool Near(GeoPosition a, GeoPosition b, double tol = 0.0001)
    {
        return Math.Abs(a.Latitude - b.Latitude) < tol && Math.Abs(a.Longitude - b.Longitude) < tol;
    }

    private static bool Project(GeoPosition geo, out Point viewPoint)
    {
        Point worldPoint;
        bool visible = projection.TryLocationToMap(geo.Latitude, geo.Longitude, out worldPoint);
        viewPoint = viewport.MapToView(worldPoint);
        return visible;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RunCoreChecks(Assembly plugin, string[] args)
    {
        CheckDependenciesAndXaml(plugin);
        CheckReleaseMetadataAndRsaRuntimeCompat(plugin);
        CheckTomahawkCatalog(plugin, args[4], args[5]);
        CheckCodecRoundTrip(plugin);
        CheckDraftUndoAndLimits(plugin);
        CheckProjectionsAndPicking(plugin);
        CheckClosedLoopMultiLegFlight(plugin);
        CheckMultiAxisTotSimulation(plugin);
        CheckDynamicStrikePackageAndHarpoon(plugin, args[5]);
        CheckLrasmCooperativeAllocator(plugin);
        CheckLrasmTerminalHandoffGuards(plugin);
        CheckLargeWavePerformanceGuards(plugin);
        CheckPolylineNonMutation(plugin);
        CheckAutoTotAndSatcomInterop(plugin, args[6], args[7]);
    }

    private static void CheckDependenciesAndXaml(Assembly plugin)
    {
        string[] expected =
        {
            "mscorlib", "System", "System.Core", "BepInEx", "0Harmony", "Seapower-Scripts",
            "UniRx", "Noesis.NoesisGUI", "UnityEngine.CoreModule", "UnityEngine.ParticleSystemModule", "netstandard"
        };
        var refs = plugin.GetReferencedAssemblies().Select(r => r.Name).ToList();
        Check(refs.All(dep => expected.Contains(dep)), "only game, runtime, Harmony and BepInEx dependencies");

        using (Stream markup = plugin.GetManifestResourceStream("MissileRoutePlanner.Panel.xaml"))
        {
            Check(markup != null, "embedded PlannerPanel XAML resource exists");
            var controls = XDocument.Load(markup).Root.DescendantsAndSelf()
                .Attributes(XName.Get("Name", "http://schemas.microsoft.com/winfx/2006/xaml"))
                .Select(x => x.Value).ToList();
            string[] required =
            {
                "HeaderDragBar", "DragHandle", "TogglePanel", "ScaleControls", "ScaleDown", "ScaleReset", "ScaleUp",
                "Body", "TargetTabs", "AddTargetTab", "RemoveTargetTab",
                "LauncherName", "PresetThis", "PresetFormation", "PresetAll",
                "PrevAmmo", "AmmoLabel", "NextAmmo", "SalvoLabel", "LauncherScroll", "LauncherList",
                "Axis1", "AxisMinus", "AxisCountLabel", "AxisPlus", "Axis8", "TotToggle", "IpRadius",
                "ArcGroup", "ArcMinus", "ArcValue", "ArcPlus", "AtrToggle", "DirGroup", "DirLeft", "DirReset", "DirRight",
                "Browse", "AddWp", "PickTarget", "Undo", "Clear",
                "TargetInfo", "RouteMetrics", "StatusText", "CancelTot", "Launch"
            };
            Check(required.All(name => controls.Count(c => c == name) == 1),
                "packaged XAML contains every bound control exactly once");
        }
    }

    private static void CheckReleaseMetadataAndRsaRuntimeCompat(Assembly plugin)
    {
        Type pluginType = plugin.GetType("MissileRoutePlanner.MissileRoutePlannerPlugin", true);
        var attr = (BepInEx.BepInPlugin)Attribute.GetCustomAttribute(pluginType, typeof(BepInEx.BepInPlugin));
        Check(attr != null && attr.GUID == "com.atlas8m.seapower.missileroute" &&
              attr.Name == "Missile Route" && attr.Version.ToString() == "1.1.0",
            "BepInPlugin metadata matches release ('com.atlas8m.seapower.missileroute', 'Missile Route', '1.1.0')");

        Type patchesType = plugin.GetType("MissileRoutePlanner.RouteGuidancePatches", true);
        MethodInfo compatMethod = patchesType.GetMethod("ApplyRsaRuntimeCompatPatch", Members);
        bool verboseDefault = (bool)patchesType.GetField("VerboseLogging", Members).GetValue(null);
        Check(!verboseDefault, "VerboseLogging defaults to false to keep Player.log clean in large waves");

        const float FeetToUnity = 0.00453571f;
        const float NmiToUnity = 27.55947132f;

        // 1. Unmodified RSA usn_agm_158c (MCC=None, MaxLoftAlt=3000 ft) -> gets BOTH Datalink + 20 ft search alt!
        var agm158 = MakeMockAp(3.5f, 40f, 0f, 19f, 60f, 100f);
        agm158._ammunitionFileName = "usn_agm_158c";
        agm158._guidanceType = AmmunitionParameters.GuidanceType.ActiveRadarHoming;
        agm158._midCourseCorrection = AmmunitionParameters.MidCourseCorrection.None;
        agm158._sharedSensorLink = false;
        agm158._requiresGuidance = false;
        agm158._terrainFollowFlight = true;
        agm158._maxLaunchRangeInMiles = 564f;
        agm158._seaSkimmingStartDistToTargetUnity = 1000f * NmiToUnity;
        agm158._maxLoftAltUnity = 3000f * FeetToUnity;
        agm158._currentMinFlightAltUnity = 3000f * FeetToUnity;
        agm158._seaSkimmingAltUnity = 20f * FeetToUnity;
        agm158._finalFlightPhaseAltUnity = 20f * FeetToUnity;
        agm158._terminalAltUnity = 20f * FeetToUnity;

        // Disabled toggles -> zero mutation.
        int maskOff = (int)compatMethod.Invoke(null, new object[] { agm158, null, false, false });
        Check(maskOff == 0 && agm158._midCourseCorrection.IsNone && !agm158._sharedSensorLink &&
              Math.Abs(agm158._maxLoftAltUnity - 3000f * FeetToUnity) < 1e-5f,
            "RSA runtime compat toggles cleanly disable both patches when set to false");

        // Enabled toggles -> upgrades MCC to Datalink + derived fields + lowers unused 3000 ft loft floor to 20 ft.
        int maskAgm158 = (int)compatMethod.Invoke(null, new object[] { agm158, null, true, true });
        Check(maskAgm158 == 3 && agm158._midCourseCorrection.IsDatalink && agm158._sharedSensorLink && agm158._requiresGuidance &&
              Math.Abs(agm158._maxLoftAltUnity - 20f * FeetToUnity) < 1e-5f &&
              Math.Abs(agm158._currentMinFlightAltUnity - 20f * FeetToUnity) < 1e-5f,
            "RSA runtime compat upgrades unmodified usn_agm_158c to Datalink + SharedSensorLink + 20 ft sea-skimming floor");

        // 2. Unmodified RSA usn_agm_84n -> upgrades MCC to Datalink + derived fields.
        var agm84n = MakeMockAp(1.0f, 15f, 0f, 8f, 0f, 20f);
        agm84n._ammunitionFileName = "usn_agm_84n";
        agm84n._guidanceType = AmmunitionParameters.GuidanceType.ActiveRadarHoming;
        agm84n._midCourseCorrection = AmmunitionParameters.MidCourseCorrection.None;
        agm84n._sharedSensorLink = false;
        agm84n._requiresGuidance = false;
        int mask84n = (int)compatMethod.Invoke(null, new object[] { agm84n, null, true, true });
        Check(mask84n == 1 && agm84n._midCourseCorrection.IsDatalink && agm84n._sharedSensorLink && agm84n._requiresGuidance,
            "RSA runtime compat upgrades unmodified usn_agm_84n (Harpoon Block II+) to Datalink");

        // 3. Unmodified RSA usn_rgm_158c (already Datalink, MaxLoftAlt=3000 ft) -> lowers search alt floor only.
        var rgm158 = MakeMockAp(3.5f, 40f, 0f, 19f, 60f, 100f);
        rgm158._ammunitionFileName = "usn_rgm_158c";
        rgm158._midCourseCorrection = AmmunitionParameters.MidCourseCorrection.Datalink;
        rgm158._terrainFollowFlight = true;
        rgm158._maxLaunchRangeInMiles = 564f;
        rgm158._seaSkimmingStartDistToTargetUnity = 1000f * NmiToUnity;
        rgm158._maxLoftAltUnity = 3000f * FeetToUnity;
        rgm158._currentMinFlightAltUnity = 3000f * FeetToUnity;
        rgm158._seaSkimmingAltUnity = 20f * FeetToUnity;
        int maskRgm158 = (int)compatMethod.Invoke(null, new object[] { rgm158, null, true, true });
        Check(maskRgm158 == 2 && Math.Abs(rgm158._maxLoftAltUnity - 20f * FeetToUnity) < 1e-5f,
            "RSA runtime compat lowers unmodified usn_rgm_158c unused 3000 ft loft alt to 20 ft");

        // 4. Stock / open-loop weapons (TASM, TLAM-C, Harpoon 84D/84L) are NEVER altered!
        foreach (string openId in new[] { "usn_rgm-109b", "usn_rgm-109c", "usn_rgm-84d", "usn_agm-84d", "usn_rgm_84l" })
        {
            var openAp = MakeMockAp(1.0f, 15f, 0f, 8f, 0f, 20f);
            openAp._ammunitionFileName = openId;
            openAp._guidanceType = AmmunitionParameters.GuidanceType.ActiveRadarHoming;
            openAp._midCourseCorrection = AmmunitionParameters.MidCourseCorrection.None;
            int maskOpen = (int)compatMethod.Invoke(null, new object[] { openAp, null, true, true });
            Check(maskOpen == 0 && openAp._midCourseCorrection.IsNone,
                "RSA runtime compat leaves open-loop weapon untouched: " + openId);
        }
    }

    private static void CheckTomahawkCatalog(Assembly plugin, string stockAmmoDir, string rsaAmmoDir)
    {
        Type catalog = plugin.GetType("MissileRoutePlanner.TomahawkCatalog", true);
        MethodInfo isTlam = catalog.GetMethod("IsTomahawkAmmoId", Members);
        Func<string, bool> match = id => (bool)isTlam.Invoke(null, new object[] { id });

        int stockMatched = 0;
        if (Directory.Exists(stockAmmoDir))
        {
            foreach (string file in Directory.GetFiles(stockAmmoDir, "*109*.ini"))
            {
                string id = System.IO.Path.GetFileNameWithoutExtension(file);
                Check(match(id), "stock Tomahawk recognized: " + id);
                stockMatched++;
            }
        }
        Check(stockMatched >= 4, "all stock RGM/UGM-109 files matched (" + stockMatched + ")");

        int rsaMatched = 0;
        if (Directory.Exists(rsaAmmoDir))
        {
            foreach (string file in Directory.GetFiles(rsaAmmoDir, "*109*.ini"))
            {
                string id = System.IO.Path.GetFileNameWithoutExtension(file);
                if (id.IndexOf("agm", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    Check(!match(id), "air-launched variant excluded in Phase 1: " + id);
                }
                else
                {
                    Check(match(id), "RSA Tomahawk recognized: " + id);
                    rsaMatched++;
                }
            }
        }
        Check(rsaMatched >= 9, "all RSA ship/sub Tomahawks matched (" + rsaMatched + ")");

        foreach (string nonTlam in new[] { "usn_rim_66m", "usn_rim_162a", "usn_rim_174c", "usn_rgm_84a", "usn_rim_116c", "", "   " })
        {
            Check(!match(nonTlam), "non-Tomahawk rejected: " + (nonTlam.Length == 0 ? "<empty>" : nonTlam));
        }

        // Expanded strike catalog checks (RGM-158C LRASM, RGM-184A NSM, AGM-158C LRASM, AGM-84K SLAM-ER,
        // and realistic Harpoon Block 1C 84D / Block II 84L / Block II+ 84N).
        MethodInfo matchStrike = catalog.GetMethod("IsSupportedStrikeAmmoId", Members);
        MethodInfo maxWpsMethod = catalog.GetMethod("GetMaxWaypointsForAmmo", Members);
        MethodInfo throttleMethod = catalog.GetMethod("SupportsMidCourseThrottle", Members);
        Func<string, bool, bool> strikeOk = (id, isAir) => (bool)matchStrike.Invoke(null, new object[] { id, isAir });
        Func<string, int> maxWps = id => (int)maxWpsMethod.Invoke(null, new object[] { id });
        Func<string, bool> canThrottle = id => (bool)throttleMethod.Invoke(null, new object[] { id });

        Check(strikeOk("usn_rgm_158c", false) && strikeOk("usn_rgm_184a", false) &&
              strikeOk("usn_agm_158c", true) && strikeOk("usn_agm_84k", true),
            "expanded strike catalog accepts RGM-158C, RGM-184A on ships and AGM-158C, AGM-84K on aircraft");

        // Realistic Harpoon tiering: 84A/B/C rejected; 84D (Block 1C, 3 WP, fixed-cruise), 84L (Block II, 12 WP, fixed-cruise), 84N (Block II+, 12 WP, datalink) accepted.
        Check(strikeOk("usn_rgm-84d", false) && strikeOk("usn_rgm_84d", false) && strikeOk("usn_ugm_84d", false) &&
              strikeOk("usn_agm-84d", true) && strikeOk("usn_agm_84d", true) &&
              strikeOk("usn_rgm_84l", false) && strikeOk("usn_agm_84n", true),
            "realistic Harpoon catalog accepts Block 1C (84D), Block II (84L), and Block II+ (84N) on matching domains");
        Check(!strikeOk("usn_rgm-84a", false) && !strikeOk("usn_rgm-84c", false) &&
              !strikeOk("usn_agm-84a", true) && !strikeOk("usn_agm-84c", true) &&
              !strikeOk("usn_ugm-84a", false) && !strikeOk("usn_ugm-84b", false) && !strikeOk("usn_ugm-84c", false) &&
              !strikeOk("usn_mk-84", true) && !strikeOk("usn_agm_109b", true) &&
              !strikeOk("usn_agm_158c", false) && !strikeOk("usn_rgm_158c", true) &&
              !strikeOk("usn_agm_84d", false) && !strikeOk("usn_rgm_84d", true) &&
              !strikeOk("usn_rgm_84l", true) && !strikeOk("usn_agm_84n", false),
            "strike catalog rejects straight-line Harpoon 84A/B/C, Mk-84 bombs, air Tomahawk, and cross-domain mismatches");
        Check(maxWps("usn_rgm_84d") == 3 && maxWps("usn_agm_84d") == 3 && maxWps("usn_ugm_84d") == 3 &&
              maxWps("usn_rgm_84l") == 12 && maxWps("usn_agm_84n") == 12 && maxWps("usn_rgm_109e") == 12 && maxWps("usn_agm_158c") == 12,
            "waypoint caps enforce 3 WPs on Harpoon Block 1C (84D) and 12 WPs on Block II/II+, TLAM, LRASM");
        Check(!canThrottle("usn_rgm_84d") && !canThrottle("usn_agm_84d") && !canThrottle("usn_rgm_84l") &&
              canThrottle("usn_agm_84n") && canThrottle("usn_rgm_109e") && canThrottle("usn_agm_158c") && canThrottle("usn_rgm_184a"),
            "fixed-cruise turbojet Harpoon 84D/84L disable mid-course throttling while 84N/TLAM/LRASM/NSM allow it");

        if (Directory.Exists(rsaAmmoDir))
        {
            string[] expectedRsaExpanded =
            {
                "usn_rgm_158c", "usn_rgm_184a", "usn_agm_158c", "usn_agm_84k",
                "usn_rgm_84d", "usn_ugm_84d", "usn_agm_84d", "usn_rgm_84l", "usn_agm_84n"
            };
            int foundExpanded = 0;
            foreach (string id in expectedRsaExpanded)
            {
                if (File.Exists(System.IO.Path.Combine(rsaAmmoDir, id + ".ini")))
                {
                    bool isAir = id.StartsWith("usn_agm", StringComparison.OrdinalIgnoreCase);
                    Check(strikeOk(id, isAir), "installed RSA strike missile matched: " + id);
                    foundExpanded++;
                }
            }
            Check(foundExpanded == 9, "all 9 installed RSA LRASM/NSM/SLAM-ER/Harpoon(84D/L/N) INIs verified (" + foundExpanded + ")");
        }

        MethodInfo fmt = catalog.GetMethod("FormatDisplayName", Members);
        var missingAp = MakeMockAp(1f, 30f, 0f, 6f, 0f, 20f);
        missingAp._nativeDisplayedName = "MISSING TEXT";
        missingAp._natoDisplayedName = "MISSING TEXT";
        string formatted = (string)fmt.Invoke(null, new object[] { missingAp, "usn_rgm_109e" });
        Check(formatted == "USN RGM 109E", "FormatDisplayName rejects MISSING TEXT and falls back cleanly");
        missingAp._nativeDisplayedName = "RGM-109M";
        missingAp._natoDisplayedName = "RGM-109M";
        Check((string)fmt.Invoke(null, new object[] { missingAp, "usn_rgm_109e" }) == "RGM-109M",
            "FormatDisplayName preserves valid ammo display name");
    }

    private static void CheckCodecRoundTrip(Assembly plugin)
    {
        Type codec = plugin.GetType("MissileRoutePlanner.RouteCodec", true);
        var pts = new List<GeoPosition>
        {
            new GeoPosition(34.123456789, -118.654321987, 0.0),
            new GeoPosition(-12.5, 145.75, 0.0),
            new GeoPosition(0.0, 179.999123, 0.0)
        };
        string encoded = (string)Call(codec, null, "EncodeWaypoints", pts);
        var decoded = (List<GeoPosition>)Call(codec, null, "DecodeWaypoints", encoded);
        Check(decoded.Count == 3 &&
              Near(decoded[0], pts[0], 1e-9) &&
              Near(decoded[1], pts[1], 1e-9) &&
              Near(decoded[2], pts[2], 1e-9),
              "RouteCodec encodes and decodes coordinates losslessly");

        var bad = (List<GeoPosition>)Call(codec, null, "DecodeWaypoints", "bad;NaN,1;12.5,34.5;oops");
        Check(bad.Count == 1 && Near(bad[0], new GeoPosition(12.5, 34.5, 0.0), 1e-9),
            "RouteCodec ignores malformed segments cleanly");

        var anchorGeo = new GeoPosition(29.87654321, 44.12345678, 0.0);
        string encSingle = (string)Call(codec, null, "EncodeSingleGeo", anchorGeo);
        object[] decArgs = new object[] { encSingle, GeoPosition.zero };
        bool decOk = (bool)codec.GetMethod("TryDecodeSingleGeo", Members).Invoke(null, decArgs);
        Check(decOk && Near((GeoPosition)decArgs[1], anchorGeo, 1e-9),
            "RouteCodec encodes and decodes single anchor GeoPosition losslessly");
    }

    private static void CheckDraftUndoAndLimits(Assembly plugin)
    {
        Type draftType = plugin.GetType("MissileRoutePlanner.RouteDraft", true);
        object draft = Activator.CreateInstance(draftType, true);
        var waypoints = (List<GeoPosition>)draftType.GetField("Waypoints", Members).GetValue(draft);

        for (int i = 0; i < 12; i++)
            Check((bool)Call(draftType, draft, "AddWaypoint", new GeoPosition(30 + i * 0.1, 15 + i * 0.1, 0)),
                "add waypoint " + (i + 1) + " succeeds");
        Check(!(bool)Call(draftType, draft, "AddWaypoint", new GeoPosition(35, 20, 0)),
            "13th waypoint is rejected at MaxWaypoints=12");

        var moved = new GeoPosition(31.5, 16.5, 0);
        Check((bool)Call(draftType, draft, "MoveWaypoint", 2, moved), "move waypoint succeeds");
        Check(Near(waypoints[2], moved), "moved waypoint stored new position");
        Check((bool)Call(draftType, draft, "RemoveWaypoint", 2), "remove waypoint succeeds");
        Check(waypoints.Count == 11, "waypoint removed");
        Check((bool)Call(draftType, draft, "Undo"), "undo restores removed waypoint");
        Check(waypoints.Count == 12 && Near(waypoints[2], moved), "undo restores exact moved coordinates");
        Call(draftType, draft, "SetGeoTarget", new GeoPosition(36.0, 21.0, 0));
        Check((bool)draftType.GetField("HasTarget", Members).GetValue(draft), "SetGeoTarget sets target");
        Check((bool)Call(draftType, draft, "Clear"), "Clear resets waypoints and target");
        Check(waypoints.Count == 0 && !(bool)draftType.GetField("HasTarget", Members).GetValue(draft), "Clear emptied draft");
        Check((bool)Call(draftType, draft, "Undo"), "Undo restores cleared route and target");
        Check(waypoints.Count == 12 && (bool)draftType.GetField("HasTarget", Members).GetValue(draft), "Undo restored full pre-clear draft");
        Check((bool)Call(draftType, draft, "RemoveWaypoint", 11), "remove last waypoint to test InsertWaypoint");
        var inserted = new GeoPosition(30.15, 15.15, 0);
        Check((bool)Call(draftType, draft, "InsertWaypoint", 1, inserted), "InsertWaypoint inserts into middle of route");
        Check(waypoints.Count == 12 && Near(waypoints[1], inserted), "inserted waypoint placed at index 1");
        Check((bool)Call(draftType, draft, "Undo"), "Undo reverts InsertWaypoint");
        Check(waypoints.Count == 11, "waypoint count restored after InsertWaypoint undo");
    }

    private static void CheckProjectionsAndPicking(Assembly plugin)
    {
        Type artworkType = plugin.GetType("MissileRoutePlanner.PlannerArtwork", true);
        MethodInfo pick = artworkType.GetMethod("PickWaypoint", Members);
        Delegate projectDel = Delegate.CreateDelegate(
            pick.GetParameters()[2].ParameterType,
            typeof(RoutePlannerChecks).GetMethod("Project", Members));

        var pts = new List<GeoPosition>
        {
            new GeoPosition(30.0, 15.0, 0),
            new GeoPosition(31.2, 16.8, 0)
        };

        foreach (MapProjection map in new MapProjection[] { new EquirectangularProjection(), new OrthographicProjection() })
        {
            projection = map;
            projection.Center = new Location(30.5, 15.5);
            viewport = new ViewTransform();
            Point center;
            Check(map.TryLocationToMap(30.5, 15.5, out center), map.GetType().Name + " center projects");
            for (int zoom = 1; zoom <= 3; zoom++)
            {
                viewport.SetTransform(center, new Point(250, 220), 0.0007 * zoom, 0);
                Point px;
                Check(Project(pts[1], out px), map.GetType().Name + " zoom " + zoom + " projects waypoint");
                int idx = (int)pick.Invoke(null, new object[] { pts, new Point(px.X + 4, px.Y - 3), projectDel });
                Check(idx == 1, map.GetType().Name + " zoom " + zoom + " picks waypoint within 12px hit radius");
            }
        }
    }

    private static AmmunitionParameters MakeMockAp(
        float initialPhase, float maxTurnRateDeg, float maxTurnG,
        float terminalDistNm, float finalFlightDistNm, float seekerPassiveNm)
    {
        var ap = (AmmunitionParameters)RuntimeHelpers.GetUninitializedObject(typeof(AmmunitionParameters));
        const float NmiToUnity = 27.55947132f;
        ap._initialFlightPhaseDuration = initialPhase;
        ap._maxTurnRateDegrees = maxTurnRateDeg;
        ap._maxTurnG = maxTurnG;
        ap._terminalApproachDistMiles = terminalDistNm;
        ap._terminalApproachDist = terminalDistNm * NmiToUnity;
        ap._finalFlightPhaseDistToTarget = finalFlightDistNm;
        ap._finalFlightPhaseDistToTargetUnity = finalFlightDistNm * NmiToUnity;
        ap._seekerPassiveRange = seekerPassiveNm * NmiToUnity;
        ap._seekerActiveRange = 0f;
        return ap;
    }

    private const double RefLat = 30.0;
    private const double RefLon = 15.0;
    private const double NmiToUnityD = 27.55947132;

    private static Vector3 OfflineGeoToUnity(GeoPosition g)
    {
        double cosLat = Math.Cos(RefLat * Math.PI / 180.0);
        double xNm = (g.Longitude - RefLon) * 60.0 * cosLat;
        double zNm = (g.Latitude - RefLat) * 60.0;
        return new Vector3((float)(xNm * NmiToUnityD), (float)g._height, (float)(zNm * NmiToUnityD));
    }

    private static GeoPosition OfflineUnityToGeo(Vector3 p)
    {
        double cosLat = Math.Cos(RefLat * Math.PI / 180.0);
        double lat = RefLat + (p.z / NmiToUnityD) / 60.0;
        double lon = RefLon + (p.x / NmiToUnityD) / (60.0 * cosLat);
        return new GeoPosition(lat, lon, p.y);
    }

    private static void CheckClosedLoopMultiLegFlight(Assembly plugin)
    {
        Func<GeoPosition, Vector3> toUnity = OfflineGeoToUnity;

        Type routeMath = plugin.GetType("MissileRoutePlanner.RouteMath", true);
        Type activeRouteType = plugin.GetType("MissileRoutePlanner.ActiveMissileRoute", true);
        Type patchesType = plugin.GetType("MissileRoutePlanner.RouteGuidancePatches", true);
        MethodInfo stepCore = patchesType.GetMethod("StepRouteCore", Members);
        MethodInfo safeFloorMethod = routeMath.GetMethod("ComputeSafeCruiseFloorUnity", Members);

        // Scenario F: Safe cruise floor exceeds MST Block Va thresholds (30 nm final + 6 nm margin = 36 nm).
        AmmunitionParameters mstAp = MakeMockAp(0.5f, 30f, 0f, 6f, 30f, 20f);
        float mstFloor = (float)safeFloorMethod.Invoke(null, new object[] { mstAp });
        Check(mstFloor >= 36f * 27.55f, "MST Block Va safe cruise floor (" + (mstFloor / 27.559f).ToString("0.0") + " nm) exceeds 30nm final phase + margin");

        // Scenario A: Multi-leg 90-deg + 135-deg dogleg closed-loop simulation at 500 kt, 30 deg/s.
        RunKinematicSimulation(
            "RSA MST 500kt 30deg/s 3-WP dogleg",
            activeRouteType,
            stepCore,
            toUnity,
            mstAp,
            500f,
            new GeoPosition(30.0, 15.0, 0),
            new List<GeoPosition>
            {
                new GeoPosition(30.35, 15.00, 0), // North ~21 nm
                new GeoPosition(30.35, 15.45, 0), // East ~23 nm (90 deg right)
                new GeoPosition(30.05, 15.15, 0)  // SW ~24 nm (135 deg sharp turn)
            },
            new GeoPosition(30.00, 15.60, 0),
            mstFloor);

        // Scenario B: Slower-turning stock TASM (470 kt, 10 deg/s) with 90-deg dogleg.
        AmmunitionParameters tasmAp = MakeMockAp(3.0f, 10f, 0f, 14f, 0f, 50f);
        float tasmFloor = (float)safeFloorMethod.Invoke(null, new object[] { tasmAp });
        Check(tasmFloor >= 56f * 27.55f, "Stock TASM safe cruise floor (" + (tasmFloor / 27.559f).ToString("0.0") + " nm) exceeds 50nm seeker range");
        RunKinematicSimulation(
            "Stock TASM 470kt 10deg/s 2-WP dogleg",
            activeRouteType,
            stepCore,
            toUnity,
            tasmAp,
            470f,
            new GeoPosition(30.0, 15.0, 0),
            new List<GeoPosition>
            {
                new GeoPosition(30.40, 15.00, 0),
                new GeoPosition(30.40, 15.50, 0)
            },
            new GeoPosition(30.10, 15.65, 0),
            tasmFloor);

        // Scenario C & D & E: Initial flight lock, duplicate waypoints, and overshoot half-plane recovery.
        var dupWps = new List<GeoPosition>
        {
            new GeoPosition(30.10, 15.00, 0),
            new GeoPosition(30.10, 15.00, 0),
            new GeoPosition(30.30, 15.20, 0)
        };
        GeoPosition launchGeo = new GeoPosition(30.00, 15.00, 0);
        GeoPosition finalGeo = new GeoPosition(30.40, 15.40, 0);
        object route = Activator.CreateInstance(activeRouteType, Members, null, new object[] { dupWps, launchGeo, 0 }, null);
        Vector3 nearWp0 = toUnity(dupWps[0]);
        float speedUnity = 500f * 0.0076554087f;

        // Age 0.2s <= 0.5s initial phase: must NOT advance even if right on WP0.
        stepCore.Invoke(null, new object[] { route, mstAp, nearWp0, Vector3.forward, dupWps[0], finalGeo, speedUnity, 0.2, toUnity });
        int idxAfterInitial = (int)activeRouteType.GetField("CurrentIndex", Members).GetValue(route);
        bool hasVirt = (bool)activeRouteType.GetField("HasCachedVirtualTarget", Members).GetValue(route);
        Check(idxAfterInitial == 0 && hasVirt, "initial flight phase computes virtual target without prematurely advancing WP0");

        // Age 2.0s > initial phase: stacked WP0 & WP1 both advance cleanly to WP2!
        stepCore.Invoke(null, new object[] { route, mstAp, nearWp0, Vector3.forward, dupWps[0], finalGeo, speedUnity, 2.0, toUnity });
        int idxAfterDup = (int)activeRouteType.GetField("CurrentIndex", Members).GetValue(route);
        Check(idxAfterDup == 2, "stacked duplicate waypoints skip cleanly to WP2");

        // Overshoot half-plane recovery: place missile 1.2 nm past WP2 perpendicular plane (offset 1.5 nm laterally), age 25s.
        Vector3 wp2Pos = toUnity(dupWps[2]);
        Vector3 segDir = (wp2Pos - toUnity(dupWps[1]));
        segDir.y = 0;
        segDir = segDir.normalized;
        Vector3 perp = new Vector3(-segDir.z, 0, segDir.x);
        Vector3 overshotPos = wp2Pos + segDir * (1.2f * 27.559f) + perp * (1.5f * 27.559f);
        bool completed = (bool)stepCore.Invoke(null, new object[]
        {
            route, mstAp, overshotPos, segDir, OfflineUnityToGeo(overshotPos), finalGeo, speedUnity, 25.0, toUnity
        });
        Check(completed && (bool)activeRouteType.GetField("Completed", Members).GetValue(route),
            "half-plane overshoot guard cleanly completes WP2 instead of orbiting");
    }

    private static Vector3 RotateFlatTowards(Vector3 current, Vector3 desired, float maxRad)
    {
        double a0 = Math.Atan2(current.x, current.z);
        double a1 = Math.Atan2(desired.x, desired.z);
        double diff = a1 - a0;
        while (diff > Math.PI) diff -= 2.0 * Math.PI;
        while (diff < -Math.PI) diff += 2.0 * Math.PI;
        double step = Math.Max(-maxRad, Math.Min(maxRad, diff));
        double a = a0 + step;
        return new Vector3((float)Math.Sin(a), 0f, (float)Math.Cos(a));
    }

    private static void RunKinematicSimulation(
        string label,
        Type activeRouteType,
        MethodInfo stepCore,
        Func<GeoPosition, Vector3> toUnity,
        AmmunitionParameters ap,
        float speedKnots,
        GeoPosition launchGeo,
        List<GeoPosition> waypoints,
        GeoPosition finalGeo,
        float expectedMinVirtualDist)
    {
        object route = Activator.CreateInstance(activeRouteType, Members, null, new object[] { waypoints, launchGeo, 0 }, null);
        FieldInfo idxField = activeRouteType.GetField("CurrentIndex", Members);
        FieldInfo completedField = activeRouteType.GetField("Completed", Members);
        FieldInfo virtField = activeRouteType.GetField("CachedVirtualTargetUnity", Members);

        Vector3 pos = toUnity(launchGeo);
        Vector3 fwd = new Vector3(0f, 0f, 1f); // start pointing North
        float speedUnity = speedKnots * 0.0076554087f;
        float dt = 0.25f;
        float maxTurnRadPerStep = ap._maxTurnRateDegrees * ((float)Math.PI / 180f) * dt;

        double[] minDistToWp = new double[waypoints.Count];
        for (int i = 0; i < waypoints.Count; i++) minDistToWp[i] = double.MaxValue;
        float minObservedVirtualDist = float.MaxValue;
        bool handedOff = false;
        double simTime = 0.0;

        for (int step = 0; step < 6000; step++)
        {
            simTime += dt;
            GeoPosition geo = OfflineUnityToGeo(pos);
            for (int i = 0; i < waypoints.Count; i++)
            {
                double dNm = GeoPosition.HaversineDistanceNmi(geo, waypoints[i]);
                if (dNm < minDistToWp[i]) minDistToWp[i] = dNm;
            }

            bool justCompleted = (bool)stepCore.Invoke(null, new object[]
            {
                route, ap, pos, fwd, geo, finalGeo, speedUnity, simTime, toUnity
            });
            if (justCompleted)
            {
                handedOff = true;
                break;
            }

            if (simTime > ap._initialFlightPhaseDuration)
            {
                Vector3 virt = (Vector3)virtField.GetValue(route);
                float virtDist = Vector3.Distance(new Vector3(pos.x, 0, pos.z), new Vector3(virt.x, 0, virt.z));
                if (virtDist < minObservedVirtualDist) minObservedVirtualDist = virtDist;

                Vector3 desired = new Vector3(virt.x - pos.x, 0, virt.z - pos.z).normalized;
                fwd = RotateFlatTowards(fwd, desired, maxTurnRadPerStep);
            }
            pos += fwd * (speedUnity * dt);
        }

        bool isDone = (bool)completedField.GetValue(route);
        int finalIdx = (int)idxField.GetValue(route);
        Check(handedOff && isDone && finalIdx == waypoints.Count,
            label + " completed all " + waypoints.Count + " waypoints and handed off to terminal");
        Check(minObservedVirtualDist >= expectedMinVirtualDist - 1.0f,
            label + " kept virtual target beyond safe cruise floor (" + (minObservedVirtualDist / 27.559f).ToString("0.0") + " nm)");
        for (int i = 0; i < waypoints.Count; i++)
        {
            Check(minDistToWp[i] < 2.5,
                label + " passed within " + minDistToWp[i].ToString("0.00") + " nm of WP" + (i + 1));
        }

        // Verify post-handoff leg reaches final target cleanly.
        Vector3 finalUnity = toUnity(finalGeo);
        bool reachedFinal = false;
        for (int step = 0; step < 3000; step++)
        {
            Vector3 toFinal = new Vector3(finalUnity.x - pos.x, 0, finalUnity.z - pos.z);
            if (toFinal.magnitude < 0.5f * 27.559f) { reachedFinal = true; break; }
            fwd = RotateFlatTowards(fwd, toFinal.normalized, maxTurnRadPerStep);
            pos += fwd * (speedUnity * dt);
        }
        Check(reachedFinal, label + " terminal leg converged onto final target after handoff");
    }

    private static void CheckMultiAxisTotSimulation(Assembly plugin)
    {
        Type math = plugin.GetType("MissileRoutePlanner.RouteMath", true);
        Type multi = plugin.GetType("MissileRoutePlanner.MultiAxisPlanner", true);
        Type ammoType = plugin.GetType("MissileRoutePlanner.AmmoOption", true);
        Type launcherType = plugin.GetType("MissileRoutePlanner.LauncherInfo", true);
        Type orderType = plugin.GetType("MissileRoutePlanner.BatchLaunchOrder", true);
        Type routeType = plugin.GetType("MissileRoutePlanner.ActiveMissileRoute", true);
        Type patchesType = plugin.GetType("MissileRoutePlanner.RouteGuidancePatches", true);
        Type schedType = plugin.GetType("MissileRoutePlanner.TotScheduler", true);
        Type pendingType = plugin.GetType("MissileRoutePlanner.PendingTotLaunch", true);

        MethodInfo offsetGeo = math.GetMethod("OffsetGeo", Members);
        MethodInfo bearingDeg = math.GetMethod("BearingDeg", Members);
        MethodInfo haversine = math.GetMethod("SafeHaversineNmi", Members);
        MethodInfo totSpeed = math.GetMethod("ComputeTotCruiseSpeedKnots", Members);
        MethodInfo genBranches = multi.GetMethods(Members).First(m => m.Name == "GenerateAxisBranches" && m.GetParameters().Length == 4);
        MethodInfo genBranchesSector = multi.GetMethods(Members).First(m => m.Name == "GenerateAxisBranches" && m.GetParameters().Length == 6);
        MethodInfo clampArc = multi.GetMethod("ClampSectorArcDeg", Members);
        MethodInfo normSigned = multi.GetMethod("NormalizeSignedDeg", Members);
        MethodInfo buildPlan = multi.GetMethods(Members).First(m => m.Name == "BuildLaunchPlan" && m.GetParameters().Length == 6);
        MethodInfo stepCore = patchesType.GetMethod("StepRouteCore", Members);

        // 1. Geodesic accuracy checks at low and high latitudes.
        var pLow = new GeoPosition(12.8, 44.8, 0);
        var pLowOff = (GeoPosition)offsetGeo.Invoke(null, new object[] { pLow, 135.0, 20.0 });
        double dLow = (double)haversine.Invoke(null, new object[] { pLow, pLowOff });
        double bLow = (double)bearingDeg.Invoke(null, new object[] { pLow, pLowOff });
        Check(Math.Abs(dLow - 20.0) < 0.05 && Math.Abs(bLow - 135.0) < 0.15,
            "spherical geodesic OffsetGeo/BearingDeg accurate at 12.8N (d=" + dLow.ToString("0.00") + " nm, brg=" + bLow.ToString("0.0") + ")");

        var pHigh = new GeoPosition(60.0, 5.0, 0);
        var pHighOff = (GeoPosition)offsetGeo.Invoke(null, new object[] { pHigh, 285.0, 35.0 });
        double dHigh = (double)haversine.Invoke(null, new object[] { pHigh, pHighOff });
        double bHigh = (double)bearingDeg.Invoke(null, new object[] { pHigh, pHighOff });
        Check(Math.Abs(dHigh - 35.0) < 0.05 && Math.Abs(bHigh - 285.0) < 0.25,
            "spherical geodesic OffsetGeo/BearingDeg accurate at 60.0N (d=" + dHigh.ToString("0.00") + " nm, brg=" + bHigh.ToString("0.0") + ")");

        // 2. 4-Axis branch generation geometry: 90-degree surround and outer flanking clearance (never overflies target).
        var entry = new GeoPosition(11.6, 44.8, 0);
        var target = new GeoPosition(12.85, 44.8, 0); // 75 nm North
        var branches4 = (List<List<GeoPosition>>)genBranches.Invoke(null, new object[] { entry, target, 4, 20.0 });
        Check(branches4.Count == 4 && branches4[0].Count == 2 && branches4[1].Count == 1 &&
              branches4[2].Count == 1 && branches4[3].Count == 2,
            "4-Axis generates 4 branches with outer flanking WPs on both rear axes");

        var ipBearings = new List<double>();
        bool allClear = true;
        for (int a = 0; a < 4; a++)
        {
            List<GeoPosition> br = branches4[a];
            GeoPosition ip = br[br.Count - 1];
            double ipDist = (double)haversine.Invoke(null, new object[] { target, ip });
            if (Math.Abs(ipDist - 20.0) > 0.2) allClear = false;
            ipBearings.Add((double)bearingDeg.Invoke(null, new object[] { target, ip }));
            if (br.Count == 2)
            {
                double flankDist = (double)haversine.Invoke(null, new object[] { target, br[0] });
                if (flankDist < 26.0) allClear = false;
            }
        }
        ipBearings.Sort();
        double minSep = 360.0;
        for (int i = 0; i < 4; i++)
        {
            double sep = i < 3 ? (ipBearings[i + 1] - ipBearings[i]) : (ipBearings[0] + 360.0 - ipBearings[3]);
            if (sep < minSep) minSep = sep;
        }
        Check(allClear && minSep > 88.0 && minSep < 92.0,
            "4-Axis IPs form exact 90-deg 360-surround with standoff flanking clearance (minSep=" + minSep.ToString("0.0") + " deg)");

        // 2b. Verify 5 / 10 / 15 / 20 / 30 nm IP radii all produce distinct exact rings even when entryPoint is close (15 nm).
        var closeEntry = (GeoPosition)offsetGeo.Invoke(null, new object[] { target, 180.0, 15.0 });
        double[] radii = new double[] { 5.0, 10.0, 15.0, 20.0, 30.0 };
        bool allRadiiExact = true;
        double prevMeasured = 0.0;
        for (int ri = 0; ri < radii.Length; ri++)
        {
            double r = radii[ri];
            var brs = (List<List<GeoPosition>>)genBranches.Invoke(null, new object[] { closeEntry, target, 8, r });
            if (brs.Count != 8) { allRadiiExact = false; break; }
            double minIp = double.MaxValue;
            double maxIp = 0.0;
            for (int a = 0; a < 8; a++)
            {
                List<GeoPosition> br = brs[a];
                double dIp = (double)haversine.Invoke(null, new object[] { target, br[br.Count - 1] });
                if (dIp < minIp) minIp = dIp;
                if (dIp > maxIp) maxIp = dIp;
                if (br.Count == 2)
                {
                    double dFlank = (double)haversine.Invoke(null, new object[] { target, br[0] });
                    if (dFlank < r + 2.4) allRadiiExact = false;
                }
            }
            if (Math.Abs(minIp - r) > 0.25 || Math.Abs(maxIp - r) > 0.25 || minIp <= prevMeasured) allRadiiExact = false;
            prevMeasured = maxIp;
        }
        Check(allRadiiExact,
            "IP ring 5/10/15/20/30 nm produces exact distinct 8-axis rings even when last WP is 15 nm from target");

        // 2c. Configurable sector arc (10..360 deg) and direction rotation (-180..+180 deg) checks!
        double cLow = (double)clampArc.Invoke(null, new object[] { 5.0 });
        double cHigh = (double)clampArc.Invoke(null, new object[] { 400.0 });
        double nWrap1 = (double)normSigned.Invoke(null, new object[] { 195.0 });
        double nWrap2 = (double)normSigned.Invoke(null, new object[] { -180.0 });
        Check(Math.Abs(cLow - 10.0) < 0.01 && Math.Abs(cHigh - 360.0) < 0.01 &&
              Math.Abs(nWrap1 - (-165.0)) < 0.01 && Math.Abs(nWrap2 - 180.0) < 0.01,
            "ClampSectorArcDeg (10..360) and NormalizeSignedDeg (-180..+180] handle bounds cleanly");

        // Narrow 10-deg 8-axis corridor centered on South approach (180 deg): 175..185 deg, ZERO flank WPs!
        var br10 = (List<List<GeoPosition>>)genBranchesSector.Invoke(null, new object[] { entry, target, 8, 20.0, 10.0, 0.0 });
        double b10First = (double)bearingDeg.Invoke(null, new object[] { target, br10[0][br10[0].Count - 1] });
        double b10Last = (double)bearingDeg.Invoke(null, new object[] { target, br10[7][br10[7].Count - 1] });
        bool br10Direct = br10.Count == 8 && br10.All(b => b.Count == 1);
        Check(br10Direct && Math.Abs(b10First - 175.0) < 0.3 && Math.Abs(b10Last - 185.0) < 0.3,
            "10-deg 8-axis narrow sector spans exact 175..185 deg with zero unnecessary flank WPs (" +
            b10First.ToString("0.0") + ".." + b10Last.ToString("0.0") + " deg)");

        // 120-deg coastal 8-axis fan centered on South (180 deg): 120..240 deg, ZERO rear flank WPs!
        var br120 = (List<List<GeoPosition>>)genBranchesSector.Invoke(null, new object[] { entry, target, 8, 20.0, 120.0, 0.0 });
        double b120First = (double)bearingDeg.Invoke(null, new object[] { target, br120[0][br120[0].Count - 1] });
        double b120Last = (double)bearingDeg.Invoke(null, new object[] { target, br120[7][br120[7].Count - 1] });
        Check(br120.Count == 8 && br120.All(b => b.Count == 1) &&
              Math.Abs(b120First - 120.0) < 0.3 && Math.Abs(b120Last - 240.0) < 0.3,
            "120-deg 8-axis coastal fan spans exact 120..240 deg with direct IP legs");

        // 180-deg half-circle 4-axis fan: -90, -30, +30, +90 (outer +/-90 get flanks, inner +/-30 direct).
        var br180 = (List<List<GeoPosition>>)genBranchesSector.Invoke(null, new object[] { entry, target, 4, 20.0, 180.0, 0.0 });
        double b180First = (double)bearingDeg.Invoke(null, new object[] { target, br180[0][br180[0].Count - 1] });
        double b180Last = (double)bearingDeg.Invoke(null, new object[] { target, br180[3][br180[3].Count - 1] });
        Check(br180.Count == 4 && br180[0].Count == 2 && br180[1].Count == 1 && br180[2].Count == 1 && br180[3].Count == 2 &&
              Math.Abs(b180First - 90.0) < 0.3 && Math.Abs(b180Last - 270.0) < 0.3,
            "180-deg 4-axis half-circle places outer flanks at +/-90 deg and direct legs at +/-30 deg");

        // Rotated +90 deg 90-deg flank sector (incoming South 180 -> sector centered West 270, spanning 225..315 deg)!
        var brRot90 = (List<List<GeoPosition>>)genBranchesSector.Invoke(null, new object[] { entry, target, 4, 20.0, 90.0, 90.0 });
        double bRot0 = (double)bearingDeg.Invoke(null, new object[] { target, brRot90[0][brRot90[0].Count - 1] });
        double bRot3 = (double)bearingDeg.Invoke(null, new object[] { target, brRot90[3][brRot90[3].Count - 1] });
        Check(brRot90.Count == 4 && brRot90[0].Count == 1 && brRot90[1].Count == 1 && brRot90[2].Count == 2 && brRot90[3].Count == 2 &&
              Math.Abs(bRot0 - 225.0) < 0.4 && Math.Abs(bRot3 - 315.0) < 0.4,
            "90-deg sector rotated +90 deg shifts fan to West (225..315 deg) with flanks on rear-side legs");

        // Rear rotated +180 deg 60-deg sector (incoming South 180 -> attacks from North 330..30 deg, ALL 4 axes get standoff flanks)!
        var brRear = (List<List<GeoPosition>>)genBranchesSector.Invoke(null, new object[] { entry, target, 4, 20.0, 60.0, 180.0 });
        double bRear0 = (double)bearingDeg.Invoke(null, new object[] { target, brRear[0][brRear[0].Count - 1] });
        double bRear3 = (double)bearingDeg.Invoke(null, new object[] { target, brRear[3][brRear[3].Count - 1] });
        Check(brRear.Count == 4 && brRear.All(b => b.Count == 2) &&
              Math.Abs(bRear0 - 330.0) < 0.4 && Math.Abs(bRear3 - 30.0) < 0.4,
            "60-deg sector rotated +180 deg attacks cleanly from North (330..30 deg) with full rear standoff flanks");

        // 2d. Moving-ship velocity extraction, iterative intercept lead solver, and mid-course dynamic IP refresh!
        MethodInfo extractVel = math.GetMethod("ExtractVelocityKnotsAndCourse", Members);
        float ktsToUnity = (float)math.GetField("KnotsToUnityPerSec", Members).GetValue(null);
        object[] vArgs = new object[] { new Vector3(25.0f * ktsToUnity, 0f, 0f), 0.0, 0.0 };
        bool velOk = (bool)extractVel.Invoke(null, vArgs);
        Check(velOk && Math.Abs((double)vArgs[1] - 25.0) < 0.05 && Math.Abs((double)vArgs[2] - 90.0) < 0.2,
            "ExtractVelocityKnotsAndCourse decodes 25 kt East (090 deg) accurately");

        MethodInfo solveLead = multi.GetMethods(Members).First(m => m.Name == "SolveMovingTargetIntercept" && m.GetParameters().Length == 13);
        object lrasmAmmo = Activator.CreateInstance(ammoType, Members, null,
            new object[] { "usn_rgm_158c", "RGM-158C", 8, 564f, 20f, 580f, 19f, false, null }, null);
        Type ammoListT = typeof(List<>).MakeGenericType(ammoType);
        object lrasmList = Activator.CreateInstance(ammoListT);
        ammoListT.GetMethod("Add").Invoke(lrasmList, new object[] { lrasmAmmo });
        object lrasmShip = Activator.CreateInstance(launcherType, Members, null,
            new object[] { new object(), "DDG-125", null, false, entry, lrasmList }, null);
        Type ordListT = typeof(List<>).MakeGenericType(orderType);
        object lrasmOrders = Activator.CreateInstance(ordListT);
        ordListT.GetMethod("Add").Invoke(lrasmOrders, new object[]
        {
            Activator.CreateInstance(orderType, Members, null, new object[] { lrasmShip, lrasmAmmo, 4 }, null)
        });

        object[] leadArgs = new object[]
        {
            target, 25.0, 90.0, lrasmOrders, new List<GeoPosition>(), entry, 4, 20.0, 360.0, 0.0, true, 0.0, 0.0
        };
        var predGeo = (GeoPosition)solveLead.Invoke(null, leadArgs);
        double leadNmi = (double)leadArgs[11];
        double predSec = (double)leadArgs[12];
        double expectedLead = 25.0 * (predSec / 3600.0);
        double predBrg = (double)bearingDeg.Invoke(null, new object[] { target, predGeo });
        Check(leadNmi > 3.5 && Math.Abs(leadNmi - expectedLead) < 0.05 && Math.Abs(predBrg - 90.0) < 0.5,
            "SolveMovingTargetIntercept converges on 25kt East ship (lead=" + leadNmi.ToString("0.00") +
            " nm East over " + (predSec / 60.0).ToString("0.0") + " min)");

        // Dynamic mid-course terminal branch shift (trunk WPs 0..1 stay fixed, branch WPs 2..3 shift, active WP within 3 nm freezes, >25 nm caps!).
        Type dynRouteType = plugin.GetType("MissileRoutePlanner.ActiveMissileRoute", true);
        MethodInfo shiftCore = patchesType.GetMethod("ApplyDynamicBranchShiftCore", Members);
        var trunk0 = new GeoPosition(12.0, 44.8, 0);
        var trunk1 = new GeoPosition(12.4, 44.8, 0);
        var brFlank = (GeoPosition)offsetGeo.Invoke(null, new object[] { target, 90.0, 29.0 });
        var brIp = (GeoPosition)offsetGeo.Invoke(null, new object[] { target, 135.0, 20.0 });
        object dynRoute = Activator.CreateInstance(dynRouteType, Members, null, new object[]
        {
            new List<GeoPosition> { trunk0, trunk1, brFlank, brIp }, entry, 0, 1200.0, 2, true, target
        }, null);
        var dynWps = (List<GeoPosition>)dynRouteType.GetField("Waypoints", Members).GetValue(dynRoute);

        // Target moves 10 nm North-East (045 deg), missile still on trunk WP 0.
        var movedTarget = (GeoPosition)offsetGeo.Invoke(null, new object[] { target, 45.0, 10.0 });
        bool shifted1 = (bool)shiftCore.Invoke(null, new object[]
        {
            dynRoute, entry, movedTarget, Vector3.zero, 500f, 100.0
        });
        double trunk0Drift = (double)haversine.Invoke(null, new object[] { trunk0, dynWps[0] });
        double trunk1Drift = (double)haversine.Invoke(null, new object[] { trunk1, dynWps[1] });
        double flankShift = (double)haversine.Invoke(null, new object[] { brFlank, dynWps[2] });
        double ipShift = (double)haversine.Invoke(null, new object[] { brIp, dynWps[3] });
        Check(shifted1 && trunk0Drift < 0.001 && trunk1Drift < 0.001 &&
              Math.Abs(flankShift - 10.0) < 0.25 && Math.Abs(ipShift - 10.0) < 0.25,
            "dynamic mid-course IP shift keeps trunk WPs fixed while translating branch WPs by 10.0 nm");

        // Advance missile to WP #2 within 1.5 nm -> WP #2 freezes, unvisited WP #3 caps cleanly at 25 nm even if target jumps 80 nm!
        dynRouteType.GetField("CurrentIndex", Members).SetValue(dynRoute, 2);
        GeoPosition frozenWp2 = dynWps[2];
        GeoPosition nearWp2 = (GeoPosition)offsetGeo.Invoke(null, new object[] { frozenWp2, 180.0, 1.5 });
        GeoPosition farTarget = (GeoPosition)offsetGeo.Invoke(null, new object[] { target, 90.0, 80.0 });
        shiftCore.Invoke(null, new object[] { dynRoute, nearWp2, farTarget, Vector3.zero, 500f, 110.0 });
        double wp2Drift = (double)haversine.Invoke(null, new object[] { frozenWp2, dynWps[2] });
        double wp3TotalShift = (double)haversine.Invoke(null, new object[] { brIp, dynWps[3] });
        Check(wp2Drift < 0.001 && Math.Abs(wp3TotalShift - 25.0) < 0.35,
            "dynamic IP shift freezes active WP within 3 nm and caps extreme shifts at 25.0 nm");

        // 2e. Zero-Wait Air Dogleg Sync: two air groups at 220 nm vs 120 nm pickle simultaneously (Delay=0) and hit unified TOT!
        MethodInfo buildPlanSpacedAir = multi.GetMethods(Members).First(m => m.Name == "BuildLaunchPlan" && m.GetParameters().Length == 7);
        object airLrasm = Activator.CreateInstance(ammoType, Members, null,
            new object[] { "usn_agm_158c", "AGM-158C LRASM", 8, 564f, 20f, 580f, 19f, false, null }, null);
        object airLrasmList = Activator.CreateInstance(ammoListT);
        ammoListT.GetMethod("Add").Invoke(airLrasmList, new object[] { airLrasm });
        var b1Pos = (GeoPosition)offsetGeo.Invoke(null, new object[] { target, 145.0, 220.0 });
        var f18Pos = (GeoPosition)offsetGeo.Invoke(null, new object[] { target, 195.0, 120.0 });
        object b1Info = Activator.CreateInstance(launcherType, Members, null,
            new object[] { new object(), "B-1B #1", null, false, true, b1Pos, airLrasmList }, null);
        object f18Info = Activator.CreateInstance(launcherType, Members, null,
            new object[] { new object(), "F/A-18E #2", null, false, true, f18Pos, airLrasmList }, null);
        object airOrders = Activator.CreateInstance(ordListT);
        ordListT.GetMethod("Add").Invoke(airOrders, new object[] { Activator.CreateInstance(orderType, Members, null, new object[] { b1Info, airLrasm, 2 }, null) });
        ordListT.GetMethod("Add").Invoke(airOrders, new object[] { Activator.CreateInstance(orderType, Members, null, new object[] { f18Info, airLrasm, 2 }, null) });

        var airBranches = (List<List<GeoPosition>>)genBranches.Invoke(null, new object[] { f18Pos, target, 4, 20.0 });
        object airPlan = buildPlanSpacedAir.Invoke(null, new object[] { airOrders, new List<GeoPosition>(), airBranches, target, true, 4.0, 100.0 });
        var airItems = (System.Collections.IList)airPlan.GetType().GetField("Items", Members).GetValue(airPlan);
        double airMaxDelay = (double)airPlan.GetType().GetField("MaxDelaySeconds", Members).GetValue(airPlan);
        int airDoglegs = (int)airPlan.GetType().GetField("AirDoglegCount", Members).GetValue(airPlan);
        bool allInRangeAndImmediate = airItems.Count == 4 && airMaxDelay < 0.1 && airDoglegs >= 2;
        for (int i = 0; i < airItems.Count; i++)
        {
            double rn = (double)airItems[i].GetType().GetField("TotalRouteNmi", Members).GetValue(airItems[i]);
            if (rn > 564.0 * 0.965) allInRangeAndImmediate = false;
        }
        Check(allInRangeAndImmediate,
            "Air Dogleg Sync lets 220nm B-1B and 120nm F/A-18E pickle simultaneously (MaxDelay=" +
            airMaxDelay.ToString("0.0") + "s, doglegs=" + airDoglegs + ", all <=96% max range)");

        // Closed-loop 4-missile air dogleg flight simulation (580 kt, 40 deg/s turn rate, all launch at T=0 with pylon jitter)!
        AmmunitionParameters apLrasm = MakeMockAp(0.5f, 40f, 0f, 19f, 60f, 20f);
        double airCosRef = Math.Cos(target.Latitude * Math.PI / 180.0);
        Func<GeoPosition, Vector3> airToUnity = delegate(GeoPosition g)
        {
            return new Vector3(
                (float)((g.Longitude - target.Longitude) * 60.0 * airCosRef * 27.55947132),
                0f,
                (float)((g.Latitude - target.Latitude) * 60.0 * 27.55947132));
        };
        Func<Vector3, GeoPosition> airFromUnity = delegate(Vector3 u)
        {
            return new GeoPosition(
                target.Latitude + (u.z / 27.55947132) / 60.0,
                target.Longitude + (u.x / 27.55947132) / (60.0 * airCosRef),
                0.0);
        };
        var airArrivals = new List<double>();
        float airDt = 0.5f;
        float airTurnRad = 40f * (float)Math.PI / 180f * airDt;
        for (int i = 0; i < airItems.Count; i++)
        {
            object it = airItems[i];
            object lInfo = it.GetType().GetField("Launcher", Members).GetValue(it);
            var startGeo = (GeoPosition)launcherType.GetField("Position", Members).GetValue(lInfo);
            var wps = (List<GeoPosition>)it.GetType().GetField("FullWaypoints", Members).GetValue(it);
            double itemTot = (double)it.GetType().GetField("TotArrivalTime", Members).GetValue(it);
            double launchT = 100.0 + i * 1.0; // simultaneous pickle with 1s pylon release jitter
            object simRoute = Activator.CreateInstance(dynRouteType, Members, null, new object[] { wps, startGeo, 0, itemTot }, null);
            Vector3 pos = airToUnity(startGeo);
            Vector3 firstAim = airToUnity(wps[0]) - pos;
            firstAim.y = 0f;
            Vector3 fwd = firstAim.normalized;
            double simT = launchT;
            bool hit = false;
            for (int step = 0; step < 6000; step++)
            {
                simT += airDt;
                GeoPosition curGeo = airFromUnity(pos);
                bool completed = (bool)dynRouteType.GetField("Completed", Members).GetValue(simRoute);
                float spdKt = 580f;
                if (!completed)
                {
                    int curIdx = (int)dynRouteType.GetField("CurrentIndex", Members).GetValue(simRoute);
                    if (simT - launchT > 15.5)
                        spdKt = (float)totSpeed.Invoke(null, new object[] { curGeo, wps, curIdx, target, itemTot, simT, 580f });
                    stepCore.Invoke(null, new object[] { simRoute, apLrasm, pos, fwd, curGeo, target, spdKt * ktsToUnity, simT - launchT, airToUnity });
                    completed = (bool)dynRouteType.GetField("Completed", Members).GetValue(simRoute);
                }
                Vector3 aim = completed ? airToUnity(target) : (Vector3)dynRouteType.GetField("CachedVirtualTargetUnity", Members).GetValue(simRoute);
                Vector3 toAim = aim - pos; toAim.y = 0f;
                if (toAim.sqrMagnitude > 0.0001f)
                {
                    Vector3 desired = toAim.normalized;
                    float dot = Mathf.Clamp(Vector3.Dot(fwd, desired), -1f, 1f);
                    float ang = (float)Math.Acos(dot);
                    if (ang <= airTurnRad) fwd = desired;
                    else
                    {
                        float crossY = fwd.z * desired.x - fwd.x * desired.z;
                        float s = crossY >= 0f ? 1f : -1f;
                        float ca = (float)Math.Cos(airTurnRad), sa = (float)Math.Sin(airTurnRad) * s;
                        fwd = new Vector3(fwd.x * ca + fwd.z * sa, 0f, -fwd.x * sa + fwd.z * ca).normalized;
                    }
                }
                pos += fwd * (spdKt * ktsToUnity * airDt);
                if (completed && (pos - airToUnity(target)).magnitude < 10.0f) { hit = true; break; }
            }
            if (hit) airArrivals.Add(simT);
        }
        airArrivals.Sort();
        double airWindow = airArrivals.Count == 4 ? (airArrivals[3] - airArrivals[0]) : 999.0;
        double airMinGap = 999.0;
        for (int k = 1; k < airArrivals.Count; k++)
            if (airArrivals[k] - airArrivals[k - 1] < airMinGap) airMinGap = airArrivals[k] - airArrivals[k - 1];
        Check(airArrivals.Count == 4 && airWindow <= 18.0 && airMinGap >= 2.5,
            "Closed-loop Air Dogleg TOT: 220nm B-1B + 120nm F/A-18E pickle at T=0 and hit within " +
            airWindow.ToString("0.0") + "s window (min gap " + airMinGap.ToString("0.0") + "s)");

        // Range-cap guard: short-range SLAM-ER (150 nm) alongside far B-1B (220 nm) never exceeds 96% of 150 nm!
        object slamAmmo = Activator.CreateInstance(ammoType, Members, null,
            new object[] { "usn_agm_84k", "AGM-84K SLAM-ER", 4, 150f, 5f, 590f, 0.4f, false, null }, null);
        object slamList = Activator.CreateInstance(ammoListT);
        ammoListT.GetMethod("Add").Invoke(slamList, new object[] { slamAmmo });
        var closeF18Pos = (GeoPosition)offsetGeo.Invoke(null, new object[] { target, 195.0, 80.0 });
        object slamF18 = Activator.CreateInstance(launcherType, Members, null,
            new object[] { new object(), "F/A-18E SLAM", null, false, true, closeF18Pos, slamList }, null);
        object capOrders = Activator.CreateInstance(ordListT);
        ordListT.GetMethod("Add").Invoke(capOrders, new object[] { Activator.CreateInstance(orderType, Members, null, new object[] { b1Info, airLrasm, 1 }, null) });
        ordListT.GetMethod("Add").Invoke(capOrders, new object[] { Activator.CreateInstance(orderType, Members, null, new object[] { slamF18, slamAmmo, 1 }, null) });
        object capPlan = buildPlanSpacedAir.Invoke(null, new object[] { capOrders, new List<GeoPosition>(), new List<List<GeoPosition>>(), target, true, 4.0, 100.0 });
        var capItems = (System.Collections.IList)capPlan.GetType().GetField("Items", Members).GetValue(capPlan);
        double slamRoute = 0.0;
        double slamDelay = 0.0;
        for (int i = 0; i < capItems.Count; i++)
        {
            object am = capItems[i].GetType().GetField("Ammo", Members).GetValue(capItems[i]);
            string aid = (string)ammoType.GetField("AmmoId", Members).GetValue(am);
            if (aid == "usn_agm_84k")
            {
                slamRoute = (double)capItems[i].GetType().GetField("TotalRouteNmi", Members).GetValue(capItems[i]);
                slamDelay = (double)capItems[i].GetType().GetField("DelaySeconds", Members).GetValue(capItems[i]);
            }
        }
        Check(slamRoute > 120.0 && slamRoute <= 150.0 * 0.965 && slamDelay > 0.0,
            "Air Dogleg respects 96% fuel cap on 150nm SLAM-ER (route=" + slamRoute.ToString("0.0") +
            " nm, residual delay=" + slamDelay.ToString("0.0") + "s)");

        // 3. Multi-ship + single-ship axis assignment & TOT scheduling.
        object mstAmmo = Activator.CreateInstance(ammoType, Members, null,
            new object[] { "usn_rgm_109e", "RGM-109M", 32, 950f, 15f, 500f, 6f, false, null }, null);
        Type ammoListType = typeof(List<>).MakeGenericType(ammoType);
        object MakeSingleAmmoList()
        {
            object l = Activator.CreateInstance(ammoListType);
            ammoListType.GetMethod("Add").Invoke(l, new object[] { mstAmmo });
            return l;
        }

        var shipPositions = new GeoPosition[]
        {
            new GeoPosition(11.60, 44.65, 0),
            new GeoPosition(11.62, 44.75, 0),
            new GeoPosition(11.58, 44.85, 0),
            new GeoPosition(11.61, 44.95, 0)
        };
        Type orderListType = typeof(List<>).MakeGenericType(orderType);
        object orders4 = Activator.CreateInstance(orderListType);
        var shipKeys = new object[4];
        for (int i = 0; i < 4; i++)
        {
            shipKeys[i] = new object();
            object info = Activator.CreateInstance(launcherType, Members, null,
                new object[] { shipKeys[i], "DDG-" + (88 + i), null, false, shipPositions[i], MakeSingleAmmoList() }, null);
            object ord = Activator.CreateInstance(orderType, Members, null, new object[] { info, mstAmmo, 2 }, null);
            orderListType.GetMethod("Add").Invoke(orders4, new object[] { ord });
        }

        double simStart = 100.0;
        object plan4 = buildPlan.Invoke(null, new object[] { orders4, new List<GeoPosition>(), branches4, target, true, simStart });
        var items4 = (System.Collections.IList)plan4.GetType().GetField("Items", Members).GetValue(plan4);
        double maxDelay4 = (double)plan4.GetType().GetField("MaxDelaySeconds", Members).GetValue(plan4);
        double sharedTot = (double)plan4.GetType().GetField("SharedTotArrivalTime", Members).GetValue(plan4);
        Check(items4.Count == 4 && maxDelay4 > 120.0 && sharedTot > simStart + 600.0,
            "4 ships x 2 missiles on 4-Axis creates 4 staggered axis tasks (maxDelay=" + maxDelay4.ToString("0.0") + "s)");

        // Single ship firing 4 missiles on 4-Axis splits 1 missile onto each of the 4 axes.
        object orders1 = Activator.CreateInstance(orderListType);
        object soloInfo = Activator.CreateInstance(launcherType, Members, null,
            new object[] { shipKeys[0], "DDG-88", null, false, shipPositions[0], MakeSingleAmmoList() }, null);
        orderListType.GetMethod("Add").Invoke(orders1, new object[]
        {
            Activator.CreateInstance(orderType, Members, null, new object[] { soloInfo, mstAmmo, 4 }, null)
        });
        object planSolo = buildPlan.Invoke(null, new object[] { orders1, new List<GeoPosition>(), branches4, target, true, simStart });
        var itemsSolo = (System.Collections.IList)planSolo.GetType().GetField("Items", Members).GetValue(planSolo);
        Check(itemsSolo.Count == 4, "single ship firing 4 missiles on 4-Axis splits cleanly across all 4 axes");

        // 4. FULL 4-AXIS CLOSED-LOOP MULTI-MISSILE TOT FLIGHT SIMULATION!
        //    Includes >35 nm route difference AND deliberate VLS launch jitter (+2s, +6s, -2s, +8s).
        AmmunitionParameters apMst = MakeMockAp(0.5f, 30f, 0f, 6f, 30f, 20f);
        const float dt = 0.25f;
        const float maxTurnRad = 30f * (float)Math.PI / 180f * dt;
        GeoPosition refGeo = target;
        double cosRef = Math.Cos(refGeo.Latitude * Math.PI / 180.0);
        Func<GeoPosition, Vector3> toUnity = delegate(GeoPosition g)
        {
            double northNm = (g.Latitude - refGeo.Latitude) * 60.0;
            double eastNm = (g.Longitude - refGeo.Longitude) * 60.0 * cosRef;
            return new Vector3((float)(eastNm * 27.55947132), 0f, (float)(northNm * 27.55947132));
        };
        Func<Vector3, GeoPosition> toGeo = delegate(Vector3 v)
        {
            double northNm = v.z / 27.55947132;
            double eastNm = v.x / 27.55947132;
            return new GeoPosition(refGeo.Latitude + northNm / 60.0, refGeo.Longitude + eastNm / (60.0 * cosRef), 0);
        };

        schedType.GetMethod("CancelAll", Members).Invoke(null, null);
        double[] jitterSec = new double[] { 2.0, 6.0, -2.0, 8.0 };
        var simMissiles = new List<SimTotMissile>();

        for (int i = 0; i < 4; i++)
        {
            object item = items4[i];
            var lInfo = item.GetType().GetField("Launcher", Members).GetValue(item);
            var origin = (GeoPosition)launcherType.GetField("Position", Members).GetValue(lInfo);
            var wps = (List<GeoPosition>)item.GetType().GetField("FullWaypoints", Members).GetValue(item);
            double delay = (double)item.GetType().GetField("DelaySeconds", Members).GetValue(item);
            double tot = (double)item.GetType().GetField("TotArrivalTime", Members).GetValue(item);
            double releaseAt = simStart + Math.Max(0.0, delay + jitterSec[i]);

            object pending = Activator.CreateInstance(pendingType, Members, null, new object[]
            {
                shipKeys[i], "DDG-" + (88 + i), "usn_rgm_109e", "RGM-109M",
                null, target, "Target", i, 1, wps, releaseAt, tot
            }, null);
            schedType.GetMethod("Enqueue", Members).Invoke(null, new object[] { pending });
            simMissiles.Add(new SimTotMissile { Origin = origin, Waypoints = wps, AxisIndex = i });
        }

        MethodInfo tickSched = schedType.GetMethod("Tick", Members);
        Action<object> onRelease = delegate(object pendingObj)
        {
            int ax = (int)pendingType.GetField("AxisIndex", Members).GetValue(pendingObj);
            double tot = (double)pendingType.GetField("TotArrivalTime", Members).GetValue(pendingObj);
            SimTotMissile sm = simMissiles[ax];
            sm.Launched = true;
            sm.Pos = toUnity(sm.Origin);
            Vector3 firstWp = toUnity(sm.Waypoints[0]);
            sm.Fwd = new Vector3(firstWp.x - sm.Pos.x, 0, firstWp.z - sm.Pos.z).normalized;
            sm.SpeedKnots = 500f;
            sm.Route = Activator.CreateInstance(routeType, Members, null,
                new object[] { sm.Waypoints, sm.Origin, 0, tot }, null);
            sm.TotArrivalTime = tot;
        };

        // Run simulation from simStart up to simStart + 1800s (30 min).
        bool speedNeverExceeded = true;
        bool speedAboveMin = true;
        Vector3 targetUnity = toUnity(target);

        for (double t = simStart; t <= simStart + 1800.0; t += dt)
        {
            double now = t;
            // Release any due launches from TotScheduler.
            Action<object> typedWrap = onRelease;
            // Invoke Tick using typed Action<PendingTotLaunch> built via generic ReleaseAdapter<T>.
            Type adapterType = typeof(ReleaseAdapter<>).MakeGenericType(pendingType);
            object adapter = Activator.CreateInstance(adapterType);
            adapterType.GetField("Callback").SetValue(adapter, typedWrap);
            adapterType.GetField("LaunchTimeSetter").SetValue(adapter, (Action<int>)(ax => { simMissiles[ax].LaunchTime = now; }));
            adapterType.GetField("PendingType").SetValue(adapter, pendingType);
            Delegate releaseDel = Delegate.CreateDelegate(
                typeof(Action<>).MakeGenericType(pendingType),
                adapter,
                "OnItem");
            tickSched.Invoke(null, new object[] { now, releaseDel });

            bool allDone = true;
            for (int i = 0; i < simMissiles.Count; i++)
            {
                SimTotMissile sm = simMissiles[i];
                if (sm.Impacted) continue;
                allDone = false;
                if (!sm.Launched) continue;

                double age = now - sm.LaunchTime;
                GeoPosition curGeo = toGeo(sm.Pos);
                bool completed = (bool)routeType.GetField("Completed", Members).GetValue(sm.Route);

                if (!completed)
                {
                    // Simulate launch boost/climb overhead during first 12s (slower effective speed) then cruise speed trim!
                    if (age <= 12.0)
                    {
                        sm.SpeedKnots = 250f + (float)(age / 12.0) * 250f;
                    }
                    else if (age > apMst._initialFlightPhaseDuration + 15.0)
                    {
                        int curIdx = (int)routeType.GetField("CurrentIndex", Members).GetValue(sm.Route);
                        float cmdKt = (float)totSpeed.Invoke(null, new object[]
                        {
                            curGeo, sm.Waypoints, curIdx, target, sm.TotArrivalTime, now, 500f
                        });
                        if (cmdKt > 500.01f) speedNeverExceeded = false;
                        if (cmdKt < 424.99f) speedAboveMin = false;
                        sm.SpeedKnots = cmdKt;
                    }
                    else
                    {
                        sm.SpeedKnots = 500f;
                    }

                    float speedUnity = sm.SpeedKnots * 0.0076554087f;
                    stepCore.Invoke(null, new object[]
                    {
                        sm.Route, apMst, sm.Pos, sm.Fwd, curGeo, target, speedUnity, age, toUnity
                    });

                    completed = (bool)routeType.GetField("Completed", Members).GetValue(sm.Route);
                    Vector3 aim = completed
                        ? targetUnity
                        : (Vector3)routeType.GetField("CachedVirtualTargetUnity", Members).GetValue(sm.Route);
                    Vector3 toAim = new Vector3(aim.x - sm.Pos.x, 0, aim.z - sm.Pos.z);
                    if (toAim.magnitude > 0.01f) sm.Fwd = RotateFlatTowards(sm.Fwd, toAim.normalized, maxTurnRad);
                    sm.Pos += sm.Fwd * (speedUnity * dt);
                }
                else
                {
                    sm.SpeedKnots = 500f;
                    float speedUnity = sm.SpeedKnots * 0.0076554087f;
                    Vector3 toFinal = new Vector3(targetUnity.x - sm.Pos.x, 0, targetUnity.z - sm.Pos.z);
                    if (toFinal.magnitude < 0.35f * 27.55947132f)
                    {
                        sm.Impacted = true;
                        sm.ImpactTime = now;
                        sm.TerminalBearingDeg = (double)bearingDeg.Invoke(null, new object[] { target, curGeo });
                        continue;
                    }
                    sm.Fwd = RotateFlatTowards(sm.Fwd, toFinal.normalized, maxTurnRad);
                    sm.Pos += sm.Fwd * (speedUnity * dt);
                }
            }
            if (allDone) break;
        }

        bool allImpacted = simMissiles.All(x => x.Impacted);
        Check(allImpacted, "all 4 missiles on 4-Axis TOT strike completed flanks and impacted target");
        Check(speedNeverExceeded && speedAboveMin,
            "TOT mid-flight speed trim stayed strictly within [85%, 100%] of 500 kt max velocity");

        double minImpact = simMissiles.Min(x => x.ImpactTime);
        double maxImpact = simMissiles.Max(x => x.ImpactTime);
        double spreadSec = maxImpact - minImpact;
        Check(spreadSec < 6.0,
            "4-Axis TOT simultaneous arrival spread is " + spreadSec.ToString("0.0") + "s (< 6.0s despite >35 nm path diff & launch jitter)");

        var finalBrgs = simMissiles.Select(x => x.TerminalBearingDeg).OrderBy(x => x).ToList();
        double minTermSep = 360.0;
        for (int i = 0; i < 4; i++)
        {
            double sep = i < 3 ? (finalBrgs[i + 1] - finalBrgs[i]) : (finalBrgs[0] + 360.0 - finalBrgs[3]);
            if (sep < minTermSep) minTermSep = sep;
        }
        Check(minTermSep > 75.0,
            "all 4 missiles arrived from distinct ~90-deg directions (min separation " + minTermSep.ToString("0.0") + " deg)");

        // 5. 8-Axis geometry + closed-loop 8-missile TOT simulation (45-deg 360-surround)!
        var branches8 = (List<List<GeoPosition>>)genBranches.Invoke(null, new object[] { entry, target, 8, 20.0 });
        Check(branches8.Count == 8 && branches8[0].Count == 2 && branches8[7].Count == 2 &&
              branches8[3].Count == 1 && branches8[4].Count == 1,
            "8-Axis generates 8 symmetric branches with standoff flanking WPs on outer/rear axes");

        var brgs8 = new List<double>();
        for (int a = 0; a < 8; a++)
        {
            GeoPosition ip8 = branches8[a][branches8[a].Count - 1];
            brgs8.Add((double)bearingDeg.Invoke(null, new object[] { target, ip8 }));
        }
        brgs8.Sort();
        double minSep8 = 360.0;
        for (int i = 0; i < 8; i++)
        {
            double sep = i < 7 ? (brgs8[i + 1] - brgs8[i]) : (brgs8[0] + 360.0 - brgs8[7]);
            if (sep < minSep8) minSep8 = sep;
        }
        Check(minSep8 > 44.0 && minSep8 < 46.0,
            "8-Axis IPs form exact 45-deg 360-surround (minSep=" + minSep8.ToString("0.0") + " deg)");

        // Run closed-loop 8-missile simultaneous TOT simulation!
        object orders8 = Activator.CreateInstance(orderListType);
        for (int i = 0; i < 4; i++)
        {
            object info = Activator.CreateInstance(launcherType, Members, null,
                new object[] { shipKeys[i], "DDG-" + (88 + i), null, false, shipPositions[i], MakeSingleAmmoList() }, null);
            orderListType.GetMethod("Add").Invoke(orders8, new object[]
            {
                Activator.CreateInstance(orderType, Members, null, new object[] { info, mstAmmo, 2 }, null)
            });
        }
        object plan8 = buildPlan.Invoke(null, new object[] { orders8, new List<GeoPosition>(), branches8, target, true, simStart });
        var items8 = (System.Collections.IList)plan8.GetType().GetField("Items", Members).GetValue(plan8);
        Check(items8.Count == 8, "4 ships x 2 missiles on 8-Axis distributes 1 missile onto every axis (8 tasks)");

        schedType.GetMethod("CancelAll", Members).Invoke(null, null);
        var sim8 = new List<SimTotMissile>();
        double[] jitter8 = new double[] { 1.0, 4.0, -2.0, 7.0, 2.0, -1.0, 5.0, 3.0 };
        for (int i = 0; i < 8; i++)
        {
            object item = items8[i];
            var lInfo = item.GetType().GetField("Launcher", Members).GetValue(item);
            var origin = (GeoPosition)launcherType.GetField("Position", Members).GetValue(lInfo);
            var wps = (List<GeoPosition>)item.GetType().GetField("FullWaypoints", Members).GetValue(item);
            double delay = (double)item.GetType().GetField("DelaySeconds", Members).GetValue(item);
            double tot = (double)item.GetType().GetField("TotArrivalTime", Members).GetValue(item);
            double releaseAt = simStart + Math.Max(0.0, delay + jitter8[i]);

            object pending = Activator.CreateInstance(pendingType, Members, null, new object[]
            {
                shipKeys[i % 4], "DDG-" + (88 + (i % 4)), "usn_rgm_109e", "RGM-109M",
                null, target, "Target", i, 1, wps, releaseAt, tot
            }, null);
            schedType.GetMethod("Enqueue", Members).Invoke(null, new object[] { pending });
            sim8.Add(new SimTotMissile { Origin = origin, Waypoints = wps, AxisIndex = i });
        }

        Action<object> onRelease8 = delegate(object pendingObj)
        {
            int ax = (int)pendingType.GetField("AxisIndex", Members).GetValue(pendingObj);
            double tot = (double)pendingType.GetField("TotArrivalTime", Members).GetValue(pendingObj);
            SimTotMissile sm = sim8[ax];
            sm.Launched = true;
            sm.Pos = toUnity(sm.Origin);
            Vector3 firstWp = toUnity(sm.Waypoints[0]);
            sm.Fwd = new Vector3(firstWp.x - sm.Pos.x, 0, firstWp.z - sm.Pos.z).normalized;
            sm.SpeedKnots = 500f;
            sm.Route = Activator.CreateInstance(routeType, Members, null, new object[] { sm.Waypoints, sm.Origin, 0, tot }, null);
            sm.TotArrivalTime = tot;
        };

        for (double t = simStart; t <= simStart + 2000.0; t += dt)
        {
            double now = t;
            Type adapterType = typeof(ReleaseAdapter<>).MakeGenericType(pendingType);
            object adapter = Activator.CreateInstance(adapterType);
            adapterType.GetField("Callback").SetValue(adapter, onRelease8);
            adapterType.GetField("LaunchTimeSetter").SetValue(adapter, (Action<int>)(ax => { sim8[ax].LaunchTime = now; }));
            adapterType.GetField("PendingType").SetValue(adapter, pendingType);
            Delegate releaseDel = Delegate.CreateDelegate(typeof(Action<>).MakeGenericType(pendingType), adapter, "OnItem");
            tickSched.Invoke(null, new object[] { now, releaseDel });

            bool allDone = true;
            for (int i = 0; i < sim8.Count; i++)
            {
                SimTotMissile sm = sim8[i];
                if (sm.Impacted) continue;
                allDone = false;
                if (!sm.Launched) continue;
                double age = now - sm.LaunchTime;
                GeoPosition curGeo = toGeo(sm.Pos);
                bool completed = (bool)routeType.GetField("Completed", Members).GetValue(sm.Route);
                if (!completed)
                {
                    if (age <= 12.0) sm.SpeedKnots = 250f + (float)(age / 12.0) * 250f;
                    else if (age > apMst._initialFlightPhaseDuration + 15.0)
                    {
                        int curIdx = (int)routeType.GetField("CurrentIndex", Members).GetValue(sm.Route);
                        sm.SpeedKnots = (float)totSpeed.Invoke(null, new object[] { curGeo, sm.Waypoints, curIdx, target, sm.TotArrivalTime, now, 500f });
                    }
                    else sm.SpeedKnots = 500f;
                    float su = sm.SpeedKnots * 0.0076554087f;
                    stepCore.Invoke(null, new object[] { sm.Route, apMst, sm.Pos, sm.Fwd, curGeo, target, su, age, toUnity });
                    completed = (bool)routeType.GetField("Completed", Members).GetValue(sm.Route);
                    Vector3 aim = completed ? targetUnity : (Vector3)routeType.GetField("CachedVirtualTargetUnity", Members).GetValue(sm.Route);
                    Vector3 toAim = new Vector3(aim.x - sm.Pos.x, 0, aim.z - sm.Pos.z);
                    if (toAim.magnitude > 0.01f) sm.Fwd = RotateFlatTowards(sm.Fwd, toAim.normalized, maxTurnRad);
                    sm.Pos += sm.Fwd * (su * dt);
                }
                else
                {
                    float su = 500f * 0.0076554087f;
                    Vector3 toFinal = new Vector3(targetUnity.x - sm.Pos.x, 0, targetUnity.z - sm.Pos.z);
                    if (toFinal.magnitude < 0.35f * 27.55947132f)
                    {
                        sm.Impacted = true;
                        sm.ImpactTime = now;
                        sm.TerminalBearingDeg = (double)bearingDeg.Invoke(null, new object[] { target, curGeo });
                        continue;
                    }
                    sm.Fwd = RotateFlatTowards(sm.Fwd, toFinal.normalized, maxTurnRad);
                    sm.Pos += sm.Fwd * (su * dt);
                }
            }
            if (allDone) break;
        }

        double spread8 = sim8.Max(x => x.ImpactTime) - sim8.Min(x => x.ImpactTime);
        var termBrgs8 = sim8.Select(x => x.TerminalBearingDeg).OrderBy(x => x).ToList();
        double minTermSep8 = 360.0;
        for (int i = 0; i < 8; i++)
        {
            double sep = i < 7 ? (termBrgs8[i + 1] - termBrgs8[i]) : (termBrgs8[0] + 360.0 - termBrgs8[7]);
            if (sep < minTermSep8) minTermSep8 = sep;
        }
        Check(sim8.All(x => x.Impacted) && spread8 < 6.0 && minTermSep8 > 38.0,
            "8-Axis TOT closed-loop simulation: all 8 missiles impacted within " + spread8.ToString("0.0") + "s (min separation " + minTermSep8.ToString("0.0") + " deg)");

        // 6. Multi-Target Synchronized Package TOT: Target 1 (75 nm) + Target 2 (125 nm) share ONE global TOT!
        Type subPlanType = plugin.GetType("MissileRoutePlanner.TargetSubPlanInput", true);
        MethodInfo buildPkg = multi.GetMethods(Members).First(m => m.Name == "BuildPackageLaunchPlan" && m.GetParameters().Length == 3);
        var targetFar = new GeoPosition(13.68, 44.8, 0); // ~125 nm North
        var branchesT2 = (List<List<GeoPosition>>)genBranches.Invoke(null, new object[] { entry, targetFar, 2, 20.0 });
        Type subListType = typeof(List<>).MakeGenericType(subPlanType);
        object subList = Activator.CreateInstance(subListType);
        subListType.GetMethod("Add").Invoke(subList, new object[]
        {
            Activator.CreateInstance(subPlanType, Members, null, new object[] { 0, orders1, new List<GeoPosition>(), branches4, null, target, "T1" }, null)
        });
        subListType.GetMethod("Add").Invoke(subList, new object[]
        {
            Activator.CreateInstance(subPlanType, Members, null, new object[] { 1, orders1, new List<GeoPosition>(), branchesT2, null, targetFar, "T2" }, null)
        });
        object pkgPlan = buildPkg.Invoke(null, new object[] { subList, true, simStart });
        int pkgTargets = (int)pkgPlan.GetType().GetField("DistinctTargetCount", Members).GetValue(pkgPlan);
        var pkgItems = (System.Collections.IList)pkgPlan.GetType().GetField("Items", Members).GetValue(pkgPlan);
        double pkgTot = (double)pkgPlan.GetType().GetField("SharedTotArrivalTime", Members).GetValue(pkgPlan);
        bool allSameTot = true;
        double minT1Delay = double.MaxValue;
        double minT2Delay = double.MaxValue;
        for (int i = 0; i < pkgItems.Count; i++)
        {
            int ti = (int)pkgItems[i].GetType().GetField("TargetIndex", Members).GetValue(pkgItems[i]);
            double dly = (double)pkgItems[i].GetType().GetField("DelaySeconds", Members).GetValue(pkgItems[i]);
            double itot = (double)pkgItems[i].GetType().GetField("TotArrivalTime", Members).GetValue(pkgItems[i]);
            if (Math.Abs(itot - pkgTot) > 0.01) allSameTot = false;
            if (ti == 0 && dly < minT1Delay) minT1Delay = dly;
            if (ti == 1 && dly < minT2Delay) minT2Delay = dly;
        }
        Check(pkgTargets == 2 && allSameTot && minT2Delay == 0.0 && minT1Delay > 60.0,
            "Multi-Target package synchronizes T1 (75nm) and T2 (125nm) onto one shared TOT (T1 holds +" + minT1Delay.ToString("0.0") + "s)");

        // 7. Deconflicted TOT Spacing (4s opposite-side ripple + shared trunk corridor separation)!
        MethodInfo buildPlanSpaced = multi.GetMethods(Members).First(m => m.Name == "BuildLaunchPlan" && m.GetParameters().Length == 7);
        var sharedTrunk = new List<GeoPosition>
        {
            new GeoPosition(12.00, 44.80, 0),
            new GeoPosition(12.35, 44.80, 0)
        };
        object planSpaced = buildPlanSpaced.Invoke(null, new object[] { orders8, sharedTrunk, branches8, target, true, 4.0, simStart });
        var itemsSpaced = (System.Collections.IList)planSpaced.GetType().GetField("Items", Members).GetValue(planSpaced);
        double impactWindow = (double)planSpaced.GetType().GetField("ImpactWindowSeconds", Members).GetValue(planSpaced);

        // Verify consecutive arrival times are separated by 4.0s and alternate opposite sides (|delta bearing| >= 120 deg)!
        var spacedArrivalOrder = new List<Tuple<double, int, GeoPosition>>();
        for (int i = 0; i < itemsSpaced.Count; i++)
        {
            double totI = (double)itemsSpaced[i].GetType().GetField("TotArrivalTime", Members).GetValue(itemsSpaced[i]);
            int axI = (int)itemsSpaced[i].GetType().GetField("AxisIndex", Members).GetValue(itemsSpaced[i]);
            var wpsI = (List<GeoPosition>)itemsSpaced[i].GetType().GetField("FullWaypoints", Members).GetValue(itemsSpaced[i]);
            spacedArrivalOrder.Add(Tuple.Create(totI, axI, wpsI[0]));
        }
        spacedArrivalOrder.Sort((a, b) => a.Item1.CompareTo(b.Item1));

        bool spacingExact = Math.Abs(impactWindow - 28.0) < 0.01;
        bool oppositeAlternating = true;
        for (int i = 1; i < spacedArrivalOrder.Count; i++)
        {
            double gap = spacedArrivalOrder[i].Item1 - spacedArrivalOrder[i - 1].Item1;
            if (Math.Abs(gap - 4.0) > 0.01) spacingExact = false;
            if (i % 2 == 1)
            {
                // Pairs (0,1), (2,3), (4,5), (6,7) should be opposite sides of the target (axis diff == 4 => 180 deg)!
                if (Math.Abs(spacedArrivalOrder[i].Item2 - spacedArrivalOrder[i - 1].Item2) != 4)
                    oppositeAlternating = false;
            }
        }
        // Verify shared trunk corridor lateral separation (outermost trunk WP0 spread >= 0.9 nm).
        double trunkSpreadNm = (double)haversine.Invoke(null, new object[]
        {
            ((List<GeoPosition>)itemsSpaced[0].GetType().GetField("FullWaypoints", Members).GetValue(itemsSpaced[0]))[0],
            ((List<GeoPosition>)itemsSpaced[7].GetType().GetField("FullWaypoints", Members).GetValue(itemsSpaced[7]))[0]
        });
        Check(spacingExact && oppositeAlternating && trunkSpreadNm >= 0.9,
            "TOT 4s deconfliction spaces 8 impacts by 4.0s across 28s, alternates opposite 180-deg sides, and spreads trunk corridor (" + trunkSpreadNm.ToString("0.00") + " nm)");

        // Run closed-loop 8-missile flight at TOT 4s and verify NO TWO MISSILES get within 0.40 nm (~740 m) near impact!
        schedType.GetMethod("CancelAll", Members).Invoke(null, null);
        var simDeconf = new List<SimTotMissile>();
        for (int i = 0; i < 8; i++)
        {
            object item = itemsSpaced[i];
            var lInfo = item.GetType().GetField("Launcher", Members).GetValue(item);
            var origin = (GeoPosition)launcherType.GetField("Position", Members).GetValue(lInfo);
            var wps = (List<GeoPosition>)item.GetType().GetField("FullWaypoints", Members).GetValue(item);
            double delay = (double)item.GetType().GetField("DelaySeconds", Members).GetValue(item);
            double tot = (double)item.GetType().GetField("TotArrivalTime", Members).GetValue(item);
            object pending = Activator.CreateInstance(pendingType, Members, null, new object[]
            {
                shipKeys[i % 4], "DDG-" + (88 + (i % 4)), "usn_rgm_109e", "RGM-109M",
                null, target, "Target", i, 1, wps, simStart + delay, tot, 4.0
            }, null);
            schedType.GetMethod("Enqueue", Members).Invoke(null, new object[] { pending });
            simDeconf.Add(new SimTotMissile { Origin = origin, Waypoints = wps, AxisIndex = i });
        }

        Action<object> onReleaseD = delegate(object pendingObj)
        {
            int ax = (int)pendingType.GetField("AxisIndex", Members).GetValue(pendingObj);
            double tot = (double)pendingType.GetField("TotArrivalTime", Members).GetValue(pendingObj);
            SimTotMissile sm = simDeconf[ax];
            sm.Launched = true;
            sm.Pos = toUnity(sm.Origin);
            Vector3 firstWp = toUnity(sm.Waypoints[0]);
            sm.Fwd = new Vector3(firstWp.x - sm.Pos.x, 0, firstWp.z - sm.Pos.z).normalized;
            sm.SpeedKnots = 500f;
            sm.Route = Activator.CreateInstance(routeType, Members, null, new object[] { sm.Waypoints, sm.Origin, 0, tot }, null);
            sm.TotArrivalTime = tot;
        };

        double minTerminalPairDistNm = double.MaxValue;
        for (double t = simStart; t <= simStart + 2200.0; t += dt)
        {
            double now = t;
            Type adapterType = typeof(ReleaseAdapter<>).MakeGenericType(pendingType);
            object adapter = Activator.CreateInstance(adapterType);
            adapterType.GetField("Callback").SetValue(adapter, onReleaseD);
            adapterType.GetField("LaunchTimeSetter").SetValue(adapter, (Action<int>)(ax => { simDeconf[ax].LaunchTime = now; }));
            adapterType.GetField("PendingType").SetValue(adapter, pendingType);
            Delegate releaseDel = Delegate.CreateDelegate(typeof(Action<>).MakeGenericType(pendingType), adapter, "OnItem");
            tickSched.Invoke(null, new object[] { now, releaseDel });

            bool allDone = true;
            for (int i = 0; i < simDeconf.Count; i++)
            {
                SimTotMissile sm = simDeconf[i];
                if (sm.Impacted) continue;
                allDone = false;
                if (!sm.Launched) continue;
                double age = now - sm.LaunchTime;
                GeoPosition curGeo = toGeo(sm.Pos);
                bool completed = (bool)routeType.GetField("Completed", Members).GetValue(sm.Route);
                if (!completed)
                {
                    if (age <= 12.0) sm.SpeedKnots = 250f + (float)(age / 12.0) * 250f;
                    else if (age > apMst._initialFlightPhaseDuration + 15.0)
                    {
                        int curIdx = (int)routeType.GetField("CurrentIndex", Members).GetValue(sm.Route);
                        sm.SpeedKnots = (float)totSpeed.Invoke(null, new object[] { curGeo, sm.Waypoints, curIdx, target, sm.TotArrivalTime, now, 500f });
                    }
                    else sm.SpeedKnots = 500f;
                    float su = sm.SpeedKnots * 0.0076554087f;
                    stepCore.Invoke(null, new object[] { sm.Route, apMst, sm.Pos, sm.Fwd, curGeo, target, su, age, toUnity });
                    completed = (bool)routeType.GetField("Completed", Members).GetValue(sm.Route);
                    Vector3 aim = completed ? targetUnity : (Vector3)routeType.GetField("CachedVirtualTargetUnity", Members).GetValue(sm.Route);
                    Vector3 toAim = new Vector3(aim.x - sm.Pos.x, 0, aim.z - sm.Pos.z);
                    if (toAim.magnitude > 0.01f) sm.Fwd = RotateFlatTowards(sm.Fwd, toAim.normalized, maxTurnRad);
                    sm.Pos += sm.Fwd * (su * dt);
                }
                else
                {
                    float su = 500f * 0.0076554087f;
                    Vector3 toFinal = new Vector3(targetUnity.x - sm.Pos.x, 0, targetUnity.z - sm.Pos.z);
                    if (toFinal.magnitude < 0.35f * 27.55947132f)
                    {
                        sm.Impacted = true;
                        sm.ImpactTime = now;
                        continue;
                    }
                    sm.Fwd = RotateFlatTowards(sm.Fwd, toFinal.normalized, maxTurnRad);
                    sm.Pos += sm.Fwd * (su * dt);
                }
            }

            // Measure closest pair among all live missiles within 20 nm of target!
            for (int i = 0; i < simDeconf.Count; i++)
            {
                if (!simDeconf[i].Launched || simDeconf[i].Impacted) continue;
                float diT = Vector3.Distance(simDeconf[i].Pos, targetUnity) / 27.55947132f;
                if (diT > 20.0f) continue;
                for (int j = i + 1; j < simDeconf.Count; j++)
                {
                    if (!simDeconf[j].Launched || simDeconf[j].Impacted) continue;
                    float djT = Vector3.Distance(simDeconf[j].Pos, targetUnity) / 27.55947132f;
                    if (djT > 20.0f) continue;
                    double pairNm = Vector3.Distance(simDeconf[i].Pos, simDeconf[j].Pos) / 27.55947132;
                    if (pairNm < minTerminalPairDistNm) minTerminalPairDistNm = pairNm;
                }
            }
            if (allDone) break;
        }

        var dImpacts = simDeconf.Select(x => x.ImpactTime).OrderBy(x => x).ToList();
        double minImpactGap = double.MaxValue;
        for (int i = 1; i < dImpacts.Count; i++)
        {
            double g = dImpacts[i] - dImpacts[i - 1];
            if (g < minImpactGap) minImpactGap = g;
        }
        double totalRipple = dImpacts[dImpacts.Count - 1] - dImpacts[0];
        Check(simDeconf.All(x => x.Impacted) && minTerminalPairDistNm >= 0.45 && minImpactGap >= 3.0 && totalRipple <= 34.0,
            "8-Axis TOT 4s closed-loop deconfliction: min pair separation " + minTerminalPairDistNm.ToString("0.00") +
            " nm (~" + (minTerminalPairDistNm * 1852.0).ToString("0") + "m), min impact gap " + minImpactGap.ToString("0.0") +
            "s, total 8-missile ripple " + totalRipple.ToString("0.0") + "s");

        // 8. MIXED-VARIANT TOT (RGM-109E-5 500kt + RGM-109M 500kt + RGM-109C3 400kt + UGM-109M 475kt) + same-ship 2-variant non-merge!
        object e5Ammo = Activator.CreateInstance(ammoType, Members, null,
            new object[] { "usn_rgm_109e5", "RGM-109E-5", 32, 950f, 15f, 500f, 6f, false, null }, null);
        object c3Ammo = Activator.CreateInstance(ammoType, Members, null,
            new object[] { "usn_rgm_109c3", "RGM-109C", 16, 875f, 40f, 400f, 2f, false, null }, null);
        object ugmAmmo = Activator.CreateInstance(ammoType, Members, null,
            new object[] { "usn_ugm_109e", "UGM-109M", 12, 1000f, 15f, 475f, 6f, false, null }, null);

        object MakeListOf(params object[] items)
        {
            object l = Activator.CreateInstance(ammoListType);
            MethodInfo add = ammoListType.GetMethod("Add");
            for (int k = 0; k < items.Length; k++) add.Invoke(l, new object[] { items[k] });
            return l;
        }

        object mixedOrders = Activator.CreateInstance(orderListType);
        object s0 = Activator.CreateInstance(launcherType, Members, null, new object[] { shipKeys[0], "Curtis Wilbur", null, false, shipPositions[0], MakeListOf(e5Ammo, mstAmmo) }, null);
        object s1 = Activator.CreateInstance(launcherType, Members, null, new object[] { shipKeys[1], "Preble", null, false, shipPositions[1], MakeListOf(c3Ammo) }, null);
        object s2 = Activator.CreateInstance(launcherType, Members, null, new object[] { shipKeys[2], "Virginia", null, true, shipPositions[2], MakeListOf(ugmAmmo) }, null);
        orderListType.GetMethod("Add").Invoke(mixedOrders, new object[] { Activator.CreateInstance(orderType, Members, null, new object[] { s0, e5Ammo, 1 }, null) });
        orderListType.GetMethod("Add").Invoke(mixedOrders, new object[] { Activator.CreateInstance(orderType, Members, null, new object[] { s0, mstAmmo, 1 }, null) });
        orderListType.GetMethod("Add").Invoke(mixedOrders, new object[] { Activator.CreateInstance(orderType, Members, null, new object[] { s1, c3Ammo, 1 }, null) });
        orderListType.GetMethod("Add").Invoke(mixedOrders, new object[] { Activator.CreateInstance(orderType, Members, null, new object[] { s2, ugmAmmo, 1 }, null) });

        // Test single-axis mixed launch: same ship firing E5 + MST must NOT merge into 1 task; slower 400kt C3 launches first (delay=0), faster 500kt delays!
        object mixedPlan = buildPlanSpaced.Invoke(null, new object[] { mixedOrders, new List<GeoPosition>(), new List<List<GeoPosition>>(), target, true, 4.0, simStart });
        var mixedItems = (System.Collections.IList)mixedPlan.GetType().GetField("Items", Members).GetValue(mixedPlan);
        double c3Delay = -1, e5Delay = -1;
        var seenAmmoIds = new HashSet<string>();
        for (int i = 0; i < mixedItems.Count; i++)
        {
            object am = mixedItems[i].GetType().GetField("Ammo", Members).GetValue(mixedItems[i]);
            string aid = (string)ammoType.GetField("AmmoId", Members).GetValue(am);
            double dly = (double)mixedItems[i].GetType().GetField("DelaySeconds", Members).GetValue(mixedItems[i]);
            seenAmmoIds.Add(aid);
            if (aid == "usn_rgm_109c3") c3Delay = dly;
            if (aid == "usn_rgm_109e5") e5Delay = dly;
        }
        Check(mixedItems.Count == 4 && seenAmmoIds.Count == 4 && c3Delay == 0.0 && e5Delay > 100.0,
            "Mixed-variant TOT keeps all 4 variants distinct (incl. 2 on same ship) and launches slow 400kt C3 first while holding fast 500kt E-5 (+" + e5Delay.ToString("0.0") + "s)");

        // 9. 10-Target Package (T1..T10) unified TOT & performance check!
        var sw10 = System.Diagnostics.Stopwatch.StartNew();
        object sub10 = Activator.CreateInstance(subListType);
        for (int ti = 0; ti < 10; ti++)
        {
            var tPos = new GeoPosition(12.5 + ti * 0.12, 44.3 + (ti % 3) * 0.4, 0);
            var brTi = (List<List<GeoPosition>>)genBranches.Invoke(null, new object[] { entry, tPos, 4, 20.0 });
            subListType.GetMethod("Add").Invoke(sub10, new object[]
            {
                Activator.CreateInstance(subPlanType, Members, null, new object[] { ti, orders1, new List<GeoPosition>(), brTi, null, tPos, "T" + (ti + 1) }, null)
            });
        }
        MethodInfo buildPkgSpaced = multi.GetMethods(Members).First(m => m.Name == "BuildPackageLaunchPlan" && m.GetParameters().Length == 4);
        object pkg10 = buildPkgSpaced.Invoke(null, new object[] { sub10, true, 4.0, simStart });
        sw10.Stop();
        int pkg10Targets = (int)pkg10.GetType().GetField("DistinctTargetCount", Members).GetValue(pkg10);
        var pkg10Items = (System.Collections.IList)pkg10.GetType().GetField("Items", Members).GetValue(pkg10);
        Check(pkg10Targets == 10 && pkg10Items.Count == 40 && sw10.ElapsedMilliseconds < 100,
            "10-Target x 4-Axis unified TOT package (40 tasks) builds cleanly in " + sw10.ElapsedMilliseconds + " ms");

        // 10. 20-Target x 8-Axis mixed Ship + Air Dogleg unified TOT stress & performance benchmark!
        Type pkgType = plugin.GetType("MissileRoutePlanner.StrikePackage", true);
        int maxTargetsConst = (int)pkgType.GetField("MaxTargets", Members).GetValue(null);
        Check(maxTargetsConst == 20, "StrikePackage.MaxTargets raised to 20");

        object ordersAirAndShip = Activator.CreateInstance(orderListType);
        orderListType.GetMethod("Add").Invoke(ordersAirAndShip, new object[] { Activator.CreateInstance(orderType, Members, null, new object[] { b1Info, airLrasm, 4 }, null) });
        orderListType.GetMethod("Add").Invoke(ordersAirAndShip, new object[] { Activator.CreateInstance(orderType, Members, null, new object[] { f18Info, airLrasm, 4 }, null) });

        object sub20 = Activator.CreateInstance(subListType);
        for (int ti = 0; ti < 20; ti++)
        {
            var tPos = new GeoPosition(12.2 + (ti / 5) * 0.25, 44.0 + (ti % 5) * 0.35, 0);
            var brTi = (List<List<GeoPosition>>)genBranches.Invoke(null, new object[] { entry, tPos, 8, 15.0 });
            object ordForTarget = (ti % 2 == 0) ? orders8 : ordersAirAndShip;
            subListType.GetMethod("Add").Invoke(sub20, new object[]
            {
                Activator.CreateInstance(subPlanType, Members, null, new object[] { ti, ordForTarget, new List<GeoPosition>(), brTi, null, tPos, "T" + (ti + 1) }, null)
            });
        }
        // Warm up JIT once then measure steady-state 20-target x 8-axis unified TOT + Air Dogleg build time.
        object pkg20Warm = buildPkgSpaced.Invoke(null, new object[] { sub20, true, 4.0, simStart });
        var sw20 = System.Diagnostics.Stopwatch.StartNew();
        object pkg20 = buildPkgSpaced.Invoke(null, new object[] { sub20, true, 4.0, simStart });
        sw20.Stop();
        int pkg20Targets = (int)pkg20.GetType().GetField("DistinctTargetCount", Members).GetValue(pkg20);
        var pkg20Items = (System.Collections.IList)pkg20.GetType().GetField("Items", Members).GetValue(pkg20);
        int pkg20Doglegs = (int)pkg20.GetType().GetField("AirDoglegCount", Members).GetValue(pkg20);
        Check(pkg20Warm != null && pkg20Targets == 20 && pkg20Items.Count == 160 && pkg20Doglegs > 0 && sw20.Elapsed.TotalMilliseconds < 150.0,
            "20-Target x 8-Axis mixed Ship+Air TOT package (160 tasks, " + pkg20Doglegs + " doglegs) builds in " + sw20.Elapsed.TotalMilliseconds.ToString("0.00") + " ms");

        // Verify 20-target moving-ship intercept solver skips redundant doglegs and runs fast (< 80 ms for 20 moving targets).
        MethodInfo solveLeadAir = multi.GetMethods(Members).First(m => m.Name == "SolveMovingTargetIntercept" && m.GetParameters().Length == 13);
        var swLead20 = System.Diagnostics.Stopwatch.StartNew();
        double lastLead = 0.0;
        for (int ti = 0; ti < 20; ti++)
        {
            var tPos = new GeoPosition(12.2 + (ti / 5) * 0.25, 44.0 + (ti % 5) * 0.35, 0);
            object[] leadArgs20 = new object[] { tPos, 24.0, 90.0, ordersAirAndShip, new List<GeoPosition>(), f18Pos, 8, 15.0, 360.0, 0.0, true, 0.0, 0.0 };
            solveLeadAir.Invoke(null, leadArgs20);
            lastLead = (double)leadArgs20[11];
        }
        swLead20.Stop();
        Check(lastLead > 1.0 && swLead20.Elapsed.TotalMilliseconds < 80.0,
            "20 moving-ship 8-axis intercept solves with airborne LRASM complete in " + swLead20.Elapsed.TotalMilliseconds.ToString("0.00") + " ms (lead=" + lastLead.ToString("0.0") + " nm)");
    }

    private sealed class SimTotMissile
    {
        public GeoPosition Origin;
        public List<GeoPosition> Waypoints;
        public int AxisIndex;
        public bool Launched;
        public double LaunchTime;
        public double TotArrivalTime;
        public Vector3 Pos;
        public Vector3 Fwd;
        public float SpeedKnots;
        public object Route;
        public bool Impacted;
        public double ImpactTime;
        public double TerminalBearingDeg;
    }

    private sealed class ReleaseAdapter<T>
    {
        public Action<object> Callback = null;
        public Action<int> LaunchTimeSetter = null;
        public Type PendingType = null;

        public void OnItem(T item)
        {
            int ax = (int)PendingType.GetField("AxisIndex", Members).GetValue(item);
            LaunchTimeSetter(ax);
            Callback(item);
        }
    }

    private sealed class MockDynamicMissile
    {
        public int Id;
        public bool Alive = true;
        public GeoPosition Pos;
        public double HeadingDeg;
        public object Route;
        public bool ReleasedVisual;
        public int PushCount;
        public bool Impacted;
        public double ImpactTime;
        public double TerminalBearingDeg;
    }

    public class MockDynamicAdapterProxy : DispatchProxy
    {
        private Type liveAdapterType;
        private Type agentType;

        internal bool HasLiveTrack = true;
        internal GeoPosition TrackPos;
        internal double TrackSpeedKts;
        internal double TrackCourseDeg;
        internal int ReleasedCount;
        internal int PushedCount;

        internal static MockDynamicAdapterProxy Create(Assembly plugin)
        {
            Type iface = plugin.GetType("MissileRoutePlanner.IDynamicPackageAdapter", true);
            MethodInfo genericCreate = typeof(DispatchProxy).GetMethod("Create", Type.EmptyTypes)
                .MakeGenericMethod(iface, typeof(MockDynamicAdapterProxy));
            object inst = genericCreate.Invoke(null, null);
            var proxy = (MockDynamicAdapterProxy)inst;
            proxy.liveAdapterType = plugin.GetType("MissileRoutePlanner.LiveDynamicPackageAdapter", true);
            proxy.agentType = plugin.GetType("MissileRoutePlanner.MissileAgent", true);
            return proxy;
        }

        protected override object Invoke(MethodInfo targetMethod, object[] args)
        {
            switch (targetMethod.Name)
            {
                case "TryQueryPlayerTrack":
                    if (!HasLiveTrack)
                    {
                        args[1] = GeoPosition.zero;
                        args[2] = 0.0;
                        args[3] = 0.0;
                        return false;
                    }
                    args[1] = TrackPos;
                    args[2] = TrackSpeedKts;
                    args[3] = TrackCourseDeg;
                    return true;
                case "IsMissileAlive":
                {
                    var m = args[0] as MockDynamicMissile;
                    return m != null && m.Alive;
                }
                case "GetMissileGeo":
                {
                    var m = args[0] as MockDynamicMissile;
                    return m != null ? m.Pos : GeoPosition.zero;
                }
                case "GetMissileHeadingDeg":
                {
                    var m = args[0] as MockDynamicMissile;
                    return m != null ? m.HeadingDeg : 0.0;
                }
                case "ApplyRouteAndThrottle":
                {
                    object agentBox = args[0];
                    object mRef = agentType.GetField("NativeMissileRef", Members).GetValue(agentBox);
                    object routeObj = agentType.GetField("Route", Members).GetValue(agentBox);
                    var m = mRef as MockDynamicMissile;
                    if (m != null) m.PushCount++;
                    PushedCount++;

                    MethodInfo applyCore = liveAdapterType.GetMethod("ApplyRouteUpdateCore", Members);
                    object[] callArgs = new object[] { agentBox, routeObj, args[1], args[2], args[3], args[4], args[5], args[6] };
                    applyCore.Invoke(null, callArgs);
                    args[0] = callArgs[0];
                    return null;
                }
                case "ReleaseMissileVisual":
                {
                    var m = args[0] as MockDynamicMissile;
                    if (m != null) m.ReleasedVisual = true;
                    ReleasedCount++;
                    return null;
                }
                default:
                    throw new NotSupportedException("Unexpected IDynamicPackageAdapter method: " + targetMethod.Name);
            }
        }
    }

    private static void CheckDynamicStrikePackageAndHarpoon(Assembly plugin, string rsaAmmoDir)
    {
        Type pkgType = plugin.GetType("MissileRoutePlanner.DynamicStrikePackage", true);
        Type mgrType = plugin.GetType("MissileRoutePlanner.DynamicPackageManager", true);
        Type routeType = plugin.GetType("MissileRoutePlanner.ActiveMissileRoute", true);
        Type patchesType = plugin.GetType("MissileRoutePlanner.RouteGuidancePatches", true);
        Type mathType = plugin.GetType("MissileRoutePlanner.RouteMath", true);
        Type multiType = plugin.GetType("MissileRoutePlanner.MultiAxisPlanner", true);
        Type ammoType = plugin.GetType("MissileRoutePlanner.AmmoOption", true);
        Type launcherType = plugin.GetType("MissileRoutePlanner.LauncherInfo", true);
        Type orderType = plugin.GetType("MissileRoutePlanner.BatchLaunchOrder", true);
        Type agentType = plugin.GetType("MissileRoutePlanner.MissileAgent", true);

        MethodInfo offsetGeo = mathType.GetMethod("OffsetGeo", Members);
        MethodInfo bearingDeg = mathType.GetMethod("BearingDeg", Members);
        MethodInfo haversine = mathType.GetMethod("SafeHaversineNmi", Members);
        MethodInfo resolveTot = patchesType.GetMethod("ResolveTotCruiseSpeedKnots", Members);
        MethodInfo stepCore = patchesType.GetMethod("StepRouteCoreAtTime", Members);

        // 0. Verify installed RSA weapon INIs if Red Storm Arsenal is present (works with both unmodified Workshop RSA
        //    where runtime compat upgrades AGM-158C / AGM-84N from MCC=0 to Datalink, and locally patched RSA INIs).
        if (Directory.Exists(rsaAmmoDir))
        {
            string agm158Path = System.IO.Path.Combine(rsaAmmoDir, "usn_agm_158c.ini");
            string rgm158Path = System.IO.Path.Combine(rsaAmmoDir, "usn_rgm_158c.ini");
            string agm84nPath = System.IO.Path.Combine(rsaAmmoDir, "usn_agm_84n.ini");
            string rgm84dPath = System.IO.Path.Combine(rsaAmmoDir, "usn_rgm_84d.ini");
            string rgm84lPath = System.IO.Path.Combine(rsaAmmoDir, "usn_rgm_84l.ini");
            if (File.Exists(agm158Path) && File.Exists(rgm158Path) && File.Exists(agm84nPath) &&
                File.Exists(rgm84dPath) && File.Exists(rgm84lPath))
            {
                string agm158 = File.ReadAllText(agm158Path);
                string rgm158 = File.ReadAllText(rgm158Path);
                string agm84n = File.ReadAllText(agm84nPath);
                string rgm84d = File.ReadAllText(rgm84dPath);
                string rgm84l = File.ReadAllText(rgm84lPath);
                Check((agm158.Contains("MidCourseCorrection=0") || agm158.Contains("MidCourseCorrection=3")) &&
                      rgm158.Contains("MidCourseCorrection=3") &&
                      (agm84n.Contains("MidCourseCorrection=0") || agm84n.Contains("MidCourseCorrection=3")) &&
                      rgm84d.Contains("MidCourseCorrection=0") &&
                      rgm84l.Contains("MidCourseCorrection=0"),
                    "installed RSA INIs have expected baseline/compat MidCourseCorrection values for LRASM & Harpoon tiers");
            }
        }

        // 1. FoW Gate (Hold Last Good), EMA damping + 150s lead cap, 0.8nm deadband, and x0 pause safety!
        var adapter = MockDynamicAdapterProxy.Create(plugin);
        var initTarget = new GeoPosition(30.0, 15.0, 0);
        adapter.HasLiveTrack = false;
        adapter.TrackPos = (GeoPosition)offsetGeo.Invoke(null, new object[] { initTarget, 90.0, 12.0 });
        adapter.TrackSpeedKts = 30.0;
        adapter.TrackCourseDeg = 90.0;

        object pkg = Activator.CreateInstance(pkgType, Members, null, new object[]
        {
            1, new object(), true, 20.0, initTarget, initTarget, 25.0, 0.0, 1800.0, 100.0, adapter
        }, null);

        var mWest = new MockDynamicMissile
        {
            Id = 1,
            Pos = (GeoPosition)offsetGeo.Invoke(null, new object[] { initTarget, 270.0, 120.0 }),
            HeadingDeg = 90.0
        };
        var trunkWp = (GeoPosition)offsetGeo.Invoke(null, new object[] { initTarget, 270.0, 80.0 });
        var ipWest = (GeoPosition)offsetGeo.Invoke(null, new object[] { initTarget, 270.0, 20.0 });
        mWest.Route = Activator.CreateInstance(routeType, Members, null, new object[]
        {
            new List<GeoPosition> { trunkWp, ipWest }, mWest.Pos, 0, 1800.0, 1, true, initTarget,
            1, 270.0, 20.0, 0.0, true, false
        }, null);
        pkgType.GetMethod("RegisterAgent", Members).Invoke(pkg, new object[]
        {
            mWest, mWest.Route, 270.0, false, 0.0, 0.0, 580f, 564f, mWest.Pos, 0.0, false
        });

        pkgType.GetMethod("Tick", Members).Invoke(pkg, new object[] { 200.0, 0f, 16 });
        int cyclesPaused = (int)pkgType.GetField("UpdateCyclesRun", Members).GetValue(pkg);
        Check(cyclesPaused == 0, "DynamicStrikePackage ignores x0 paused frames (simDelta <= 0)");

        pkgType.GetMethod("Tick", Members).Invoke(pkg, new object[] { 112.5, 0.5f, 16 });
        var centerFowLost = (GeoPosition)pkgType.GetField("ActiveRingCenter", Members).GetValue(pkg);
        int shiftsLost = (int)pkgType.GetField("RingShiftCount", Members).GetValue(pkg);
        Check(Near(centerFowLost, initTarget, 1e-6) && shiftsLost == 0,
            "DynamicStrikePackage FoW gate freezes ring center (Hold Last Good) when blue track is lost");

        adapter.HasLiveTrack = true;
        adapter.TrackPos = (GeoPosition)offsetGeo.Invoke(null, new object[] { initTarget, 90.0, 0.4 });
        adapter.TrackSpeedKts = 0.0;
        pkgType.GetMethod("Tick", Members).Invoke(pkg, new object[] { 125.0, 0.5f, 16 });
        int shiftsDeadband = (int)pkgType.GetField("RingShiftCount", Members).GetValue(pkg);
        Check(shiftsDeadband == 0, "DynamicStrikePackage ignores target shifts below 0.8 nm deadband");

        var realShipPos = (GeoPosition)offsetGeo.Invoke(null, new object[] { initTarget, 90.0, 6.0 });
        adapter.TrackPos = realShipPos;
        adapter.TrackSpeedKts = 30.0;
        adapter.TrackCourseDeg = 90.0;
        pkgType.GetMethod("Tick", Members).Invoke(pkg, new object[] { 138.0, 0.5f, 16 });
        var dampedCenter = (GeoPosition)pkgType.GetField("ActiveRingCenter", Members).GetValue(pkg);
        var filtPos = (GeoPosition)pkgType.GetField("FilteredPos", Members).GetValue(pkg);
        double leadBeyondFilt = (double)haversine.Invoke(null, new object[] { filtPos, dampedCenter });
        double shiftFromInit = (double)haversine.Invoke(null, new object[] { initTarget, dampedCenter });
        var westWpsAfter = (List<GeoPosition>)routeType.GetField("Waypoints", Members).GetValue(mWest.Route);
        Check(shiftFromInit >= 1.0 && shiftFromInit < 4.5 && leadBeyondFilt <= 1.35 && Near(westWpsAfter[0], trunkWp, 1e-6),
            "EMA damps sudden shift (" + shiftFromInit.ToString("0.00") + " nm), caps 25-min lead to 150s (" +
            leadBeyondFilt.ToString("0.00") + " nm), and preserves user trunk WP0 untouched");

        // 2. Elastic TOT (slip-later-only + straggler cap) + Closed-Form O(1) Outward Delay Dogleg + Anti-Flip Hysteresis + 95% Fuel Guard!
        var adapter2 = MockDynamicAdapterProxy.Create(plugin);
        adapter2.HasLiveTrack = true;
        var tgt2 = new GeoPosition(30.0, 15.0, 0);
        var tgt2MovedWest = (GeoPosition)offsetGeo.Invoke(null, new object[] { tgt2, 270.0, 25.0 });
        adapter2.TrackPos = tgt2MovedWest;
        adapter2.TrackSpeedKts = 28.0;
        adapter2.TrackCourseDeg = 270.0;

        object pkg2 = Activator.CreateInstance(pkgType, Members, null, new object[]
        {
            2, new object(), true, 20.0, tgt2, tgt2, 0.0, 0.0, 940.0, 100.0, adapter2
        }, null);
        var mClosing = new MockDynamicMissile
        {
            Id = 10,
            Pos = (GeoPosition)offsetGeo.Invoke(null, new object[] { tgt2, 270.0, 130.0 }),
            HeadingDeg = 90.0
        };
        var mStretched = new MockDynamicMissile
        {
            Id = 11,
            Pos = (GeoPosition)offsetGeo.Invoke(null, new object[] { tgt2, 90.0, 130.0 }),
            HeadingDeg = 270.0
        };
        var mShortFuel = new MockDynamicMissile
        {
            Id = 12,
            Pos = (GeoPosition)offsetGeo.Invoke(null, new object[] { tgt2, 270.0, 125.0 }),
            HeadingDeg = 90.0
        };
        mClosing.Route = Activator.CreateInstance(routeType, Members, null, new object[]
        {
            new List<GeoPosition> { (GeoPosition)offsetGeo.Invoke(null, new object[] { tgt2, 270.0, 20.0 }) },
            mClosing.Pos, 0, 940.0, 0, true, tgt2, 2, 270.0, 20.0, 0.0, true, false
        }, null);
        mStretched.Route = Activator.CreateInstance(routeType, Members, null, new object[]
        {
            new List<GeoPosition> { (GeoPosition)offsetGeo.Invoke(null, new object[] { tgt2, 90.0, 20.0 }) },
            mStretched.Pos, 0, 940.0, 0, true, tgt2, 2, 90.0, 20.0, 0.0, true, false
        }, null);
        mShortFuel.Route = Activator.CreateInstance(routeType, Members, null, new object[]
        {
            new List<GeoPosition> { (GeoPosition)offsetGeo.Invoke(null, new object[] { tgt2, 270.0, 20.0 }) },
            mShortFuel.Pos, 0, 940.0, 0, true, tgt2, 2, 270.0, 20.0, 0.0, true, false
        }, null);

        MethodInfo regAgent = pkgType.GetMethod("RegisterAgent", Members);
        regAgent.Invoke(pkg2, new object[] { mClosing, mClosing.Route, 270.0, false, 0.0, 0.0, 580f, 564f, mClosing.Pos, 0.0, false });
        regAgent.Invoke(pkg2, new object[] { mStretched, mStretched.Route, 90.0, false, 0.0, 0.0, 580f, 564f, mStretched.Pos, 0.0, false });
        regAgent.Invoke(pkg2, new object[] { mShortFuel, mShortFuel.Route, 270.0, false, 0.0, 0.0, 580f, 115f, mShortFuel.Pos, 0.0, false });

        pkgType.GetMethod("Tick", Members).Invoke(pkg2, new object[] { 112.5, 0.5f, 16 });
        pkgType.GetMethod("Tick", Members).Invoke(pkg2, new object[] { 125.0, 0.5f, 16 });
        pkgType.GetMethod("Tick", Members).Invoke(pkg2, new object[] { 137.5, 0.5f, 16 });

        double slippedTot = (double)pkgType.GetField("ConsensusTotSec", Members).GetValue(pkg2);
        Array agents2 = (Array)pkgType.GetField("Agents", Members).GetValue(pkg2);
        object closingAgent = agents2.GetValue(0);
        bool closingHasDogleg = (bool)agentType.GetField("HasDelayDogleg", Members).GetValue(closingAgent);
        sbyte closingSide1 = (sbyte)agentType.GetField("DoglegSideSign", Members).GetValue(closingAgent);
        var closingDoglegPt = (GeoPosition)agentType.GetField("CachedDoglegPoint", Members).GetValue(closingAgent);
        var center2 = (GeoPosition)pkgType.GetField("ActiveRingCenter", Members).GetValue(pkg2);
        double doglegDistFromCenter = (double)haversine.Invoke(null, new object[] { closingDoglegPt, center2 });
        var closingWps = (List<GeoPosition>)routeType.GetField("Waypoints", Members).GetValue(mClosing.Route);

        var shortWps = (List<GeoPosition>)routeType.GetField("Waypoints", Members).GetValue(mShortFuel.Route);
        double shortTotalNm = (double)mathType.GetMethod("ComputeTotalRouteNmi", Members).Invoke(null, new object[] { mShortFuel.Pos, shortWps, center2 });

        Check(slippedTot > 940.0 && slippedTot <= 1540.0 && closingHasDogleg && closingWps.Count == 2 &&
              doglegDistFromCenter > 20.0 && closingSide1 != 0 && shortTotalNm <= 115.0 * 0.96,
            "Elastic TOT slipped later (" + slippedTot.ToString("0") + "s), closing missile got outward O(1) delay dogleg (" +
            doglegDistFromCenter.ToString("0.0") + " nm from center), and 115nm fuel guard held (" + shortTotalNm.ToString("0.0") + " nm)");

        adapter2.TrackPos = (GeoPosition)offsetGeo.Invoke(null, new object[] { tgt2MovedWest, 180.0, 1.2 });
        pkgType.GetMethod("Tick", Members).Invoke(pkg2, new object[] { 150.0, 0.5f, 16 });
        sbyte closingSide2 = (sbyte)agentType.GetField("DoglegSideSign", Members).GetValue(((Array)pkgType.GetField("Agents", Members).GetValue(pkg2)).GetValue(0));
        Check(closingSide2 == closingSide1, "DelayDogleg anti-flip hysteresis kept locked outward side (" + closingSide2 + ")");

        // 3. Commit Line (< 2 nm / < 120 s) and Behind-the-Beam (dot < 0.2) -> TerminalSprint at 100% speed!
        var adapter3 = MockDynamicAdapterProxy.Create(plugin);
        adapter3.HasLiveTrack = true;
        var tgt3 = new GeoPosition(30.0, 15.0, 0);
        var tgt3Shift = (GeoPosition)offsetGeo.Invoke(null, new object[] { tgt3, 0.0, 5.0 });
        adapter3.TrackPos = tgt3Shift;
        adapter3.TrackSpeedKts = 20.0;
        adapter3.TrackCourseDeg = 0.0;

        object pkg3 = Activator.CreateInstance(pkgType, Members, null, new object[]
        {
            3, new object(), true, 20.0, tgt3, tgt3, 20.0, 0.0, 1000.0, 100.0, adapter3
        }, null);
        var entry3 = (GeoPosition)offsetGeo.Invoke(null, new object[] { tgt3Shift, 180.0, 20.0 });
        var mCommitDist = new MockDynamicMissile { Id = 20, Pos = (GeoPosition)offsetGeo.Invoke(null, new object[] { entry3, 180.0, 1.2 }), HeadingDeg = 0.0 };
        mCommitDist.Route = Activator.CreateInstance(routeType, Members, null, new object[]
        {
            new List<GeoPosition> { entry3 }, mCommitDist.Pos, 0, 1000.0, 0, true, tgt3, 3, 180.0, 20.0, 0.0, true, false
        }, null);
        var mBehind = new MockDynamicMissile { Id = 21, Pos = (GeoPosition)offsetGeo.Invoke(null, new object[] { entry3, 0.0, 8.0 }), HeadingDeg = 0.0 };
        mBehind.Route = Activator.CreateInstance(routeType, Members, null, new object[]
        {
            new List<GeoPosition> { entry3 }, mBehind.Pos, 0, 1000.0, 0, true, tgt3, 3, 180.0, 20.0, 0.0, true, false
        }, null);
        var mFarTurn = new MockDynamicMissile { Id = 22, Pos = (GeoPosition)offsetGeo.Invoke(null, new object[] { tgt3, 180.0, 120.0 }), HeadingDeg = 90.0 };
        mFarTurn.Route = Activator.CreateInstance(routeType, Members, null, new object[]
        {
            new List<GeoPosition> { entry3 }, mFarTurn.Pos, 0, 1000.0, 0, true, tgt3, 3, 180.0, 20.0, 0.0, true, false
        }, null);

        regAgent.Invoke(pkg3, new object[] { mCommitDist, mCommitDist.Route, 180.0, false, 0.0, 0.0, 580f, 564f, mCommitDist.Pos, 0.0, false });
        regAgent.Invoke(pkg3, new object[] { mBehind, mBehind.Route, 180.0, false, 0.0, 0.0, 580f, 564f, mBehind.Pos, 0.0, false });
        regAgent.Invoke(pkg3, new object[] { mFarTurn, mFarTurn.Route, 180.0, false, 0.0, 0.0, 580f, 564f, mFarTurn.Pos, 0.0, false });

        pkgType.GetMethod("Tick", Members).Invoke(pkg3, new object[] { 112.5, 0.5f, 16 });
        pkgType.GetMethod("Tick", Members).Invoke(pkg3, new object[] { 125.0, 0.5f, 16 });
        pkgType.GetMethod("Tick", Members).Invoke(pkg3, new object[] { 137.5, 0.5f, 16 });

        Array agents3 = (Array)pkgType.GetField("Agents", Members).GetValue(pkg3);
        byte phA = Convert.ToByte(agentType.GetField("Phase", Members).GetValue(agents3.GetValue(0)));
        byte phB = Convert.ToByte(agentType.GetField("Phase", Members).GetValue(agents3.GetValue(1)));
        byte phC = Convert.ToByte(agentType.GetField("Phase", Members).GetValue(agents3.GetValue(2)));
        bool sprintLockedA = (bool)routeType.GetField("TerminalSprintLocked", Members).GetValue(mCommitDist.Route);
        bool completedB = (bool)routeType.GetField("Completed", Members).GetValue(mBehind.Route);
        float sprintSpd = (float)resolveTot.Invoke(null, new object[] { mCommitDist.Route, mCommitDist.Pos, tgt3Shift, 138.0, 580f });
        Check(phA == 1 && phB == 1 && phC == 0 && sprintLockedA && completedB && Math.Abs(sprintSpd - 580f) < 0.01f,
            "Commit Line (<2 nm) and Behind-the-Beam (dot<0.2) switch to TerminalSprint at 100% speed while 100nm far missile stays MidCourse");

        // 4. 360-Missile Time-Sliced Push (16/frame -> exact 23 frames) & O(1) Swap-Back Dead-Missile Pruning!
        var adapter360 = MockDynamicAdapterProxy.Create(plugin);
        adapter360.HasLiveTrack = true;
        var tgt360 = new GeoPosition(30.0, 15.0, 0);
        adapter360.TrackPos = (GeoPosition)offsetGeo.Invoke(null, new object[] { tgt360, 90.0, 8.0 });
        adapter360.TrackSpeedKts = 25.0;
        adapter360.TrackCourseDeg = 90.0;

        object pkg360 = Activator.CreateInstance(pkgType, Members, null, new object[]
        {
            4, new object(), true, 20.0, tgt360, tgt360, 25.0, 90.0, 2000.0, 100.0, adapter360
        }, null);
        var mocks360 = new List<MockDynamicMissile>(360);
        for (int i = 0; i < 360; i++)
        {
            double brg = (i % 8) * 45.0;
            var pos = (GeoPosition)offsetGeo.Invoke(null, new object[] { tgt360, brg, 140.0 });
            var ip = (GeoPosition)offsetGeo.Invoke(null, new object[] { tgt360, brg, 20.0 });
            var mm = new MockDynamicMissile { Id = 1000 + i, Pos = pos, HeadingDeg = (brg + 180.0) % 360.0 };
            mm.Route = Activator.CreateInstance(routeType, Members, null, new object[]
            {
                new List<GeoPosition> { ip }, pos, 0, 2000.0, 0, true, tgt360, 4, brg, 20.0, (i % 8) * 4.0, true, false
            }, null);
            regAgent.Invoke(pkg360, new object[] { mm, mm.Route, brg, false, 0.0, 0.0, 580f, 564f, pos, (i % 8) * 4.0, false });
            mocks360.Add(mm);
        }

        int maxPerFrame = 0;
        int framesUsed = 0;
        int prevPushed = 0;
        for (int frame = 0; frame < 26; frame++)
        {
            pkgType.GetMethod("Tick", Members).Invoke(pkg360, new object[] { 112.5 + frame * 0.05, 0.05f, 16 });
            int nowPushed = adapter360.PushedCount;
            int delta = nowPushed - prevPushed;
            if (delta > maxPerFrame) maxPerFrame = delta;
            if (delta > 0) framesUsed++;
            prevPushed = nowPushed;
        }
        Check(adapter360.PushedCount == 360 && maxPerFrame == 16 && framesUsed == 23 && mocks360.All(x => x.PushCount == 1),
            "360-missile wave time-slices cleanly at <=16/frame across exact 23 frames (zero per-frame spike)");

        for (int i = 0; i < 180; i++) mocks360[i * 2].Alive = false;
        int pruned = (int)pkgType.GetMethod("PruneInactiveAgents", Members).Invoke(pkg360, null);
        int remCount = (int)pkgType.GetField("ActiveCount", Members).GetValue(pkg360);
        Check(pruned == 180 && remCount == 180 && adapter360.ReleasedCount == 180,
            "O(1) swap-back pruned 180 destroyed missiles and released all 180 visuals (remaining=" + remCount + ")");

        // 5. FULL CLOSED-LOOP 8-AXIS MOVING-FLEET DYNAMIC STRIKE SIMULATION (25 kt fleet executes 135-deg course reversal mid-flight!).
        var fleetStart = new GeoPosition(30.0, 15.0, 0);
        var adapterSim = MockDynamicAdapterProxy.Create(plugin);
        adapterSim.HasLiveTrack = true;
        adapterSim.TrackPos = fleetStart;
        adapterSim.TrackSpeedKts = 25.0;
        adapterSim.TrackCourseDeg = 90.0;

        double simT0 = 100.0;
        double cosLatSim = Math.Cos(fleetStart.Latitude * Math.PI / 180.0);
        Func<GeoPosition, Vector3> simToUnity = g =>
            new Vector3((float)((g.Longitude - fleetStart.Longitude) * 60.0 * cosLatSim * 27.55947132), 0f,
                        (float)((g.Latitude - fleetStart.Latitude) * 60.0 * 27.55947132));
        Func<Vector3, GeoPosition> simFromUnity = v =>
            new GeoPosition(fleetStart.Latitude + (v.z / 27.55947132) / 60.0,
                            fleetStart.Longitude + (v.x / 27.55947132) / (60.0 * cosLatSim), 0.0);

        double initTotSim = simT0 + (150.0 / (580.0 * 0.96)) * 3600.0;
        object pkgSim = Activator.CreateInstance(pkgType, Members, null, new object[]
        {
            5, new object(), true, 15.0, fleetStart, fleetStart, 25.0, 90.0, initTotSim, simT0, adapterSim
        }, null);
        AmmunitionParameters apSim = MakeMockAp(0.5f, 40f, 0f, 19f, 60f, 20f);
        var wave8 = new List<MockDynamicMissile>(8);
        var wavePos = new Vector3[8];
        var waveFwd = new Vector3[8];
        for (int i = 0; i < 8; i++)
        {
            double axisBrg = i * 45.0;
            var launchP = (GeoPosition)offsetGeo.Invoke(null, new object[] { fleetStart, axisBrg, 150.0 });
            var ipP = (GeoPosition)offsetGeo.Invoke(null, new object[] { fleetStart, axisBrg, 15.0 });
            var mm = new MockDynamicMissile { Id = 500 + i, Pos = launchP, HeadingDeg = (axisBrg + 180.0) % 360.0 };
            mm.Route = Activator.CreateInstance(routeType, Members, null, new object[]
            {
                new List<GeoPosition> { ipP }, launchP, 0, initTotSim, 0, true, fleetStart, 5, axisBrg, 15.0, 0.0, true, false
            }, null);
            regAgent.Invoke(pkgSim, new object[] { mm, mm.Route, axisBrg, false, 0.0, 0.0, 580f, 564f, launchP, 0.0, false });
            wave8.Add(mm);
            wavePos[i] = simToUnity(launchP);
            Vector3 toIp = simToUnity(ipP) - wavePos[i]; toIp.y = 0f;
            waveFwd[i] = toIp.normalized;
        }

        GeoPosition trueFleetPos = fleetStart;
        double trueFleetCourse = 90.0;
        const float dtSim = 0.5f;
        const float turnRadSim = 40f * (float)Math.PI / 180f * dtSim;
        float ktsToU = (float)mathType.GetField("KnotsToUnityPerSec", Members).GetValue(null);

        for (double t = simT0; t <= simT0 + 2000.0; t += dtSim)
        {
            if (t >= simT0 + 300.0) trueFleetCourse = 225.0;
            trueFleetPos = (GeoPosition)offsetGeo.Invoke(null, new object[] { trueFleetPos, trueFleetCourse, 25.0 * (dtSim / 3600.0) });
            adapterSim.TrackPos = trueFleetPos;
            adapterSim.TrackSpeedKts = 25.0;
            adapterSim.TrackCourseDeg = trueFleetCourse;

            pkgType.GetMethod("Tick", Members).Invoke(pkgSim, new object[] { t, dtSim, 16 });
            var curCenter = (GeoPosition)pkgType.GetField("ActiveRingCenter", Members).GetValue(pkgSim);

            bool allDone = true;
            for (int i = 0; i < 8; i++)
            {
                MockDynamicMissile mm = wave8[i];
                if (mm.Impacted) continue;
                allDone = false;
                mm.Pos = simFromUnity(wavePos[i]);
                mm.HeadingDeg = (Math.Atan2(waveFwd[i].x, waveFwd[i].z) * 180.0 / Math.PI + 360.0) % 360.0;

                bool completed = (bool)routeType.GetField("Completed", Members).GetValue(mm.Route);
                float spdKt = 580f;
                if (!completed)
                {
                    if (t - simT0 > 15.5)
                        spdKt = (float)resolveTot.Invoke(null, new object[] { mm.Route, mm.Pos, curCenter, t, 580f });
                    stepCore.Invoke(null, new object[]
                    {
                        mm.Route, apSim, wavePos[i], waveFwd[i], mm.Pos, curCenter, spdKt * ktsToU, t - simT0, t, simToUnity
                    });
                    completed = (bool)routeType.GetField("Completed", Members).GetValue(mm.Route);
                }

                Vector3 aimU = completed
                    ? simToUnity(trueFleetPos)
                    : (Vector3)routeType.GetField("CachedVirtualTargetUnity", Members).GetValue(mm.Route);
                Vector3 toAim = aimU - wavePos[i]; toAim.y = 0f;
                if (toAim.sqrMagnitude > 1e-4f) waveFwd[i] = RotateFlatTowards(waveFwd[i], toAim.normalized, turnRadSim);
                wavePos[i] += waveFwd[i] * (spdKt * ktsToU * dtSim);

                if (completed && Vector3.Distance(wavePos[i], simToUnity(trueFleetPos)) < 0.45f * 27.55947132f)
                {
                    mm.Impacted = true;
                    mm.Alive = false;
                    mm.ImpactTime = t;
                    mm.TerminalBearingDeg = (double)bearingDeg.Invoke(null, new object[] { trueFleetPos, mm.Pos });
                }
            }
            if (allDone) break;
        }

        double dynSpread = wave8.All(x => x.Impacted) ? (wave8.Max(x => x.ImpactTime) - wave8.Min(x => x.ImpactTime)) : 999.0;
        double fleetDriftNm = (double)haversine.Invoke(null, new object[] { fleetStart, trueFleetPos });
        Check(wave8.All(x => x.Impacted) && dynSpread < 18.0 && fleetDriftNm > 3.0,
            "Closed-loop DynamicStrikePackage 8-axis salvo tracked turning 25kt fleet (drift=" + fleetDriftNm.ToString("0.0") +
            " nm) and impacted simultaneously within " + dynSpread.ToString("0.0") + "s");

        // 6. Realistic Harpoon runtime checks: 84D/84L never throttle mid-course, and 84D air dogleg respects 3-WP cap!
        object harpoonRoute = Activator.CreateInstance(routeType, Members, null, new object[]
        {
            new List<GeoPosition> { ipWest }, mWest.Pos, 0, 9999.0, 0, false, GeoPosition.zero,
            0, 0.0, 0.0, 0.0, false, false
        }, null);
        float harpoonSpd = (float)resolveTot.Invoke(null, new object[] { harpoonRoute, mWest.Pos, initTarget, 200.0, 540f });
        Check(Math.Abs(harpoonSpd - 540f) < 0.01f,
            "Harpoon Block 1C/II (SupportsMidCourseThrottle=false) maintains fixed 100% cruise velocity (540 kt)");

        object agm84dAmmo = Activator.CreateInstance(ammoType, Members, null,
            new object[] { "usn_agm_84d", "AGM-84D Harpoon", 4, 118f, 3.5f, 540f, 8f, false, null }, null);
        Type ammoListT = typeof(List<>).MakeGenericType(ammoType);
        object dList = Activator.CreateInstance(ammoListT);
        ammoListT.GetMethod("Add").Invoke(dList, new object[] { agm84dAmmo });
        var farP = (GeoPosition)offsetGeo.Invoke(null, new object[] { initTarget, 180.0, 90.0 });
        var nearP = (GeoPosition)offsetGeo.Invoke(null, new object[] { initTarget, 180.0, 50.0 });
        object farAir = Activator.CreateInstance(launcherType, Members, null, new object[] { new object(), "F/A-18 Far", null, false, true, farP, dList }, null);
        object nearAir = Activator.CreateInstance(launcherType, Members, null, new object[] { new object(), "F/A-18 Near", null, false, true, nearP, dList }, null);
        Type ordListT = typeof(List<>).MakeGenericType(orderType);
        object hOrders = Activator.CreateInstance(ordListT);
        ordListT.GetMethod("Add").Invoke(hOrders, new object[] { Activator.CreateInstance(orderType, Members, null, new object[] { farAir, agm84dAmmo, 1 }, null) });
        ordListT.GetMethod("Add").Invoke(hOrders, new object[] { Activator.CreateInstance(orderType, Members, null, new object[] { nearAir, agm84dAmmo, 1 }, null) });

        var threeTrunk = new List<GeoPosition>
        {
            (GeoPosition)offsetGeo.Invoke(null, new object[] { initTarget, 180.0, 40.0 }),
            (GeoPosition)offsetGeo.Invoke(null, new object[] { initTarget, 175.0, 25.0 }),
            (GeoPosition)offsetGeo.Invoke(null, new object[] { initTarget, 180.0, 12.0 })
        };
        MethodInfo buildPlan6 = multiType.GetMethods(Members).First(m => m.Name == "BuildLaunchPlan" && m.GetParameters().Length == 6);
        object hPlan3 = buildPlan6.Invoke(null, new object[] { hOrders, threeTrunk, new List<List<GeoPosition>>(), initTarget, true, 100.0 });
        int hDoglegs3 = (int)hPlan3.GetType().GetField("AirDoglegCount", Members).GetValue(hPlan3);
        var hItems3 = (System.Collections.IList)hPlan3.GetType().GetField("Items", Members).GetValue(hPlan3);
        bool max3Held = hDoglegs3 == 0 &&
            ((List<GeoPosition>)hItems3[0].GetType().GetField("FullWaypoints", Members).GetValue(hItems3[0])).Count <= 3 &&
            ((List<GeoPosition>)hItems3[1].GetType().GetField("FullWaypoints", Members).GetValue(hItems3[1])).Count <= 3;
        Check(max3Held, "AGM-84D Air Dogleg Sync never exceeds 3-waypoint hardware cap when 3 trunk WPs exist");

        // 7. DynamicPackageManager save/load restoration merges reloaded missiles cleanly under the same PackageId!
        mgrType.GetMethod("ResetAll", Members).Invoke(null, null);
        object restored1 = mgrType.GetMethod("GetOrRestorePackage", Members).Invoke(null, new object[]
        {
            42, new object(), true, 20.0, initTarget, 1500.0, 200.0, adapter
        });
        object restored2 = mgrType.GetMethod("GetOrRestorePackage", Members).Invoke(null, new object[]
        {
            42, new object(), true, 20.0, initTarget, 1500.0, 200.0, adapter
        });
        Check(ReferenceEquals(restored1, restored2) &&
              (int)mgrType.GetProperty("ActivePackageCount", Members).GetValue(null, null) == 1,
            "DynamicPackageManager.GetOrRestorePackage deduplicates reloaded missiles into one shared package");
        mgrType.GetMethod("ResetAll", Members).Invoke(null, null);
    }

    private static void CheckLrasmTerminalHandoffGuards(Assembly plugin)
    {
        Type patchesType = plugin.GetType("MissileRoutePlanner.RouteGuidancePatches", true);
        MethodInfo yawErrMethod = patchesType.GetMethod("ComputeHorizontalYawErrorDeg", Members);
        MethodInfo holdMethod = patchesType.GetMethod("ShouldHoldPostHandoffStateChange", Members);
        MethodInfo minAltMethod = patchesType.GetMethod("ComputeSeaSkimMinAltUnity", Members);
        MethodInfo applyFloorMethod = patchesType.GetMethod("ApplySearchAltitudeFloor", Members);

        // 1. Horizontal yaw error math.
        float yaw0 = (float)yawErrMethod.Invoke(null, new object[] { Vector3.forward, Vector3.zero, new Vector3(0f, 5f, 100f) });
        float yaw90 = (float)yawErrMethod.Invoke(null, new object[] { Vector3.forward, Vector3.zero, new Vector3(100f, 0f, 0f) });
        float yaw180 = (float)yawErrMethod.Invoke(null, new object[] { Vector3.forward, Vector3.zero, new Vector3(0f, 0f, -100f) });
        Check(yaw0 < 0.1f && Math.Abs(yaw90 - 90f) < 0.1f && Math.Abs(yaw180 - 180f) < 0.1f,
            "ComputeHorizontalYawErrorDeg returns 0/90/180 deg accurately");

        // 2. LRASM (SeekerFOV=15, MaxTurnRate=40, SearchMode=Snake) post-handoff alignment & seeker dwell guards.
        Func<string, double, float, float, float, float, bool, bool, double, bool, bool> shouldHold =
            (st, el, yaw, dist, rate, fov, guided, active, age, echo) =>
                (bool)holdMethod.Invoke(null, new object[] { st, el, yaw, dist, rate, fov, guided, active, age, echo });

        Check(shouldHold("EnterSearchMode", 0.5, 85f, 15f, 40f, 15f, true, true, 0.5, false),
            "EnterSearchMode is held while LRASM is still 85 deg off-axis after IP turn");
        Check(!shouldHold("EnterSearchMode", 0.5, 85f, 15f, 40f, 15f, true, true, 0.5, true),
            "EnterSearchMode releases immediately once seeker locks a target echo");
        Check(shouldHold("EnterSearchMode", 1.5, 3f, 15f, 40f, 15f, true, true, 0.1, false),
            "EnterSearchMode holds for 0.5s seeker scan dwell right after seeker activates");
        Check(shouldHold("EnterSearchMode", 40.0, 2f, 18.9f, 40f, 15f, true, true, 0.1, false),
            "EnterSearchMode still gives 0.5s seeker scan dwell when IP was outside TerminalApproachDist");
        Check(!shouldHold("EnterSearchMode", 2.0, 3f, 15f, 40f, 15f, true, true, 0.6, false),
            "EnterSearchMode releases once aligned within FOV (3 <= 6 deg) and seeker has scanned >= 0.5s");
        Check(!shouldHold("EnterSearchMode", 6.5, 85f, 15f, 40f, 15f, true, true, 6.5, false),
            "EnterSearchMode releases at maxAlignSec safety timeout (6.0s for 40 deg/s LRASM)");
        Check(!shouldHold("EnterSearchMode", 0.1, 85f, 1.2f, 40f, 15f, true, true, 0.1, false),
            "EnterSearchMode never holds when already within 1.5 nm of aimpoint");

        // 3. TerminalApproach guard protects slow-turning missiles from 5s yaw-loss self-destruct without delaying normal runs.
        Check(shouldHold("TerminalApproach", 1.0, 60f, 10f, 16f, 20f, true, true, 1.0, false),
            "TerminalApproach holds briefly while missile is severely off-axis (>25 deg)");
        Check(!shouldHold("TerminalApproach", 1.0, 15f, 10f, 16f, 20f, true, true, 1.0, false),
            "TerminalApproach proceeds immediately once within 25 deg of target");
        Check(!shouldHold("SelfDestruct", 0.1, 120f, 15f, 16f, 15f, true, false, 0.0, false) &&
              !shouldHold("Debris", 0.1, 120f, 15f, 16f, 15f, true, false, 0.0, false),
            "non-terminal states (SelfDestruct, Debris) are never blocked");

        // 4. Sea-skimming search altitude floor prevents PerformSnakeSearch 3003 ft pop-up without mutating shared master AP.
        const float FeetToUnity = 0.00453571f;
        var lrasmAp = MakeMockAp(3.5f, 40f, 0f, 19f, 60f, 100f);
        lrasmAp._maxLoftAltUnity = 3000f * FeetToUnity;
        lrasmAp._currentMinFlightAltUnity = 3000f * FeetToUnity;
        lrasmAp._seaSkimmingAltUnity = 20f * FeetToUnity;
        lrasmAp._finalFlightPhaseAltUnity = 20f * FeetToUnity;
        lrasmAp._terminalAltUnity = 20f * FeetToUnity;

        float expectedMin = 20f * FeetToUnity;
        float computedMin = (float)minAltMethod.Invoke(null, new object[] { lrasmAp });
        Check(Math.Abs(computedMin - expectedMin) < 1e-5f,
            "ComputeSeaSkimMinAltUnity resolves LRASM sea-skimming floor (20 ft)");

        PropertyInfo sharedProp = typeof(AmmunitionParameters).GetProperty("IsSharedMaster", Members);
        sharedProp.SetValue(lrasmAp, true, null);
        bool mutatedShared = (bool)applyFloorMethod.Invoke(null, new object[] { lrasmAp });
        Check(!mutatedShared && Math.Abs(lrasmAp._currentMinFlightAltUnity - 3000f * FeetToUnity) < 1e-5f,
            "ApplySearchAltitudeFloor never mutates shared master AmmunitionParameters");

        sharedProp.SetValue(lrasmAp, false, null);
        bool loweredClone = (bool)applyFloorMethod.Invoke(null, new object[] { lrasmAp });
        Check(loweredClone && Math.Abs(lrasmAp._currentMinFlightAltUnity - expectedMin) < 1e-5f,
            "ApplySearchAltitudeFloor lowers per-missile LRASM _currentMinFlightAltUnity from 3000 ft to 20 ft");
    }

    private static void CheckLargeWavePerformanceGuards(Assembly plugin)
    {
        Type routeType = plugin.GetType("MissileRoutePlanner.ActiveMissileRoute", true);
        Type patchesType = plugin.GetType("MissileRoutePlanner.RouteGuidancePatches", true);
        Type surfaceType = plugin.GetType("MissileRoutePlanner.PlannerSurface", true);
        Type catalogType = plugin.GetType("MissileRoutePlanner.TomahawkCatalog", true);

        // 0. Verify B-1B Dingtools LRASM & JASSM-ER IDs are recognized as supported air strike ammo.
        MethodInfo isAirAmmo = catalogType.GetMethod("IsSupportedAirAmmoId", Members);
        Check((bool)isAirAmmo.Invoke(null, new object[] { "dts_agm-158c-3" }) &&
              (bool)isAirAmmo.Invoke(null, new object[] { "dts_agm-158b-2" }),
            "B-1B LRASM-ER (dts_agm-158c-3) and JASSM-ER (dts_agm-158b-2) match supported air ammo");

        // 1. Adaptive active-missile overlay refresh throttling tiers.
        MethodInfo refreshMs = surfaceType.GetMethod("ComputeActiveRefreshIntervalMs", Members);
        int ms0 = (int)refreshMs.Invoke(null, new object[] { 0 });
        int ms40 = (int)refreshMs.Invoke(null, new object[] { 40 });
        int ms80 = (int)refreshMs.Invoke(null, new object[] { 80 });
        int ms360 = (int)refreshMs.Invoke(null, new object[] { 360 });
        Check(ms0 == 250 && ms40 == 250 && ms80 == 450 && ms360 == 800,
            "ComputeActiveRefreshIntervalMs scales cleanly (<=40:250ms, <=120:450ms, 360:800ms)");

        // 2. StepRouteCoreAtTime tail-distance caching (hit within 0.5s, invalidate on target move / WP advance / timeout).
        MethodInfo stepWithTime = patchesType.GetMethod("StepRouteCoreAtTime", Members);
        MethodInfo resolveTot = patchesType.GetMethod("ResolveTotCruiseSpeedKnots", Members);

        var start = new GeoPosition(30.0, 15.0, 0);
        var wp1 = new GeoPosition(30.5, 15.0, 0);
        var wp2 = new GeoPosition(31.0, 15.5, 0);
        var target = new GeoPosition(31.5, 16.0, 0);
        var movedTarget = new GeoPosition(31.52, 16.02, 0);
        double cosRef = Math.Cos(30.5 * Math.PI / 180.0);
        Func<GeoPosition, Vector3> toUnity = g =>
            new Vector3((float)((g.Longitude - 15.0) * 60.0 * cosRef * 27.55947132), 0f,
                        (float)((g.Latitude - 30.0) * 60.0 * 27.55947132));

        var ap = MakeMockAp(5f, 30f, 0f, 14f, 0f, 15f);
        object route = Activator.CreateInstance(routeType, Members, null,
            new object[] { new List<GeoPosition> { wp1, wp2 }, start, 0, 1200.0 }, null);

        stepWithTime.Invoke(null, new object[]
        {
            route, ap, toUnity(start), Vector3.forward, start, target, 4.5f, 20.0, 100.0, toUnity
        });
        double tail1 = (double)routeType.GetField("CachedTailNmi", Members).GetValue(route);
        double ts1 = (double)routeType.GetField("CachedTailSimTime", Members).GetValue(route);
        Check(tail1 > 50.0 && Math.Abs(ts1 - 100.0) < 1e-6,
            "StepRouteCore populates CachedTailNmi on first evaluation (" + tail1.ToString("0.0") + " nm)");

        // Within 0.5s with same target -> reuses cached tail timestamp (zero redundant Haversine on downstream WPs).
        stepWithTime.Invoke(null, new object[]
        {
            route, ap, toUnity(start) + Vector3.forward * 2f, Vector3.forward, start, target, 4.5f, 20.2, 100.2, toUnity
        });
        double ts2 = (double)routeType.GetField("CachedTailSimTime", Members).GetValue(route);
        Check(Math.Abs(ts2 - 100.0) < 1e-6,
            "StepRouteCore reuses CachedTailNmi within 0.5s window");

        // Target moves > 1e-4 deg -> immediately refreshes tail cache.
        stepWithTime.Invoke(null, new object[]
        {
            route, ap, toUnity(start) + Vector3.forward * 4f, Vector3.forward, start, movedTarget, 4.5f, 20.3, 100.3, toUnity
        });
        double ts3 = (double)routeType.GetField("CachedTailSimTime", Members).GetValue(route);
        double tail3 = (double)routeType.GetField("CachedTailNmi", Members).GetValue(route);
        Check(Math.Abs(ts3 - 100.3) < 1e-6 && Math.Abs(tail3 - tail1) > 0.5,
            "StepRouteCore invalidates tail cache immediately when moving target shifts");

        // 3. ResolveTotCruiseSpeedKnots caches speed for 0.5s and refreshes after 0.5s or WP advance.
        float spd1 = (float)resolveTot.Invoke(null, new object[] { route, start, target, 100.0, 500f });
        double spdTs1 = (double)routeType.GetField("LastTotSpeedSimTime", Members).GetValue(route);
        float spd2 = (float)resolveTot.Invoke(null, new object[] { route, start, target, 100.25, 500f });
        double spdTs2 = (double)routeType.GetField("LastTotSpeedSimTime", Members).GetValue(route);
        float spd3 = (float)resolveTot.Invoke(null, new object[] { route, start, target, 100.60, 500f });
        double spdTs3 = (double)routeType.GetField("LastTotSpeedSimTime", Members).GetValue(route);
        Check(spd1 >= 425f && spd1 <= 500f && Math.Abs(spd1 - spd2) < 1e-5f &&
              Math.Abs(spdTs1 - 100.0) < 1e-6 && Math.Abs(spdTs2 - 100.0) < 1e-6 &&
              Math.Abs(spdTs3 - 100.60) < 1e-6 && spd3 >= 425f && spd3 <= 500f,
            "ResolveTotCruiseSpeedKnots caches within 0.5s and refreshes after interval");

        // 4. BuildDisplayPolylineReuse reuses the exact same List<GeoPosition> without mutating game pooled list.
        MethodInfo buildReuse = patchesType.GetMethod("BuildDisplayPolylineReuse", Members);
        var pooled = new List<GeoPosition> { start, target };
        var reused1 = (List<GeoPosition>)buildReuse.Invoke(null, new object[] { pooled, route });
        var reused2 = (List<GeoPosition>)buildReuse.Invoke(null, new object[] { pooled, route });
        Check(ReferenceEquals(reused1, reused2) && !ReferenceEquals(reused1, pooled) &&
              pooled.Count == 2 && reused2.Count == 4 && Near(reused2[1], wp1),
            "BuildDisplayPolylineReuse reuses per-route scratch list with zero per-frame allocations");
    }

    private static void CheckPolylineNonMutation(Assembly plugin)
    {
        Type activeRouteType = plugin.GetType("MissileRoutePlanner.ActiveMissileRoute", true);
        Type patchesType = plugin.GetType("MissileRoutePlanner.RouteGuidancePatches", true);
        MethodInfo build = patchesType.GetMethod("BuildDisplayPolyline", Members);

        var start = new GeoPosition(30, 15, 0);
        var wp1 = new GeoPosition(30.5, 15.5, 0);
        var wp2 = new GeoPosition(31.0, 16.0, 0);
        var end = new GeoPosition(31.5, 15.2, 0);
        var pooled = new List<GeoPosition> { start, end };
        object route = Activator.CreateInstance(activeRouteType, Members, null,
            new object[] { new List<GeoPosition> { wp1, wp2 }, start, 0 }, null);

        var poly = (List<GeoPosition>)build.Invoke(null, new object[] { pooled, route });
        Check(pooled.Count == 2 && Near(pooled[0], start) && Near(pooled[1], end),
            "pooled 2-point Swapping list is never mutated");
        Check(poly.Count == 4 && Near(poly[0], start) && Near(poly[1], wp1) && Near(poly[2], wp2) && Near(poly[3], end),
            "display polyline expands to [missile, WP1, WP2, target]");

        activeRouteType.GetField("CurrentIndex", Members).SetValue(route, 1);
        var poly2 = (List<GeoPosition>)build.Invoke(null, new object[] { pooled, route });
        Check(poly2.Count == 3 && Near(poly2[1], wp2),
            "display polyline drops passed WP1 and shows remaining leg");
    }

    private static void CheckAutoTotAndSatcomInterop(Assembly plugin, string autoTotDll, string satcomDll)
    {
        Type interop = plugin.GetType("MissileRoutePlanner.AutoTotInterop", true);
        MethodInfo reset = interop.GetMethod("ResetProbesForTests", Members);

        if (File.Exists(autoTotDll))
        {
            Assembly atAsm = Assembly.LoadFrom(autoTotDll);
            reset.Invoke(null, null);
            bool hasBypass = (bool)interop.GetProperty("HasAutoTotBypass", Members).GetValue(null, null);
            Check(hasBypass, "AutoTOT.InsertEngageTask_Patch.Bypass resolved against installed AutoTOT.dll");

            FieldInfo bypassField = atAsm.GetType("AutoTOT.InsertEngageTask_Patch", true).GetField("Bypass", Members);
            bypassField.SetValue(null, false);
            bool insideState = false;
            MethodInfo runAction = interop.GetMethods(Members).First(m => m.Name == "RunBypassingAutoTot" && !m.IsGenericMethod);
            runAction.Invoke(null, new object[]
            {
                (Action)delegate { insideState = (bool)bypassField.GetValue(null); }
            });
            Check(insideState && !(bool)bypassField.GetValue(null),
                "RunBypassingAutoTot sets Bypass=true inside call and restores false afterwards");

            bool threw = false;
            try
            {
                runAction.Invoke(null, new object[]
                {
                    (Action)delegate { throw new InvalidOperationException("boom"); }
                });
            }
            catch (TargetInvocationException) { threw = true; }
            Check(threw && !(bool)bypassField.GetValue(null),
                "RunBypassingAutoTot restores Bypass=false even when inner action throws");
        }

        if (File.Exists(satcomDll))
        {
            Assembly.LoadFrom(satcomDll);
            reset.Invoke(null, null);
            bool hasSatcom = (bool)interop.GetProperty("HasSatcomProbe", Members).GetValue(null, null);
            Check(hasSatcom, "SATCOMRuntime probe resolved against installed SATCOM.dll");
        }
    }

    private sealed class MockLrasmMissile
    {
        public bool Alive = true;
        public bool SeekerActive;
        public bool Spoofed;
        public bool IntendedTargetDead;
        public GeoPosition Pos;
        public double HeadingDeg;
        public object AssignedTarget;
        public int PushCount;
        public int ClearDeadCount;
    }

    private sealed class MockWarship
    {
        public string Name;
        public bool Alive = true;
        public bool Sinking;
        public GeoPosition Pos;
        public double Weight;
    }

    private class MockLrasmWdlProxy : DispatchProxy
    {
        public List<MockWarship> DetectedShips = new List<MockWarship>();
        public Type CandidateType;

        public static object Create(Assembly plugin, out MockLrasmWdlProxy proxy)
        {
            Type iface = plugin.GetType("MissileRoutePlanner.ILrasmWdlAdapter", true);
            MethodInfo create = typeof(DispatchProxy).GetMethods(BindingFlags.Public | BindingFlags.Static)
                .First(m => m.Name == "Create" && m.IsGenericMethodDefinition && m.GetGenericArguments().Length == 2)
                .MakeGenericMethod(iface, typeof(MockLrasmWdlProxy));
            object instance = create.Invoke(null, null);
            proxy = (MockLrasmWdlProxy)instance;
            proxy.CandidateType = plugin.GetType("MissileRoutePlanner.LrasmCandidateTarget", true);
            return instance;
        }

        protected override object Invoke(MethodInfo targetMethod, object[] args)
        {
            switch (targetMethod.Name)
            {
                case "IsMissileAlive":
                    return args[0] is MockLrasmMissile m1 && m1.Alive;
                case "IsSeekerActive":
                    return args[0] is MockLrasmMissile m1b && m1b.SeekerActive;
                case "IsSpoofedByCountermeasure":
                    return args[0] is MockLrasmMissile m2 && m2.Spoofed;
                case "IsCurrentIntendedTargetDead":
                    return args[0] is MockLrasmMissile m2b && m2b.IntendedTargetDead;
                case "GetMissileGeo":
                    return args[0] is MockLrasmMissile m3 ? m3.Pos : GeoPosition.zero;
                case "GetMissileHeadingDeg":
                    return args[0] is MockLrasmMissile m4 ? m4.HeadingDeg : 0.0;
                case "IsTargetValidLiveWarship":
                    return args[0] is MockWarship w1 && w1.Alive && !w1.Sinking;
                case "ComputeTargetWeight":
                    return args[0] is MockWarship w2 ? w2.Weight : 1.0;
                case "CollectDetectedTargets":
                {
                    var outList = (System.Collections.IList)args[4];
                    outList.Clear();
                    foreach (var s in DetectedShips)
                    {
                        if (!s.Alive || s.Sinking) continue;
                        object c = Activator.CreateInstance(CandidateType);
                        CandidateType.GetField("TargetHandle", Members).SetValue(c, s);
                        CandidateType.GetField("Position", Members).SetValue(c, s.Pos);
                        CandidateType.GetField("VelocityUnity", Members).SetValue(c, Vector3.zero);
                        CandidateType.GetField("PriorityWeight", Members).SetValue(c, s.Weight);
                        CandidateType.GetField("AssignedCount", Members).SetValue(c, 0);
                        outList.Add(c);
                    }
                    return null;
                }
                case "PushTargetAssignment":
                {
                    if (args[0] is MockLrasmMissile m5)
                    {
                        m5.AssignedTarget = args[1];
                        m5.IntendedTargetDead = false;
                        m5.PushCount++;
                    }
                    return null;
                }
                case "ClearDeadTarget":
                {
                    if (args[0] is MockLrasmMissile m6)
                    {
                        m6.AssignedTarget = null;
                        m6.IntendedTargetDead = false;
                        m6.ClearDeadCount++;
                    }
                    return null;
                }
                default:
                    return null;
            }
        }
    }

    private static void CheckLrasmCooperativeAllocator(Assembly plugin)
    {
        Type catalog = plugin.GetType("MissileRoutePlanner.TomahawkCatalog", true);
        Type alloc = plugin.GetType("MissileRoutePlanner.LrasmCooperativeAllocator", true);
        Type liveAdapter = plugin.GetType("MissileRoutePlanner.LiveLrasmWdlAdapter", true);
        Type routeType = plugin.GetType("MissileRoutePlanner.ActiveMissileRoute", true);
        Type mathType = plugin.GetType("MissileRoutePlanner.RouteMath", true);

        MethodInfo isLrasm = catalog.GetMethod("IsLrasmAmmoId", Members);
        MethodInfo calcWeight = liveAdapter.GetMethod("ComputePriorityWeightCore", Members);
        MethodInfo offsetGeo = mathType.GetMethod("OffsetGeo", Members);
        MethodInfo bearingDeg = mathType.GetMethod("BearingDeg", Members);

        // 1. LRASM-only exclusivity filter.
        Check((bool)isLrasm.Invoke(null, new object[] { "usn_agm_158c" }) &&
              (bool)isLrasm.Invoke(null, new object[] { "usn_rgm_158c" }) &&
              (bool)isLrasm.Invoke(null, new object[] { "agm-158c" }) &&
              (bool)isLrasm.Invoke(null, new object[] { "rgm-158c" }),
            "IsLrasmAmmoId matches AGM-158C and RGM-158C LRASM variants");
        Check(!(bool)isLrasm.Invoke(null, new object[] { "usn_rgm_109e" }) &&
              !(bool)isLrasm.Invoke(null, new object[] { "usn_rgm_109e5" }) &&
              !(bool)isLrasm.Invoke(null, new object[] { "usn_rgm_184a" }) &&
              !(bool)isLrasm.Invoke(null, new object[] { "usn_agm_84k" }) &&
              !(bool)isLrasm.Invoke(null, new object[] { "usn_agm_84n" }) &&
              !(bool)isLrasm.Invoke(null, new object[] { "usn_agm_158a" }),
            "IsLrasmAmmoId strictly excludes MST, TLAM, NSM, SLAM-ER, Harpoon 84N, and land-attack JASSM 158A");

        // 2. High-value target priority weighting (CVN > CGN > DDG > FFG, damaged tapers down).
        double wCvn = (double)calcWeight.Invoke(null, new object[] { 16f, 100000f, true, false, 100f });
        double wCg = (double)calcWeight.Invoke(null, new object[] { 14f, 11500f, false, true, 100f });
        double wDdg = (double)calcWeight.Invoke(null, new object[] { 10f, 7500f, false, false, 100f });
        double wFfg = (double)calcWeight.Invoke(null, new object[] { 2f, 1320f, false, false, 100f });
        double wCvnDamaged = (double)calcWeight.Invoke(null, new object[] { 16f, 100000f, true, false, 20f });
        Check(wCvn > wCg && wCg > wDdg && wDdg > wFfg && wCvnDamaged < wCvn * 0.7,
            "LRASM ATR weights rank CVN > CG > DDG > FFG and taper heavily damaged ships");

        // 3. Cooperative allocation of 16 LRASMs from 8 axes vs 4-ship CSG (CVN + 2 DDGs + FFG),
        //    all initially aimed at DDG1 — verifies zero single-target pile-on, HVU weighting, and mid-course protection!
        alloc.GetMethod("ResetAll", Members).Invoke(null, null);
        MockLrasmWdlProxy proxy;
        object adapter = MockLrasmWdlProxy.Create(plugin, out proxy);

        GeoPosition fleetCenter = new GeoPosition(30.0, 15.0, 0.0);
        var shipCvn = new MockWarship { Name = "CVN", Pos = fleetCenter, Weight = wCvn };
        var shipDdg1 = new MockWarship { Name = "DDG1", Pos = (GeoPosition)offsetGeo.Invoke(null, new object[] { fleetCenter, 45.0, 2.0 }), Weight = wDdg };
        var shipDdg2 = new MockWarship { Name = "DDG2", Pos = (GeoPosition)offsetGeo.Invoke(null, new object[] { fleetCenter, 225.0, 2.0 }), Weight = wDdg };
        var shipFfg = new MockWarship { Name = "FFG", Pos = (GeoPosition)offsetGeo.Invoke(null, new object[] { fleetCenter, 135.0, 2.2 }), Weight = wFfg };
        var shipFarOtherTheater = new MockWarship { Name = "FarShip", Pos = (GeoPosition)offsetGeo.Invoke(null, new object[] { fleetCenter, 90.0, 95.0 }), Weight = wCvn };
        proxy.DetectedShips.AddRange(new[] { shipCvn, shipDdg1, shipDdg2, shipFfg, shipFarOtherTheater });

        MethodInfo register = alloc.GetMethod("RegisterMissile", Members);
        MethodInfo notifyTerm = alloc.GetMethod("NotifyTerminalSprintEntered", Members);
        MethodInfo tick = alloc.GetMethod("Tick", Members);

        var missiles = new List<MockLrasmMissile>();
        var routes = new List<object>();
        for (int i = 0; i < 16; i++)
        {
            double brgFromFleet = (i % 8) * 45.0;
            GeoPosition mPos = (GeoPosition)offsetGeo.Invoke(null, new object[] { fleetCenter, brgFromFleet, 16.0 });
            double hdgToFleet = (double)bearingDeg.Invoke(null, new object[] { mPos, fleetCenter });
            var m = new MockLrasmMissile { Pos = mPos, HeadingDeg = hdgToFleet };
            object r = Activator.CreateInstance(routeType, Members, null, new object[]
            {
                new List<GeoPosition> { mPos }, mPos, 0, 0.0, 0, true, fleetCenter,
                0, brgFromFleet, 16.0, 0.0, true, false, true
            }, null);
            missiles.Add(m);
            routes.Add(r);
            register.Invoke(null, new object[] { m, r, shipDdg1, fleetCenter });
        }

        // Still in MidCourse -> allocator must NOT divert missiles before Commit Line!
        int pushedMid = (int)tick.Invoke(null, new object[] { 10.0, 0.5f, adapter });
        Check(pushedMid == 0 && missiles.All(x => x.AssignedTarget == null),
            "LRASM WDL does not divert missiles during MidCourse before entering TerminalSprint");

        // Enter TerminalSprint on all 16 missiles; also verify x0 pause (simDelta=0) does zero work.
        for (int i = 0; i < 16; i++)
        {
            routeType.GetField("Completed", Members).SetValue(routes[i], true);
            notifyTerm.Invoke(null, new object[] { missiles[i] });
        }
        int pausedPush = (int)tick.Invoke(null, new object[] { 10.5, 0.0f, adapter });
        Check(pausedPush == 0, "LRASM WDL respects x0 pause (simDelta=0 does zero work)");

        int pushedTerm = (int)tick.Invoke(null, new object[] { 10.5, 0.5f, adapter });
        int onCvn = missiles.Count(x => ReferenceEquals(x.AssignedTarget, shipCvn));
        int onDdg1 = missiles.Count(x => ReferenceEquals(x.AssignedTarget, shipDdg1));
        int onDdg2 = missiles.Count(x => ReferenceEquals(x.AssignedTarget, shipDdg2));
        int onFfg = missiles.Count(x => ReferenceEquals(x.AssignedTarget, shipFfg));
        int onFar = missiles.Count(x => ReferenceEquals(x.AssignedTarget, shipFarOtherTheater));
        Check(pushedTerm == 16 && onCvn > 0 && onDdg1 > 0 && onDdg2 > 0 && onFfg > 0 && onFar == 0,
            string.Format("16 LRASMs cooperatively distribute across all 4 fleet warships (CVN={0}, DDG1={1}, DDG2={2}, FFG={3}) and ignore 95nm distant theater",
                onCvn, onDdg1, onDdg2, onFfg));
        Check(onCvn > onFfg && onCvn >= onDdg2,
            string.Format("LRASM HVU weighting allocates largest share to Carrier (CVN={0} > FFG={1})", onCvn, onFfg));

        // 4. Chaff spoofing protection + Commit Impact Lock (<2.5 nm) + Sinking BDA reallocation!
        var cvnMissiles = missiles.Where(x => ReferenceEquals(x.AssignedTarget, shipCvn)).ToList();
        var ddg1Missiles = missiles.Where(x => ReferenceEquals(x.AssignedTarget, shipDdg1)).ToList();
        MockLrasmMissile chaffed = cvnMissiles[0];
        chaffed.Spoofed = true;
        int chaffPushBefore = chaffed.PushCount;

        MockLrasmMissile closeLocked = ddg1Missiles[0];
        closeLocked.Pos = (GeoPosition)offsetGeo.Invoke(null, new object[] { shipDdg1.Pos, 180.0, 1.8 });
        closeLocked.HeadingDeg = (double)bearingDeg.Invoke(null, new object[] { closeLocked.Pos, shipDdg1.Pos });

        // Carrier starts sinking -> all non-spoofed LRASMs targeting CVN immediately retask to live escorts!
        shipCvn.Sinking = true;
        int retasked = (int)tick.Invoke(null, new object[] { 12.5, 0.5f, adapter });
        int remainingOnCvn = missiles.Count(x => !x.Spoofed && ReferenceEquals(x.AssignedTarget, shipCvn));
        Check(retasked >= cvnMissiles.Count - 1 && remainingOnCvn == 0,
            "when Carrier starts sinking, all non-spoofed LRASMs targeting it immediately reallocate via WDL (retasked=" + retasked + ")");
        Check(chaffed.PushCount == chaffPushBefore,
            "chaff-spoofed LRASM is never pulled off its decoy by WDL (preserves native ECCM)");
        Check(ReferenceEquals(closeLocked.AssignedTarget, shipDdg1),
            "LRASM inside 2.5 nm impact commit lock stays committed to its live target");

        // 5. Behind-the-beam safety guard: missile flying AWAY from all ships (>90 deg off-boresight) is NOT assigned.
        var behindMissile = new MockLrasmMissile
        {
            Pos = (GeoPosition)offsetGeo.Invoke(null, new object[] { fleetCenter, 0.0, 10.0 }),
            HeadingDeg = 0.0 // flying North, away from fleet to the South (180 deg off!)
        };
        register.Invoke(null, new object[] { behindMissile, null, null, fleetCenter });
        tick.Invoke(null, new object[] { 14.5, 0.5f, adapter });
        Check(behindMissile.AssignedTarget == null,
            "behind-the-beam guard prevents assigning targets >85 deg off-boresight (avoids TerminalApproach self-destruct)");

        // 6. 360-missile massive wave distribution + O(1) swap-back pruning.
        alloc.GetMethod("ResetAll", Members).Invoke(null, null);
        proxy.DetectedShips.Clear();
        var nineShips = new List<MockWarship>();
        for (int s = 0; s < 9; s++)
        {
            GeoPosition sp = (GeoPosition)offsetGeo.Invoke(null, new object[] { fleetCenter, s * 40.0, 2.5 });
            nineShips.Add(new MockWarship { Name = "S" + s, Pos = sp, Weight = s == 0 ? wCvn : wDdg });
        }
        proxy.DetectedShips.AddRange(nineShips);
        var wave360 = new List<MockLrasmMissile>(360);
        for (int i = 0; i < 360; i++)
        {
            double brg = (i % 8) * 45.0;
            GeoPosition mp = (GeoPosition)offsetGeo.Invoke(null, new object[] { fleetCenter, brg, 18.0 });
            var m = new MockLrasmMissile { Pos = mp, HeadingDeg = (double)bearingDeg.Invoke(null, new object[] { mp, fleetCenter }) };
            wave360.Add(m);
            register.Invoke(null, new object[] { m, null, nineShips[0], fleetCenter });
        }
        int pushed360 = (int)tick.Invoke(null, new object[] { 50.0, 0.5f, adapter });
        bool allNineCovered = nineShips.All(s => wave360.Any(m => ReferenceEquals(m.AssignedTarget, s)));
        int count0 = wave360.Count(m => ReferenceEquals(m.AssignedTarget, nineShips[0]));
        int countOtherMax = nineShips.Skip(1).Max(s => wave360.Count(m => ReferenceEquals(m.AssignedTarget, s)));
        Check(pushed360 == 360 && allNineCovered && count0 > countOtherMax,
            string.Format("360-LRASM massive salvo spreads cleanly across all 9 warships (CVN={0}, maxEscort={1})", count0, countOtherMax));

        for (int i = 0; i < 180; i++) wave360[i].Alive = false;
        tick.Invoke(null, new object[] { 52.0, 0.5f, adapter });
        int activeAfterPrune = (int)alloc.GetProperty("ActiveCount", Members).GetValue(null, null);
        Check(activeAfterPrune == 180,
            "O(1) swap-back pruning removes 180 destroyed LRASMs cleanly (remaining ActiveCount=180)");

        // 7. Seeker dead-ship & non-hostile rejection core (SeekerBase.isValidTarget postfix) preserves native chaff!
        MethodInfo rejectCore = alloc.GetMethod("ShouldRejectSeekerTargetCore", Members);
        Check((bool)rejectCore.Invoke(null, new object[] { true, false, true, true, false }) &&
              (bool)rejectCore.Invoke(null, new object[] { true, false, false, true, false }) &&
              !(bool)rejectCore.Invoke(null, new object[] { true, false, false, true, true }) &&
              !(bool)rejectCore.Invoke(null, new object[] { true, true, false, false, false }) &&
              !(bool)rejectCore.Invoke(null, new object[] { false, false, true, true, false }),
            "SeekerBase.isValidTarget filter rejects destroyed/sinking hulls and non-hostile vessels for ATR-Auto LRASM while preserving chaff and non-LRASM/ATR-Focus");

        // 8. 0-WP direct LRASM launch: binds cleanly via RouteRegistry, waits at 180 nm, activates inside 42 nm,
        //    reports recent assignment age for EnterSearchMode hold, and clears dead intended targets when none live ahead!
        alloc.GetMethod("ResetAll", Members).Invoke(null, null);
        proxy.DetectedShips.Clear();
        var liveEscort = new MockWarship { Name = "DDG-Live", Pos = fleetCenter, Weight = wDdg };
        proxy.DetectedShips.Add(liveEscort);

        var zeroWpFarPos = (GeoPosition)offsetGeo.Invoke(null, new object[] { fleetCenter, 180.0, 180.0 });
        var zeroWpClosePos = (GeoPosition)offsetGeo.Invoke(null, new object[] { fleetCenter, 180.0, 36.0 });
        var zeroWpMissile = new MockLrasmMissile
        {
            Pos = zeroWpFarPos,
            HeadingDeg = (double)bearingDeg.Invoke(null, new object[] { zeroWpFarPos, fleetCenter }),
            SeekerActive = false,
            IntendedTargetDead = true
        };
        object zeroWpRoute = Activator.CreateInstance(routeType, Members, null, new object[]
        {
            new List<GeoPosition>(), zeroWpFarPos, 0, 0.0, 0, true, fleetCenter,
            0, 0.0, 0.0, 0.0, true, false, true
        }, null);
        bool zeroWpCompleted = (bool)routeType.GetField("Completed", Members).GetValue(zeroWpRoute);
        bool zeroWpHasInter = (bool)routeType.GetProperty("HasActiveIntermediate", Members).GetValue(zeroWpRoute, null);
        register.Invoke(null, new object[] { zeroWpMissile, zeroWpRoute, null, fleetCenter });

        int pushedFar = (int)tick.Invoke(null, new object[] { 60.0, 0.5f, adapter });
        Check(zeroWpCompleted && !zeroWpHasInter && pushedFar == 0 && zeroWpMissile.AssignedTarget == null,
            "0-WP direct LRASM route stays mid-course no-op and does not divert at 180 nm");

        zeroWpMissile.Pos = zeroWpClosePos;
        zeroWpMissile.HeadingDeg = (double)bearingDeg.Invoke(null, new object[] { zeroWpClosePos, fleetCenter });
        int pushedClose = (int)tick.Invoke(null, new object[] { 62.0, 0.5f, adapter });
        MethodInfo getAge = alloc.GetMethod("TryGetRecentAssignmentAge", Members);
        object[] ageArgs = new object[] { zeroWpMissile, 63.5, 0.0 };
        bool hasAge = (bool)getAge.Invoke(null, ageArgs);
        double ageVal = (double)ageArgs[2];
        Check(pushedClose == 1 && ReferenceEquals(zeroWpMissile.AssignedTarget, liveEscort) && hasAge && Math.Abs(ageVal - 1.5) < 1e-6,
            "0-WP direct LRASM activates WDL inside 42 nm, retasks onto live escort, and reports 1.5s assignment age");

        // Now sink the last live ship -> trailing missile with dead intended target gets ClearDeadTarget instead of hitting wreck!
        liveEscort.Sinking = true;
        zeroWpMissile.IntendedTargetDead = true;
        tick.Invoke(null, new object[] { 64.0, 0.5f, adapter });
        Check(zeroWpMissile.ClearDeadCount == 1 && zeroWpMissile.AssignedTarget == null,
            "when last enemy ship sinks, LRASM with dead intended target calls ClearDeadTarget to break off from sinking wreck");

        // Verify RouteRegistry allows 0-WP binding ONLY when lrasmAutoSelect=true (never for non-LRASM 0-WP).
        Type registry = plugin.GetType("MissileRoutePlanner.RouteRegistry", true);
        registry.GetMethod("ResetAll", Members).Invoke(null, null);
        MethodInfo bindTask16 = registry.GetMethods(Members).First(m => m.Name == "BindTaskRoute" && m.GetParameters().Length == 16);
        MethodInfo tryGetBinding = registry.GetMethod("TryGetTaskBinding", Members);
        var taskNoAtr = (EngageTask)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(EngageTask));
        var taskWithAtr = (EngageTask)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(EngageTask));
        bindTask16.Invoke(null, new object[] { taskNoAtr, new List<GeoPosition>(), 0.0, 0.0, 0, false, GeoPosition.zero, 0, 0.0, false, 0.0, 0.0, 0.0, 0.0, true, false });
        bindTask16.Invoke(null, new object[] { taskWithAtr, new List<GeoPosition>(), 0.0, 0.0, 0, true, fleetCenter, 0, 0.0, false, 0.0, 0.0, 0.0, 0.0, true, true });
        object[] bArgs1 = new object[] { taskNoAtr, null };
        object[] bArgs2 = new object[] { taskWithAtr, null };
        bool gotNoAtr = (bool)tryGetBinding.Invoke(null, bArgs1);
        bool gotWithAtr = (bool)tryGetBinding.Invoke(null, bArgs2);
        Check(!gotNoAtr && gotWithAtr,
            "RouteRegistry binds 0-WP EngageTask exclusively when LrasmAutoSelect=true (0-WP non-LRASM stays untouched)");
        registry.GetMethod("ResetAll", Members).Invoke(null, null);

        alloc.GetMethod("ResetAll", Members).Invoke(null, null);
    }
}
