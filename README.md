<div align="center">

# 🏁 Kf.CircuitDesigner

**A Windows-first Motorsport Circuit Designer, Mathematical Racing-Line Optimizer & 120 Hz Racecar Physics Sandbox**

[![.NET 11 GA](https://img.shields.io/badge/.NET-11.0.100%20GA-512BD4?style=for-the-badge&logo=dotnet&logoColor=white)](https://dotnet.microsoft.com/)
[![MAUI Blazor Hybrid](https://img.shields.io/badge/MAUI-Blazor%20Hybrid-7B2CBF?style=for-the-badge)](https://learn.microsoft.com/dotnet/maui/)
[![PixiJS v8 WebGL](https://img.shields.io/badge/PixiJS-v8%20WebGL-E72264?style=for-the-badge)](https://pixijs.com/)
[![SQLite](https://img.shields.io/badge/EF%20Core-SQLite-003B57?style=for-the-badge&logo=sqlite&logoColor=white)](https://www.sqlite.org/)
[![xUnit Tests](https://img.shields.io/badge/Tests-47%20Passing-22C55E?style=for-the-badge)](#running-tests)
[![License: Unlicense](https://img.shields.io/badge/License-Unlicense-blue?style=for-the-badge)](LICENSE)

*Built to feel as crisp and alive as a modern motorsport game — powered by honest SI-unit physics, real quadratic-programming racing lines, closed-loop trajectory learning, and zero heuristic shortcuts.*

<br/>

<img src="docs/screenshots/01-paddock-hub.png" alt="Kf.CircuitDesigner Paddock Hub — Circuit Calendar and Bespoke Garage" width="100%" />

</div>

---

## 🎯 Project Goals & Engineering Philosophy

Most 2D track builders either fake racing lines with heuristic corner percentages or teleport cars along rails. **Kf.CircuitDesigner** was engineered from day one around four non-negotiable principles:

1. **Real Mathematical Racing Lines — Never Band-Aids**
   - Solves a closed periodic $C^2$ **Minimum-Curvature Quadratic Program (ADMM + SQP)** inside exact vehicle-width track corridors, runs a **combined-grip friction-ellipse forward/backward velocity sweep** (with signed physical banking and speed-dependent aero downforce), and performs **smooth minimum-time refinement** to discover true late apexes and linked-corner sacrifices.
2. **Honest 120 Hz Physics & Telemetry**
   - Every car drives exclusively through physical steering, throttle, and brake actuators (`DynamicBicycleModel` + Pacejka Magic Formula tyres + dynamic Brake-by-Wire/EBD + 4-wheel surface footprint sampling).
   - All internals use strict **SI units** (`m`, `s`, `rad`, `m/s`, `m/s²`, `N`, `kg`); display units (`km/h`, `g`) exist only in UI adapters. Tyre friction never exceeds `1.0 × PeakDryMu`.
3. **Closed-Loop Trajectory Learning (Levels 1–3)**
   - Clean 120 Hz laps continuously teach the engine what actually works best for each car's real chassis dynamics — capturing **Best Realized Laps** and per-corner insights (**Level 1**), smoothly refining corner-to-exit-straight trajectories strictly inside legal corridors (**Level 2**), and separating learned knowledge by physical circumstance (**Dry Qualifying**, **Worn Tyres**, **Wet Track**, and **Race Mode Validated Passing Arcs** — **Level 3**).
4. **Clean Onion Architecture & Local-First Persistence**
   - Strictly isolated Domain, Application (MediatR CQRS), Geometry, Simulation, Persistence (EF Core SQLite), and Presentation layers — zero EF Core or MediatR inside the 120 Hz simulation tick.

---

## ✨ Key Features

### 🛠️ 1. Design Mode — Circuit Authoring Studio

<p align="center">
  <img src="docs/screenshots/03-design-mode.png" alt="Design Mode — Spline Authoring, Live Racing Line, Kerbs, Pit Lane & Scenery" width="100%" />
</p>

- **Direct-Manipulation Closed Splines**: Drag control nodes, sculpt cubic Bézier handles (`V` / `D` / `B`), adjust per-node road width & physical crossfall banking, and inspect live curvature combs (`C`) and pinch/self-intersection diagnostics.
- **FIA-Style Furnishings**: Short auto-generated apex/exit kerbs and outer gravel traps (plus manual kerb/gravel/runoff painting with lock protection), driveable 10+ box pit lane with speed-limiter gates, 3 explicit timing sectors (`S1`/`S2`/`S3`), auto-numbered corners (`T1..Tn`), CW/CCW direction flip, and speed traps.
- **Parkland Terrain & Scenery**: Nocturnal mowed-turf grounds, paddock apron, grandstands, tyre walls, marshal posts, and wooded groves — backed by an extensible `assets/packs/` catalog with procedural PixiJS fallbacks.
- **Live Optimal Racing-Line Preview**: Toggle the live mathematically solved racing line (`R`) right while editing spline nodes.

### ⏱️ 2. Hotlap Lab — 120 Hz Testing, Telemetry & Closed-Loop Learning

<p align="center">
  <img src="docs/screenshots/04-hotlap-lab.png" alt="Hotlap Lab — 120 Hz Physics, Braking & Apex Markers, Live Telemetry & Broadcast Timing Tower" width="100%" />
</p>

- **Session Programs**: Switch live between **Recon** (`Safe 86%`), **Long Run** (`Balanced 94%` with stint tyre warmup & wear), and **Quali Push** (`Push 98.5%`) over 2–10 lap stints.
- **Closed-Loop Trajectory Learning & Surface Conditions**:
  - Switch track surface between **Dry**, **Damp**, and **Wet** (honestly scaling asphalt & painted kerb grip).
  - Toggle **Learn ON/OFF** to watch clean laps refine corners in real time, render the **gold learned/best-realized overlay**, inspect per-corner *"how that car raced"* telemetry insights, or switch the primary line straight to **Learned (`L`)**.
  - Strict guardrails automatically reject off-track shortcuts and collisions so learned trajectories stay physically honest.
- **Driver Profiles (`+ ADD` Custom Drivers)**: Benchmark against the 0%-variability **Predictable** driver or race distinct human-like archetypes (*Late Braker*, *Corner Carver*, *Exit Specialist*, *Tyre Whisperer*, *Club Racer*, *Bold Rookie*) — or create and persist your own custom drivers in SQLite.
- **Persistent SQLite Telemetry & Exports**: Every stint logs laps, `S1`/`S2`/`S3` splits (Purple/Green/Yellow), braking zones (entry/apex/exit speeds, peak `g`, braking distance, trail-brake duration), live SVG traces, ghost delta, and one-click **JSON / CSV** exports.

### 🏎️ 3. Race Mode — Dedicated Multi-Car Racing

<p align="center">
  <img src="docs/screenshots/05-race-mode.png" alt="Race Mode — 6-Car Wheel-to-Wheel FIA Grid, Broadcast Timing Tower & Passing Arc Learning" width="100%" />
</p>

- **2–8 Car FIA Grids**: Rolling or staggered 2×2 standing starts across single-class (`F1`, `GT3`, `TCR`, `Kart`) or `Mixed` grids.
- **Opponent-Aware Tactical AI**: Evaluates `Follow`, `PassLeft`, `PassRight`, `SideBySide`, `Defend`, `Abort`, and `Rejoin` corridors using exact vehicle widths, brake-light safety, and **empirically validated passing arcs** learned from clean overtakes.
- **OBB Wheel-to-Wheel Contact**: Separating-Axis-Theorem rigid-body contact resolution so cars never ghost through each other.
- **Broadcast HUD & Combustion-Pulse Audio**: Floating broadcast timing tower, chase **Follow Cam**, live recolourable 4-class bespoke top-down car silhouettes (matching Garage cards 1:1), and a physical multi-cycle combustion-pulse Web Audio engine (V8 cross-plane lope, F1 exhaust bark, I4 touring bark, 2-stroke kart braap, gear-shift pops, kerb rumble, dual-band tyre skid, and gravel crunch).

---

## 🚘 Vehicle Classes, Live Liveries & Telemetry Records

<p align="center">
  <img src="docs/screenshots/02-garage-telemetry.png" alt="Garage Vehicle Classes with Live Recolourable Liveries and SQLite Lap Telemetry Records" width="100%" />
</p>

| Vehicle Class | Category | Power | Mass | Peak Dry $\mu$ | Aero Downforce |
|---|---|---:|---:|---:|---|
| **Apex Formula** | Open-Wheel | 720 kW | 798 kg | 1.75 | High (`ClA 3.60`) |
| **Valkyrie GT3** | GT Endurance | 425 kW | 1,285 kg | 1.45 | Medium (`ClA 1.45`) |
| **Corsa TCR** | Touring Cup | 260 kW | 1,265 kg | 1.28 | Light (`ClA 0.55`) |
| **KZ2 Shifter** | Competition Kart | 36 kW | 175 kg | 1.50 | Minimal (`ClA 0.08`) |

**5 Audited Built-In Circuits** (ready on launch from the Paddock Hub):
- **Club Grand Prix** — Balanced GP layout with fast sweepers, medium bends, and heavy braking zones.
- **Technical Hairpin Sprint** — Tight hairpins & chicanes ideal for testing late-apex vs. minimum-curvature tradeoffs.
- **Fast Sweeper Park** — Flowing high-speed aero corners with physical banking.
- **High-Banked Oval** — Symmetric high-speed superspeedway verifying physical crossfall banking physics.
- **Kart Technical Arena** — Narrow CIK-FIA scale karting track validating tight vehicle-width corridor math.

---

## 🧱 Architecture

`Kf.CircuitDesigner` strictly enforces **Onion Architecture** boundaries:

```mermaid
flowchart TB
    Desktop["Presentation.Desktop<br/>(MAUI Blazor Hybrid Host · Composition Root)"]
    UI["Presentation.UI<br/>(MudBlazor · Razor · PixiJS v8 Bridge)"]
    Renderer["renderer/<br/>(Modular TypeScript PixiJS v8 + Web Audio)"]
    App["Core.Application<br/>(MediatR CQRS Workflows & Ports)"]
    Geo["Services.Geometry<br/>(Spline Compiler · QP & Min-Time Solver)"]
    Sim["Services.Simulation<br/>(120 Hz Bicycle Physics · Tactical AI · Line Learning)"]
    Ana["Services.Analysis<br/>(Telemetry & Braking Analytics)"]
    Sql["Persistence.SQLite<br/>(EF Core SQLite Stores)"]
    Dom["Core.Domain<br/>(Immutable Track, Trajectory & Sim Models)"]
    Shr["Core.Shared<br/>(SI Units · Math · Result)"]

    Desktop --> UI
    Desktop --> App
    Desktop --> Geo
    Desktop --> Sim
    Desktop --> Ana
    Desktop --> Sql
    UI --> App
    UI --> Dom
    UI -. JS Interop .-> Renderer
    App --> Dom
    App --> Shr
    Geo --> Dom
    Geo --> App
    Sim --> Dom
    Sim --> App
    Ana --> Dom
    Sql --> App
    Sql --> Dom
    Dom --> Shr
```

---

## 💻 Requirements & Prerequisites

To build and run the full Windows desktop application, make sure you have:

| Requirement | Version / Details |
|---|---|
| **Operating System** | **Windows 10 (1809+, build 17763)** or **Windows 11** (`win-x64`) |
| **.NET SDK** | **`.NET 11.0.100` GA** (pinned in [`global.json`](global.json)) |
| **.NET MAUI Workload** | `maui-windows` (`dotnet workload install maui-windows`) |
| **WebView2 Runtime** | Microsoft Edge WebView2 Runtime (pre-installed on Windows 11; bundled with Edge on Windows 10) |
| **Node.js & npm** | **Node.js 20+** (tested on Node 24) — required to typecheck & bundle `/renderer/` (`PixiJS v8` + `esbuild`) |
| **IDE *(optional)*** | Visual Studio 2026 / 2022 (with *.NET Multi-platform App UI development* workload), JetBrains Rider, or VS Code |

> [!TIP]
> You can verify your .NET SDK and workloads anytime with:
> ```powershell
> dotnet --version
> dotnet workload list
> node --version
> ```

---

## 🚀 Build, Test & Run Guide

### 1. Clone the Repository
```powershell
git clone https://github.com/KodeFoxx-Projects/Kf.CircuitDesigner.git
cd Kf.CircuitDesigner
```

### 2. Install & Bundle the TypeScript PixiJS Renderer
The modular PixiJS v8 WebGL + Web Audio engine lives in `/renderer/` and compiles into `src/presentation/Kf.CircuitDesigner.Presentation.UI/wwwroot/renderer/circuit-renderer.js`.

```powershell
npm --prefix renderer install
npm --prefix renderer run typecheck
npm --prefix renderer run build
```

### 3. Restore & Build the Full .NET 11 Solution
```powershell
dotnet restore Kf.CircuitDesigner.slnx
dotnet build Kf.CircuitDesigner.slnx
```

### 4. Run Unit & Physical-SQLite Integration Tests
All integration tests run against **real physical SQLite database files** (never EF Core InMemory).

```powershell
dotnet test Kf.CircuitDesigner.slnx --verbosity normal
```

*(Expected: 41 Unit Tests + 6 Physical-SQLite Integration Tests passing with 0 warnings/errors.)*

### 5. Launch the Windows Desktop App

**Option A — From PowerShell / Terminal:**
```powershell
dotnet run --project src/presentation/Kf.CircuitDesigner.Presentation.Desktop/Kf.CircuitDesigner.Presentation.Desktop.csproj -f net11.0-windows10.0.19041.0
```

**Option B — From Visual Studio / Rider:**
1. Open [`Kf.CircuitDesigner.slnx`](Kf.CircuitDesigner.slnx).
2. Set **`Kf.CircuitDesigner.Presentation.Desktop`** as the startup project.
3. Select target **`net11.0-windows10.0.19041.0`** (`Windows Machine`) and press **F5**.

### 6. Local Data & Telemetry Export Paths
The app is 100% local-first and automatically creates its SQLite database and exported logs on first launch:
- **SQLite Database** *(circuits, liveries, theme accent, custom drivers, session logs, learned trajectories)*:
  `%LOCALAPPDATA%\Kf.CircuitDesigner\circuitdesigner.db`
- **Exported Session Telemetry (`JSON` & `CSV`)**:
  `%LOCALAPPDATA%\Kf.CircuitDesigner\session-logs\`

---

## ⌨️ Controls & Keyboard Shortcuts

| Shortcut | Action |
|---|---|
| `Middle-Drag` or `Space + Drag` | Pan camera (auto-unlocks Follow Cam) |
| `Mouse Wheel` | Smooth cursor-anchored zoom |
| `F` | Fit entire circuit to viewport |
| `V` / `D` / `B` | Select / Add Node / Curves (Bézier handles) |
| `K` / `P` / `M` / `T` | Kerbs & Runoff / Pit Lane / Markers / Scenery |
| `R` / `C` / `G` | Toggle Racing Line / Curvature Comb / World Grid |
| `Ctrl+Z` / `Ctrl+Y` | Undo / Redo circuit edits |
| `Ctrl+S` | Save active circuit draft to SQLite |
| `Delete` | Delete selected node or scenery prop |

---

## 📚 Architecture & Engineering Docs

1. [`docs/01-LESSONS-FROM-TRACKLAB.md`](docs/01-LESSONS-FROM-TRACKLAB.md) — Guardrails against heuristic racing-line failures.
2. [`docs/02-ARCHITECTURE-AND-DOMAIN.md`](docs/02-ARCHITECTURE-AND-DOMAIN.md) — Onion Architecture boundaries, coordinate/banking sign conventions, and renderer design.
3. [`docs/03-RACING-LINE-AND-PHYSICS-SPEC.md`](docs/03-RACING-LINE-AND-PHYSICS-SPEC.md) — Periodic $C^2$ QP, friction-ellipse velocity sweep, minimum-time refinement, and 3-DOF dynamic bicycle equations.
4. [`docs/04-ROADMAP-AND-MILESTONES.md`](docs/04-ROADMAP-AND-MILESTONES.md) — Milestone plan (M0–M5 + Closed-Loop Learning shipped; M6 polish & underlay upcoming).
5. [`docs/05-ASSETS-AND-VISUAL-STYLE.md`](docs/05-ASSETS-AND-VISUAL-STYLE.md) — Extensible `assets/packs/` catalog & procedural fallbacks.
6. [`docs/06-UI-UX-AND-GAME-FEEL.md`](docs/06-UI-UX-AND-GAME-FEEL.md) — Motorsport design system, controls, and accent theming.
7. [`docs/07-REAL-WORLD-CIRCUIT-BENCHMARKS.md`](docs/07-REAL-WORLD-CIRCUIT-BENCHMARKS.md) — FIA Appendix O & CIK-FIA dimensional and telemetry targets.

---

## 📄 License

Released into the public domain under **[The Unlicense](LICENSE)**.
