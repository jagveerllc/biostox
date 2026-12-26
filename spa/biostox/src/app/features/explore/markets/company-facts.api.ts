import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { inlineErrors } from '@jagveerllc/platform/http';
import { formatNumber } from '@jagveerllc/platform/i18n';
import type { DevelopmentKind, RegulatoryEvent } from '@/core/intelligence/explore.types';

export const METRICS = {
  cash: 'Cash and equivalents',
  longTermDebt: 'Long-term debt',
  noncurrentDebt: 'Noncurrent debt',
  research: 'Research and development',
  operatingCashFlow: 'Operating cash flow',
} as const;
export interface ReportedFact {
  metric: keyof typeof METRICS;
  concept: string;
  currency: string;
  value: number;
  start: string | null;
  end: string;
  form: string;
  filed: string;
  sourceUrl: string;
}
export interface CompanyEvent {
  id: string;
  kind: DevelopmentKind;
  title: string;
  date: string;
}
export interface CompanyFacts {
  regulatory: RegulatoryCalendar;
  symbol: string;
  cik: string | null;
  refreshedAt: string | null;
  facts: ReportedFact[];
  events: CompanyEvent[];
}

@Injectable({ providedIn: 'root' })
export class CompanyFactsApi {
  private readonly http = inject(HttpClient);
  get(slug: string, symbol: string) {
    return this.http.get<CompanyFacts>(
      `/api/workspaces/${encodeURIComponent(slug)}/markets/${encodeURIComponent(symbol)}/fundamentals`,
      inlineErrors()
    );
  }
}
export function displayAmount(fact: ReportedFact): string {
  const value = formatNumber(fact.value, { notation: 'compact', maximumFractionDigits: 2 });
  return value + ' ' + fact.currency;
}
export function displayPeriod(fact: ReportedFact): string {
  return fact.start ? fact.start + ' – ' + fact.end : 'As of ' + fact.end;
}

/** One day can end 170 patent uses of one product. */
export function shortDetail(detail: string): string {
  const parts = detail.split(', ');
  return parts.length > 6 ? `${parts.slice(0, 5).join(', ')} and ${parts.length - 5} more` : detail;
}

export interface RegulatoryCalendar {
  orangeDate: string;
  purpleMonth: string;
  since: string;
  orangeSource: string;
  purpleSource: string;
  items: RegulatoryEvent[];
}
