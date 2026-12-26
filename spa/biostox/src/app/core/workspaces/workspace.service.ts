import { Injectable, computed, inject } from '@angular/core';
import { AuthService } from '@jagveerllc/platform/auth';
import { Workspaces } from '@jagveerllc/platform/shell';
import { APP_CONFIG } from '@/core/config';

/** The person's workspaces, and what Biostox asks about the current one. */
@Injectable({ providedIn: 'root' })
export class WorkspaceService extends Workspaces {
  private readonly settings = inject(APP_CONFIG);
  private readonly person = inject(AuthService);

  /** This server runs Ask. A workspace's plan can still lack it. */
  readonly askEnabled =
    this.settings.settings.ai.models.length > 0 &&
    this.settings.customization.features['assistant'] !== false;

  /**
   * A key for what the current workspace may show this person: it changes with the person, the workspace, their role
   * and its plan, so data loaded under one key is never shown under another. Null while no workspace that includes
   * Biostox is open.
   */
  readonly access = computed(() => {
    const w = this.current();
    return w?.entitlements.included
      ? JSON.stringify([this.person.userId(), w.id, w.slug, w.role, w.entitlements])
      : null;
  });
}
