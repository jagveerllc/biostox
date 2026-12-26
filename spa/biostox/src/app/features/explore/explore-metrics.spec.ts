import { vi } from 'vitest';
import { HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import type {
  MetricSample,
  MetricFrame,
  MetricSeries,
} from '@/core/intelligence/explore-metrics.types';
import { ExploreState } from '@/core/intelligence/explore.state';
import { testQueryResult, testTaxonomy } from '@/core/intelligence/explore.testing';
import { TodayTrends } from '../today/today-trends';
import { ExploreMetricsComponent } from './explore-metrics.component';
import { ExploreMetrics, measure } from './explore-metrics';
import { openWorkspace, provideBiostox, testTeam } from '@/core/workspaces/workspace.testing';

const base = '/api/workspaces/acme/explore';
const sample: MetricSample = {
  key: 'heart',
  activity: 3,
  companies: 1,
  linked: 2,
  awards: 2,
  nihAwards: 1,
  nsfAwards: 1,
  nihReported: 1,
  nsfReported: 0,
  nihUsd: 0,
  recent: 1,
  prior: 2,
};

function frame(from: string, through: string, activity: number): MetricFrame {
  const value = { ...sample, activity };
  return { from, through, values: [value], summary: value };
}

function history(): MetricSeries {
  return {
    full: frame('2026-01-01', '2026-01-04', 3),
    periods: [frame('2026-01-01', '2026-01-02', 2), frame('2026-01-03', '2026-01-04', 1)],
    truncated: false,
  };
}

function setup() {
  TestBed.configureTestingModule({
    providers: [ExploreState, ExploreMetrics, provideRouter([]), provideBiostox()],
  });
  const http = TestBed.inject(HttpTestingController);
  return { http };
}

describe('Event-date metrics', () => {
  afterEach(() => {
    vi.useRealTimers();
    TestBed.inject(HttpTestingController).verify();
  });

  it('distinguishes reported zero from unknown dollars and incomparable growth', () => {
    setup();
    expect(measure(sample, 'funding', 'nih', null)).toBe(0);
    expect(measure(sample, 'funding', 'nsf', null)).toBeNull();
    expect(measure(sample, 'funding', 'awards', null)).toBe(2);
    expect(measure(sample, 'companies', 'awards', null)).toBe(1);
    expect(measure(sample, 'growth', 'awards', { prior: 0, recent: 3 })).toBeNull();
    expect(measure(sample, 'growth', 'awards', { prior: 2, recent: 0 })).toBe(-100);
  });

  it('uses the current filters and plays historical buckets locally with comparable windows', () => {
    vi.useFakeTimers();
    const { http } = setup();
    const fixture = TestBed.createComponent(ExploreMetricsComponent);
    const component = fixture.componentInstance;
    const state = TestBed.inject(ExploreState);
    fixture.detectChanges();
    http.expectOne(base + '/taxonomy').flush(testTaxonomy());
    state.toggleDomain('biopharma');
    state.setSince('90d');
    fixture.detectChanges();
    http.expectOne(base + '/query').flush(testQueryResult());
    fixture.detectChanges();
    http.expectNone(base + '/metrics');
    component.select('activity');
    fixture.detectChanges();
    const request = http.expectOne(base + '/metrics');
    expect(request.request.body).toEqual({ lens: 'body', domains: ['biopharma'], since: '90d' });
    request.flush(history());
    fixture.detectChanges();
    expect(component.m.point('heart')?.value).toBe(3);
    component.select('growth');
    expect(component.m.point('heart')?.label).toBe('-50%');
    component.play();
    fixture.detectChanges();
    expect(component.m.point('heart')?.value).toBeNull();
    vi.advanceTimersByTime(1600);
    fixture.detectChanges();
    expect(component.m.point('heart')?.value).toBe(-50);
    expect(component.playing()).toBe(false);
    component.select('funding');
    component.m.funding.set('nsf');
    fixture.detectChanges();
    expect(component.m.point('heart')?.label).toBe('—');
    expect(component.m.point('heart')?.intensity).toBeNull();
    http.expectNone(base + '/metrics');
    state.setSince('30d');
    fixture.detectChanges();
    expect(component.m.point('heart')).toBeNull();
    http.expectOne(base + '/query').flush(testQueryResult());
    fixture.detectChanges();
    http.expectOne(base + '/metrics').flush({ full: null, periods: [], truncated: false });
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('No linked records');
  });

  it('keeps Today domain summaries isolated across workspace and window changes', () => {
    const { http } = setup();
    const fixture = TestBed.createComponent(TodayTrends);
    fixture.componentRef.setInput('since', 'all');
    fixture.componentRef.setInput('slug', 'acme');
    fixture.componentRef.setInput('revision', 0);
    fixture.detectChanges();
    const request = http.expectOne(base + '/metrics');
    expect(request.request.body).toEqual({ lens: 'domains', since: 'all' });
    const data = history();
    for (const row of [data.full!, ...data.periods]) row.values[0].key = 'biopharma';
    request.flush(data);
    fixture.detectChanges();
    const root: HTMLElement = fixture.nativeElement;
    expect(root.textContent).toContain('Biopharma');
    expect(root.textContent).toContain('-50%');
    expect(root.textContent).toContain('1 of 2 awards');
    expect(root.querySelector('a')?.href).toContain('domains=biopharma');
    fixture.componentRef.setInput('since', '1y');
    fixture.detectChanges();
    expect(root.textContent).not.toContain('Biopharma');
    const prior = http.expectOne(base + '/metrics');
    openWorkspace(testTeam({ id: 'another', slug: 'beta' }));
    fixture.detectChanges();
    expect(prior.cancelled).toBe(true);
    expect(root.textContent).not.toContain('Biopharma');
  });
});
