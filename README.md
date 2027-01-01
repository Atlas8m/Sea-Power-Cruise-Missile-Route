# Missile Route — Sea Power Mod

Plan realistic multi-waypoint cruise missile routes, multi-axis synchronized Time-on-Target (TOT) salvos, and closed-loop moving-fleet strikes directly on the 2D Tactical Display in **Sea Power: Naval Combat in the Missile Age** — for surface ships, submarines, and airborne aircraft.

- **Steam Workshop**: [Missile Route (`3863395810`)](https://steamcommunity.com/sharedfiles/filedetails/?id=3863395810)
- **Plugin ID (BepInEx GUID)**: `com.atlas8m.seapower.missileroute`
- **Version**: `1.1.0` (tested against Sea Power `0.9.x`, BepInEx 5)
- **Requirement**: [Keel](https://steamcommunity.com/sharedfiles/filedetails/?id=3835527459) (also compatible with legacy Anchor Chain `3380210757`)
- **License**: [MIT](LICENSE)

---

## Features

- **Interactive Multi-Waypoint Routing**: Open **Missile Route +** in the bottom-left corner of the 2D Tactical Display to plot up to **12 trunk waypoints** (drag any diamond in any mode, click any leg to insert, right-click to delete, full Undo).
- **Up to 20 Simultaneous Targets & Mixed-Variant Salvos (`All Mix`)**: Coordinate up to **20 independent target tabs (`T1`–`T20`)** across friendly surface ships, submarines, and in-flight aircraft (`[Air]`) in one unified strike package, automatically mixing missile variants and cruise speeds.
- **1–8 Attack Axes & Configurable Sector (`10°`–`360°`)**: Generate 1 to 8 color-coded terminal approach axes with selectable IP ring (**5 / 10 / 15 / 20 / 30 nm**), sector width (**10°–360°**), and sector rotation (**Auto** or **±15°**), with automatic standoff flanks so rear axes never overfly the target. Every branch node is draggable.
- **Closed-Loop Moving-Fleet Tracking (`DynamicStrikePackage`)**: For datalink-capable missiles, a 12-second simulation-clock blue-side Fog-of-War tracker (freezes on `Hold Last Good` when blue sensors lose track) updates the terminal surround ring with EMA damping, 150 s lead cap, 0.8 nm deadband, bounded Elastic TOT, analytical outward delay doglegs, and 100% speed `TerminalSprint` at the Commit Line. Legacy non-datalink missiles remain strictly open-loop.
- **LRASM Cooperative Autonomous Target Selection (`ATR Auto` / `ATR Focus`, LRASM-Only)**: Exclusively for `AGM-158C` / `RGM-158C` LRASM, missiles entering terminal sprint cooperatively allocate detected live enemy surface warships via onboard seeker echoes + live blue tracks (strictly excluding friendlies, civilians, and sinking hulls), weighted by ship saturation/displacement/role and approach geometry, with in-flight BDA reallocation when ships begin sinking and full preservation of native chaff/jamming ECCM. Switch to **`ATR Focus`** anytime to concentrate all LRASMs on one ship.
- **Zero-Wait Air Dogleg Sync**: Airborne flights at different distances pickle simultaneously at T=0 and egress immediately while their missiles burn excess TOT time along a range-safe lateral dogleg.
- **Large-Wave Performance (300+ Missiles)**: Time-sliced 16/frame command injection, chunked lightweight overlay rendering above 96 airborne missiles, O(1) swap-back agent pruning, and a one-click **`Flt` / `Flt-`** airborne overlay toggle.
- **Movable & Scalable UI**: Drag the **`::`** handle to reposition anywhere on the tactical map (right-click to reset), scale **75%–175%** (`A-` / `100%` / `A+`), and toggle inactive target ghosts (`AllT` / `1T`).

## Supported Weapons & Realistic Capabilities

Works with **vanilla Sea Power**, **Red Storm Arsenal (RSA)**, and community weapon packs using standard designations:

| Capability Tier | Representative Weapons | Behavior |
|---|---|---|
| **Datalink Closed-Loop** | `AGM-158C` / `RGM-158C` LRASM, `RGM-109M` MST / Block IV–Va, `RGM-184A` NSM, `AGM-84K` SLAM-ER, `AGM-84N` Harpoon Block II+ | Up to 12 WPs, blue-side Fog-of-War `DynamicStrikePackage` mid-course updates, Elastic TOT + throttle / outward delay dogleg |
| **Open-Loop INS / GPS** | Stock / RSA `RGM/UGM-109B/C` (TASM / TLAM-C), `RGM/AGM-84L` Harpoon Block II | Up to 12 WPs, strictly open-loop after launch (no in-flight retargeting); `84L` fixed-cruise (pre-launch TOT stagger only) |
| **Harpoon Block 1C** | `RGM/AGM/UGM-84D` | Realistic **3-waypoint hardware cap**, open-loop INS, fixed-cruise turbojet (no mid-course throttle). Straight-line `84A/B/C` remain excluded. |

## Compatibility & Configuration

- **AutoTOT**: Routed launches automatically bypass AutoTOT without affecting normal straight-line orders.
- **SATCOM (AC Pack)**: Compatible; yields during SATCOM target initialization and retarget refreshes.
- **Red Storm Arsenal (RSA)**: Bundles **zero third-party files** and requires **no special load order**. Includes optional runtime-only Harmony compatibility fixes for unmodified RSA air-launched `usn_agm_158c` / `usn_agm_84n` blue-side datalink and `usn_agm_158c` / `usn_rgm_158c` sea-skimming search altitude.
- **Save / Load**: Active missile routes, dynamic packages, and queued tasks serialize with mission saves.

Configuration is written to `BepInEx/config/com.atlas8m.seapower.missileroute.cfg` on first launch:

```ini
[Compatibility]
EnableRsaAirDatalinkCompat = true
EnableRsaLrasmSearchAltCompat = true

[Diagnostics]
VerboseLogging = false
```

## Installation (Players)

1. Subscribe to **[Keel](https://steamcommunity.com/sharedfiles/filedetails/?id=3835527459)** and run `KeelSetup.exe` if you have not set up BepInEx yet.
2. Subscribe to **[Missile Route](https://steamcommunity.com/sharedfiles/filedetails/?id=3863395810)** on the Steam Workshop (or build from source below).
3. Enable both **Keel** and **Missile Route** in Sea Power's **Mods** menu and **fully restart the game**.

## Building & Testing from Source

### Prerequisites
- Windows with **Sea Power** installed (with **Keel** or **BepInEx 5** set up in the game folder)
- .NET Framework 4.x (`csc.exe` built into Windows) for building `MissileRoute.dll`
- [.NET 9 SDK](https://dotnet.microsoft.com/) (only required to run the offline automated test suite)

### Commands

```powershell
# Optional: override auto-detected Sea Power installation directory
# $env:SEA_POWER_GAME_ROOT = 'D:\SteamLibrary\steamapps\common\Sea Power'

# 1. Build dist/build/MissileRoute.dll
.\scripts\Build.ps1

# 2. Build & run the full offline verification suite (kinematics, DynamicStrikePackage,
#    Harpoon tiers, runtime RSA compat, Noesis UI, and Mono.Cecil ABI + FoW guards)
.\scripts\Test.ps1

# 3. Stage a clean Steam Workshop folder at dist/Workshop/MissileRoute/
.\scripts\Pack-Workshop.ps1
# Or include a 1280x720 preview screenshot:
.\scripts\Pack-Workshop.ps1 -PreviewImage 'C:\path\to\preview.jpg'
```

See [docs/STEAM_WORKSHOP.md](docs/STEAM_WORKSHOP.md) for the Workshop publishing checklist and ready-to-paste Steam description.

## Repository Structure

```text
├── src/          # Plugin C# source code and embedded Noesis XAML panel
├── tests/        # Offline verification harness (RoutePlannerChecks + NativeUiChecks)
├── scripts/      # Standalone Build, Test, and Steam Workshop staging scripts
├── docs/         # Steam Workshop publishing guide and BBCode store description
├── CHANGELOG.md
└── LICENSE       # MIT License
```

---

## 中文简介

**Missile Route** 是面向《Sea Power: Naval Combat in the Missile Age》的巡航导弹航路规划与多方向同步打击插件，支持水面舰艇、潜艇与在空载机（`[Air]`）：

- **Steam 创意工坊**：[Missile Route (`3863395810`)](https://steamcommunity.com/sharedfiles/filedetails/?id=3863395810)
- **前置要求**：安装并启用 [Keel](https://steamcommunity.com/sharedfiles/filedetails/?id=3835527459)（亦兼容旧版 Anchor Chain），在 Mod 管理器同时勾选 **Keel** 与 **Missile Route** 后**完全重启游戏**；不挑 Mod 排序，不含任何第三方 INI 文件。
- **核心能力**：战术地图左下角点击 **Missile Route +** 打开面板（`::` 可拖动、`75%–175%` 缩放）；支持最多 **20 个独立目标（T1–T20）**、**All Mix** 混打、**1–8 方向**可调扇区（`10°–360°`、`5/10/15/20/30 nm` 末端环）、空射多机队零等待折线补时、300+ 发大波次分帧优化与 **Flt** 在飞叠层开关。
- **动态追踪与拟真分层**：带数据链弹种（LRASM / MST / NSM / SLAM-ER / 鱼叉 Block II+ `84N`）启用 12 秒蓝方战争迷雾门控动态打击包（丢目标冻结、EMA 阻尼、弹性 TOT、解析解向外折线、末端全速冲刺）；老式 TLAM-C / TASM 保持纯开环；鱼叉按真实型号分层（`84D` 限 3 航点定速开环、`84L` 12 航点定速开环、`84N` 双向数据链）。
- **LRASM 专属协同自主选目标（`ATR Auto` / `ATR Focus`）**：仅限 `AGM-158C` / `RGM-158C` LRASM，面板一键切换自主分弹（默认 `ATR Auto`）或单舰集火（`ATR Focus`）；末端按舰型/饱和权重/排水量与来袭方位智能分摊给导引头或蓝方探测到的敌方存活军舰（严格排除友军、中立民船和下沉中舰船，不破坏箔条/干扰反制），目标下沉后在飞导弹自动转火。
- **源码构建与测试**：在 Windows PowerShell 中直接运行 `.\scripts\Build.ps1` 编译、`.\scripts\Test.ps1` 运行离线测试、`.\scripts\Pack-Workshop.ps1` 生成 Steam Workshop 上传目录。
