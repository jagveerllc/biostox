import type { Routes } from '@angular/router';
import { authGuard } from '@jagveerllc/platform/auth';
import { settingsPages, workspaceSettingsPages } from '@jagveerllc/platform/settings';
import {
  type RoutePolicy,
  WorkspaceHomePage,
  WorkspaceShell,
  notFoundRoute,
  signInRoutes,
  workspaceGuard,
  workspaceHomeGuard,
} from '@jagveerllc/platform/shell';
import { curatorGuard } from '@/core/catalogs/curator.guard';
import { exploreEntryGuard, resumeExplore } from '@/features/explore/explore-entry';
import { MainLayout } from '@/layouts/main-layout';

/** The pages an instance may open first, and those that belong to a feature it may turn off. */
export const pages: RoutePolicy = {
  workspace: true,
  destinations: ['today', 'explore', 'calendar', 'programs', 'catalogs', 'new', 'views'],
  features: { 'settings/api-keys': 'apiKeys' },
};

export const routes: Routes = [
  ...signInRoutes('Explore what the biotechnology industry is studying, funding and announcing.'),
  {
    path: '',
    component: MainLayout,
    canActivateChild: [authGuard],
    children: [
      {
        path: '',
        pathMatch: 'full',
        component: WorkspaceHomePage,
        canActivate: [workspaceHomeGuard],
      },
      {
        path: 'explore',
        title: 'Explore',
        component: WorkspaceHomePage,
        canActivate: [exploreEntryGuard],
        canDeactivate: [resumeExplore],
      },
      settingsPages([
        {
          path: 'settings/api-keys',
          title: 'API keys',
          loadComponent: () => import('./api-keys.page').then((m) => m.BiostoxApiKeysPage),
        },
        {
          path: 'connect',
          title: 'Connect an assistant',
          loadComponent: () =>
            import('@/features/connect/connect-assistant.page').then((m) => m.ConnectAssistantPage),
        },
      ]),
      {
        // Curators review suggested tools and hidden entries, for the whole instance.
        path: 'curation',
        title: 'Curation',
        canActivate: [curatorGuard],
        loadComponent: () =>
          import('@/features/curation/curation.page').then((m) => m.CurationPageComponent),
      },
      {
        // And matches between names of drugs or conditions.
        path: 'curation/names',
        title: 'Curation',
        canActivate: [curatorGuard],
        loadComponent: () =>
          import('@/features/curation/names.page').then((m) => m.CurationNamesPageComponent),
      },
      {
        path: 'w/:slug',
        component: WorkspaceShell,
        canActivate: [workspaceGuard],
        children: [
          { path: '', pathMatch: 'full', redirectTo: 'today' },
          {
            path: 'explore',
            title: 'Explore',
            loadComponent: () =>
              import('@/features/explore/explore.page').then((m) => m.ExplorePage),
          },
          {
            path: 'today',
            title: 'Today',
            loadComponent: () => import('@/features/today/today.page').then((m) => m.TodayPage),
          },
          {
            path: 'programs',
            title: 'Programs',
            loadComponent: () =>
              import('@/features/programs/programs.page').then((m) => m.ProgramsPage),
          },
          {
            path: 'programs/:programId',
            title: 'Program',
            loadComponent: () =>
              import('@/features/programs/programs.page').then((m) => m.ProgramsPage),
          },
          {
            // A development's own page: Explore's aside as a page.
            path: 'd/:id',
            title: 'Development',
            loadComponent: () =>
              import('@/features/explore/development/development.page').then(
                (m) => m.DevelopmentPage
              ),
          },
          {
            // A company's own page: its listing, records by kind, studies by stage and recent changes.
            path: 'c/:symbol',
            title: 'Company',
            loadComponent: () =>
              import('@/features/explore/markets/company.page').then((m) => m.CompanyPage),
          },
          {
            // The page of a drug, condition, organization or other subject: its names, records and studies by phase.
            path: 's/:id',
            title: 'Subject',
            loadComponent: () =>
              import('@/features/explore/subject/subject.page').then((m) => m.SubjectPage),
          },
          {
            // Two to four trials side by side: `?records=a,b`.
            path: 'compare',
            title: 'Compare trials',
            loadComponent: () =>
              import('@/features/explore/compare/compare.page').then((m) => m.ComparePage),
          },
          {
            // Who is funded for a topic: Explore's own filters, such as `?q=lupus`.
            path: 'funding',
            title: 'Funding',
            loadComponent: () =>
              import('@/features/explore/funding/funding.page').then((m) => m.FundingPage),
          },
          {
            // The trials that recruit near a city: `?q=lupus&place=42.3601,-71.0589&within=50`.
            path: 'nearby',
            title: 'Trials recruiting near a place',
            loadComponent: () =>
              import('@/features/explore/nearby/nearby.page').then((m) => m.NearbyPage),
          },
          {
            // What changed for a topic in a quarter: `?q=lupus&since=2026q3`, or the running one.
            path: 'quarter',
            title: 'Quarter in review',
            loadComponent: () =>
              import('@/features/explore/quarter/quarter.page').then((m) => m.QuarterPage),
          },
          {
            path: 'calendar',
            title: 'Calendar',
            loadComponent: () =>
              import('@/features/explore/markets/calendar.page').then((m) => m.CalendarPage),
          },
          {
            path: 'new',
            title: 'New',
            loadComponent: () => import('@/features/follows/new.page').then((m) => m.NewPage),
          },
          {
            path: 'notes',
            title: 'Notes',
            loadComponent: () => import('@/features/notes/notes.page').then((m) => m.NotesPage),
          },
          workspaceSettingsPages([
            {
              path: 'settings/briefings',
              title: 'Briefings',
              data: { needs: 'Admin' },
              loadComponent: () =>
                import('@/features/settings/briefings.page').then((m) => m.BriefingsPage),
            },
            {
              path: 'settings/export',
              title: 'Export',
              data: { needs: 'Admin' },
              loadComponent: () =>
                import('@/features/settings/export.page').then((m) => m.ExportPage),
            },
          ]),
          {
            path: 'views',
            title: 'Saved views',
            loadComponent: () =>
              import('@/features/follows/views.page').then((m) => m.SavedViewsPage),
          },
          {
            path: 'catalogs',
            title: 'Catalogs',
            loadComponent: () =>
              import('@/features/catalogs/catalogs.page').then((m) => m.CatalogsPageComponent),
          },
        ],
      },
      notFoundRoute(),
    ],
  },
];
