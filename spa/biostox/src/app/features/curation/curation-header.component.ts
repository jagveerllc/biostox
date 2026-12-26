import { Component, input } from '@angular/core';
import { RouterLink, RouterLinkActive } from '@angular/router';

/** The top of the curators' pages: what this one is for, and the way to the other. */
@Component({
  selector: 'app-curation-header',
  imports: [RouterLink, RouterLinkActive],
  template: `
    <div class="page-header">
      <div>
        <h1 class="page-title">Curation</h1>
        <p class="page-subtitle">{{ subtitle() }}</p>
      </div>
      <nav class="segmented" aria-label="Curation">
        <a
          class="segment"
          routerLink="/curation"
          routerLinkActive="segment-active"
          ariaCurrentWhenActive="page"
          [routerLinkActiveOptions]="{ exact: true }"
          >Tools</a
        >
        <a
          class="segment"
          routerLink="/curation/names"
          routerLinkActive="segment-active"
          ariaCurrentWhenActive="page"
          >Names</a
        >
      </nav>
    </div>
  `,
})
export class CurationHeaderComponent {
  readonly subtitle = input.required<string>();
}
