# Visual & Audio Asset Strategy — `Kf.CircuitDesigner`

## 1. Visual Direction & Game-Like Feel

`Kf.CircuitDesigner` aims for a **crisp motorsport-broadcast top-down aesthetic**—lively, readable, and fun to interact with like a polished racing management/sandbox game, without visual noise that obscures corner apexes, braking points, or racing lines:

- **Consistent world-metre scale**: Every sprite declares its real footprint in metres (`width`, `height`, `pivot`) so a 1.95 m GT car, 12 m road, 1.2 m kerb, and 10 m tyre wall always relate accurately at any zoom level.
- **Layer clarity**: Textured asphalt with crisp painted edge lines, subtle kerbs and runoff contrast, soft directional drop shadows under trees/buildings/cars, and high-contrast recolourable car liveries (body-mask tinting that leaves tyres, windows, and wings untouched).
- **Procedural fallback by design**: Road surfaces, kerbs, runoff bands, lane markings, start/finish chequers, sector gates, racing lines, and fallback car silhouettes render procedurally in PixiJS vector/graphics so the app remains sharp at extreme zoom and works even if an external pack is absent.

## 2. Extensible Pack Architecture

Instead of hard-coding asset file paths across C# and TypeScript, assets live in self-contained **packs** discovered via a single unified `assets/catalog.json` (plus user-dropped packs under `%LocalAppData%\Kf.CircuitDesigner\packs\` in later milestones):

```text
/assets/
  catalog.json                    # Master index merging enabled packs
  packs/
    starter-v1/                   # Original vector/PNG broadcast-style starter pack
      pack.json                   # Pack metadata, theme id, license, attribution
      svg/*.svg                   # Editable vector sources
      png/*.png                   # Pre-rendered runtime PNGs + car body masks
    kenney-racing-v1/             # Curated CC0 Kenney Racing Pack subset
      pack.json
      PROVENANCE.md
      png/*.png
    (future) kenney-audio-v1/     # Curated CC0 impact & UI audio
    (future) engine-audio-v1/     # Curated CC0 multi-RPM engine loops
```

### Extending Assets Without Code Changes
Adding a new scenery item, car silhouette, road texture, or audio bank requires only:
1. Dropping the files into a new `assets/packs/<pack-id>/` folder with a `pack.json` manifest (declaring `id`, `category`, `sizeMeters`, `pivot`, `collisionShape`, `licenseId`, `sourceUrl`, and SHA-256 checksums).
2. Registering the pack in `assets/catalog.json` (or placing it in the user packs directory).
3. The C# `AssetCatalogLoader` and TypeScript `AssetLoader` automatically expose the new items in the Scenery Palette, Car Selector, and Audio Mixer, falling back cleanly to procedural rendering if any texture fails to load.

## 3. Initial Bundled Packs (Verified Locally)

Copied cleanly from `F:\ReposKf\Kf.TrackLab\assets\` with refreshed `Kf.CircuitDesigner` IDs and checksums:

### Pack A — `starter-v1` (Project Original, SVG + PNG + Recolour Masks)
- **Vehicles (4 classes with body-tint masks)**:
  - `starter.car-openwheel` (`2.0 × 5.1 m`)
  - `starter.car-gt` (`1.95 × 4.65 m`)
  - `starter.car-touring` (`1.80 × 4.45 m`)
  - `starter.car-kart` (`1.48 × 2.15 m`)
- **Surface Tiles & Markings (4)**: `asphalt-tile`, `grass-tile`, `gravel-tile`, `kerb-red-white`.
- **Trackside Buildings & Furniture (5)**: `pit-building`, `grandstand`, `marshal-hut`, `start-gantry`, `cone`.
- **Barriers & Foliage (5)**: `barrier-metal`, `tyre-wall`, `tree-oak`, `tree-pine`, `tree-bush`.

### Pack B — `kenney-racing-v1` (CC0-1.0 Public Domain, Kenney Racing Pack)
Curated top-down trackside props (18 PNGs) from https://kenney.nl/assets/racing-pack:
- Trees & rocks (`tree_large`, `tree_small`, `rock1`, `rock2`, `rock3`)
- Grandstands & paddock tents (`tribune_full`, `tribune_empty`, `tent_red`, `tent_blue`)
- Barriers, tyres, barrels & cones (`barrier_red`, `barrier_white`, `barrier_red_race`, `barrier_white_race`, `tires_red`, `tires_white`, `barrel_red`, `barrel_blue`, `cone_straight`)

## 4. Verified External CC0 Packs to Curate Next (Milestones 2–6)

All candidates below were verified as publicly available CC0 sources; none are claimed bundled until downloaded, checksummed, and reviewed:

| Candidate Pack | Source URL | License | Planned Use | Notes / Cautions |
|---|---|---|---|---|
| **Kenney Road Textures** | https://kenney.nl/assets/road-textures | CC0-1.0 | Additional asphalt/concrete/worn surface tile variants | Visual texture only; friction $\mu$ comes strictly from domain surface config |
| **Kenney Foliage Sprites** | https://kenney.nl/assets/foliage-sprites | CC0-1.0 | Extra tree/bush variety for trackside dressing | Curate top-down compatible items only; maintain consistent shadow direction |
| **Kenney Impact Sounds** | https://kenney.nl/assets/impact-sounds | CC0-1.0 | Barrier impacts, kerb thumps, gravel hits, car-to-car bumps | Normalize LUFS and rate-limit one-shots |
| **Kenney Interface Sounds** | https://kenney.nl/assets/interface-sounds | CC0-1.0 | Tactile node-snap clicks, mode switch, lap-complete chimes | Keep subtle and independently mutable |
| **Racing Car Engine Sound Loops** (*domasx2*) | https://opengameart.org/content/racing-car-engine-sound-loops | CC0-1.0 | Initial multi-RPM sample-crossfade engine bank (`loop_0`–`loop_5`) | Pitch variants of one base engine; pair with per-class EQ/harmonic shaping or distinct procedural fallback until per-class CC0 recordings are added |
| **Car Engine Start 01** (*looneybits*) | https://opengameart.org/content/car-engine-start-01 | CC0-1.0 | Pit/session start ignition flavour sound | Optional audio polish |

## 5. Pexels & Unsplash Backdrop Photography (Optional Online Media + Offline Cache)

For editorial Paddock circuit cards, garage headers, and event banners (inspired by F1.com's photo-backed calendar cards), the app supports pulling royalty-free motorsport/circuit photography via **Pexels API** and/or **Unsplash API**:

- **Clean abstraction (`IMediaBackdropProvider`)**: Lives in `Core.Application` with an outer-layer HTTP + local-disk-cache implementation so offline startup never fails or blocks rendering.
- **API key hygiene**: Keys are supplied via user configuration / environment variables (`PEXELS_API_KEY` or `UNSPLASH_ACCESS_KEY`)—never committed to Git.
- **Attribution & compliance**: Cached photos store photographer name, source URL, and license metadata in a local JSON sidecar and display subtle attribution per Pexels/Unsplash guidelines.
- **Resilient fallback**: When offline or unconfigured, circuit cards render crisp dark-carbon motorsport gradients with a live SVG silhouette of the actual authored circuit.

## 6. Audio Architecture (Web Audio API)

- Powered by real simulated `engineRpm`, `gear`, `throttle`, `slipRatio`, `wheelSurfaces`, and `collisionImpulse` from C# snapshots.
- **Immediate baseline (Milestone 4)**: Distinct procedural Web Audio synthesizer per vehicle class (Open-Wheel high-rev harmonics, GT V8/flat-6 growl, Touring inline-4, Kart 2-stroke buzz) + tyre scrub noise + kerb rumble—clearly labelled `Procedural` when no WAV/OGG pack is active.
- **Pack upgrade**: Drop-in CC0 sample crossfader (`AudioBufferSourceNode` + `GainNode` + `BiquadFilterNode` + `StereoPannerNode`) with master, engine, tyre/surface, and UI buses, automatic mute on pause, and click-free `AudioParam` ramps.
