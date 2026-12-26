import { Component, computed, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { changeValue } from '../development/development-text';
import type { PipelineStudy } from './markets.api';
import { phasesLabel } from './pipeline-text';
import { RegionNumberPipe } from '@jagveerllc/platform/i18n';

/**
 * One clinical study in a list (a company's page, Calendar): its title linking to its page, its status, phases, sponsor,
 * enrollment and results, then its interventions and conditions. Content after them (companies, follows) is
 * projected. Every value is source text, shown as text.
 */
@Component({
  selector: 'app-study-row',
  imports: [RegionNumberPipe, RouterLink],
  template: `
    <a [routerLink]="['/w', slug(), 'd', study().id]">{{ study().title }}</a>
    <p>
      <span [class]="'status ' + study().statusGroup">{{ status() }}</span>
      <span>{{ phases() }}</span>
      @if (study().sponsor; as sponsor) {
        <span>{{ sponsor }}</span>
      }
      @if (study().enrollment !== null) {
        <span>{{ study().enrollment | regionNumber }} enrolled</span>
      }
      @if (study().hasResults) {
        <span>Results posted</span>
      }
    </p>
    @if (study().interventions.length || study().conditions.length) {
      <p class="minor">
        {{ study().interventions.join(', ') }}
        @if (study().interventions.length && study().conditions.length) {
          ·
        }
        {{ study().conditions.join(', ') }}
      </p>
    }
    @if (study().whyStopped; as why) {
      <p class="minor">Why it stopped: {{ why }}</p>
    }
    <ng-content />
  `,
  styles: `
    :host {
      display: block;
      flex: 1 1 auto;
      min-width: 0;
    }
    a {
      font-size: 13px;
      line-height: 1.5;
      color: var(--color-fg);
    }
    a:hover {
      color: var(--color-fg);
    }
    p {
      display: flex;
      flex-wrap: wrap;
      gap: 6px 12px;
      margin-top: 4px;
      font-size: 11px;
      color: var(--color-fg-3);
    }
    p.minor {
      display: block;
      font-size: 12px;
      line-height: 1.7;
      color: var(--color-fg-3);
    }
    .status::before {
      content: '';
      display: inline-block;
      width: 8px;
      height: 8px;
      margin-right: 6px;
      border-radius: 2px;
      background: var(--color-fg-4);
    }
    .active::before {
      background: var(--accent-fg);
    }
    .completed::before {
      background: var(--color-data-2);
    }
    .stopped::before {
      background: var(--color-danger-fg);
    }
  `,
})
export class StudyRowComponent {
  readonly study = input.required<PipelineStudy>();
  readonly slug = input.required<string>();

  readonly status = computed(() => {
    const status = this.study().status;
    return status ? changeValue('status', status) : 'Status not given';
  });
  readonly phases = computed(() => phasesLabel(this.study().phases));
}
