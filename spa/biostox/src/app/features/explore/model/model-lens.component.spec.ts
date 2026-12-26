import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { vi } from 'vitest';
import { ExploreState } from '@/core/intelligence/explore.state';
import { ModelLensComponent } from './model-lens.component';
import { MODEL_LENSES } from './model-lenses';
import { OPEN_MODEL, type OpenModel } from './model-scenes';
import type { ModelCallbacks, ModelController, ModelLensId } from './model.types';

const LENSES = Object.keys(MODEL_LENSES) as ModelLensId[];
/** What each lens can show: one model, or its variants. */
const MODELS = LENSES.flatMap((lens) => {
  const { variants, ...only } = MODEL_LENSES[lens];
  return (variants?.models ?? [{ ...only, id: undefined, label: only.title }]).map((model) => ({
    lens,
    ...model,
    parts: only.parts.filter((part) => !part.variant || part.variant === model.id),
  }));
});

async function render(lens: ModelLensId, unavailable = false) {
  const focusedStructure = signal<{ id: string } | null>(null);
  const state = {
    focusedStructure,
    facets: signal({ structures: { heart: 6 } }),
    discover: vi.fn((id: string) => focusedStructure.set({ id })),
  };
  const scene: ModelController = {
    update: vi.fn(),
    setOverlay: vi.fn(),
    setMotion: vi.fn(),
    focus: vi.fn(),
    reset: vi.fn(),
    rotate: vi.fn(),
    zoom: vi.fn(),
    dispose: vi.fn(),
  };
  let callbacks!: ModelCallbacks;
  const open = vi.fn<OpenModel>(async (_lens, _host, _label, supplied) => {
    callbacks = supplied;
    if (unavailable) throw new Error('No WebGL');
    return scene;
  });
  TestBed.configureTestingModule({
    imports: [ModelLensComponent],
    providers: [
      { provide: ExploreState, useValue: state },
      { provide: OPEN_MODEL, useValue: open },
    ],
  });
  const fixture = TestBed.createComponent(ModelLensComponent);
  fixture.componentRef.setInput('lens', lens);
  fixture.detectChanges();
  await vi.waitFor(() =>
    expect(fixture.componentInstance.status()).toBe(unavailable ? 'unavailable' : 'ready')
  );
  fixture.detectChanges();
  const element = fixture.nativeElement as HTMLElement;
  return {
    fixture,
    state,
    scene,
    open,
    callbacks,
    element,
    option: (id: string) =>
      element.querySelector<HTMLButtonElement>(`[data-reference-feature="${id}"]`)!,
    /** Presses the control or the choice of model with this name. */
    press(name: string) {
      const control = [
        ...element.querySelectorAll<HTMLElement>('.view-controls > *, .heading-side button'),
      ].find((candidate) => candidate.textContent?.trim() === name)!;
      (control.querySelector('input') ?? control).click();
      fixture.detectChanges();
    },
  };
}

function press(element: HTMLElement, key: string): KeyboardEvent {
  const event = new KeyboardEvent('keydown', { key, bubbles: true, cancelable: true });
  element.dispatchEvent(event);
  return event;
}

describe('Model lens', () => {
  it.each(LENSES)(
    'opens discovery from every structure of %s, in the model and the list',
    async (lens) => {
      const { element, fixture, callbacks, state, open, option } = await render(lens);
      const { title, model, parts } = MODEL_LENSES[lens];
      expect(open).toHaveBeenCalledOnce();
      expect(open.mock.calls[0][0]).toBe(lens);
      expect(open.mock.calls[0][2]).toContain(model);
      expect(element.querySelector('h2')?.textContent).toBe(title);
      expect(element.querySelectorAll('[data-reference-feature]')).toHaveLength(parts.length);
      for (const part of parts) {
        state.focusedStructure.set(null);
        callbacks.select(part.id);
        fixture.detectChanges();
        expect(state.discover).toHaveBeenLastCalledWith(part.id);
        expect(option(part.id).getAttribute('aria-pressed')).toBe('true');
        await vi.waitFor(() => {
          fixture.detectChanges();
          expect(element.querySelector('.selection-indicator')?.textContent ?? '').toContain(
            part.label
          );
        });
        option(part.id).click();
        expect(state.discover).toHaveBeenLastCalledWith(part.id);
      }
    }
  );

  it.each(MODELS)('keeps the labels beside the model of $lens ($label) apart', ({ parts }) => {
    for (const left of [true, false]) {
      const tops = parts
        .filter((part) => part.slot.left === left)
        .map((part) => part.slot.top)
        .sort((a, b) => a - b);
      tops.slice(1).forEach((top, i) => expect(top - tops[i]).toBeGreaterThanOrEqual(8));
    }
  });

  it('shows the body that people choose, or the one that has the organ they choose', async () => {
    const { state, fixture, element, open, scene, press } = await render('body');
    const shown = () => element.querySelector('.heading-side [aria-pressed="true"]')?.textContent;
    const settle = async (body: string) => {
      fixture.detectChanges();
      await vi.waitFor(() => expect(open.mock.lastCall?.[4]).toBe(body));
      await vi.waitFor(() => expect(fixture.componentInstance.status()).toBe('ready'));
      fixture.detectChanges();
      expect(shown()?.trim().toLowerCase()).toBe(body);
    };
    await settle('female');
    press('Male');
    await settle('male');
    expect(scene.dispose).toHaveBeenCalledOnce();
    state.focusedStructure.set({ id: 'heart' });
    fixture.detectChanges();
    expect(open).toHaveBeenCalledTimes(2);
    state.focusedStructure.set({ id: 'uterus' });
    await settle('female');
    press('Isolate selected');
    expect(scene.update).toHaveBeenLastCalledWith({
      selected: 'uterus',
      isolated: true,
      shell: true,
    });
    press('Male');
    await settle('male');
    expect(scene.update).toHaveBeenLastCalledWith({
      selected: null,
      isolated: false,
      shell: true,
    });
    state.focusedStructure.set(null);
    fixture.detectChanges();
    expect(open).toHaveBeenCalledTimes(4);
  });

  it('follows a selection made elsewhere, and its end', async () => {
    const { state, fixture, element, scene, option } = await render('body');
    state.focusedStructure.set({ id: 'lungs' });
    fixture.detectChanges();
    expect(option('lungs').getAttribute('aria-pressed')).toBe('true');
    expect(scene.update).toHaveBeenLastCalledWith({
      selected: 'lungs',
      isolated: false,
      shell: true,
    });
    state.focusedStructure.set({ id: 'soil' });
    fixture.detectChanges();
    expect(element.querySelector('.selection-indicator')).toBeNull();
    expect(state.discover).not.toHaveBeenCalled();
  });

  it('keeps a label in its place while its structure moves, and hides labels on request', async () => {
    const { state, fixture, element, callbacks, option, press } = await render('body');
    callbacks.labels([
      { id: 'heart', x: 53, y: 24, visible: true },
      { id: 'lungs', x: 48, y: 23, visible: false },
    ]);
    fixture.detectChanges();
    expect(element.querySelectorAll('.scene-label')).toHaveLength(1);
    expect(option('heart').querySelector('.bx-count')?.textContent).toContain('6');
    const label = element.querySelector<HTMLButtonElement>('.scene-label')!;
    label.click();
    expect(state.discover).toHaveBeenCalledWith('heart');
    callbacks.labels([{ id: 'heart', x: 66, y: 35, visible: true }]);
    fixture.detectChanges();
    expect(element.querySelector('app-model-callout line')?.getAttribute('x2')).toBe('66%');
    expect(element.querySelector('.scene-label')).toBe(label);
    expect(label.getAttribute('aria-pressed')).toBe('true');
    press('Labels');
    expect(element.querySelector('.scene-label')).toBeNull();
  });

  it('focuses, isolates and resets the view without changing the selection', async () => {
    const { state, fixture, scene, press } = await render('body');
    state.focusedStructure.set({ id: 'pancreas' });
    fixture.detectChanges();
    expect(scene.focus).not.toHaveBeenCalled();
    press('Focus selected');
    press('Isolate selected');
    press('Body outline');
    expect(scene.focus).toHaveBeenLastCalledWith('pancreas');
    expect(scene.update).toHaveBeenLastCalledWith({
      selected: 'pancreas',
      isolated: true,
      shell: false,
    });
    state.focusedStructure.set({ id: 'kidneys' });
    fixture.detectChanges();
    expect(scene.focus).toHaveBeenLastCalledWith('kidneys');
    press('Reset view');
    expect(scene.reset).toHaveBeenCalledOnce();
    expect(scene.update).toHaveBeenLastCalledWith({
      selected: 'kidneys',
      isolated: false,
      shell: true,
    });
    expect(state.discover).not.toHaveBeenCalled();
  });

  it('turns and zooms with the keyboard from the canvas only', async () => {
    const { element, scene } = await render('ecosystem');
    const canvas = document.createElement('canvas');
    element.querySelector('.scene-host')!.append(canvas);
    expect(press(canvas, 'ArrowRight').defaultPrevented).toBe(true);
    expect(scene.rotate).toHaveBeenCalledWith(12, 0);
    press(canvas, '+');
    expect(scene.zoom).toHaveBeenCalledWith(0.85);
    expect(press(canvas, 'Tab').defaultPrevented).toBe(false);
    press(element.querySelector<HTMLElement>('.zoom-controls button')!, '-');
    expect(scene.zoom).toHaveBeenCalledOnce();
  });

  it.each(MODELS)(
    'offers every structure of $lens ($label) without 3D',
    async ({ lens, label, parts, diagram }) => {
      const { element, state, option, press } = await render(lens, true);
      if (MODEL_LENSES[lens].variants) press(label);
      expect(element.querySelector('[role="status"]')?.textContent).toContain(
        '3D view unavailable'
      );
      expect(element.querySelector('.view-controls')).toBeNull();
      expect(element.querySelector('.diagram img')?.getAttribute('src')).toBe(diagram?.src);
      expect(element.querySelectorAll('.scene-label')).toHaveLength(diagram ? parts.length : 0);
      for (const part of parts) {
        option(part.id).click();
        expect(state.discover).toHaveBeenLastCalledWith(part.id);
      }
    }
  );

  it('falls back when the graphics context is lost, and frees the scene once', async () => {
    const { callbacks, fixture, scene, element } = await render('cell');
    callbacks.unavailable();
    fixture.detectChanges();
    expect(element.querySelector('.diagram img')).not.toBeNull();
    expect(scene.dispose).toHaveBeenCalledOnce();
    fixture.destroy();
    expect(scene.dispose).toHaveBeenCalledOnce();
  });

  it('frees the scene with the page', async () => {
    const { fixture, scene } = await render('industry');
    fixture.destroy();
    expect(scene.dispose).toHaveBeenCalledOnce();
  });
});
