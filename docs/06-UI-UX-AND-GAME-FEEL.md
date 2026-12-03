# UI/UX, Controls & Game Feel Specification — `Kf.CircuitDesigner`

`Kf.CircuitDesigner` combines an **F1-inspired motorsport broadcast design language** with **tactile, game-like clickability and controls**—while keeping every racing line, speed, and g-force readout mathematically honest.

---

## 1. Visual Design System (F1-Inspired Motorsport Broadcast)

### Color Tokens
- **Primary canvas / obsidian base**: `#0B0B10` (deep jet black)
- **Elevated panel / bar surface**: `#15151E` (carbon dark) with subtle `1px solid rgba(255, 255, 255, 0.08)` borders
- **Signature Motorsport Red**: `#E10600` (active tab underline, primary CTA pills like `LAUNCH HOTLAP`, live session dot, braking indicators)
- **Telemetry & Timing Accents**:
  - Overall Best / Purple Sector: `#A855F7`
  - Personal Best / Gain Delta: `#00D26A`
  - Neutral / Caution / Slower: `#F59E0B`
  - Telemetry Cyan / Ideal Line: `#00D4FF`
- **Diagonal Speed-Stripe Chrome**: Top header bar uses subtle dark angled carbon stripes (`-35deg`), high-contrast white uppercase navigation labels, and a sharp `3px` `#E10600` bottom indicator under the active workspace tab.

### Typography
- **Display / Headings / Speed & Lap Numerals**: Wide geometric motorsport sans (`Titillium Web` / `Chakra Petch` fallback to `Bahnschrift` / `Segoe UI`), bold uppercase with tight line height and `font-variant-numeric: tabular-nums` so ticking timers and speeds never jitter.
- **Data Micro-Headers**: `11px` uppercase tracked labels (`0.09em`, muted `#8E92A4`) for clean F1-style tables and inspector sections.

### Signature Component Patterns
1. **Halftone Livery Car Cards (Garage & Car Picker)**: Full-colour team/class gradient cards (`Open-Wheel` crimson, `GT3` racing blue, `Touring` emerald, `Kart` electric orange) with subtle CSS dot-matrix halftone overlay, big car number, class name, top-down sprite preview, and crisp performance bars—one click selects your ride.
2. **Photo-Backed Circuit Cards (Paddock / Circuit Library)**: Rounded `12px` cards with dark-scrimmed motorsport/asphalt photography (sourced via Pexels/Unsplash API with local caching and crisp procedural gradient fallback), crisp white circuit title, metadata pills (`Length`, `Corners`, `CW/CCW`), mini SVG track outline, and instant `DESIGN` / `HOTLAP` buttons.
3. **Broadcast Timing & Lap Records Tables**: Jet-black table surface (`#0F0F17`), thin horizontal row rules (`rgba(255,255,255,0.07)`), colour-dot car class indicators, and right-aligned tabular lap/sector times.
4. **Pill Controls & Tactile Targets**: `border-radius: 999px` filter pills, bold `#E10600` primary action buttons, comfortable hit areas (`>= 36px` height), clear hover lift/border glow, and zero cramped spreadsheet-like grids.

---

## 2. Navigation & Workspace Flow

One unified F1-style top bar links the **Paddock Hub** and the **three live canvas modes**:

```text
┌───────────────────────────────────────────────────────────────────────────────────┐
│ [///] CIRCUIT DESIGNER    Paddock   Design   Hotlap Lab   Race    [ LAUNCH LAP ]  │
├───────────────────────────────────────────────────────────────────────────────────┤
│  • Paddock:    Photo-backed Circuit Cards · Halftone Garage Cards · Lap Records   │
│  • Design:     Full-bleed PixiJS canvas + floating carbon tool rail & inspector   │
│  • Hotlap Lab: Full-bleed PixiJS canvas + broadcast telemetry HUD + ghost + charts│
│  • Race Mode:  Full-bleed PixiJS canvas + live timing tower + multi-car race (M5) │
└───────────────────────────────────────────────────────────────────────────────────┘
```

- Switching between **Design**, **Hotlap Lab**, and **Race Mode** keeps the PixiJS world and camera continuous (`≥70%` open viewport at `1920×1080`, graceful collapse at `1366×768`).

---

## 3. Tactile Controls & Direct Manipulation (Design Mode)

- **Click-to-draw & drag-to-sculpt**: Click to place smooth spline control points; drag while placing to pull symmetric Bezier handles. Hold `Shift` for grid/angle snap, `Alt` to break tangent symmetry, double-click track edge to insert a node seamlessly.
- **Live GPU feedback**: Toggleable curvature comb, live minimum corner-radius badge (`R = 24 m`), and immediate red inner-edge pinch glow while dragging—committing one undoable edit on pointer-up.
- **Road-edge painting**: Click-and-drag along left/right edges to paint `Kerb`, `Gravel`, or `Asphalt Runoff` strips with draggable start/end handles.
- **Contextual Inspector**: Click any node, kerb, corner, or scenery item to edit only its relevant properties with sleek sliders + direct numeric inputs.

---

## 4. Game Feel & Broadcast HUD (Hotlap Lab & Race Mode)

- **Camera Rig (`C` to cycle)**: `Overview (Fit Track)`, `Spring Follow Car` (lead-ahead toward approaching braking zone), and `Corner Focus` (click a corner card to frame it). Manual pan breaks follow cleanly without fighting the mouse.
- **Bottom-Centre Broadcast HUD Pill**: Large tabular **Speed (km/h or mph)**, glowing **Gear** box, live **RPM rev strip**, **Throttle (green) / Brake (red)** bars, **2D friction-circle g-ball**, and **Tyre Utilisation %**.
- **Top-Centre Live Timing Pill**: Current lap time, live ghost delta (`-0.142 s` green / `+0.085 s` red), and **S1 / S2 / S3** colour badges.
- **Physics-Driven Visual Juice**: Recolourable car body masks, brake-light glow under braking, darkening skid marks above slip threshold, gravel/grass dust puffs off-track, and a translucent Ghost Car.
- **Transport Controls**: Play/Pause (`Space`), Restart (`R`), Step (`→`), Speed (`0.25×`–`4×`), Replay Scrubber synced bidirectionally with telemetry charts.

---

## 5. Keyboard Shortcuts & Performance Budgets

Shortcuts ignore keypresses while an input field is focused:
- `1` / `2` / `3` / `4`: Paddock / Design / Hotlap Lab / Race Mode
- `Space`: Play/Pause (Hotlap/Race) or hold to Pan (Design)
- `F`: Fit circuit · `C`: Cycle camera · `R`: Restart lap (or Rotate prop)
- `Ctrl+Z` / `Ctrl+Y`: Undo / Redo · `Delete`: Remove selection · `Esc`: Cancel/Deselect
- `[` / `]`: Slower / Faster playback · `M`: Mute/Unmute audio

**Budgets**: Drag-to-visual `p95 < 50 ms`, PixiJS `60 FPS` (`p95 < 16.7 ms`), Blazor HUD refresh `15 Hz`, physics fixed `120 Hz`, crisp rendering at `100% / 125% / 150%` Windows DPI.
