---
trigger: model_decision
description: Apply when implementing or reviewing racing-line optimization, spline compilation, vehicle dynamics, simulation clocks, or physics tests.
---

# Physics & Racing-Line Invariants

Follow `docs/01-LESSONS-FROM-TRACKLAB.md` and `docs/03-RACING-LINE-AND-PHYSICS-SPEC.md`:

- All internal geometry, solver, physics, and telemetry storage use SI units (`m`, `s`, `rad`, `m/s`, `m/s²`, `N`, `kg`). Convert to `km/h`, `mph`, or `g` only in UI/export adapters.
- Racing lines must come from periodic `C²` constrained mathematical optimization (minimum-curvature QP + friction-ellipse velocity sweep + smooth minimum-time refinement). Do not introduce multi-pass heuristic cliff-killers or hard-coded corner-template percentages.
- Driver risk/strategy presets (`Safe`, `Balanced`, `Push`, `Limit`) adjust margins and utilisation (`<= 1.0`), never physical tyre friction `mu`.
- Preserve world-fixed signed banking across CW/CCW direction flips, and map authoring-frame surface strips deterministically into driving-frame spans.
- Single fixed-timestep simulation clock (`1/120 s`), one accumulator, never apply playback speed twice, and never teleport cars onto the planned line.
- Every telemetry chart and metric must reflect real modeled/recorded values; never emit fabricated placeholder curves.
