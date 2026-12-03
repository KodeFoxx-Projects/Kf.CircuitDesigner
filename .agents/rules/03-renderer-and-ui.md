---
trigger: model_decision
description: Apply when building or updating the PixiJS renderer, F1-inspired MudBlazor UI panels, direct-manipulation controls, camera rig, HUD, or asset pipeline.
---

# Renderer, UI/UX & Game Feel Standards

Follow `docs/05-ASSETS-AND-VISUAL-STYLE.md` and `docs/06-UI-UX-AND-GAME-FEEL.md`:

- Keep `/renderer/src/` modular (`camera/`, `layers/`, `interaction/`, `assets/`, `sim/`). Do not collapse rendering, hit-testing, and camera state into a single monolithic file.
- Use the F1-inspired motorsport design language: deep obsidian/carbon surfaces (`#0B0B10` / `#15151E`), `#E10600` default motorsport accent with Domain/CQRS/SQLite accent-only theming (`SetThemeAccent.Command` — base dark surfaces stay invariant), diagonal speed-stripe header chrome, halftone livery cards, photo-backed circuit cards (Pexels/Unsplash API via `IMediaBackdropProvider` with offline cache/fallback), tabular numerals, and generous PC-first clickable targets.
- Car livery colours are editable and persisted via Domain + CQRS (`SetVehicleLivery.Command`), while car grade/category and physical vehicle parameters remain strictly immutable.
- Keep Razor UI split into focused reusable components (`TopNavBar`, `PaddockHub`, `CircuitCard`, `VehicleClassCard`, `DesignToolRail`, `DesignInspector`, `StageBottomBar`) driven by Domain & MediatR CQRS—never bloat one giant page file or put domain logic in PixiJS.
- Keep the PixiJS track world full-bleed and canvas-first in Design, Hotlap Lab, and Race modes; never put per-frame animated scene objects in Razor components.
- Throttle Blazor HUD/telemetry refreshes to ~10–20 Hz from immutable snapshots; run PixiJS visuals on `requestAnimationFrame` with pose interpolation.
- Prioritize tactile direct-manipulation controls (drag handles, live curvature/pinch preview, smooth cursor-anchored zoom, spring follow-cam, keyboard shortcuts that do not hijack text inputs).
- Load sprites and audio via `assets/catalog.json` (`assets/packs/<pack-id>/`) with crisp procedural PixiJS fallbacks so packs remain extensible without code edits.
- Keep `UnderlayLayer` reserved in the layer stack for future reference-image tracing (M6).
