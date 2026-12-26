export interface AtlasDomain {
  id: string;
  label: string;
}

/** Stable navigation vocabulary for the eight biotech domains. */
export const ATLAS_DOMAINS: readonly AtlasDomain[] = [
  { id: 'biopharma', label: 'Biopharma' },
  { id: 'diagnostics', label: 'Diagnostics' },
  { id: 'synbio', label: 'Synthetic biology' },
  { id: 'industrial', label: 'Industrial biotech' },
  { id: 'food', label: 'Food biotechnology' },
  { id: 'agriculture', label: 'Agriculture and animal biotech' },
  { id: 'environment', label: 'Environmental biotech' },
  { id: 'tools', label: 'Tools and infrastructure' },
];
