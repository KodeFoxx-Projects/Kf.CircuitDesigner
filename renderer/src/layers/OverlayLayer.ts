import { Container, Graphics, Text, TextStyle } from "pixi.js";
import type { RacingLineOverlayDto, TrajectorySampleDto } from "../types";

/**
 * Renders the mathematically solved racing line (speed/pedal heatmap ribbon),
 * optional dashed reference comparison line (Min-Curv vs Time-Opt),
 * braking-point chevrons, and apex speed badges on the world overlay layer.
 */
export class OverlayLayer {
  public readonly container = new Container({ label: "racing-line-overlay" });
  private readonly lineGfx = new Graphics();
  private readonly markerLayer = new Container({ label: "racing-line-markers" });

  private readonly brakeLabelStyle = new TextStyle({
    fontFamily: "Segoe UI, Inter, sans-serif",
    fontSize: 10,
    fontWeight: "700",
    fill: 0xfca5a5
  });

  private readonly apexLabelStyle = new TextStyle({
    fontFamily: "Segoe UI, Inter, sans-serif",
    fontSize: 10,
    fontWeight: "700",
    fill: 0x67e8f9
  });

  constructor() {
    this.container.addChild(this.lineGfx, this.markerLayer);
  }

  public redraw(
    overlay: RacingLineOverlayDto | null,
    showLine: boolean,
    showMarkers: boolean,
    pixelsPerMeter: number
  ): void {
    this.lineGfx.clear();
    const oldChildren = this.markerLayer.removeChildren();
    for (const child of oldChildren) child.destroy();

    if (!overlay || !showLine || overlay.primary.length < 4) return;

    const invScale = 1 / Math.max(0.25, pixelsPerMeter);

    // 1. Optional reference comparison line (dashed translucent violet/white)
    if (overlay.reference && overlay.reference.length >= 4) {
      this.drawDashedReference(overlay.reference, invScale, 0xe2e8f0, 0.50);
    }

    // 1b. Optional Level 1/2 Empirical Learned / Best Realized trace (crisp gold dashed ribbon)
    if (overlay.empirical && overlay.empirical.length >= 4) {
      this.drawDashedReference(overlay.empirical, invScale, 0xfbbf24, 0.85, 2.3);
    }

    // 2. Soft dark casing under the primary racing line so heatmap pops crisply on dark asphalt
    const pts = overlay.primary;
    const first = pts[0];
    if (!first) return;
    this.lineGfx.moveTo(first.x, -first.y);
    for (let i = 1; i < pts.length; i++) {
      const p = pts[i];
      if (!p) continue;
      this.lineGfx.lineTo(p.x, -p.y);
    }
    this.lineGfx.closePath();
    this.lineGfx.stroke({ width: Math.max(0.85, 5.2 * invScale), color: 0x05050a, alpha: 0.72, join: "round" });

    // 3. Speed & brake/throttle heatmap segments
    const minV = Math.max(1, overlay.minSpeedMps);
    const maxV = Math.max(minV + 5, overlay.maxSpeedMps);
    const lineWidth = Math.max(0.55, 3.0 * invScale);

    for (let i = 0; i < pts.length; i++) {
      const a = pts[i];
      const b = pts[(i + 1) % pts.length];
      if (!a || !b) continue;
      const color = this.sampleColor(a, minV, maxV);
      this.lineGfx.moveTo(a.x, -a.y);
      this.lineGfx.lineTo(b.x, -b.y);
      this.lineGfx.stroke({ width: lineWidth, color, alpha: 0.96, cap: "round" });
    }

    if (!showMarkers) return;

    // 4. Braking-point markers
    const showText = pixelsPerMeter >= 0.75;
    for (const brk of overlay.brakingMarkers) {
      const x = brk.x;
      const y = -brk.y;
      const r = Math.max(1.2, 4.6 * invScale);
      this.lineGfx.circle(x, y, r * 1.45);
      this.lineGfx.fill({ color: 0xef4444, alpha: 0.25 });
      this.lineGfx.circle(x, y, r);
      this.lineGfx.fill({ color: 0xef4444, alpha: 0.95 });
      this.lineGfx.stroke({ width: Math.max(0.3, 1.2 * invScale), color: 0xffffff, alpha: 0.9 });

      if (showText) {
        const pill = this.createBadge(
          `BRK ${Math.round(brk.distanceMeters)}m`,
          x + 7 * invScale,
          y - 10 * invScale,
          invScale,
          0x450a0a,
          0xef4444,
          this.brakeLabelStyle
        );
        this.markerLayer.addChild(pill);
      }
    }

    // 5. Apex minimum-speed markers
    for (const apx of overlay.apexMarkers) {
      const x = apx.x;
      const y = -apx.y;
      const r = Math.max(1.0, 3.8 * invScale);
      this.lineGfx.circle(x, y, r);
      this.lineGfx.fill({ color: 0x06b6d4, alpha: 0.95 });
      this.lineGfx.stroke({ width: Math.max(0.25, 1.1 * invScale), color: 0x0b0b10, alpha: 1 });

      if (showText) {
        const pill = this.createBadge(
          `${Math.round(apx.speedKmh)} km/h`,
          x + 6 * invScale,
          y + 6 * invScale,
          invScale,
          0x082f49,
          0x06b6d4,
          this.apexLabelStyle
        );
        this.markerLayer.addChild(pill);
      }
    }
  }

  private drawDashedReference(
    pts: TrajectorySampleDto[],
    invScale: number,
    color = 0xe2e8f0,
    alpha = 0.55,
    pxWidth = 1.8
  ): void {
    const width = Math.max(0.35, pxWidth * invScale);
    for (let i = 0; i < pts.length; i += 2) {
      const a = pts[i];
      const b = pts[(i + 1) % pts.length];
      if (!a || !b) continue;
      this.lineGfx.moveTo(a.x, -a.y);
      this.lineGfx.lineTo(b.x, -b.y);
    }
    this.lineGfx.stroke({ width, color, alpha, cap: "round" });
  }

  private sampleColor(s: TrajectorySampleDto, minV: number, maxV: number): number {
    // Braking zone pops in crisp motorsport red -> orange
    if (s.brake >= 0.22) {
      const b = Math.min(1, (s.brake - 0.22) / 0.65);
      return lerpColor(0xf59e0b, 0xef4444, b);
    }

    // Smooth speed-normalized gradient: cyan (slow apex) -> emerald -> lime/green (full speed straight)
    const t = Math.max(0, Math.min(1, (s.speedMps - minV) / (maxV - minV)));
    if (t < 0.45) {
      return lerpColor(0x06b6d4, 0x10b981, t / 0.45);
    }
    return lerpColor(0x10b981, 0x22c55e, (t - 0.45) / 0.55);
  }

  private createBadge(
    label: string,
    x: number,
    y: number,
    invScale: number,
    bgColor: number,
    borderColor: number,
    style: TextStyle
  ): Container {
    const c = new Container();
    c.position.set(x, y);
    c.scale.set(invScale, invScale);

    const text = new Text({ text: label, style });
    const padX = 5;
    const padY = 2;
    const bg = new Graphics();
    bg.roundRect(0, 0, text.width + padX * 2, text.height + padY * 2, 4);
    bg.fill({ color: bgColor, alpha: 0.88 });
    bg.stroke({ width: 1, color: borderColor, alpha: 0.75 });
    text.position.set(padX, padY);
    c.addChild(bg, text);
    return c;
  }
}

function lerpColor(a: number, b: number, t: number): number {
  const ar = (a >> 16) & 0xff;
  const ag = (a >> 8) & 0xff;
  const ab = a & 0xff;
  const br = (b >> 16) & 0xff;
  const bg = (b >> 8) & 0xff;
  const bb = b & 0xff;
  const r = Math.round(ar + (br - ar) * t);
  const g = Math.round(ag + (bg - ag) * t);
  const bl = Math.round(ab + (bb - ab) * t);
  return (r << 16) | (g << 8) | bl;
}
