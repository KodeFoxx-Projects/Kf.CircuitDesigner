---
trigger: always_on
description: Onion Architecture dependency boundaries and .NET 11 / C# conventions for Kf.CircuitDesigner
---

# Architecture & Dependency Boundaries

Follow `AGENTS.md` and `docs/02-ARCHITECTURE-AND-DOMAIN.md`:

- `Core.Shared` has zero project references.
- `Core.Domain` may reference only `Core.Shared`. Never reference EF Core, MAUI, MudBlazor, PixiJS, or MediatR from Domain.
- `Core.Application` uses feature-grouped CQRS (MediatR) for user workflows only. Never dispatch MediatR commands on the 120 Hz simulation tick.
- `Services.Geometry`, `Services.Simulation`, and `Services.Analysis` depend inward on `Core.Domain` and `Core.Shared`. Keep `Services.Simulation` decoupled from `Services.Geometry` via immutable Domain types (`CompiledTrack`, `PlannedTrajectory`).
- `Presentation.UI` may reference `Core.Application` and `Core.Domain`, never `Persistence.SQLite` directly.
- Integration tests against SQLite must use real physical SQLite database files, never EF Core InMemory.
- Keep target framework, C# version, nullable, implicit usings, and Central Package Management in root `Directory.Build.props` and `Directory.Packages.props`.
