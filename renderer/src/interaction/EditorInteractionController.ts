import type { CameraRig } from "../camera/CameraRig";
import type { HoverTarget } from "../layers/DraftEditorLayer";
import type { KerbPaintPreview } from "../layers/RoadLayer";
import type { SceneryGhost } from "../layers/SceneryLayer";
import type { DotNetCallbackRef, DraftNodeDto, EditorTool, RenderOptionsDto, SceneDataDto, Vec2 } from "../types";
import { HitTester } from "./HitTester";

type DragState =
  | { kind: "none" }
  | { kind: "pan"; lastScreen: Vec2 }
  | { kind: "node"; nodeId: string; moved: boolean }
  | { kind: "handleIn"; nodeId: string; moved: boolean }
  | { kind: "handleOut"; nodeId: string; moved: boolean }
  | { kind: "pitNode"; index: number; moved: boolean }
  | { kind: "kerbPaint"; side: "Left" | "Right"; startIndex: number; endIndex: number }
  | { kind: "sceneryMove"; itemId: string; moved: boolean; x: number; y: number };

/**
 * Tactile pointer & wheel interaction controller supporting spline sculpting, edge kerb painting,
 * pit-lane node dragging, marker placement, and road-aligned scenery stamping.
 */
export class EditorInteractionController {
  private readonly hitTester = new HitTester();
  private drag: DragState = { kind: "none" };
  private hover: HoverTarget = null;
  private dragPreviewNodes: DraftNodeDto[] | null = null;
  private pitPreviewPoints: Vec2[] | null = null;
  private sceneryGhost: SceneryGhost | null = null;
  private manualRotationRad = 0;
  private spacePanHeld = false;
  private lastCursorPushMs = 0;

  private readonly onPointerDownBound: (e: PointerEvent) => void;
  private readonly onPointerMoveBound: (e: PointerEvent) => void;
  private readonly onPointerUpBound: (e: PointerEvent) => void;
  private readonly onWheelBound: (e: WheelEvent) => void;
  private readonly onDblClickBound: (e: MouseEvent) => void;
  private readonly onContextMenuBound: (e: MouseEvent) => void;
  private readonly onKeyDownBound: (e: KeyboardEvent) => void;
  private readonly onKeyUpBound: (e: KeyboardEvent) => void;

  constructor(
    private readonly canvas: HTMLCanvasElement,
    private readonly camera: CameraRig,
    private readonly getScene: () => SceneDataDto | null,
    private readonly getOptions: () => RenderOptionsDto,
    private readonly getTool: () => EditorTool,
    private readonly getSelectedNodeId: () => string | null,
    private readonly setSelectedNodeId: (id: string | null) => void,
    private readonly setSelectedSceneryId: (id: string | null) => void,
    private readonly getDotNet: () => DotNetCallbackRef | null,
    private readonly requestRedraw: () => void
  ) {
    this.onPointerDownBound = this.onPointerDown.bind(this);
    this.onPointerMoveBound = this.onPointerMove.bind(this);
    this.onPointerUpBound = this.onPointerUp.bind(this);
    this.onWheelBound = this.onWheel.bind(this);
    this.onDblClickBound = this.onDblClick.bind(this);
    this.onContextMenuBound = (e) => e.preventDefault();
    this.onKeyDownBound = this.onKeyDown.bind(this);
    this.onKeyUpBound = this.onKeyUp.bind(this);

    canvas.addEventListener("pointerdown", this.onPointerDownBound);
    window.addEventListener("pointermove", this.onPointerMoveBound);
    window.addEventListener("pointerup", this.onPointerUpBound);
    canvas.addEventListener("wheel", this.onWheelBound, { passive: false });
    canvas.addEventListener("dblclick", this.onDblClickBound);
    canvas.addEventListener("contextmenu", this.onContextMenuBound);
    window.addEventListener("keydown", this.onKeyDownBound);
    window.addEventListener("keyup", this.onKeyUpBound);
  }

  public get currentHover(): HoverTarget {
    return this.hover;
  }

  public get previewNodes(): DraftNodeDto[] | null {
    return this.dragPreviewNodes;
  }

  public get previewPitPoints(): Vec2[] | null {
    return this.pitPreviewPoints;
  }

  public get paintPreview(): KerbPaintPreview | null {
    if (this.drag.kind !== "kerbPaint") return null;
    return { side: this.drag.side, startIndex: this.drag.startIndex, endIndex: this.drag.endIndex };
  }

  public get currentSceneryGhost(): SceneryGhost | null {
    return this.getTool() === "Scenery" ? this.sceneryGhost : null;
  }

  public dispose(): void {
    this.canvas.removeEventListener("pointerdown", this.onPointerDownBound);
    window.removeEventListener("pointermove", this.onPointerMoveBound);
    window.removeEventListener("pointerup", this.onPointerUpBound);
    this.canvas.removeEventListener("wheel", this.onWheelBound);
    this.canvas.removeEventListener("dblclick", this.onDblClickBound);
    this.canvas.removeEventListener("contextmenu", this.onContextMenuBound);
    window.removeEventListener("keydown", this.onKeyDownBound);
    window.removeEventListener("keyup", this.onKeyUpBound);
  }

  private getLocalPoint(e: MouseEvent): Vec2 {
    const rect = this.canvas.getBoundingClientRect();
    return { x: e.clientX - rect.left, y: e.clientY - rect.top };
  }

  private onKeyDown(e: KeyboardEvent): void {
    if (isTextInput(e.target)) return;
    if (e.code === "Space") {
      this.spacePanHeld = true;
      this.canvas.style.cursor = "grab";
    } else if (e.key.toLowerCase() === "r" && this.getTool() === "Scenery") {
      this.manualRotationRad += Math.PI / 12; // +15° per tap
      if (this.sceneryGhost) {
        this.sceneryGhost.rotationRad = this.manualRotationRad;
        this.requestRedraw();
      }
    }
  }

  private onKeyUp(e: KeyboardEvent): void {
    if (e.code === "Space") {
      this.spacePanHeld = false;
      this.canvas.style.cursor = "default";
    }
  }

  private onWheel(e: WheelEvent): void {
    e.preventDefault();
    const pt = this.getLocalPoint(e);
    const rect = this.canvas.getBoundingClientRect();
    const factor = e.deltaY < 0 ? 1.14 : 1 / 1.14;
    this.camera.zoomAtScreenPoint(pt, factor, rect.width, rect.height);
    this.requestRedraw();
  }

  private onPointerDown(e: PointerEvent): void {
    const pt = this.getLocalPoint(e);
    const rect = this.canvas.getBoundingClientRect();
    const scene = this.getScene();
    const options = this.getOptions();
    const tool = this.getTool();

    if (e.button === 1 || e.button === 2 || this.spacePanHeld) {
      this.drag = { kind: "pan", lastScreen: pt };
      this.canvas.style.cursor = "grabbing";
      return;
    }

    if (e.button !== 0 || !scene) return;

    if (options.editable) {
      // 1. Kerb / Runoff edge painting tool
      if (tool === "KerbPaint") {
        const world = this.camera.screenToWorld(pt, rect.width, rect.height);
        const proj = this.hitTester.projectToTrack(world, scene);
        if (proj && proj.distanceMeters <= 45) {
          this.drag = { kind: "kerbPaint", side: proj.side, startIndex: proj.sampleIndex, endIndex: proj.sampleIndex };
          this.requestRedraw();
          return;
        }
      }

      // 2. Pit-lane control node dragging
      if (tool === "PitLane" && scene.pitLane) {
        const hitIdx = this.hitTester.hitTestPitNode(pt, this.camera, rect.width, rect.height, scene.pitLane.controlPoints);
        if (hitIdx !== null) {
          this.pitPreviewPoints = scene.pitLane.controlPoints.map((p) => ({ ...p }));
          this.drag = { kind: "pitNode", index: hitIdx, moved: false };
          this.canvas.style.cursor = "grabbing";
          this.requestRedraw();
          return;
        }
      }

      // 3. Corner Label / Speed Trap station marker placement
      if (tool === "Markers") {
        const world = this.camera.screenToWorld(pt, rect.width, rect.height);
        const proj = this.hitTester.projectToTrack(world, scene);
        if (proj && proj.distanceMeters <= 45) {
          void this.getDotNet()?.invokeMethodAsync("OnTrackStationClicked", proj.activeFraction);
          return;
        }
      }

      // 4. Scenery stamping or dragging existing props
      if (tool === "Scenery") {
        const hitProp = this.hitTester.hitTestScenery(pt, this.camera, rect.width, rect.height, scene.scenery);
        if (hitProp) {
          this.setSelectedSceneryId(hitProp.id);
          void this.getDotNet()?.invokeMethodAsync("OnScenerySelected", hitProp.id);
          this.drag = { kind: "sceneryMove", itemId: hitProp.id, moved: false, x: hitProp.x, y: hitProp.y };
          this.canvas.style.cursor = "grabbing";
          this.requestRedraw();
          return;
        }

        if (options.activeSceneryAssetId) {
          const world = this.camera.screenToWorld(pt, rect.width, rect.height);
          const rot = this.computeSceneryRotation(world, scene, options);
          void this.getDotNet()?.invokeMethodAsync(
            "OnSceneryPlaced",
            options.activeSceneryAssetId,
            world.x,
            world.y,
            rot,
            options.sceneryScale
          );
          return;
        }
      }

      // 5. Standard node & Bezier handle sculpting
      if (tool === "Select" || tool === "Tangent" || tool === "DrawSpline") {
        const hit = this.hitTester.hitTestGizmos(
          pt,
          this.camera,
          rect.width,
          rect.height,
          scene.nodes,
          this.getSelectedNodeId(),
          options
        );

        if (hit) {
          this.setSelectedNodeId(hit.nodeId);
          this.setSelectedSceneryId(null);
          void this.getDotNet()?.invokeMethodAsync("OnNodeSelected", hit.nodeId);
          this.dragPreviewNodes = cloneNodes(scene.nodes);
          this.drag = { kind: hit.kind, nodeId: hit.nodeId, moved: false };
          this.canvas.style.cursor = "grabbing";
          this.requestRedraw();
          return;
        }

        if (tool === "Select") {
          const hitProp = this.hitTester.hitTestScenery(pt, this.camera, rect.width, rect.height, scene.scenery);
          if (hitProp) {
            this.setSelectedSceneryId(hitProp.id);
            void this.getDotNet()?.invokeMethodAsync("OnScenerySelected", hitProp.id);
            this.drag = { kind: "sceneryMove", itemId: hitProp.id, moved: false, x: hitProp.x, y: hitProp.y };
            this.canvas.style.cursor = "grabbing";
            this.requestRedraw();
            return;
          }
        }

        if (tool === "DrawSpline") {
          let world = this.camera.screenToWorld(pt, rect.width, rect.height);
          if (options.snapToGrid || e.shiftKey) {
            world = snapPoint(world, options.gridSnapMeters);
          }
          const seg = this.hitTester.findInsertionSegment(world, scene);
          void this.getDotNet()?.invokeMethodAsync("OnNodeInserted", seg.insertAfterIndex, world.x, world.y);
          return;
        }
      }
    }

    this.drag = { kind: "pan", lastScreen: pt };
    this.canvas.style.cursor = "grabbing";
  }

  private onPointerMove(e: PointerEvent): void {
    const pt = this.getLocalPoint(e);
    const rect = this.canvas.getBoundingClientRect();
    const scene = this.getScene();
    const options = this.getOptions();
    const tool = this.getTool();

    const now = performance.now();
    if (now - this.lastCursorPushMs > 65 && rect.width > 0) {
      this.lastCursorPushMs = now;
      const w = this.camera.screenToWorld(pt, rect.width, rect.height);
      void this.getDotNet()?.invokeMethodAsync("OnCursorMoved", w.x, w.y);
    }

    if (this.drag.kind === "pan") {
      const dx = pt.x - this.drag.lastScreen.x;
      const dy = pt.y - this.drag.lastScreen.y;
      if (this.camera.mode === "follow" && (Math.abs(dx) > 2 || Math.abs(dy) > 2)) {
        this.camera.mode = "overview";
        void this.getDotNet()?.invokeMethodAsync("OnFollowCamUnlocked");
      }
      this.camera.panByScreenDelta(dx, dy);
      this.drag.lastScreen = pt;
      this.requestRedraw();
      return;
    }

    if (this.drag.kind === "kerbPaint" && scene) {
      const world = this.camera.screenToWorld(pt, rect.width, rect.height);
      const proj = this.hitTester.projectToTrack(world, scene);
      if (proj) {
        this.drag.endIndex = proj.sampleIndex;
        this.requestRedraw();
      }
      return;
    }

    if (this.drag.kind === "pitNode" && this.pitPreviewPoints) {
      let world = this.camera.screenToWorld(pt, rect.width, rect.height);
      if (options.snapToGrid || e.shiftKey) world = snapPoint(world, options.gridSnapMeters);
      const target = this.pitPreviewPoints[this.drag.index];
      if (target) {
        target.x = world.x;
        target.y = world.y;
        this.drag.moved = true;
        this.requestRedraw();
      }
      return;
    }

    if (this.drag.kind === "sceneryMove") {
      const world = this.camera.screenToWorld(pt, rect.width, rect.height);
      this.drag.x = world.x;
      this.drag.y = world.y;
      this.drag.moved = true;
      return;
    }

    if ((this.drag.kind === "node" || this.drag.kind === "handleIn" || this.drag.kind === "handleOut") && this.dragPreviewNodes) {
      let world = this.camera.screenToWorld(pt, rect.width, rect.height);
      if (this.drag.kind === "node" && (options.snapToGrid || e.shiftKey)) {
        world = snapPoint(world, options.gridSnapMeters);
      }

      const dragNodeId = this.drag.nodeId;
      const target = this.dragPreviewNodes.find((n) => n.id === dragNodeId);
      if (!target) return;

      if (this.drag.kind === "node") {
        target.x = world.x;
        target.y = world.y;
        recomputeAutoHandles(this.dragPreviewNodes);
      } else if (this.drag.kind === "handleOut") {
        target.handleOutX = world.x - target.x;
        target.handleOutY = world.y - target.y;
        target.hasExplicitHandles = true;
        if (target.symmetricHandles && !e.altKey) {
          target.handleInX = -target.handleOutX;
          target.handleInY = -target.handleOutY;
        } else if (e.altKey) {
          target.symmetricHandles = false;
        }
      } else if (this.drag.kind === "handleIn") {
        target.handleInX = world.x - target.x;
        target.handleInY = world.y - target.y;
        target.hasExplicitHandles = true;
        if (target.symmetricHandles && !e.altKey) {
          target.handleOutX = -target.handleInX;
          target.handleOutY = -target.handleInY;
        } else if (e.altKey) {
          target.symmetricHandles = false;
        }
      }

      this.drag.moved = true;
      this.requestRedraw();
      return;
    }

    // Ghost preview for Scenery stamping tool
    if (tool === "Scenery" && scene && options.editable && options.activeSceneryAssetId) {
      const world = this.camera.screenToWorld(pt, rect.width, rect.height);
      const rot = this.computeSceneryRotation(world, scene, options);
      this.sceneryGhost = {
        assetId: options.activeSceneryAssetId,
        position: world,
        rotationRad: rot,
        scale: options.sceneryScale
      };
      this.canvas.style.cursor = "crosshair";
      this.requestRedraw();
      return;
    } else if (this.sceneryGhost) {
      this.sceneryGhost = null;
      this.requestRedraw();
    }

    if (scene && options.editable && (tool === "Select" || tool === "Tangent" || tool === "DrawSpline")) {
      const nextHover = this.hitTester.hitTestGizmos(
        pt,
        this.camera,
        rect.width,
        rect.height,
        scene.nodes,
        this.getSelectedNodeId(),
        options
      );
      if (!hoverEquals(this.hover, nextHover)) {
        this.hover = nextHover;
        this.canvas.style.cursor = nextHover ? "pointer" : tool === "DrawSpline" ? "crosshair" : "default";
        this.requestRedraw();
      }
    }
  }

  private onPointerUp(): void {
    if (this.drag.kind === "none") return;
    const scene = this.getScene();

    if (this.drag.kind === "node" && this.drag.moved && this.dragPreviewNodes) {
      const dragNodeId = this.drag.nodeId;
      const node = this.dragPreviewNodes.find((n) => n.id === dragNodeId);
      if (node) void this.getDotNet()?.invokeMethodAsync("OnNodeMoved", node.id, node.x, node.y);
    } else if ((this.drag.kind === "handleIn" || this.drag.kind === "handleOut") && this.drag.moved && this.dragPreviewNodes) {
      const dragNodeId = this.drag.nodeId;
      const node = this.dragPreviewNodes.find((n) => n.id === dragNodeId);
      if (node) {
        void this.getDotNet()?.invokeMethodAsync(
          "OnHandleMoved",
          node.id,
          node.handleInX,
          node.handleInY,
          node.handleOutX,
          node.handleOutY,
          node.symmetricHandles
        );
      }
    } else if (this.drag.kind === "pitNode" && this.drag.moved && this.pitPreviewPoints) {
      const idx = this.drag.index;
      const p = this.pitPreviewPoints[idx];
      if (p) void this.getDotNet()?.invokeMethodAsync("OnPitNodeMoved", idx, p.x, p.y);
    } else if (this.drag.kind === "kerbPaint" && scene && scene.samples.length > 0) {
      const a = scene.samples[this.drag.startIndex];
      const b = scene.samples[this.drag.endIndex];
      if (a && b && this.drag.startIndex !== this.drag.endIndex) {
        const startFrac = a.s / Math.max(1e-6, scene.lengthMeters);
        const endFrac = b.s / Math.max(1e-6, scene.lengthMeters);
        void this.getDotNet()?.invokeMethodAsync("OnSurfaceStripPainted", this.drag.side, startFrac, endFrac);
      }
    } else if (this.drag.kind === "sceneryMove" && this.drag.moved) {
      void this.getDotNet()?.invokeMethodAsync("OnSceneryMoved", this.drag.itemId, this.drag.x, this.drag.y);
    }

    this.drag = { kind: "none" };
    this.dragPreviewNodes = null;
    this.pitPreviewPoints = null;
    this.canvas.style.cursor = this.spacePanHeld ? "grab" : "default";
    this.requestRedraw();
  }

  private onDblClick(e: MouseEvent): void {
    const scene = this.getScene();
    const options = this.getOptions();
    const tool = this.getTool();
    if (!scene || !options.editable) return;
    if (tool !== "Select" && tool !== "DrawSpline" && tool !== "Tangent") return;

    const pt = this.getLocalPoint(e);
    const rect = this.canvas.getBoundingClientRect();
    let world = this.camera.screenToWorld(pt, rect.width, rect.height);
    if (options.snapToGrid || e.shiftKey) world = snapPoint(world, options.gridSnapMeters);

    const seg = this.hitTester.findInsertionSegment(world, scene);
    void this.getDotNet()?.invokeMethodAsync("OnNodeInserted", seg.insertAfterIndex, world.x, world.y);
  }

  private computeSceneryRotation(world: Vec2, scene: SceneDataDto, options: RenderOptionsDto): number {
    if (!options.sceneryAutoAlign) return this.manualRotationRad;
    const proj = this.hitTester.projectToTrack(world, scene);
    return proj ? proj.tangentAngleRad + this.manualRotationRad : this.manualRotationRad;
  }
}

function cloneNodes(nodes: DraftNodeDto[]): DraftNodeDto[] {
  return nodes.map((n) => ({ ...n }));
}

function recomputeAutoHandles(nodes: DraftNodeDto[]): void {
  const n = nodes.length;
  for (let i = 0; i < n; i++) {
    const curr = nodes[i]!;
    if (curr.hasExplicitHandles) continue;
    const prev = nodes[(i - 1 + n) % n]!;
    const next = nodes[(i + 1) % n]!;
    curr.handleOutX = (next.x - prev.x) / 6;
    curr.handleOutY = (next.y - prev.y) / 6;
    curr.handleInX = -curr.handleOutX;
    curr.handleInY = -curr.handleOutY;
  }
}

function snapPoint(p: Vec2, step: number): Vec2 {
  const s = Math.max(1, step);
  return { x: Math.round(p.x / s) * s, y: Math.round(p.y / s) * s };
}

function hoverEquals(a: HoverTarget, b: HoverTarget): boolean {
  if (a === b) return true;
  if (!a || !b) return false;
  return a.kind === b.kind && a.nodeId === b.nodeId;
}

function isTextInput(target: EventTarget | null): boolean {
  if (!(target instanceof HTMLElement)) return false;
  const tag = target.tagName.toLowerCase();
  return tag === "input" || tag === "textarea" || target.isContentEditable;
}
