import { Graphics } from "pixi.js";
import type { CameraRig } from "../camera/CameraRig";
import type { SceneDataDto } from "../types";

/**
 * Sleek dark-motorsport parkland terrain + mowed turf bands + infield grass meadow +
 * paddock apron + adaptive screen-aware metre grid (keeps asphalt, kerbs, gravel, and racing lines high-contrast).
 */
export class TerrainLayer {
  private readonly gfx = new Graphics();

  public get displayObject(): Graphics {
    return this.gfx;
  }

  public redraw(
    camera: CameraRig,
    viewportWidth: number,
    viewportHeight: number,
    showGrid: boolean,
    scene: SceneDataDto | null
  ): void {
    this.gfx.clear();
    if (viewportWidth <= 0 || viewportHeight <= 0) return;

    const topLeft = camera.screenToWorld({ x: 0, y: 0 }, viewportWidth, viewportHeight);
    const bottomRight = camera.screenToWorld({ x: viewportWidth, y: viewportHeight }, viewportWidth, viewportHeight);

    const minX = Math.min(topLeft.x, bottomRight.x);
    const maxX = Math.max(topLeft.x, bottomRight.x);
    const minY = Math.min(topLeft.y, bottomRight.y);
    const maxY = Math.max(topLeft.y, bottomRight.y);

    // 1. Subtle dark nocturnal parkland turf backdrop + diagonal mowed-grass bands
    this.drawParklandTurf(minX, maxX, minY, maxY, scene);

    // 2. Crisp world grid on top of turf (when enabled)
    if (!showGrid) return;

    const candidates = [5, 10, 25, 50, 100, 250, 500];
    let step = 50;
    for (const c of candidates) {
      if (c * camera.pixelsPerMeter >= 48) {
        step = c;
        break;
      }
    }

    const majorStep = step * 5;
    const invPpm = 1 / Math.max(0.1, camera.pixelsPerMeter);

    const startX = Math.floor(minX / step) * step;
    const endX = Math.ceil(maxX / step) * step;
    const startY = Math.floor(minY / step) * step;
    const endY = Math.ceil(maxY / step) * step;

    for (let x = startX; x <= endX; x += step) {
      const isMajor = Math.abs(x % majorStep) < 1e-4;
      this.gfx
        .moveTo(x, -minY)
        .lineTo(x, -maxY)
        .stroke({
          width: (isMajor ? 1.15 : 0.75) * invPpm,
          color: isMajor ? 0x24342d : 0x192520,
          alpha: isMajor ? 0.62 : 0.42
        });
    }

    for (let y = startY; y <= endY; y += step) {
      const isMajor = Math.abs(y % majorStep) < 1e-4;
      this.gfx
        .moveTo(minX, -y)
        .lineTo(maxX, -y)
        .stroke({
          width: (isMajor ? 1.15 : 0.75) * invPpm,
          color: isMajor ? 0x24342d : 0x192520,
          alpha: isMajor ? 0.62 : 0.42
        });
    }

    // Subtle world origin crosshair (0,0).
    const cross = 12 * invPpm;
    this.gfx
      .moveTo(-cross, 0)
      .lineTo(cross, 0)
      .moveTo(0, -cross)
      .lineTo(0, cross)
      .stroke({ width: 1.4 * invPpm, color: 0xe10600, alpha: 0.4 });
  }

  private drawParklandTurf(
    minX: number,
    maxX: number,
    minY: number,
    maxY: number,
    scene: SceneDataDto | null
  ): void {
    // Deep forest-obsidian grass field (sleek dark broadcast contrast, never garish neon green)
    const pad = 40;
    this.gfx.rect(minX - pad, -(maxY + pad), maxX - minX + pad * 2, maxY - minY + pad * 2);
    this.gfx.fill({ color: 0x0c1310, alpha: 1.0 });

    // Subtle alternating mowed-turf bands (36 m wide)
    const bandW = 36;
    const firstBand = Math.floor((minX - pad) / bandW) * bandW;
    const lastBand = Math.ceil((maxX + pad) / bandW) * bandW;
    for (let x = firstBand; x <= lastBand; x += bandW * 2) {
      this.gfx.rect(x, -(maxY + pad), bandW, maxY - minY + pad * 2);
      this.gfx.fill({ color: 0x101a15, alpha: 0.55 });
    }

    if (!scene || scene.samples.length < 8) return;

    const b = scene.bounds;
    const cx = (b.minX + b.maxX) * 0.5;
    const cy = (b.minY + b.maxY) * 0.5;
    const rx = Math.max(120, (b.maxX - b.minX) * 0.66);
    const ry = Math.max(100, (b.maxY - b.minY) * 0.68);

    // Soft landscaped circuit grounds halo surrounding the track complex
    this.gfx.ellipse(cx, -cy, rx * 1.18, ry * 1.18);
    this.gfx.fill({ color: 0x122019, alpha: 0.52 });

    this.gfx.ellipse(cx, -cy, rx * 0.94, ry * 0.94);
    this.gfx.fill({ color: 0x15261e, alpha: 0.36 });

    // Infield green meadow polygon following the circuit loop cleanly
    const stride = Math.max(1, Math.floor(scene.samples.length / 96));
    const poly: number[] = [];
    for (let i = 0; i < scene.samples.length; i += stride) {
      const s = scene.samples[i];
      if (!s) continue;
      poly.push(s.x, -s.y);
    }
    if (poly.length >= 6) {
      this.gfx.poly(poly, true);
      this.gfx.fill({ color: 0x172b20, alpha: 0.50 });
    }

    // Subtle concrete paddock apron behind the pit lane so garages & hospitality feel grounded
    const pit = scene.pitLane;
    if (pit && pit.samples.length >= 6) {
      const mid = pit.samples[Math.floor(pit.samples.length / 2)];
      const p0 = pit.samples[Math.floor(pit.samples.length * 0.16)];
      const p1 = pit.samples[Math.floor(pit.samples.length * 0.84)];
      if (mid && p0 && p1) {
        const dx = p1.x - p0.x;
        const dy = p1.y - p0.y;
        const len = Math.max(40, Math.hypot(dx, dy));
        const ux = dx / len;
        const uy = dy / len;
        // Normal pointing away from main track into paddock
        const sideSign = pit.side === "Left" ? 1 : -1;
        const nx = -uy * sideSign;
        const ny = ux * sideSign;
        const depth = 34;
        const offset = pit.widthMeters * 0.5 + 3.0;

        const a0x = p0.x + nx * offset;
        const a0y = p0.y + ny * offset;
        const a1x = p1.x + nx * offset;
        const a1y = p1.y + ny * offset;
        const b1x = a1x + nx * depth;
        const b1y = a1y + ny * depth;
        const b0x = a0x + nx * depth;
        const b0y = a0y + ny * depth;

        this.gfx.poly([a0x, -a0y, a1x, -a1y, b1x, -b1y, b0x, -b0y], true);
        this.gfx.fill({ color: 0x1a1e28, alpha: 0.72 });
        this.gfx.stroke({ width: 1.0, color: 0x2f3646, alpha: 0.65 });
      }
    }
  }
}
