import { TestBed } from '@angular/core/testing';
import { AtlasGlobeComponent } from './atlas-globe.component';
import { ATLAS_GLOBE_SCENE_FACTORY, GlobeSceneFactory } from './globe.factory';
import { GlobeSceneCallbacks, GlobeSceneController, GlobeSite } from './globe.types';

const sites: GlobeSite[] = [
  {
    entityId: 'boston',
    label: 'Boston research site',
    latitude: 42.36,
    longitude: -71.06,
    domainIds: ['biopharma'],
  },
  {
    entityId: 'basel',
    label: 'Basel research site',
    latitude: 47.56,
    longitude: 7.59,
    domainIds: ['tools'],
  },
];
function controller(): GlobeSceneController {
  return {
    update: vi.fn(),
    zoom: vi.fn(),
    rotate: vi.fn(),
    reset: vi.fn(),
    setMotion: vi.fn(),
    setVisible: vi.fn(),
    dispose: vi.fn(),
  };
}

async function render(
  factory?: GlobeSceneFactory,
  initial: { sites?: GlobeSite[]; selectedId?: string } = {}
) {
  const scene = controller();
  let callbacks!: GlobeSceneCallbacks;
  const create = vi.fn<GlobeSceneFactory>(
    factory ??
      (async (host, events) => {
        callbacks = events;
        const canvas = document.createElement('canvas');
        canvas.tabIndex = 0;
        host.appendChild(canvas);
        return scene;
      })
  );
  TestBed.configureTestingModule({
    imports: [AtlasGlobeComponent],
    providers: [{ provide: ATLAS_GLOBE_SCENE_FACTORY, useValue: create }],
  });
  const fixture = TestBed.createComponent(AtlasGlobeComponent);
  fixture.componentRef.setInput('sites', initial.sites ?? sites);
  fixture.componentRef.setInput('selectedId', initial.selectedId ?? null);
  fixture.detectChanges();
  await fixture.whenStable();
  fixture.detectChanges();
  return {
    fixture,
    component: fixture.componentInstance,
    element: fixture.nativeElement as HTMLElement,
    scene,
    create,
    get callbacks() {
      return callbacks;
    },
  };
}

afterEach(() => vi.unstubAllGlobals());

describe('AtlasGlobeComponent without GPU dependence', () => {
  it('initializes the lazy renderer with only supplied coordinates', async () => {
    const view = await render();
    expect(view.component.status()).toBe('ready');
    expect(view.create).toHaveBeenCalledOnce();
    expect(view.scene.update).toHaveBeenLastCalledWith({
      sites,
      selectedId: null,
    });
    view.fixture.componentRef.setInput('selectedId', 'basel');
    view.fixture.detectChanges();
    expect(view.scene.update).toHaveBeenLastCalledWith({
      sites,
      selectedId: 'basel',
    });
    expect(view.element.textContent).toContain('47.56°');
  });

  it('counts its places, and the developments they hold when told', async () => {
    const view = await render();
    const mode = () => view.element.querySelector('.globe-mode')?.textContent?.replace(/\s+/g, ' ');
    expect(mode()).toContain(`${sites.length} PLACES`);
    expect(mode()).not.toContain('LOCATED');
    view.fixture.componentRef.setInput('developments', 1);
    view.fixture.detectChanges();
    expect(mode()).toContain(`${sites.length} PLACES · 1 DEVELOPMENT`);
  });

  it('routes marker and accessible site-list selection to the same output', async () => {
    const view = await render();
    const selected: string[] = [];
    view.component.siteSelected.subscribe((id) => selected.push(id));
    view.callbacks.select('boston');
    const list = view.element.querySelector<HTMLSelectElement>('select')!;
    list.value = 'basel';
    list.dispatchEvent(new Event('change'));
    view.callbacks.select('unknown');
    expect(selected).toEqual(['boston', 'basel']);
  });

  it('restores a non-first selected site when the Globe lens mounts', async () => {
    const view = await render(undefined, { selectedId: 'basel' });
    const list = view.element.querySelector<HTMLSelectElement>('select')!;
    expect(list.value).toBe('basel');
    expect(list.selectedOptions[0].textContent).toContain('Basel research site');
    expect(view.element.textContent).toContain('47.56°');
    expect(view.element.textContent).toContain('Basel research site selected.');
  });

  it('synchronizes late and replaced options without emitting a new user selection', async () => {
    const view = await render(undefined, { sites: [], selectedId: 'basel' });
    const selected = vi.fn();
    view.component.siteSelected.subscribe(selected);
    const list = view.element.querySelector<HTMLSelectElement>('select')!;
    expect(list.value).toBe('');

    view.fixture.componentRef.setInput('sites', sites);
    view.fixture.detectChanges();
    await view.fixture.whenStable();
    expect(list.value).toBe('basel');

    view.fixture.componentRef.setInput('sites', [sites[0]]);
    view.fixture.detectChanges();
    await view.fixture.whenStable();
    expect(list.value).toBe('');
    expect(view.element.textContent).not.toContain('47.56°');

    view.fixture.componentRef.setInput('sites', [...sites].reverse());
    view.fixture.detectChanges();
    await view.fixture.whenStable();
    expect(list.value).toBe('basel');
    expect(selected).not.toHaveBeenCalled();
  });

  it('updates the selector when selection changes outside the Globe', async () => {
    const view = await render(undefined, { selectedId: 'boston' });
    view.fixture.componentRef.setInput('selectedId', 'basel');
    view.fixture.detectChanges();
    await view.fixture.whenStable();
    expect(view.element.querySelector<HTMLSelectElement>('select')!.value).toBe('basel');
    expect(view.element.textContent).toContain('47.56°');
  });

  it('exposes zoom/reset/orbit controls and limits keyboard handling to the globe canvas', async () => {
    const view = await render();
    view.element.querySelector<HTMLButtonElement>('[aria-label="Zoom in"]')!.click();
    view.element.querySelector<HTMLButtonElement>('[aria-label="Reset globe"]')!.click();
    const canvas = view.element.querySelector('canvas')!;
    canvas.dispatchEvent(
      new KeyboardEvent('keydown', { key: 'ArrowLeft', bubbles: true, cancelable: true })
    );
    canvas.dispatchEvent(
      new KeyboardEvent('keydown', { key: '+', bubbles: true, cancelable: true })
    );
    view.element
      .querySelector('select')!
      .dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowRight', bubbles: true }));
    expect(view.scene.zoom).toHaveBeenNthCalledWith(1, 0.82);
    expect(view.scene.zoom).toHaveBeenNthCalledWith(2, 0.85);
    expect(view.scene.rotate).toHaveBeenCalledExactlyOnceWith(-12, 0);
    expect(view.scene.reset).toHaveBeenCalledOnce();
  });

  it('keeps a useful accessible selector when WebGL fails and reports context loss', async () => {
    const failed = await render(async () => {
      throw new Error('WebGL unavailable');
    });
    expect(failed.component.status()).toBe('unavailable');
    expect(failed.element.querySelector('[data-testid="globe-fallback"]')).not.toBeNull();
    expect(failed.element.querySelector('select')!.options).toHaveLength(3);
    expect(
      failed.element.querySelector<HTMLButtonElement>('[aria-label="Zoom in"]')!.disabled
    ).toBe(true);
  });

  it('turns a lost context into fallback and releases the renderer', async () => {
    const view = await render();
    view.callbacks.unavailable();
    view.fixture.detectChanges();
    expect(view.component.status()).toBe('unavailable');
    expect(view.scene.dispose).toHaveBeenCalledOnce();
  });

  it('honors reduced motion before scene activation and removes the preference listener', async () => {
    const media = { matches: true, addEventListener: vi.fn(), removeEventListener: vi.fn() };
    vi.stubGlobal('matchMedia', () => media);
    const view = await render();
    expect(view.component.motionEnabled()).toBe(false);
    expect(view.scene.setMotion).toHaveBeenLastCalledWith(false);
    expect(
      view.element.querySelector<HTMLButtonElement>('[aria-label="Resume globe animation"]')!
        .disabled
    ).toBe(true);
    view.fixture.destroy();
    expect(media.removeEventListener).toHaveBeenCalledWith('change', expect.any(Function));
    expect(view.scene.dispose).toHaveBeenCalledOnce();
  });

  it('disposes a renderer that resolves after the component was destroyed', async () => {
    let resolve!: (scene: GlobeSceneController) => void;
    const pending = new Promise<GlobeSceneController>((done) => {
      resolve = done;
    });
    const view = await render(() => pending);
    view.fixture.destroy();
    const scene = controller();
    resolve(scene);
    await pending;
    await Promise.resolve();
    expect(scene.dispose).toHaveBeenCalledOnce();
    expect(scene.update).not.toHaveBeenCalled();
  });

  it('clears removed sites without preserving coordinates and treats labels as text', async () => {
    const view = await render();
    view.fixture.componentRef.setInput('sites', [
      { ...sites[0], label: '<img src=x onerror=alert(1)>' },
    ]);
    view.fixture.detectChanges();
    expect(view.element.querySelector('img')).toBeNull();
    expect(view.element.querySelector('select')!.textContent).toContain('<img src=x');
    view.fixture.componentRef.setInput('sites', []);
    view.fixture.detectChanges();
    expect(view.scene.update).toHaveBeenLastCalledWith({
      sites: [],
      selectedId: null,
    });
    expect(view.element.textContent).toContain('No locations supplied');
  });
});
