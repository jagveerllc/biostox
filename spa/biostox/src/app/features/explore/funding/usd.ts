import { formatNumber } from '@jagveerllc/platform/i18n';

/** Dollars as $1.2M. */
export const compactUsd = (value: number): string =>
  formatNumber(value, {
    style: 'currency',
    currency: 'USD',
    notation: 'compact',
    maximumFractionDigits: 1,
  });
