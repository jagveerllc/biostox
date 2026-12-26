/** A development can occur in multiple groups. Only the separately grouped summary is additive. */
export interface MetricSample {
  key: string;
  activity: number;
  companies: number;
  linked: number;
  awards: number;
  nihAwards: number;
  nsfAwards: number;
  nihReported: number;
  nsfReported: number;
  nihUsd?: number | null;
  nsfUsd?: number | null;
  recent: number;
  prior: number;
}

export interface MetricFrame {
  from: string;
  through: string;
  summary: MetricSample;
  values: MetricSample[];
}

export interface MetricSeries {
  full: MetricFrame | null;
  periods: MetricFrame[];
  truncated: boolean;
}
