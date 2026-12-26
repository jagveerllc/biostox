import { DOCUMENT } from '@angular/common';
import { FormsModule } from '@angular/forms';
import {
  afterNextRender,
  Component,
  computed,
  effect,
  ElementRef,
  inject,
  input,
  linkedSignal,
  OnDestroy,
  output,
  signal,
  viewChild,
} from '@angular/core';
import { GlobeLayersComponent } from './globe-layers.component';
import { ExploreMetrics } from '../explore-metrics';
import { SceneValueComponent } from '../scene-value.component';
import { ATLAS_GLOBE_SCENE_FACTORY } from './globe.factory';
import {
  GlobeCluster,
  GlobeLayer,
  GlobeSceneController,
  GlobeSite,
  GlobeView,
  validGlobeSites,
} from './globe.types';
import { RegionNumberPipe } from '@jagveerllc/platform/i18n';
import { reducedMotion } from '@jagveerllc/platform/ui';

export type { GlobeSite } from './globe.types';

@Component({
  selector: 'app-atlas-globe',
  standalone: true,
  imports: [RegionNumberPipe, FormsModule, SceneValueComponent, GlobeLayersComponent],
  templateUrl: './atlas-globe.component.html',
  styleUrl: './atlas-globe.component.css',
})
export class AtlasGlobeComponent implements OnDestroy {
  readonly sites = input<GlobeSite[]>([]);
  readonly selectedId = input<string | null>(null);
  /** How many developments the places hold, when the caller knows (a place can hold several). */
  readonly developments = input<number | null>(null);
  readonly siteSelected = output<string>();
  readonly locatedSites = computed(() => validGlobeSites(this.sites()));
  readonly selectedSite = computed(
    () => this.locatedSites().find((s) => s.entityId === this.selectedId()) ?? null
  );
  readonly metrics = inject(ExploreMetrics, { optional: true });
  readonly layer = signal<GlobeLayer>('sites');
  readonly clusters = signal<GlobeCluster[]>([]);
  readonly clusterIds = linkedSignal<Set<string> | null>(() => {
    this.locatedSites();
    return null;
  });
  readonly options = computed(() => {
    const ids = this.clusterIds();
    return ids ? this.locatedSites().filter((site) => ids.has(site.entityId)) : this.locatedSites();
  });
  private readonly overlay = computed(() => {
    if (!this.metrics?.active()) return null;
    return new Map(
      this.locatedSites().map((site) => [site.entityId, this.metrics!.point(site.entityId)])
    );
  });
  readonly status = signal<'loading' | 'ready' | 'unavailable'>('loading');
  readonly surfaceUnavailable = signal(false);
  readonly hoveredLabel = signal<string | null>(null);
  readonly motionPaused = signal(false);
  readonly reducedMotion = reducedMotion();
  readonly motionEnabled = computed(() => !this.motionPaused() && !this.reducedMotion());
  private readonly host = viewChild.required<ElementRef<HTMLElement>>('sceneHost');
  private readonly createScene = inject(ATLAS_GLOBE_SCENE_FACTORY);
  private readonly document = inject(DOCUMENT);
  private readonly view = computed<GlobeView>(() => ({
    sites: this.locatedSites(),
    selectedId: this.selectedId(),
    ...(this.layer() !== 'sites' ? { layer: this.layer() } : {}),
    ...(this.overlay() ? { overlay: this.overlay(), metricTitle: this.metrics?.title() } : {}),
  }));
  private scene?: GlobeSceneController;
  private destroyed = false;
  private visibility?: IntersectionObserver;
  private inView = true;
  private readonly visibilityChanged = () =>
    this.scene?.setVisible(this.inView && !this.document.hidden);

  constructor() {
    effect(() => {
      const view = this.view();
      this.scene?.update(view);
    });
    effect(() => {
      const enabled = this.motionEnabled();
      this.scene?.setMotion(enabled);
    });
    afterNextRender(() => {
      this.document.addEventListener('visibilitychange', this.visibilityChanged);
      void this.initialize();
    });
  }

  private async initialize(): Promise<void> {
    try {
      const scene = await this.createScene(this.host().nativeElement, {
        select: (id) => this.choose(id),
        clusters: (groups) => this.clusters.set(groups),
        hover: (label) => this.hoveredLabel.set(label),
        surfaceUnavailable: () => this.surfaceUnavailable.set(true),
        unavailable: () => {
          this.status.set('unavailable');
          this.scene?.dispose();
          this.scene = undefined;
        },
      });
      if (this.destroyed || this.status() === 'unavailable') {
        scene.dispose();
        return;
      }
      this.scene = scene;
      scene.update(this.view());
      scene.setMotion(this.motionEnabled());
      this.visibilityChanged();
      if (typeof IntersectionObserver !== 'undefined') {
        this.visibility = new IntersectionObserver((entries) => {
          this.inView = entries.some((entry) => entry.isIntersecting);
          this.visibilityChanged();
        });
        this.visibility.observe(this.host().nativeElement);
      }
      this.status.set('ready');
    } catch {
      if (!this.destroyed) this.status.set('unavailable');
    }
  }

  setLayer(layer: GlobeLayer): void {
    this.layer.set(layer);
    this.clusterIds.set(null);
    this.clusters.set([]);
  }

  openCluster(cluster: GlobeCluster): void {
    this.setLayer('sites');
    this.clusterIds.set(new Set(cluster.ids));
    this.scene?.zoomToCluster?.(cluster.ids[0]);
  }

  choose(entityId: string): void {
    if (this.locatedSites().some((site) => site.entityId === entityId)) {
      this.clusterIds.set(null);
      this.siteSelected.emit(entityId);
    }
  }
  zoom(factor: number): void {
    this.scene?.zoom(factor);
  }
  rotate(direction: number): void {
    this.scene?.rotate(direction * 18, 0);
  }
  reset(): void {
    this.clusterIds.set(null);
    this.scene?.reset();
  }
  toggleMotion(): void {
    this.motionPaused.update((value) => !value);
  }

  onKey(event: KeyboardEvent): void {
    if (event.target !== this.host().nativeElement.querySelector('canvas')) return;
    const directions: Record<string, [number, number]> = {
      ArrowLeft: [-12, 0],
      ArrowRight: [12, 0],
      ArrowUp: [0, 10],
      ArrowDown: [0, -10],
    };
    if (directions[event.key]) {
      event.preventDefault();
      this.scene?.rotate(...directions[event.key]);
    } else if (event.key === '+' || event.key === '=') {
      event.preventDefault();
      this.zoom(0.85);
    } else if (event.key === '-') {
      event.preventDefault();
      this.zoom(1.18);
    } else if (event.key === 'Home') {
      event.preventDefault();
      this.reset();
    }
  }

  ngOnDestroy(): void {
    this.destroyed = true;
    this.document.removeEventListener('visibilitychange', this.visibilityChanged);
    this.visibility?.disconnect();
    this.scene?.dispose();
    this.scene = undefined;
  }
}
