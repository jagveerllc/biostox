import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import type { GlobeCluster, GlobeLayer } from './globe.types';
import { RegionNumberPipe } from '@jagveerllc/platform/i18n';

@Component({
  selector: 'app-globe-layers',
  imports: [RegionNumberPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="globe-layers" role="group" aria-label="Map layers">
      @for (mode of layers; track mode.id) {
        <button
          type="button"
          [attr.aria-pressed]="layer() === mode.id"
          [title]="mode.hint"
          (click)="changed.emit(mode.id)"
        >
          {{ mode.title }}
        </button>
      }
    </div>
    @if (layer() === 'clusters') {
      @for (cluster of clusters(); track cluster.ids[0]) {
        <button
          type="button"
          class="globe-cluster"
          [style.left.px]="cluster.x"
          [style.top.px]="cluster.y"
          [attr.aria-label]="'Zoom to ' + cluster.ids.length + ' nearby places'"
          [title]="cluster.ids.length + ' nearby places · zoom in'"
          (click)="opened.emit(cluster)"
        >
          {{ cluster.ids.length | regionNumber }}
        </button>
      }
    }
  `,
  styleUrl: './globe-layers.component.css',
})
export class GlobeLayersComponent {
  readonly layer = input.required<GlobeLayer>();
  readonly clusters = input.required<GlobeCluster[]>();
  readonly changed = output<GlobeLayer>();
  readonly opened = output<GlobeCluster>();
  readonly layers = [
    { id: 'sites', title: 'Places', hint: 'One dot per mapped area' },
    { id: 'clusters', title: 'Clusters', hint: 'Group nearby places at this zoom level' },
    { id: 'density', title: 'Density', hint: 'Brighter areas have more overlapping activity' },
  ] as const;
}
