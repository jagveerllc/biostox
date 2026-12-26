import { formatDate, formatNumber } from '@jagveerllc/platform/i18n';

const CENTS = { minimumFractionDigits: 2, maximumFractionDigits: 2 };

/** A price with its currency symbol when the currency is a known ISO 4217 code, else a bare number. */
export function formatPrice(value: number, currency: string | null): string {
  return formatNumber(value, {
    ...(currency && /^[A-Z]{3}$/.test(currency)
      ? { style: 'currency', currency, currencyDisplay: 'narrowSymbol' }
      : {}),
    ...CENTS,
  });
}

/** A signed amount, such as +1.25 or -0.40. */
export function formatChange(value: number): string {
  return formatNumber(value, { signDisplay: 'exceptZero', ...CENTS });
}

/** A signed percentage, such as +0.55%. */
export function formatPercent(value: number): string {
  return formatNumber(value / 100, { style: 'percent', signDisplay: 'exceptZero', ...CENTS });
}

/** When a quote was current, in the viewer's time zone: "Nov 25, 6:55 AM EST". */
export function formatAsOf(value: string): string {
  return (
    formatDate(value, {
      month: 'short',
      day: 'numeric',
      hour: 'numeric',
      minute: '2-digit',
      timeZoneName: 'short',
    }) || value
  );
}
