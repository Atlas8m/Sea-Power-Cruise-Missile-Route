using System;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using MapControl;
using SeaPower;
using SeapowerUI.ViewModels;
using UnityEngine;

namespace MissileRoutePlanner
{
    [BepInPlugin("com.atlas8m.seapower.missileroute", "Missile Route", "1.1.0")]
    public sealed class MissileRoutePlannerPlugin : BaseUnityPlugin
    {
        private MainGameViewModel mission;
        private readonly MapSlot primary = new MapSlot();
        private readonly MapSlot secondary = new MapSlot();
        private Func<MapInstance, MapBase> getView;
        private ConfigEntry<float> panelScaleConfig;
        private ConfigEntry<float> panelLeftConfig;
        private ConfigEntry<float> panelBottomConfig;
        private ConfigEntry<bool> showActiveRoutesConfig;
        private ConfigEntry<bool> rsaAirDatalinkCompatConfig;
        private ConfigEntry<bool> rsaLrasmSearchAltCompatConfig;
        private ConfigEntry<bool> verboseLoggingConfig;
        private string markup;
        private double lastSimTime = -1.0;

        private void Awake()
        {
            panelScaleConfig = Config.Bind(
                "UI",
                "PanelScale",
                1.0f,
                new ConfigDescription(
                    "Missile Route UI scale multiplier (0.75 to 1.75).",
                    new AcceptableValueRange<float>(0.75f, 1.75f)));
            panelLeftConfig = Config.Bind(
                "UI",
                "PanelLeft",
                PlannerSurface.DefaultPanelLeft,
                "Horizontal offset in pixels from the left edge of the tactical display.");
            panelBottomConfig = Config.Bind(
                "UI",
                "PanelBottom",
                PlannerSurface.DefaultPanelBottom,
                "Vertical offset in pixels from the bottom edge of the tactical display.");
            showActiveRoutesConfig = Config.Bind(
                "UI",
                "ShowActiveFlightRoutes",
                true,
                "Draw highlighted active-missile route overlays on the tactical map (disable for max FPS in massive 300+ missile waves).");
            rsaAirDatalinkCompatConfig = Config.Bind(
                "Compatibility",
                "EnableRsaAirDatalinkCompat",
                true,
                "Enable blue-side network datalink (MidCourseCorrection=3) at runtime for air-launched RSA AGM-158C LRASM and AGM-84N Harpoon Block II+ if loaded with MidCourseCorrection=0. Does not modify any third-party files.");
            rsaLrasmSearchAltCompatConfig = Config.Bind(
                "Compatibility",
                "EnableRsaLrasmSearchAltCompat",
                true,
                "Keep RSA AGM-158C / RGM-158C sea-skimming during terminal snake search (prevents unused MaxLoftAlt=3000 from climbing to 3003 ft). Does not modify any third-party files.");
            verboseLoggingConfig = Config.Bind(
                "Diagnostics",
                "VerboseLogging",
                false,
                "Log every individual routed launch and TOT queue entry to Player.log (off by default to avoid log spam in large salvos).");

            RouteGuidancePatches.EnableRsaAirDatalinkCompat = rsaAirDatalinkCompatConfig.Value;
            RouteGuidancePatches.EnableRsaLrasmSearchAltCompat = rsaLrasmSearchAltCompatConfig.Value;
            RouteGuidancePatches.VerboseLogging = verboseLoggingConfig.Value;

            PropertyInfo property = typeof(MapInstance).GetProperty(
                "View",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (property == null || property.PropertyType != typeof(MapBase) || property.GetGetMethod(true) == null)
            {
                Logger.LogError("Missile Route could not find MapInstance.View.");
                enabled = false;
                return;
            }

            getView = (Func<MapInstance, MapBase>)Delegate.CreateDelegate(
                typeof(Func<MapInstance, MapBase>),
                property.GetGetMethod(true));
            markup = PlannerSurface.ReadMarkup();

            if (!RouteGuidancePatches.Install(
                delegate(string msg) { Logger.LogInfo(msg); },
                delegate(string err) { Logger.LogError(err); }))
            {
                enabled = false;
                return;
            }

            Logger.LogInfo("Missile Route 1.1.0 ready.");
        }

        private MapBase ViewOf(SceneMapViewModel model)
        {
            if (model == null || model.DisplayMap == null || model.DisplayMap.Instance == null) return null;
            return getView(model.DisplayMap.Instance);
        }

        private void LateUpdate()
        {
            MainGameViewModel next = Globals._mainGameViewModel;
            if (next == null)
            {
                if (!ReferenceEquals(mission, null)) EndMission();
                return;
            }

            if (!ReferenceEquals(mission, next))
            {
                EndMission();
                mission = next;
            }

            double simNow = GameTime.missionElapsedTime;
            double simDelta = lastSimTime >= 0.0 ? (simNow - lastSimTime) : 0.0;
            lastSimTime = simNow;
            TotScheduler.Tick(simNow, TotScheduler.ReleaseLiveItem);
            if (simDelta > 0.0)
            {
                DynamicPackageManager.TickAll(simNow, (float)simDelta, DynamicStrikePackage.DefaultPushBudgetPerFrame);
                LrasmCooperativeAllocator.Tick(simNow, (float)simDelta, LiveLrasmWdlAdapter.Instance);
            }

            MapBase firstMap = ViewOf(mission.Map);
            MapBase secondMap = ViewOf(mission.SecondMap);
            float now = Time.unscaledTime;
            primary.Update(mission.Map, firstMap, markup, panelScaleConfig, panelLeftConfig, panelBottomConfig, showActiveRoutesConfig, Logger, now);
            secondary.Update(
                ReferenceEquals(secondMap, firstMap) ? null : mission.SecondMap,
                ReferenceEquals(secondMap, firstMap) ? null : secondMap,
                markup,
                panelScaleConfig,
                panelLeftConfig,
                panelBottomConfig,
                showActiveRoutesConfig,
                Logger,
                now);
        }

        private void OnDestroy()
        {
            EndMission();
            RouteGuidancePatches.Uninstall();
        }

        private void EndMission()
        {
            TotScheduler.CancelAll();
            DynamicPackageManager.ResetAll();
            LrasmCooperativeAllocator.ResetAll();
            primary.Reset();
            secondary.Reset();
            RouteRegistry.ResetAll();
            lastSimTime = -1.0;
            mission = null;
        }

        private sealed class MapSlot
        {
            private SceneMapViewModel sceneMap;
            private MapBase map;
            private LivePlannerContext context;
            private PlannerSurface surface;
            private float retryAt;
            private string lastFailure;

            internal void Reset()
            {
                if (surface != null) surface.Dispose();
                surface = null;
                context = null;
                sceneMap = null;
                map = null;
                retryAt = 0f;
                lastFailure = null;
            }

            internal void Update(
                SceneMapViewModel candidateScene,
                MapBase candidateMap,
                string markup,
                ConfigEntry<float> scaleConfig,
                ConfigEntry<float> leftConfig,
                ConfigEntry<float> bottomConfig,
                ConfigEntry<bool> showActiveConfig,
                ManualLogSource log,
                float now)
            {
                if (!ReferenceEquals(map, candidateMap) || !ReferenceEquals(sceneMap, candidateScene))
                {
                    Reset();
                    sceneMap = candidateScene;
                    map = candidateMap;
                }
                if (map == null || !map.IsLoaded || !map.IsVisible || now < retryAt) return;

                try
                {
                    if (context == null)
                    {
                        context = new LivePlannerContext(
                            sceneMap,
                            delegate { return scaleConfig != null ? scaleConfig.Value : 1.0f; },
                            delegate(float v) { if (scaleConfig != null) scaleConfig.Value = v; },
                            delegate { return leftConfig != null ? leftConfig.Value : PlannerSurface.DefaultPanelLeft; },
                            delegate(float v) { if (leftConfig != null) leftConfig.Value = v; },
                            delegate { return bottomConfig != null ? bottomConfig.Value : PlannerSurface.DefaultPanelBottom; },
                            delegate(float v) { if (bottomConfig != null) bottomConfig.Value = v; },
                            delegate { return showActiveConfig != null ? showActiveConfig.Value : true; },
                            delegate(bool v) { if (showActiveConfig != null) showActiveConfig.Value = v; });
                    }
                    context.RefreshSelection();

                    if (surface == null)
                    {
                        surface = PlannerSurface.Attach(map, context, markup);
                        if (surface == null)
                        {
                            retryAt = now + 0.4f;
                            return;
                        }
                        log.LogInfo("Attached Missile Route panel to the tactical map.");
                    }
                    surface.Tick();
                    lastFailure = null;
                }
                catch (Exception ex)
                {
                    if (surface != null) surface.Dispose();
                    surface = null;
                    retryAt = now + 2f;
                    string failure = ex.ToString();
                    if (failure != lastFailure) log.LogError(failure);
                    lastFailure = failure;
                }
            }
        }
    }
}
