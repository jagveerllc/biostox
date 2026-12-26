import type { NotedRecord, RecordCard, RecordNote } from './notes.api';

export function testNote(overrides: Partial<RecordNote> = {}): RecordNote {
  return {
    id: 'note-1',
    text: 'Ask the site about the second dose.',
    by: { id: 'user-1', name: 'Alice' },
    createdAt: '2026-12-20T10:00:00Z',
    editedAt: null,
    canEdit: true,
    canRemove: true,
    ...overrides,
  };
}

export function testRecordCard(overrides: Partial<RecordCard> = {}): RecordCard {
  return {
    id: 'ctg-1',
    assignee: null,
    tags: [],
    notes: [],
    people: [
      { id: 'user-1', name: 'Alice' },
      { id: 'user-2', name: 'Bob' },
    ],
    ...overrides,
  };
}

export function testNotedRecord(overrides: Partial<NotedRecord> = {}): NotedRecord {
  return {
    id: 'ctg-1',
    kind: 'ClinicalStudy',
    title: 'A study of semaglutide',
    date: '2026-12-01',
    assignee: { id: 'user-1', name: 'Alice' },
    tags: ['priority'],
    notes: 1,
    last: {
      text: 'Ask the site about the second dose.',
      by: { id: 'user-2', name: 'Bob' },
      createdAt: '2026-12-20T10:00:00Z',
    },
    updatedAt: '2026-12-20T10:00:00Z',
    ...overrides,
  };
}
