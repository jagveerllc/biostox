import type { Params } from '@angular/router';
import type { ExploreFilters } from '@/core/intelligence/explore.types';
import { topicParams } from '../explore-url';

/** The funding page's address for these filters. No study is an award, so what Explore had narrowed studies to is left out. */
export function fundingParams(filters: ExploreFilters): Params {
  return topicParams({ ...filters, study: [] });
}
