import {
  afterNextRender,
  computed,
  DestroyRef,
  ElementRef,
  inject,
  Injectable,
  Injector,
  signal,
} from '@angular/core';
import { ExploreState } from '@/core/intelligence/explore.state';

const DEFAULT = { filters: true, guide: true, results: true };

/** What a phone shows one at a time, above or below the model. */
export type MobilePanel = 'lenses' | 'search' | 'filters' | 'tools' | 'guide' | 'controls';

/** Which parts of Explore are on screen, for this visit. ExplorePage provides it. */
@Injectable()
export class ExploreLayout {
  private readonly data = inject(ExploreState);
  private readonly injector = inject(Injector);
  /** The page's element. */
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
  private readonly breakpoint = globalThis.matchMedia?.('(max-width: 850px)');
  private readonly previous = signal<typeof DEFAULT | null>(null);

  /** On a wide screen: the panels beside the lens. */
  readonly visible = signal(DEFAULT);
  readonly immersive = computed(() => this.previous() !== null);
  readonly changed = computed(
    () => this.immersive() || Object.values(this.visible()).some((shown) => !shown)
  );
  /** One column: either the lens with at most one panel, or the results. */
  readonly compact = signal(this.breakpoint?.matches ?? false);
  readonly panel = signal<MobilePanel | null>(null);
  readonly reading = signal(false);

  constructor() {
    const resize = () => {
      this.compact.set(!!this.breakpoint?.matches);
      this.read(!!this.data.selectedItemId());
    };
    this.breakpoint?.addEventListener('change', resize);
    inject(DestroyRef).onDestroy(() => this.breakpoint?.removeEventListener('change', resize));
  }

  toggle(panel: keyof typeof DEFAULT): void {
    this.visible.update((layout) => ({ ...layout, [panel]: !layout[panel] }));
  }

  restore(): void {
    this.previous.set(null);
    this.visible.set(DEFAULT);
  }

  /** Leaving the immersive view brings back the panels as they were. */
  toggleImmersive(): void {
    this.read(this.reading() && !this.compact());
    const previous = this.previous();
    this.previous.set(previous ? null : this.visible());
    this.visible.set(previous ?? { filters: false, guide: false, results: false });
    this.reveal(this.compact() ? '.mobile-lenses' : '.focus-toggle');
  }

  togglePanel(panel: MobilePanel): void {
    const closing = this.panel() === panel;
    this.panel.set(closing ? null : panel);
    if (closing) this.reveal('[data-toggle="' + panel + '"]');
    else if (panel === 'search') this.reveal('#discovery-search');
    else if (panel === 'lenses') this.reveal('#discovery-views [aria-pressed="true"]');
    else if (panel === 'guide') this.reveal('.bx-lens > aside button');
    else if (panel === 'controls') this.reveal('.bx-lens .view-controls input:not(:disabled)');
  }

  /** Closes the open panel, the results or the immersive view, whichever is on top. */
  back(): void {
    const panel = this.panel();
    if (panel) this.togglePanel(panel);
    else if (this.compact() && this.reading()) this.showLens();
    else if (this.immersive()) this.toggleImmersive();
  }

  /** On a phone, shows the results or the lens. The lens stays mounted, so its camera survives. */
  read(reading: boolean): void {
    this.panel.set(null);
    this.reading.set(reading);
  }

  showLens(): void {
    if (!this.compact()) return;
    this.read(false);
    this.reveal('.mobile-lenses');
  }

  showResults(): void {
    if (this.compact()) this.read(true);
    else if (!this.visible().results) this.toggle('results');
    this.reveal('#discovery-results', !this.compact());
  }

  /** Focuses a part of the page once it is there, and scrolls to it or to the top of the page. */
  private reveal(selector: string, scroll = false): void {
    afterNextRender(
      () => {
        const target = this.host.querySelector<HTMLElement>(selector);
        target?.focus({ preventScroll: true });
        const subpanel = target?.closest('.bx-lens > aside, .bx-lens .view-controls');
        (subpanel ?? (scroll ? target : null) ?? this.host).scrollIntoView?.({
          block: subpanel ? 'center' : 'start',
        });
      },
      { injector: this.injector }
    );
  }
}
