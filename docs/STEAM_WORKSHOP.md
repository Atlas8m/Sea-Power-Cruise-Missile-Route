# Steam Workshop Publishing Guide — Missile Route 1.1.0

- **Mod Name**: `Missile Route`
- **Steam Workshop Item**: https://steamcommunity.com/sharedfiles/filedetails/?id=3863395810 (`3863395810`)
- **Plugin ID (BepInEx GUID)**: `com.atlas8m.seapower.missileroute`
- **Source Repository**: https://github.com/Atlas8m/Sea-Power-Cruise-Missile-Route
- **Config File**: `BepInEx/config/com.atlas8m.seapower.missileroute.cfg`
- **License**: `MIT` (Copyright (c) 2026 Atlas8m)
- **Required Workshop Item**: **Keel** (`3835527459`, compatible with legacy Anchor Chain `3380210757`)
- **Third-Party Files Included**: **0** (built-in optional runtime compatibility patches for RSA air datalink & LRASM search altitude require no RSA files and no special mod load order)

## 1. Stage the Workshop Folder

Run from the repository root (outputs to `dist/Workshop/MissileRoute` by default):

```powershell
.\scripts\Pack-Workshop.ps1
# With a 1280x720 (<1 MB) JPG preview screenshot:
.\scripts\Pack-Workshop.ps1 -PreviewImage 'C:\path\to\preview.jpg'
```

Expected staged folder contents:

```text
MissileRoute/
├── _info.ini
├── MissileRoute.dll
├── LICENSE.txt
├── CHANGELOG.md
├── SHA256SUMS.txt
└── preview.jpg
```

## 2. Local Keel Test & In-Game Workshop Upload

1. **Test via Keel (NOT `BepInEx/plugins`)**:
   - Temporarily remove `<Sea Power>\BepInEx\plugins\MissileRoute` if present so BepInEx does not double-load the plugin.
   - Copy `dist/Workshop/MissileRoute/` into `<Sea Power>\Sea Power_Data\StreamingAssets\MissileRoute\`.
   - Launch Sea Power, enable **Keel** + **Missile Route** in **Mods**, and **fully restart** the game.
   - Press **`Ctrl+Shift+K`** to confirm Keel lists `Missile Route 1.0.0` with zero warnings.
2. **Vanilla-Only Sanity Test**:
   - Enable only **Keel + Missile Route**; launch stock `RGM-109B/C` and `RGM/AGM-84D` (verify 3-WP cap on `84D`, zero missing-asset errors).
3. **Full Mod-Stack Test (Unmodified RSA + AutoTOT + SATCOM + B-1B)**:
   - Confirm runtime compat enables `Datalink` on unmodified RSA `AGM-158C` & `AGM-84N` and keeps LRASM at `20 ft` sea-skimming regardless of load order.
   - Confirm routed launches bypass `AutoTOT`, track maneuvering fleets via `DynamicStrikePackage`, and survive mission save/load.
4. **Upload via Sea Power Mod Manager (`Create Mod`)**:
   - With Steam running, open **Mods -> Create Mod**:
     - **Mod Name**: `Missile Route`
     - **Folder Path**: `<Sea Power>\Sea Power_Data\StreamingAssets\MissileRoute`
     - **Preview Image**: `preview.jpg`
     - **Tags**: `Scripting`, `Realism`, `Weapons`, `Missile`
     - **Dependency IDs**: `3835527459` (Keel)
     - **Visibility**: `Hidden` (or `Friends Only`) for initial verification
   - Remove the local `StreamingAssets\MissileRoute` folder, subscribe to your hidden Workshop item, restart Sea Power, verify Steam delivery via `Ctrl+Shift+K`, and switch visibility to **Public**.

---

## 3. Steam Workshop Store Description (Ready-to-Paste BBCode)

```bbcode
[h1]Missile Route[/h1]
Plan realistic multi-waypoint cruise missile routes, multi-axis synchronized Time-on-Target (TOT) salvos, and closed-loop moving-fleet strikes directly on the 2D Tactical Display — for surface ships, submarines, and airborne aircraft.

[b]Requires [url=https://steamcommunity.com/sharedfiles/filedetails/?id=3835527459]Keel[/url][/b] (also works with legacy Anchor Chain). Enable both mods in the Mods menu and [b]fully restart Sea Power[/b]. No special mod load order required.

[b]Open-Source Repository (MIT License)[/b]: [url=https://github.com/Atlas8m/Sea-Power-Cruise-Missile-Route]https://github.com/Atlas8m/Sea-Power-Cruise-Missile-Route[/url]

[h2]Key Features[/h2]
[list]
[*][b]Interactive Multi-Waypoint Routing[/b]: Click [b]Missile Route +[/b] in the bottom-left corner of the Tactical Display to draw up to [b]12 trunk waypoints[/b] (drag any diamond in any mode, click any leg to insert, right-click to delete, full Undo).
[*][b]Up to 20 Simultaneous Targets & Mixed-Variant Salvos (All Mix)[/b]: Coordinate up to [b]20 independent target tabs (T1–T20)[/b] across multiple ships, submarines, and in-flight aircraft ([b][Air][/b]) in one unified strike package, mixing different missile variants and speeds automatically.
[*][b]1–8 Attack Axes & Configurable Sector (10°–360°)[/b]: Generate 1 to 8 color-coded terminal approach axes with selectable IP ring ([b]5 / 10 / 15 / 20 / 30 nm[/b]), sector arc ([b]10°–360°[/b]), and sector rotation ([b]Auto[/b] or ±15°), with automatic standoff flanks so rear axes never overfly the target. Every branch node is draggable.
[*][b]Closed-Loop Moving-Fleet Tracking (DynamicStrikePackage)[/b]: For datalink-capable missiles, a 12-second simulation-clock blue-side Fog-of-War tracker (freezes on Hold Last Good when all blue sensors lose track) smoothly updates the terminal surround ring with EMA damping, 150 s lead cap, bounded Elastic TOT, analytical outward delay doglegs, and 100% speed [b]TerminalSprint[/b] at the Commit Line. Non-datalink legacy missiles remain strictly open-loop.
[*][b]LRASM Cooperative Autonomous Target Selection (ATR Auto / Focus, LRASM-Only)[/b]: Exclusively for [b]AGM-158C / RGM-158C LRASM[/b], terminal salvos cooperatively distribute across detected live enemy warships weighted by saturation requirement, displacement, and approach geometry (strictly ignoring friendlies, civilians, and sinking ships while preserving native chaff/ECM), automatically retasking when ships start sinking. Toggle [b]ATR Focus[/b] anytime to concentrate all LRASMs on one target.
[*][b]Zero-Wait Air Dogleg Sync[/b]: Airborne flights at different distances pickle simultaneously at T=0 and egress immediately while their missiles burn excess TOT time along a range-safe lateral dogleg.
[*][b]Large-Wave Performance (300+ Missiles)[/b]: Time-sliced 16/frame command injection, chunked lightweight overlay rendering above 96 airborne missiles, and a one-click [b]Flt / Flt-[/b] active-route overlay toggle.
[*][b]Movable & Scalable UI[/b]: Drag the [b]::[/b] handle to reposition anywhere on the map (right-click to reset), scale [b]75%–175%[/b] ([b]A- / 100% / A+[/b]), and toggle inactive target ghosts ([b]AllT / 1T[/b]).
[/list]

[h2]Supported Weapons & Realistic Capabilities[/h2]
Works with [b]vanilla Sea Power[/b], [b]Red Storm Arsenal (RSA)[/b], and other community weapon packs using standard designations:
[list]
[*][b]Datalink Closed-Loop Tracking (up to 12 WPs + Elastic TOT)[/b]: [b]AGM-158C / RGM-158C LRASM[/b], [b]RGM-109M MST / Block IV–Va[/b], [b]RGM-184A NSM[/b], [b]AGM-84K SLAM-ER[/b], [b]AGM-84N Harpoon Block II+[/b] (any supported weapon with mid-course correction enabled).
[*][b]Open-Loop INS / GPS (up to 12 WPs, no in-flight retargeting)[/b]: Stock/RSA [b]TLAM-C / TASM[/b] (RGM/UGM-109B/C), [b]Harpoon Block II (84L)[/b] (fixed-cruise turbojet, pre-launch TOT stagger only).
[*][b]Harpoon Block 1C (RGM/AGM/UGM-84D)[/b]: Realistic [b]3-waypoint hardware limit[/b], open-loop INS, fixed-cruise (no mid-course speed throttling). Straight-line Harpoon Block 1A/1B (84A/B/C) remain excluded.
[/list]

[h2]Compatibility & Configuration[/h2]
[list]
[*][b]AutoTOT[/b]: Routed strikes automatically bypass AutoTOT without interfering with normal straight-line orders.
[*][b]SATCOM (AC Pack)[/b]: Compatible; yields during SATCOM target initialization and retarget refreshes.
[*][b]Red Storm Arsenal (RSA)[/b]: Includes optional runtime-only compatibility fixes (zero third-party files modified, load-order independent) for RSA air-launched [i]usn_agm_158c[/i] / [i]usn_agm_84n[/i] blue-side datalink and [i]usn_agm_158c[/i] / [i]usn_rgm_158c[/i] sea-skimming search altitude. Toggleable anytime in [i]BepInEx/config/com.atlas8m.seapower.missileroute.cfg[/i].
[*][b]Save / Load[/b]: Active missile routes, dynamic packages, and queued tasks serialize with mission saves.
[/list]

[h2]中文简介[/h2]
在二维战术地图上直接规划巡航导弹多航路点航线、多方向错峰同时到达（TOT）以及面向机动舰队的三层闭环动态追踪，支持水面舰艇、潜艇与在空载机（[b][Air][/b]）。
[list]
[*][b]前置要求[/b]：需要订阅并安装 [url=https://steamcommunity.com/sharedfiles/filedetails/?id=3835527459]Keel[/url]（亦兼容旧版 Anchor Chain），在 Mod 管理器同时勾选后[b]完全重启游戏[/b]；无需调整 Mod 排序，原版与 RSA / B-1B 等 Mod 均可直接使用。
[*][b]开源仓库（MIT）[/b]：[url=https://github.com/Atlas8m/Sea-Power-Cruise-Missile-Route]https://github.com/Atlas8m/Sea-Power-Cruise-Missile-Route[/url]
[*][b]核心功能[/b]：战术地图左下角点击 [b]Missile Route +[/b] 打开面板（可拖动/缩放 75%–175%）；支持最多 [b]20 个同时打击目标（T1–T20）[/b]、多弹种混打（[b]All Mix[/b]）、[b]1–8 方向[/b]可调扇区（[b]10°–360°[/b] 与朝向旋转、[b]5/10/15/20/30 nm[/b] 末端环）、空射多机队零等待折线补时，以及 300+ 枚大波次分帧优化与 [b]Flt[/b] 在飞叠层一键开关。
[*][b]动态追踪与拟真分级[/b]：带数据链弹种（LRASM / MST / NSM / SLAM-ER / 鱼叉 Block II+ 84N）启用 12 秒蓝方战争迷雾门控动态打击包（丢目标自动冻结、EMA 阻尼、弹性 TOT、解析解向外延迟折线、末端极速冲刺）；老式无数据链 TLAM-C / TASM 保持纯开环；鱼叉按真实型号分层（84D 限 3 航点定速开环、84L 12 航点定速开环、84N 双向数据链，排除直飞 84A/B/C）。
[*][b]LRASM 专属协同自主分弹（ATR Auto / Focus）[/b]：仅限 AGM-158C / RGM-158C LRASM，默认开启 [b]ATR Auto[/b] 自主协同分弹（可一键切 [b]ATR Focus[/b] 集火单舰）；按舰型/饱和权重/排水量与来袭方向自动分配给导引头或蓝方探测到的敌方存活军舰，排除友军与中立民船，不破坏箔条/干扰反制，目标开始下沉后其余在飞导弹自动转火。
[*][b]内置零冲突 RSA 兼容[/b]：不含任何第三方 INI 文件，仅在运行时为 RSA 空射 LRASM / AGM-84N 补齐蓝方数据链与掠海搜索高度（可在 [i]BepInEx/config/com.atlas8m.seapower.missileroute.cfg[/i] 中随时开关）。
[/list]

[h2]Troubleshooting / 反馈问题[/h2]
If the button does not appear, confirm [b]Keel[/b] is set up (KeelSetup.exe) and press [b]Ctrl+Shift+K[/b] in-game. When reporting issues on [url=https://github.com/Atlas8m/Sea-Power-Cruise-Missile-Route/issues]GitHub Issues[/url], please include [i]BepInEx/LogOutput.log[/i], [i]Player.log[/i], and your enabled mod list.
```
