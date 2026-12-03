import { Container, Graphics, Sprite } from "pixi.js";
import type { AssetLoader } from "../assets/AssetLoader";
import type { SceneryItemDto, Vec2 } from "../types";

export type SceneryGhost = {
  assetId: string;
  position: Vec2;
  rotationRad: number;
  scale: number;
};

/**
 * Renders trackside props (grandstands, pit buildings, tyre walls, barriers, trees)
 * at exact world-metre dimensions with soft directional drop shadows and ghost stamp preview.
 */
export class SceneryLayer {
  public readonly container = new Container({ label: "scenery-props" });
  private readonly shadowGfx = new Graphics();
  private readonly propsContainer = new Container();
  private readonly selectionGfx = new Graphics();

  constructor(
    private readonly assets: AssetLoader,
    private readonly onTextureLoaded: () => void
  ) {
    this.container.addChild(this.shadowGfx, this.propsContainer, this.selectionGfx);
  }

  public redraw(
    items: SceneryItemDto[],
    selectedSceneryId: string | null,
    ghost: SceneryGhost | null,
    pixelsPerMeter: number
  ): void {
    this.shadowGfx.clear();
    this.selectionGfx.clear();
    const removed = this.propsContainer.removeChildren();
    for (const c of removed) {
      c.destroy({ children: true });
    }

    const invPpm = 1 / Math.max(0.1, pixelsPerMeter);

    for (const item of items) {
      const isSelected = item.id === selectedSceneryId;
      this.drawProp(item.assetId, item.x, item.y, item.rotationRad, item.scale, 1.0, isSelected, invPpm);
    }

    if (ghost) {
      this.drawProp(ghost.assetId, ghost.position.x, ghost.position.y, ghost.rotationRad, ghost.scale, 0.58, false, invPpm);
    }
  }

  private drawProp(
    assetId: string,
    x: number,
    y: number,
    rotationRad: number,
    scale: number,
    alpha: number,
    isSelected: boolean,
    invPpm: number
  ): void {
    const meta = this.assets.getMeta(assetId);
    const w = (meta?.widthMeters ?? 6) * scale;
    const h = (meta?.heightMeters ?? 6) * scale;
    const tex = this.assets.getTexture(assetId, this.onTextureLoaded);

    // Subtle directional drop shadow (+1.5m east, +1.5m south in canvas space)
    this.shadowGfx
      .ellipse(x + 1.4, -y + 1.6, w * 0.45, h * 0.45)
      .fill({ color: 0x000000, alpha: 0.28 * alpha });

    if (tex) {
      const sp = new Sprite(tex);
      sp.anchor.set(0.5, 0.5);
      sp.position.set(x, -y);
      sp.width = w;
      sp.height = h;
      sp.rotation = -rotationRad;
      sp.alpha = alpha;
      this.propsContainer.addChild(sp);
    } else {
      // Crisp procedural fallback when texture is loading or unavailable.
      const fallback = new Graphics();
      const color = meta?.category === "foliage" ? 0x1e5631 : meta?.category === "barrier" ? 0xd97706 : 0x475569;
      fallback
        .roundRect(-w * 0.5, -h * 0.5, w, h, Math.min(w, h) * 0.2)
        .fill({ color, alpha: 0.9 * alpha })
        .stroke({ width: 0.8 * invPpm, color: 0xe2e8f0, alpha: 0.65 * alpha });
      fallback.position.set(x, -y);
      fallback.rotation = -rotationRad;
      this.propsContainer.addChild(fallback);
    }

    if (isSelected) {
      const r = Math.max(w, h) * 0.58 + 1.5;
      this.selectionGfx
        .circle(x, -y, r)
        .stroke({ width: 2.2 * invPpm, color: 0x00d4ff, alpha: 0.95 });
    }
  }
}
