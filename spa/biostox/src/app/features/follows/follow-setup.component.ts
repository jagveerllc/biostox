import {
  ChangeDetectionStrategy,
  Component,
  computed,
  inject,
  input,
  linkedSignal,
  output,
  signal,
} from '@angular/core';
import { FollowService } from '@/core/follows/follow.service';
import type { FollowNamesResult, FollowTarget } from '@/core/follows/follows.types';
import { ExploreApi } from '@/core/intelligence/explore.api';
import { NO_FILTERS, type SubjectKind } from '@/core/intelligence/explore.types';
import { keyedLoad, keyedRequest } from '@/core/intelligence/keyed-load';
import { MarketsApi } from '../explore/markets/markets.api';
import { FollowButtonComponent } from './follow-button.component';
import { map } from 'rxjs';

/** What the API takes in one list. */
const MAX_NAMES = 100;
const MAX_NAME_LENGTH = 200;
const PER_GROUP = 8;

/** A comma ends a name, except before a company's legal form: "Moderna, Inc." is one name. */
const SEPARATOR =
  /[\n;\t]+|,(?!\s*(?:inc|incorporated|ltd|limited|llc|corp|corporation|co|plc|ag|sa|nv|gmbh)\b)/i;

/** The names in a pasted list, one per line or separated by commas or semicolons, each once. */
export function namesIn(text: string): string[] {
  return [...new Set(text.split(SEPARATOR).map((name) => name.trim()))].filter(Boolean);
}

/**
 * Chooses what to follow, for the person or for their team: a list to paste (names, tickers and trial numbers), and what the workspace's records are
 * about most. A name nothing matches shows the closest that exist, each with its own Follow button.
 */
@Component({
  selector: 'app-follow-setup',
  imports: [FollowButtonComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <h2>Choose what to follow</h2>
    @if (follows.canChangeTeam()) {
      <div class="segmented" role="group" aria-label="Whose list">
        @for (list of [false, true]; track list) {
          <button
            type="button"
            class="segment"
            [class.segment-active]="team() === list"
            [attr.aria-pressed]="team() === list"
            [attr.data-testid]="list ? 'follow-for-team' : 'follow-for-me'"
            (click)="team.set(list)"
          >
            {{ list ? 'For the team' : 'For me' }}
          </button>
        }
      </div>
    }
    <p data-testid="follow-whose">
      Today and New show what happens to it: new studies, results, approvals and changed dates.
      @if (team()) {
        Everyone in {{ follows.team() }} gets it, and any Member can change the team’s list.
      } @else {
        Only you see what you follow.
      }
    </p>
    <form (submit)="follow($event)">
      <label for="follow-names" class="label">Companies, drugs, conditions or trial numbers</label>
      <textarea
        id="follow-names"
        class="textarea"
        rows="3"
        placeholder="Moderna, semaglutide, NCT01234567"
        aria-describedby="follow-names-hint follow-names-error"
        data-testid="follow-names"
        [value]="text()"
        (input)="text.set($any($event.target).value)"
      ></textarea>
      <p id="follow-names-hint" class="hint">Paste a list, one per line or with commas between.</p>
      <p id="follow-names-error" class="field-error" role="alert">{{ problem() }}</p>
      <div class="buttons">
        <button
          type="submit"
          class="btn btn-primary btn-sm"
          data-testid="follow-names-submit"
          [disabled]="!names().length || !!problem() || busy()"
        >
          {{ busy() ? 'Following…' : 'Follow' }}
        </button>
        @if (follows.follows().length) {
          <button
            type="button"
            class="btn btn-secondary btn-sm"
            data-testid="follow-setup-done"
            (click)="done.emit()"
          >
            Done
          </button>
        }
      </div>
    </form>
    <div role="status" data-testid="follow-result">
      @if (result(); as r) {
        @if (r.followed.length) {
          <p>
            {{ r.followed[0].team ? 'The team follows' : 'Following' }} {{ labels(r.followed) }}.
          </p>
        }
        @if (r.unmatched.length) {
          <p>No record has exactly {{ r.unmatched.length === 1 ? 'this name' : 'these names' }}:</p>
          <ul class="unmatched">
            @for (u of r.unmatched; track u.name) {
              <li>
                <strong>{{ u.name }}</strong>
                @for (s of u.suggestions; track s.kind + s.targetId) {
                  <span class="choice"
                    >{{ s.label }}
                    <app-follow-button
                      compact
                      [kind]="s.kind"
                      [targetId]="s.targetId"
                      [label]="s.label"
                      [team]="team()"
                  /></span>
                } @empty {
                  <span>No similar name either.</span>
                }
              </li>
            }
          </ul>
        }
      }
    </div>
    @for (group of groups(); track group.title) {
      <h3>{{ group.title }}</h3>
      <ul class="choices">
        @for (t of group.targets; track t.targetId) {
          <li class="choice">
            {{ t.label }}
            <app-follow-button
              compact
              [kind]="t.kind"
              [targetId]="t.targetId"
              [label]="t.label"
              [team]="team()"
            />
          </li>
        }
      </ul>
    }
  `,
  styles: `
    :host {
      display: block;
    }
    h2 {
      font: 500 20px/1.2 var(--font-display);
      letter-spacing: -0.02em;
      color: var(--color-fg);
      margin-bottom: 8px;
    }
    h3 {
      margin: 18px 0 8px;
      font: 500 13px/1.5 var(--font-sans);
      color: var(--color-fg);
    }
    :host > p,
    [role='status'] p,
    li {
      font-size: 13px;
      line-height: 1.6;
      color: var(--color-fg-2);
    }
    .segmented {
      margin-bottom: 12px;
    }
    form {
      max-width: 640px;
      margin: 16px 0;
    }
    .buttons,
    .choices,
    .unmatched li {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      gap: 8px;
    }
    .buttons {
      margin-top: 10px;
    }
    .unmatched li {
      padding: 6px 0;
    }
    .choice {
      display: inline-flex;
      align-items: center;
      gap: 8px;
      padding: 4px 4px 4px 12px;
      border: 1px solid var(--color-line);
      border-radius: 18px;
      color: var(--color-fg);
      overflow-wrap: anywhere;
    }
  `,
})
export class FollowSetupComponent {
  readonly slug = input.required<string>();
  /** Starts with the team's list. */
  readonly forTeam = input(false);
  /** The person has chosen enough. */
  readonly done = output<void>();

  protected readonly follows = inject(FollowService);
  private readonly explore = inject(ExploreApi);
  private readonly markets = inject(MarketsApi);

  /** Whether the choices go on the team's list. */
  readonly team = linkedSignal(() => this.forTeam() && this.follows.canChangeTeam());
  readonly text = signal('');
  readonly busy = signal(false);
  readonly result = signal<FollowNamesResult | null>(null);
  readonly names = computed(() => namesIn(this.text()));
  readonly problem = computed(() => {
    const names = this.names();
    if (names.length > MAX_NAMES)
      return `That is ${names.length} names. Follow at most ${MAX_NAMES} at a time.`;
    return names.some((n) => n.length > MAX_NAME_LENGTH)
      ? 'One of the names is very long. Put each name on its own line.'
      : null;
  });

  private readonly request = keyedRequest(() => ({ key: this.slug() }));
  private readonly companies = keyedLoad(this.request, ({ key }) =>
    this.markets.companies(key).pipe(
      map((companies) =>
        [...companies]
          .sort((a, b) => b.developmentCount - a.developmentCount)
          .slice(0, PER_GROUP)
          .map((c): FollowTarget => ({ kind: 'company', targetId: c.symbol, label: c.name }))
      )
    )
  );
  private readonly conditions = this.subjects('Condition');
  private readonly treatments = this.subjects('Intervention');
  /** Only the groups that have something: the list works without them. */
  readonly groups = computed(() =>
    [
      { title: 'Companies with the most records', targets: this.companies().value ?? [] },
      { title: 'Conditions studied most this year', targets: this.conditions().value ?? [] },
      { title: 'Treatments studied most this year', targets: this.treatments().value ?? [] },
    ].filter((g) => g.targets.length)
  );

  labels(targets: FollowTarget[]): string {
    return targets.map((t) => t.label).join(', ');
  }

  follow(event: Event): void {
    event.preventDefault();
    if (!this.names().length || this.problem() || this.busy()) return;
    this.busy.set(true);
    this.follows.followNames(this.names(), this.team()).subscribe((result) => {
      this.busy.set(false);
      if (!result) return;
      this.result.set(result);
      this.text.set('');
    });
  }

  private subjects(kind: SubjectKind) {
    return keyedLoad(this.request, ({ key }) =>
      this.explore
        .subjects(key, { ...NO_FILTERS, since: '1y' }, { kind, limit: PER_GROUP })
        .pipe(
          map((r) =>
            r.items.map((s): FollowTarget => ({ kind: 'subject', targetId: s.id, label: s.label }))
          )
        )
    );
  }
}
