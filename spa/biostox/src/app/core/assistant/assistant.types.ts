/** Ask's API, as `/api/workspaces/{slug}/assistant/...` answers it. */

export type AssistantRunStatus = 'Running' | 'Succeeded' | 'Failed' | 'Cancelled';

/**
 * A citation: its number as the answer's [n] marks use it, the development or Catalogs entry it names (always one a
 * tool returned in that turn), the record's title, the quote, and whether the quote was found in the record's text.
 */
export interface AssistantCitation {
  number: number;
  id: string;
  kind: 'development' | 'catalog';
  title: string;
  quote: string;
  verified: boolean;
}

export interface AssistantStep {
  tool: string;
  label: string;
}

/** Explore's filters as Ask receives them (any may be left out). */
export interface AssistantFilters {
  structure?: string | null;
  q?: string | null;
  domains?: string[] | null;
  kinds?: string[] | null;
  study?: string[] | null;
  company?: string | null;
  subject?: string | null;
  with?: string | null;
  place?: string | null;
  since?: string | null;
}

/** Where the question was asked: Explore's filters and the open development. */
export interface AssistantContext {
  filters?: AssistantFilters | null;
  itemId?: string | null;
}

export interface AssistantRun {
  id: string;
  threadId: string;
  status: AssistantRunStatus;
  question: string;
  context: AssistantContext;
  answer: string | null;
  citations: AssistantCitation[];
  steps: number;
  stepLog: AssistantStep[];
  error: string | null;
  createdAt: string;
  completedAt: string | null;
}

export interface AssistantThread {
  id: string;
  title: string;
  createdAt: string;
  updatedAt: string;
}

export interface AssistantThreadDetail extends AssistantThread {
  turns: AssistantRun[];
}

export interface AssistantTurnStarted {
  runId: string;
  threadId: string;
}

/** The stream's events; `done` is the last. */
export type AssistantEvent =
  | { event: 'step'; data: AssistantStep }
  | { event: 'answer'; data: { text: string; citations: AssistantCitation[] } }
  | { event: 'failed'; data: { message: string } }
  | { event: 'done'; data: { status: AssistantRunStatus } };

/** The longest question the server takes. */
export const MAX_QUESTION = 2000;
