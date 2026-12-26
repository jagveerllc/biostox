import { RegulatoryCalendarComponent } from './regulatory-calendar.component';
import { ChangeDetectionStrategy, Component, computed, input, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { kindLabel } from '../development/development-text';
import { type CompanyFacts, METRICS, displayAmount, displayPeriod } from './company-facts.api';
import { RegionNumberPipe } from '@jagveerllc/platform/i18n';

@Component({
  selector: 'app-company-facts',
  imports: [RegionNumberPipe, RouterLink, RegulatoryCalendarComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './company-facts.component.html',
  styleUrl: './company-facts.component.css',
})
export class CompanyFactsComponent {
  readonly slug = input.required<string>();
  readonly data = input.required<CompanyFacts>();
  readonly eventKind = signal('');
  readonly kinds = computed(() => [...new Set(this.data().events.map((e) => e.kind))]);
  readonly events = computed(() =>
    this.data().events.filter((e) => !this.eventKind() || e.kind === this.eventKind())
  );
  readonly groups = computed(() =>
    Object.entries(METRICS)
      .map(([metric, label]) => {
        const rows = this.data().facts.filter((f) => f.metric === metric);
        return { label, rows, latest: rows[0] };
      })
      .filter((g) => g.rows.length)
  );
  readonly amount = displayAmount;
  readonly period = displayPeriod;
  readonly kindLabel = kindLabel;
}
