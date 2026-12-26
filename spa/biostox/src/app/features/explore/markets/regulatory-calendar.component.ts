import { ChangeDetectionStrategy, Component, computed, input, signal } from '@angular/core';
import { type RegulatoryCalendar, shortDetail } from './company-facts.api';
import { RegionNumberPipe } from '@jagveerllc/platform/i18n';

@Component({
  selector: 'app-regulatory-calendar',
  imports: [RegionNumberPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './regulatory-calendar.component.html',
  styleUrl: './regulatory-calendar.component.css',
})
export class RegulatoryCalendarComponent {
  readonly calendar = input.required<RegulatoryCalendar>();
  readonly today = new Date().toISOString().slice(0, 10);
  readonly range = signal<'upcoming' | 'past'>('upcoming');
  readonly kind = signal('');
  readonly query = signal('');
  readonly short = shortDetail;
  readonly kinds = computed(() => [...new Set(this.calendar().items.map((r) => r.kind))].sort());
  readonly matches = computed(() => {
    const text = this.query().toLowerCase().trim();
    const upcoming = this.range() === 'upcoming';
    const rows = this.calendar().items.filter(
      (event) =>
        event.date >= this.today === upcoming &&
        (!this.kind() || event.kind === this.kind()) &&
        (!text ||
          [event.application, event.detail, event.name, event.applicant].some((v) =>
            v.toLowerCase().includes(text)
          ))
    );
    return upcoming ? rows : rows.reverse();
  });
}
