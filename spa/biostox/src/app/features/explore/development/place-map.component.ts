import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import type { DevelopmentPlace } from '@/core/intelligence/explore.types';

/**
 * A development's places on a small flat map (Natural Earth, equirectangular, as the globe uses). The list next to
 * it carries the same places as text, so the map itself is decorative for assistive technology.
 */
@Component({
  selector: 'app-place-map',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="map dark-area" role="img" [attr.aria-label]="label()">
      <img src="/atlas/earth-natural-earth.svg" alt="" width="2048" height="1024" />
      @for (point of points(); track point.key) {
        <span
          class="dot"
          [style.left.%]="point.x"
          [style.top.%]="point.y"
          [title]="point.label"
        ></span>
      }
    </div>
  `,
  styles: `
    .map {
      position: relative;
      aspect-ratio: 2 / 1;
      border: 1px solid var(--color-line);
      border-radius: 6px;
      overflow: hidden;
      background: var(--color-surface);
    }
    img {
      display: block;
      width: 100%;
      height: 100%;
    }
    .dot {
      position: absolute;
      width: 7px;
      height: 7px;
      margin: -3.5px 0 0 -3.5px;
      border-radius: 50%;
      background: var(--accent-fg);
      box-shadow: 0 0 0 2px var(--color-canvas);
    }
  `,
})
export class PlaceMapComponent {
  readonly places = input<readonly DevelopmentPlace[]>([]);
  readonly points = computed(() =>
    this.places()
      .filter(
        (p) =>
          Number.isFinite(p.latitude) &&
          Number.isFinite(p.longitude) &&
          Math.abs(p.latitude) <= 90 &&
          Math.abs(p.longitude) <= 180
      )
      .map((p) => ({
        key: p.key,
        label: p.label,
        x: ((p.longitude + 180) / 360) * 100,
        y: ((90 - p.latitude) / 180) * 100,
      }))
  );
  readonly label = computed(() => {
    const count = this.points().length;
    return `Map of ${count} ${count === 1 ? 'place' : 'places'}`;
  });
}
