import { Component } from '@angular/core';
import { ConnectPage } from '@jagveerllc/platform/shell';

@Component({
  selector: 'app-connect-assistant-page',
  imports: [ConnectPage],
  template: `
    <app-connect-page
      subtitle="Explore biotech research and follow developments from your own assistant."
      access="Your assistant can read public research, your follows, updates and accessible views in the chosen workspace. Licensed prices stay in the app."
      permissions="You can allow changes to your follows and review history. A separate permission lets you save views. Personal views are private. Team views are shared with the workspace."
      example="Find recent trial updates for cystic fibrosis and link to the sources."
    />
  `,
})
export class ConnectAssistantPage {}
