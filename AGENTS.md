# AGENTS.md — Shared Instructions for Cursor & Antigravity

This file is the shared workspace entry point for both **Cursor** and **Antigravity** agents working on `Kf.CircuitDesigner`. Scoped rules live in `.cursor/rules/*.mdc` (Cursor) and `.agents/rules/*.md` (Antigravity) and point back here and to `docs/` as the single source of truth.

## Project Summary

- **Product**: `Kf.CircuitDesigner` (root namespace `Kf.CircuitDesigner`).
- **Stack**: `.NET 11 GA` (`global.json` pinned to `11.0.100`), MAUI Blazor Hybrid (Windows-first), MudBlazor, modular TypeScript PixiJS v8 WebGL renderer (`/renderer/`), EF Core SQLite, MediatR, xUnit.
- **Modes**:
  1. **Design Mode** (spline sculpting, kerbs/runoff, pit lane, sectors, corners, CW/CCW, speed traps, scenery; reference image underlay banked for M6).
  2. **Hotlap Lab** (single-car racing-line solver + tyre-force physics + ghost + factual telemetry).
  3. **Race Mode** (separate dedicated multi-car racing mode in M5).
- **Authoritative Docs**: Read `docs/01-LESSONS-FROM-TRACKLAB.md`, `docs/02-ARCHITECTURE-AND-DOMAIN.md`, `docs/03-RACING-LINE-AND-PHYSICS-SPEC.md`, `docs/04-ROADMAP-AND-MILESTONES.md`, and `docs/05-ASSETS-AND-VISUAL-STYLE.md` before modifying architecture or physics.

## Non-Negotiable Engineering Rules

1. **Onion Architecture**:
   - `Core.Shared` -> zero project references.
   - `Core.Domain` -> `Core.Shared` only (never EF Core, MAUI, MudBlazor, PixiJS, or MediatR).
   - `Core.Application` -> `Core.Shared`, `Core.Domain`. Feature-grouped CQRS via MediatR for user workflows only (never per 120 Hz tick).
   - `Services.Geometry`, `Services.Simulation`, `Services.Analysis` -> depend inward on `Core.Domain` and `Core.Shared`. Keep `Services.Simulation` decoupled from `Services.Geometry` via immutable domain models (`CompiledTrack`, `PlannedTrajectory`).
   - `Presentation.UI` -> `Core.Application` and `Core.Domain` (never `Persistence.SQLite` directly).
   - `Presentation.Desktop` -> composition root.
2. **Real Racing Lines, Never Heuristic Band-Aids**:
   - Solve closed periodic `C²` minimum-curvature QP inside exact vehicle-width corridors, compute speed via combined-grip friction-ellipse forward/backward sweeps, and refine for minimum lap time smoothly.
   - Never add multi-pass heuristic cliff-killers, hard-coded corner-template percentages, or effort multipliers above `1.0` tyre grip.
3. **Honest Physics & Telemetry**:
   - All internals use SI units (`m`, `s`, `rad`, `m/s`, `m/s²`, `N`, `kg`). Convert to `km/h`/`mph` and `g` only in UI/export adapters.
   - Single fixed-step simulation clock (`1/120 s`); never apply playback speed twice; never tie physics stepping to UI render timers.
   - Never plot fabricated chart data or teleport cars onto the racing line.
4. **Modular Renderer & Extensible Assets**:
   - Keep `/renderer/src/` split into small focused TypeScript modules (`camera/`, `layers/`, `interaction/`, `assets/`, `sim/`).
   - All sprites/audio load from `assets/packs/<pack-id>/` via `assets/catalog.json` with procedural PixiJS fallback.
5. **Testing**:
   - Unit tests (`Kf.CircuitDesigner.UnitTests`) for geometry, QP solver, physics laws, and domain invariants.
   - Integration tests (`Kf.CircuitDesigner.IntegrationTests`) must use real physical SQLite files—never EF Core InMemory.
   - Never claim a test passed or a Windows UI check succeeded without running it.
