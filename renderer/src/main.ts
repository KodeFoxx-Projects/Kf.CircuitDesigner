import { Application } from "pixi.js";
import { AssetLoader } from "./assets/AssetLoader";
import { MotorsportAudioEngine } from "./audio/MotorsportAudioEngine";
import { CameraRig } from "./camera/CameraRig";
import { EditorInteractionController } from "./interaction/EditorInteractionController";
import { DraftEditorLayer } from "./layers/DraftEditorLayer";
import { OverlayLayer } from "./layers/OverlayLayer";
import { RoadLayer } from "./layers/RoadLayer";
import { SceneLayers } from "./layers/SceneLayers";
import { SceneryLayer } from "./layers/SceneryLayer";
import { TerrainLayer } from "./layers/TerrainLayer";
import { VehicleLayer } from "./layers/VehicleLayer";
import type { DotNetCallbackRef, EditorTool, RacingLineOverlayDto, RenderOptionsDto, SceneDataDto, SceneryAssetMetaDto, SimulationFrameDto } from "./types";

let app: Application | null = null;
let hostEl: HTMLElement | null = null;
let resizeObserver: ResizeObserver | null = null;
let layers: SceneLayers | null = null;
let terrainLayer: TerrainLayer | null = null;
let roadLayer: RoadLayer | null = null;
let sceneryLayer: SceneryLayer | null = null;
let overlayLayer: OverlayLayer | null = null;
let vehicleLayer: VehicleLayer | null = null;
let editorLayer: DraftEditorLayer | null = null;
let interaction: EditorInteractionController | null = null;
let dotNetRef: DotNetCallbackRef | null = null;

const camera = new CameraRig();
const assetLoader = new AssetLoader();
const audioEngine = new MotorsportAudioEngine();

let sceneData: SceneDataDto | null = null;
let racingLineOverlay: RacingLineOverlayDto | null = null;
let simulationFrame: SimulationFrameDto | null = null;
let followCamEnabled = false;
let followCamJustActivated = false;
let selectedNodeId: string | null = null;
let selectedSceneryId: string | null = null;
let activeTool: EditorTool = "Select";
let options: RenderOptionsDto = {
  showGrid: true,
  showCurvatureComb: false,
  showNodes: true,
  showAllHandles: false,
  snapToGrid: false,
  gridSnapMeters: 5,
  editable: true,
  activeSceneryAssetId: null,
  sceneryScale: 1.0,
  sceneryAutoAlign: true
};

let dirty = false;

function scheduleRedraw(): void {
  dirty = true;
}

function redrawNow(): void {
  if (!app || !layers || !terrainLayer || !roadLayer || !sceneryLayer || !editorLayer) return;
  const w = app.screen.width;
  const h = app.screen.height;
  if (w <= 0 || h <= 0) return;

  camera.applyToWorldContainer(layers.world, w, h);
  terrainLayer.redraw(camera, w, h, options.showGrid, sceneData);
  roadLayer.redraw(
    sceneData,
    camera.pixelsPerMeter,
    activeTool,
    interaction?.paintPreview ?? null,
    interaction?.previewPitPoints ?? null
  );
  sceneryLayer.redraw(
    sceneData?.scenery ?? [],
    selectedSceneryId,
    interaction?.currentSceneryGhost ?? null,
    camera.pixelsPerMeter
  );
  overlayLayer?.redraw(
    racingLineOverlay,
    options.showRacingLine ?? false,
    options.showRacingMarkers ?? false,
    camera.pixelsPerMeter
  );
  vehicleLayer?.redraw(simulationFrame, camera.pixelsPerMeter);
  editorLayer.redraw(
    sceneData,
    options,
    camera.pixelsPerMeter,
    selectedNodeId,
    interaction?.currentHover ?? null,
    interaction?.previewNodes ?? null
  );
  dirty = false;
}

export async function mount(hostElementId: string, callbackRef: DotNetCallbackRef | null): Promise<boolean> {
  dispose();

  const host = document.getElementById(hostElementId);
  if (!host) return false;

  hostEl = host;
  dotNetRef = callbackRef;

  const pixiApp = new Application();
  await pixiApp.init({
    resizeTo: host,
    antialias: true,
    backgroundColor: 0x0b0b10,
    resolution: window.devicePixelRatio || 1,
    autoDensity: true
  });

  app = pixiApp;
  host.innerHTML = "";
  host.appendChild(pixiApp.canvas);

  layers = new SceneLayers();
  terrainLayer = new TerrainLayer();
  roadLayer = new RoadLayer();
  sceneryLayer = new SceneryLayer(assetLoader, scheduleRedraw);
  overlayLayer = new OverlayLayer();
  vehicleLayer = new VehicleLayer();
  editorLayer = new DraftEditorLayer();

  layers.terrain.addChild(terrainLayer.displayObject);
  layers.road.addChild(roadLayer.container);
  layers.scenery.addChild(sceneryLayer.container);
  layers.overlays.addChild(overlayLayer.container);
  layers.vehicles.addChild(vehicleLayer.container);
  layers.editorGizmos.addChild(editorLayer.container);
  pixiApp.stage.addChild(layers.world);

  interaction = new EditorInteractionController(
    pixiApp.canvas,
    camera,
    () => sceneData,
    () => options,
    () => activeTool,
    () => selectedNodeId,
    (id) => {
      selectedNodeId = id;
    },
    (id) => {
      selectedSceneryId = id;
    },
    () => dotNetRef,
    scheduleRedraw
  );

  resizeObserver = new ResizeObserver(() => {
    if (!app || !hostEl) return;
    app.renderer.resize(Math.max(1, hostEl.clientWidth), Math.max(1, hostEl.clientHeight));
    scheduleRedraw();
  });
  resizeObserver.observe(host);

  pixiApp.ticker.add(() => {
    if (followCamEnabled && simulationFrame && simulationFrame.cars.length > 0) {
      const target = (simulationFrame.followCarId
        ? simulationFrame.cars.find((c) => c.carId === simulationFrame!.followCarId)
        : simulationFrame.cars[0]) ?? simulationFrame.cars[0];
      if (target) {
        // Velocity look-ahead chase camera: looks slightly ahead into the corner!
        const leadMeters = Math.min(22, target.speedMps * 0.32);
        const goalX = target.x + Math.cos(target.headingRad) * leadMeters;
        const goalY = target.y + Math.sin(target.headingRad) * leadMeters;
        camera.centerMeters.x += (goalX - camera.centerMeters.x) * 0.16;
        camera.centerMeters.y += (goalY - camera.centerMeters.y) * 0.16;

        // Smoothly zoom into broadcast chase framing when Follow Cam is turned on from overview
        if (followCamJustActivated) {
          const targetPpm = 2.85;
          if (camera.pixelsPerMeter < targetPpm - 0.08) {
            camera.pixelsPerMeter += (targetPpm - camera.pixelsPerMeter) * 0.14;
          } else {
            followCamJustActivated = false;
          }
        }
        camera.mode = "follow";
        dirty = true;
      }
    }
    if (dirty) redrawNow();
  });

  scheduleRedraw();
  return true;
}

export function dispose(): void {
  audioEngine.dispose();
  interaction?.dispose();
  interaction = null;
  resizeObserver?.disconnect();
  resizeObserver = null;
  if (app) {
    app.destroy(true, { children: true });
    app = null;
  }
  layers = null;
  terrainLayer = null;
  roadLayer = null;
  sceneryLayer = null;
  overlayLayer = null;
  vehicleLayer = null;
  editorLayer = null;
  hostEl = null;
  dotNetRef = null;
}

export function registerAssets(items: SceneryAssetMetaDto[]): void {
  assetLoader.registerCatalog(items);
  scheduleRedraw();
}

export function setSceneData(data: SceneDataDto, fitToTrack = false): void {
  sceneData = data;
  if (fitToTrack && app && data.bounds) {
    camera.fitBounds(data.bounds, app.screen.width, app.screen.height);
  }
  scheduleRedraw();
}

export function setRacingLineOverlay(overlay: RacingLineOverlayDto | null): void {
  racingLineOverlay = overlay;
  scheduleRedraw();
}

export function setSimulationFrame(frame: SimulationFrameDto | null, followCamera = false, clearSkids = false): void {
  const wasFollowing = followCamEnabled;
  simulationFrame = frame;
  followCamEnabled = followCamera;
  if (followCamera && !wasFollowing) {
    followCamJustActivated = true;
  } else if (!followCamera) {
    followCamJustActivated = false;
    camera.mode = "overview";
  }

  if (clearSkids) vehicleLayer?.clearSkids();

  // Drive unique per-car Web Audio engine from the followed (or lead) car
  if (frame && frame.cars.length > 0) {
    const audioTarget = (frame.followCarId
      ? frame.cars.find((c) => c.carId === frame.followCarId)
      : frame.cars[0]) ?? frame.cars[0] ?? null;
    audioEngine.update(audioTarget, frame.isRunning);
  } else {
    audioEngine.silence();
  }

  scheduleRedraw();
}

export function setAudioConfig(enabled: boolean, volume: number): void {
  audioEngine.setConfig(enabled, volume);
  if (enabled) audioEngine.unlock();
}

export function unlockAudio(): void {
  audioEngine.unlock();
}

export function setOptions(next: RenderOptionsDto): void {
  options = { ...next };
  scheduleRedraw();
}

export function setTool(tool: EditorTool): void {
  activeTool = tool;
  if (app) {
    app.canvas.style.cursor = tool === "DrawSpline" || tool === "KerbPaint" || tool === "Markers" || tool === "Scenery"
      ? "crosshair"
      : "default";
  }
  scheduleRedraw();
}

export function setSelectedNode(nodeId: string | null): void {
  selectedNodeId = nodeId;
  scheduleRedraw();
}

export function setSelectedScenery(itemId: string | null): void {
  selectedSceneryId = itemId;
  scheduleRedraw();
}

export function fitTrack(): void {
  if (!app || !sceneData?.bounds) return;
  camera.fitBounds(sceneData.bounds, app.screen.width, app.screen.height);
  scheduleRedraw();
}

export function zoomBy(factor: number): void {
  if (!app) return;
  camera.zoomAtScreenPoint(
    { x: app.screen.width * 0.5, y: app.screen.height * 0.5 },
    factor,
    app.screen.width,
    app.screen.height
  );
  scheduleRedraw();
}

export function focusPoint(x: number, y: number, pixelsPerMeter?: number): void {
  camera.focusWorldPoint({ x, y }, pixelsPerMeter);
  scheduleRedraw();
}

(window as unknown as Record<string, unknown>).CircuitRenderer = {
  mount,
  dispose,
  registerAssets,
  setSceneData,
  setRacingLineOverlay,
  setSimulationFrame,
  setAudioConfig,
  unlockAudio,
  setOptions,
  setTool,
  setSelectedNode,
  setSelectedScenery,
  fitTrack,
  zoomBy,
  focusPoint
};
