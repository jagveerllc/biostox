/** Consistent domain identity across the layer rail and every atlas lens. */
const DOMAIN_COLORS: Readonly<Record<string, string>> = {
  biopharma: '#55dbc1',
  diagnostics: '#5ab7fa',
  synbio: '#b69bfa',
  industrial: '#f0b669',
  food: '#e590ba',
  agriculture: '#a4d277',
  environment: '#6ccfcf',
  tools: '#8ca5ef',
};

export function atlasDomainColor(domain: string): string {
  return DOMAIN_COLORS[domain] ?? '#7c889b';
}
