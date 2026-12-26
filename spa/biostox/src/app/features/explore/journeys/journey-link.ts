import { Injectable, computed, inject, linkedSignal } from '@angular/core';
import { convertToParamMap, type Params } from '@angular/router';
import { AuthService } from '@jagveerllc/platform/auth';
import { DEFAULT_LENS, NO_FILTERS } from '@/core/intelligence/explore.types';
import { type ExploreUrlState, exploreQueryParams, readExploreUrl } from '../explore-url';
import type { Journey, JourneyStop } from './journey';

export const MAX_STOPS = 12;
export const MAX_TITLE = 80;
export const MAX_HINT = 500;
const PREFIX = 'journey=';
/** More than the longest journey takes. */
const MAX_LENGTH = 60_000;

/** A stop's whole view: what it names, and Explore's defaults for the rest. */
export function stopView(stop: JourneyStop): ExploreUrlState {
  return { ...NO_FILTERS, lens: DEFAULT_LENS, item: null, sort: 'best', all: false, ...stop.view };
}

/**
 * The part after `#` of a link that holds a whole journey: `journey=` and base64url of
 * `{ title, stops: [[title, hint, Explore's own query]] }`. A browser never sends it to a server.
 */
export function journeyFragment(journey: Journey): string {
  const stops = journey.stops.map((stop) => {
    const params = Object.entries(exploreQueryParams(stopView(stop))).filter(([, v]) => v !== null);
    return [stop.title, stop.hint, new URLSearchParams(params as [string, string][]).toString()];
  });
  const bytes = new TextEncoder().encode(JSON.stringify({ title: journey.title, stops }));
  const base64 = btoa(Array.from(bytes, (byte) => String.fromCharCode(byte)).join(''));
  return PREFIX + base64.replaceAll('+', '-').replaceAll('/', '_').replace(/=+$/, '');
}

/**
 * The journey of a link, `broken` when the link was cut or changed, or null when the address has none. Anyone can write
 * one, so its texts are cut to length and shown as text, and its views are read as Explore reads its own address.
 */
export function readJourney(fragment: string | null): Journey | 'broken' | null {
  if (!fragment?.startsWith(PREFIX)) return null;
  try {
    if (fragment.length > MAX_LENGTH) return 'broken';
    const base64 = fragment.slice(PREFIX.length).replaceAll('-', '+').replaceAll('_', '/');
    const bytes = Uint8Array.from(atob(base64), (char) => char.charCodeAt(0));
    const { title, stops } = JSON.parse(new TextDecoder('utf-8', { fatal: true }).decode(bytes));
    if (!Array.isArray(stops) || !stops.length) return 'broken';
    return {
      title: text(title, MAX_TITLE),
      stops: stops.slice(0, MAX_STOPS).map((stop: unknown[]) => ({
        title: text(stop[0], MAX_TITLE),
        hint: text(stop[1], MAX_HINT),
        view: readExploreUrl(convertToParamMap(query(stop[2]))),
      })),
    };
  } catch {
    return 'broken';
  }
}

function text(value: unknown, length: number): string {
  if (typeof value !== 'string') throw new Error('Not a text.');
  return value.slice(0, length);
}

function query(value: unknown): Params {
  return Object.fromEntries(new URLSearchParams(text(value, 2000)));
}

/** The journey a person is making. It stays in this browser tab until they have its link. */
@Injectable({ providedIn: 'root' })
export class JourneyDraft {
  private readonly auth = inject(AuthService);
  private readonly key = computed(() => `biostox.journey.${this.auth.userId()}`);
  private readonly draft = linkedSignal(() => {
    const journey = readJourney(sessionStorage.getItem(this.key()));
    return journey && journey !== 'broken' ? journey : { title: '', stops: [] };
  });
  readonly journey = this.draft.asReadonly();

  set(journey: Journey): void {
    this.draft.set(journey);
    sessionStorage.setItem(this.key(), journeyFragment(journey));
  }
}
