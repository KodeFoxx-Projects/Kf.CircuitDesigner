import { Container, Graphics, Text, TextStyle } from "pixi.js";
import type { CarPoseDto, GhostPoseDto, SimulationFrameDto } from "../types";

type SkidMark = { x0: number; y0: number; x1: number; y1: number; alpha: number };

/**
 * Renders live 120 Hz simulated racecars using 4 bespoke class silhouettes
 * (Open-Wheel F1, GT3 Endurance, Corsa TCR Touring, KZ2 Shifter Kart)
 * matching the Garage cards 1:1 — painted in each car's live livery colours,
 * with turning front wheels, brake glow, slip skidmarks, F1 driver badges, and ghost cars.
 */
export class VehicleLayer {
  public readonly container = new Container({ label: "vehicles-layer" });
  private readonly skidGfx = new Graphics();
  private readonly carGfx = new Graphics();
  private readonly badgeLayer = new Container({ label: "vehicle-badges" });

  private readonly skids: SkidMark[] = [];
  private readonly lastPosByCar = new Map<string, { x: number; y: number }>();

  private readonly badgeStyle = new TextStyle({
    fontFamily: "Segoe UI, Inter, sans-serif",
    fontSize: 10,
    fontWeight: "800",
    fill: 0xffffff
  });

  constructor() {
    this.container.addChild(this.skidGfx, this.carGfx, this.badgeLayer);
  }

  public clearSkids(): void {
    this.skids.length = 0;
    this.lastPosByCar.clear();
  }

  public redraw(frame: SimulationFrameDto | null, pixelsPerMeter: number): void {
    this.carGfx.clear();
    const oldBadges = this.badgeLayer.removeChildren();
    for (const child of oldBadges) child.destroy();

    if (!frame || frame.cars.length === 0) {
      this.skidGfx.clear();
      return;
    }

    // Update skidmark ring buffer for slipping cars
    for (const car of frame.cars) {
      const prev = this.lastPosByCar.get(car.carId);
      if (prev && car.isSlipping) {
        const dx = car.x - prev.x;
        const dy = car.y - prev.y;
        const distSq = dx * dx + dy * dy;
        if (distSq > 0.25 && distSq < 400) {
          this.skids.push({ x0: prev.x, y0: -prev.y, x1: car.x, y1: -car.y, alpha: 0.42 });
          if (this.skids.length > 260) this.skids.shift();
        }
      }
      this.lastPosByCar.set(car.carId, { x: car.x, y: car.y });
    }

    // Draw skidmarks
    this.skidGfx.clear();
    for (const s of this.skids) {
      this.skidGfx.moveTo(s.x0, s.y0);
      this.skidGfx.lineTo(s.x1, s.y1);
      this.skidGfx.stroke({ width: 0.45, color: 0x09090d, alpha: s.alpha });
    }

    // Draw translucent Ghost car underneath active cars
    if (frame.ghost) {
      this.drawGhostCar(frame.ghost);
    }

    const invScale = 1 / Math.max(0.25, pixelsPerMeter);
    const showBadges = pixelsPerMeter >= 0.45;

    for (const car of frame.cars) {
      this.drawRaceCar(car, invScale);
      if (showBadges) {
        this.addDriverBadge(car, invScale);
      }
    }
  }

  private drawGhostCar(ghost: GhostPoseDto): void {
    const cx = ghost.x;
    const cy = -ghost.y;
    const halfL = ghost.bodyLengthMeters * 0.5;
    const halfW = ghost.bodyWidthMeters * 0.5;
    const cos = Math.cos(-ghost.headingRad);
    const sin = Math.sin(-ghost.headingRad);

    const pt = (lx: number, ly: number): [number, number] => [
      cx + lx * cos - ly * sin,
      cy + lx * sin + ly * cos
    ];

    this.carGfx.poly([
      ...pt(halfL, -halfW * 0.55),
      ...pt(halfL, halfW * 0.55),
      ...pt(-halfL, halfW),
      ...pt(-halfL, -halfW)
    ], true);
    this.carGfx.fill({ color: 0x38bdf8, alpha: 0.28 });
    this.carGfx.stroke({ width: 0.3, color: 0x7dd3fc, alpha: 0.85 });
  }

  private drawRaceCar(car: CarPoseDto, invScale: number): void {
    const cx = car.x;
    const cy = -car.y;
    // Keep cars comfortably readable at overview zoom while staying exact scale up close
    const minVisualScale = Math.max(1.0, 2.2 * invScale);
    const scaleBoost = Math.min(2.2, minVisualScale);
    const halfL = car.bodyLengthMeters * 0.5 * scaleBoost;
    const halfW = car.bodyWidthMeters * 0.5 * scaleBoost;

    const cos = Math.cos(-car.headingRad);
    const sin = Math.sin(-car.headingRad);
    const pt = (lx: number, ly: number): [number, number] => [
      cx + lx * cos - ly * sin,
      cy + lx * sin + ly * cos
    ];
    const rectPts = (x0: number, y0: number, x1: number, y1: number): number[] => [
      ...pt(x1, y0), ...pt(x1, y1), ...pt(x0, y1), ...pt(x0, y0)
    ];

    const primary = parseHexColor(car.primaryHex, 0xe10600);
    const secondary = parseHexColor(car.secondaryHex, 0x15151e);
    const strokeW = Math.max(0.18, 0.75 * invScale);

    // 1. Soft ground shadow
    this.carGfx.poly(rectPts(-halfL * 1.04 + 0.3, -halfW * 1.02 + 0.3, halfL * 1.04 + 0.3, halfW * 1.02 + 0.3), true);
    this.carGfx.fill({ color: 0x000000, alpha: 0.38 });

    // Helper for drawing a rotated tyre
    const drawWheel = (wx: number, wy: number, wLen: number, wWid: number, steer: number): void => {
      const [wcx, wcy] = pt(wx, wy);
      const wCos = Math.cos(-car.headingRad + steer);
      const wSin = Math.sin(-car.headingRad + steer);
      const wpt = (dx: number, dy: number): [number, number] => [
        wcx + dx * wCos - dy * wSin,
        wcy + dx * wSin + dy * wCos
      ];
      this.carGfx.poly([
        ...wpt(wLen, -wWid), ...wpt(wLen, wWid), ...wpt(-wLen, wWid), ...wpt(-wLen, -wWid)
      ], true);
      this.carGfx.fill({ color: 0x111318, alpha: 1.0 });
      this.carGfx.stroke({ width: strokeW * 0.65, color: 0x334155, alpha: 0.8 });
    };

    const id = car.vehicleProfileId;

    if (id === "openwheel-formula") {
      // --- OPEN-WHEEL F1 (matches Garage card 1:1) ---
      // Suspension arms
      const [flA, flB] = [pt(halfL * 0.50, -halfW * 0.85), pt(halfL * 0.50, halfW * 0.85)];
      const [rlA, rlB] = [pt(-halfL * 0.62, -halfW * 0.88), pt(-halfL * 0.62, halfW * 0.88)];
      this.carGfx.moveTo(flA[0], flA[1]).lineTo(flB[0], flB[1]);
      this.carGfx.moveTo(rlA[0], rlA[1]).lineTo(rlB[0], rlB[1]);
      this.carGfx.stroke({ width: halfW * 0.18, color: 0x1e293b, alpha: 1 });

      // Wide exposed F1 slick tyres (front steer)
      drawWheel(halfL * 0.52, -halfW * 0.90, halfL * 0.18, halfW * 0.24, -car.steerRad);
      drawWheel(halfL * 0.52, halfW * 0.90, halfL * 0.18, halfW * 0.24, -car.steerRad);
      drawWheel(-halfL * 0.62, -halfW * 0.92, halfL * 0.20, halfW * 0.28, 0);
      drawWheel(-halfL * 0.62, halfW * 0.92, halfL * 0.20, halfW * 0.28, 0);

      // Wide swept front wing
      this.carGfx.poly(rectPts(halfL * 0.82, -halfW * 0.94, halfL * 1.02, halfW * 0.94), true);
      this.carGfx.fill({ color: primary, alpha: 1 });
      this.carGfx.stroke({ width: strokeW, color: 0xffffff, alpha: 0.7 });

      // Sculpted sidepods
      this.carGfx.poly([
        ...pt(halfL * 0.24, -halfW * 0.62),
        ...pt(halfL * 0.24, halfW * 0.62),
        ...pt(-halfL * 0.52, halfW * 0.55),
        ...pt(-halfL * 0.52, -halfW * 0.55)
      ], true);
      this.carGfx.fill({ color: secondary, alpha: 0.96 });

      // Narrow pointed F1 nosecone & tapered engine cover
      this.carGfx.poly([
        ...pt(halfL * 0.98, -halfW * 0.15),
        ...pt(halfL * 0.98, halfW * 0.15),
        ...pt(halfL * 0.22, halfW * 0.36),
        ...pt(-halfL * 0.25, halfW * 0.44),
        ...pt(-halfL * 0.82, halfW * 0.24),
        ...pt(-halfL * 0.82, -halfW * 0.24),
        ...pt(-halfL * 0.25, -halfW * 0.44),
        ...pt(halfL * 0.22, -halfW * 0.36)
      ], true);
      this.carGfx.fill({ color: primary, alpha: 1 });
      this.carGfx.stroke({ width: strokeW, color: 0xffffff, alpha: 0.8 });

      // Open cockpit + driver helmet
      const [hx, hy] = pt(-halfL * 0.04, 0);
      this.carGfx.circle(hx, hy, halfW * 0.22);
      this.carGfx.fill({ color: 0x0b0b10, alpha: 1 });
      this.carGfx.circle(hx, hy, halfW * 0.16);
      this.carGfx.fill({ color: 0xffffff, alpha: 1 });

      // Rear DRS wing
      this.carGfx.poly(rectPts(-halfL * 1.04, -halfW * 0.86, -halfL * 0.82, halfW * 0.86), true);
      this.carGfx.fill({ color: secondary, alpha: 1 });
      this.carGfx.stroke({ width: strokeW, color: 0xffffff, alpha: 0.7 });

      // Central F1 rain/brake light
      if (car.brake > 0.18) {
        const [bx, by] = pt(-halfL * 1.06, 0);
        this.carGfx.circle(bx, by, Math.max(0.85, 2.8 * invScale));
        this.carGfx.fill({ color: 0xff1e1e, alpha: Math.min(0.98, 0.4 + car.brake * 0.6) });
      }
    } else if (id === "gt3-endurance") {
      // --- GT3 ENDURANCE COUPE (matches Garage card 1:1) ---
      drawWheel(halfL * 0.56, -halfW * 0.90, halfL * 0.19, halfW * 0.18, -car.steerRad);
      drawWheel(halfL * 0.56, halfW * 0.90, halfL * 0.19, halfW * 0.18, -car.steerRad);
      drawWheel(-halfL * 0.58, -halfW * 0.92, halfL * 0.20, halfW * 0.20, 0);
      drawWheel(-halfL * 0.58, halfW * 0.92, halfL * 0.20, halfW * 0.20, 0);

      // Wide muscular GT3 bodywork + carbon front splitter
      this.carGfx.poly([
        ...pt(halfL * 1.05, -halfW * 0.68),
        ...pt(halfL * 1.05, halfW * 0.68),
        ...pt(halfL * 0.72, halfW * 0.96),
        ...pt(-halfL * 0.86, halfW * 0.98),
        ...pt(-halfL * 1.00, halfW * 0.84),
        ...pt(-halfL * 1.00, -halfW * 0.84),
        ...pt(-halfL * 0.86, -halfW * 0.98),
        ...pt(halfL * 0.72, -halfW * 0.96)
      ], true);
      this.carGfx.fill({ color: primary, alpha: 1 });
      this.carGfx.stroke({ width: strokeW, color: 0xffffff, alpha: 0.8 });

      // Centre racing stripe
      this.carGfx.poly(rectPts(-halfL * 0.98, -halfW * 0.18, halfL * 1.02, halfW * 0.18), true);
      this.carGfx.fill({ color: secondary, alpha: 0.92 });

      // Swept GT3 cockpit windshield + roof cabin
      this.carGfx.poly([
        ...pt(halfL * 0.34, -halfW * 0.64),
        ...pt(halfL * 0.34, halfW * 0.64),
        ...pt(-halfL * 0.44, halfW * 0.54),
        ...pt(-halfL * 0.44, -halfW * 0.54)
      ], true);
      this.carGfx.fill({ color: 0x0f172a, alpha: 0.95 });

      // Wide GT3 rear wing
      this.carGfx.poly(rectPts(-halfL * 1.03, -halfW * 0.96, -halfL * 0.84, halfW * 0.96), true);
      this.carGfx.fill({ color: secondary, alpha: 1 });
      this.carGfx.stroke({ width: strokeW, color: 0xffffff, alpha: 0.75 });

      if (car.brake > 0.18) {
        for (const side of [-0.55, 0.55]) {
          const [bx, by] = pt(-halfL * 1.03, halfW * side);
          this.carGfx.circle(bx, by, Math.max(0.7, 2.2 * invScale));
          this.carGfx.fill({ color: 0xff1e1e, alpha: Math.min(0.95, 0.35 + car.brake * 0.65) });
        }
      }
    } else if (id === "touring-tcr") {
      // --- CORSA TCR TOURING HATCHBACK (matches Garage card 1:1) ---
      drawWheel(halfL * 0.58, -halfW * 0.88, halfL * 0.18, halfW * 0.16, -car.steerRad);
      drawWheel(halfL * 0.58, halfW * 0.88, halfL * 0.18, halfW * 0.16, -car.steerRad);
      drawWheel(-halfL * 0.60, -halfW * 0.88, halfL * 0.18, halfW * 0.16, 0);
      drawWheel(-halfL * 0.60, halfW * 0.88, halfL * 0.18, halfW * 0.16, 0);

      // Compact boxy TCR saloon/hatch body
      this.carGfx.poly(rectPts(-halfL * 0.98, -halfW * 0.92, halfL * 0.98, halfW * 0.92), true);
      this.carGfx.fill({ color: primary, alpha: 1 });
      this.carGfx.stroke({ width: strokeW, color: 0xffffff, alpha: 0.8 });

      // Diagonal touring livery stripe
      this.carGfx.poly([
        ...pt(halfL * 0.55, -halfW * 0.92),
        ...pt(halfL * 0.28, halfW * 0.92),
        ...pt(halfL * 0.05, halfW * 0.92),
        ...pt(halfL * 0.32, -halfW * 0.92)
      ], true);
      this.carGfx.fill({ color: secondary, alpha: 0.9 });

      // Full touring windshield & cabin roof
      this.carGfx.poly(rectPts(-halfL * 0.62, -halfW * 0.72, halfL * 0.38, halfW * 0.72), true);
      this.carGfx.fill({ color: 0x0f172a, alpha: 0.94 });
      this.carGfx.poly(rectPts(-halfL * 0.42, -halfW * 0.56, halfL * 0.12, halfW * 0.56), true);
      this.carGfx.fill({ color: primary, alpha: 0.95 });

      // Hatch rear wing
      this.carGfx.poly(rectPts(-halfL * 1.00, -halfW * 0.86, -halfL * 0.86, halfW * 0.86), true);
      this.carGfx.fill({ color: secondary, alpha: 1 });

      if (car.brake > 0.18) {
        for (const side of [-0.55, 0.55]) {
          const [bx, by] = pt(-halfL * 1.02, halfW * side);
          this.carGfx.circle(bx, by, Math.max(0.7, 2.2 * invScale));
          this.carGfx.fill({ color: 0xff1e1e, alpha: Math.min(0.95, 0.35 + car.brake * 0.65) });
        }
      }
    } else {
      // --- KZ2 SHIFTER KART (matches Garage card 1:1) ---
      const [fa, fb] = [pt(halfL * 0.54, -halfW * 0.86), pt(halfL * 0.54, halfW * 0.86)];
      const [ra, rb] = [pt(-halfL * 0.62, -halfW * 0.90), pt(-halfL * 0.62, halfW * 0.90)];
      this.carGfx.moveTo(fa[0], fa[1]).lineTo(fb[0], fb[1]);
      this.carGfx.moveTo(ra[0], ra[1]).lineTo(rb[0], rb[1]);
      this.carGfx.stroke({ width: halfW * 0.18, color: 0x94a3b8, alpha: 1 });

      // Wide exposed kart slicks
      drawWheel(halfL * 0.56, -halfW * 0.90, halfL * 0.22, halfW * 0.24, -car.steerRad);
      drawWheel(halfL * 0.56, halfW * 0.90, halfL * 0.22, halfW * 0.24, -car.steerRad);
      drawWheel(-halfL * 0.62, -halfW * 0.92, halfL * 0.24, halfW * 0.28, 0);
      drawWheel(-halfL * 0.62, halfW * 0.92, halfL * 0.24, halfW * 0.28, 0);

      // Front bumper, Nassau fairing & twin sidepods in primary livery
      this.carGfx.poly(rectPts(halfL * 0.72, -halfW * 0.68, halfL * 0.98, halfW * 0.68), true);
      this.carGfx.fill({ color: primary, alpha: 1 });
      this.carGfx.poly(rectPts(halfL * 0.10, -halfW * 0.28, halfL * 0.84, halfW * 0.28), true);
      this.carGfx.fill({ color: primary, alpha: 1 });
      this.carGfx.poly(rectPts(-halfL * 0.42, -halfW * 0.76, halfL * 0.22, -halfW * 0.42), true);
      this.carGfx.fill({ color: primary, alpha: 1 });
      this.carGfx.poly(rectPts(-halfL * 0.42, halfW * 0.42, halfL * 0.22, halfW * 0.76), true);
      this.carGfx.fill({ color: primary, alpha: 1 });

      // Central floorpan + exposed metallic 125cc engine on right
      this.carGfx.poly(rectPts(-halfL * 0.68, -halfW * 0.36, halfL * 0.20, halfW * 0.36), true);
      this.carGfx.fill({ color: secondary, alpha: 1 });
      this.carGfx.poly(rectPts(-halfL * 0.46, halfW * 0.34, -halfL * 0.12, halfW * 0.64), true);
      this.carGfx.fill({ color: 0xcbd5e1, alpha: 1 });

      // Prominent helmeted kart driver
      const [hx, hy] = pt(-halfL * 0.16, 0);
      this.carGfx.circle(hx, hy, halfW * 0.32);
      this.carGfx.fill({ color: 0xffffff, alpha: 1 });
      this.carGfx.stroke({ width: strokeW * 1.4, color: primary, alpha: 1 });
    }
  }

  private addDriverBadge(car: CarPoseDto, invScale: number): void {
    const c = new Container();
    c.position.set(car.x + 6 * invScale, -car.y - 16 * invScale);
    c.scale.set(invScale, invScale);

    const label = `P${car.position} ${car.code}`;
    const text = new Text({ text: label, style: this.badgeStyle });
    const bg = new Graphics();
    const w = text.width + 14;
    const h = text.height + 4;

    bg.roundRect(0, 0, w, h, 4);
    bg.fill({ color: 0x0b0b10, alpha: 0.88 });
    bg.stroke({ width: 1, color: 0xffffff, alpha: 0.22 });

    bg.roundRect(2, 2, 3.5, h - 4, 2);
    bg.fill({ color: parseHexColor(car.primaryHex, 0xe10600), alpha: 1 });

    text.position.set(8, 2);
    c.addChild(bg, text);
    this.badgeLayer.addChild(c);
  }
}

function parseHexColor(hex: string, fallback: number): number {
  const clean = hex.replace(/^#/, "");
  const parsed = Number.parseInt(clean, 16);
  return Number.isFinite(parsed) ? parsed : fallback;
}
