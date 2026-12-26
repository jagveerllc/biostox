import {
  ChangeDetectionStrategy,
  Component,
  computed,
  inject,
  input,
  output,
  signal,
} from '@angular/core';
import { ConfirmService, CopyField } from '@jagveerllc/platform/ui';
import { APP_CONFIG } from '@/core/config';
import type { DiscoveryStructure } from '@/core/intelligence/explore.types';
import { describeView, savedViewQuery } from '../../follows/saved-view-url';
import { type ExploreUrlState, exploreUrlKey } from '../explore-url';
import type { Journey, JourneyStop } from './journey';
import {
  JourneyDraft,
  MAX_HINT,
  MAX_STOPS,
  MAX_TITLE,
  journeyFragment,
  stopView,
} from './journey-link';

/** Makes a journey from views of Explore, which stays on the page below, and gives its link. */
@Component({
  selector: 'app-journey-editor',
  imports: [CopyField],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './journey-editor.component.html',
  styleUrl: './journey-editor.component.css',
})
export class JourneyEditorComponent {
  private readonly draft = inject(JourneyDraft);
  private readonly confirm = inject(ConfirmService);
  protected readonly hint = `The link holds the whole journey, and ${inject(APP_CONFIG).app.name} keeps no copy. Save it, and copy it again after a change. Anyone with an account can open it.`;

  /** What Explore shows now, and a name for it. */
  readonly view = input.required<ExploreUrlState>();
  readonly name = input.required<string>();
  readonly structures = input<readonly DiscoveryStructure[]>([]);
  readonly shown = output<ExploreUrlState>();
  readonly closed = output();

  readonly journey = this.draft.journey;
  readonly index = signal(0);
  readonly current = computed<JourneyStop | undefined>(() => this.journey().stops[this.index()]);
  readonly full = computed(() => this.journey().stops.length >= MAX_STOPS);
  readonly link = computed(() => `${location.origin}/explore#${journeyFragment(this.journey())}`);
  /** Whether Explore shows the stop as it is. */
  readonly same = computed(() => {
    const stop = this.current();
    return !!stop && exploreUrlKey(stopView(stop)) === exploreUrlKey(this.view());
  });
  readonly max = { stops: MAX_STOPS, title: MAX_TITLE, hint: MAX_HINT };

  describe(stop: JourneyStop): string {
    const view = stopView(stop);
    const record = view.item ? ' · one record open' : '';
    return describeView(savedViewQuery(view), this.structures()) + record;
  }

  rename(title: string): void {
    this.draft.set({ ...this.journey(), title });
  }

  /** Changes the stop on screen. */
  edit(change: Partial<JourneyStop>): void {
    this.stops((stops) => stops.map((s, i) => (i === this.index() ? { ...s, ...change } : s)));
  }

  add(): void {
    this.stops((stops) => [
      ...stops,
      { title: this.name().slice(0, MAX_TITLE), hint: '', view: this.view() },
    ]);
    this.index.set(this.journey().stops.length - 1);
  }

  show(index: number): void {
    this.index.set(index);
    this.shown.emit(stopView(this.journey().stops[index]));
  }

  move(by: number): void {
    const from = this.index();
    this.stops((stops) => {
      const next = stops.filter((_, i) => i !== from);
      next.splice(from + by, 0, stops[from]);
      return next;
    });
    this.index.set(from + by);
  }

  remove(): void {
    this.stops((stops) => stops.filter((_, i) => i !== this.index()));
    this.index.set(Math.max(0, Math.min(this.index(), this.journey().stops.length - 1)));
  }

  async startOver(): Promise<void> {
    const sure = await this.confirm.ask({
      title: 'Start over?',
      message: 'This removes your stops here. Links you copied before still work.',
      confirmLabel: 'Start over',
    });
    if (!sure) return;
    this.draft.set({ title: '', stops: [] });
    this.index.set(0);
  }

  private stops(change: (stops: readonly JourneyStop[]) => Journey['stops']): void {
    this.draft.set({ ...this.journey(), stops: change(this.journey().stops) });
  }
}
