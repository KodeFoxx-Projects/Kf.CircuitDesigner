import { Container } from "pixi.js";

/**
 * Deterministic back-to-front scene graph layer stack.
 * UnderlayLayer is explicitly reserved for scaled reference-image tracing (M6).
 */
export class SceneLayers {
  public readonly world = new Container({ label: "world" });
  public readonly terrain = new Container({ label: "terrain" });
  public readonly underlay = new Container({ label: "underlay-reserved-m6" });
  public readonly road = new Container({ label: "road" });
  public readonly scenery = new Container({ label: "scenery" });
  public readonly overlays = new Container({ label: "overlays" });
  public readonly vehicles = new Container({ label: "vehicles" });
  public readonly editorGizmos = new Container({ label: "editor-gizmos" });

  constructor() {
    this.world.addChild(
      this.terrain,
      this.underlay,
      this.road,
      this.scenery,
      this.overlays,
      this.vehicles,
      this.editorGizmos
    );
  }
}
