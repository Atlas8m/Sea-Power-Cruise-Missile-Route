# Changelog

All notable changes to **Missile Route** are documented in this file.

## 1.1.0 (2027-01-02)
- **LRASM Autonomous Cooperative Target Selection (ATR + WDL, LRASM-exclusive)**:
  - Solves LRASM single-ship pile-on when engaging multi-ship enemy formations with `AGM-158C` / `RGM-158C` LRASM.
  - Adds a per-target **`ATR Auto` / `ATR Focus`** toggle button on the Missile Route panel (defaults to **`ATR Auto`**; enabled exclusively when LRASM is available). Non-LRASM missiles (TLAM / MST / NSM / SLAM-ER / Harpoon) never redistribute targets.
  - **Strict Fog-of-War & Native ECCM Preservation**: Builds the shared terminal target picture solely from onboard LRASM seeker echoes (`_sensorEchoesInRange`, active radar + passive ESM) and plotted blue-side `PlottingTable` tracks (including passive sonar contacts) within 35 nm; evaluates hostility via `Taskforce.RelationshipTo` (supporting custom `[Sides]` missions); excludes allies, neutrals, civilian/merchant ships, and already-destroyed/sinking/capsized hulls at both WDL and `SeekerBase.isValidTarget` level; never interferes with native chaff/noisemaker/decoy spoofing (`_lockedOnCountermeasure`).
  - **High-Value Weighted Geometry-Aware Allocation**: Distributes LRASMs proportionally using each warship's native `MissilesToSaturate`, displacement, role tier (Carrier > Cruiser/AAW > DDG/FFG > small craft), and hull integrity, preferring targets aligned with each missile's approach vector (`<= 60°` off-boresight, never assigning behind the beam), including both multi-waypoint and 0-WP direct launches from Missile Route.
  - **In-Flight BDA Reallocation**: Automatically retasks remaining LRASMs to surviving warships within 0.25 s as soon as a target starts sinking (`_isSinking` / `_capSized` / `IsDestroyed`), breaks off from dead wrecks if no live warship remains ahead, refreshes terminal steering cleanly out of snake-search/target-lost states, and persists across mission save/load (`MRP_LrasmAtr`).

## 1.0.0 (2026-12-26)
- Initial public release (`com.atlas8m.seapower.missileroute`, MIT License).
- Interactive pre-launch multi-waypoint route planning on the 2D Tactical Display (`Missile Route +` panel, movable via `::` handle, scalable `75%`–`175%`, up to 12 waypoints; realistic 3-waypoint hardware cap on Harpoon Block 1C `84D`).
- Supports surface ships, submarines, and in-flight aircraft (`[Air]`) across vanilla Sea Power and community weapon packs (`TLAM` / `TASM` / `MST`, `RGM/AGM-158C LRASM`, `RGM-184A NSM`, `AGM-84K SLAM-ER`, and realistic Harpoon tiers `84D` / `84L` / `84N`).
- Multi-target synchronized strike packages: up to 20 simultaneous target tabs (`T1`–`T20`), mixed-variant `All Mix` selection, `AllT` / `1T` inactive target ghost toggle, and `Flt` / `Flt-` airborne route overlay toggle for 300+ missile waves.
- 1–8 color-coded terminal attack axes with configurable sector arc (`10°`–`360°`), sector rotation (`Auto` or `±15°`), selectable IP ring (`5 / 10 / 15 / 20 / 30 nm`), global TOT deconfliction (`TOT 4s / 8s / 0s / Off`), and Zero-Wait Air Dogleg Sync for simultaneous multi-flight air launches.
- 3-layer closed-loop `DynamicStrikePackage` for datalink-capable missiles: 12 s simulation-clock blue-side Fog-of-War track estimator (`Hold Last Good` when blue sensors lose track), EMA damping + 150 s lead cap, 0.8 nm deadband, bounded Elastic TOT with O(1) outward delay doglegs, Commit Line / behind-the-beam 100% speed `TerminalSprint`, 16/frame time-sliced command injection, and O(1) swap-back cleanup.
- Built-in optional runtime compatibility patches for Red Storm Arsenal (`EnableRsaAirDatalinkCompat`, `EnableRsaLrasmSearchAltCompat`) with zero third-party files bundled and no mod load-order requirement.
- Compatible with `AutoTOT` (automatic bypass on routed strikes), `SATCOM`, and mission save/load.
- Default-off `Diagnostics.VerboseLogging` to keep `Player.log` clean during large salvos.
