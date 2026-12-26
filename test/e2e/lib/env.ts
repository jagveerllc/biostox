// Where the stack under test is (README.md, "Environment"). The defaults are the ports the README's commands use.
import { fileURLToPath } from 'node:url';

const env = (name: string, fallback: string) => (process.env[name] ?? fallback).replace(/\/$/, '');

/** The app (the frontend's nginx). */
export const APP = env('APP', 'http://localhost:18140');
/** The stand-in for Accounts. */
export const ACCOUNTS = env('ACCOUNTS', 'http://localhost:18142');
/** The stub Finnhub and Polygon's call log. */
export const STUB_MARKETS = env('STUB_MARKETS', 'http://localhost:18144');
/** The stub model's call log. */
export const STUB_MODEL = env('STUB_MODEL', 'http://localhost:18145');
/** The stub sources' request log (test/stub-sources). */
export const STUB_SOURCES = env('STUB_SOURCES', 'http://localhost:18146');
/** Screenshots. */
export const OUT = (process.env['E2E_OUT'] ?? fileURLToPath(new URL('../test-results/screenshots/', import.meta.url))).replace(
  /\/?$/,
  '/'
);
/** A suffix that keeps this run's names (teams) apart from earlier runs on the same stack. */
export const RUN = process.env['E2E_RUN'] ?? Date.now().toString(36).slice(-5);
/**
 * How long Explore may take to show its first results after a page load. The default lens (Body) builds its anatomy
 * model first, and with software WebGL on a busy machine that holds the page's main thread for a while.
 */
export const FIRST_RESULTS_MS = Number(process.env['E2E_FIRST_RESULTS_MS'] ?? 60_000);
