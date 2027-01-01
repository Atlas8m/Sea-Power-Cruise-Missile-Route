using System;
using System.Collections.Generic;
using System.IO;
using SeaPower;

namespace MissileRoutePlanner
{
    internal sealed class AmmoOption
    {
        internal readonly string AmmoId;
        internal readonly string DisplayName;
        internal readonly int AvailableCount;
        internal readonly float MaxRangeNmi;
        internal readonly float MinRangeNmi;
        internal readonly float MaxVelocityKnots;
        internal readonly float TerminalApproachDistMiles;
        internal readonly bool TargetRequired;
        internal readonly bool HasMidCourseCorrection;
        internal readonly AmmunitionParameters Parameters;

        internal AmmoOption(
            string ammoId,
            string displayName,
            int availableCount,
            float maxRangeNmi,
            float minRangeNmi,
            float maxVelocityKnots,
            float terminalApproachDistMiles,
            bool targetRequired,
            AmmunitionParameters parameters)
            : this(ammoId, displayName, availableCount, maxRangeNmi, minRangeNmi, maxVelocityKnots,
                   terminalApproachDistMiles, targetRequired,
                   TomahawkCatalog.HasMidCourseCorrection(parameters), parameters)
        {
        }

        internal AmmoOption(
            string ammoId,
            string displayName,
            int availableCount,
            float maxRangeNmi,
            float minRangeNmi,
            float maxVelocityKnots,
            float terminalApproachDistMiles,
            bool targetRequired,
            bool hasMidCourseCorrection,
            AmmunitionParameters parameters)
        {
            AmmoId = ammoId;
            DisplayName = displayName;
            AvailableCount = availableCount;
            MaxRangeNmi = maxRangeNmi;
            MinRangeNmi = minRangeNmi;
            MaxVelocityKnots = maxVelocityKnots;
            TerminalApproachDistMiles = terminalApproachDistMiles;
            TargetRequired = targetRequired;
            HasMidCourseCorrection = hasMidCourseCorrection;
            Parameters = parameters;
        }
    }

    internal sealed class LauncherInfo
    {
        internal readonly object Key;
        internal readonly string Name;
        internal readonly object FormationKey;
        internal readonly bool IsSubmarine;
        internal readonly bool IsAircraft;
        internal readonly GeoPosition Position;
        internal readonly IList<AmmoOption> Ammos;

        internal LauncherInfo(
            object key,
            string name,
            object formationKey,
            bool isSubmarine,
            GeoPosition position,
            IList<AmmoOption> ammos)
            : this(key, name, formationKey, isSubmarine, false, position, ammos)
        {
        }

        internal LauncherInfo(
            object key,
            string name,
            object formationKey,
            bool isSubmarine,
            bool isAircraft,
            GeoPosition position,
            IList<AmmoOption> ammos)
        {
            Key = key;
            Name = name;
            FormationKey = formationKey;
            IsSubmarine = isSubmarine;
            IsAircraft = isAircraft;
            Position = position;
            Ammos = ammos ?? new List<AmmoOption>();
        }

        internal AmmoOption FindAmmo(string ammoId)
        {
            if (string.IsNullOrEmpty(ammoId) || Ammos == null) return null;
            for (int i = 0; i < Ammos.Count; i++)
            {
                if (StringComparer.OrdinalIgnoreCase.Equals(Ammos[i].AmmoId, ammoId))
                    return Ammos[i];
            }
            return null;
        }
    }

    internal sealed class BatchLaunchOrder
    {
        internal readonly LauncherInfo Launcher;
        internal readonly AmmoOption Ammo;
        internal readonly int Salvo;

        internal BatchLaunchOrder(LauncherInfo launcher, AmmoOption ammo, int salvo)
        {
            Launcher = launcher;
            Ammo = ammo;
            Salvo = salvo;
        }
    }

    internal static class TomahawkCatalog
    {
        internal static bool HasMidCourseCorrection(AmmunitionParameters ap)
        {
            return ap != null && ap._midCourseCorrection != null && !ap._midCourseCorrection.IsNone;
        }

        private static bool MatchesTokenPrefix(string normalizedName, string token)
        {
            int idx = normalizedName.IndexOf(token, StringComparison.Ordinal);
            if (idx < 0) return false;
            int after = idx + token.Length;
            if (after >= normalizedName.Length) return true;
            char c = normalizedName[after];
            return c == '_' || c == '-' || c == ' ' || (c >= '0' && c <= '9');
        }

        // Harpoon Block 1C (RGM/AGM/UGM-84D): open-loop INS, max 3 turn waypoints, fixed-cruise J402 turbojet.
        internal static bool IsHarpoonBlock1CAmmoId(string ammoId)
        {
            if (string.IsNullOrEmpty(ammoId)) return false;
            string name = Path.GetFileNameWithoutExtension(ammoId.Trim()).ToLowerInvariant();
            if (name.Length == 0) return false;
            return MatchesTokenPrefix(name, "rgm-84d") ||
                   MatchesTokenPrefix(name, "rgm_84d") ||
                   MatchesTokenPrefix(name, "ugm-84d") ||
                   MatchesTokenPrefix(name, "ugm_84d") ||
                   MatchesTokenPrefix(name, "agm-84d") ||
                   MatchesTokenPrefix(name, "agm_84d");
        }

        // Harpoon Block II (RGM/AGM/UGM-84L): open-loop GPS/INS multi-waypoint, fixed-cruise J402 turbojet.
        internal static bool IsHarpoonBlock2AmmoId(string ammoId)
        {
            if (string.IsNullOrEmpty(ammoId)) return false;
            string name = Path.GetFileNameWithoutExtension(ammoId.Trim()).ToLowerInvariant();
            if (name.Length == 0) return false;
            return MatchesTokenPrefix(name, "rgm-84l") ||
                   MatchesTokenPrefix(name, "rgm_84l") ||
                   MatchesTokenPrefix(name, "ugm-84l") ||
                   MatchesTokenPrefix(name, "ugm_84l") ||
                   MatchesTokenPrefix(name, "agm-84l") ||
                   MatchesTokenPrefix(name, "agm_84l");
        }

        // Harpoon Block II+ (AGM/RGM-84N): GPS/INS multi-waypoint + two-way datalink (MidCourseCorrection=3).
        internal static bool IsHarpoonBlock2PlusAmmoId(string ammoId)
        {
            if (string.IsNullOrEmpty(ammoId)) return false;
            string name = Path.GetFileNameWithoutExtension(ammoId.Trim()).ToLowerInvariant();
            if (name.Length == 0) return false;
            return MatchesTokenPrefix(name, "agm-84n") ||
                   MatchesTokenPrefix(name, "agm_84n") ||
                   MatchesTokenPrefix(name, "rgm-84n") ||
                   MatchesTokenPrefix(name, "rgm_84n");
        }

        // LRASM (AGM-158C / RGM-158C): exclusive autonomous cooperative target selection (ATR + WDL).
        internal static bool IsLrasmAmmoId(string ammoId)
        {
            if (string.IsNullOrEmpty(ammoId)) return false;
            string name = Path.GetFileNameWithoutExtension(ammoId.Trim()).ToLowerInvariant();
            if (name.Length == 0) return false;
            return MatchesTokenPrefix(name, "agm-158c") ||
                   MatchesTokenPrefix(name, "agm_158c") ||
                   MatchesTokenPrefix(name, "rgm-158c") ||
                   MatchesTokenPrefix(name, "rgm_158c");
        }

        internal const int HarpoonBlock1CMaxWaypoints = 3;

        internal static int GetMaxWaypointsForAmmo(string ammoId)
        {
            return IsHarpoonBlock1CAmmoId(ammoId) ? HarpoonBlock1CMaxWaypoints : RouteDraft.MaxWaypoints;
        }

        // Fixed-cruise turbojet Harpoon Block 1C (84D) and Block II (84L) do not perform mid-course speed throttling.
        internal static bool SupportsMidCourseThrottle(string ammoId)
        {
            if (IsHarpoonBlock1CAmmoId(ammoId) || IsHarpoonBlock2AmmoId(ammoId)) return false;
            return true;
        }

        internal static bool IsTomahawkAmmoId(string ammoId)
        {
            if (string.IsNullOrEmpty(ammoId)) return false;
            string name = Path.GetFileNameWithoutExtension(ammoId.Trim()).ToLowerInvariant();
            if (name.Length == 0) return false;
            // Exclude air-launched Tomahawk variants (surface ship & submarine Tomahawks only).
            if (name.IndexOf("agm-109", StringComparison.Ordinal) >= 0 ||
                name.IndexOf("agm_109", StringComparison.Ordinal) >= 0)
                return false;
            return name.IndexOf("rgm-109", StringComparison.Ordinal) >= 0 ||
                   name.IndexOf("rgm_109", StringComparison.Ordinal) >= 0 ||
                   name.IndexOf("ugm-109", StringComparison.Ordinal) >= 0 ||
                   name.IndexOf("ugm_109", StringComparison.Ordinal) >= 0 ||
                   name.IndexOf("bgm-109", StringComparison.Ordinal) >= 0 ||
                   name.IndexOf("bgm_109", StringComparison.Ordinal) >= 0;
        }

        internal static bool IsSupportedSurfaceAmmoId(string ammoId)
        {
            if (IsTomahawkAmmoId(ammoId)) return true;
            if (string.IsNullOrEmpty(ammoId)) return false;
            string name = Path.GetFileNameWithoutExtension(ammoId.Trim()).ToLowerInvariant();
            if (name.Length == 0) return false;
            // Ship/submarine-launched LRASM (RGM-158*), NSM (RGM-184*),
            // and realistic waypoint-capable Harpoon variants (Block 1C 84D, Block II 84L, Block II+ 84N).
            // Harpoon Block 1A/1B (84A/B/C) are intentionally excluded (straight-line only).
            if (name.IndexOf("rgm-158", StringComparison.Ordinal) >= 0 ||
                name.IndexOf("rgm_158", StringComparison.Ordinal) >= 0 ||
                name.IndexOf("rgm-184", StringComparison.Ordinal) >= 0 ||
                name.IndexOf("rgm_184", StringComparison.Ordinal) >= 0)
                return true;
            return MatchesTokenPrefix(name, "rgm-84d") ||
                   MatchesTokenPrefix(name, "rgm_84d") ||
                   MatchesTokenPrefix(name, "ugm-84d") ||
                   MatchesTokenPrefix(name, "ugm_84d") ||
                   MatchesTokenPrefix(name, "rgm-84l") ||
                   MatchesTokenPrefix(name, "rgm_84l") ||
                   MatchesTokenPrefix(name, "ugm-84l") ||
                   MatchesTokenPrefix(name, "ugm_84l") ||
                   MatchesTokenPrefix(name, "rgm-84n") ||
                   MatchesTokenPrefix(name, "rgm_84n");
        }

        internal static bool IsSupportedAirAmmoId(string ammoId)
        {
            if (string.IsNullOrEmpty(ammoId)) return false;
            string name = Path.GetFileNameWithoutExtension(ammoId.Trim()).ToLowerInvariant();
            if (name.Length == 0) return false;
            // Air-launched LRASM (AGM-158*), SLAM-ER (AGM-84K),
            // and realistic waypoint-capable Harpoon variants (Block 1C AGM-84D, Block II AGM-84L, Block II+ AGM-84N).
            if (name.IndexOf("agm-158", StringComparison.Ordinal) >= 0 ||
                name.IndexOf("agm_158", StringComparison.Ordinal) >= 0 ||
                MatchesTokenPrefix(name, "agm-84k") ||
                MatchesTokenPrefix(name, "agm_84k"))
                return true;
            return MatchesTokenPrefix(name, "agm-84d") ||
                   MatchesTokenPrefix(name, "agm_84d") ||
                   MatchesTokenPrefix(name, "agm-84l") ||
                   MatchesTokenPrefix(name, "agm_84l") ||
                   MatchesTokenPrefix(name, "agm-84n") ||
                   MatchesTokenPrefix(name, "agm_84n");
        }

        internal static bool IsSupportedStrikeAmmoId(string ammoId, bool isAircraft)
        {
            return isAircraft ? IsSupportedAirAmmoId(ammoId) : IsSupportedSurfaceAmmoId(ammoId);
        }

        internal static bool IsSupportedLauncher(ObjectBase unit)
        {
            if (unit == null || unit.IsDestroyed || !unit.IsPlayerUnit) return false;
            if (unit is Vessel || unit is Submarine) return true;
            Aircraft ac = unit as Aircraft;
            if (ac != null) return ac._isInFlight && !ac.IsLanding;
            return false;
        }

        internal static List<AmmoOption> CollectAvailableTomahawks(ObjectBase launcher)
        {
            var result = new List<AmmoOption>();
            if (!IsSupportedLauncher(launcher)) return result;
            bool isAircraft = launcher is Aircraft;

            // IMPORTANT: ObjectBase.GetAllAvailableAmmo() is keyed by localized display names
            // (e.g. "RGM-109M"), NOT ammo file IDs. AmmunitionAmountDictionary and
            // AmmunitionNameToAmmunitionDictionary are keyed by the true _ammunitionFileName
            // (e.g. "usn_rgm_109e"), which InsertEngageTask and DoesAmmoMatchTarget require.
            var amounts = launcher.AmmunitionAmountDictionary;
            if (amounts == null || amounts.Count == 0)
            {
                launcher.UpdateAmmoCount();
                amounts = launcher.AmmunitionAmountDictionary;
            }
            if (amounts == null || amounts.Count == 0) return result;

            foreach (KeyValuePair<string, int> pair in amounts)
            {
                if (pair.Value <= 0 || !IsSupportedStrikeAmmoId(pair.Key, isAircraft)) continue;
                AmmunitionParameters ap = ResolveParameters(launcher, pair.Key);
                if (ap == null) continue;
                string display = FormatDisplayName(ap, pair.Key);
                result.Add(new AmmoOption(
                    pair.Key,
                    display,
                    pair.Value,
                    ap._maxLaunchRangeInMiles,
                    ap._minLaunchRangeInMiles,
                    ap._maxVelocityInKnots,
                    ap._terminalApproachDistMiles,
                    ap._targetRequired,
                    HasMidCourseCorrection(ap),
                    ap));
            }
            result.Sort(CompareAmmo);
            return result;
        }

        internal static AmmunitionParameters ResolveParameters(ObjectBase launcher, string ammoId)
        {
            if (launcher != null && !string.IsNullOrEmpty(ammoId))
            {
                var byName = launcher.AmmunitionNameToAmmunitionDictionary;
                Ammunition direct;
                if (byName != null && byName.TryGetValue(ammoId, out direct) && direct != null && direct._ap != null)
                    return direct._ap;

                Ammunition ammo = launcher.getAmmunitionByName(ammoId);
                if (ammo != null && ammo._ap != null) return ammo._ap;
            }
            return AmmunitionParameters.GetShared(ammoId);
        }

        internal static bool IsUsableLabel(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return false;
            return !string.Equals(value.Trim(), "MISSING TEXT", StringComparison.OrdinalIgnoreCase);
        }

        internal static string FormatDisplayName(AmmunitionParameters ap, string fallbackId)
        {
            if (ap != null)
            {
                try
                {
                    if (IsUsableLabel(ap._displayedName)) return ap._displayedName.Trim();
                }
                catch
                {
                    // Fall through to raw fields if OptionsManager is unavailable.
                }
                if (IsUsableLabel(ap._nativeDisplayedName)) return ap._nativeDisplayedName.Trim();
                if (IsUsableLabel(ap._natoDisplayedName)) return ap._natoDisplayedName.Trim();
            }
            if (string.IsNullOrWhiteSpace(fallbackId)) return string.Empty;
            string cleaned = Path.GetFileNameWithoutExtension(fallbackId.Trim());
            return cleaned.Replace('_', ' ').ToUpperInvariant();
        }

        internal static bool ValidateTarget(
            ObjectBase launcher,
            AmmoOption ammo,
            ObjectBase targetObject,
            out string reason)
        {
            reason = null;
            if (launcher == null || launcher.IsDestroyed)
            {
                reason = "Select an active friendly ship, sub, or aircraft.";
                return false;
            }
            if (ammo == null)
            {
                reason = "Selected unit has no supported cruise missiles.";
                return false;
            }
            if (targetObject != null)
            {
                if (targetObject.IsDestroyed)
                {
                    reason = "Selected target is already destroyed.";
                    return false;
                }
                if (ReferenceEquals(targetObject, launcher))
                {
                    reason = "Cannot target the launching unit.";
                    return false;
                }
                if (!launcher.DoesAmmoMatchTarget(ammo.AmmoId, targetObject, true))
                {
                    reason = ammo.DisplayName + " cannot engage this target type.";
                    return false;
                }
                return true;
            }
            if (ammo.TargetRequired)
            {
                reason = ammo.DisplayName + " requires clicking a valid map unit/land target.";
                return false;
            }
            return true;
        }

        internal static List<LauncherInfo> CollectFriendlyTomahawkLaunchers()
        {
            var result = new List<LauncherInfo>();
            Taskforce tf = Globals._playerTaskforce;
            if (tf == null) return result;

            var seen = new HashSet<ObjectBase>();
            AppendLaunchers(tf._taskforceVessels, seen, result);
            AppendLaunchers(tf._taskforceSubmarines, seen, result);
            AppendLaunchers(tf._taskforceAircraft, seen, result);
            result.Sort(CompareLaunchers);
            return result;
        }

        private static object ResolveFormationKey(ObjectBase unit)
        {
            if (unit == null) return null;
            if (unit.Formation != null) return unit.Formation;
            Aircraft ac = unit as Aircraft;
            if (ac != null && ac.HasTemporaryFormationReference && ac.TemporaryFormationLeader != null)
                return ac.TemporaryFormationLeader;
            return null;
        }

        private static void AppendLaunchers(
            IList<ObjectBase> units,
            HashSet<ObjectBase> seen,
            List<LauncherInfo> output)
        {
            if (units == null) return;
            for (int i = 0; i < units.Count; i++)
            {
                ObjectBase unit = units[i];
                if (unit == null || !seen.Add(unit) || !IsSupportedLauncher(unit)) continue;
                List<AmmoOption> ammos = CollectAvailableTomahawks(unit);
                if (ammos.Count == 0) continue;

                GeoPosition pos = unit._geoPosition;
                if (pos.IsInvalid()) continue;

                string name = IsUsableLabel(unit.DisplayNameShort) ? unit.DisplayNameShort.Trim() : unit.name;
                output.Add(new LauncherInfo(
                    unit,
                    name,
                    ResolveFormationKey(unit),
                    unit is Submarine,
                    unit is Aircraft,
                    pos,
                    ammos));
            }
        }

        private static int PlatformSortRank(LauncherInfo info)
        {
            if (info == null) return 3;
            if (info.IsAircraft) return 2;
            if (info.IsSubmarine) return 1;
            return 0;
        }

        internal static int CompareLaunchers(LauncherInfo a, LauncherInfo b)
        {
            int ra = PlatformSortRank(a);
            int rb = PlatformSortRank(b);
            if (ra != rb) return ra.CompareTo(rb);
            return StringComparer.OrdinalIgnoreCase.Compare(a != null ? a.Name : string.Empty, b != null ? b.Name : string.Empty);
        }

        internal static int CompareAmmo(AmmoOption a, AmmoOption b)
        {
            return StringComparer.OrdinalIgnoreCase.Compare(a.DisplayName, b.DisplayName);
        }
    }
}
