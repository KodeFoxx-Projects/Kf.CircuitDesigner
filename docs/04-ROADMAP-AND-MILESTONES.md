# Implementation Roadmap & Milestones — `Kf.CircuitDesigner`

Every milestone ends in a **runnable, testable, enjoyable build** with concrete automated verification gates. Multi-car Race Mode is intentionally placed after Design Mode and Hotlap Lab are proven rock-solid.

---

## Milestone 0 — Clean Foundation & Desktop Shell *(Current Scaffold)*
**Goal:** Establish the `.NET 11 GA` Onion Architecture solution, central package management, clean modular TypeScript/PixiJS renderer skeleton, curated starter/Kenney asset pack, and passing build/unit-test baseline.

- **Deliverables:**
  - `Kf.CircuitDesigner.slnx` with all Core, Services, Persistence, Presentation, and Test projects.
  - `docs/01`–`docs/05` engineering specifications.
  - Curated `assets/packs/starter-v1/` and `assets/packs/kenney-racing-v1/` with unified `assets/catalog.json` and provenance records.
  - Modular `/renderer/` TypeScript build config and scene skeleton.
  - Smoke unit tests passing via `dotnet test`.

---

## Milestone 1 — Core Circuit Designer (Mode 1A: Sculpting the Track)
**Goal:** Make drawing and shaping a circuit immediately fun, responsive, and geometrically rock-solid.

- **Deliverables:**
  - Closed periodic cubic spline / Bezier-handle circuit editor in PixiJS (`Draw`, `Select/Move`, `Insert/Delete Node`, `Tangent Handle` tools) with grid snapping, undo/redo command stack, and smooth pan/zoom/fit camera.
  - Per-control-point road width and signed physical banking (`CrossfallDegrees`), plus global default width and CW/CCW travel direction toggle.
  - Immutable `TrackCompiler`: arc-length resampling (`1 m`), left/right boundary polygons, corner/straight segmentation, exact inner-edge self-intersection & pinch detection with visual highlight pins.
  - Live visual helpers: toggleable curvature comb, minimum-radius readout, road-width ruler, compile status pill (`Valid` / `Pinch warning` / `Invalid`).
  - Built-in starter circuits (cleanly authored): `Club Circuit`, `Banked Oval`, `Hairpin Sprint`, `Chicane Complex`, `Kart Technical`.
  - Local project save/open (versioned JSON + SQLite library index).
- **Gate:** Unit tests for closed-spline `C²` continuity, CW/CCW banking sign preservation, pinch detection, and real SQLite library persistence. Interactive drag latency p95 < 50 ms on Windows.

---

## Milestone 2 — Track Furnishings, Kerbs, Pit Lane, Sectors & Scenery (Mode 1B)
**Goal:** Turn raw ribbons into vivid, complete motorsport circuits ready to race on.

- **Deliverables:**
  - **Road-edge surface strips**: click-and-drag along left/right edges to paint `Kerb` (red/white, blue/white), `Gravel`, `Grass`, or `Asphalt Runoff` strips in canonical authoring coordinates, with optional "Suggest apex kerbs" draft helper that never overwrites locked user kerbs.
  - **Driveable pit lane**: dedicated pit-lane authoring tool (entry anchor, editable control points, pit boxes, speed-limit line, exit merge anchor) compiled as a valid road branch with overlap/merge validation.
  - **Sectors, corners & speed traps**: draggable 3-sector gates (`S1`/`S2`/`S3`), named corner markers (`T1`, `T2`, ...) independent from curvature regions, and speed-trap lines.
  - **Trackside barriers & scenery**: stamp/align/rotate/scale props from the extensible asset catalog (tyre walls, metal barriers, grandstands, pit buildings, marshal huts, trees, tents) with subtle ground shadows and optional quick-dress scenery helper.
- **Gate:** CW/CCW direction flip keeps all kerbs, runoff strips, banking, and pit-lane anchors aligned to the exact same physical corners (unit-tested).

---

## Milestone 3 — Real Racing-Line Optimizer (Mode 2A: The Math Engine)
**Goal:** Solve the exact problem that broke TrackLab—compute smooth, car-specific, physically valid racing lines directly on any designed circuit.

- **Deliverables:**
  - Native C# **Periodic Minimum-Curvature QP Solver** (Stage 1) respecting exact car width, edge margin, and authored kerb-clip strips.
  - Native C# **Combined-Grip Friction-Ellipse Velocity Profile** (Stage 2) with aerodynamic downforce/drag, powertrain force curve, signed banking, and surface $\mu$.
  - Native C# **Minimum-Time Refinement Pass** (Stage 3) that discovers genuine late apexes before straights and optimal chicane compromises.
  - Four calibrated vehicle profiles (`Open-Wheel`, `GT3`, `Touring`, `Kart`) with distinct mass, wheelbase, aero, power, brakes, width, and tyre stiffness.
  - Visual overlays in the PixiJS world: toggleable Centreline vs. Minimum-Curvature vs. Time-Optimal line, speed-heatmap colouring, braking-point markers, apex markers, and predicted lap/sector time breakdown.
  - Async solver execution with cancellation so editing a corner smoothly updates the racing line without freezing the UI.
- **Gate:** All racing-line fixtures pass (Oval CW/CCW, Hairpin late-apex beats centreline & min-κ, Chicane zero cliffs, Narrow Kart zero edge clipping).

---

## Milestone 4 — Dynamic Tyre Physics, Single-Car Hotlap Lab & Real Telemetry (Mode 2B)
**Goal:** Watch a real racecar follow your circuit, feel like a great motorsport sandbox, and analyze every metre with factual telemetry.

- **Deliverables:**
  - Fixed `1/120 s` **3-DOF Dynamic Bicycle + Longitudinal Load Transfer** with smooth Pacejka/Fiala saturating tyres, combined-slip friction ellipse, 4-wheel surface footprint sampling (`Asphalt`, `Kerb`, `Gravel`, `Grass`), and gear/RPM powertrain model.
  - **Path-Following Driver Controller** (curvature feedforward + Stanley + slip-aware braking/throttle) with honest `Safe` / `Balanced` / `Push` / `Limit` strategies (never inflating $\mu$).
  - **Hotlap Lab UX**: play/pause/step/reset, `0.25×`–`4×` single-clock playback, follow camera with smooth zoom/pan override, vivid car livery colour picker, ghost car comparison, live sector splits & delta bar, skidmarks/tyre smoke cues at high slip, and Web Audio engine/tyre/kerb audio (RPM-driven procedural fallback + CC0 sample-bank support).
  - **Factual Telemetry & Analysis**: batched SQLite run persistence, synchronized distance-axis charts (**Speed km/h or mph**, **Throttle/Brake %**, **Lateral & Longitudinal g**, **Tyre Utilisation %**, **Line Deviation m**), clickable corner cards (`Entry / Apex / Exit speed`, `Peak g`, `Braking distance`, `Banking`), and two-lap A/B comparison (same track revision or flagged mismatch).
- **Gate:** Physics unit tests (combined grip, understeer saturation, signed banking, `dt/2` convergence, `1×` vs `2×` determinism) + real SQLite telemetry integration tests + live Windows screenshot/FPS check.

---

## Milestone 5 — Multi-Car Race Mode (Mode 3 — Dedicated Mode)
**Goal:** Add a dedicated, fun, physically credible multi-car racing mode on top of the proven single-car engine.

- **Deliverables:**
  - Separate **Race Mode** workspace: build a grid of 2–8 cars (mixed or single class, distinct liveries & 2-letter badges), standing/rolling grid or pit-lane release, race lap target.
  - **Opponent-Aware Local Tactical Planner**: evaluates feasible 2–5 s candidate corridors (`Follow`, `PassLeft`, `PassRight`, `SideBySide`, `Defend`, `Abort`, `Rejoin`) respecting car widths, upcoming corner geometry, and actual braking distances—never teleporting or passing through cars.
  - Real oriented-bounding-box (OBB) vehicle contact impulse + incident events.
  - Compact broadcast-style timing tower (position, gap, last/best lap, sector colours, follow/solo-audio buttons) and explainable passing event log (`Committed inside T3`, `Aborted: exit width 0.4 m short`).
- **Gate:** Deterministic two-car passing, abort-on-narrow-entry, and 8-car 60 FPS Windows benchmark scenarios.

---

## Milestone 6 — Extensions, Polish & Packaging
**Goal:** Add banked high-value features and ship a clean Windows desktop build.

- **Deliverables:**
  - **Hotlap Session Program Modes & Per-Session Telemetry / Braking Log** *(implemented ahead of M6 — inspired by TrackLab's Reconnaissance / Push flow, rebuilt on honest 120 Hz physics)*:
    - Hotlap Lab session programs: **Reconnaissance** (2-lap sighting run, conservative braking & line discovery), **Long Run** (multi-lap stint for consistent telemetry collection), and **Qualifying Push** (full attack on optimal line, honest `<= 1.0` tyre grip) — all supporting `0.5×`–`4×` single-clock speedups.
    - **Persistent Per-Session Log in SQLite** storing every session's circuit revision, car class, program mode, strategy, completed laps, S1/S2/S3 split times, and real per-corner **Braking Zone Analysis** (entry speed, apex speed, exit speed, peak braking g, braking distance, trail-braking duration).
    - Interactive **Session Log & Braking Drawer** to inspect current & saved sessions across runs, plus clean JSON/CSV export in M6.
  - **Scaled Reference Image Underlay** *(banked from Design Mode Q2#3)*: load PNG/JPG circuit map into `UnderlayLayer`, set two-point metre scale calibration, opacity & lock toggle, and trace circuits accurately.
  - **Track Conditions & Surface Evolution**: `Green`, `Normal`, `Rubbered`, `Wet` presets with deterministic grip lattice affecting both physics and racing-line solver.
  - **Expanded Asset & Audio Packs**: import pipeline for additional CC0 sprite packs, road textures, and multi-RPM engine audio loops.
  - **Clean Map & Data Export**: high-resolution JPEG/PNG circuit map export + factual JSON/CSV telemetry & geometry sidecar.
  - **Windows Release Verification**: 100%/125%/150% DPI checks, 1366×768 & 1920×1080 layouts, offline startup test, and packaged Windows installer/publish.
