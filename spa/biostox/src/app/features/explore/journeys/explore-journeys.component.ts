import {
  ChangeDetectionStrategy,
  Component,
  inject,
  input,
  model,
  output,
  signal,
} from '@angular/core';
import { RouterLink } from '@angular/router';
import { ConfirmService } from '@jagveerllc/platform/ui';
import { APP_CONFIG } from '@/core/config';
import type { DiscoveryStructure } from '@/core/intelligence/explore.types';
import type { ExploreUrlState } from '../explore-url';
import { JOURNEYS, type Journey } from './journey';
import { JourneyEditorComponent } from './journey-editor.component';
import { JourneyDraft, stopView } from './journey-link';

/** Explore's journeys: Biostox's own, the one of the link that opened the page, and the one a person is making. */
@Component({
  selector: 'app-explore-journeys',
  imports: [JourneyEditorComponent, RouterLink],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (making()) {
      <app-journey-editor
        [view]="view()"
        [name]="name()"
        [structures]="structures()"
        (shown)="shown.emit($event)"
        (closed)="closed.emit(false)"
      />
    } @else {
      <section aria-label="Guided journeys">
        @if (journey(); as trip) {
          <div class="current" aria-live="polite">
            <span>{{ trip.title || 'Journey' }} · {{ index() + 1 }} / {{ trip.stops.length }}</span>
            <h2>{{ trip.stops[index()].title || 'Stop ' + (index() + 1) }}</h2>
            <p>{{ trip.stops[index()].hint }}</p>
          </div>
          <div class="actions">
            @if (trip.stops[index()].page; as page) {
              <a [routerLink]="['/w', slug(), ...page.path]">{{ page.label }} →</a>
            }
            @if (firstTitle(); as title) {
              <button type="button" [title]="title" (click)="opened.emit()">
                Open first record
              </button>
            }
            <button type="button" [disabled]="!index()" (click)="move(trip, index() - 1)">
              Back
            </button>
            @if (index() + 1 < trip.stops.length) {
              <button class="primary" type="button" (click)="move(trip, index() + 1)">
                Next stop →
              </button>
            } @else {
              <button class="primary" type="button" (click)="closed.emit(false)">
                Keep this view
              </button>
            }
            <button type="button" (click)="closed.emit(true)">Return to my view</button>
          </div>
        } @else if (linked(); as trip) {
          <div class="current">
            <span>A journey someone shared</span>
            <h2>{{ trip.title || 'Journey' }}</h2>
            <p>
              {{ trip.stops.length }} {{ trip.stops.length === 1 ? 'stop' : 'stops' }} with real
              records. Its text is by the person who made it, and {{ appName }} hasn’t checked it.
            </p>
          </div>
          <div class="actions">
            <button class="primary" type="button" (click)="move(trip, 0)">Start →</button>
            <button type="button" (click)="change(trip)">Make your own from it</button>
            <button type="button" (click)="linked.set(null)">Other journeys</button>
          </div>
        } @else {
          <div class="intro">
            <h2>Choose a journey</h2>
            <p>Three stops with real records. You can return to your view at any time.</p>
          </div>
          <div class="choices">
            @for (trip of journeys; track trip.title) {
              <button type="button" (click)="move(trip, 0)">
                {{ trip.title }} <span aria-hidden="true">→</span>
              </button>
            }
            <button type="button" class="make" (click)="making.set(true)">
              {{ draft.journey().stops.length ? 'Continue your journey' : 'Make your own' }}
              <span aria-hidden="true">+</span>
            </button>
          </div>
        }
      </section>
    }
  `,
  styleUrl: './explore-journeys.component.css',
})
export class ExploreJourneysComponent {
  private readonly confirm = inject(ConfirmService);
  protected readonly appName = inject(APP_CONFIG).app.name;
  readonly draft = inject(JourneyDraft);
  readonly journeys = JOURNEYS;

  readonly slug = input.required<string>();
  readonly firstTitle = input<string | null>();
  /** What Explore shows, for a person who makes a journey of it, and a name for it. */
  readonly view = input.required<ExploreUrlState>();
  readonly name = input.required<string>();
  readonly structures = input<readonly DiscoveryStructure[]>([]);
  readonly linked = model<Journey | null>(null);
  readonly making = model(false);

  readonly journey = signal<Journey | null>(null);
  readonly index = signal(0);
  /** A stop of the journey to follow. */
  readonly step = output<ExploreUrlState>();
  /** A stop of one's own, to look at. */
  readonly shown = output<ExploreUrlState>();
  readonly opened = output();
  readonly closed = output<boolean>();

  move(trip: Journey, index: number): void {
    this.journey.set(trip);
    this.index.set(index);
    this.step.emit(stopView(trip.stops[index]));
  }

  async change(trip: Journey): Promise<void> {
    const replaces = this.draft.journey().stops.length > 0;
    const sure =
      !replaces ||
      (await this.confirm.ask({
        title: 'Replace the journey you were making?',
        message: 'Its stops go. Links you copied before still work.',
        confirmLabel: 'Replace it',
      }));
    if (!sure) return;
    this.draft.set(trip);
    this.making.set(true);
  }
}
