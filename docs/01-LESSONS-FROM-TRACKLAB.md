# Lessons Learned from `Kf.TrackLab`

This document records the concrete defects and architectural traps observed in the predecessor repository (`F:\ReposKf\Kf.TrackLab`) so `Kf.CircuitDesigner` avoids repeating them from day one. We are not porting TrackLab's code; we are carrying forward only its validated intent, toolchain findings, and clean visual assets.

## 1. Why the Racing Line Broke

In `Kf.TrackLab`, `TrajectoryPlanner.cs` and `RacingLineGeometry.cs` (~1,900 lines combined) tried to produce a racing line by stacking competing geometric heuristics instead of solving a single smooth constrained optimization problem:

- **Heuristic fighting**: `BuildOutInOutOffsets` classified corners using hard-coded Driver61 templates and 70 m approach/exit ramps, then ran a 2-round single-node coordinate poke (`OptimizeLaterals`), then ran `ProtectApexInside`, `ReboostOpenExit`, `SettleLateralContinuity`, and a 256-iteration `KillResidualCliffs` shrink loop. Each pass undid the previous pass and introduced sudden lateral step changes ("cliffs").
- **Artificial curvature clamping**: Lateral cliffs produced huge `d²lat/ds²` curvature spikes, which made the speed pass collapse to `4 m/s`. TrackLab patched the symptom by clamping `d²lat` in `PathCurvatureRoadDominant` and adding `SoftenResidualCliffPlan`, detaching planned curvature from the actual polyline geometry.
- **Missing combined grip in the speed profile**: `BuildPass2Speeds` applied full `MaxBrakeForceNewtons / m` and full `MaxEngineForceNewtons / m` during the backward/forward sweeps without subtracting the tyre friction already consumed by lateral acceleration (`v²|κ|`). It also omitted aerodynamic drag during acceleration.
- **Grip inflation via driver effort**: `EffortSpeedScale` scaled planned corner speeds up to `1.02×` (`Push`) and `1.05×` (`Limit`), asking the car to drive faster than its physical peak friction. Cars then slid off-track, triggering a sprawling runtime `PlanMitigation` / "off-track relearning" band-aid inside the simulator.

### Guardrail for `Kf.CircuitDesigner`
- Solve a genuine **periodic minimum-curvature Quadratic Program (QP)** inside the exact car-width corridor first, so smoothness and `C²` wraparound continuity hold by construction (zero cliff-killer passes).
- Compute the velocity profile with a true **friction-ellipse combined-grip forward/backward solver** (including aerodynamic downforce, drag, powertrain limit, and signed banking).
- Refine for **minimum lap time** on top of the smooth QP basis so late apexes and chicane compromises emerge from integrated lap time, never hard-coded templates.
- Driver risk modes (`Safe`, `Balanced`, `Push`, `Limit`) adjust margins, lookahead, and target utilisation ($\le 1.00$), never tyre friction $\mu$.

## 2. Physics & Clock Coupling Bugs

- **Monolithic simulator (`BicycleSimulator.cs`, 2,768 lines)**: Physics stepping, steering/braking control, off-track recovery, pit-lane traversal, overtaking state machines, blue flags, lap timing, and trail recording all lived in one class.
- **Dynamic bicycle simplifications**: Forward Euler integration at `1/120 s` used hard-clipped linear cornering stiffness instead of a smooth saturating tyre curve, omitted longitudinal weight transfer under braking/acceleration, and reported `dvx`/`dvy` directly as `Ax`/`Ay` without centripetal terms (`r·vy`, `r·vx`).
- **Clock & UI coupling**: Earlier revisions applied playback speed in both the UI timer and physics step, and tied simulation ticking to Blazor `StateHasChanged` callbacks.

### Guardrail for `Kf.CircuitDesigner`
- Keep simulation modules small and single-purpose: `VehicleDynamics`, `TyreModel`, `PowertrainModel`, `PathFollowerController`, `SurfaceSampler`, `SimulationClock`, `TelemetryRecorder`, and (later in Mode 3) `LocalTacticalPlanner`.
- One fixed-timestep clock (`1/120 s`), one accumulator, immutable snapshots published to the UI at 10–20 Hz, and PixiJS `requestAnimationFrame` interpolation completely decoupled from physics stepping.

## 3. Geometry & Coordinate Frame Pitfalls

- **Authoring vs. driving direction mismatch**: Reversing sample order for clockwise tracks broke surface-band arc fractions (`SurfaceBandGeometry`), shifting kerbs away from their authored corners.
- **Uncontrolled spline pinches**: Centripetal Catmull-Rom gave designers no direct tangent control and allowed tight inner-edge self-intersections that were only detected after compilation.
- **Monolithic TypeScript renderer (`renderer/src/main.ts`, 1,718 lines)**: Mutable module-level globals handled rendering, pointer hit-testing, control-point dragging, camera follow, and pose interpolation in one file.

### Guardrail for `Kf.CircuitDesigner`
- Store all authored geometry in **one canonical coordinate frame** (right-handed world metres, canonical spline parameter `u ∈ [0, N)`), and compile an immutable `CompiledTrack` snapshot that maps direction reversal cleanly for kerbs, banking, sectors, and speed traps with unit-tested CW/CCW symmetry.
- Support smooth **closed periodic cubic spline / Bezier-handle editing** with live curvature combs, minimum corner-radius readouts, and instant pinch highlighting while dragging.
- Split the TypeScript PixiJS renderer into small ES modules (`camera`, `layers`, `tools`, `interaction`, `assets`, `bridge`).

## 4. Product Scope & Feel

- TrackLab tried to build multi-car racing, pit lanes, track evolution, audio, export sidecars, and real-circuit fixtures all at once while the core track designer and single-car racing line were still unstable.
- Telemetry charts shipped with placeholder curves (`70 - (i % 20)`) instead of recorded data.

### Guardrail for `Kf.CircuitDesigner`
- Build in strict, playable milestones:
  1. **Mode 1 — Circuit Designer**: tactile, fast, game-like editor with crisp visual feedback.
  2. **Mode 2 — Hotlap Lab (Single Car)**: real racecar racing line + real tyre physics + live ghost + factual telemetry charts.
  3. **Mode 3 — Race Mode (Multi-Car)**: separate mode built only after Modes 1 and 2 pass their quantitative physics and UX gates.
- Never display fabricated telemetry or unverified metrics. Every graph plots recorded SI simulation data.
