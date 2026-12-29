import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { CurationService } from './curation.service';

/** Curation is for catalog curators; everyone else goes home. */
export const curatorGuard: CanActivateFn = async () => {
  const curation = inject(CurationService);
  const router = inject(Router);
  return (await curation.ensureLoaded(true)) || router.parseUrl('/');
};
