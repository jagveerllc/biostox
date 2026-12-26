import { inject } from '@angular/core';
import {
  type ActivatedRouteSnapshot,
  type CanActivateFn,
  type CanDeactivateFn,
  Router,
} from '@angular/router';
import { WorkspaceService } from '@/core/workspaces/workspace.service';
import { exploreQueryParams, readExploreUrl } from './explore-url';

/** `/explore?…`, a link that names no workspace: opens it in the one the person used last. */
export const exploreEntryGuard: CanActivateFn = async (route) => {
  const workspaces = inject(WorkspaceService);
  const router = inject(Router);
  await workspaces.ensureLoaded();
  const slug = workspaces.current()?.slug ?? workspaces.homeSlug();
  return workspaces.status() !== 'ready' || !slug || exploreIn(router, route, slug);
};

/**
 * A new account waits on this address until it is set up. `WorkspaceHomePage` then opens the workspace, and this goes on
 * to what the link shows. Any other navigation goes where the person wanted to go.
 */
export const resumeExplore: CanDeactivateFn<unknown> = (_, route) => {
  const router = inject(Router);
  const workspaces = inject(WorkspaceService);
  const slug = workspaces.homeSlug();
  const navigation = router.currentNavigation();
  if (!navigation?.extras.replaceUrl || workspaces.status() !== 'ready' || !slug) return true;
  // The address asked for, before the workspace's own redirect to its first page.
  return (
    router.serializeUrl(navigation.extractedUrl) !==
      router.serializeUrl(router.createUrlTree(['/w', slug])) || exploreIn(router, route, slug)
  );
};

function exploreIn(router: Router, route: ActivatedRouteSnapshot, slug: string) {
  return router.createUrlTree(['/w', slug, 'explore'], {
    queryParams: exploreQueryParams(readExploreUrl(route.queryParamMap)),
    fragment: route.fragment ?? undefined,
  });
}
