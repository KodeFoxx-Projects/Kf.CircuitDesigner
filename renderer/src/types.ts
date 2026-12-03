export type Vec2 = { x: number; y: number };

export type CameraMode = "overview" | "follow" | "corner";

export type WorkspaceMode = "Paddock" | "Design" | "HotlapLab" | "RaceMode";

export type EditorTool = "Select" | "DrawSpline" | "Tangent" | "KerbPaint" | "PitLane" | "Markers" | "Scenery";

export type BoundsMeters = {
  minX: number;
  minY: number;
  maxX: number;
  maxY: number;
};

export type DraftNodeDto = {
  id: string;
  x: number;
  y: number;
  handleInX: number;
  handleInY: number;
  handleOutX: number;
  handleOutY: number;
  symmetricHandles: boolean;
  roadWidthMeters: number;
  crossfallDegrees: number;
  hasExplicitHandles: boolean;
};

export type TrackSampleDto = {
  s: number;
  x: number;
  y: number;
  lx: number;
  ly: number;
  rx: number;
  ry: number;
  nx: number;
  ny: number;
  kappa: number;
  crossfallDeg: number;
};

export type SurfaceStripQuadDto = {
  ix0: number;
  iy0: number;
  ox0: number;
  oy0: number;
  ox1: number;
  oy1: number;
  ix1: number;
  iy1: number;
  seg: number;
};

export type SurfaceStripDto = {
  id: string;
  material: string;
  side: string;
  startS: number;
  endS: number;
  widthMeters: number;
  lockedByUser: boolean;
  quads: SurfaceStripQuadDto[];
};

export type PitLaneSampleDto = {
  x: number;
  y: number;
  lx: number;
  ly: number;
  rx: number;
  ry: number;
};

export type PitBoxDto = {
  boxNumber: number;
  x: number;
  y: number;
  headingRad: number;
  lengthMeters: number;
  widthMeters: number;
};

export type PitLaneDto = {
  side: string;
  widthMeters: number;
  speedLimitMps: number;
  controlPoints: Vec2[];
  samples: PitLaneSampleDto[];
  pitBoxes: PitBoxDto[];
  limiterStartIndex: number;
  limiterEndIndex: number;
};

export type SectorGateDto = {
  sectorNumber: number;
  sMeters: number;
  lx: number;
  ly: number;
  rx: number;
  ry: number;
};

export type SectorZoneDto = {
  sectorNumber: number;
  startSMeters: number;
  endSMeters: number;
  lengthMeters: number;
  x: number;
  y: number;
};

export type CornerLabelDto = {
  id: string;
  number: number;
  name: string;
  sMeters: number;
  x: number;
  y: number;
};

export type SpeedTrapDto = {
  id: string;
  label: string;
  sMeters: number;
  lx: number;
  ly: number;
  rx: number;
  ry: number;
};

export type SceneryItemDto = {
  id: string;
  assetId: string;
  x: number;
  y: number;
  rotationRad: number;
  scale: number;
};

export type SceneryAssetMetaDto = {
  id: string;
  category: string;
  name: string;
  pngUrl: string;
  widthMeters: number;
  heightMeters: number;
};

export type DiagnosticDto = {
  code: string;
  severity: string;
  message: string;
  sMeters?: number | null;
  x?: number | null;
  y?: number | null;
};

export type SceneDataDto = {
  draftId: string;
  geometryHash: string;
  lengthMeters: number;
  drivingDirection: string;
  bounds: BoundsMeters;
  nodes: DraftNodeDto[];
  samples: TrackSampleDto[];
  surfaceStrips: SurfaceStripDto[];
  pitLane: PitLaneDto | null;
  sectorGates: SectorGateDto[];
  sectorZones: SectorZoneDto[];
  cornerLabels: CornerLabelDto[];
  speedTraps: SpeedTrapDto[];
  scenery: SceneryItemDto[];
  diagnostics: DiagnosticDto[];
};

export type TrajectorySampleDto = {
  s: number;
  x: number;
  y: number;
  d: number;
  speedMps: number;
  axMps2: number;
  ayMps2: number;
  throttle: number;
  brake: number;
  util: number;
};

export type BrakingMarkerDto = {
  s: number;
  x: number;
  y: number;
  entryKmh: number;
  apexKmh: number;
  distanceMeters: number;
};

export type ApexMarkerDto = {
  s: number;
  x: number;
  y: number;
  speedKmh: number;
  cornerName: string;
};

export type RacingLineOverlayDto = {
  objective: string;
  minSpeedMps: number;
  maxSpeedMps: number;
  primary: TrajectorySampleDto[];
  reference: TrajectorySampleDto[] | null;
  empirical?: TrajectorySampleDto[] | null;
  brakingMarkers: BrakingMarkerDto[];
  apexMarkers: ApexMarkerDto[];
};

export type RenderOptionsDto = {
  showGrid: boolean;
  showCurvatureComb: boolean;
  showNodes: boolean;
  showAllHandles: boolean;
  snapToGrid: boolean;
  gridSnapMeters: number;
  editable: boolean;
  activeSceneryAssetId: string | null;
  sceneryScale: number;
  sceneryAutoAlign: boolean;
  showRacingLine?: boolean;
  showRacingMarkers?: boolean;
};

export type CarPoseDto = {
  carId: string;
  code: string;
  vehicleProfileId: string;
  primaryHex: string;
  secondaryHex: string;
  x: number;
  y: number;
  headingRad: number;
  steerRad: number;
  speedMps: number;
  throttle: number;
  brake: number;
  gear: number;
  engineRpm: number;
  tyreUtilization: number;
  surface: string;
  bodyWidthMeters: number;
  bodyLengthMeters: number;
  position: number;
  isSlipping: boolean;
};

export type GhostPoseDto = {
  x: number;
  y: number;
  headingRad: number;
  bodyWidthMeters: number;
  bodyLengthMeters: number;
};

export type SimulationFrameDto = {
  isRunning: boolean;
  cars: CarPoseDto[];
  ghost: GhostPoseDto | null;
  followCarId: string | null;
};

export type DotNetCallbackRef = {
  invokeMethodAsync(methodName: string, ...args: unknown[]): Promise<unknown>;
};
