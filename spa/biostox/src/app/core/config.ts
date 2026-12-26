import { platformConfigToken } from '@jagveerllc/platform/config';
import type { AiModel } from '@jagveerllc/platform/shell';

/** What only Biostox adds to `GET /api/config`. */
export interface Settings {
  /** The models Ask may use, the default first. None: AI is off on this server. */
  ai: { models: readonly AiModel[] };
  /** A market data provider is configured, so the Markets lens shows cached prices. */
  marketData: boolean;
}

export const APP_CONFIG = platformConfigToken<Settings>();
