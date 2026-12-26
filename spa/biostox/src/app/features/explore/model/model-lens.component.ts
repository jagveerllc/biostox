import {
  afterRenderEffect,
  ChangeDetectionStrategy,
  Component,
  computed,
  DestroyRef,
  effect,
  ElementRef,
  inject,
  input,
  linkedSignal,
  signal,
  untracked,
  viewChild,
} from '@angular/core';
import { reducedMotion } from '@jagveerllc/platform/ui';
import { ExploreState } from '@/core/intelligence/explore.state';
import { ExploreMetrics } from '../explore-metrics';
import { metricColor, type SceneOverlay } from '../scene-overlay';
import { SceneValueComponent } from '../scene-value.component';
import { ModelCalloutComponent } from './model-callout.component';
import { MODEL_LENSES } from './model-lenses';
import { OPEN_MODEL } from './model-scenes';
import type {
  ModelController,
  ModelLens,
  ModelLensId,
  ModelPart,
  ModelPoint,
  ModelView,
} from './model.types';

/** Turns by key, in degrees: across and up or down. */
const TURNS: Record<string, [number, number]> = {
  ArrowLeft: [-12, 0],
  ArrowRight: [12, 0],
  ArrowUp: [0, -12],
  ArrowDown: [0, 12],
};
const ZOOM_IN = 0.85;

/** A lens on a 3D model: the model with its labels and controls, beside a list of the same structures. */
@Component({
  selector: 'app-model-lens',
  imports: [ModelCalloutComponent, SceneValueComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './model-lens.component.html',
  styleUrl: './model-lens.component.css',
})
export class ModelLensComponent {
  readonly lens = input.required<ModelLensId>();
  protected readonly data = inject(ExploreState);
  protected readonly metrics = inject(ExploreMetrics, { optional: true });
  private readonly model = computed(() => MODEL_LENSES[this.lens()]);
  protected readonly selected = computed(() => this.part(this.data.focusedStructure()?.id));
  /** The model on show, where a lens has more than one. Choosing a part that only one of them has brings that one up. */
  protected readonly variant = linkedSignal<string | undefined, string | undefined>({
    source: () => this.selected()?.variant,
    computation: (needed, previous) =>
      needed ?? previous?.value ?? this.model().variants?.models[0].id,
  });
  protected readonly content = computed<ModelLens>(() => ({
    ...this.model(),
    ...this.model().variants?.models.find(({ id }) => id === this.variant()),
  }));

  readonly status = signal<'loading' | 'ready' | 'unavailable'>('loading');
  protected readonly hovered = signal<string | null>(null);
  protected readonly hoveredLabel = computed(() => this.part(this.hovered())?.label);
  protected readonly labelled = signal(true);
  protected readonly isolated = signal(false);
  protected readonly shell = signal(true);
  protected readonly orbit = signal(false);
  protected readonly reduced = reducedMotion();
  protected readonly orbiting = computed(() => this.orbit() && !this.selected() && !this.reduced());
  protected readonly hint = globalThis.matchMedia?.('(pointer: coarse)')?.matches
    ? 'Drag to rotate · pinch to zoom'
    : 'Drag to rotate · scroll or pinch to zoom';

  private readonly points = signal<ModelPoint[]>([]);
  protected readonly callouts = computed(() => {
    const points =
      this.status() === 'unavailable'
        ? (this.content().diagram?.points ?? [])
        : this.labelled()
          ? this.points()
          : [];
    return points.filter((p) => p.visible).map((point) => ({ point, part: this.part(point.id)! }));
  });

  /** The metric's value for each part, while one is on. */
  protected readonly values = computed<SceneOverlay>(() => {
    const metrics = this.metrics;
    if (!metrics?.active()) return null;
    return new Map(this.content().parts.map(({ id }) => [id, metrics.point(id)]));
  });

  private readonly host = viewChild.required<ElementRef<HTMLElement>>('sceneHost');
  private readonly open = inject(OPEN_MODEL);
  private readonly destroyRef = inject(DestroyRef);
  private readonly scene = signal<ModelController | null>(null);
  /** The camera stays close to whatever is selected. */
  private readonly close = signal(false);
  private readonly view = computed<ModelView>(() => {
    const selected = this.selected();
    const shown = selected && (selected.variant ?? this.variant()) === this.variant();
    return {
      selected: shown ? selected.id : null,
      isolated: this.isolated() && !!shown,
      shell: this.shell(),
    };
  });

  constructor() {
    afterRenderEffect(() => {
      const variant = this.variant();
      untracked(() => void this.mount(variant));
    });
    effect(() => this.scene()?.update(this.view()));
    effect(() => {
      const { selected } = this.view();
      if (this.close() && selected) this.scene()?.focus(selected);
    });
    effect(() => this.scene()?.setOverlay(this.values()));
    effect(() => this.scene()?.setMotion(this.reduced(), this.orbiting()));
    this.destroyRef.onDestroy(() => this.scene()?.dispose());
  }

  protected color(part: ModelPart): string {
    const values = this.values();
    return values ? metricColor(values.get(part.id)) : part.color;
  }

  /** What the results say about a part: the metric's value, or how many there are. */
  protected description(part: ModelPart): string {
    const values = this.values();
    if (values) return this.metrics!.title() + ' · ' + (values.get(part.id)?.label ?? '—');
    const counts = this.data.facets()?.structures;
    if (!counts) return '';
    const count = counts[part.id] ?? 0;
    return count + (count === 1 ? ' development' : ' developments');
  }

  protected zoomIn(): void {
    this.scene()?.zoom(ZOOM_IN);
  }

  protected zoomOut(): void {
    this.scene()?.zoom(1 / ZOOM_IN);
  }

  protected reset(): void {
    this.close.set(false);
    this.isolated.set(false);
    this.shell.set(true);
    this.scene()?.reset();
  }

  protected focus(): void {
    this.close.set(true);
  }

  protected onKey(event: KeyboardEvent): void {
    if (!(event.target instanceof HTMLCanvasElement)) return;
    const turn = TURNS[event.key];
    if (turn) this.scene()?.rotate(...turn);
    else if (event.key === '+' || event.key === '=') this.zoomIn();
    else if (event.key === '-') this.zoomOut();
    else if (event.key === 'Home' || event.key === 'Escape') this.reset();
    else return;
    event.preventDefault();
  }

  private part(id: string | null | undefined): ModelPart | null {
    return this.model().parts.find((part) => part.id === id) ?? null;
  }

  private async mount(variant: string | undefined): Promise<void> {
    if (this.status() === 'unavailable') return;
    this.scene()?.dispose();
    this.scene.set(null);
    this.points.set([]);
    this.status.set('loading');
    const label = `${this.content().model}. Drag to rotate, scroll to zoom. Choose a structure in the model or in the list beside it. Arrow keys rotate; plus and minus zoom; Home resets.`;
    const current = () => variant === this.variant() && this.status() === 'loading';
    try {
      const scene = await this.open(
        this.lens(),
        this.host().nativeElement,
        label,
        {
          select: (id) => this.data.discover(id),
          hover: (id) => this.hovered.set(id),
          labels: (points) => this.points.set(points),
          unavailable: () => this.giveUp(),
        },
        variant
      );
      if (this.destroyRef.destroyed || !current()) return scene.dispose();
      this.scene.set(scene);
      this.status.set('ready');
    } catch {
      if (current()) this.giveUp();
    }
  }

  private giveUp(): void {
    this.scene()?.dispose();
    this.scene.set(null);
    this.status.set('unavailable');
  }
}
