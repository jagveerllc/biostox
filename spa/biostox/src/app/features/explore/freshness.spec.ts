import { testSources } from '@/core/intelligence/explore.testing';
import { freshnessLine, relativeTime, sourceHealth, sourceStatus } from './freshness';

const now = Date.parse('2026-11-25T12:00:00Z');

describe('Freshness', () => {
  it('says how long ago, or how soon', () => {
    expect(relativeTime('2026-11-25T11:59:30Z', now)).toBe('just now');
    expect(relativeTime('2026-11-25T11:55:00Z', now)).toBe('5 min ago');
    expect(relativeTime('2026-11-25T10:00:00Z', now)).toBe('2 h ago');
    expect(relativeTime('2026-11-24T12:00:00Z', now)).toBe('1 day ago');
    expect(relativeTime('2026-11-25T15:00:00Z', now)).toBe('in 3 h');
    expect(relativeTime('not a date', now)).toBeNull();
  });

  it('writes the freshness line, with failing sources and before any update', () => {
    expect(freshnessLine({ updatedAt: '2026-11-25T10:00:00Z', sources: 4, failing: 0 }, now)).toBe(
      'Updated 2 h ago · 4 sources'
    );
    expect(freshnessLine({ updatedAt: '2026-11-25T10:00:00Z', sources: 1, failing: 1 }, now)).toBe(
      'Updated 2 h ago · 1 source · 1 failing'
    );
    expect(freshnessLine({ updatedAt: null, sources: 3, failing: 0 }, now)).toBe(
      'Not updated yet · 3 sources'
    );
    expect(freshnessLine({ updatedAt: null, sources: 0, failing: 0 }, now)).toBe(
      'Bundled collection · no live sources'
    );
  });

  it('describes each source in plain words', () => {
    const [failing, off] = testSources();
    expect(sourceHealth(failing)).toBe('failing');
    expect(sourceStatus(failing, now)).toBe(
      'The last check failed 2 h ago. Last updated 4 h ago. Other sources keep updating.'
    );
    expect(sourceHealth(off)).toBe('off');
    expect(sourceStatus(off, now)).toBe('Turned off on this instance.');
    const fine = { ...failing, lastError: null };
    expect(sourceStatus(fine, now)).toBe('Updated 4 h ago.');
    expect(sourceStatus({ ...fine, lastSuccessAt: null }, now)).toBe(
      'Waiting for its first update.'
    );
    expect(sourceHealth({ ...fine, key: 'curated', lastSuccessAt: null })).toBe('bundled');
  });
});
