import { Component, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import type { ExploreDevelopment } from '@/core/intelligence/explore.types';

@Component({
  selector: 'app-program-link',
  imports: [RouterLink],
  template: `
    <a class="program" [routerLink]="['/w', slug(), 'programs', program().id]">
      <span>Program · {{ program().name }} →</span>
      <small>{{ program().role }} · {{ program().application }}</small>
    </a>
  `,
  styles: `
    a {
      display: grid;
      gap: 4px;
      margin-bottom: 16px;
      border-left: 2px solid var(--accent-fg);
      padding: 8px 12px;
      color: var(--accent-fg);
      font-size: 14px;
      background: var(--color-surface);
    }
    small {
      color: var(--color-fg-2);
    }
    a:hover span {
      text-decoration: underline;
    }
  `,
})
export class ProgramLinkComponent {
  readonly program = input.required<NonNullable<ExploreDevelopment['programs']>[number]>();
  readonly slug = input.required<string>();
}
