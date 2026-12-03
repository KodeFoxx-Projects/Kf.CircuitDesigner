import type { CameraRig } from "../camera/CameraRig";
import type { HoverTarget } from "../layers/DraftEditorLayer";
import type { DraftNodeDto, RenderOptionsDto, SceneDataDto, SceneryItemDto, Vec2 } from "../types";

const NODE_HIT_RADIUS_PX = 14;
const HANDLE_HIT_RADIUS_PX = 12;
const PIT_HIT_RADIUS_PX = 13;

export type TrackEdgeProjection = {
  sampleIndex: number;
  activeFraction: number;
  side: "Left" | "Right";
  tangentAngleRad: number;
  distanceMeters: number;
};

export class HitTester {
  public hitTestGizmos(
    screenPos: Vec2,
    camera: CameraRig,
    viewportW: number,
    viewportH: number,
    nodes: DraftNodeDto[],
    selectedNodeId: string | null,
    options: RenderOptionsDto
  ): HoverTarget {
    if (!options.showNodes) return null;

    for (const node of nodes) {
      if (!options.showAllHandles && node.id !== selectedNodeId) continue;

      const inScreen = camera.worldToScreen(
        { x: node.x + node.handleInX, y: node.y + node.handleInY },
        viewportW,
        viewportH
      );
      if (Math.hypot(screenPos.x - inScreen.x, screenPos.y - inScreen.y) <= HANDLE_HIT_RADIUS_PX) {
        return { kind: "handleIn", nodeId: node.id };
      }

      const outScreen = camera.worldToScreen(
        { x: node.x + node.handleOutX, y: node.y + node.handleOutY },
        viewportW,
        viewportH
      );
      if (Math.hypot(screenPos.x - outScreen.x, screenPos.y - outScreen.y) <= HANDLE_HIT_RADIUS_PX) {
        return { kind: "handleOut", nodeId: node.id };
      }
    }

    let bestNode: string | null = null;
    let bestDist = NODE_HIT_RADIUS_PX;
    for (const node of nodes) {
      const s = camera.worldToScreen({ x: node.x, y: node.y }, viewportW, viewportH);
      const d = Math.hypot(screenPos.x - s.x, screenPos.y - s.y);
      if (d <= bestDist) {
        bestDist = d;
        bestNode = node.id;
      }
    }

    return bestNode ? { kind: "node", nodeId: bestNode } : null;
  }

  public hitTestPitNode(
    screenPos: Vec2,
    camera: CameraRig,
    viewportW: number,
    viewportH: number,
    pitPoints: Vec2[]
  ): number | null {
    for (let i = 0; i < pitPoints.length; i++) {
      const p = pitPoints[i]!;
      const s = camera.worldToScreen(p, viewportW, viewportH);
      if (Math.hypot(screenPos.x - s.x, screenPos.y - s.y) <= PIT_HIT_RADIUS_PX) {
        return i;
      }
    }
    return null;
  }

  public hitTestScenery(
    screenPos: Vec2,
    camera: CameraRig,
    viewportW: number,
    viewportH: number,
    items: SceneryItemDto[]
  ): SceneryItemDto | null {
    let best: SceneryItemDto | null = null;
    let bestDist = 20;
    for (let i = items.length - 1; i >= 0; i--) {
      const item = items[i]!;
      const s = camera.worldToScreen({ x: item.x, y: item.y }, viewportW, viewportH);
      const d = Math.hypot(screenPos.x - s.x, screenPos.y - s.y);
      if (d <= bestDist) {
        bestDist = d;
        best = item;
      }
    }
    return best;
  }

  public projectToTrack(worldPos: Vec2, data: SceneDataDto): TrackEdgeProjection | null {
    const samples = data.samples;
    const n = samples.length;
    if (n < 4) return null;

    let bestIdx = 0;
    let bestDistSq = Number.POSITIVE_INFINITY;
    for (let i = 0; i < n; i++) {
      const s = samples[i]!;
      const dx = worldPos.x - s.x;
      const dy = worldPos.y - s.y;
      const d2 = dx * dx + dy * dy;
      if (d2 < bestDistSq) {
        bestDistSq = d2;
        bestIdx = i;
      }
    }

    const s = samples[bestIdx]!;
    const next = samples[(bestIdx + 1) % n]!;
    const dx = worldPos.x - s.x;
    const dy = worldPos.y - s.y;
    const lat = dx * s.nx + dy * s.ny;
    const side: "Left" | "Right" = lat >= 0 ? "Left" : "Right";
    const tangentAngleRad = Math.atan2(next.y - s.y, next.x - s.x);

    return {
      sampleIndex: bestIdx,
      activeFraction: s.s / Math.max(1e-6, data.lengthMeters),
      side,
      tangentAngleRad,
      distanceMeters: Math.sqrt(bestDistSq)
    };
  }

  public findInsertionSegment(worldPos: Vec2, data: SceneDataDto): { insertAfterIndex: number; distanceMeters: number } {
    const nodes = data.nodes;
    const n = nodes.length;
    if (n < 2) return { insertAfterIndex: 0, distanceMeters: Number.POSITIVE_INFINITY };

    let bestIndex = 0;
    let bestDist = Number.POSITIVE_INFINITY;

    for (let i = 0; i < n; i++) {
      const a = nodes[i]!;
      const b = nodes[(i + 1) % n]!;
      const d = pointToSegmentDistance(worldPos, a, b);
      if (d < bestDist) {
        bestDist = d;
        bestIndex = i;
      }
    }

    return { insertAfterIndex: bestIndex, distanceMeters: bestDist };
  }
}

function pointToSegmentDistance(p: Vec2, a: Vec2, b: Vec2): number {
  const vx = b.x - a.x;
  const vy = b.y - a.y;
  const lenSq = vx * vx + vy * vy;
  if (lenSq < 1e-6) return Math.hypot(p.x - a.x, p.y - a.y);
  const t = Math.max(0, Math.min(1, ((p.x - a.x) * vx + (p.y - a.y) * vy) / lenSq));
  const px = a.x + vx * t;
  const py = a.y + vy * t;
  return Math.hypot(p.x - px, p.y - py);
}
