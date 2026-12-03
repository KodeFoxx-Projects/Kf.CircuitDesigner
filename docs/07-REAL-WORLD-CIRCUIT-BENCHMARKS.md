# Real-World Circuit & FIA Engineering Benchmarks

This reference grounds `Kf.CircuitDesigner`'s geometry validation, kerb/pit-lane authoring (M2), racing-line optimization (M3), and vehicle telemetry calibration (M4) in measured FIA Grade 1, CIK-FIA karting, and real-world circuit data.

---

## 1. Track Width & Length Standards

| Circuit Category | Typical Width | Special Widths | Typical Length |
| --- | --- | --- | --- |
| **FIA Grade 1 Permanent** (Appendix O) | `12–15 m` (Silverstone: `14.3–19.0 m`) | Starting grid through Turn 1 exit: `≥ 15 m` (Silverstone grid: `17 m`) | `3.5–7.0 km` |
| **FIA Grade 1 Street** | `9–12 m` | Baku Castle section (T8–T9): `7.6 m` | `3.3–6.2 km` |
| **CIK-FIA International Kart** | `8–10 m` | Starting straight: `8–12 m` (leisure tracks: `5–7 m`) | `0.8–1.7 km` |

- **Width transitions (FIA Appendix O)**: Taper gradually at `≤ 1 m` width change per `20 m` of track length.
- **Our Domain Bounds**: `TrackDraft` allows `4.0–30.0 m` road width so kart circuits, tight street alleys, and wide GP grids all author cleanly.

---

## 2. Real Corner Radii & Chicane Benchmarks

FIA Appendix O does **not** impose a single rigid minimum geometric corner radius—tight corners are evaluated by vehicle trajectory and deceleration physics.

| Famous Real-World Corner | Approx. Radius / Layout | Typical F1 Min Speed | Design / Solver Implication |
| --- | --- | --- | --- |
| **Monaco — Fairmont Hairpin** | `~10 m` inner radius (180° hairpin) | `~50 km/h` | Very tight inner apex is completely legal; cars drop to 1st gear with full lock. |
| **Spa — La Source** | `~10–12 m` inner radius | `~85 km/h` | Heavy braking straight into tight hairpin; classic late-apex exit onto Kemmel run. |
| **Monza — Rettifilo / Spa — Bus Stop** | Tight 90° right–left chicane | `~70–80 km/h` | Cars cut directly across apex kerbs to straighten the chicane; compiler must never block valid 90° chicanes. |
| **Suzuka — Hairpin (T11)** | `~31 m` radius | `~75–90 km/h` | Wide entry, late apex compromise for acceleration uphill. |
| **Silverstone — Maggotts–Becketts** | High-speed linked S-curves | `250–290 km/h` | Must be solved globally by periodic QP so early turns compromise for the exit onto Hangar Straight. |
| **Suzuka — 130R** | `~130 m` radius | `~300+ km/h` | Flat-out downforce-limited corner. |
| **CIK-FIA Karting Hairpins** | `~6 m` practical paving minimum | `~35–50 km/h` | Narrow corridor; car-width clearance strictly enforced by QP bounds. |

### Geometry Validator Policy (`EdgePinchDetector`)
- Normal tight chicanes and hairpins (`|κ| · halfWidth < 1.25`) compile as **`VALID`**.
- Ultra-tight street-circuit / hairpin apexes (`1.25 ≤ |κ| · halfWidth < 1.75`) produce an advisory non-blocking **`tight-apex` warning** only (no intrusive canvas error halo).
- Only genuine topological collapse (**centreline self-intersection** or **severe inner-edge foldover** `|κ| · halfWidth ≥ 1.75`) emits a red **`error`**.

---

## 3. Banking & Crossfall Standards

- **Standard road courses (FIA Appendix O)**: Positive banking up to `10%` (`~5.7°`); straightaways `1%–3%` drainage crossfall; adverse (off-camber) corners restricted to low speeds (`< 125 km/h`).
- **High-banked road-course waivers**:
  - **Zandvoort Turn 3 (Hugenholtzbocht)**: `19°`
  - **Zandvoort Turn 14 (Arie Luyendykbocht)**: `18°`
- **Speedway Ovals**: Commonly `12°–24°` (up to `33°` on superspeedways).
- **Our Domain Bounds**: `TrackDraft` supports `±25°` physical signed banking, covering standard road courses, Zandvoort-style banked bowls, and steep ovals.

---

## 4. Kerbs & Pit Lane Standards (Milestone 2 Design Inputs)

### Kerbs
- Positioned **immediately outside the white track-edge line**.
- Standard FIA kerb width: `0.8 m` (commonly `0.8–1.5 m` with wider exit/backing strips).
- **Apex kerbs**: positive bevelled profile (`+5` to `+10 cm` rise, up to `12 cm` combination kerbs)—cars clip 1–2 wheels onto them to widen effective corner radius.
- **Exit kerbs**: negative/sloped profile (`-5 cm` outer edge, Melbourne style) allowing safe wide exits.

### Pit Lane
- **FIA Grade 1 width**: `≥ 12 m` (club/kart tracks `5–8 m`), separated from the main straight by `≥ 4 m` verge + concrete wall.
- **Garage / pit box length**: `~7 m` per car (`4 m` bare minimum).
- **Entry & Exit**: Isolated branch off the high-speed racing line with clear pit-speed-limiter lines (`60` or `80 km/h` -> `16.67` / `22.22 m/s` in SI).

---

## 5. Physics & Telemetry Calibration Targets (Milestones 3 & 4)

Use these observed motorsport telemetry bands as sanity-check ranges for our vehicle profiles (`VehicleProfileCatalog`):

| Vehicle Class | Top Speed | Slow Chicane / Hairpin | Fast Sweeper | Peak Lateral G | Peak Braking G |
| --- | --- | --- | --- | --- | --- |
| **Open-Wheel (`Apex Formula`)** | `290–355 km/h` | `50–85 km/h` | `250–290 km/h` | `4.5–5.5 G` (aero-assisted) | `4.5–5.5 G` |
| **GT Endurance (`Valkyrie GT3`)** | `260–285 km/h` | `55–80 km/h` | `175–210 km/h` | `1.8–2.4 G` | `1.8–2.2 G` |
| **Touring Cup (`Corsa TCR`)** | `225–250 km/h` | `50–75 km/h` | `145–175 km/h` | `1.3–1.7 G` | `1.4–1.7 G` |
| **Competition Kart (`KZ2 Shifter`)** | `115–145 km/h` | `35–55 km/h` | `85–110 km/h` | `1.5–2.2 G` | `1.5–2.0 G` |
