import { HttpTestingController } from '@angular/common/http/testing';
import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { DeviceDrafts } from '@jagveerllc/platform/auth';
import type { Workspace } from '@jagveerllc/platform/shell';
import { ConfirmService } from '@jagveerllc/platform/ui';
import type { NotedRecords, RecordCard } from '@/core/notes/notes.api';
import { testNote, testNotedRecord, testRecordCard } from '@/core/notes/notes.testing';
import { provideBiostox, testTeam } from '@/core/workspaces/workspace.testing';
import { NotesPage } from './notes.page';
import { RecordNotesComponent } from './record-notes.component';

@Component({
  imports: [RecordNotesComponent],
  template: `<app-record-notes slug="acme" record="ctg-1" />`,
})
class RecordHost {}

const CARD = '/api/workspaces/acme/notes/ctg-1';
const text = (element: Element | null) => element?.textContent?.replace(/\s+/g, ' ').trim() ?? '';

async function open(path: string, workspace: Partial<Workspace> = {}) {
  const confirm = { ask: vi.fn().mockResolvedValue(true) };
  TestBed.configureTestingModule({
    providers: [
      provideBiostox({ workspaces: [testTeam(workspace)] }),
      provideRouter([
        { path: 'w/:slug/notes', component: NotesPage },
        { path: 'w/:slug/d/:id', component: RecordHost },
      ]),
      { provide: ConfirmService, useValue: confirm },
    ],
  });
  const harness = await RouterTestingHarness.create();
  await harness.navigateByUrl(path);
  const http = TestBed.inject(HttpTestingController);
  const element = harness.routeNativeElement as HTMLElement;
  const settle = async () => {
    harness.detectChanges();
    await harness.fixture.whenStable();
    harness.detectChanges();
  };
  const button = (name: string) =>
    [...element.querySelectorAll('button')].find(
      (b) => (b.getAttribute('aria-label') ?? text(b)) === name
    );
  const type = async (selector: string, value: string) => {
    const field = element.querySelector<HTMLInputElement>(selector)!;
    field.value = value;
    field.dispatchEvent(new Event('input'));
    await settle();
  };
  return { http, element, settle, button, type, confirm };
}

async function openRecord(card: Partial<RecordCard> = {}, workspace: Partial<Workspace> = {}) {
  const page = await open('/w/acme/d/ctg-1', workspace);
  page.http.expectOne(CARD).flush(testRecordCard(card));
  await page.settle();
  const saved = async (method: string, url: string, answer: Partial<RecordCard>) => {
    const call = page.http.expectOne({ method, url });
    call.flush(testRecordCard(answer));
    await page.settle();
    return call.request.body as unknown;
  };
  return { ...page, saved };
}

describe('Notes on a record', () => {
  afterEach(() => {
    TestBed.inject(HttpTestingController).verify();
    localStorage.clear();
  });

  it('lets a member assign and tag it, and keeps each when the other changes', async () => {
    const { element, button, type, saved } = await openRecord({ tags: ['priority'] });
    const select = element.querySelector<HTMLSelectElement>('#record-assignee')!;
    expect([...select.options].map(text)).toEqual(['Nobody', 'Alice', 'Bob']);
    select.value = 'user-2';
    select.dispatchEvent(new Event('change'));
    const bob = { id: 'user-2', name: 'Bob' };
    expect(await saved('PUT', `${CARD}/assignee`, { assignee: bob, tags: ['priority'] })).toEqual({
      assigneeId: 'user-2',
    });
    expect(select.value).toBe('user-2');

    await type('#record-tag', 'Phase 3');
    button('Add')!.click();
    expect(
      await saved('POST', `${CARD}/tags`, { assignee: bob, tags: ['phase 3', 'priority'] })
    ).toEqual({ tag: 'Phase 3' });
    expect(element.querySelector<HTMLInputElement>('#record-tag')!.value).toBe('');
    expect(
      [...element.querySelectorAll('.tags a')].map((a) => [text(a), a.getAttribute('href')])
    ).toEqual([
      ['phase 3', '/w/acme/notes?tag=phase%203'],
      ['priority', '/w/acme/notes?tag=priority'],
    ]);
    button('Remove tag priority')!.click();
    await saved('DELETE', `${CARD}/tags?tag=priority`, { assignee: bob, tags: ['phase 3'] });
    expect([...element.querySelectorAll('.tags a')].map(text)).toEqual(['phase 3']);
  });

  it('puts the choice back when it could not be saved', async () => {
    const { element, http, settle } = await openRecord();
    const select = element.querySelector<HTMLSelectElement>('#record-assignee')!;
    select.value = 'user-2';
    select.dispatchEvent(new Event('change'));
    http.expectOne(`${CARD}/assignee`).flush({}, { status: 500, statusText: 'Error' });
    await settle();
    expect(select.value).toBe('');
    expect(select.disabled).toBe(false);
  });

  it('adds, changes and removes a note, and keeps what was typed when saving fails', async () => {
    const { element, http, settle, button, type, saved, confirm } = await openRecord();
    expect(button('Save note')!.disabled).toBe(true);
    await type('#new-note', 'First');
    button('Save note')!.click();
    http.expectOne({ method: 'POST', url: CARD }).flush({}, { status: 500, statusText: 'Error' });
    await settle();
    expect(element.querySelector<HTMLTextAreaElement>('#new-note')!.value).toBe('First');
    button('Save note')!.click();
    expect(await saved('POST', CARD, { notes: [testNote({ text: 'First' })] })).toEqual({
      text: 'First',
    });
    expect(element.querySelector<HTMLTextAreaElement>('#new-note')!.value).toBe('');

    button('Change')!.click();
    await settle();
    await type('#note-note-1', 'Second');
    button('Save')!.click();
    const second = testNote({ text: 'Second', editedAt: '2026-12-21T10:00:00Z' });
    expect(await saved('PUT', `${CARD}/note-1`, { notes: [second] })).toEqual({ text: 'Second' });
    expect(text(element.querySelector('article'))).toContain('· changed');
    expect(text(element.querySelector('article .text'))).toBe('Second');

    button('Remove')!.click();
    await settle();
    expect(confirm.ask).toHaveBeenCalledOnce();
    await saved('DELETE', `${CARD}/note-1`, {});
    expect(element.querySelector('article')).toBeNull();
  });

  it('keeps writing that arrived while a note, change or tag was saving', async () => {
    const { element, button, type, saved, settle } = await openRecord();
    const note = testNote({ text: 'First' });
    const drafts = TestBed.inject(DeviceDrafts);
    await type('#new-note', note.text);
    button('Save note')!.click();
    await type('#new-note', 'Next thought');
    expect(await saved('POST', CARD, { notes: [note] })).toEqual({ text: 'First' });
    expect(element.querySelector<HTMLTextAreaElement>('#new-note')!.value).toBe('Next thought');
    expect(drafts.read('note.acme.ctg-1.new')?.value).toBe('Next thought');

    button('Change')!.click();
    await settle();
    await type('#note-note-1', 'Edited');
    button('Save')!.click();
    await type('#note-note-1', 'Edited further');
    const edited = { ...note, text: 'Edited' };
    expect(await saved('PUT', `${CARD}/note-1`, { notes: [edited] })).toEqual({ text: 'Edited' });
    expect(element.querySelector<HTMLTextAreaElement>('#note-note-1')!.value).toBe(
      'Edited further'
    );
    expect(drafts.read('note.acme.ctg-1.note-1')?.value).toBe('Edited further');

    await type('#record-tag', 'first');
    button('Add')!.click();
    await type('#record-tag', 'second');
    await saved('POST', `${CARD}/tags`, { tags: ['first'], notes: [edited] });
    expect(element.querySelector<HTMLInputElement>('#record-tag')!.value).toBe('second');
  });

  it('leaves another editor open and another tab’s draft alone after a save', async () => {
    const first = testNote({ text: 'First' });
    const second = testNote({ id: 'note-2', text: 'Same words' });
    const { element, button, type, saved, settle } = await openRecord({ notes: [first, second] });
    button('Change')!.click();
    await settle();
    await type('#note-note-1', second.text);
    button('Save')!.click();
    await settle();
    button('Change')!.click();
    await settle();
    const drafts = TestBed.inject(DeviceDrafts);
    drafts.write('note.acme.ctg-1.note-1', 'Another tab');
    await saved('PUT', `${CARD}/note-1`, { notes: [{ ...first, text: second.text }, second] });
    expect(element.querySelector<HTMLTextAreaElement>('#note-note-2')!.value).toBe(second.text);
    expect(drafts.read('note.acme.ctg-1.note-1')?.value).toBe('Another tab');
    drafts.write('note.acme.ctg-1.note-2', 'A fresh draft');
    button('Cancel')!.click();
    expect(drafts.read('note.acme.ctg-1.note-2')?.value).toBe('A fresh draft');
  });

  it('clears only its own draft when the writer empties or undoes the text', async () => {
    const note = testNote({ text: 'Original' });
    const { button, type, settle } = await openRecord({ notes: [note] });
    const drafts = TestBed.inject(DeviceDrafts);
    await type('#new-note', 'First tab');
    drafts.write('note.acme.ctg-1.new', 'Second tab');
    await type('#new-note', '');
    expect(drafts.read('note.acme.ctg-1.new')?.value).toBe('Second tab');

    button('Change')!.click();
    await settle();
    await type('#note-note-1', 'First edit');
    drafts.write('note.acme.ctg-1.note-1', 'Second edit');
    await type('#note-note-1', note.text);
    expect(drafts.read('note.acme.ctg-1.note-1')?.value).toBe('Second edit');
    await type('#note-note-1', 'My latest edit');
    await type('#note-note-1', note.text);
    expect(drafts.read('note.acme.ctg-1.note-1')).toBeNull();
  });

  it('waits for an outstanding save before reopening the same note after Cancel', async () => {
    const note = testNote({ text: 'Original' });
    const { element, button, type, saved, settle } = await openRecord({ notes: [note] });
    button('Change')!.click();
    await settle();
    await type('#note-note-1', 'Updated');
    button('Save')!.click();
    await settle();
    button('Cancel')!.click();
    await settle();
    expect(button('Change')!.disabled).toBe(true);
    await saved('PUT', `${CARD}/note-1`, { notes: [{ ...note, text: 'Updated' }] });
    button('Change')!.click();
    await settle();
    expect(element.querySelector<HTMLTextAreaElement>('#note-note-1')!.value).toBe('Updated');
  });

  it('restores an undo typed while the previous change was still saving', async () => {
    const note = testNote({ text: 'Original' });
    const edited = { ...note, text: 'New text' };
    const { button, type, saved, settle } = await openRecord({ notes: [note] });
    button('Change')!.click();
    await settle();
    await type('#note-note-1', edited.text);
    button('Save')!.click();
    await type('#note-note-1', note.text);
    await saved('PUT', `${CARD}/note-1`, { notes: [edited] });

    TestBed.resetTestingModule();
    const next = await openRecord({ notes: [edited] });
    next.button('Change')!.click();
    await next.settle();
    expect(next.element.querySelector<HTMLTextAreaElement>('#note-note-1')!.value).toBe(note.text);
  });

  it('keeps a note that isn’t saved on the device until it is saved or cancelled', async () => {
    const note = testNote({ text: 'First' });
    const visit = async () => {
      TestBed.resetTestingModule();
      const page = await openRecord({ notes: [note] });
      const change = async () => {
        page.button('Change')!.click();
        await page.settle();
      };
      const value = (selector: string) =>
        page.element.querySelector<HTMLTextAreaElement>(selector)!.value;
      return { ...page, change, value };
    };
    const first = await visit();
    expect(first.value('#new-note')).toBe('');
    await first.type('#new-note', 'Half a tho');
    await first.change();
    await first.type('#note-note-1', 'First, and');

    const second = await visit();
    expect(second.value('#new-note')).toBe('Half a tho');
    await second.change();
    expect(second.value('#note-note-1')).toBe('First, and');
    second.button('Cancel')!.click();
    await second.settle();
    second.button('Save note')!.click();
    expect(await second.saved('POST', CARD, { notes: [note] })).toEqual({ text: 'Half a tho' });

    const third = await visit();
    expect(third.value('#new-note')).toBe('');
    await third.change();
    expect(third.value('#note-note-1')).toBe('First');
  });

  it('shows what is written as text, and only the buttons the person may use', async () => {
    const { element, button } = await openRecord(
      {
        assignee: { id: 'user-2', name: 'Bob' },
        people: [],
        tags: ['priority'],
        notes: [testNote({ text: '<b>bold</b>', canEdit: false, canRemove: false })],
      },
      { role: 'Viewer' }
    );
    expect(text(element)).toContain('Assigned to Bob');
    expect(text(element.querySelector('article .text'))).toBe('<b>bold</b>');
    expect(element.querySelector('form, select, textarea')).toBeNull();
    expect(button('Change') ?? button('Remove') ?? button('Remove tag priority')).toBeUndefined();
  });

  it('is private in a Personal workspace, where nobody is assigned', async () => {
    const { element } = await openRecord({}, { kind: 'Personal' });
    expect(text(element.querySelector('h2'))).toBe('Your notes');
    expect(text(element)).toContain('Only you see it.');
    expect(element.querySelector('#record-assignee')).toBeNull();
  });
});

describe('Notes', () => {
  afterEach(() => TestBed.inject(HttpTestingController).verify());

  const list = (overrides: Partial<NotedRecords> = {}): NotedRecords => ({
    items: [testNotedRecord()],
    nextCursor: null,
    tags: [{ tag: 'priority', count: 1 }],
    assignees: [{ id: 'user-1', name: 'Alice' }],
    ...overrides,
  });
  const asked = (http: HttpTestingController) =>
    http.expectOne((r) => r.url === '/api/workspaces/acme/notes');

  it('lists the records, narrows them from the address and loads more', async () => {
    const { http, element, settle, button } = await open('/w/acme/notes');
    asked(http).flush(list({ nextCursor: '1' }));
    await settle();
    const rows = () => [...element.querySelectorAll('[data-testid="noted-record"]')];
    expect(rows()[0].querySelector('a')?.getAttribute('href')).toBe('/w/acme/d/ctg-1');
    expect(text(rows()[0])).toContain('Ask the site about the second dose.');
    expect(text(rows()[0])).toContain('Clinical study · assigned to Alice · priority · 1 note');
    button('Show more')!.click();
    const more = asked(http);
    expect(more.request.params.get('cursor')).toBe('1');
    more.flush(list({ items: [testNotedRecord({ id: 'ctg-2' })] }));
    await settle();
    expect(rows()).toHaveLength(2);

    button('priority 1')!.click();
    await settle();
    expect(TestBed.inject(Router).url).toBe('/w/acme/notes?tag=priority');
    const tagged = asked(http);
    expect(tagged.request.params.get('tag')).toBe('priority');
    tagged.flush(list({ items: [] }));
    await settle();
    expect(text(element)).toContain('No record matches');
    button('Show every record')!.click();
    await settle();
    expect(TestBed.inject(Router).url).toBe('/w/acme/notes');
    asked(http).flush(list());
  });

  it('says how to start, and offers to try again when it can’t load', async () => {
    const { http, element, settle, button } = await open('/w/acme/notes');
    asked(http).flush({}, { status: 409, statusText: 'Conflict' });
    await settle();
    button('Try again')!.click();
    await settle();
    asked(http).flush(list({ items: [], tags: [], assignees: [] }));
    await settle();
    expect(text(element)).toContain('No notes yet');
    expect(element.querySelector('.filters')).toBeNull();
  });
});
