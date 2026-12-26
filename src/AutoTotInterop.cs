using System;
using System.Reflection;
using SeaPower;

namespace MissileRoutePlanner
{
    internal static class AutoTotInterop
    {
        private const BindingFlags AnyStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        private const BindingFlags AnyInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private static bool autoTotProbed;
        private static FieldInfo autoTotBypassField;

        private static bool satcomProbed;
        private static MethodInfo satcomIsSatcomWeapon;
        private static MethodInfo satcomTryGetInitializedState;
        private static FieldInfo satcomStateInitialized;
        private static FieldInfo satcomStateRefreshing;

        internal static bool HasAutoTotBypass
        {
            get
            {
                EnsureAutoTotProbed();
                return autoTotBypassField != null;
            }
        }

        internal static bool HasSatcomProbe
        {
            get
            {
                EnsureSatcomProbed();
                return satcomIsSatcomWeapon != null;
            }
        }

        internal static bool TryPushAutoTotBypass(out bool previous)
        {
            previous = false;
            EnsureAutoTotProbed();
            if (autoTotBypassField == null) return false;
            previous = (bool)autoTotBypassField.GetValue(null);
            if (!previous)
            {
                autoTotBypassField.SetValue(null, true);
                return true;
            }
            return false;
        }

        internal static void PopAutoTotBypass(bool changed, bool previous)
        {
            if (changed && autoTotBypassField != null)
                autoTotBypassField.SetValue(null, previous);
        }

        internal static T RunBypassingAutoTot<T>(Func<T> action)
        {
            bool previous;
            bool changed = TryPushAutoTotBypass(out previous);
            try
            {
                return action();
            }
            finally
            {
                PopAutoTotBypass(changed, previous);
            }
        }

        internal static void RunBypassingAutoTot(Action action)
        {
            RunBypassingAutoTot<int>(delegate
            {
                action();
                return 0;
            });
        }

        internal static bool IsSatcomMissile(Missile missile)
        {
            if (missile == null || missile._ap == null || missile._ap._midCourseCorrection == null) return false;
            EnsureSatcomProbed();
            if (satcomIsSatcomWeapon != null)
            {
                try
                {
                    return (bool)satcomIsSatcomWeapon.Invoke(null, new object[] { missile });
                }
                catch
                {
                    // Fall through to index check.
                }
            }
            // Fallback check: AC Pack SATCOM registers MidCourseCorrection index 4.
            try
            {
                return missile._ap._midCourseCorrection.Index == 4;
            }
            catch
            {
                return false;
            }
        }

        // Let SATCOM freeze the genuine terminal target on its initial frame or during a mid-flight
        // SATCOM retarget refresh before we temporarily steer toward intermediate waypoints.
        internal static bool ShouldYieldForSatcomInit(Missile missile)
        {
            if (!IsSatcomMissile(missile)) return false;
            EnsureSatcomProbed();
            if (satcomTryGetInitializedState == null) return false;
            try
            {
                object[] invokeArgs = new object[] { missile, null };
                bool initialized = (bool)satcomTryGetInitializedState.Invoke(null, invokeArgs);
                object state = invokeArgs[1];
                if (!initialized)
                {
                    if (state != null && satcomStateInitialized != null)
                        return !(bool)satcomStateInitialized.GetValue(state);
                    return true;
                }
                if (state != null && satcomStateRefreshing != null)
                    return (bool)satcomStateRefreshing.GetValue(state);
                return false;
            }
            catch
            {
                return false;
            }
        }

        internal static void ResetProbesForTests()
        {
            autoTotProbed = false;
            autoTotBypassField = null;
            satcomProbed = false;
            satcomIsSatcomWeapon = null;
            satcomTryGetInitializedState = null;
            satcomStateInitialized = null;
            satcomStateRefreshing = null;
        }

        private static void EnsureAutoTotProbed()
        {
            if (autoTotProbed) return;
            autoTotProbed = true;
            Assembly[] loaded = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < loaded.Length; i++)
            {
                Type patchType = loaded[i].GetType("AutoTOT.InsertEngageTask_Patch", false);
                if (patchType == null) continue;
                FieldInfo field = patchType.GetField("Bypass", AnyStatic);
                if (field != null && field.FieldType == typeof(bool))
                {
                    autoTotBypassField = field;
                    return;
                }
            }
        }

        private static void EnsureSatcomProbed()
        {
            if (satcomProbed) return;
            satcomProbed = true;
            Assembly[] loaded = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < loaded.Length; i++)
            {
                Type runtimeType = loaded[i].GetType("SATCOMAnchorChain.SATCOMRuntime", false);
                if (runtimeType == null) continue;
                MethodInfo isSatcom = runtimeType.GetMethod("IsSATCOM", AnyStatic, null, new Type[] { typeof(WeaponBase) }, null);
                if (isSatcom != null && isSatcom.ReturnType == typeof(bool))
                    satcomIsSatcomWeapon = isSatcom;

                Type stateType = loaded[i].GetType("SATCOMAnchorChain.SATCOMFlightState", false);
                if (stateType != null)
                {
                    MethodInfo tryGet = runtimeType.GetMethod("TryGetInitializedState", AnyStatic, null,
                        new Type[] { typeof(Missile), stateType.MakeByRefType() }, null);
                    if (tryGet != null && tryGet.ReturnType == typeof(bool))
                        satcomTryGetInitializedState = tryGet;
                    satcomStateInitialized = stateType.GetField("Initialized", AnyInstance);
                    satcomStateRefreshing = stateType.GetField("Refreshing", AnyInstance);
                }
                if (satcomIsSatcomWeapon != null) return;
            }
        }
    }
}
