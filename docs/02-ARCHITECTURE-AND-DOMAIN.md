# Architecture and Domain Design — `Kf.CircuitDesigner`

## 1. Product Vision & Modes

**Kf.CircuitDesigner** is a local-first Windows desktop application (`.NET 11 GA`, MAUI Blazor Hybrid, MudBlazor, modular PixiJS WebGL) that feels responsive and enjoyable like a motorsport game while computing honest racing lines and vehicle dynamics.

The application is organized around **three distinct workspace modes** sharing one persistent PixiJS circuit world and camera:

1. **Design Mode** *(Primary Focus — Milestone 1–2)*: Draw and sculpt smooth closed circuits with live curvature and pinch feedback, adjust width and physical banking, paint road-edge kerbs and runoff aprons, author a driveable pit lane, place barriers and scenery, configure CW/CCW travel direction, 3 sectors, corner names, and speed traps. *(A scaled reference-image underlay layer is reserved in the layer stack for a later milestone.)*
2. **Hotlap Lab** *(Primary Focus — Milestone 3–4)*: Put one car on your circuit. Inspect the mathematically solved racing line (minimum-curvature and time-optimal), watch the racecar actually brake, turn, clip kerbs, and accelerate under tyre-force physics, chase your ghost lap, toggle speed/grip/g-force overlays, and read factual telemetry graphs and corner cards.
3. **Race Mode** *(Dedicated Later Mode — Milestone 5)*: Multi-car standing or rolling starts, opponent-aware local tactical AI (follow, pass left/right, defend, abort, rejoin), real vehicle-to-vehicle contact, live timing tower, and explainable overtaking analysis.

## 2. Solution Structure & Dependency Direction

`Kf.CircuitDesigner.slnx` follows the project handbook's Onion Architecture strictly:

```text
/Kf.CircuitDesigner.slnx
/Directory.Build.props              # net11.0, C# latest, Nullable, ImplicitUsings, CPM
/Directory.Packages.props           # Central Package Management
/global.json                        # Pinned .NET 11.0.100 GA SDK

/src/core/
  Kf.CircuitDesigner.Core.Shared        # Primitives, Vec2, Result<T>, units, asset catalog DTOs
  Kf.CircuitDesigner.Core.Domain        # TrackDraft, CompiledTrack, VehicleProfile, RacingLine, LapTelemetry
  Kf.CircuitDesigner.Core.Application   # Feature-grouped CQRS (MediatR), FluentValidation, port interfaces

/src/services/
  Kf.CircuitDesigner.Services.Geometry    # Periodic spline compiler, pinch checks, QP racing-line solver, speed solver
  Kf.CircuitDesigner.Services.Simulation  # Fixed-step 120 Hz dynamic bicycle, tyre/powertrain models, controller, (later) Race AI
  Kf.CircuitDesigner.Services.Analysis    # Corner metrics, lap delta alignment, comparison & export reports

/src/persistence/
  Kf.CircuitDesigner.Persistence.SQLite   # EF Core SQLite projects, versioned runs, batched telemetry storage

/src/presentation/
  Kf.CircuitDesigner.Presentation.UI      # Razor Class Library (MudBlazor shell, Design/Hotlap/Race panels, charts)
  Kf.CircuitDesigner.Presentation.Desktop # MAUI Blazor Hybrid Windows host (composition root, native storage, assets)

/renderer/                                # Modular TypeScript + PixiJS v8 WebGL scene bundled into Presentation.UI/wwwroot
/assets/                                  # Extensible pack-based visual & audio assets + provenance manifests

/tests/
  Kf.CircuitDesigner.UnitTests            # Deterministic xUnit tests for geometry, QP solver, physics, domain invariants
  Kf.CircuitDesigner.IntegrationTests     # Real physical SQLite tests (never EF InMemory) & end-to-end compile/sim runs
```

### Dependency Rules
- `Core.Shared` has zero project dependencies.
- `Core.Domain` depends only on `Core.Shared`. It never references EF Core, MAUI, MudBlazor, PixiJS, or MediatR.
- `Core.Application` depends on `Core.Shared` and `Core.Domain`. Feature handlers use MediatR and FluentValidation for **user-level workflows** (create/save/open track, compile track, compute racing line, export lap). MediatR is **never** called on the 120 Hz simulation tick.
- `Services.Geometry`, `Services.Simulation`, and `Services.Analysis` depend inward on `Core.Domain` (and `Core.Shared`). `Services.Simulation` may consume immutable `CompiledTrack` and `PlannedTrajectory` value objects from `Core.Domain` so `Services.Geometry` and `Services.Simulation` stay decoupled from each other.
- `Persistence.SQLite` implements `Core.Application` storage interfaces against real SQLite files.
- `Presentation.UI` depends on `Core.Application` and `Core.Domain` (never `Persistence.SQLite` directly).
- `Presentation.Desktop` is the composition root registering `AddAndConfigureApplication()`, `AddAndConfigureGeometry()`, `AddAndConfigureSimulation()`, `AddAndConfigureAnalysis()`, and `AddAndConfigureSqlite()`.

## 3. Canonical Coordinate & Sign Conventions

All physics, geometry, and persistence use **SI units** (metres, seconds, radians, m/s, m/s², Newtons, kg). Display units (`km/h` default, `mph` toggle, `g = a / 9.80665`) are converted only in UI/export adapters.

- **World plane**: Right-handed 2D `(X, Y)` in metres (`+X` east, `+Y` north; PixiJS flips screen Y cleanly in the world container transform).
- **Heading $\psi$**: Radians counter-clockwise from `+X`. Forward tangent $\mathbf{t} = (\cos\psi, \sin\psi)$; left normal $\mathbf{n} = (-\sin\psi, \cos\psi)$.
- **Frenet coordinates $(s, d)$**:
  - $s \in [0, L)$ is arc length along the **active driving direction**, starting at Start/Finish ($s = 0$).
  - $d$ is signed lateral offset along the **driving-direction left normal**: $d > 0$ is left of centreline, $d < 0$ is right of centreline.
- **Curvature $\kappa(s)$**: Signed $d\psi/ds$ in $\text{m}^{-1}$. $\kappa > 0$ = left-hand corner; $\kappa < 0$ = right-hand corner.
- **World-fixed banking (crossfall) $\beta$**:
  - Authored against the **authoring spline's left edge**: $\beta > 0$ means the authored left edge is higher than the authored right edge.
  - When driving direction reverses relative to authoring direction, the compiler negates the compiled crossfall relative to the driving-left normal so the physical terrain never flips upside down.
- **Surface strips (kerbs, runoff, alternate surfaces)**:
  - Authored on canonical authoring-frame intervals $[u_{\text{start}}, u_{\text{end}}]$ and authoring side (`Left` / `Right` / `Both`).
  - During compilation, `TrackCompiler` maps authoring intervals and sides deterministically into active driving-frame $(s_{\text{start}}, s_{\text{end}})$ and driving side (`Left` ↔ `Right` swapped when reversed). This eliminates TrackLab's kerb-shift bug permanently.

## 4. Modular PixiJS Renderer & UI Architecture

Instead of one monolithic script, `/renderer/src/` is structured into focused TypeScript modules:

```text
/renderer/src/
  main.ts                  # Lifecycle bootstrap & JSInterop bridge surface
  types.ts                 # Shared strongly-typed DTOs matching C# JSON contracts
  camera/CameraRig.ts      # Pan, cursor-anchored zoom, fit-to-track, smooth follow-car, screen↔world math
  assets/AssetLoader.ts    # Extensible pack loader, texture caching, car recolour masks, procedural fallback
  layers/
    UnderlayLayer.ts       # Reserved empty layer for future scaled reference-image tracing
    TerrainLayer.ts        # Ground plane, subtle grid, grass/terrain tiles
    RoadLayer.ts           # Compiled asphalt ribbon, pit lane branch, kerbs, runoff aprons, lane markings, start/sectors/speed-traps
    SceneryLayer.ts        # Trackside barriers, tyre walls, grandstands, trees with shadow pass & culling
    DraftEditorLayer.ts    # Control points, Bezier tangent handles, live curvature comb, pinch markers, kerb handles
    OverlayLayer.ts        # Planned racing line (dashed), observed trace (solid), braking/apex markers, speed/g heatmap
    VehicleLayer.ts        # Recolourable car sprites, drop shadows, car badges, ghost car, skid/rubber marks
  interaction/
    ToolController.ts      # Clean state machine per active tool (Select, DrawSpline, SculptTangent, PaintKerb, PitLane, Scenery)
    HitTester.ts           # Spatial queries for nodes, handles, edges, kerbs, scenery, and cars
  sim/PoseInterpolator.ts  # Render-behind linear/angular interpolation from immutable C# snapshots
```

### Runtime Threading & Cadence Contract
- **Physics loop** (C# background timer/task, `Stopwatch` monotonic clock): fixed `dt = 1/120 s`, single playback-rate accumulator, bounded catch-up, zero allocations per tick where practical.
- **UI telemetry** (Blazor/MudBlazor): consumes immutable `SimulationSnapshot` at **15 Hz** (never per 120 Hz tick).
- **Canvas rendering** (PixiJS): `requestAnimationFrame` at monitor refresh (60+ FPS), interpolating between the two most recent pose snapshots pushed at ~30–60 Hz.
- **Racing-line solver** (C# `Task.Run` with `CancellationToken`): runs off the UI thread on immutable `CompiledTrack` snapshots; editor stays 100% responsive while showing a subtle solving indicator.

## 5. Persistence Strategy

- **Circuit projects** (`TrackDraft`): stored as human-readable versioned JSON files (easy to share, version-control, and bundle as built-in demo circuits) indexed in SQLite for fast library browsing, recent projects, and auto-backup.
- **Hotlap / Race telemetry runs**: stored in **real SQLite** (`Persistence.SQLite`) using batched writes from a bounded `Channel<TelemetrySample>` so the 120 Hz physics loop never blocks on disk I/O. Every saved run records `TrackGeometryHash`, `VehicleProfileId`, `SolverVersion`, `PhysicsVersion`, `Seed`, and `ConditionsHash` so lap comparisons are always reproducible and honest.
