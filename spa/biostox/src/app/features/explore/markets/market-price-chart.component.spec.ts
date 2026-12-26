import { TestBed } from '@angular/core/testing';
import type { MarketBar } from './markets.api';
import { MarketPriceChartComponent } from './market-price-chart.component';

const history: MarketBar[] = [
  { date: '2026-05-04', close: 100 },
  { date: '2026-08-03', close: 90 },
  { date: '2026-10-05', close: 110 },
  { date: '2026-11-02', close: 120 },
  { date: '2026-11-03', close: 125 },
];
function render(points = history) {
  const fixture = TestBed.createComponent(MarketPriceChartComponent);
  fixture.componentRef.setInput('symbol', 'TEST');
  fixture.componentRef.setInput('history', points);
  fixture.detectChanges();
  return {
    fixture,
    component: fixture.componentInstance,
    element: fixture.nativeElement as HTMLElement,
  };
}

describe('Market price charts', () => {
  it('plots observed closes and computes change over the displayed calendar period', () => {
    const { fixture, component, element } = render();
    expect(component.chart()?.change).toBe(25);
    expect(component.chart()?.plotted.map((p) => p.close)).toEqual(history.map((p) => p.close));
    expect(element.querySelector('svg')?.getAttribute('aria-label')).toContain(
      '$100.00 to $125.00'
    );
    fixture.componentRef.setInput('period', 1);
    fixture.detectChanges();
    expect(component.points().map((p) => p.date)).toEqual([
      '2026-10-05',
      '2026-11-02',
      '2026-11-03',
    ]);
    expect(component.chart()?.change).toBeCloseTo(13.63636);
    expect(component.chart()?.plotted.at(-1)?.x).toBe(272);
  });

  it('keeps a flat series finite and shows losses with the correct sign', () => {
    const { fixture, component, element } = render(history.map((p) => ({ ...p, close: 25 })));
    expect(component.chart()?.change).toBe(0);
    expect(component.chart()?.plotted.every((p) => Number.isFinite(p.y))).toBe(true);
    expect(new Set(component.chart()?.plotted.map((p) => p.y)).size).toBe(1);
    fixture.componentRef.setInput('history', [
      { date: '2026-11-02', close: 100 },
      { date: '2026-11-03', close: 90 },
    ]);
    fixture.detectChanges();
    expect(element.querySelector('.price-chart.falling')).not.toBeNull();
    expect(element.textContent).toContain('-10.00%');
  });

  it('rejects malformed prices and dates, orders observations and removes duplicate dates', () => {
    const { component } = render([
      history[4],
      history[0],
      history[4],
      { date: 'unknown', close: 50 },
      { date: '2026-10-01', close: Number.NaN },
      { date: '2026-10-02', close: -1 },
      { date: '2026-10-03', close: Infinity },
    ]);
    expect(component.points()).toEqual([history[0], history[4]]);
    expect(component.chart()?.line).not.toMatch(/NaN|Infinity/);
  });

  it('does not invent a trend when there are fewer than two observed closes', () => {
    const { fixture, component, element } = render([]);
    expect(component.chart()).toBeNull();
    expect(element.querySelector('svg')).toBeNull();
    fixture.componentRef.setInput('history', [history[4]]);
    fixture.detectChanges();
    expect(component.chart()).toBeNull();
    expect(element.textContent).toContain('Price history unavailable');
  });

  it('inspects actual observations by keyboard and pointer, and clears inspection on range change', () => {
    const { fixture, component, element } = render();
    const keyboard = new KeyboardEvent('keydown', { key: 'ArrowLeft', cancelable: true });
    component.move(-1, keyboard);
    fixture.detectChanges();
    expect(keyboard.defaultPrevented).toBe(true);
    expect(component.activePoint()?.date).toBe('2026-11-03');
    component.move(-1, keyboard);
    expect(component.activePoint()?.close).toBe(120);
    const svg = element.querySelector('svg')!;
    vi.spyOn(svg, 'getBoundingClientRect').mockReturnValue({ left: 10, width: 320 } as DOMRect);
    svg.dispatchEvent(new MouseEvent('pointermove', { clientX: 14 }));
    fixture.detectChanges();
    expect(component.activePoint()?.date).toBe('2026-05-04');
    expect(element.querySelector('.chart-caption')?.textContent).toContain('$100.00');
    fixture.componentRef.setInput('period', 1);
    fixture.detectChanges();
    expect(component.activePoint()).toBeNull();
  });
});
