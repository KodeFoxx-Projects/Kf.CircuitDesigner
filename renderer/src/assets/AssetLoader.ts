import { Assets, Texture } from "pixi.js";
import type { SceneryAssetMetaDto } from "../types";

/**
 * Lazy-loading texture cache keyed by asset ID with safe procedural fallback.
 * Loads sprites from assets/packs/<pack-id>/ via catalog metadata supplied by C# CQRS.
 */
export class AssetLoader {
  private readonly metaById = new Map<string, SceneryAssetMetaDto>();
  private readonly textures = new Map<string, Texture>();
  private readonly loading = new Set<string>();

  public registerCatalog(items: SceneryAssetMetaDto[]): void {
    this.metaById.clear();
    for (const item of items) {
      this.metaById.set(item.id, item);
    }
  }

  public getMeta(assetId: string): SceneryAssetMetaDto | undefined {
    return this.metaById.get(assetId);
  }

  public getTexture(assetId: string, onLoaded: () => void): Texture | null {
    const cached = this.textures.get(assetId);
    if (cached) return cached;

    const meta = this.metaById.get(assetId);
    if (!meta || this.loading.has(assetId)) return null;

    this.loading.add(assetId);
    Assets.load<Texture>(meta.pngUrl)
      .then((tex) => {
        if (tex) {
          this.textures.set(assetId, tex);
          onLoaded();
        }
      })
      .catch(() => {
        // Fallback procedural shape renders cleanly if texture fails to load.
      })
      .finally(() => {
        this.loading.delete(assetId);
      });

    return null;
  }
}
