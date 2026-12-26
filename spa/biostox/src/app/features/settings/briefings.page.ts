import { Component, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { ChannelCard, type ChannelEvent } from '@jagveerllc/platform/channels';
import { WorkspaceService } from '@/core/workspaces/workspace.service';

/**
 * Briefings (`/w/:slug/settings/briefings`): where what is new for the workspace is posted, and when. For Owners and
 * Admins; New says when the next one goes out.
 */
@Component({
  selector: 'app-briefings-page',
  imports: [ChannelCard, RouterLink],
  template: `
    <div class="page">
      <div class="page-header">
        <div>
          <h1 class="page-title">Briefings</h1>
          <p class="page-subtitle">What is new for the workspace, posted where you talk.</p>
        </div>
        <a [routerLink]="['/w', workspace()?.slug, 'new']" class="btn btn-secondary">Open New</a>
      </div>
      @for (owner of [workspace()!]; track owner.id) {
        <app-channel-card
          heading="Post to a chat"
          [path]="'/api/workspaces/' + owner.slug + '/channel'"
          [events]="events"
        >
          A briefing lists what is new in
          {{ owner.kind === 'Team' ? 'the list your team follows together' : 'what you follow' }},
          with a link to each record. When nothing is new, nothing is posted. New shows when the
          next one goes out.
        </app-channel-card>
      }
    </div>
  `,
})
export class BriefingsPage {
  protected readonly workspace = inject(WorkspaceService).current;
  protected readonly events: readonly ChannelEvent[] = [
    {
      id: 'briefing.weekdays',
      label: 'Every weekday',
      hint: 'What is new since the weekday before.',
    },
    {
      id: 'briefing.mondays',
      label: 'Every Monday',
      hint: 'What was new in the last week, and what is due in the next two.',
    },
  ];
}
