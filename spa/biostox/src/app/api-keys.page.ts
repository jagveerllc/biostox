import { Component } from '@angular/core';
import { type ApiKeyPermission, ApiKeysPage } from '@jagveerllc/platform/accounts';

/** The person's API keys for one workspace, and the other members' for those who manage it. */
@Component({
  selector: 'app-biostox-api-keys-page',
  imports: [ApiKeysPage],
  template: `
    <app-api-keys-page
      [permissions]="permissions"
      example="/api/workspaces/{slug}/explore/sources"
      feature="agents"
      description="Keys act as you in this workspace. They can read research and optionally manage your follows. Licensed price feeds stay in the app."
    />
  `,
})
export class BiostoxApiKeysPage {
  protected readonly permissions: readonly ApiKeyPermission[] = [
    {
      id: 'read',
      label: 'Read',
      description:
        'Search and read developments, structures, subjects, places, companies, sources and Catalogs, your New list, follows and the saved views.',
    },
    {
      id: 'follow',
      label: 'Follow',
      description: 'Follow and unfollow things for you, so they show in your New list.',
    },
  ];
}
