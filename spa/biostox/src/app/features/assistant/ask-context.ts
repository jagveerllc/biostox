import type { AssistantContext } from '@/core/assistant/assistant.types';
import { filterBody } from '@/core/intelligence/explore.api';
import type { ExploreFilters } from '@/core/intelligence/explore.types';

/** What Ask is told about Explore: the filters that are set, and the open development. Null when there is neither. */
export function exploreAskContext(
  filters: ExploreFilters | null,
  itemId: string | null
): AssistantContext | null {
  if (!filters && !itemId) return null;
  return { ...(filters ? { filters: filterBody(filters) } : {}), ...(itemId ? { itemId } : {}) };
}
