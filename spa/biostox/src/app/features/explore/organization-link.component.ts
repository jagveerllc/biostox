import { Component, computed, input } from '@angular/core';
import type { OrganizationIdentity } from '@/core/intelligence/explore.types';
import { safeUrl } from './development/development-text';

/** The source spelling remains visible beside its verified identity or related issuer. */
@Component({
  selector: 'app-organization-link',
  template: `
    @if (url(); as href) {
      <a
        class="identity"
        [href]="href"
        [title]="identity().locator"
        target="_blank"
        rel="noopener noreferrer"
      >
        @switch (identity().relationship) {
          @case ('subsidiary') {
            Subsidiary of
          }
          @case ('issuer') {
            Linked issuer
          }
          @default {
            Listed as
          }
        }
        {{ identity().name }} · {{ identity().symbol || 'ROR' }}
      </a>
    }
  `,
  styles: `
    a {
      display: inline-block;
      font-size: 12px;
      color: var(--accent-fg);
      text-decoration: underline;
      text-underline-offset: 3px;
      overflow-wrap: anywhere;
    }
  `,
})
export class OrganizationLinkComponent {
  readonly identity = input.required<OrganizationIdentity>();
  readonly url = computed(() => safeUrl(this.identity().sourceUrl));
}
