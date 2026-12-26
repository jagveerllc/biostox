import {
  ChangeDetectionStrategy,
  Component,
  computed,
  inject,
  input,
  linkedSignal,
} from '@angular/core';
import { ActivatedRoute, type Params, Router, RouterLink } from '@angular/router';
import type { ExploreFilters } from '@/core/intelligence/explore.types';

/**
 * The topic of a page that takes Explore's filters from the address: a search field, the page's own choices as its
 * content, and what else Explore had narrowed it to, with the way out.
 */
@Component({
  selector: 'app-topic-form',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RouterLink],
  template: `
    <form role="search" (submit)="search($event)">
      <label for="topic">{{ label() }}</label>
      <div>
        <input
          id="topic"
          type="search"
          class="input"
          maxlength="200"
          [placeholder]="placeholder()"
          [value]="topic()"
          (input)="topic.set($any($event.target).value)"
        />
        <button type="submit" class="btn btn-secondary">Search</button>
      </div>
    </form>
    <ng-content />
    @if (narrowed()) {
      <p>
        {{
          names().length
            ? 'Only records that name ' + names().join(' and ') + '.'
            : 'Only what you had narrowed Explore to.'
        }}
        <a [routerLink]="[]" [queryParams]="all()">{{ allLabel() }} →</a>
      </p>
    }
  `,
  styles: `
    :host {
      display: block;
    }
    form {
      margin: 22px 0 16px;
    }
    label {
      font-size: 13px;
    }
    form > div {
      display: flex;
      gap: 8px;
      max-width: 460px;
      margin-top: 6px;
    }
    p {
      margin-top: 12px;
      font-size: 12px;
      line-height: 1.7;
      color: var(--color-fg-3);
    }
    a {
      color: var(--accent-fg);
      text-decoration: underline;
    }
  `,
})
export class TopicFormComponent {
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  readonly filters = input.required<ExploreFilters>();
  /** The address with nothing but the words and the time. */
  readonly all = input.required<Params>();
  readonly allLabel = input.required<string>();
  readonly label = input('Topic');
  readonly placeholder = input('Lupus, CRISPR, tissue engineering…');
  /** The names of the filters' subjects, if the page knows them. */
  readonly names = input<string[]>([]);
  readonly narrowed = computed(() => {
    const { domains, structure, place, company, subject, study } = this.filters();
    return !!(domains.length || structure || place || company || subject || study.length);
  });
  readonly topic = linkedSignal(() => this.filters().q);

  search(event: Event): void {
    event.preventDefault();
    void this.router.navigate([], {
      relativeTo: this.route,
      queryParams: { q: this.topic().trim() || null },
      queryParamsHandling: 'merge',
    });
  }
}
