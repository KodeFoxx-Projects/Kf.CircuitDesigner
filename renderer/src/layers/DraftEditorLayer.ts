import { Container, Graphics } from "pixi.js";
import type { DraftNodeDto, RenderOptionsDto, SceneDataDto, Vec2 } from "../types";

export type HoverTarget =
  | { kind: "node"; nodeId: string }
  | { kind: "handleIn"; nodeId: string }
  | { kind: "handleOut"; nodeId: string }
  | null;

/**
 * Renders live editing gizmos: curvature comb whiskers, Bezier tangent stalks & diamonds,
 * interactive control nodes, and instant GPU preview spline during drag gestures.
 */
export class DraftEditorLayer {
  public readonly container = new Container({ label: "draft-editor-gizmos" });
  private readonly combGfx = new Graphics();
  private readonly previewGfx = new Graphics();
  private readonly handlesGfx = new Graphics();
  private readonly nodesGfx = new Graphics();

  constructor() {
    this.container.addChild(this.combGfx, this.previewGfx, this.handlesGfx, this.nodesGfx);
  }

  public redraw(
    data: SceneDataDto | null,
    options: RenderOptionsDto,
    pixelsPerMeter: number,
    selectedNodeId: string | null,
    hover: HoverTarget,
    dragPreviewNodes: DraftNodeDto[] | null
  ): void {
    this.combGfx.clear();
    this.previewGfx.clear();
    this.handlesGfx.clear();
    this.nodesGfx.clear();

    if (!data) return;

    const invPpm = 1 / Math.max(0.1, pixelsPerMeter);

    // 1. Live Curvature Comb (cyan -> amber -> red whiskers proportional to |kappa|)
    if (options.showCurvatureComb && data.samples.length > 4) {
      this.drawCurvatureComb(data.samples, invPpm);
    }

    const activeNodes = dragPreviewNodes ?? data.nodes;

    // 2. Instant 60 FPS live preview curve while dragging a node or handle
    if (dragPreviewNodes && dragPreviewNodes.length >= 4) {
      this.drawLivePreviewBezier(dragPreviewNodes, invPpm);
    }

    if (!options.showNodes) return;

    // 3. Bezier tangent stalks & diamonds
    for (const node of activeNodes) {
      const showHandles = options.showAllHandles || node.id === selectedNodeId;
      if (!showHandles) continue;

      const inPos: Vec2 = { x: node.x + node.handleInX, y: node.y + node.handleInY };
      const outPos: Vec2 = { x: node.x + node.handleOutX, y: node.y + node.handleOutY };
      const stalkWidth = 1.4 * invPpm;
      const diamondR = 5.5 * invPpm;

      this.handlesGfx
        .moveTo(inPos.x, -inPos.y)
        .lineTo(node.x, -node.y)
        .lineTo(outPos.x, -outPos.y)
        .stroke({
          width: stalkWidth,
          color: node.symmetricHandles ? 0x00d4ff : 0xf59e0b,
          alpha: 0.78
        });

      const inHovered = hover?.kind === "handleIn" && hover.nodeId === node.id;
      const outHovered = hover?.kind === "handleOut" && hover.nodeId === node.id;

      this.drawDiamond(inPos.x, -inPos.y, diamondR * (inHovered ? 1.25 : 1), node.symmetricHandles ? 0x00d4ff : 0xf59e0b, invPpm);
      this.drawDiamond(outPos.x, -outPos.y, diamondR * (outHovered ? 1.25 : 1), node.symmetricHandles ? 0x00d4ff : 0xf59e0b, invPpm);
    }

    // 4. Control Nodes (Node 0 = Start/Finish in F1 Red)
    for (let i = 0; i < activeNodes.length; i++) {
      const node = activeNodes[i];
      if (!node) continue;

      const isStart = i === 0;
      const isSelected = node.id === selectedNodeId;
      const isHovered = hover?.kind === "node" && hover.nodeId === node.id;

      // Subtle road-width ring on selected node
      if (isSelected) {
        this.nodesGfx
          .circle(node.x, -node.y, node.roadWidthMeters * 0.5)
          .stroke({ width: 1.25 * invPpm, color: 0x00d4ff, alpha: 0.45 });
      }

      const r = (isSelected ? 7.5 : isHovered ? 7.0 : 5.8) * invPpm;
      const fill = isStart ? 0xe10600 : isSelected ? 0xffffff : 0x15151e;
      const stroke = isSelected ? 0xe10600 : isStart ? 0xffffff : isHovered ? 0x00d4ff : 0xcbd5e1;

      this.nodesGfx
        .circle(node.x, -node.y, r)
        .fill({ color: fill, alpha: 1 })
        .stroke({ width: (isSelected ? 2.6 : 1.8) * invPpm, color: stroke, alpha: 1 });
    }
  }

  private drawCurvatureComb(samples: SceneDataDto["samples"], invPpm: number): void {
    const stride = Math.max(2, Math.floor(samples.length / 260));
    const scaleMeters = 620.0; // kappa = 0.04 (R=25m) -> ~25 m whisker
    const whiskerW = Math.max(0.22, 1.1 * invPpm);

    for (let i = 0; i < samples.length; i += stride) {
      const s = samples[i];
      if (!s) continue;
      const absK = Math.abs(s.kappa);
      if (absK < 0.001) continue;

      const len = Math.min(48, absK * scaleMeters);
      const sideSign = s.kappa >= 0 ? -1 : 1; // project to outside of turn
      const tipX = s.x + s.nx * sideSign * len;
      const tipY = s.y + s.ny * sideSign * len;

      const color = absK > 0.038 ? 0xff2e2e : absK > 0.018 ? 0xf59e0b : 0x00d4ff;
      this.combGfx
        .moveTo(s.x, -s.y)
        .lineTo(tipX, -tipY)
        .stroke({ width: whiskerW, color, alpha: 0.65 });
    }
  }

  private drawLivePreviewBezier(nodes: DraftNodeDto[], invPpm: number): void {
    const n = nodes.length;
    const steps = 20;
    const first = nodes[0];
    if (!first) return;

    this.previewGfx.moveTo(first.x, -first.y);
    for (let i = 0; i < n; i++) {
      const a = nodes[i]!;
      const b = nodes[(i + 1) % n]!;
      const p0x = a.x;
      const p0y = a.y;
      const p1x = a.x + a.handleOutX;
      const p1y = a.y + a.handleOutY;
      const p2x = b.x + b.handleInX;
      const p2y = b.y + b.handleInY;
      const p3x = b.x;
      const p3y = b.y;

      for (let st = 1; st <= steps; st++) {
        const t = st / steps;
        const u = 1 - t;
        const x = u * u * u * p0x + 3 * u * u * t * p1x + 3 * u * t * t * p2x + t * t * t * p3x;
        const y = u * u * u * p0y + 3 * u * u * t * p1y + 3 * u * t * t * p2y + t * t * t * p3y;
        this.previewGfx.lineTo(x, -y);
      }
    }
    this.previewGfx.closePath().stroke({ width: 2.2 * invPpm, color: 0x00d4ff, alpha: 0.85 });
  }

  private drawDiamond(cx: number, cy: number, r: number, color: number, invPpm: number): void {
    this.handlesGfx
      .poly([cx, cy - r, cx + r, cy, cx, cy + r, cx - r, cy], true)
      .fill({ color: 0x0b0b10, alpha: 1 })
      .stroke({ width: 1.8 * invPpm, color, alpha: 1 });
  }
}
