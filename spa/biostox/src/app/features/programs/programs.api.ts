import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { inlineErrors } from '@jagveerllc/platform/http';
import type { OrganizationIdentity } from '@/core/intelligence/explore.types';
import type { PipelineStudy } from '../explore/markets/markets.api';

export interface ProgramSummary {
  id: string;
  name: string;
  aliases: string[];
  category: string;
  applications: string[];
  organizations: string[];
  evidenceCount: number;
}

export interface ProgramEvidence {
  role: string;
  application: string;
  date: string | null;
  title: string;
  publisher: string;
  url: string;
  developmentId: string | null;
  parties: { name: string; role: string; identity: OrganizationIdentity | null }[];
  study: PipelineStudy | null;
  openAlexId?: string | null;
}

export interface ProgramDetail {
  program: ProgramSummary;
  timeline: ProgramEvidence[];
  reviewedOn: string;
  references: { label: string; url: string }[];
}

@Injectable({ providedIn: 'root' })
export class ProgramsApi {
  private readonly http = inject(HttpClient);
  private readonly options = inlineErrors();

  private path(slug: string): string {
    return `/api/workspaces/${encodeURIComponent(slug)}/programs`;
  }

  list(slug: string) {
    return this.http.get<ProgramSummary[]>(this.path(slug), this.options);
  }

  detail(slug: string, id: string) {
    return this.http.get<ProgramDetail>(
      `${this.path(slug)}/${encodeURIComponent(id)}`,
      this.options
    );
  }
}
