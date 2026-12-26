import { Component, computed, inject } from '@angular/core';
import { CommandPalette, PaletteButton } from '@jagveerllc/platform/palette';
import { AppShell, type NavItem, type UserMenuItem } from '@jagveerllc/platform/shell';
import { CurationService } from '@/core/catalogs/curation.service';
import { FollowService } from '@/core/follows/follow.service';
import { WorkspaceService } from '@/core/workspaces/workspace.service';
import { Search } from './search';

const CURATION: UserMenuItem = {
  label: 'Curation',
  link: '/curation',
  icon: 'M9 12.75 11.25 15 15 9.75M21 12a9 9 0 1 1-18 0 9 9 0 0 1 18 0Z',
  testId: 'user-menu-curation',
};

const VIEWS: Omit<UserMenuItem, 'link'> = {
  label: 'Saved views',
  icon: 'M17.593 3.322c1.1.128 1.907 1.077 1.907 2.185V21L12 17.25 4.5 21V5.507c0-1.108.806-2.057 1.907-2.185a48.507 48.507 0 0 1 11.186 0Z',
  testId: 'user-menu-views',
};

const NOTES: Omit<UserMenuItem, 'link'> = {
  label: 'Notes',
  icon: 'm16.862 4.487 1.687-1.688a1.875 1.875 0 1 1 2.652 2.652L10.582 16.07a4.5 4.5 0 0 1-1.897 1.13L6 18l.8-2.685a4.5 4.5 0 0 1 1.13-1.897l8.932-8.931Zm0 0L19.5 7.125M18 14v4.75A2.25 2.25 0 0 1 15.75 21H5.25A2.25 2.25 0 0 1 3 18.75V8.25A2.25 2.25 0 0 1 5.25 6H10',
  testId: 'user-menu-notes',
};

/** The frame with Biostox's pages. */
@Component({
  selector: 'app-main-layout',
  imports: [AppShell, CommandPalette, PaletteButton],
  template: `
    <app-shell [nav]="nav()" [userMenu]="userMenu()">
      <app-palette-button appbarTools />
    </app-shell>
    <app-command-palette [nav]="nav()" [source]="search" />
  `,
})
export class MainLayout {
  private readonly workspaces = inject(WorkspaceService);
  private readonly follows = inject(FollowService);
  private readonly curation = inject(CurationService);
  protected readonly search = inject(Search);

  protected readonly nav = computed<NavItem[]>(() => {
    const slug = this.workspaces.current()?.slug;
    if (!slug) return [];
    const page = (label: string, path: string): NavItem => ({ label, link: ['/w', slug, path] });
    return [
      { ...page('Today', 'today'), badge: this.follows.newCount(), testId: 'nav-today' },
      page('Explore', 'explore'),
      page('Calendar', 'calendar'),
      page('Programs', 'programs'),
      page('Catalogs', 'catalogs'),
    ];
  });
  protected readonly userMenu = computed<UserMenuItem[]>(() => {
    const slug = this.workspaces.current()?.slug;
    return [
      ...(slug
        ? [
            { ...VIEWS, link: ['/w', slug, 'views'] },
            { ...NOTES, link: ['/w', slug, 'notes'] },
          ]
        : []),
      ...(this.curation.isCurator() ? [CURATION] : []),
    ];
  });

  constructor() {
    void this.curation.ensureLoaded();
    this.follows.watchNewCount();
  }
}
