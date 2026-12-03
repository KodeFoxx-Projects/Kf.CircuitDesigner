import { Container, Graphics, Text } from "pixi.js";
import type { EditorTool, PitLaneDto, SceneDataDto, SurfaceStripDto, Vec2 } from "../types";

export type KerbPaintPreview = {
  side: "Left" | "Right";
  startIndex: number;
  endIndex: number;
};

/**
 * Renders compiled road geometry: runoff aprons, kerbs (F1 red/white alternating blocks),
 * gravel traps, driveable pit lane + pit boxes + limiter lines, asphalt ribbon, edge lines,
 * sector gates, speed traps, corner labels (T1..Tn), and severe diagnostic halos.
 */
export class RoadLayer {
  public readonly container = new Container({ label: "road-renderer" });
  private readonly shoulderGfx = new Graphics();
  private readonly stripsGfx = new Graphics();
  private readonly pitGfx = new Graphics();
  private readonly asphaltGfx = new Graphics();
  private readonly markingsGfx = new Graphics();
  private readonly labelsContainer = new Container();
  private readonly diagnosticsGfx = new Graphics();

  constructor() {
    this.container.addChild(
      this.shoulderGfx,
      this.stripsGfx,
      this.pitGfx,
      this.asphaltGfx,
      this.markingsGfx,
      this.labelsContainer,
      this.diagnosticsGfx
    );
  }

  public redraw(
    data: SceneDataDto | null,
    pixelsPerMeter: number,
    activeTool: EditorTool,
    paintPreview: KerbPaintPreview | null,
    pitControlPreview: Vec2[] | null
  ): void {
    this.shoulderGfx.clear();
    this.stripsGfx.clear();
    this.pitGfx.clear();
    this.asphaltGfx.clear();
    this.markingsGfx.clear();
    this.diagnosticsGfx.clear();

    const oldLabels = this.labelsContainer.removeChildren();
    for (const c of oldLabels) c.destroy({ children: true });

    if (!data || data.samples.length < 4) return;

    const samples = data.samples;
    const n = samples.length;
    const invPpm = 1 / Math.max(0.1, pixelsPerMeter);

    // 1. Dark grass verge halo around main track
    this.drawRibbon(this.shoulderGfx, samples, 3.8, 0x15221c, 0.92);

    // 2. Driveable Pit Lane (rendered behind main asphalt edges for clean merge blend)
    if (data.pitLane) {
      this.drawPitLane(data.pitLane, invPpm, activeTool === "PitLane", pitControlPreview);
    }

    // 3. Road-Edge Surface Strips (Gravel, Grass, Runoff first; Kerbs crisply on top)
    for (const strip of data.surfaceStrips) {
      if (strip.material !== "Kerb") this.drawSurfaceStrip(strip, invPpm);
    }
    for (const strip of data.surfaceStrips) {
      if (strip.material === "Kerb") this.drawSurfaceStrip(strip, invPpm);
    }

    // Live edge-paint preview when dragging with KerbPaint tool
    if (paintPreview) {
      this.drawPaintPreview(samples, paintPreview, invPpm);
    }

    // 4. Main compiled asphalt ribbon
    this.drawRibbon(this.asphaltGfx, samples, 0, 0x262a36, 1.0);

    // 5. Crisp FIA white outer edge lines
    const edgeWidth = Math.max(0.28, 1.4 * invPpm);
    this.drawClosedLoop(this.markingsGfx, samples.map((s) => ({ x: s.lx, y: -s.ly })), edgeWidth, 0xf1f5f9, 0.94);
    this.drawClosedLoop(this.markingsGfx, samples.map((s) => ({ x: s.rx, y: -s.ry })), edgeWidth, 0xf1f5f9, 0.94);

    // 6. Subtle dashed centreline
    const dashStep = 6;
    const dashWidth = Math.max(0.16, 0.9 * invPpm);
    for (let i = 0; i < n; i += dashStep * 2) {
      const a = samples[i];
      const b = samples[(i + dashStep) % n];
      if (!a || !b) continue;
      this.markingsGfx
        .moveTo(a.x, -a.y)
        .lineTo(b.x, -b.y)
        .stroke({ width: dashWidth, color: 0x64748b, alpha: 0.42 });
    }

    // 7. All 3 Sectors: crisp gate lines + S1 (cyan), S2 (amber), S3 (purple) zone badges
    for (const gate of data.sectorGates) {
      if (gate.sectorNumber === 3) continue; // S3 finishes at Start/Finish bar
      const color = gate.sectorNumber === 1 ? 0x00d4ff : 0xf59e0b;
      this.markingsGfx
        .moveTo(gate.lx, -gate.ly)
        .lineTo(gate.rx, -gate.ry)
        .stroke({ width: Math.max(0.65, 2.6 * invPpm), color, alpha: 0.92 });
      const label = gate.sectorNumber === 1 ? "S1│S2" : "S2│S3";
      this.addBadge(label, gate.lx + 3, -(gate.ly + 3), color, invPpm);
    }

    for (const zone of data.sectorZones ?? []) {
      const color = zone.sectorNumber === 1 ? 0x00d4ff : zone.sectorNumber === 2 ? 0xf59e0b : 0xa855f7;
      this.addBadge(`SECTOR ${zone.sectorNumber}`, zone.x, -zone.y, color, invPpm);
    }

    // 8. Speed Traps (electric cyan double-bar + badge)
    for (const trap of data.speedTraps) {
      this.markingsGfx
        .moveTo(trap.lx, -trap.ly)
        .lineTo(trap.rx, -trap.ry)
        .stroke({ width: Math.max(0.8, 3.0 * invPpm), color: 0x38bdf8, alpha: 0.95 });
      const mx = (trap.lx + trap.rx) * 0.5;
      const my = (trap.ly + trap.ry) * 0.5;
      this.addBadge(`⚡ ${trap.label}`, mx, -my - 6, 0x38bdf8, invPpm);
    }

    // 9. Named Corner Badges (T1, T2...)
    for (const corner of data.cornerLabels) {
      this.addBadge(`T${corner.number} · ${corner.name}`, corner.x, -corner.y, 0xe10600, invPpm);
    }

    // 10. Start / Finish checkered strip & red directional chevron
    const s0 = samples[0];
    const sNext = samples[Math.min(12, n - 1)];
    if (s0 && sNext) {
      this.drawStartFinish(s0.lx, s0.ly, s0.rx, s0.ry, sNext.x - s0.x, sNext.y - s0.y, invPpm);
    }

    // 11. Severe geometry errors only
    for (const diag of data.diagnostics) {
      if (diag.x == null || diag.y == null) continue;
      if (diag.severity.toLowerCase() !== "error") continue;
      const color = 0xff2e2e;
      const rOuter = Math.max(4.5, 13 * invPpm);
      const rInner = Math.max(1.8, 4.5 * invPpm);

      this.diagnosticsGfx
        .circle(diag.x, -diag.y, rOuter)
        .fill({ color, alpha: 0.2 })
        .stroke({ width: Math.max(0.45, 2.0 * invPpm), color, alpha: 0.92 });

      this.diagnosticsGfx
        .circle(diag.x, -diag.y, rInner)
        .fill({ color, alpha: 0.92 });
    }
  }

  private drawSurfaceStrip(strip: SurfaceStripDto, invPpm: number): void {
    const isKerb = strip.material === "Kerb";
    const isGravel = strip.material === "Gravel";
    const isGrass = strip.material === "Grass";

    for (const q of strip.quads) {
      let fillColor = 0x1e2432; // Asphalt runoff
      let alpha = 0.92;

      if (isKerb) {
        fillColor = q.seg % 2 === 0 ? 0xe10600 : 0xf8fafc;
        alpha = 0.98;
      } else if (isGravel) {
        fillColor = q.seg % 2 === 0 ? 0x9b8867 : 0x8f7c5d;
        alpha = 0.92;
      } else if (isGrass) {
        fillColor = 0x1d4329;
        alpha = 0.92;
      }

      this.stripsGfx
        .poly([q.ix0, -q.iy0, q.ox0, -q.oy0, q.ox1, -q.oy1, q.ix1, -q.iy1], true)
        .fill({ color: fillColor, alpha });

      if (isKerb) {
        this.stripsGfx
          .moveTo(q.ox0, -q.oy0)
          .lineTo(q.ox1, -q.oy1)
          .stroke({ width: Math.max(0.14, 0.7 * invPpm), color: 0x0b0b10, alpha: 0.45 });
      }
    }
  }

  private drawPaintPreview(samples: SceneDataDto["samples"], preview: KerbPaintPreview, invPpm: number): void {
    const n = samples.length;
    const span = (preview.endIndex - preview.startIndex + n) % n;
    const count = Math.min(span, n - 1);
    if (count < 1) return;

    for (let k = 0; k < count; k++) {
      const a = samples[(preview.startIndex + k) % n]!;
      const b = samples[(preview.startIndex + k + 1) % n]!;
      const ax = preview.side === "Left" ? a.lx : a.rx;
      const ay = preview.side === "Left" ? a.ly : a.ry;
      const bx = preview.side === "Left" ? b.lx : b.rx;
      const by = preview.side === "Left" ? b.ly : b.ry;
      this.stripsGfx
        .moveTo(ax, -ay)
        .lineTo(bx, -by)
        .stroke({ width: Math.max(1.8, 5.5 * invPpm), color: 0x00d4ff, alpha: 0.95 });
    }
  }

  private drawPitLane(
    pit: PitLaneDto,
    invPpm: number,
    showHandles: boolean,
    previewPoints: Vec2[] | null
  ): void {
    const pts = pit.samples;
    if (pts.length < 3) return;

    // Pit tarmac ribbon
    for (let i = 0; i < pts.length - 1; i++) {
      const a = pts[i]!;
      const b = pts[i + 1]!;
      this.pitGfx
        .poly([a.lx, -a.ly, b.lx, -b.ly, b.rx, -b.ry, a.rx, -a.ry], true)
        .fill({ color: 0x1e212b, alpha: 0.98 });
    }

    // Crisp pit lane boundary lines
    const edgeW = Math.max(0.22, 1.1 * invPpm);
    this.pitGfx.moveTo(pts[0]!.lx, -pts[0]!.ly);
    for (let i = 1; i < pts.length; i++) this.pitGfx.lineTo(pts[i]!.lx, -pts[i]!.ly);
    this.pitGfx.stroke({ width: edgeW, color: 0xcbd5e1, alpha: 0.8 });

    this.pitGfx.moveTo(pts[0]!.rx, -pts[0]!.ry);
    for (let i = 1; i < pts.length; i++) this.pitGfx.lineTo(pts[i]!.rx, -pts[i]!.ry);
    this.pitGfx.stroke({ width: edgeW, color: 0xcbd5e1, alpha: 0.8 });

    // Pit limiter entry (amber) & exit (green) lines
    const sIn = pts[pit.limiterStartIndex];
    const sOut = pts[pit.limiterEndIndex];
    if (sIn) {
      this.pitGfx
        .moveTo(sIn.lx, -sIn.ly)
        .lineTo(sIn.rx, -sIn.ry)
        .stroke({ width: Math.max(0.7, 2.5 * invPpm), color: 0xf59e0b, alpha: 0.95 });
      const kmh = Math.round(pit.speedLimitMps * 3.6);
      this.addBadge(`PIT ${kmh}`, sIn.x, -sIn.y - 5, 0xf59e0b, invPpm);
    }
    if (sOut) {
      this.pitGfx
        .moveTo(sOut.lx, -sOut.ly)
        .lineTo(sOut.rx, -sOut.ry)
        .stroke({ width: Math.max(0.7, 2.5 * invPpm), color: 0x00d26a, alpha: 0.95 });
    }

    // FIA Pit Boxes
    for (const box of pit.pitBoxes) {
      const cos = Math.cos(-box.headingRad);
      const sin = Math.sin(-box.headingRad);
      const hl = box.lengthMeters * 0.5;
      const hw = box.widthMeters * 0.5;
      const corners = [
        [-hl, -hw],
        [hl, -hw],
        [hl, hw],
        [-hl, hw]
      ].map(([lx, ly]) => [box.x + lx! * cos - ly! * sin, -box.y + lx! * sin + ly! * cos]);

      this.pitGfx
        .poly(corners.flat(), true)
        .fill({ color: 0x334155, alpha: 0.45 })
        .stroke({ width: Math.max(0.16, 0.9 * invPpm), color: 0xf8fafc, alpha: 0.65 });
    }

    // Draggable pit control nodes when PitLane tool is active
    if (showHandles) {
      const ctrl = previewPoints ?? pit.controlPoints;
      if (ctrl.length >= 2) {
        this.pitGfx.moveTo(ctrl[0]!.x, -ctrl[0]!.y);
        for (let i = 1; i < ctrl.length; i++) this.pitGfx.lineTo(ctrl[i]!.x, -ctrl[i]!.y);
        this.pitGfx.stroke({ width: 1.4 * invPpm, color: 0xf59e0b, alpha: 0.6 });
      }
      for (const p of ctrl) {
        this.pitGfx
          .circle(p.x, -p.y, 6.2 * invPpm)
          .fill({ color: 0xf59e0b, alpha: 1 })
          .stroke({ width: 2.0 * invPpm, color: 0x0b0b10, alpha: 1 });
      }
    }
  }

  private addBadge(label: string, x: number, y: number, accentColor: number, invPpm: number): void {
    const badge = new Container();
    badge.position.set(x, y);
    badge.scale.set(invPpm, invPpm);

    const text = new Text({
      text: label,
      style: {
        fontFamily: "Bahnschrift, Segoe UI, sans-serif",
        fontSize: 11,
        fontWeight: "700",
        fill: 0xffffff
      }
    });
    text.anchor.set(0.5, 0.5);

    const padX = 7;
    const padY = 4;
    const bg = new Graphics();
    bg.roundRect(
      -(text.width * 0.5 + padX),
      -(text.height * 0.5 + padY),
      text.width + padX * 2,
      text.height + padY * 2,
      5
    )
      .fill({ color: 0x111119, alpha: 0.88 })
      .stroke({ width: 1.3, color: accentColor, alpha: 0.9 });

    badge.addChild(bg, text);
    this.labelsContainer.addChild(badge);
  }

  private drawRibbon(
    gfx: Graphics,
    samples: SceneDataDto["samples"],
    extraMeters: number,
    fillColor: number,
    alpha: number
  ): void {
    const n = samples.length;
    for (let i = 0; i < n; i++) {
      const a = samples[i];
      const b = samples[(i + 1) % n];
      if (!a || !b) continue;

      const alx = a.lx + a.nx * extraMeters;
      const aly = a.ly + a.ny * extraMeters;
      const arx = a.rx - a.nx * extraMeters;
      const ary = a.ry - a.ny * extraMeters;

      const blx = b.lx + b.nx * extraMeters;
      const bly = b.ly + b.ny * extraMeters;
      const brx = b.rx - b.nx * extraMeters;
      const bry = b.ry - b.ny * extraMeters;

      gfx.poly([alx, -aly, blx, -bly, brx, -bry, arx, -ary], true).fill({ color: fillColor, alpha });
    }
  }

  private drawClosedLoop(
    gfx: Graphics,
    pts: Array<{ x: number; y: number }>,
    width: number,
    color: number,
    alpha: number
  ): void {
    const first = pts[0];
    if (!first) return;
    gfx.moveTo(first.x, first.y);
    for (let i = 1; i < pts.length; i++) {
      const p = pts[i];
      if (p) gfx.lineTo(p.x, p.y);
    }
    gfx.closePath().stroke({ width, color, alpha, join: "round" });
  }

  private drawStartFinish(
    lx: number,
    ly: number,
    rx: number,
    ry: number,
    dirX: number,
    dirY: number,
    invPpm: number
  ): void {
    const len = Math.hypot(dirX, dirY);
    const tx = len > 1e-6 ? dirX / len : 1;
    const ty = len > 1e-6 ? dirY / len : 0;

    this.markingsGfx
      .moveTo(lx, -ly)
      .lineTo(rx, -ry)
      .stroke({ width: Math.max(1.8, 5 * invPpm), color: 0xffffff, alpha: 0.95 });

    const stripOff = 1.6;
    this.markingsGfx
      .moveTo(lx + tx * stripOff, -(ly + ty * stripOff))
      .lineTo(rx + tx * stripOff, -(ry + ty * stripOff))
      .stroke({ width: Math.max(0.8, 2.5 * invPpm), color: 0xe10600, alpha: 0.95 });

    const midX = (lx + rx) * 0.5 + tx * 11;
    const midY = (ly + ry) * 0.5 + ty * 11;
    const nx = -ty;
    const ny = tx;
    const wing = 3.2;
    const back = 4.6;

    this.markingsGfx
      .moveTo(midX - tx * back + nx * wing, -(midY - ty * back + ny * wing))
      .lineTo(midX + tx * 2.2, -(midY + ty * 2.2))
      .lineTo(midX - tx * back - nx * wing, -(midY - ty * back - ny * wing))
      .stroke({ width: Math.max(0.75, 2.4 * invPpm), color: 0xe10600, alpha: 0.95, cap: "round", join: "round" });
  }
}
