import type { Container } from "pixi.js";
import type { BoundsMeters, CameraMode, Vec2 } from "../types";

/**
 * Pure screen <-> world (metres) camera rig with cursor-anchored zoom.
 * World coordinates are right-handed (+X east, +Y north).
 * Canvas world-space uses (worldX, -worldY) so all sprites and labels stay upright naturally.
 */
export class CameraRig {
  public centerMeters: Vec2 = { x: 0, y: 0 };
  public pixelsPerMeter = 1.6;
  public mode: CameraMode = "overview";

  private readonly minPpm = 0.2;
  private readonly maxPpm = 35.0;

  public worldToScreen(world: Vec2, viewportWidth: number, viewportHeight: number): Vec2 {
    return {
      x: viewportWidth * 0.5 + (world.x - this.centerMeters.x) * this.pixelsPerMeter,
      y: viewportHeight * 0.5 - (world.y - this.centerMeters.y) * this.pixelsPerMeter
    };
  }

  public screenToWorld(screen: Vec2, viewportWidth: number, viewportHeight: number): Vec2 {
    return {
      x: this.centerMeters.x + (screen.x - viewportWidth * 0.5) / this.pixelsPerMeter,
      y: this.centerMeters.y - (screen.y - viewportHeight * 0.5) / this.pixelsPerMeter
    };
  }

  public panByScreenDelta(dxPx: number, dyPx: number): void {
    this.centerMeters.x -= dxPx / this.pixelsPerMeter;
    this.centerMeters.y += dyPx / this.pixelsPerMeter;
  }

  public zoomAtScreenPoint(
    screen: Vec2,
    factor: number,
    viewportWidth: number,
    viewportHeight: number
  ): void {
    const before = this.screenToWorld(screen, viewportWidth, viewportHeight);
    this.pixelsPerMeter = Math.min(this.maxPpm, Math.max(this.minPpm, this.pixelsPerMeter * factor));
    const after = this.screenToWorld(screen, viewportWidth, viewportHeight);
    this.centerMeters.x += before.x - after.x;
    this.centerMeters.y += before.y - after.y;
  }

  public fitBounds(bounds: BoundsMeters, viewportWidth: number, viewportHeight: number, paddingPx = 110): void {
    const spanX = Math.max(40, bounds.maxX - bounds.minX);
    const spanY = Math.max(40, bounds.maxY - bounds.minY);
    const usableW = Math.max(180, viewportWidth - paddingPx * 2);
    const usableH = Math.max(180, viewportHeight - paddingPx * 2);
    this.pixelsPerMeter = Math.min(this.maxPpm, Math.max(this.minPpm, Math.min(usableW / spanX, usableH / spanY)));
    this.centerMeters = {
      x: (bounds.minX + bounds.maxX) * 0.5,
      y: (bounds.minY + bounds.maxY) * 0.5
    };
    this.mode = "overview";
  }

  public focusWorldPoint(point: Vec2, targetPpm?: number): void {
    this.centerMeters = { x: point.x, y: point.y };
    if (targetPpm !== undefined) {
      this.pixelsPerMeter = Math.min(this.maxPpm, Math.max(this.minPpm, targetPpm));
    }
  }

  public applyToWorldContainer(world: Container, viewportWidth: number, viewportHeight: number): void {
    world.scale.set(this.pixelsPerMeter, this.pixelsPerMeter);
    world.position.set(
      viewportWidth * 0.5 - this.centerMeters.x * this.pixelsPerMeter,
      viewportHeight * 0.5 + this.centerMeters.y * this.pixelsPerMeter
    );
  }
}
